//! Friendly matches between two players (Social screen "Challenge", passcode match, Circle challenge posts).
//! Push 1913 {friend, status, battleType}: 1 incoming invite, 2 cancelled, 4 refused, 5 busy, 6 not a friend, 7 choose your deck,
//! 8 deck chosen, 9 match ready; then the battle starts as usual (1111) and ends with response1920 (battle.rs).
use crate::admin::event;
use crate::battle::{battle_type_of, is_friendly_type, start_battle, StartOpts};
use crate::cfg::global_str;
use crate::game::{on, session_of, S};
use crate::jx::*;
use crate::players::load_player;
use crate::social::{friend_msg_of, mutual};
use crate::util::*;
use crate::wgame;
use serde_json::{json, Value};
use std::cell::RefCell;
use std::collections::HashMap;
use std::rc::Rc;

const INVITE_SECS: u64 = 60;
const DECK_SECS: u64 = 90;

fn fair(t: i64) -> bool { t == 3 || t == 12 }
fn psw(t: i64) -> bool { [12, 13, 14, 17].contains(&t) }

struct Invite { to: i64, ty: i64, timer: Timer }
struct Match { a: i64, b: i64, ty: i64, decks: HashMap<i64, i64>, timer: Option<Timer> }
struct Waiting { uid: i64, timer: Timer }

thread_local! {
    static INVITES: RefCell<HashMap<i64, Invite>> = RefCell::new(HashMap::new()); // by inviter
    static MATCHES: RefCell<HashMap<i64, Rc<RefCell<Match>>>> = RefCell::new(HashMap::new()); // by both players
    static WAITING: RefCell<HashMap<i64, Waiting>> = RefCell::new(HashMap::new());
    static MATCHED_WITH: RefCell<HashMap<i64, i64>> = RefCell::new(HashMap::new());
}

fn push1913(to: i64, about: i64, status: i64, battle_type: i64) {
    if let Some(s) = session_of(to) { s.send(1913, json!({ "friend": friend_msg_of(to, about), "status": status, "battleType": battle_type })); }
}
fn busy(uid: i64) -> bool {
    battle_type_of(uid) != 0 || MATCHES.with(|m| m.borrow().contains_key(&uid)) || INVITES.with(|i| { let i = i.borrow(); i.contains_key(&uid) || i.values().any(|x| x.to == uid) })
}
fn drop_invite(from: i64) -> Option<(i64, i64)> {
    INVITES.with(|i| i.borrow_mut().remove(&from)).map(|inv| { inv.timer.cancel(); (inv.to, inv.ty) })
}

fn invite(from: i64, to: i64, ty: i64) -> i64 {
    if session_of(to).is_none() { return 4; } // offline: shown like a refusal
    if busy(to) || busy(from) { return 5; }
    let timer = set_timeout(INVITE_SECS * 1000, move || {
        if INVITES.with(|i| i.borrow().get(&from).map(|x| x.to)) != Some(to) { return; }
        drop_invite(from);
        push1913(to, from, 2, ty);
        push1913(from, to, 4, ty);
    });
    INVITES.with(|i| i.borrow_mut().insert(from, Invite { to, ty, timer }));
    push1913(to, from, 1, ty);
    0
}

fn clear_match(m: &Rc<RefCell<Match>>) {
    let (a, b) = { let mm = m.borrow(); (mm.a, mm.b) };
    if let Some(t) = &m.borrow().timer { t.cancel(); }
    MATCHES.with(|x| { let mut x = x.borrow_mut(); x.remove(&a); x.remove(&b); });
}

/// Both players agreed: each chooses a deck (1913 status 7), then the battle starts.
fn begin_match(a: i64, b: i64, ty: i64) {
    let timer = set_timeout(DECK_SECS * 1000, move || {
        let m = MATCHES.with(|x| x.borrow().get(&a).cloned());
        let Some(m) = m else { return };
        if !MATCHES.with(|x| x.borrow().get(&b).map(|o| Rc::ptr_eq(o, &m)).unwrap_or(false)) { return; }
        MATCHES.with(|x| { let mut x = x.borrow_mut(); x.remove(&a); x.remove(&b); });
        for (x, y) in [(a, b), (b, a)] { push1913(x, y, 2, ty); }
    });
    let m = Rc::new(RefCell::new(Match { a, b, ty, decks: HashMap::new(), timer: Some(timer) }));
    MATCHES.with(|x| { let mut x = x.borrow_mut(); x.insert(a, m.clone()); x.insert(b, m); });
    push1913(a, b, 7, ty);
    push1913(b, a, 7, ty);
}

