//! Limited-time events with task lists (Cfg_EventConfig eventType 0 = CommonActivity in response2506; ActivityModel).
use crate::awards::{grant, resolve_award, select_option};
use crate::battle::{self, battle_type_of, Deck, DeckHero, StartOpts, ACTIVITY_BATTLE};
use crate::cfg::{row, rows, rows_shared};
use crate::game::{on, SendOpts};
use crate::jx::*;
use crate::players::{load_player, save_player};
use crate::tasks::{task_matches, TaskEvent};
use crate::util::now_sec;
use serde_json::{json, Value};
use std::cell::RefCell;
use std::collections::HashMap;

fn task_ids(ev: &Value) -> Vec<i64> {
    let t = ev.g("taskID");
    let list: Vec<i64> = match t.as_array() {
        Some(a) => a.iter().map(|x| num(x) as i64).collect(),
        None => text(t).split(';').map(|x| num(&Value::from(x)) as i64).collect(),
    };
    list.into_iter().filter(|x| *x != 0).collect()
}

/// Events running now (claimable = until the buffer ends).
pub fn open_events(claimable: bool) -> Vec<Value> {
    let t = now_sec();
    rows_shared("Cfg_EventConfig_Json").into_iter().filter(|e| {
        e.gi("eventType") == 0 && e.gi("isValid") == 1 && e.gi("startDate") > 0 && e.gi("startDate") <= t
            && t < if claimable { e.gi("endDate").max(e.gi("bufferDate")) } else { e.gi("endDate") }
    }).map(|e| (*e).clone()).collect()
}
pub fn is_common_event(id: i64) -> bool { open_events(true).iter().any(|e| e.gi("eventId") == id) }

/// The state of one event run in the save: {start, tasks: {id: {finishNum, state}}}; a new run starts over.
fn state_of<'a>(p: &'a mut Value, ev: &Value) -> &'a mut Value {
    let key = ev.gt("eventId");
    let start = ev.gi("startDate");
    let events = p.obj_mut("events");
    if events.g(&key).g("start").is_null() || events.g(&key).gi("start") != start {
        events.put(&key, json!({ "start": start, "tasks": {} }));
    }
    events.get_mut(&key).unwrap()
}
fn task_of<'a>(st: &'a mut Value, id: i64) -> &'a mut Value {
    let tasks = st.obj_mut("tasks");
    let k = id.to_string();
    if tasks.g(&k).is_null() { tasks.put(&k, json!({ "finishNum": 0, "state": 0 })); }
    tasks.get_mut(&k).unwrap()
}

/// finishNum as shown: conType 19 counts the listed tasks that are done.
fn finish_num(st: &Value, id: i64) -> i64 {
    let cfg = row("Cfg_Task_Json", id);
    if cfg.gi("conType") == 19 {
        let list: Vec<i64> = cfg.gt("conPara2").split(';').map(|x| num(&Value::from(x)) as i64).filter(|x| *x != 0).collect();
        return list.iter().filter(|x| { let c = row("Cfg_Task_Json", **x); !c.is_null() && st.g("tasks").g(&x.to_string()).gi("finishNum") >= c.gi("conPara1") }).count() as i64;
    }
    st.g("tasks").g(&id.to_string()).gi("finishNum")
}

/// response2506 entries: eventId -> CommonActivity body.
pub fn common_activities(p: &mut Value) -> Obj {
    let mut out = Obj::new();
    for ev in open_events(true) {
        let st = state_of(p, &ev).clone();
        let tasks: Vec<Value> = task_ids(&ev).into_iter().map(|id| json!({ "taskId": id, "finishNum": finish_num(&st, id), "state": st.g("tasks").g(&id.to_string()).gi("state"),
            "time": 0, "taskState": false })).collect();
        out.insert(ev.gt("eventId"), json!({ "isFinsh": false, "tasks": tasks }));
    }
    js_order(out)
}

/// Progress for open events (called from tasks task_progress).
pub fn event_progress(p: &mut Value, con_type: i64, amount: i64, ev: &TaskEvent) {
    for e in open_events(false) {
        let st = state_of(p, &e);
        for id in task_ids(&e) {
            let cfg = row("Cfg_Task_Json", id);
            if cfg.is_null() || cfg.gi("conType") != con_type { continue; }
            if !task_matches(&cfg, ev) { continue; }
            let t = task_of(st, id);
            let v = cfg.gi("conPara1").min(t.gi("finishNum") + amount);
            t.put("finishNum", v);
        }
    }
}

