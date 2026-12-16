//! Social lists (2.1 "Social" screen: Following / Followers / Opponents / Visitors, Find player) and presence.
//! "Friends" for friendly matches = mutual follows. Stored in <dataDir>/social/social.json.
//! Friend.followStat (viewer's side): 0 none, 1 I follow them, 2 mutual, 3 they follow me. response1608.friendState is reversed.
use crate::admin::event;
use crate::arena::{arena_of, rank_of, STANDARD};
use crate::battle::{add_battle_end_hook, battle_type_of};
use crate::cfg::global_str;
use crate::game::{on, session_of, sessions, SendOpts};
use crate::jx::*;
use crate::names::shown_name;
use crate::players::{load_player, save_player};
use crate::pstats::pstats_of;
use crate::social_store::{save_store, store, too_soon};
use crate::util::*;
use serde_json::{json, Value};
use std::cell::RefCell;
use std::collections::{BTreeSet, HashMap};
use std::rc::Rc;

pub const FOLLOWING: i64 = 1;
pub const FOLLOWERS: i64 = 2;
pub const OPPONENTS: i64 = 3;
pub const VISITORS: i64 = 4;
const PAGE: usize = 20;

fn db() -> Rc<RefCell<Value>> {
    store("social", || json!({ "follows": {}, "fans": {}, "visitors": {}, "opponents": {}, "respect": {}, "praised": {}, "lastSeen": {} }))
}
fn save() { save_store("social"); }
fn cap(key: &str, d: i64) -> i64 { let v = num(&Value::from(global_str(key))) as i64; if v != 0 { v } else { d } }

pub fn follows(a: i64, b: i64) -> bool { db().borrow().g("follows").g(&a.to_string()).has(&b.to_string()) }
pub fn mutual(a: i64, b: i64) -> bool { follows(a, b) && follows(b, a) }
fn ids_of(map: &Value) -> Vec<i64> {
    let mut v: Vec<i64> = map.as_object().map(|o| o.keys().filter_map(|k| k.parse().ok()).collect()).unwrap_or_default();
    v.sort();
    v
}
pub fn following_of(id: i64) -> Vec<i64> { ids_of(db().borrow().g("follows").g(&id.to_string())) }
pub fn fans_of(id: i64) -> Vec<i64> { ids_of(db().borrow().g("fans").g(&id.to_string())) }
pub fn visitor_count(id: i64) -> usize { db().borrow().g("visitors").g(&id.to_string()).as_array().map(|a| a.len()).unwrap_or(0) }

// ---- presence
/// Constant.EnumGameModelType for a user: 0 offline, 20 online, or the battle they are in.
pub fn presence(user_id: i64) -> i64 {
    if session_of(user_id).is_none() { return 0; }
    match battle_type_of(user_id) {
        0 => 20, 5 => 1, 7 => 25, 9 => 33, 15 => 38, _ => 3,
    }
}

/// Protocol.Friend for `p`, as `viewer` sees it.
pub fn friend_msg(viewer: i64, p: &mut Value) -> Value {
    let uid = p.gi("userId");
    let i_follow = follows(viewer, uid);
    let they_follow = follows(uid, viewer);
    let status = presence(uid);
    let std_rec = rank_of(p, STANDARD);
    let last_seen = db().borrow().g("lastSeen").g(&uid.to_string()).clone();
    let name = shown_name(uid, &p.gt("nickname"), Some(p));
    json!({
        "friendID": uid, "name": name, "sign": p.g("signature"), "lv": p.g("playerLv"), "avatarID": p.g("avatar"),
        "arenaRank": std_rec.gi("rank"), "stars": arena_of(p).gi("stars"), "score": std_rec.gi("score"),
        "status": status, "offlineTime": if status != 0 { 0 } else if truthy(&last_seen) { int(&last_seen) } else { p.gi("createdAt") / 1000 },
        "attention": i_follow, "followStat": if i_follow && they_follow { 2 } else if i_follow { 1 } else if they_follow { 3 } else { 0 },
        "friendCount": fans_of(uid).len(), "activeState": 1,
    })
}
pub fn friend_msg_of(viewer: i64, id: i64) -> Value {
    match load_player(id) { Some(mut p) => friend_msg(viewer, &mut p), None => json!({ "friendID": id }) }
}

