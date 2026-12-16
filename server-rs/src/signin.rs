//! M4 daily sign-in (Cfg_SignInReward; Base.signData at login, request2505 to claim; behind signInAwardSwitch).
//! Sections 1 and 2 are the first two weeks (7 days each, once); section 3 "Daily Check-in" then repeats.
use crate::awards::{choice_select_id, grant, resolve_award, select_option, ItemGrant};
use crate::battle::add_battle_end_hook;
use crate::cfg::rows as cfg_rows;
use crate::events::{claim_event_task, common_activities, is_common_event};
use crate::game::{on, SendOpts};
use crate::glowspar::{claim_glowspar, magic_limbec_msg, GLOWSPAR_EVENT, GLOWSPAR_TASK};
use crate::jx::*;
use crate::players::{load_player, save_player};
use crate::proto::any_of;
use crate::util::{now_ms, set_timeout, today};
use crate::winfo;
use serde_json::{json, Value};
use std::cell::RefCell;
use std::collections::HashMap;

const LAST_SECTION: i64 = 3;

fn state_of(p: &mut Value) -> &mut Value {
    if !p.g("signIn").is_object() { p.put("signIn", json!({ "section": 1, "day": 0, "last": "" })); }
    p.get_mut("signIn").unwrap()
}

fn sec_rows(section: i64) -> Vec<Value> {
    let mut v: Vec<Value> = cfg_rows("Cfg_SignInReward_Json").into_iter().filter(|r| r.gi("section") == section).collect();
    v.sort_by(|a, b| a.gf("signInDays").partial_cmp(&b.gf("signInDays")).unwrap_or(std::cmp::Ordering::Equal));
    v
}

struct Cur { row: Option<Value>, section: i64, day: i64, signed: bool }

/// The row to claim next (or the one claimed today).
fn current(p: &mut Value) -> Cur {
    let st = state_of(p).clone();
    let signed = st.gs("last") == today();
    let mut section = st.gi("section");
    let mut day = if signed { st.gi("day") } else { st.gi("day") + 1 };
    if !signed && day > sec_rows(section).len() as i64 {
        section = (section + 1).min(LAST_SECTION); // the next week; the last one starts over
        day = 1;
    }
    let row = if day >= 1 { sec_rows(section).get((day - 1) as usize).cloned() } else { None };
    Cur { row, section, day, signed }
}

/// One-time repair (login): sign-in days that gave the unopenable choice box itself.
pub fn repair_sign_in_boxes(p: &mut Value) {
    if p.gb("signInBoxRepair") { return; }
    p.put("signInBoxRepair", 1);
    let st = state_of(p).clone();
    let day = st.gi("day");
    let Some(row) = (if day >= 1 { sec_rows(st.gi("section")).get((day - 1) as usize).cloned() } else { None }) else { return };
    let Some(boxg) = resolve_award(row.gi("award")).into_iter().find(|g| choice_select_id(g.item_id) != 0) else { return };
    let held = p.ga("items").iter().any(|i| i.gi("itemid") == boxg.item_id && i.gi("itemnum") >= boxg.num);
    if !held { return; }
    if let Some(i) = p.get_mut("items").and_then(|i| i.as_array_mut()).and_then(|is| is.iter_mut().find(|i| i.gi("itemid") == boxg.item_id)) { i.inc("itemnum", -(boxg.num as f64)); }
    let kept: Vec<Value> = p.ga("items").iter().filter(|i| i.gi("itemnum") > 0).cloned().collect();
    p.put("items", Value::Array(kept));
    let s = state_of(p);
    s.put("day", st.gi("day") - 1); s.put("last", "");
    winfo!("user {}: sign-in day {} gave choice box {}; taken back, the day can be claimed again", p.gi("userId"), st.gi("day"), boxg.item_id);
}

/// Base.signData
pub fn sign_data_msg(p: &mut Value) -> Value {
    let c = current(p);
    json!({ "signId": c.row.as_ref().map(|r| r.gi("id")).unwrap_or(0), "isSign": c.signed, "section": c.section })
}

/// response2506 {activitys: eventId -> Any}.
pub fn activities_msg(p: &mut Value) -> Value {
    let mut acts = Obj::new();
    for (id, body) in common_activities(p) { acts.insert(id, any_of("CommonActivity", &body)); }
    acts.insert("1".into(), any_of("SignStats", &sign_data_msg(p)));
    acts.insert(GLOWSPAR_EVENT.to_string(), any_of("MagicLimbec", &magic_limbec_msg(p)));
    json!({ "activitys": Value::Object(js_order(acts)) })
}

thread_local! { static BATTLE_ENDED: RefCell<HashMap<i64, i64>> = RefCell::new(HashMap::new()); }