/// Circle challenge accepted (circle 1951): same flow as an accepted invite, no follow needed.
pub fn match_from_duel(publisher: i64, accepter: i64, ty: i64) -> bool {
    if !is_friendly_type(ty) || busy(publisher) || busy(accepter) { return false; }
    let (Some(sp), Some(_)) = (session_of(publisher), session_of(accepter)) else { return false };
    sp.send(1952, json!({ "friend": friend_msg_of(publisher, accepter), "status": 3, "tweetId": "", "battleType": ty }));
    begin_match(publisher, accepter, ty);
    true
}

/// The player's record for this battle: the chosen deck becomes the active one; fair matches level everything to friendlyMatchConstLv.
fn prep_for(decks: HashMap<i64, i64>, ty: i64) -> Rc<dyn Fn(&Value) -> Value> {
    Rc::new(move |p: &Value| {
        let mut q = p.clone();
        let slot = decks.get(&q.gi("userId")).copied();
        if let Some(slot) = slot {
            if q.ga("lineups").iter().any(|l| l.gi("itype") == 1 && l.gi("lineupId") == slot) {
                for l in q.arr_mut("lineups").iter_mut() { if l.gi("itype") == 1 { let used = if l.gi("lineupId") == slot { 1 } else { 0 }; l.put("used", used); } }
            }
        }
        if fair(ty) {
            let lv = { let v = num(&Value::from(global_str("friendlyMatchConstLv"))) as i64; if v != 0 { v } else { 10 } };
            for r in q.arr_mut("roles").iter_mut() { r.put("rolelv", lv); }
            for e in q.arr_mut("equips").iter_mut() { e.put("equipLv", lv); }
        }
        q
    })
}

fn deck_chosen(s: &S, lup_idx: i64) {
    let uid = s.user_id.get();
    let Some(m) = MATCHES.with(|x| x.borrow().get(&uid).cloned()) else { return };
    let (a, b, ty, n) = { let mut mm = m.borrow_mut(); mm.decks.insert(uid, lup_idx); (mm.a, mm.b, mm.ty, mm.decks.len()) };
    push1913(uid, uid, 8, ty); // my wait dialog ("friend" = me)
    if n < 2 { return; }
    clear_match(&m);
    let (sa, sb) = (session_of(a), session_of(b));
    let (Some(sa), Some(sb)) = (sa.clone(), sb.clone()) else {
        for x in [sa, sb].into_iter().flatten() {
            let about = if x.user_id.get() == a { b } else { a };
            x.send(1913, json!({ "friend": friend_msg_of(x.user_id.get(), about), "status": 2, "battleType": ty }));
        }
        return;
    };
    push1913(a, b, 9, ty);
    push1913(b, a, 9, ty);
    wgame!("friendly match {a} vs {b} type {ty}");
    event("friendly-match", a, json!({ "opponent": b, "battleType": ty }));
    let decks = m.borrow().decks.clone();
    std::mem::forget(set_timeout(600, move || {
        let opts = StartOpts { prep: Some(prep_for(decks, ty)), ..Default::default() };
        start_battle(&[sa, sb], ty, None, opts);
    }));
}

fn leave_psw(uid: i64) {
    WAITING.with(|w| {
        let mut w = w.borrow_mut();
        let keys: Vec<i64> = w.iter().filter(|(_, x)| x.uid == uid).map(|(k, _)| *k).collect();
        for k in keys { if let Some(x) = w.remove(&k) { x.timer.cancel(); } }
    });
}
fn psw_secs() -> i64 { let v = num(&Value::from(global_str("codeFriendlyMatchTime"))) as i64; if v != 0 { v } else { 180 } }