fn push(user_id: i64, cmd: i64, body: Value) { if let Some(s) = session_of(user_id) { s.send(cmd, body); } }
fn opt(to: i64, ty: i64, o: i64, about: i64) { push(to, 1910, json!({ "friends": [{ "ty": ty, "opt": o, "friend": friend_msg_of(to, about) }] })); }

thread_local! {
    static LAST_STATUS: RefCell<HashMap<i64, i64>> = RefCell::new(HashMap::new());
    static LAST_SEEN_SAVED: std::cell::Cell<i64> = std::cell::Cell::new(0);
    static ONLINE_SECS: RefCell<HashMap<i64, i64>> = RefCell::new(HashMap::new());
}

/// Presence changes (login, logout, battles) go to everyone who has the user in a list: 1971 {userId, status}.
fn presence_tick() {
    let mut ids: BTreeSet<i64> = LAST_STATUS.with(|m| m.borrow().keys().copied().collect());
    for s in sessions() { if s.user_id.get() != 0 { ids.insert(s.user_id.get()); } }
    let mut stamped = false;
    for id in &ids {
        if presence(*id) != 0 {
            db().borrow_mut().obj_mut("lastSeen").put(&id.to_string(), now_sec());
            stamped = true;
            // Profile > Career "Play time" (minutes): 5 s per tick
            let secs = ONLINE_SECS.with(|m| m.borrow().get(id).copied().unwrap_or(0)) + 5;
            if secs >= 60 {
                if let Some(mut p) = load_player(*id) { pstats_of(&mut p).inc("minutes", 1.0); save_player(&p); }
                ONLINE_SECS.with(|m| m.borrow_mut().insert(*id, secs - 60));
            } else { ONLINE_SECS.with(|m| m.borrow_mut().insert(*id, secs)); }
        }
    }
    if stamped && now_ms() - LAST_SEEN_SAVED.with(|c| c.get()) > 60_000 {
        LAST_SEEN_SAVED.with(|c| c.set(now_ms()));
        save();
    }
    for id in ids {
        let st = presence(id);
        let before = LAST_STATUS.with(|m| m.borrow().get(&id).copied().unwrap_or(0));
        if st == before { continue; }
        LAST_STATUS.with(|m| { if st != 0 { m.borrow_mut().insert(id, st); } else { m.borrow_mut().remove(&id); } });
        if st == 0 { db().borrow_mut().obj_mut("lastSeen").put(&id.to_string(), now_sec()); save(); }
        let mut others: BTreeSet<i64> = fans_of(id).into_iter().collect();
        others.extend(following_of(id));
        for other in others { push(other, 1971, json!({ "userId": id, "status": st })); }
    }
}

// ---- lists
fn add_entry(list_name: &str, owner: i64, id: i64, max: usize) {
    let d = db();
    let mut d = d.borrow_mut();
    let list = d.obj_mut(list_name).arr_mut(&owner.to_string());
    list.retain(|e| e.gi("id") != id);
    list.insert(0, json!({ "id": id, "t": now_sec() }));
    list.truncate(max);
}

/// A profile view (1608) of someone else: the viewer goes to the top of their Visitors list.
pub fn record_visit(viewer: i64, owner: i64) {
    if viewer == 0 || viewer == owner || load_player(owner).is_none() { return; }
    let known = db().borrow().g("visitors").g(&owner.to_string()).as_array().and_then(|a| a.first()).map(|e| e.gi("id") == viewer).unwrap_or(false);
    add_entry("visitors", owner, viewer, cap("visitorMaxNumber", 2000) as usize);
    save();
    if !known {
        opt(owner, VISITORS, 1, viewer);
        push(owner, 1973, json!({ "type": VISITORS, "social": friend_msg_of(owner, viewer) }));
    }
}

/// response1608 social fields for `viewer` looking at `owner`.
pub fn profile_social(viewer: i64, owner: i64) -> Value {
    let i_follow = follows(viewer, owner);
    let they_follow = follows(owner, viewer);
    json!({ "vistors": visitor_count(owner), "fans": fans_of(owner).len(), "attention": i_follow, "respect": db().borrow().g("respect").gi(&owner.to_string()),
        "friendState": if i_follow && they_follow { 2 } else if i_follow { 3 } else if they_follow { 1 } else { 0 } })
}

