//! Guilds (revival feature). Rules: up to 50 members; roles leader (2), officers (1), members (0). The first guild a player creates is
//! free, every later one costs economy.json guilds.createCost crystals. Joining by level or application (3 days, 5 open max).
//! Activity: guild tasks (3 daily + 3 weekly per guild and period) pay guild cheese which fills the weekly and monthly chests;
//! a full chest is claimable by every member who gave cheese, until 7 days after its period ended. Ranking by members' Ranked
//! points or by wins. Messages 9120-9139 (schemas in proto/Revival.proto). Errors are short strings (err), the client words them.
use crate::admin::event;
use crate::arena::{rank_of, PEAK, RANKED, STANDARD};
use crate::awards::{grant, is_released, resolve_award, ItemGrant};
use crate::battle::add_battle_end_hook;
use crate::cfg::{row, rows, rows_shared};
use crate::circle::{add_guild_post_hook, redirect_battle_share, set_circle_guild_lookup, set_guild_view, share_battle_to_guild};
use crate::economy::{economy, ITEM_CRYSTAL};
use crate::game::{on, session_of};
use crate::jx::*;
use crate::lobby::add_profile_hook;
use crate::names::{clean_name, shown_name};
use crate::players::{add_item, load_player, save_player};
use crate::social_store::{clean_text, save_store, store};
use crate::tasks::{add_progress_hook, task_matches, TaskEvent};
use crate::util::*;
use crate::winfo;
use chrono::{Datelike, TimeZone, Utc};
use rand::seq::SliceRandom;
use rand::Rng;
use serde_json::{json, Value};
use std::cell::RefCell;
use std::collections::HashMap;

pub const MAX_MEMBERS: usize = 50;
const APP_DAYS: i64 = 3;
const MAX_APPS: usize = 5;
const CLAIM_DAYS: i64 = 7;
pub const EMBLEMS: i64 = 13;
pub const TINTS: i64 = 8;
const LEADER: i64 = 2;
const OFFICER: i64 = 1;
const MEMBER: i64 = 0;
const BROWSE_COUNT: usize = 10;
const DAY: i64 = 86400;
const NAME: &str = "guilds";

/// A guild icon = tint * 100 + emblem: emblems 1..EMBLEMS, tints 0..TINTS-1.
pub fn clean_icon(v: &Value) -> i64 {
    let x = int(v);
    let (emblem, tint) = (x % 100, x.div_euclid(100));
    (if (0..TINTS).contains(&tint) { tint } else { 0 }) * 100 + if (1..=EMBLEMS).contains(&emblem) { emblem } else { 1 }
}

// ---- settings
fn chest_cfg(over: &Value, base: Value) -> Value {
    let mut b = base;
    if let Some(o) = over.as_object() { for (k, v) in o { b.put(k, v.clone()); } }
    b
}
/// {createCost, minMembers, inactiveLeaderDays, week:{perMember,rewards,cosmeticChance}, month:{...}}
pub fn guild_cfg() -> Value {
    let e = economy();
    let g = e.g("guilds");
    let mut c = json!({
        "createCost": 100, "minMembers": 10, "inactiveLeaderDays": 0,
        "week": { "perMember": 60, "rewards": [{ "itemId": 120600, "num": 1500 }, { "itemId": 120601, "num": 30 }, { "itemId": 120637, "num": 5 }, { "itemId": 120608, "num": 1 }], "cosmeticChance": 0.1 },
        "month": { "perMember": 240, "rewards": [{ "itemId": 120600, "num": 4500 }, { "itemId": 120601, "num": 80 }, { "itemId": 120637, "num": 10 }, { "itemId": 120608, "num": 5 }], "cosmeticChance": 0.75 },
    });
    if let Some(o) = g.as_object() {
        for (k, v) in o {
            if k == "week" || k == "month" { let base = c.g(k).clone(); c.put(k, chest_cfg(v, base)); } else { c.put(k, v.clone()); }
        }
    }
    c
}

// ---- periods
fn dt(t: i64) -> chrono::DateTime<Utc> { Utc.timestamp_opt(t, 0).unwrap() }
pub fn day_key(t: i64) -> String { dt(t).format("%Y-%m-%d").to_string() }
/// Monday (UTC) of the week of t, as YYYY-MM-DD.
pub fn week_key(t: i64) -> String {
    let d = dt(t);
    (d - chrono::Duration::days(d.weekday().num_days_from_monday() as i64)).format("%Y-%m-%d").to_string()
}
pub fn month_key(t: i64) -> String { dt(t).format("%Y-%m").to_string() }
fn key_start(k: &str) -> i64 {
    let s = if k.len() == 7 { format!("{k}-01") } else { k.to_string() };
    chrono::NaiveDate::parse_from_str(&s, "%Y-%m-%d").ok().map(|d| d.and_hms_opt(0, 0, 0).unwrap().and_utc().timestamp()).unwrap_or(0)
}
pub fn period_end(ty: &str, key: &str) -> i64 {
    if ty == "week" { return key_start(key) + 7 * DAY; }
    let d = dt(key_start(key));
    let (y, m) = if d.month() == 12 { (d.year() + 1, 1) } else { (d.year(), d.month() + 1) };
    Utc.with_ymd_and_hms(y, m, 1, 0, 0, 0).unwrap().timestamp()
}
fn current_key(ty: &str, t: i64) -> String { if ty == "week" { week_key(t) } else { month_key(t) } }

// ---- data
fn db() -> std::rc::Rc<RefCell<Value>> { store(NAME, || json!({ "next": 1, "guilds": {} })) }
pub fn save_guilds() { save_store(NAME); }
pub fn guild_by_id(id: i64) -> Option<Value> { let d = db(); let d = d.borrow(); let g = d.g("guilds").g(&id.to_string()); if g.is_null() { None } else { Some(g.clone()) } }
/// Write a guild (changed by the caller) back into the store.
pub(crate) fn put_guild_for_test(g: &Value) { put_guild(g) }
fn put_guild(g: &Value) { db().borrow_mut().obj_mut("guilds").put(&g.gi("id").to_string(), g.clone()); }
fn del_guild(id: i64) { if let Some(m) = db().borrow_mut().obj_mut("guilds").as_object_mut() { m.shift_remove(&id.to_string()); } }
fn all_guilds() -> Vec<Value> { db().borrow().g("guilds").as_object().map(|o| o.values().cloned().collect()).unwrap_or_default() }

