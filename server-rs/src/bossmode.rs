//! Boss battles: the mode around the fight (boss.rs). One boss per week (Monday 00:00 UTC, an endless rotation), BOSS_TRIES fights a day
//! with the player's current deck; the best single fight of the week is ranked. When the week is over its rewards go out by mail,
//! SETTLE_DELAY later so that fights still running at the reset count.
//! Messages (revival-only; schemas in proto/Revival.proto, client: Revival/BossWindow.cs and BossMode.cs):
//!   9140 {} -> the boss window; 9141 {} -> {err} fight ('' | 'tries' | 'busy' | 'deck'); push 9142 {score, best, record, rank, tries};
//!   9143 {} -> {nameKey, role, floor, color} for the lobby banner and the mode card.
use crate::awards::{ig, ItemGrant};
use crate::battle::*;
use crate::boss::{boss_def, boss_of_npc};
use crate::cfg::row;
use crate::economy::ITEM_CRYSTAL;
use crate::game::*;
use crate::guild::avatar_icons;
use crate::jx::*;
use crate::mail::send_mail_default;
use crate::names::shown_name;
use crate::players::{load_player, save_player};
use crate::schedule::EPOCH;
use crate::social_store::{save_store, store};
use crate::util::*;
use crate::{wgame, winfo, wwarn};
use serde_json::{json, Value};
use std::cell::RefCell;
use std::rc::Rc;

const NAME: &str = "boss";
const WEEK: i64 = 7 * 86400;
const SETTLE_DELAY: i64 = 3600;
const ROWS: usize = 100;
pub fn boss_tries() -> i64 { std::env::var("MT_BOSS_TRIES").ok().and_then(|v| v.parse::<i64>().ok()).filter(|x| *x != 0).unwrap_or(3) }
/// Order of the weekly bosses (boss.rs).
fn rotation() -> Vec<String> {
    match std::env::var("MT_BOSS") { Ok(b) if !b.is_empty() => vec![b], _ => ["bloodwitch", "warlord", "soulreaper", "ironlion", "fallenwings", "darkmoon"].iter().map(|x| x.to_string()).collect() }
}
const STAR_KEY: i64 = 120637;
const COSMIC_KEY: i64 = 120608;
/// Weekly rewards: up to this rank (the last one is everybody else who fought): (upTo, crystals, star, cosmic).
const REWARDS: [(i64, i64, i64, i64); 4] = [(1, 60, 3, 2), (3, 45, 3, 1), (10, 30, 2, 0), (i64::MAX, 15, 1, 0)];

fn db() -> Rc<RefCell<Value>> { store(NAME, || json!({ "weeks": {}, "tries": {} })) }
fn save() { save_store(NAME); }

pub fn week_of(t: i64) -> i64 { (t - EPOCH).div_euclid(WEEK) }
pub fn boss_of_week(w: i64) -> String { let r = rotation(); r[w.rem_euclid(r.len() as i64) as usize].clone() }
fn week_scores(w: i64) -> Vec<(i64, i64, i64)> { // (userId, score, at)
    db().borrow().g("weeks").g(&w.to_string()).g("scores").as_object().map(|o| o.iter().map(|(u, s)| (u.parse().unwrap_or(0), s.gi("score"), s.gi("at"))).collect()).unwrap_or_default()
}
/// Best first; the same damage: who dealt it first.
pub fn ranking(w: i64) -> Vec<(i64, i64)> {
    let mut l = week_scores(w);
    l.sort_by(|a, b| b.1.cmp(&a.1).then(a.2.cmp(&b.2)));
    l.into_iter().map(|x| (x.0, x.1)).collect()
}

fn tries_used(uid: i64) -> i64 {
    let d = db(); let d = d.borrow();
    let t = d.g("tries").g(&uid.to_string());
    if t.gs("day") == today() { t.gi("n") } else { 0 }
}
fn use_try(uid: i64) {
    let n = tries_used(uid) + 1;
    let d = db();
    d.borrow_mut().obj_mut("tries").put(&uid.to_string(), json!({ "day": today(), "n": n }));
    save();
}
fn tries_left(uid: i64) -> i64 { (boss_tries() - tries_used(uid)).max(0) }