fn list_of(user_id: i64, ty: i64) -> Vec<i64> {
    let d = db();
    let d = d.borrow();
    let by_time = |m: &Value| -> Vec<i64> {
        let mut v: Vec<(i64, i64)> = m.as_object().map(|o| o.iter().map(|(k, t)| (k.parse().unwrap_or(0), int(t))).collect()).unwrap_or_default();
        v.sort_by_key(|(id, _)| *id);
        v.sort_by(|a, b| b.1.cmp(&a.1));
        v.into_iter().map(|(id, _)| id).collect()
    };
    let k = user_id.to_string();
    let entries = |name: &str| d.g(name).g(&k).as_array().map(|a| a.iter().map(|e| e.gi("id")).collect()).unwrap_or_default();
    match ty {
        FOLLOWING => by_time(d.g("follows").g(&k)),
        FOLLOWERS => by_time(d.g("fans").g(&k)),
        OPPONENTS => entries("opponents"),
        VISITORS => entries("visitors"),
        _ => vec![],
    }
}

#[derive(PartialEq)]
pub enum Follow { Ok, SelfF, Unknown, Full, Already }

pub fn follow(me: i64, target: i64) -> Follow {
    if me == target { return Follow::SelfF; }
    if load_player(target).is_none() { return Follow::Unknown; }
    if follows(me, target) { return Follow::Already; }
    if following_of(me).len() as i64 >= cap("followMaxNumber", 2000) || fans_of(target).len() as i64 >= cap("fansMaxNumber", 2000) { return Follow::Full; }
    let t = now_sec();
    {
        let d = db();
        let mut d = d.borrow_mut();
        d.obj_mut("follows").obj_mut(&me.to_string()).put(&target.to_string(), t);
        d.obj_mut("fans").obj_mut(&target.to_string()).put(&me.to_string(), t);
    }
    save();
    event("follow", me, json!({ "target": target }));
    opt(me, FOLLOWING, 1, target);
    opt(target, FOLLOWERS, 1, me);
    push(target, 1973, json!({ "type": FOLLOWERS, "social": friend_msg_of(target, me) }));
    // the relationship shown in the other lists changed too
    if follows(target, me) { opt(me, FOLLOWERS, 3, target); }
    Follow::Ok
}

pub fn unfollow(me: i64, target: i64) -> bool {
    if !follows(me, target) { return false; }
    {
        let d = db();
        let mut d = d.borrow_mut();
        if let Some(m) = d.obj_mut("follows").obj_mut(&me.to_string()).as_object_mut() { m.shift_remove(&target.to_string()); }
        if let Some(m) = d.obj_mut("fans").obj_mut(&target.to_string()).as_object_mut() { m.shift_remove(&me.to_string()); }
    }
    save();
    opt(me, FOLLOWING, 2, target);
    opt(target, FOLLOWERS, 2, me);
    if follows(target, me) { opt(me, FOLLOWERS, 3, target); }
    true
}

/// Admin: a player's lists.
pub fn social_summary(user_id: i64) -> Value {
    json!({ "following": following_of(user_id), "followers": fans_of(user_id), "visitors": visitor_count(user_id), "respect": db().borrow().g("respect").gi(&user_id.to_string()) })
}