pub fn register() {
    on(1911, |s, req, hdr| {
        let uid = s.user_id.get();
        let to = req.gi("friendID");
        let ty = { let t = req.gi("batteType"); if t != 0 { t } else { 3 } };
        s.reply(1911, json!({}), hdr);
        if req.gi("status") == 2 {
            if let Some((to2, ty2)) = drop_invite(uid) { push1913(to2, uid, 2, ty2); }
            if let Some(m) = MATCHES.with(|x| x.borrow().get(&uid).cloned()) { // cancel while waiting for decks
                let (a, b, mty) = { let mm = m.borrow(); (mm.a, mm.b, mm.ty) };
                clear_match(&m);
                push1913(if a == uid { b } else { a }, uid, 2, mty);
            }
            return;
        }
        if !is_friendly_type(ty) || to == uid || load_player(to).is_none() { return push1913(uid, to, 6, ty); }
        if !psw(ty) && !mutual(uid, to) { return push1913(uid, to, 6, ty); }
        drop_invite(uid);
        let res = invite(uid, to, ty);
        if res != 0 { push1913(uid, to, res, ty); }
    });

    on(1912, |s, req, hdr| {
        let uid = s.user_id.get();
        let from = req.gi("friendID");
        s.reply(1912, json!({}), hdr);
        let inv = INVITES.with(|i| i.borrow().get(&from).map(|x| (x.to, x.ty)));
        if req.gi("status") == 2 {
            // refuse an invite, or leave the deck choice
            if let Some((to, ty)) = inv { if to == uid { drop_invite(from); push1913(from, uid, 4, ty); } }
            if let Some(m) = MATCHES.with(|x| x.borrow().get(&uid).cloned()) {
                let (a, b, mty) = { let mm = m.borrow(); (mm.a, mm.b, mm.ty) };
                clear_match(&m);
                push1913(if a == uid { b } else { a }, uid, 4, mty);
            }
            return;
        }
        match inv {
            Some((to, ty)) if to == uid => { drop_invite(from); begin_match(from, uid, ty); }
            _ => push1913(uid, from, 2, req.gi("batteType")),
        }
    });

    on(1914, |s, req, hdr| { s.reply(1914, json!({}), hdr); deck_chosen(s, req.gi("lupIdx")); });
    // Circle challenge deck choice (no 2.1 caller, kept for completeness)
    on(1953, |s, req, hdr| { s.reply(1953, json!({ "tweetId": req.gt("tweetId") }), hdr); deck_chosen(s, req.gi("lupIdx")); });

    on(3101, |s, req, hdr| {
        let uid = s.user_id.get();
        let pwd = req.gi("pwd");
        leave_psw(uid);
        if req.gi("op") == 2 || !(100000..=999999).contains(&pwd) { return s.reply(3101, json!({ "result": 3, "pwd": pwd }), hdr); }
        let w = WAITING.with(|w| w.borrow().get(&pwd).map(|x| x.uid));
        if let Some(wuid) = w.filter(|u| *u != uid && session_of(*u).is_some()) {
            if let Some(x) = WAITING.with(|w| w.borrow_mut().remove(&pwd)) { x.timer.cancel(); }
            MATCHED_WITH.with(|m| { let mut m = m.borrow_mut(); m.insert(uid, wuid); m.insert(wuid, uid); });
            s.reply(3101, json!({ "result": 2, "pwd": pwd, "player": friend_msg_of(uid, wuid) }), hdr);
            if let Some(ws) = session_of(wuid) { ws.send(3101, json!({ "result": 2, "pwd": pwd, "player": friend_msg_of(wuid, uid) })); }
            return;
        }
        let timer = set_timeout(psw_secs() as u64 * 1000, move || {
            if WAITING.with(|w| w.borrow().get(&pwd).map(|x| x.uid)) != Some(uid) { return; }
            WAITING.with(|w| w.borrow_mut().remove(&pwd));
            if let Some(s) = session_of(uid) { s.send(3101, json!({ "result": 3, "pwd": pwd })); }
        });
        WAITING.with(|w| w.borrow_mut().insert(pwd, Waiting { uid, timer }));
        s.reply(3101, json!({ "result": 1, "pwd": pwd, "timeOut": psw_secs() }), hdr);
    });

    on(3102, |s, req, hdr| {
        let uid = s.user_id.get();
        let to = req.gi("targetUserId");
        let ty = { let t = req.gi("battleType"); if t != 0 { t } else { 12 } };
        if MATCHED_WITH.with(|m| m.borrow().get(&uid).copied()) != Some(to) || session_of(to).is_none() || !is_friendly_type(ty) {
            return s.reply(3102, json!({ "result": 2 }), hdr);
        }
        let res = invite(uid, to, ty);
        s.reply(3102, json!({ "result": if res != 0 { 3 } else { 1 } }), hdr);
    });

    on(3103, |s, req, hdr| {
        let to = req.gi("targetUserId");
        let f = friend_msg_of(s.user_id.get(), to);
        s.reply(3103, json!({ "userId": to, "status": f.gi("status") }), hdr);
    });
}
