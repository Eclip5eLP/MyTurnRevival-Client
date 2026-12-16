//! The game's Link Account window (Settings -> "Link Account"): revival-only messages 9110-9113 (schema in proto/Revival.proto),
//! plus the login screen's preLink / preLinkState over HTTP (usercenter.rs).
use crate::accounts::*;
use crate::account::{resolve_pending, summary_of};
use crate::config::config;
use crate::game::{on, session_of, SendOpts};
use crate::jx::*;
use crate::link::*;
use crate::players::load_player;
use crate::util::*;
use crate::winfo;
use base64::Engine;
use rand::RngCore;
use serde_json::{json, Value};
use std::cell::RefCell;
use std::collections::HashMap;

const TOKEN_MS: i64 = 10 * 60_000;

#[derive(Clone)]
struct Token { user_id: Option<i64>, device: Option<String>, exp: i64 }

thread_local! {
    /// One-time link tokens: token -> the save that asked (in the game) or the device (login screen, before any save).
    static TOKENS: RefCell<HashMap<String, Token>> = RefCell::new(HashMap::new());
    /// Login-screen links: token -> (result, username, exp) for preLinkState.
    static DEVICE_RESULTS: RefCell<HashMap<String, (i64, String, i64)>> = RefCell::new(HashMap::new());
    /// Penumbra names of saves linked before their first login.
    static NAMES_TO_SAVE: RefCell<HashMap<i64, String>> = RefCell::new(HashMap::new());
    /// Results the window has not seen yet: save -> (result, username), handed out once with the next 9110.
    static RESULTS: RefCell<HashMap<i64, (i64, String)>> = RefCell::new(HashMap::new());
    /// The pending choice of a device save (for 9113): device save -> (pid, name).
    static CHOOSING: RefCell<HashMap<i64, (i64, String)>> = RefCell::new(HashMap::new());
}

fn rand_token() -> String { let mut b = [0u8; 18]; rand::thread_rng().fill_bytes(&mut b); base64::engine::general_purpose::URL_SAFE_NO_PAD.encode(b) }

fn link_save(user_id: i64) -> Value {
    match summary_of(user_id) {
        Some(s) => json!({ "userId": s.g("userId"), "nickname": s.g("nickname"), "level": s.g("level"), "wins": s.g("wins"), "ranked": s.g("ranked").g("name"), "heroes": s.g("heroes") }),
        None => Value::Null,
    }
}

pub fn link_state(user_id: i64) -> Value {
    let later = NAMES_TO_SAVE.with(|m| m.borrow().get(&user_id).cloned());
    if let Some(n) = later { if load_player(user_id).is_some() { set_penumbra_name(user_id, &n); NAMES_TO_SAVE.with(|m| m.borrow_mut().remove(&user_id)); } }
    let p = load_player(user_id);
    let ch = CHOOSING.with(|m| m.borrow().get(&user_id).cloned());
    let pend = ch.and_then(|(pid, _)| pending_of(pid));
    let live = pend.as_ref().map(|x| x.device_save == user_id).unwrap_or(false);
    let res = RESULTS.with(|m| m.borrow_mut().remove(&user_id));
    let mut out = json!({
        "linked": if penumbra_of(user_id).is_some() { 1 } else { 0 }, "penumbraName": p.as_ref().map(|p| p.gt("penumbraName")).unwrap_or_default(), "userId": user_id,
        "nickname": p.as_ref().map(|p| p.gt("nickname")).unwrap_or_default(), "level": p.as_ref().map(|p| p.gi("playerLv")).unwrap_or(0), "pending": if live { 1 } else { 0 },
        "result": res.as_ref().map(|r| r.0).unwrap_or(0), "resultName": res.as_ref().map(|r| r.1.clone()).unwrap_or_default(),
    });
    if live { let pd = pend.unwrap(); out.put("pendLinked", link_save(pd.linked_save)); out.put("pendDevice", link_save(pd.device_save)); }
    out
}