fn look(id: &str) -> (String, String, String) {
    match boss_def(id) { Some(b) => (row("Cfg_ArenaNPC_Json", b.npc).gt("name_language"), b.role.to_string(), b.floor.to_string()), None => Default::default() }
}

/// A fight is over: keep it if it is the player's best of the week. Returns what the result screen shows.
pub fn record_score(uid: i64, boss: &str, score: i64, now: i64) -> Value {
    let mut w = week_of(now);
    // a fight from before the reset: last week's, as long as its rewards are not out (later it counts for nothing)
    if boss_of_week(w) != boss {
        w -= 1;
        let done = db().borrow().g("weeks").g(&w.to_string()).g("done").as_bool().unwrap_or(false);
        if boss_of_week(w) != boss || done { return json!({ "score": score, "best": 0, "record": 0, "rank": 0, "tries": tries_left(uid) }); }
    }
    let key = w.to_string();
    let best = {
        let d = db(); let d = d.borrow();
        d.g("weeks").g(&key).g("scores").g(&uid.to_string()).gi("score")
    };
    let record = score > best;
    if record {
        let dd = db();
        let mut d = dd.borrow_mut();
        let wk = d.obj_mut("weeks");
        if !wk.g(&key).is_object() { wk.put(&key, json!({ "boss": boss_of_week(w), "scores": {}, "paid": {} })); }
        wk.gm(&key).obj_mut("scores").put(&uid.to_string(), json!({ "score": score, "at": now }));
        drop(d);
        save();
    }
    let rank = ranking(w).iter().position(|r| r.0 == uid).map(|i| i as i64 + 1).unwrap_or(0);
    json!({ "score": score, "best": best.max(score), "record": if record { 1 } else { 0 }, "rank": rank, "tries": tries_left(uid) })
}

pub fn reward_of(rank: i64) -> Vec<ItemGrant> {
    let r = REWARDS.iter().find(|x| rank <= x.0).unwrap();
    [(ITEM_CRYSTAL, r.1), (STAR_KEY, r.2), (COSMIC_KEY, r.3)].iter().filter(|x| x.1 > 0).map(|x| ig(x.0, x.1)).collect()
}

/// Rewards of every finished week that still owes some. Each player is marked as paid once the mail is in their save.
pub fn settle(now: i64) {
    let keys: Vec<String> = db().borrow().g("weeks").as_object().map(|o| o.keys().cloned().collect()).unwrap_or_default();
    for key in keys {
        let k: i64 = key.parse().unwrap_or(0);
        let (done, boss) = { let d = db(); let d = d.borrow(); let w = d.g("weeks").g(&key); (w.g("done").as_bool().unwrap_or(false), w.gt("boss")) };
        if done || now < EPOCH + (k + 1) * WEEK + SETTLE_DELAY { continue; }
        let list = ranking(k);
        let (name_key, _, _) = look(&boss);
        let en = text(row("Cfg_Language_Json", &name_key).g("en"));
        let name = if en.is_empty() { "the boss".to_string() } else { en };
        for (i, (uid, score)) in list.iter().enumerate() {
            let paid = db().borrow().g("weeks").g(&key).g("paid").gi(&uid.to_string());
            if paid != 0 { continue; }
            if let Some(mut p) = load_player(*uid) {
                send_mail_default(&mut p, "Weekly Boss rewards",
                    &format!("The fight against {name} is over!\nYou came in rank {} of {} with {score} damage. Here is your reward. A new week has started, good luck!", i + 1, list.len()), &reward_of(i as i64 + 1));
                save_player(&p);
            }
            { let dd = db(); dd.borrow_mut().gm("weeks").gm(&key).obj_mut("paid").put(&uid.to_string(), i as i64 + 1); }
            save();
        }
        {
            let d = db();
            let mut d = d.borrow_mut();
            d.gm("weeks").gm(&key).put("done", true);
            let old: Vec<String> = d.g("weeks").as_object().map(|o| o.keys().filter(|x| x.parse::<i64>().unwrap_or(0) < k - 8).cloned().collect()).unwrap_or_default();
            if let Some(m) = d.gm("weeks").as_object_mut() { for o in old { m.shift_remove(&o); } }
        }
        save();
        winfo!("boss week {} ({}): rewards sent to {} player(s)", k, boss, list.len());
    }
}