fn member_ids(g: &Value) -> Vec<i64> { g.go("members").map(|m| m.keys().filter_map(|k| k.parse().ok()).collect()).unwrap_or_default() }
fn role_of(g: &Value, uid: i64) -> i64 { let m = g.g("members").g(&uid.to_string()); if m.is_null() { -1 } else { m.gi("role") } }
fn leader_of(g: &Value) -> i64 { member_ids(g).into_iter().find(|u| role_of(g, *u) == LEADER).unwrap_or(0) }
fn same_name(a: &str, b: &str) -> bool { a.trim().to_lowercase() == b.trim().to_lowercase() }
fn set_role(g: &mut Value, uid: i64, role: i64) { g.obj_mut("members").obj_mut(&uid.to_string()).put("role", role); }

/// The per-player part (player.guild): {id, created, claims:{week,month,weekGuild,monthGuild}, tasks:{day,week}}
pub fn pg(p: &mut Value) -> &mut Value {
    let g = p.obj_mut("guild");
    if !g.has("id") { g.put("id", 0); }
    if !g.has("created") { g.put("created", 0); }
    g.obj_mut("claims");
    g
}
/// The player's guild (a clone: write changes back with put_guild); clears the id when the guild is gone or the player removed.
pub fn guild_of(p: &mut Value) -> Option<Value> {
    let uid = p.gi("userId");
    let gid = pg(p).gi("id");
    let gu = if gid != 0 { guild_by_id(gid) } else { None };
    if gid != 0 && gu.as_ref().map(|g| role_of(g, uid) < 0).unwrap_or(true) { pg(p).put("id", 0); return None; }
    gu
}

// ---- chests
fn chest_target(g: &Value, ty: &str) -> i64 {
    let c = guild_cfg();
    c.g(ty).gi("perMember") * c.gi("minMembers").max(member_ids(g).len() as i64)
}
/// The chest of the current period (rolled over when the period changed; the previous one is kept for claiming). Returns its index.
fn chest_idx(g: &mut Value, ty: &str, t: i64) -> usize {
    let key = current_key(ty, t);
    let list = g.obj_mut("chests").arr_mut(ty);
    let mut idx = list.iter().position(|x| x.gs("period") == key);
    if idx.is_none() {
        list.push(json!({ "period": key, "cheese": 0, "target": 0, "fullAt": 0, "by": {} }));
        list.sort_by_key(|a| key_start(a.gs("period")));
        while list.len() > 2 { list.remove(0); }
        idx = list.iter().position(|x| x.gs("period") == key);
    }
    let i = idx.unwrap();
    let full = list[i].gi("fullAt") != 0;
    if !full { let tg = chest_target(g, ty); g.obj_mut("chests").arr_mut(ty)[i].put("target", tg); }
    i
}
fn current_chest(g: &mut Value, ty: &str, t: i64) -> Value { let i = chest_idx(g, ty, t); g.g("chests").g(ty).as_array().unwrap()[i].clone() }
/// Guild cheese from a member: both chests fill.
pub fn add_cheese(g: &mut Value, uid: i64, amount: i64, t: i64) {
    if amount <= 0 { return; }
    for ty in ["week", "month"] {
        let i = chest_idx(g, ty, t);
        let c = &mut g.obj_mut("chests").arr_mut(ty)[i];
        c.inc("cheese", amount as f64);
        c.obj_mut("by").inc(&uid.to_string(), amount as f64);
        if c.gi("fullAt") == 0 && c.gi("cheese") >= c.gi("target") { c.put("fullAt", t); }
    }
}
/// The guild a chest of this type and period was claimed in by the player, or None (saves from before `claimed` too). `claims` only holds
/// the latest claim: last week's chest (claimable 7 days longer) and this week's took turns being "not claimed" (live 2026-12-14).
fn claimed_in(p: &mut Value, ty: &str, period: &str) -> Option<i64> {
    let pgx = pg(p);
    if pgx.g("claimed").is_object() {
        let v = pgx.g("claimed").g(&format!("{ty}:{period}"));
        return if v.is_null() { None } else { Some(int(v)) };
    }
    // a save from before `claimed`: only the latest claim is known, and the exploit took turns between two chests, so every period up to
    // it counts as claimed (a chest skipped back then cannot be claimed late; it expires within 7 days anyway)
    let last = pgx.g("claims").gs(ty);
    if !last.is_empty() && key_start(period) <= key_start(last) { Some(pgx.g("claims").gi(&format!("{ty}Guild"))) } else { None }
}
/// 0 filling, 1 claimable, 2 claimed, 3 not for you, 4 expired.
fn chest_state(g: &Value, p: &mut Value, ty: &str, c: &Value, t: i64) -> i64 {
    let uid = p.gi("userId");
    let where_ = claimed_in(p, ty, c.gs("period"));
    let claimed = where_.is_some();
    if claimed && where_ == Some(g.gi("id")) { return 2; }
    if c.gi("fullAt") == 0 { return if t >= period_end(ty, c.gs("period")) { 4 } else { 0 }; }
    if t >= period_end(ty, c.gs("period")) + CLAIM_DAYS * DAY { return 4; }
    if claimed || c.g("by").gi(&uid.to_string()) <= 0 { return 3; }
    1
}
fn chests_msg(g: &mut Value, p: &mut Value, t: i64) -> Vec<Value> {
    let mut out = vec![];
    let uid = p.gi("userId");
    for ty in ["week", "month"] {
        let cur = current_chest(g, ty, t);
        let list: Vec<Value> = g.g("chests").g(ty).as_array().cloned().unwrap_or_default();
        for c in &list {
            let state = chest_state(g, p, ty, c, t);
            if c.gs("period") != cur.gs("period") && state != 1 { continue; } // a past chest is only shown while it can be claimed
            out.push(json!({ "type": if ty == "week" { 1 } else { 2 }, "period": c.g("period"), "cheese": c.g("cheese"), "target": c.g("target"),
                "endTime": period_end(ty, c.gs("period")), "full": if c.gi("fullAt") != 0 { 1 } else { 0 }, "mine": c.g("by").gi(&uid.to_string()), "state": state,
                "claimUntil": period_end(ty, c.gs("period")) + CLAIM_DAYS * DAY }));
        }
    }
    out
}