/// A one-time token for a device on the login screen (preLink).
pub fn new_device_link_token(device: &str) -> String {
    let key = device.trim().to_string();
    let now = now_ms();
    TOKENS.with(|t| t.borrow_mut().retain(|_, v| v.device.as_deref() != Some(&key) && v.exp >= now));
    DEVICE_RESULTS.with(|d| d.borrow_mut().retain(|_, v| v.2 >= now));
    let token = rand_token();
    TOKENS.with(|t| t.borrow_mut().insert(token.clone(), Token { user_id: None, device: Some(key), exp: now + TOKEN_MS }));
    DEVICE_RESULTS.with(|d| d.borrow_mut().insert(token.clone(), (0, String::new(), now + 3 * TOKEN_MS)));
    token
}

/// preLinkState: the result of a login-screen link (0 while the player has not confirmed on the website yet).
pub fn device_link_state(token: &str) -> Value {
    DEVICE_RESULTS.with(|d| match d.borrow().get(token) {
        Some(r) if r.2 >= now_ms() => json!({ "result": r.0, "username": r.1 }),
        _ => json!({ "result": -1, "username": "" }), // unknown / expired: the game starts over
    })
}

/// A one-time token for save `user_id` (9111).
pub fn new_link_token(user_id: i64) -> String {
    let now = now_ms();
    TOKENS.with(|t| t.borrow_mut().retain(|_, v| v.user_id != Some(user_id) && v.exp >= now));
    let token = rand_token();
    TOKENS.with(|t| t.borrow_mut().insert(token.clone(), Token { user_id: Some(user_id), device: None, exp: now + TOKEN_MS }));
    token
}

fn device_text(code: i64) -> &'static str {
    match code {
        Cd::LINKED => "Linked! Go back to the game and tap to start: your new profile is linked from the start.",
        Cd::SWITCHED => "Linked! Go back to the game and tap to start: you continue your linked profile.",
        Cd::CHOOSE => "This phone already has a profile and your Penumbra account has another one. Start the game and choose which one to keep in Settings -> Link Account.",
        Cd::ALREADY_LINKED => "This phone's profile is already linked to another Penumbra account.",
        _ => "Something went wrong. Try again in the game.",
    }
}
fn result_text(code: i64) -> &'static str {
    match code {
        Cd::LINKED => "Linked! You can go back to the game.",
        Cd::SWITCHED => "This phone now plays your linked profile. Go back to the game: it reconnects by itself.",
        Cd::CHOOSE => "Your Penumbra account already has another profile. Go back to the game and choose which one to keep.",
        Cd::ALREADY_LINKED => "This game profile is already linked to another Penumbra account.",
        _ => "Something went wrong. Try again in the game.",
    }
}

/// confirmFor of a login-screen token: the device may have no save yet.
fn confirm_device(user: &PenUser, device: &str, token: &str) -> i64 {
    let result;
    if let Some(own) = device_user_of(device) {
        // a save already: exactly as linking it in the game
        result = apply_link(user.id, &user.username, own);
        if result == Cd::CHOOSE { CHOOSING.with(|m| m.borrow_mut().insert(own, (user.id, user.username.clone()))); }
        else if result != Cd::SWITCHED { RESULTS.with(|m| m.borrow_mut().insert(own, (result, user.username.clone()))); }
    } else if let Some(linked) = account_of_penumbra(user.id) {
        move_device(device, linked); // its next login plays the linked save
        set_penumbra_name(linked, &user.username);
        result = Cd::SWITCHED;
    } else {
        let user_id = device_account(device); // the save id only; the first login creates the save as for any new player
        link_penumbra(user.id, user_id);
        NAMES_TO_SAVE.with(|m| m.borrow_mut().insert(user_id, user.username.clone()));
        result = Cd::LINKED;
    }
    let exp = DEVICE_RESULTS.with(|d| d.borrow().get(token).map(|r| r.2)).unwrap_or(now_ms() + 3 * TOKEN_MS);
    DEVICE_RESULTS.with(|d| d.borrow_mut().insert(token.to_string(), (result, user.username.clone(), exp)));
    winfo!("link window (login screen): device {}… + penumbra {} ({}) -> {result}", device.chars().take(8).collect::<String>(), user.id, user.username);
    result
}

