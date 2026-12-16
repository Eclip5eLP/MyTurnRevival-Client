//! M4 career ("News" button; AchieveTaskController 2701 chapter / 2702 claim; Player.achievementTask at login).
//! Cfg_CareerTask: chapters of 5 Cfg_Task ids. Task {id, state, step}: state -1 running, 0 can claim, 1 claimed.
use crate::arena::{rank_of, RANKED, STANDARD};
use crate::awards::{grant, resolve_award};
use crate::cards::{card_star, cards_of};
use crate::cfg::{row, rows, rows_shared};
use crate::game::{on, session_of, SendOpts};
use crate::jx::*;
use crate::players::{add_save_hook, load_player, save_player};
use crate::tasks::{add_progress_hook, task_matches, TaskEvent};
use serde_json::{json, Value};
use std::cell::RefCell;
use std::collections::HashMap;

fn state_of(p: &mut Value) -> &mut Value {
    if !p.g("career").is_object() { p.put("career", json!({ "claimed": [], "counters": {} })); }
    p.get_mut("career").unwrap()
}
fn claimed(p: &mut Value, id: i64) -> bool { state_of(p).ga("claimed").iter().any(|x| int(x) == id) }

/// Count an event for career tasks (12 summons, 34 card-shop buys).
pub fn career_event(p: &mut Value, con_type: i64, amount: i64) {
    state_of(p).obj_mut("counters").inc(&con_type.to_string(), amount as f64);
    push_if_changed(p);
}

const EVENT_TYPES: [i64; 3] = [13, 20, 25];

/// A pass-task event: advance the unclaimed Chronicles tasks of that condition it matches.
fn career_task_event(p: &mut Value, con_type: i64, amount: i64, ev: &TaskEvent) {
    if !EVENT_TYPES.contains(&con_type) { return; }
    for ch in chapters() {
        for id in chapter_tasks(&ch) {
            let cfg = row("Cfg_Task_Json", id);
            if cfg.is_null() || cfg.gi("conType") != con_type || claimed(p, id) || !task_matches(&cfg, ev) { continue; }
            let k = format!("t{id}");
            let cur = state_of(p).g("counters").gi(&k);
            let v = cfg.gi("conPara1").min(cur + amount);
            state_of(p).obj_mut("counters").put(&k, v);
        }
    }
}

thread_local! { static LAST_SENT: RefCell<HashMap<i64, String>> = RefCell::new(HashMap::new()); }

/// After every save the current chapter is recomputed and pushed (unasked 2701) when it changed.
fn push_if_changed(p: &Value) {
    let uid = p.gi("userId");
    let Some(s) = session_of(uid) else { LAST_SENT.with(|m| m.borrow_mut().remove(&uid)); return };
    let mut c = p.clone();
    let msg = achievement_msg(&mut c);
    let key = msg.to_string();
    if LAST_SENT.with(|m| m.borrow().get(&uid).cloned()) == Some(key.clone()) { return; }
    LAST_SENT.with(|m| m.borrow_mut().insert(uid, key));
    s.send(2701, json!({ "achievementTask": msg }));
}

fn chapters() -> Vec<std::rc::Rc<Value>> {
    let mut v: Vec<std::rc::Rc<Value>> = rows_shared("Cfg_CareerTask_Json").into_iter().collect();
    v.sort_by(|a, b| a.gf("sort").partial_cmp(&b.gf("sort")).unwrap_or(std::cmp::Ordering::Equal));
    v
}
fn chapter_tasks(ch: &Value) -> Vec<i64> { (1..=5).map(|i| ch.gi(&format!("taskID{i}"))).filter(|x| *x != 0).collect() }