/// A cosmetic the player doesn't own yet from the collection shop's random pool (Cfg_Shop shopType 2), or None.
pub fn random_cosmetic(p: &Value) -> Option<ItemGrant> {
    let owned: std::collections::HashSet<i64> = p.ga("items").iter().filter(|x| x.gi("itemnum") > 0).map(|x| x.gi("itemid")).collect();
    let mut pool: Vec<ItemGrant> = vec![];
    for r in rows_shared("Cfg_Shop_Json") {
        if r.gi("shopType") != 2 || r.gi("needConNum") >= 999_999_999 { continue; }
        for id in r.ga("commonAwardIds").iter().chain(r.ga("specialAwardIds").iter()) {
            for it in resolve_award(int(id)) {
                if it.item_id != 0 && is_released(it.item_id) && !owned.contains(&it.item_id) && !pool.iter().any(|x| x.item_id == it.item_id) {
                    pool.push(ItemGrant { item_id: it.item_id, num: 1 });
                }
            }
        }
    }
    if pool.is_empty() { None } else { let i = rand::thread_rng().gen_range(0..pool.len()); Some(pool[i]) }
}

pub fn claim_chest(p: &mut Value, type_num: i64, period: &str, t: i64) -> Result<Vec<ItemGrant>, String> {
    let Some(mut g) = guild_of(p) else { return Err("not_member".into()) };
    let ty = if type_num == 2 { "month" } else { "week" };
    current_chest(&mut g, ty, t);
    put_guild(&g);
    let Some(c) = g.g("chests").g(ty).as_array().unwrap().iter().find(|x| x.gs("period") == period).cloned() else { return Err("not_found".into()) };
    match chest_state(&g, p, ty, &c, t) {
        0 => return Err("not_full".into()),
        2 => return Err("claimed".into()),
        4 => return Err("expired".into()),
        3 => return Err(if claimed_in(p, ty, c.gs("period")).is_some() { "claimed_elsewhere" } else { "no_cheese" }.into()),
        _ => {}
    }
    let cfg = guild_cfg();
    let cfg = cfg.g(ty);
    let mut items: Vec<ItemGrant> = cfg.ga("rewards").iter().map(ItemGrant::from_value).collect();
    if rand::thread_rng().gen::<f64>() < cfg.gf("cosmeticChance") { if let Some(cos) = random_cosmetic(p) { items.push(cos); } }
    let gid = g.gi("id");
    if !pg(p).g("claimed").is_object() { // first claim since `claimed` exists: write down what the old fields imply, for both types
        let mut known: Vec<(String, i64)> = vec![];
        for t2 in ["week", "month"] {
            for x in g.g("chests").g(t2).as_array().cloned().unwrap_or_default() {
                if let Some(w) = claimed_in(p, t2, x.gs("period")) { known.push((format!("{t2}:{}", x.gs("period")), w)); }
            }
            let last = pg(p).g("claims").gs(t2).to_string();
            if !last.is_empty() { let w = pg(p).g("claims").gi(&format!("{t2}Guild")); known.push((format!("{t2}:{last}"), w)); }
        }
        let m = pg(p).obj_mut("claimed");
        for (k, w) in known { m.put(&k, w); }
    }
    let pgx = pg(p);
    { let claims = pgx.obj_mut("claims"); claims.put(ty, c.gs("period")); claims.put(&format!("{ty}Guild"), gid); }
    pgx.obj_mut("claimed").put(&format!("{ty}:{}", c.gs("period")), gid);
    // drop claims older than any chest that can still be claimed (a month and its 7 claim days at most)
    let stale: Vec<String> = pgx.g("claimed").as_object().map(|o| o.keys().filter(|k| key_start(&k[k.find(':').map(|i| i + 1).unwrap_or(0)..]) < t - 70 * DAY).cloned().collect()).unwrap_or_default();
    if let Some(m) = pgx.obj_mut("claimed").as_object_mut() { for k in stale { m.shift_remove(&k); } }
    Ok(items)
}

