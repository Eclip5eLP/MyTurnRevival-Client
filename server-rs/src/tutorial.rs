//! The new-player tutorial (off while config.skip_tutorial): four scripted battles (Cfg_NewerLevel 1-4 against Cfg_ArenaNPC 9001-9004).
//! Progress = player.tutorials, one record per level reached: {tutorialID: level, num: tries}; a record for 5 ends the tutorial.
//!   request2201 {tutorialID} start/retry   response2202 (push) the result   request2203 Settings > Skip tutorial
use crate::admin::event;
use crate::awards::{grant, resolve_award};
use crate::battle::{abandon_battle, register_result_sender, start_battle, StartOpts};
use crate::cfg::{row, rows};
use crate::game::{on, Session};
use crate::jx::*;
use crate::players::{finish_tutorial_grant, load_player, save_player};
use crate::wgame;
use serde_json::{json, Value};
use std::rc::Rc;

pub const TUTORIAL_BATTLE: i64 = 4; // BattleType.PVPTutorial
const LEVELS: i64 = 4;

fn rec(p: &Value, id: i64) -> Option<&Value> { p.ga("tutorials").iter().find(|t| t.gi("tutorialID") == id) }
/// The level the player is on: the highest record 1..4 (none = 1), or 5 when the tutorial is done.
pub fn tutorial_level(p: &Value) -> i64 {
    for id in (1..=LEVELS + 1).rev() { if rec(p, id).is_some() { return id; } }
    1
}
pub fn in_tutorial(p: &Value) -> bool { rec(p, LEVELS + 1).is_none() }

/// The player as they play a level: Cfg_NewerLevel's heroes, equips and battle items in one deck (for this battle only).
fn level_record(p: &Value, level: i64) -> Value {
    let cfg = row("Cfg_NewerLevel_Json", level);
    let mut q = p.clone();
    let heroes: Vec<i64> = cfg.ga("lineUpHeroes").iter().map(int).collect();
    let equips: Vec<i64> = cfg.ga("lineUpEquips").iter().map(int).collect();
    let uid = q.gi("userId");
    let mut members: Vec<Value> = vec![];
    for (i, hero) in heroes.iter().enumerate() {
        let hc = row("Cfg_Hero_Json", *hero);
        if *hero == 0 || hc.is_null() { continue; }
        let uid_s = match q.ga("roles").iter().find(|x| x.gi("rolecfgid") == *hero) {
            Some(r) => r.gs("roleuid").to_string(),
            None => {
                let s = format!("{uid}_{hero}");
                let lv = { let l = hc.gi("initLevel"); if l != 0 { l } else { 1 } };
                q.arr_mut("roles").push(json!({ "roleuid": s, "rolecfgid": hero, "rolelv": lv, "skin": hero * 10, "skins": [hero * 10] }));
                s
            }
        };
        let equip_id = equips.get(i).copied().unwrap_or(0);
        if equip_id != 0 && !q.ga("equips").iter().any(|e| e.gi("equipId") == equip_id) { q.arr_mut("equips").push(json!({ "equipId": equip_id, "equipLv": 1 })); }
        members.push(json!({ "roleuid": uid_s, "equipId": equip_id, "talentId": 0 }));
    }
    let items: Vec<i64> = cfg.ga("lineUpItems").iter().map(int).collect();
    q.put("lineups", json!([{ "itype": 1, "lineupId": 0, "used": 1, "name": "", "members": members, "itemsid": items }]));
    q
}

fn result(p: &Value, fields: Value, level: Option<i64>) -> Value {
    let level = level.unwrap_or_else(|| tutorial_level(p));
    let mut r = json!({ "endType": 2, "res": 0, "tutorials": p.g("tutorials"), "awards": [], "packAwards": [], "battleCount": rec(p, level).map(|r| r.gi("num")).unwrap_or(0),
        "lups": p.g("lineups"), "showlogs": [], "skipType": 0 });
    if let Some(m) = fields.as_object() { for (k, v) in m { r.put(k, v.clone()); } }
    r
}

/// A level was played (won or lost): its reward, and the next level (after the last one: the normal starting deck).
fn win_level(p: &mut Value, level: i64) -> Vec<Value> {
    if rec(p, level + 1).is_some() { return vec![]; } // already won once (a replay pays nothing)
    let reward = row("Cfg_NewerLevel_Json", level).gi("certainReward");
    let awards = if reward != 0 { grant(p, &resolve_award(reward)) } else { vec![] };
    p.arr_mut("tutorials").push(json!({ "tutorialID": level + 1, "num": 0 }));
    if level >= LEVELS { finish_tutorial_grant(p); }
    awards
}

fn start_level(s: &Session, level: i64, hdr: &crate::game::Hdr) {
    let Some(mut p) = load_player(s.user_id.get()) else { return };
    let cur = tutorial_level(&p);
    if cur > LEVELS { // done already: answer with the finished state so the client goes to the lobby
        s.reply(2201, json!({ "tutorial": { "tutorialID": cur, "num": rec(&p, cur).map(|r| r.gi("num")).unwrap_or(0) } }), hdr);
        s.send(2202, result(&p, json!({ "skipType": 1 }), None));
        return;
    }
    let lv = (if level != 0 { level } else { cur }).max(1).min(cur); // never past the level reached
    if rec(&p, lv).is_none() { p.arr_mut("tutorials").push(json!({ "tutorialID": lv, "num": 0 })); }
    let tries = {
        let r = p.arr_mut("tutorials").iter_mut().find(|t| t.gi("tutorialID") == lv).unwrap();
        r.inc("num", 1.0);
        r.gi("num")
    };
    save_player(&p);
    abandon_battle(s.user_id.get()); // a reconnect restarts the level
    s.reply(2201, json!({ "tutorial": { "tutorialID": lv, "num": tries } }), hdr);
    wgame!("#{} tutorial level {lv} (try {tries}) for {}", s.id, p.gi("userId"));
    event("tutorial", p.gi("userId"), json!({ "level": lv, "try": tries }));
    let opts = StartOpts { prep: Some(Rc::new(move |x: &Value| level_record(x, lv))), tutorial: Some(lv), ..Default::default() };
    start_battle(&[crate::game::session_of(s.user_id.get()).unwrap()], TUTORIAL_BATTLE, None, opts);
}

pub fn register() {
    on(2201, |s, req, hdr| start_level(s, req.gi("tutorialID"), hdr));

    on(2203, |s, _req, hdr| {
        let p = load_player(s.user_id.get());
        s.reply(2203, json!({}), hdr);
        let Some(mut p) = p.filter(in_tutorial) else { return }; // only from inside the tutorial
        abandon_battle(s.user_id.get());
        let mut awards = vec![];
        for lv in tutorial_level(&p)..=LEVELS { awards.extend(win_level(&mut p, lv)); }
        save_player(&p);
        wgame!("#{} tutorial skipped by {}", s.id, p.gi("userId"));
        event("tutorial", p.gi("userId"), json!({ "skipped": true }));
        s.send(2202, result(&p, json!({ "skipType": 1, "awards": awards }), None));
    });

    register_result_sender(TUTORIAL_BATTLE, |s, user_id, won, level| {
        let Some(mut p) = load_player(user_id) else { return };
        // every level moves on, won or lost: the result screen shows the real outcome, the level's reward and the next record are given either way
        let awards = win_level(&mut p, level);
        save_player(&p);
        event("tutorial", p.gi("userId"), json!({ "level": level, "won": won }));
        s.send(2202, result(&p, json!({ "res": if won { 1 } else { 2 }, "awards": awards }), Some(level)));
    });
    let _ = rows;
}