fn progress(p: &mut Value, id: i64) -> (i64, i64) {
    let cfg = row("Cfg_Task_Json", id);
    let goal = cfg.gi("conPara1");
    let para2 = cfg.gt("conPara2");
    let p2n = num(&Value::from(para2.as_str())) as i64;
    match cfg.gi("conType") {
        28 => (p.ga("roles").iter().filter(|r| r.gi("rolelv") >= p2n).count() as i64, goal),
        27 => (p.ga("roles").iter().find(|r| r.gi("rolecfgid") == p2n).map(|r| r.gi("rolelv")).unwrap_or(0), goal),
        35 => (p.ga("roles").iter().map(|r| r.ga("talents").len() as i64).sum(), goal),
        36 => {
            let mods: Vec<i64> = cfg.gt("mods").split(';').map(|x| num(&Value::from(x)) as i64).collect();
            let mode = if mods.contains(&RANKED) { RANKED } else { STANDARD };
            let rec = rank_of(p, mode);
            let max = rec.gf("maxScore");
            let best = rows_shared("Cfg_Rank_Json").into_iter().filter(|r| r.gi("mods") == mode && r.gf("totalPoint") <= max).fold(1, |m, r| m.max(r.gi("rank")));
            (best, goal)
        }
        32 => (cards_of(p).as_object().unwrap().values().filter(|c| c.gi("star") >= p2n).count() as i64, goal),
        26 => (card_star(p, p2n), goal),
        33 => {
            let list: Vec<i64> = para2.split(';').map(|x| num(&Value::from(x)) as i64).collect();
            (list.into_iter().filter(|t| claimed(p, *t)).count() as i64, goal)
        }
        12 | 34 | 11 | 41 => (state_of(p).g("counters").gi(&cfg.gi("conType").to_string()), goal),
        13 | 20 | 25 => (state_of(p).g("counters").gi(&format!("t{id}")), goal),
        _ => (0, if goal != 0 { goal } else { 1 }),
    }
}

fn chapter_msg(p: &mut Value, index: usize) -> Value {
    let list = chapters();
    let ch = list.get(index);
    let ids = ch.map(|c| chapter_tasks(c)).unwrap_or_default();
    let mut tasks = vec![];
    for id in ids {
        let (step, goal) = progress(p, id);
        let state = if claimed(p, id) { 1 } else if step >= goal { 0 } else { -1 };
        tasks.push(json!({ "id": id, "state": state, "step": step.min(goal) }));
    }
    let chapter = ch.map(|c| c.gi("id")).filter(|x| *x != 0).unwrap_or(index as i64 + 1);
    json!({ "chapter": chapter, "tasks": tasks })
}

fn first_open(p: &mut Value, list: &[std::rc::Rc<Value>]) -> Option<usize> {
    list.iter().position(|ch| chapter_tasks(ch).iter().any(|t| !claimed(p, *t)))
}

/// Current Chronicles chapter, 1-based (past the last one when all are done).
pub fn current_chapter(p: &Value) -> i64 {
    let mut c = p.clone();
    let list = chapters();
    match first_open(&mut c, &list) { Some(i) => i as i64 + 1, None => list.len() as i64 + 1 }
}

/// Player.achievementTask: the first chapter that still has an unclaimed task.
pub fn achievement_msg(p: &mut Value) -> Value {
    state_of(p);
    let list = chapters();
    let i = first_open(p, &list);
    chapter_msg(p, i.unwrap_or(list.len().saturating_sub(1)))
}

/// Account level = the Chronicles chapter the player is on; stored as playerLv.
pub fn sync_level(p: &mut Value) -> i64 {
    let lv = achievement_msg(p).gi("chapter").max(1);
    p.put("playerLv", lv);
    lv
}

pub fn register() {
    add_save_hook(push_if_changed);
    add_progress_hook(career_task_event);
    // request2701 {chapter}: a chapter's tasks (paging in the career book).
    on(2701, |s, req, hdr| {
        let Some(mut p) = load_player(s.user_id.get()) else { return s.send_with(2701, json!({}), SendOpts::err(hdr, 1)) };
        let want = req.gi("chapter");
        let i = chapters().iter().position(|c| c.gi("id") == want);
        let msg = match i { None => achievement_msg(&mut p), Some(i) => chapter_msg(&mut p, i) };
        s.reply(2701, json!({ "achievementTask": msg }), hdr);
    });
    // request2702 {chapter, taskId}: claim a finished task.
    on(2702, |s, req, hdr| {
        let (chapter, id) = (req.gi("chapter"), req.gi("taskId"));
        let p = load_player(s.user_id.get());
        let ch = chapters().into_iter().find(|c| c.gi("id") == chapter);
        let fail = |code: i64| s.send_with(2702, json!({ "chapter": chapter, "taskId": id, "awards": [] }), SendOpts::err(hdr, code));
        let (Some(mut p), Some(ch)) = (p, ch) else { return fail(1) };
        if !chapter_tasks(&ch).contains(&id) || claimed(&mut p, id) { return fail(1); }
        let (step, goal) = progress(&mut p, id);
        if step < goal { return fail(2); }
        state_of(&mut p).arr_mut("claimed").push(Value::from(id));
        let awards = grant(&mut p, &resolve_award(row("Cfg_Task_Json", id).gi("awardID")));
        sync_level(&mut p); // a finished chapter moves the account level on
        s.reply(2702, json!({ "chapter": chapter, "taskId": id, "awards": awards }), hdr); // before the save's 2701 push
        save_player(&p);
    });
}