// ---- tasks
/// Guild-only task condition: a post on the guild board.
pub const GUILD_POST: i64 = 901;
pub(crate) struct TaskDef { pub id: i64, pub day: bool, pub con_type: i64, pub target: i64, pub para: i64, pub mods: &'static str, pub cheese: i64 }
/// Battles that count: Standard and Ranked (5), Draft (6, and 7 = the Draft card).
const MODES: &str = "5;6;7";
const fn td(id: i64, day: bool, con_type: i64, target: i64, para: i64, mods: &'static str, cheese: i64) -> TaskDef { TaskDef { id, day, con_type, target, para, mods, cheese } }
pub(crate) const GUILD_TASKS: [TaskDef; 14] = [
    td(1, true, 13, 3, 0, MODES, 20), td(2, true, 13, 2, 1, MODES, 30), td(3, true, 7, 2000, 0, MODES, 20), td(4, true, 9, 800, 0, MODES, 20),
    td(5, true, 1, 6, 0, MODES, 20), td(6, true, 8, 600, 0, MODES, 20), td(7, true, 103, 1, 0, "", 10), td(8, true, GUILD_POST, 1, 0, "", 10),
    td(101, false, 13, 15, 1, MODES, 120), td(102, false, 13, 25, 0, MODES, 100), td(103, false, 7, 5000, 0, MODES, 100), td(104, false, 1, 50, 0, MODES, 100),
    td(105, false, 12, 10, 0, "", 80), td(106, false, 9, 5000, 0, MODES, 100),
];
const TASKS_PER_PERIOD: usize = 3;
fn task_def(id: i64) -> Option<&'static TaskDef> { GUILD_TASKS.iter().find(|x| x.id == id) }

/// The guild's tasks of a period: the same 3 for everyone in the guild (seeded by guild and period).
fn roll_tasks(guild_id: i64, day: bool, key: &str) -> Vec<i64> {
    let pool: Vec<i64> = GUILD_TASKS.iter().filter(|x| x.day == day).map(|x| x.id).collect();
    let mut seed: u64 = 0;
    for ch in format!("{guild_id}:{key}").encode_utf16() { seed = (seed * 31 + ch as u64) & 0xffff_ffff; }
    let mut out: Vec<i64> = vec![];
    while out.len() < TASKS_PER_PERIOD.min(pool.len()) {
        // JS float arithmetic: seed * 1103515245 loses precision above 2^53, so use f64 like the original
        let v = (seed as f64) * 1103515245.0 + 12345.0;
        seed = (v % 4294967296.0) as u64;
        let r = seed as f64 / 4294967296.0;
        let id = pool[(r * pool.len() as f64).floor() as usize];
        if !out.contains(&id) { out.push(id); }
    }
    out
}
fn task_set<'a>(p: &'a mut Value, gid: i64, period: &str, t: i64) -> &'a mut Value {
    let day = period == "day";
    let key = if day { day_key(t) } else { week_key(t) };
    let tasks = pg(p).obj_mut("tasks");
    let stale = { let s = tasks.g(period); s.is_null() || s.gs("key") != key || s.gi("guild") != gid };
    if stale {
        let list: Vec<Value> = roll_tasks(gid, day, &key).into_iter().map(|id| json!({ "id": id, "step": 0, "claimed": false })).collect();
        tasks.put(period, json!({ "key": key, "guild": gid, "list": list }));
    }
    let s = tasks.gm(period);
    // "log in" (conType 103): every caller is a player who is in the game, so being here is the login.
    for x in s.arr_mut("list").iter_mut() {
        if let Some(d) = task_def(x.gi("id")) { if d.con_type == 103 && !x.gb("claimed") { x.put("step", d.target); } }
    }
    s
}
/// tasks.rs progress hook: every running guild task of this condition type.
pub fn guild_task_progress(p: &mut Value, con_type: i64, amount: i64, ev: &TaskEvent) {
    let Some(g) = guild_of(p) else { return };
    if amount <= 0 { return; }
    let gid = g.gi("id");
    for period in ["day", "week"] {
        for x in task_set(p, gid, period, now_sec()).arr_mut("list").iter_mut() {
            let Some(d) = task_def(x.gi("id")) else { continue };
            if x.gb("claimed") || d.con_type != con_type || x.gi("step") >= d.target { continue; }
            if !task_matches(&json!({ "conType": d.con_type, "conPara1": d.target, "conPara3": d.para, "mods": d.mods }), ev) { continue; }
            let s = (x.gi("step") + amount).min(d.target);
            x.put("step", s);
        }
    }
}
fn tasks_msg(p: &mut Value, gid: i64, t: i64) -> Vec<Value> {
    let mut out = vec![];
    for period in ["day", "week"] {
        for x in task_set(p, gid, period, t).arr_mut("list").iter() {
            let d = task_def(x.gi("id")).unwrap();
            out.push(json!({ "id": x.g("id"), "period": if period == "day" { 1 } else { 2 }, "kind": d.con_type, "target": d.target, "step": x.gi("step").min(d.target),
                "cheese": d.cheese, "claimed": if x.gb("claimed") { 1 } else { 0 }, "para": d.para }));
        }
    }
    out
}
pub fn claim_task(p: &mut Value, id: i64, t: i64) -> Result<i64, String> {
    let Some(mut g) = guild_of(p) else { return Err("not_member".into()) };
    let Some(d) = task_def(id) else { return Err("not_found".into()) };
    let uid = p.gi("userId");
    let set = task_set(p, g.gi("id"), if d.day { "day" } else { "week" }, t);
    let Some(x) = set.arr_mut("list").iter_mut().find(|y| y.gi("id") == id) else { return Err("not_found".into()) };
    if x.gb("claimed") { return Err("claimed".into()); }
    if x.gi("step") < d.target { return Err("not_done".into()); }
    x.put("claimed", true);
    add_cheese(&mut g, uid, d.cheese, t);
    put_guild(&g);
    Ok(d.cheese)
}

// ---- messages
fn can_join(g: &Value, p: Option<&Value>) -> i64 {
    if member_ids(g).len() >= MAX_MEMBERS { return 2; }
    if let Some(p) = p { if p.gi("playerLv") < g.gi("minLevel") { return 3; } }
    if g.gi("joinMode") == 1 { 1 } else { 0 }
}
pub fn brief_msg(g: &Value, p: Option<&Value>) -> Value {
    let leader = load_player(leader_of(g));
    json!({ "id": g.g("id"), "name": g.g("name"), "desc": g.g("desc"), "icon": g.g("icon"), "members": member_ids(g).len(), "max": MAX_MEMBERS, "joinMode": g.g("joinMode"),
        "minLevel": g.g("minLevel"), "leader": leader.as_ref().map(|l| shown_name(l.gi("userId"), l.gs("nickname"), Some(l))).unwrap_or_default(), "canJoin": can_join(g, p) })
}
fn rank_row(p: &mut Value) -> Value {
    let r = rank_of(p, STANDARD).gi("rank");
    rows_shared("Cfg_Rank_Json").into_iter().find(|x| x.gi("mods") == STANDARD && x.gi("rank") == r).map(|x| (*x).clone()).unwrap_or(Value::Null)
}
/// Sprite paths of a player's portrait and frame (Base.avatar = "<portrait item>_<frame item>").
pub fn avatar_icons(p: Option<&Value>) -> (String, String) {
    let a = p.map(|p| p.gt("avatar")).unwrap_or_default();
    let mut it = a.split('_').map(|x| num(&Value::from(x)) as i64);
    let (portrait, frame) = (it.next().unwrap_or(0), it.next().unwrap_or(0));
    let icon = |id: i64| { let r = row("Cfg_Item_Json", id); let a = r.gt("avatarIcon"); if !a.is_empty() { a } else { r.gt("icon") } };
    (icon(portrait), icon(frame))
}
/// When a player was last here: their last login day (or lastSeen). 0 = unknown.
fn seen_of(p: Option<&Value>) -> i64 {
    let Some(p) = p else { return 0 };
    let d = chrono::NaiveDate::parse_from_str(p.gs("lastLoginDate"), "%Y-%m-%d").ok().map(|d| d.and_hms_opt(0, 0, 0).unwrap().and_utc().timestamp()).unwrap_or(0);
    p.gi("lastSeen").max(d)
}
fn member_msg(g: &Value, uid: i64, wk: Option<&Value>) -> Value {
    let mut p = load_player(uid);
    let (avatar_icon, frame_icon) = avatar_icons(p.as_ref());
    let (rank, rank_icon) = match p.as_mut() { Some(p) => { let r = rank_row(p); (r.gt("rankName_language"), r.gt("rankIcon")) } None => (String::new(), String::new()) };
    json!({ "userId": uid, "name": p.as_ref().map(|p| shown_name(uid, p.gs("nickname"), Some(p))).unwrap_or_default(), "level": p.as_ref().map(|p| p.gi("playerLv")).unwrap_or(0),
        "role": role_of(g, uid), "rank": rank, "weekCheese": wk.map(|w| w.g("by").gi(&uid.to_string())).unwrap_or(0), "online": if session_of(uid).is_some() { 1 } else { 0 },
        "lastSeen": seen_of(p.as_ref()), "avatar": 0, "avatarIcon": avatar_icon, "frameIcon": frame_icon, "rankIcon": rank_icon })
}
pub fn full_msg(g: &mut Value, p: &mut Value, own: bool) -> Value {
    let wk = current_chest(g, "week", now_sec());
    let mut members: Vec<Value> = member_ids(g).into_iter().map(|u| member_msg(g, u, Some(&wk))).collect();
    members.sort_by(|a, b| b.gi("role").cmp(&a.gi("role")).then(b.gi("weekCheese").cmp(&a.gi("weekCheese"))).then_with(|| a.gt("name").to_lowercase().cmp(&b.gt("name").to_lowercase()).then(a.gt("name").cmp(&b.gt("name")))));
    let uid = p.gi("userId");
    let mine = wk.g("by").gi(&uid.to_string());
    let chests = if own { chests_msg(g, p, now_sec()) } else { vec![] };
    let my_role = role_of(g, uid);
    json!({
        "brief": brief_msg(g, Some(p)), "myRole": if own { my_role } else { -1 }, "chests": chests,
        "applications": if own && my_role >= OFFICER { g.go("apps").map(|a| a.len()).unwrap_or(0) } else { 0 }, "myWeekCheese": if own { mine } else { 0 },
        "myRankWeek": if own { members.iter().filter(|m| m.gi("weekCheese") > mine).count() + 1 } else { 0 }, "created": g.g("created"),
        "seasonWins": if g.g("wins").gs("season") == month_key(now_sec()) { g.g("wins").gi("n") } else { 0 },
        "members": members,
    })
}
fn browse(p: &Value, search: &str) -> Vec<Value> {
    let all = all_guilds();
    let q = search.trim().to_lowercase();
    if !q.is_empty() {
        return all.iter().filter(|g| g.gt("id") == q || g.gs("name").to_lowercase().contains(&q)).take(30).map(|g| brief_msg(g, Some(p))).collect();
    }
    // a random selection, open guilds first
    let mut open: Vec<&Value> = all.iter().filter(|g| can_join(g, Some(p)) != 2).collect();
    let mut full: Vec<&Value> = all.iter().filter(|g| can_join(g, Some(p)) == 2).collect();
    open.shuffle(&mut rand::thread_rng());
    full.shuffle(&mut rand::thread_rng());
    open.into_iter().chain(full).take(BROWSE_COUNT).map(|g| brief_msg(g, Some(p))).collect()
}