/// Claim today's sign-in row; None when already claimed (or signId is not today's).
pub fn claim(p: &mut Value, sign_id: i64, pick_id: i64) -> Option<Vec<Value>> {
    let c = current(p);
    let row = c.row.clone()?;
    if c.signed || (sign_id != 0 && sign_id != row.gi("id")) { return None; }
    let mut items = resolve_award(row.gi("award"));
    let boxg = items.iter().position(|g| choice_select_id(g.item_id) != 0);
    if let Some(bi) = boxg {
        let b = items[bi];
        let pick = select_option(choice_select_id(b.item_id), pick_id, Some(p))?;
        items.remove(bi);
        items.push(ItemGrant { item_id: pick.item_id, num: pick.num * b.num });
    } else {
        let pick = if pick_id != 0 { select_option(row.gi("award"), pick_id, None) } else { None };
        if let Some(pk) = pick { items.push(pk); }
    }
    let st = state_of(p);
    st.put("section", c.section); st.put("day", c.day); st.put("last", today());
    let awards = grant(p, &items);
    save_player(p);
    Some(awards)
}

pub fn register() {
    add_battle_end_hook(|info| { for t in &info.teams { BATTLE_ENDED.with(|m| m.borrow_mut().insert(t.user_id, now_ms())); } });
    // request2506 (UIMainActiveDialog on enter): the open activities.
    on(2506, |s, _req, hdr| {
        let uid = s.user_id.get();
        let mut p = load_player(uid);
        let msg = match p.as_mut() { Some(p) => activities_msg(p), None => json!({ "activitys": {} }) };
        // Right after a battle, answer a bit later (the client's page list may not be set up yet).
        let recent = now_ms() - BATTLE_ENDED.with(|m| m.borrow().get(&uid).copied().unwrap_or(0)) < 60_000;
        let found = p.is_some();
        let (s2, hdr2) = (s.clone(), hdr.clone());
        let send = move || s2.send_with(2506, msg, SendOpts { uid: Some(hdr2.uid.clone()), errcode: if found { 0 } else { 1 } });
        if recent { set_timeout(600, send); } else { send(); }
        if let Some(p) = p { save_player(&p); }
    });
    // request2505 {signId, itemId}: claim today's reward.
    on(2505, |s, req, hdr| {
        let p = load_player(s.user_id.get());
        let Some(mut p) = p else { return s.send_with(2505, json!({ "signData": {}, "awards": [] }), SendOpts::err(hdr, 1)) };
        match claim(&mut p, req.gi("signId"), req.gi("itemId")) {
            None => { let sd = sign_data_msg(&mut p); s.send_with(2505, json!({ "signData": sd, "awards": [] }), SendOpts::err(hdr, 1)) }
            Some(awards) => { let sd = sign_data_msg(&mut p); s.reply(2505, json!({ "signData": sd, "awards": awards, "magicItemId": 0, "showAwards": [] }), hdr) }
        }
    });
    // request2507 {activityId, taskId, selectId}
    on(2507, |s, req, hdr| {
        let (aid, tid, sel) = (req.gi("activityId"), req.gi("taskId"), req.gi("selectId"));
        let p = load_player(s.user_id.get());
        let Some(mut p) = p else { return s.send_with(2507, json!({ "activityId": aid, "taskId": tid }), SendOpts::err(hdr, 1)) };
        if aid == GLOWSPAR_EVENT {
            // Glowspar's daily claim is a real task activity
            let Some(awards) = claim_glowspar(&mut p) else { return s.send_with(2507, json!({ "activityId": GLOWSPAR_EVENT, "taskId": GLOWSPAR_TASK }), SendOpts::err(hdr, 1)) };
            save_player(&p);
            s.reply(2507, json!({ "activityId": GLOWSPAR_EVENT, "taskId": GLOWSPAR_TASK, "awardsResult": { "awards": awards } }), hdr);
            return s.send(2506, activities_msg(&mut p));
        }
        if is_common_event(aid) {
            let Some(awards) = claim_event_task(&mut p, aid, tid, sel) else { return s.send_with(2507, json!({ "activityId": aid, "taskId": tid }), SendOpts::err(hdr, 1)) };
            save_player(&p);
            s.reply(2507, json!({ "activityId": aid, "taskId": tid, "awardsResult": { "awards": awards } }), hdr);
            return s.send(2506, activities_msg(&mut p));
        }
        if aid != 1 { return s.send_with(2507, json!({ "activityId": aid, "taskId": tid }), SendOpts::err(hdr, 1)); }
        if current(&mut p).signed { return s.send(2506, activities_msg(&mut p)); } // a second tap on a slow connection: no error
        let awards = claim(&mut p, 0, sel);
        let sd = sign_data_msg(&mut p);
        s.send_with(2505, json!({ "signData": sd, "awards": awards.clone().unwrap_or_default(), "magicItemId": 0, "showAwards": [] }), SendOpts { uid: None, errcode: if awards.is_some() { 0 } else { 1 } });
        s.send(2506, activities_msg(&mut p));
    });
}
