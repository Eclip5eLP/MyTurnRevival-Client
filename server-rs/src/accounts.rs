//! Guest accounts and login sessions (M5).
//! loginWeb maps the device (phoneUuid) to a stored game user id and issues a random session token; the TCP login (request1002)
//! must present that userid + logintoken pair. Storage: <dataDir>/accounts.json {nextId, devices, sessions, penumbra, detached}.
use crate::config::config;
use crate::jx::*;
use crate::util::now_ms;
use base64::Engine;
use rand::RngCore;
use serde_json::{json, Value};
use std::cell::RefCell;
use std::collections::HashSet;

thread_local! {
    static STORE: RefCell<Option<(Value, u128)>> = RefCell::new(None);
    static REPLACED: RefCell<HashSet<String>> = RefCell::new(HashSet::new());
}

fn file() -> std::path::PathBuf { config().data_dir.join("accounts.json") }
fn mtime() -> u128 { std::fs::metadata(file()).and_then(|m| m.modified()).ok().and_then(|t| t.duration_since(std::time::UNIX_EPOCH).ok()).map(|d| d.as_nanos()).unwrap_or(0) }

/// Run `f` on the accounts store; it is re-read when the file was changed from outside.
fn with<R>(f: impl FnOnce(&mut Value) -> R) -> R {
    STORE.with(|st| {
        let mut st = st.borrow_mut();
        let mt = mtime();
        let reload = match &*st { Some((_, m)) => *m != mt, None => true };
        if reload {
            let loaded = std::fs::read_to_string(file()).ok().and_then(|t| serde_json::from_str::<Value>(&t).ok());
            let v = loaded.unwrap_or_else(|| st.as_ref().map(|(v, _)| v.clone()).unwrap_or_else(|| json!({ "nextId": 1_000_001, "devices": {}, "sessions": {} })));
            *st = Some((v, mt));
        }
        f(&mut st.as_mut().unwrap().0)
    })
}
fn save() {
    let text = STORE.with(|st| {
        let mut st = st.borrow_mut();
        let Some((s, _)) = st.as_mut() else { return String::new() };
        let now = now_ms();
        if let Some(m) = s.obj_mut("sessions").as_object_mut() { m.retain(|_, v| v.gf("expires") >= now as f64); }
        serde_json::to_string_pretty(s).unwrap_or_default()
    });
    let f = file();
    if let Some(d) = f.parent() { let _ = std::fs::create_dir_all(d); }
    let tmp = format!("{}.tmp", f.display());
    if std::fs::write(&tmp, text).is_ok() { let _ = std::fs::rename(&tmp, &f); }
    let m = mtime();
    STORE.with(|st| { if let Some((_, mm)) = st.borrow_mut().as_mut() { *mm = m; } });
}

/// The dev-era id (hash of the uuid).
fn legacy_id(key: &str) -> i64 {
    let mut h: u32 = 0;
    for c in key.encode_utf16() { h = h.wrapping_mul(31).wrapping_add(c as u32); }
    100000 + (h % 900000) as i64
}

/// The game user id of a device, created on first sight.
pub fn device_account(device_key: &str) -> i64 {
    let key = device_key.trim().to_string();
    if key.is_empty() { panic!("no device id"); }
    let (id, changed) = with(|s| {
        if let Some(id) = s.g("devices").g(&key).as_i64().filter(|x| *x != 0) { return (id, false); }
        let legacy = legacy_id(&key);
        let taken: HashSet<i64> = s.g("devices").as_object().map(|o| o.values().map(int).collect()).unwrap_or_default();
        let id = if !taken.contains(&legacy) && config().data_dir.join("players").join(format!("{legacy}.json")).exists() { legacy } else {
            let mut n = s.gi("nextId");
            while taken.contains(&n) { n += 1; }
            s.put("nextId", n + 1);
            n
        };
        s.obj_mut("devices").put(&key, id);
        (id, true)
    });
    if changed { save(); }
    id
}

/// The game user id of a device if it has one (never creates one).
pub fn device_user_of(device_key: &str) -> Option<i64> { with(|s| s.g("devices").g(device_key.trim()).as_i64()) }

/// Everything that points at a deleted save (admin delete).
pub fn forget_user(user_id: i64) {
    with(|s| {
        for k in ["devices", "penumbra"] { if let Some(m) = s.obj_mut(k).as_object_mut() { m.retain(|_, v| int(v) != user_id); } }
        if let Some(m) = s.obj_mut("detached").as_object_mut() { m.shift_remove(&user_id.to_string()); }
        if let Some(m) = s.obj_mut("sessions").as_object_mut() { m.retain(|_, v| v.gi("userId") != user_id); }
    });
    save();
}