// ---- actions
struct Settings { name: String, desc: String, icon: i64, join_mode: i64, min_level: i64 }
fn check_settings(r: &Value, self_id: Option<i64>) -> Result<Settings, String> {
    let name = clean_name(&clean_text(&r.gt("name"), 32));
    let len = name.chars().count();
    if !(3..=16).contains(&len) { return Err("name_length".into()); }
    if all_guilds().iter().any(|g| Some(g.gi("id")) != self_id && same_name(g.gs("name"), &name)) { return Err("name_taken".into()); }
    let desc: String = clean_name(&clean_text(&r.gt("desc"), 240)).chars().take(120).collect();
    let ml = r.gi("minLevel");
    Ok(Settings { name, desc, icon: clean_icon(r.g("icon")), join_mode: if r.gi("joinMode") == 1 { 1 } else { 0 }, min_level: (if ml != 0 { ml } else { 1 }).clamp(1, 200) })
}
pub fn create_cost(p: &mut Value) -> i64 { if pg(p).gi("created") > 0 { guild_cfg().gi("createCost") } else { 0 } }

/// Ok((guild id, cost)).
pub fn create_guild(p: &mut Value, r: &Value, t: i64) -> Result<(i64, i64), String> {
    if guild_of(p).is_some() { return Err("in_guild".into()); }
    let s = check_settings(r, None)?;
    let cost = create_cost(p);
    let have = p.ga("items").iter().find(|i| i.gi("itemid") == ITEM_CRYSTAL).map(|i| i.gi("itemnum")).unwrap_or(0);
    if have < cost { return Err("no_crystals".into()); }
    let id = { let d = db(); let mut d = d.borrow_mut(); let n = d.gi("next").max(1); d.put("next", n + 1); n };
    let uid = p.gi("userId");
    let g = json!({ "id": id, "name": s.name, "desc": s.desc, "icon": s.icon, "joinMode": s.join_mode, "minLevel": s.min_level, "created": t,
        "members": { uid.to_string(): { "joined": t, "role": LEADER } }, "apps": {}, "chests": { "week": [], "month": [] }, "wins": { "season": month_key(t), "n": 0, "all": 0 } });
    put_guild(&g);
    if cost != 0 { add_item(p, ITEM_CRYSTAL, -cost); }
    let x = pg(p);
    x.put("id", id);
    x.inc("created", 1.0);
    drop_apps(uid);
    Ok((id, cost))
}
pub fn edit_guild(p: &mut Value, r: &Value) -> Result<(), String> {
    let Some(mut g) = guild_of(p) else { return Err("not_member".into()) };
    let uid = p.gi("userId");
    if role_of(&g, uid) < OFFICER { return Err("not_allowed".into()); }
    let mut r2 = r.clone();
    if !(role_of(&g, uid) == LEADER && truthy(r.g("name"))) { r2.put("name", g.gt("name")); }
    let s = check_settings(&r2, Some(g.gi("id")))?;
    g.put("name", s.name); g.put("desc", s.desc); g.put("icon", s.icon); g.put("joinMode", s.join_mode); g.put("minLevel", s.min_level);
    put_guild(&g);
    Ok(())
}
/// Remove a player's open applications everywhere (they joined or created a guild).
fn drop_apps(uid: i64) {
    for mut g in all_guilds() {
        let k = uid.to_string();
        if g.g("apps").has(&k) { if let Some(m) = g.obj_mut("apps").as_object_mut() { m.shift_remove(&k); } put_guild(&g); }
    }
}
fn add_member(g: &mut Value, p: &mut Value, t: i64) {
    let uid = p.gi("userId");
    g.obj_mut("members").put(&uid.to_string(), json!({ "joined": t, "role": MEMBER }));
    if let Some(m) = g.obj_mut("apps").as_object_mut() { m.shift_remove(&uid.to_string()); }
    pg(p).put("id", g.gi("id"));
    put_guild(g);
    drop_apps(uid);
}
fn expire_apps(t: i64) {
    for mut g in all_guilds() {
        let stale: Vec<String> = g.go("apps").map(|a| a.iter().filter(|(_, at)| int(at) + APP_DAYS * DAY < t).map(|(u, _)| u.clone()).collect()).unwrap_or_default();
        if stale.is_empty() { continue; }
        for u in stale { if let Some(m) = g.obj_mut("apps").as_object_mut() { m.shift_remove(&u); } }
        put_guild(&g);
    }
}
/// Ok(1 joined / 2 applied).
pub fn join_guild(p: &mut Value, gid: i64, t: i64) -> Result<i64, String> {
    if guild_of(p).is_some() { return Err("in_guild".into()); }
    let Some(mut g) = guild_by_id(gid) else { return Err("not_found".into()) };
    match can_join(&g, Some(p)) { 2 => return Err("full".into()), 3 => return Err("level".into()), 0 => { add_member(&mut g, p, t); return Ok(1); } _ => {} }
    expire_apps(t);
    let uid = p.gi("userId").to_string();
    let g = guild_by_id(gid).unwrap_or(g);
    let mine = all_guilds().iter().filter(|x| x.g("apps").has(&uid)).count();
    let mut g = g;
    if !g.g("apps").has(&uid) && mine >= MAX_APPS { return Err("too_many_apps".into()); }
    g.obj_mut("apps").put(&uid, t);
    put_guild(&g);
    Ok(2)
}
/// Leave (the leader hands over to the most senior officer, else the most senior member; the last one out disbands).
pub fn leave_guild(p: &mut Value) -> Result<(), String> {
    let Some(mut g) = guild_of(p) else { return Err("not_member".into()) };
    remove_member(&mut g, p.gi("userId"));
    pg(p).put("id", 0);
    Ok(())
}
fn remove_member(g: &mut Value, uid: i64) {
    let was_leader = role_of(g, uid) == LEADER;
    if let Some(m) = g.obj_mut("members").as_object_mut() { m.shift_remove(&uid.to_string()); }
    if member_ids(g).is_empty() { del_guild(g.gi("id")); winfo!("guild {} ({}) disbanded", g.g("id"), g.g("name")); return; }
    if was_leader { promote_successor(g, 0); }
    put_guild(g);
}
fn promote_successor(g: &mut Value, exclude: i64) -> Option<i64> {
    let mut c: Vec<i64> = member_ids(g).into_iter().filter(|u| *u != exclude).collect();
    c.sort_by(|a, b| role_of(g, *b).cmp(&role_of(g, *a)).then(g.g("members").g(&a.to_string()).gi("joined").cmp(&g.g("members").g(&b.to_string()).gi("joined"))));
    let pick = c.first().copied();
    if let Some(u) = pick { set_role(g, u, LEADER); }
    pick
}
pub fn member_action(p: &mut Value, target: i64, action: i64) -> Result<(), String> {
    let Some(mut g) = guild_of(p) else { return Err("not_member".into()) };
    let uid = p.gi("userId");
    let me = role_of(&g, uid);
    let them = role_of(&g, target);
    if them < 0 { return Err("not_found".into()); }
    if target == uid { return Err("not_allowed".into()); }
    match action {
        1 => { if me != LEADER || them != MEMBER { return Err("not_allowed".into()); } set_role(&mut g, target, OFFICER); }
        2 => { if me != LEADER || them != OFFICER { return Err("not_allowed".into()); } set_role(&mut g, target, MEMBER); }
        3 => {
            if !(me == LEADER || (me == OFFICER && them == MEMBER)) { return Err("not_allowed".into()); }
            remove_member(&mut g, target);
            if let Some(mut tp) = load_player(target) { pg(&mut tp).put("id", 0); save_player(&tp); }
            return Ok(());
        }
        4 => { if me != LEADER { return Err("not_allowed".into()); } set_role(&mut g, target, LEADER); set_role(&mut g, uid, OFFICER); }
        _ => return Err("not_allowed".into()),
    }
    put_guild(&g);
    Ok(())
}
pub fn decide_app(p: &mut Value, uid: i64, accept: bool, t: i64) -> Result<(), String> {
    let Some(g0) = guild_of(p) else { return Err("not_member".into()) };
    if role_of(&g0, p.gi("userId")) < OFFICER { return Err("not_allowed".into()); }
    expire_apps(t);
    let mut g = guild_by_id(g0.gi("id")).unwrap_or(g0);
    let k = uid.to_string();
    let drop = |g: &mut Value| { if let Some(m) = g.obj_mut("apps").as_object_mut() { m.shift_remove(&k); } put_guild(g); };
    if !g.g("apps").has(&k) { return Err("not_found".into()); }
    if !accept { drop(&mut g); return Ok(()); }
    let Some(mut ap) = load_player(uid) else { drop(&mut g); return Err("not_found".into()) };
    if guild_of(&mut ap).is_some() { drop(&mut g); return Err("in_guild".into()); }
    if member_ids(&g).len() >= MAX_MEMBERS { return Err("full".into()); }
    add_member(&mut g, &mut ap, t);
    save_player(&ap);
    Ok(())
}
fn apps_msg(p: &mut Value) -> Vec<Value> {
    let Some(g) = guild_of(p) else { return vec![] };
    if role_of(&g, p.gi("userId")) < OFFICER { return vec![]; }
    expire_apps(now_sec());
    let g = guild_by_id(g.gi("id")).unwrap_or(g);
    g.go("apps").map(|a| a.iter().map(|(u, at)| { let mut m = member_msg(&g, u.parse().unwrap_or(0), None); m.put("role", -1); m.put("lastSeen", at.clone()); m }).collect()).unwrap_or_default()
}