pub fn register() {
    add_battle_end_hook(|info| {
        let ids: Vec<i64> = info.teams.iter().map(|t| t.user_id).filter(|x| *x != 0).collect();
        if ids.len() != 2 { return; }
        for (a, b) in [(ids[0], ids[1]), (ids[1], ids[0])] {
            let max = { let n = num(&Value::from(global_str("friendNumberOfRecentBattles"))) as usize * 10; if n != 0 { n } else { 100 } };
            add_entry("opponents", a, b, max);
            opt(a, OPPONENTS, 1, b);
        }
        save();
    });
    std::mem::forget(set_interval(5000, presence_tick));

    on(1901, |s, req, hdr| {
        let id = req.gi("friendID");
        let p = if id != 0 { load_player(id) } else { None };
        let body = match p { Some(mut p) => json!({ "friends": [{ "ty": 0, "opt": 0, "friend": friend_msg(s.user_id.get(), &mut p) }] }), None => json!({ "friends": [] }) };
        s.reply(1901, body, hdr);
    });
    on(1902, |s, req, hdr| {
        let ids: Vec<i64> = req.ga("friendIDs").iter().map(int).take(10).collect();
        if too_soon(s.user_id.get(), "follow", 500) { return s.send_with(1902, json!({ "status": 0, "noticeParams": "" }), SendOpts::err(hdr, 1)); }
        let res: Vec<Follow> = ids.iter().map(|id| follow(s.user_id.get(), *id)).collect();
        let ok = res.iter().any(|r| *r == Follow::Ok || *r == Follow::Already);
        s.send_with(1902, json!({ "status": 0, "noticeParams": "" }), SendOpts { uid: Some(hdr.uid.clone()), errcode: if ok { 0 } else { 1 } });
    });
    on(1903, |s, req, hdr| { unfollow(s.user_id.get(), req.gi("friendID")); s.reply(1903, json!({}), hdr); });
    // legacy friend-request buttons: there are no requests any more
    on(1904, |s, _req, hdr| s.reply(1904, json!({}), hdr));
    // "Ignore": drop the user from my Opponents and Visitors lists
    on(1908, |s, req, hdr| {
        let id = req.gi("friendID");
        let me = s.user_id.get().to_string();
        for (name, ty) in [("opponents", OPPONENTS), ("visitors", VISITORS)] {
            let removed = {
                let d = db();
                let mut d = d.borrow_mut();
                let l = d.obj_mut(name).arr_mut(&me);
                if l.iter().any(|e| e.gi("id") == id) { l.retain(|e| e.gi("id") != id); true } else { false }
            };
            if removed { s.send(1974, json!({ "type": ty, "userId": id })); }
        }
        save();
        s.reply(1908, json!({}), hdr);
    });
    on(1972, |s, req, hdr| {
        let page = req.gi("page").max(0) as usize;
        let ty = { let t = req.gi("type"); if t != 0 { t } else { FOLLOWING } };
        let ids = list_of(s.user_id.get(), ty);
        let friends: Vec<Value> = ids.iter().skip(page * PAGE).take(PAGE).map(|id| friend_msg_of(s.user_id.get(), *id)).collect();
        s.reply(1972, json!({ "page": page, "count": ids.len(), "type": ty, "socialBeings": friends }), hdr);
    });
    on(1975, |s, req, hdr| {
        let id = req.gi("userId");
        let p = load_player(id);
        let (Some(mut p), true) = (p, id != s.user_id.get()) else { return s.send_with(1975, json!({}), SendOpts::err(hdr, 1)) };
        let key = format!("{}>{}", s.user_id.get(), id);
        let day = today();
        if db().borrow().g("praised").gs(&key) != day {
            { let d = db(); let mut d = d.borrow_mut(); d.obj_mut("praised").put(&key, day); d.obj_mut("respect").inc(&id.to_string(), 1.0); }
            save();
        }
        s.reply(1975, json!({ "social": friend_msg(s.user_id.get(), &mut p) }), hdr);
    });
    // "Peak" button on a social entry: there is no response1915 message; an empty answer releases the caller.
    on(1915, |s, _req, hdr| s.reply(1915, json!({}), hdr));
    // CallUp (recruit a friend) is switched off in the 2.1 config: empty data.
    on(1956, |s, _req, hdr| s.reply(1956, json!({ "downs": [], "callUpAwards": [{ "awardId": 1, "awardState": 0 }, { "awardId": 2, "awardState": 0 }, { "awardId": 3, "awardState": 0 }] }), hdr));
    on(1957, |s, _req, hdr| {
        s.send(1960, json!({ "msgKey": 2, "msgParams": "" })); // "Player not found"
        s.send_with(1957, json!({ "isUp": true }), SendOpts::err(hdr, 1));
    });
    on(1958, |s, req, hdr| s.send_with(1958, json!({ "awardId": req.gi("awardId"), "items": [] }), SendOpts::err(hdr, 1)));
    on(1959, |s, req, hdr| s.reply(1959, json!({ "userId": req.gi("userId"), "bindState": 3, "isUp": false }), hdr));
}
