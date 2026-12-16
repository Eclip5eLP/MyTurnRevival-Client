//! M4 battle pass tasks (ActiveTaskController 2068 list / 2069 claim). Task state: -1 running, 0 can claim, 1 claimed.
use crate::awards::{grant, resolve_award};
use crate::cfg::{row, rows, rows_shared};
use crate::events::event_progress;
use crate::game::{on, SendOpts};
use crate::jx::*;
use crate::players::{load_player, save_player};
use crate::util::*;
use chrono::{Datelike, TimeZone, Utc};
use rand::Rng;
use serde_json::{json, Value};
use std::cell::RefCell;
use std::collections::HashMap;

#[derive(Default, Clone)]
pub struct TaskEvent {
    pub battle_type: Option<i64>,
    /// Battle end: won, the player's heroes, cards played per skill_type.
    pub won: Option<bool>,
    pub heroes: Option<Vec<i64>>,
    pub skill_type: Option<i64>,
    /// Item gains (conType 38 "collect N candies").
    pub item: Option<i64>,
}

pub type ProgressHook = fn(&mut Value, i64, i64, &TaskEvent);
thread_local! { static HOOKS: RefCell<Vec<ProgressHook>> = RefCell::new(vec![]); }
/// Other task systems fed by the same progress events (guild tasks, career Chronicles).
pub fn add_progress_hook(h: ProgressHook) { HOOKS.with(|x| x.borrow_mut().push(h)); }

fn next_month() -> i64 { let d = Utc::now(); Utc.with_ymd_and_hms(if d.month() == 12 { d.year() + 1 } else { d.year() }, if d.month() == 12 { 1 } else { d.month() + 1 }, 1, 0, 0, 0).unwrap().timestamp() }
fn until_for(t: i64) -> i64 { match t { 0 => next_midnight(), 1 => next_monday(), _ => next_month() } }

fn roll(ty: i64) -> Vec<Value> {
    let mut groups: Vec<std::rc::Rc<Value>> = rows_shared("Cfg_PassTask_Json").into_iter().filter(|r| r.gi("enabled") == 1 && r.gi("passTaskType") == ty).collect();
    groups.sort_by(|a, b| a.gf("displaySort").partial_cmp(&b.gf("displaySort")).unwrap_or(std::cmp::Ordering::Equal));
    let all = rows_shared("Cfg_Task_Json");
    let mut out = vec![];
    let w = |r: &Value| { let x = r.gf("weight"); if x != 0.0 { x } else { 1.0 } };
    for g in groups {
        let rs: Vec<&Value> = all.iter().filter(|t| t.gi("group") == g.gi("taskGroup")).map(|t| &**t).collect();
        let total: f64 = rs.iter().map(|r| w(r)).sum();
        let mut x = rand::thread_rng().gen::<f64>() * total;
        let mut pick = None;
        for r in &rs { x -= w(r); if x < 0.0 { pick = Some(*r); break; } }
        let pick = pick.or(rs.first().copied());
        if let Some(p) = pick { out.push(json!({ "id": p.gi("id"), "step": 0, "state": -1 })); }
    }
    out
}

/// Make sure the three periods exist and are current.
pub fn tasks_of(p: &mut Value) -> &mut Value {
    if !p.g("passTasks").is_object() { p.put("passTasks", json!({})); }
    let now = now_sec();
    let pt = p.get_mut("passTasks").unwrap();
    for ty in 0..3i64 {
        let k = ty.to_string();
        let cur = pt.g(&k);
        if !cur.is_object() || cur.gi("until") <= now {
            pt.put(&k, json!({ "until": until_for(ty), "tasks": roll(ty) }));
        }
    }
    pt
}

/// Whether a task's extra conditions hold for this progress event (pass tasks and event tasks alike).
pub fn task_matches(cfg: &Value, ev: &TaskEvent) -> bool {
    let mods: Vec<i64> = cfg.gt("mods").split(';').map(|x| num(&Value::from(x)) as i64).filter(|x| *x != 0).collect();
    if !mods.is_empty() { if let Some(bt) = ev.battle_type { if !mods.contains(&bt) { return false; } } }
    let p2: Vec<i64> = cfg.gt("conPara2").split(';').filter_map(|x| { let t = x.trim(); if t.is_empty() { Some(0) } else { t.parse::<f64>().ok().map(|f| f as i64) } }).collect();
    match cfg.gi("conType") {
        13 => cfg.gi("conPara3") != 1 || ev.won.unwrap_or(false),
        14 => ev.won.unwrap_or(false) && ev.heroes.as_ref().map(|h| h.contains(&cfg.gi("conPara3"))).unwrap_or(false),
        2 => ev.skill_type.map(|s| p2.contains(&s)).unwrap_or(false),
        38 => ev.item == Some(cfg.gi("conPara2")),
        _ => true,
    }
}

pub struct BattleEnd { pub battle_type: i64, pub won: bool, pub heroes: Vec<i64>, pub skill_types: Vec<(i64, i64)>, pub mana: i64, pub turns: i64, pub emoted: bool }