/// A new session token for a user (handed out by loginWeb).
pub fn new_session(user_id: i64) -> String {
    let mut b = [0u8; 24];
    rand::thread_rng().fill_bytes(&mut b);
    let token = base64::engine::general_purpose::URL_SAFE_NO_PAD.encode(b);
    let ttl = (config().session_ttl_hours * 3_600_000.0) as i64;
    with(|s| s.obj_mut("sessions").put(&token, json!({ "userId": user_id, "expires": now_ms() + ttl })));
    save();
    token
}

/// True when the token belongs to this user and is still valid; extends it (sliding expiry).
pub fn check_session(user_id: i64, token: &str) -> bool {
    let ttl = (config().session_ttl_hours * 3_600_000.0) as i64;
    let (ok, changed) = with(|s| {
        let sess = s.g("sessions").g(token).clone();
        if token.is_empty() || sess.is_null() || sess.gi("userId") != user_id || sess.gf("expires") < now_ms() as f64 { return (false, false); }
        let renewed = now_ms() + ttl;
        if renewed as f64 - sess.gf("expires") > 3_600_000.0 { s.obj_mut("sessions").obj_mut(token).put("expires", renewed); return (true, true); }
        (true, false)
    });
    if changed { save(); }
    ok
}

// ---- Penumbra links and device moves
pub fn account_of_penumbra(pid: i64) -> Option<i64> { with(|s| s.g("penumbra").g(&pid.to_string()).as_i64()) }
pub fn penumbra_of(user_id: i64) -> Option<i64> {
    with(|s| s.g("penumbra").as_object().and_then(|o| o.iter().find(|(_, u)| int(u) == user_id).and_then(|(k, _)| k.parse().ok())))
}
pub fn link_penumbra(pid: i64, user_id: i64) { with(|s| s.obj_mut("penumbra").put(&pid.to_string(), user_id)); save(); }
/// Record that a save lost its Penumbra link / device by a link choice (kept on disk for admin recovery).
pub fn mark_detached(user_id: i64, penumbra_id: i64, reason: &str) {
    with(|s| s.obj_mut("detached").put(&user_id.to_string(), json!({ "at": now_ms(), "penumbraId": penumbra_id, "reason": reason })));
    save();
}
pub fn clear_detached(user_id: i64) {
    with(|s| { if let Some(m) = s.obj_mut("detached").as_object_mut() { m.shift_remove(&user_id.to_string()); } });
    save();
}
pub fn detached_saves() -> Value { with(|s| s.g("detached").clone()) }
/// Every device key that logs in as this user.
pub fn devices_of_user(user_id: i64) -> Vec<String> {
    with(|s| s.g("devices").as_object().map(|o| o.iter().filter(|(_, u)| int(u) == user_id).map(|(k, _)| k.clone()).collect()).unwrap_or_default())
}
/// A device key that currently logs in as this user (the most recent one).
pub fn device_of_user(user_id: i64) -> Option<String> { devices_of_user(user_id).pop() }
/// Point a device at another game account and end the device's sessions (it must log in again).
pub fn move_device(device_key: &str, user_id: i64) {
    with(|s| {
        let old = s.g("devices").gi(device_key);
        s.obj_mut("devices").put(device_key, user_id);
        if let Some(m) = s.obj_mut("sessions").as_object_mut() { m.retain(|_, v| v.gi("userId") != old); }
    });
    save();
}
/// Admin: drop every session of a user (ban, kick).
pub fn end_sessions(user_id: i64) {
    with(|s| { if let Some(m) = s.obj_mut("sessions").as_object_mut() { m.retain(|_, v| v.gi("userId") != user_id); } });
    save();
}
/// Admin overview.
pub fn account_stats() -> Value {
    with(|s| {
        let accounts: HashSet<i64> = s.g("devices").as_object().map(|o| o.values().map(int).collect()).unwrap_or_default();
        json!({ "accounts": accounts.len(), "devices": s.g("devices").as_object().map(|o| o.len()).unwrap_or(0),
            "linked": s.g("penumbra").as_object().map(|o| o.len()).unwrap_or(0), "sessions": s.g("sessions").as_object().map(|o| o.len()).unwrap_or(0) })
    })
}

/// Sessions replaced by a login on another device: their token stops working (no reconnect ping-pong).
pub fn revoke_replaced(token: &str) {
    let had = with(|s| s.obj_mut("sessions").as_object_mut().map(|m| m.shift_remove(token).is_some()).unwrap_or(false));
    if had { save(); }
    REPLACED.with(|r| { let mut r = r.borrow_mut(); r.insert(token.to_string()); if r.len() > 10_000 { r.clear(); } });
}
pub fn was_replaced(token: &str) -> bool { REPLACED.with(|r| r.borrow().contains(token)) }