/// Leader hand-over after guilds.inactiveLeaderDays offline (0 = off). Called when a member opens the guild.
fn check_leader(g: &mut Value, t: i64) { check_leader_days(g, t, guild_cfg().gi("inactiveLeaderDays")); }
pub(crate) fn check_leader_days(g: &mut Value, t: i64, days: i64) {
    if days == 0 { return; }
    let lid = leader_of(g);
    let lp = load_player(lid);
    // a login day counts as the whole day
    let seen = if seen_of(lp.as_ref()) != 0 { seen_of(lp.as_ref()) + DAY } else { g.g("members").g(&lid.to_string()).gi("joined") };
    if lid == 0 || session_of(lid).is_some() || seen + days * DAY > t { return; }
    if let Some(next) = promote_successor(g, lid) {
        set_role(g, lid, OFFICER);
        put_guild(g);
        crate::wgame!("guild {}: leader {lid} inactive {days}+ days, {next} leads now", g.g("id"));
    }
}

// ---- board
thread_local! {
    /// The last finished battle per player (the result screen's share).
    static LAST_BATTLE: RefCell<HashMap<i64, String>> = RefCell::new(HashMap::new());
    static RANK_CACHE: RefCell<Option<(i64, String, Vec<(Value, i64)>)>> = RefCell::new(None);
}