pub fn register() {
    on(9140, |s, _req, hdr| {
        let uid = s.user_id.get();
        let w = week_of(now_sec());
        let id = boss_of_week(w);
        let list = ranking(w);
        let mine = list.iter().position(|r| r.0 == uid);
        let rows: Vec<Value> = list.iter().take(ROWS).enumerate().map(|(i, r)| {
            let p = load_player(r.0);
            let (a, f) = avatar_icons(p.as_ref());
            json!({ "rank": i + 1, "userId": r.0, "name": p.as_ref().map(|p| shown_name(r.0, p.gs("nickname"), Some(p))).unwrap_or_default(), "score": r.1, "avatarIcon": a, "frameIcon": f })
        }).collect();
        let (nk, role, floor) = look(&id);
        s.send_with(9140, json!({ "boss": id, "nameKey": nk, "role": role, "floor": floor, "endTime": EPOCH + (w + 1) * WEEK, "tries": tries_left(uid), "maxTries": boss_tries(),
            "best": mine.map(|i| list[i].1).unwrap_or(0), "rank": mine.map(|i| i as i64 + 1).unwrap_or(0), "players": list.len(), "rows": rows }), SendOpts::uid(hdr));
    });
    on(9141, |s, _req, hdr| {
        let uid = s.user_id.get();
        let p = load_player(uid);
        let err = match &p {
            None => "deck",
            Some(p) => {
                let lineup = p.ga("lineups").iter().find(|l| l.gi("used") == 1 && l.gi("itype") == 1).or_else(|| p.ga("lineups").first());
                let have = lineup.map(|l| l.ga("members").iter().filter(|m| p.ga("roles").iter().any(|r| r.gs("roleuid") == m.gs("roleuid"))).count()).unwrap_or(0);
                if have < 4 { "deck" } else if battle_type_of(uid) != 0 { "busy" } else if tries_left(uid) <= 0 { "tries" } else { "" }
            }
        };
        s.send_with(9141, json!({ "err": err }), SendOpts::uid(hdr));
        if !err.is_empty() { return; }
        leave_queue(uid);
        use_try(uid);
        start_battle(&[s.clone()], ACTIVITY_BATTLE, None, StartOpts { boss: Some(boss_of_week(week_of(now_sec()))), ..Default::default() });
    });
    on(9143, |s, _req, hdr| {
        let id = boss_of_week(week_of(now_sec()));
        let (nk, role, floor) = look(&id);
        s.send_with(9143, json!({ "nameKey": nk, "role": role, "floor": floor, "color": boss_def(&id).map(|b| b.color).unwrap_or("") }), SendOpts::uid(hdr));
    });

    add_battle_end_hook(|info| {
        let Some(boss) = info.teams.iter().find(|t| t.user_id == 0) else { return };
        let id = if info.battle_type == ACTIVITY_BATTLE { boss_of_npc(num(&Value::from(boss.team.gt("teamid"))) as i64) } else { "" };
        let Some(player) = info.teams.iter().find(|t| t.user_id != 0) else { return };
        if id.is_empty() { return; }
        let score: f64 = boss.team.ga("cells").iter().map(|c| num(c.g("taken"))).sum();
        let res = record_score(player.user_id, id, score as i64, now_sec());
        wgame!("boss {}: {} {} damage, best {}, rank {}", id, player.user_id, score, res.gi("best"), res.gi("rank"));
        if let Some(s) = session_of(player.user_id) { s.send(9142, res); }
    });

    settle(now_sec());
    let t = set_interval(60_000, || crate::util::guarded("boss rewards", || settle(now_sec())));
    std::mem::forget(t);
}