/// A finished battle: play / win (13), win with a hero (14), cards played by type (2), mana spent (5), turns (6), emotes sent (15).
pub fn battle_end_progress(p: &mut Value, s: &BattleEnd) {
    let ev = TaskEvent { battle_type: Some(s.battle_type), won: Some(s.won), heroes: Some(s.heroes.clone()), ..Default::default() };
    task_progress(p, 13, 1, &ev);
    task_progress(p, 14, 1, &ev);
    for (st, count) in &s.skill_types { let mut e = ev.clone(); e.skill_type = Some(*st); task_progress(p, 2, *count, &e); }
    task_progress(p, 5, s.mana, &ev);
    task_progress(p, 6, s.turns, &ev);
    if s.emoted { task_progress(p, 15, 1, &ev); }
}

/// Advance every running task of a condition type by `amount` (the caller saves the player).
pub fn task_progress(p: &mut Value, con_type: i64, amount: i64, ev: &TaskEvent) {
    if amount <= 0 { return; }
    event_progress(p, con_type, amount, ev);
    let hooks: Vec<ProgressHook> = HOOKS.with(|h| h.borrow().clone());
    for h in hooks { h(p, con_type, amount, ev); }
    let tasks = tasks_of(p);
    for k in ["0", "1", "2"] {
        let Some(list) = tasks.get_mut(k).and_then(|pd| pd.get_mut("tasks")).and_then(|t| t.as_array_mut()) else { continue };
        for t in list.iter_mut() {
            if t.gi("state") != -1 { continue; }
            let cfg = row("Cfg_Task_Json", t.gi("id"));
            if cfg.is_null() || cfg.gi("conType") != con_type { continue; }
            if !task_matches(&cfg, ev) { continue; }
            let need = cfg.gi("conPara1");
            let step = need.min(t.gi("step") + amount);
            t.put("step", step);
            if step >= need { t.put("state", 0); }
        }
    }
}

/// After a battle: wins, defeated heroes, damage / heal / shield of the player's team.
pub fn battle_task_progress(p: &mut Value, battle_type: i64, _won: bool, kills: i64, dam: i64, heal: i64, obs: i64) {
    let ev = TaskEvent { battle_type: Some(battle_type), ..Default::default() };
    task_progress(p, 1, kills, &ev);
    task_progress(p, 7, dam, &ev);
    task_progress(p, 9, heal, &ev);
    task_progress(p, 8, obs, &ev);
}

fn period_msg(pd: &Value) -> Value {
    let tasks: Vec<Value> = pd.ga("tasks").iter().filter(|t| t.gi("state") != 1).map(|t| json!({ "id": t.g("id"), "state": t.g("state"), "step": t.g("step") })).collect();
    json!({ "tasks": tasks, "nextRefreshTime": pd.g("until") })
}
pub fn active_tasks_msg(p: &mut Value) -> Value {
    let t = tasks_of(p);
    json!({ "dayTasks": [period_msg(t.g("0"))], "weekTasks": [period_msg(t.g("1"))], "monthTasks": [period_msg(t.g("2"))] })
}

pub fn register() {
    on(2068, |s, _req, hdr| {
        let Some(mut p) = load_player(s.user_id.get()) else { return s.send_with(2068, json!({}), SendOpts::err(hdr, 1)) };
        task_progress(&mut p, 103, 1, &TaskEvent::default()); // "log in"
        let active = active_tasks_msg(&mut p);
        save_player(&p);
        s.reply(2068, json!({ "activeTasks": active }), hdr);
    });
    // request2102 {redPos}: answered with none (the revival keeps no server-side red dots).
    on(2102, |s, _req, hdr| s.reply(2102, json!({ "redPos": {} }), hdr));
    // request2069 {activeType, taskId}: claim a finished task.
    on(2069, |s, req, hdr| {
        let at = req.gi("activeType");
        let tid = req.gi("taskId");
        let p = load_player(s.user_id.get());
        let found = p.map(|mut p| {
            let ok = tasks_of(&mut p).g(&at.to_string()).ga("tasks").iter().any(|x| x.gi("id") == tid && x.gi("state") == 0);
            (p, ok)
        });
        let Some((mut p, true)) = found else { return s.send_with(2069, json!({ "activeType": at, "taskId": tid, "awards": [] }), SendOpts::err(hdr, 1)) };
        if let Some(t) = tasks_of(&mut p).get_mut(&at.to_string()).and_then(|pd| pd.get_mut("tasks")).and_then(|t| t.as_array_mut()).and_then(|l| l.iter_mut().find(|x| x.gi("id") == tid)) {
            t.put("state", 1);
        }
        let awards = grant(&mut p, &resolve_award(row("Cfg_Task_Json", tid).gi("awardID")));
        save_player(&p);
        s.reply(2069, json!({ "activeType": at, "taskId": tid, "awards": awards }), hdr);
    });
}
#[allow(dead_code)]
fn _unused(_: HashMap<i32, i32>) {}