/// kind 1: the result screen (my last battle). kind 2: a replay dialog: arms a redirect so the next share goes to the guild board.
/// kind 3 cancels it.
pub fn share_to_guild(p: &mut Value, kind: i64) -> Result<(), String> {
    let Some(g) = guild_of(p) else { return Err("no_guild".into()) };
    if kind == 2 { redirect_battle_share(p.gi("userId"), g.gi("id")); return Ok(()); }
    if kind == 3 { redirect_battle_share(p.gi("userId"), 0); return Ok(()); }
    let last = LAST_BATTLE.with(|m| m.borrow().get(&p.gi("userId")).cloned()).unwrap_or_default();
    let e = share_battle_to_guild(p, g.gi("id"), &last, None, "");
    if e.is_empty() { Ok(()) } else { Err(e) }
}

// ---- ranking
pub fn ranking(scope: i64, by: i64, t: i64) -> Vec<(Value, i64)> {
    let key = format!("{scope}:{by}:{}", month_key(t));
    if let Some(r) = RANK_CACHE.with(|c| c.borrow().as_ref().filter(|(at, k, _)| *k == key && *at > now_ms() - 60_000).map(|(_, _, r)| r.clone())) { return r; }
    let season = month_key(t);
    let mut rows: Vec<(Value, i64)> = all_guilds().into_iter().map(|g| {
        let mut score = 0;
        if by == 2 { score = if scope == 2 { g.g("wins").gi("all") } else if g.g("wins").gs("season") == season { g.g("wins").gi("n") } else { 0 }; }
        else { for u in member_ids(&g) { if let Some(mut p) = load_player(u) { score += rank_of(&mut p, STANDARD).gi("score"); } } }
        (g, score)
    }).collect();
    rows.sort_by(|a, b| b.1.cmp(&a.1).then(a.0.gi("id").cmp(&b.0.gi("id"))));
    RANK_CACHE.with(|c| *c.borrow_mut() = Some((now_ms(), key, rows.clone())));
    rows
}
fn ranking_msg(p: &mut Value, scope: i64, by: i64) -> Value {
    let rows = ranking(scope, by, now_sec());
    let mine = guild_of(p);
    let i = mine.and_then(|m| rows.iter().position(|r| r.0.gi("id") == m.gi("id")));
    json!({ "rows": rows.iter().take(200).enumerate().map(|(k, r)| json!({ "rank": k + 1, "guild": brief_msg(&r.0, Some(p)), "score": r.1 })).collect::<Vec<_>>(),
        "myRank": i.map(|i| i + 1).unwrap_or(0), "myScore": i.map(|i| rows[i].1).unwrap_or(0) })
}
/// A finished Standard / Ranked / Draft battle: the winner's guild counts the win.
pub fn note_win(winner_id: i64, battle_type: i64, t: i64) {
    if battle_type != STANDARD && battle_type != RANKED && battle_type != PEAK { return; } // 7 = the Draft card
    let Some(mut p) = load_player(winner_id) else { return };
    let Some(mut g) = guild_of(&mut p) else { return };
    let season = month_key(t);
    if g.g("wins").gs("season") != season { let all = g.g("wins").gi("all"); g.put("wins", json!({ "season": season, "n": 0, "all": all })); }
    let w = g.obj_mut("wins");
    w.inc("n", 1.0);
    w.inc("all", 1.0);
    put_guild(&g);
    save_guilds();
}

// ---- handlers
fn with_player(id: i64, save: bool, f: impl Fn(&mut Value, &Value) -> Value + 'static) {
    on(id, move |s, req, hdr| {
        let Some(mut p) = load_player(s.user_id.get()) else { return s.reply(id, json!({ "err": "not_found" }), hdr) };
        let body = f(&mut p, req);
        if save { save_player(&p); save_guilds(); }
        s.reply(id, body, hdr);
    });
}
fn err_of(r: Result<(), String>) -> Value { json!({ "err": r.err().unwrap_or_default() }) }