/// linkConfirm with a Penumbra user already checked.
pub fn confirm_for(user: &PenUser, token: &str) -> (u16, Value) {
    let t = TOKENS.with(|m| m.borrow().get(token).cloned());
    let expired = (410, json!({ "error": "This link has expired. Tap \"Link Account\" in the game again." }));
    let Some(t) = t.filter(|t| t.exp >= now_ms()) else { TOKENS.with(|m| m.borrow_mut().remove(token)); return expired };
    TOKENS.with(|m| m.borrow_mut().remove(token));
    if let Some(dev) = &t.device {
        let dr = confirm_device(user, dev, token);
        return (200, json!({ "result": dr, "username": user.username, "message": device_text(dr) }));
    }
    let Some(uid) = t.user_id else { return expired };
    let result = apply_link(user.id, &user.username, uid);
    if result == Cd::CHOOSE { CHOOSING.with(|m| m.borrow_mut().insert(uid, (user.id, user.username.clone()))); }
    winfo!("link window: save {uid} + penumbra {} ({}) -> {result}", user.id, user.username);
    // the game may be in the background and disconnected: push when connected, otherwise the window gets it with its next 9110
    match session_of(uid) {
        Some(s) if result != Cd::SWITCHED => s.send(9112, json!({ "result": result, "username": user.username })),
        _ => { RESULTS.with(|m| m.borrow_mut().insert(uid, (result, user.username.clone()))); }
    }
    (200, json!({ "result": result, "username": user.username, "message": result_text(result) }))
}

/// POST /usercenter/linkConfirm {token} with the Penumbra bearer.
pub async fn confirm_game_link(bearer: &str, token: &str) -> (u16, Value) {
    let Some(u) = penumbra_user(bearer).await else { return (401, json!({ "error": "Sign in again." })) };
    confirm_for(&u, token)
}

/// 9113: the player's choice in the window (1 keep the linked save, 2 keep this device's save).
pub fn choose_for(user_id: i64, choice_num: i64) -> Value {
    let ch = CHOOSING.with(|m| m.borrow().get(&user_id).cloned());
    let choice = match choice_num { 1 => "keep", 2 => "device", _ => "" };
    let Some((pid, name)) = ch.filter(|_| !choice.is_empty()) else { return json!({ "ok": 0, "error": "Nothing to choose any more. Tap \"Link Account\" again." }) };
    let r = resolve_pending(pid, choice);
    CHOOSING.with(|m| m.borrow_mut().remove(&user_id));
    match r {
        Err((_, e)) => json!({ "ok": 0, "error": e }),
        Ok((_, kept)) => { set_penumbra_name(kept, &name); json!({ "ok": 1 }) } // the save that lost is kicked by resolve_pending
    }
}

pub fn register() {
    on(9110, |s, _req, hdr| {
        if s.user_id.get() == 0 { return s.send_with(9110, json!({}), SendOpts::err(hdr, 1)); }
        s.reply(9110, link_state(s.user_id.get()), hdr);
    });
    on(9111, |s, _req, hdr| {
        if s.user_id.get() == 0 { return s.send_with(9111, json!({}), SendOpts::err(hdr, 1)); }
        let base = config().app_url.trim_end_matches('/').to_string() + "/";
        s.reply(9111, json!({ "url": format!("{base}account.html#link={}", new_link_token(s.user_id.get())) }), hdr);
    });
    on(9113, |s, req, hdr| { let r = choose_for(s.user_id.get(), req.gi("choice")); s.reply(9113, r, hdr); });
}