/// Claim a finished task's award; None when not allowed, Some(empty) when already claimed.
pub fn claim_event_task(p: &mut Value, event_id: i64, task_id: i64, pick: i64) -> Option<Vec<Value>> {
    let ev = open_events(true).into_iter().find(|e| e.gi("eventId") == event_id)?;
    let cfg = row("Cfg_Task_Json", task_id);
    if cfg.is_null() || !task_ids(&ev).contains(&task_id) { return None; }
    let st = state_of(p, &ev);
    if st.g("tasks").g(&task_id.to_string()).gi("state") == 1 { return Some(vec![]); } // claimed: a second tap on a slow connection
    if finish_num(st, task_id) < cfg.gi("conPara1") { return None; }
    let mut items = resolve_award(cfg.gi("awardID"));
    let opt = if pick != 0 { select_option(cfg.gi("awardID"), pick, None) } else { None };
    if let Some(o) = opt { items.push(o); }
    task_of(st, task_id).put("state", 1);
    if cfg.gi("conType") == 19 { let f = finish_num(st, task_id); task_of(st, task_id).put("finishNum", f); }
    Some(grant(p, &items))
}

/// A Cfg_ArenaNPC row's team as a deck the player fights with (conType 18 with b != 0).
fn npc_deck(npc: &Value) -> Deck {
    let heroes = (0..4).filter(|i| npc.gi(&format!("heroId{i}")) != 0).map(|i| {
        let nz = |v: i64, d: i64| if v != 0 { v } else { d };
        DeckHero { hero_id: npc.gi(&format!("heroId{i}")), lv: nz(npc.gi(&format!("heroLv{i}")), 1), skin: npc.gi(&format!("heroSkin{i}")), equip_id: npc.gi(&format!("equip{i}")),
            equip_lv: nz(npc.gi(&format!("equipLv{i}")), 1), talent_id: npc.gi(&format!("HeroTalent{}", i + 1)) }
    }).collect();
    Deck { heroes, items: [npc.gi("prop1"), npc.gi("prop2")].into_iter().filter(|x| *x != 0).collect() }
}

thread_local! { static CHALLENGES: RefCell<HashMap<i64, (i64, i64)>> = RefCell::new(HashMap::new()); } // by userId, while the battle runs

pub fn register() {
    // request2509 {activityId, taskId}: start a conType 18 task's challenge battle (no response; the battle's 1111 follows).
    on(2509, |s, req, _hdr| {
        let (aid, tid) = (req.gi("activityId"), req.gi("taskId"));
        let uid = s.user_id.get();
        let Some(mut p) = load_player(uid) else { return };
        let ev = open_events(false).into_iter().find(|e| e.gi("eventId") == aid);
        let cfg = row("Cfg_Task_Json", tid);
        let Some(ev) = ev else { return };
        if cfg.is_null() || cfg.gi("conType") != 18 || !task_ids(&ev).contains(&tid) || battle_type_of(uid) != 0 { return; }
        let st = state_of(&mut p, &ev).clone();
        if st.g("tasks").g(&tid.to_string()).gi("state") == 1 || finish_num(&st, tid) >= cfg.gi("conPara1") { return; }
        let parts: Vec<i64> = cfg.gt("conPara2").split(';').map(|x| num(&Value::from(x)) as i64).collect();
        let (b, c) = (parts.get(1).copied().unwrap_or(0), parts.get(2).copied().unwrap_or(0));
        if c == 0 || row("Cfg_ArenaNPC_Json", c).is_null() { return; }
        let mine = if b != 0 && !row("Cfg_ArenaNPC_Json", b).is_null() { Some(npc_deck(&row("Cfg_ArenaNPC_Json", b))) } else { None };
        CHALLENGES.with(|m| m.borrow_mut().insert(uid, (aid, tid)));
        let mut opts = StartOpts { npc: Some(c), ..Default::default() };
        if let Some(d) = mine { opts.draft_decks = Some(vec![(uid, d)]); }
        battle::start_battle(&[s.clone()], ACTIVITY_BATTLE, None, opts);
    });
    // request2508: choice-reward preview, no caller in 2.1. Refused: its response handler reads items[0] unchecked.
    on(2508, |s, _req, hdr| s.send_with(2508, json!({}), SendOpts::err(hdr, 1)));

    battle::add_battle_end_hook(|info| {
        if info.battle_type != ACTIVITY_BATTLE { return; }
        for t in &info.teams {
            let uid = t.user_id;
            let Some((eid, tid)) = CHALLENGES.with(|m| m.borrow_mut().remove(&uid)) else { continue };
            if info.winner_id != uid { continue; }
            let Some(mut p) = load_player(uid) else { continue };
            let Some(ev) = open_events(false).into_iter().find(|e| e.gi("eventId") == eid) else { continue };
            let cap = { let c = row("Cfg_Task_Json", tid).gi("conPara1"); if c != 0 { c } else { 1 } };
            let t = task_of(state_of(&mut p, &ev), tid);
            let v = cap.min(t.gi("finishNum") + 1);
            t.put("finishNum", v);
            save_player(&p);
        }
    });
}