pub fn register() {
    add_progress_hook(guild_task_progress);
    add_battle_end_hook(|info| {
        if info.winner_id != 0 { note_win(info.winner_id, info.battle_type, now_sec()); }
        for side in &info.teams { if side.user_id != 0 { LAST_BATTLE.with(|m| m.borrow_mut().insert(side.user_id, info.battle_id.clone())); } }
    });
    add_profile_hook(profile_guild_push);
    set_circle_guild_lookup(|uid| load_player(uid).and_then(|mut p| guild_of(&mut p)).map(|g| g.gi("id")).unwrap_or(0));
    add_guild_post_hook(|p| guild_task_progress(p, GUILD_POST, 1, &TaskEvent::default())); // whoever posts saves p

    with_player(9120, true, |p, _| {
        let g = guild_of(p);
        let g = g.map(|mut g| { check_leader(&mut g, now_sec()); g });
        let mut out = json!({ "inGuild": if g.is_some() { 1 } else { 0 }, "createCost": create_cost(p), "maxMembers": MAX_MEMBERS, "seasonEnd": period_end("month", &month_key(now_sec())) });
        match g {
            Some(mut g) => { out.put("guild", full_msg(&mut g, p, true)); out.put("browse", Vec::<Value>::new()); }
            None => out.put("browse", browse(p, "")),
        }
        out
    });
    with_player(9121, false, |p, r| json!({ "list": browse(p, &r.gt("search")) }));
    with_player(9122, false, |p, r| match guild_by_id(r.gi("guildId")) {
        Some(mut g) => { let own = guild_of(p).map(|m| m.gi("id")) == Some(g.gi("id")); json!({ "guild": full_msg(&mut g, p, own) }) }
        None => json!({}),
    });
    on(9123, |s, req, hdr| {
        let Some(mut p) = load_player(s.user_id.get()) else { return s.reply(9123, json!({ "err": "not_found" }), hdr) };
        match create_guild(&mut p, req, now_sec()) {
            Ok((gid, cost)) => {
                save_player(&p);
                save_guilds();
                event("guild", p.gi("userId"), json!({ "create": gid, "name": guild_by_id(gid).map(|g| g.gt("name")).unwrap_or_default(), "cost": cost }));
                if cost != 0 {
                    let left = p.ga("items").iter().find(|i| i.gi("itemid") == ITEM_CRYSTAL).map(|i| i.gi("itemnum")).unwrap_or(0);
                    s.send(1604, json!({ "awards": [{ "originAward": { "bagitem": { "itemid": ITEM_CRYSTAL, "itemnum": cost, "flashCard": 0 } },
                        "realAward": { "bagitem": { "itemid": ITEM_CRYSTAL, "itemnum": left, "flashCard": 0 } } }], "isAlert": 1 })); // silent bag refresh
                }
                s.reply(9123, json!({ "err": "", "guildId": gid }), hdr);
            }
            Err(e) => s.reply(9123, json!({ "err": e, "guildId": 0 }), hdr),
        }
    });
    with_player(9124, true, |p, r| err_of(edit_guild(p, r)));
    with_player(9125, true, |p, r| match join_guild(p, r.gi("guildId"), now_sec()) { Ok(x) => json!({ "err": "", "result": x }), Err(e) => json!({ "err": e }) });
    with_player(9126, true, |p, _| err_of(leave_guild(p)));
    with_player(9127, true, |p, r| err_of(member_action(p, r.gi("userId"), r.gi("action"))));
    with_player(9128, true, |p, _| json!({ "list": apps_msg(p) }));
    with_player(9129, true, |p, r| err_of(decide_app(p, r.gi("userId"), r.gi("accept") == 1, now_sec())));
    with_player(9130, true, |p, _| match guild_of(p) {
        Some(g) => { let t = now_sec(); json!({ "tasks": tasks_msg(p, g.gi("id"), t), "dayEnd": key_start(&day_key(t)) + DAY, "weekEnd": period_end("week", &week_key(t)) }) }
        None => json!({ "tasks": [] }),
    });
    with_player(9131, true, |p, r| match claim_task(p, r.gi("id"), now_sec()) { Ok(c) => json!({ "err": "", "cheese": c }), Err(e) => json!({ "err": e }) });
    on(9132, |s, req, hdr| {
        let Some(mut p) = load_player(s.user_id.get()) else { return s.reply(9132, json!({ "err": "not_found" }), hdr) };
        match claim_chest(&mut p, req.gi("type"), &req.gt("period"), now_sec()) {
            Ok(items) => {
                let awards = grant(&mut p, &items);
                save_player(&p);
                save_guilds();
                event("guild", p.gi("userId"), json!({ "chest": req.g("type"), "period": req.g("period"), "items": items.iter().map(|i| i.to_value()).collect::<Vec<_>>() }));
                s.send(1604, json!({ "awards": awards, "isAlert": 0 })); // the game's "Received Items" popup + bag refresh
                s.reply(9132, json!({ "err": "" }), hdr);
            }
            Err(e) => s.reply(9132, json!({ "err": e }), hdr),
        }
    });
    with_player(9133, false, |p, r| ranking_msg(p, { let x = r.gi("scope"); if x != 0 { x } else { 1 } }, { let x = r.gi("by"); if x != 0 { x } else { 1 } }));
    with_player(9137, true, |p, r| err_of(share_to_guild(p, r.gi("kind"))));
    on(9139, |s, req, hdr| {
        let mut p = load_player(s.user_id.get());
        let on1 = req.gi("on") == 1 && p.as_mut().map(|p| guild_of(p).is_some()).unwrap_or(false);
        set_guild_view(s.user_id.get(), on1);
        s.reply(9139, json!({ "on": if on1 { 1 } else { 0 } }), hdr);
    });
}

// ---- admin
/// Admin page: list, edit name / description (moderation), disband, grant guild cheese (compensation, tests).
pub fn admin_list() -> Value {
    json!(all_guilds().iter().map(|g| json!({ "id": g.g("id"), "name": g.g("name"), "desc": g.g("desc"), "icon": g.g("icon"), "members": member_ids(g).len(),
        "leader": load_player(leader_of(g)).map(|p| p.gt("nickname")).unwrap_or_default(), "created": g.g("created"),
        "week": g.g("chests").g("week").as_array().and_then(|a| a.last()).map(|c| c.gi("cheese")).unwrap_or(0),
        "month": g.g("chests").g("month").as_array().and_then(|a| a.last()).map(|c| c.gi("cheese")).unwrap_or(0) })).collect::<Vec<_>>())
}
pub fn admin_edit(id: i64, name: Option<String>, desc: Option<String>) -> Value {
    let Some(mut g) = guild_by_id(id) else { return json!({ "error": "not found" }) };
    if let Some(name) = name {
        let nm = clean_name(&clean_text(&name, 32));
        let len = nm.chars().count();
        if !(3..=16).contains(&len) { return json!({ "error": "name needs 3-16 characters" }); }
        if all_guilds().iter().any(|x| x.gi("id") != id && same_name(x.gs("name"), &nm)) { return json!({ "error": "name taken" }); }
        g.put("name", nm);
    }
    if let Some(desc) = desc { g.put("desc", clean_name(&clean_text(&desc, 240)).chars().take(120).collect::<String>()); }
    put_guild(&g);
    save_guilds();
    json!({ "ok": true })
}
pub fn admin_disband(id: i64) -> Value {
    let Some(g) = guild_by_id(id) else { return json!({ "error": "not found" }) };
    for u in member_ids(&g) { if let Some(mut p) = load_player(u) { if pg(&mut p).gi("id") == id { pg(&mut p).put("id", 0); save_player(&p); } } }
    del_guild(id);
    save_guilds();
    json!({ "ok": true })
}
pub fn admin_cheese(id: i64, amount: i64, uid: i64) -> Value {
    let Some(mut g) = guild_by_id(id) else { return json!({ "error": "not found" }) };
    let who = if uid != 0 { uid } else { leader_of(&g) };
    add_cheese(&mut g, who, amount.clamp(0, 1_000_000), now_sec());
    put_guild(&g);
    save_guilds();
    json!({ "ok": true })
}

/// The guild badge for a profile (9135), sent after the game's own profile answer.
pub fn profile_guild_push(viewer: i64, user_id: i64) {
    let (Some(s), Some(mut p)) = (session_of(viewer), load_player(user_id)) else { return };
    let g = guild_of(&mut p);
    s.send(9135, json!({ "userId": user_id, "guildId": g.as_ref().map(|g| g.gi("id")).unwrap_or(0), "name": g.as_ref().map(|g| g.gt("name")).unwrap_or_default(), "icon": g.as_ref().map(|g| g.gi("icon")).unwrap_or(0) }));
}
