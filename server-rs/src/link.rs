//! Penumbra account linking and gift codes, both through the game's existing gift-code box (Settings -> Gift code).
//! The website signs in with Penumbra and calls POST /usercenter/linkCode; the server checks the token with Penumbra and issues a
//! one-time 8-character code (10 minutes). In the game, receiveCdKey {userId, cdKeyCode} with that code links the save, switches
//! the device to the already linked save, or waits for the player's choice (account.rs).
use crate::accounts::*;
use crate::admin::{redeem_gift_code, Gift};
use crate::arena::{arena_of, rank_of, STANDARD};
use crate::config::config;
use crate::game::session_of;
use crate::jx::*;
use crate::mail::send_mail_default;
use crate::players::{load_player, save_player};
use crate::util::*;
use crate::{winfo, wwarn};
use rand::Rng;
use serde_json::{json, Value};
use std::cell::RefCell;
use std::collections::HashMap;

pub struct Cd;
impl Cd {
    pub const OK: i64 = 0;
    pub const WRONG: i64 = 160401; // "Incorrect code"
    pub const EXPIRED: i64 = 160402;
    pub const USED: i64 = 160406;
    pub const LINKED: i64 = 160490; // "Account linked to Penumbra"
    pub const SWITCHED: i64 = 160491; // "Linked account selected, restart the game"
    pub const GIFT: i64 = 160492; // "Gift sent to your mail"
    pub const ALREADY_LINKED: i64 = 160493;
    pub const CHOOSE: i64 = 160494; // choose which save to keep on the account page
}

/// A link that would replace a save: waits for the player's choice on the website (account.rs). Per Penumbra user.
#[derive(Clone)]
pub struct PendingLink { pub pid: i64, pub device: String, pub device_save: i64, pub linked_save: i64, pub exp: i64 }
const PENDING_MS: i64 = 30 * 60_000;

thread_local! {
    static PENDING: RefCell<HashMap<i64, PendingLink>> = RefCell::new(HashMap::new());
    static CODES: RefCell<HashMap<String, (i64, String, i64)>> = RefCell::new(HashMap::new()); // code -> (pid, name, exp)
}
pub fn pending_of(pid: i64) -> Option<PendingLink> {
    PENDING.with(|m| {
        let mut m = m.borrow_mut();
        match m.get(&pid) { Some(x) if x.exp < now_ms() => { m.remove(&pid); None } Some(x) => Some(x.clone()), None => None }
    })
}
pub fn set_pending(x: PendingLink) { PENDING.with(|m| m.borrow_mut().insert(x.pid, x)); }
pub fn clear_pending(pid: i64) { PENDING.with(|m| m.borrow_mut().remove(&pid)); }

/// A save with nothing to lose: level 1, no wins, no Star Road stars, no Standard rank points.
fn is_fresh(user_id: i64) -> bool {
    let Some(mut p) = load_player(user_id) else { return true };
    let (wins, stars) = { let a = arena_of(&mut p); (a.gi("winBattleCount"), a.gi("stars")) };
    p.gi("playerLv") <= 1 && wins == 0 && stars == 0 && rank_of(&mut p, STANDARD).gi("score") == 0
}

const ALPHABET: &[u8] = b"BCDFGHJKLMNPQRSTVWXZ23456789";

#[derive(Clone)]
pub struct PenUser { pub id: i64, pub username: String, pub role: String }

/// Penumbra user behind an access token, or None. The token must have been issued to our app.
pub async fn penumbra_user(token: &str) -> Option<PenUser> {
    if token.is_empty() { return None; }
    let url = format!("{}/api/userinfo.php", config().penumbra_url);
    let bearer = format!("Bearer {token}");
    let res = tokio::task::spawn_blocking(move || {
        ureq::get(&url).set("Authorization", &bearer).timeout(std::time::Duration::from_secs(8)).call().ok().and_then(|r| r.into_json::<Value>().ok())
    }).await.ok().flatten();
    let Some(j) = res else { wwarn!("penumbra userinfo failed"); return None };
    let u = j.g("user");
    if !u.is_object() || j.gt("app") != config().penumbra_app_id { return None; }
    Some(PenUser { id: u.gi("id"), username: u.gt("username"), role: u.gt("role") })
}

/// POST /usercenter/linkCode handler body.
pub async fn issue_link_code(bearer: &str) -> (u16, Value) {
    let Some(u) = penumbra_user(bearer).await else { return (401, json!({ "error": "invalid_token" })) };
    let now = now_ms();
    CODES.with(|c| c.borrow_mut().retain(|_, v| v.0 != u.id && v.2 >= now));
    let code: String = (0..8).map(|_| ALPHABET[rand::thread_rng().gen_range(0..ALPHABET.len())] as char).collect();
    let exp = now + 10 * 60_000;
    CODES.with(|c| c.borrow_mut().insert(code.clone(), (u.id, u.username.clone(), exp)));
    let linked = account_of_penumbra(u.id);
    (200, json!({ "code": code, "expires": exp / 1000, "linkedUserId": linked, "username": u.username }))
}

/// Link game save `user_id` (playing now) to Penumbra user `pid`.
pub fn apply_link(pid: i64, name: &str, user_id: i64) -> i64 {
    let s = session_of(user_id);
    let owner = account_of_penumbra(pid);
    let Some(owner) = owner else {
        if penumbra_of(user_id).is_some() { return Cd::ALREADY_LINKED; }
        link_penumbra(pid, user_id);
        set_penumbra_name(user_id, name);
        winfo!("user {user_id} linked to penumbra {pid} ({name})");
        return Cd::LINKED;
    };
    if owner == user_id { set_penumbra_name(user_id, name); return Cd::LINKED; }
    let Some(dev) = device_of_user(user_id) else { return Cd::WRONG };
    if penumbra_of(user_id).is_none() && !is_fresh(user_id) {
        // the device's save would be left behind: ask first
        set_pending(PendingLink { pid, device: dev, device_save: user_id, linked_save: owner, exp: now_ms() + PENDING_MS });
        winfo!("link of penumbra {pid}: device save {user_id} vs linked save {owner}, waiting for the choice");
        return Cd::CHOOSE;
    }
    move_device(&dev, owner);
    set_penumbra_name(owner, name);
    winfo!("device of user {user_id} switched to linked account {owner} (penumbra {pid})");
    if let Some(s) = s { std::mem::forget(set_timeout(1500, move || s.destroy())); } // the client reconnects and logs in as the linked account
    Cd::SWITCHED
}

/// The Penumbra user name shown in the game's Link Account window (player.penumbraName).
pub fn set_penumbra_name(user_id: i64, name: &str) {
    let Some(mut p) = load_player(user_id) else { return };
    if name.is_empty() || p.gs("penumbraName") == name { return; }
    p.put("penumbraName", name);
    save_player(&p);
}

/// receiveCdKey {userId, cdKeyCode}: only from the address of that player's live game session.
pub fn receive_cd_key(req: &Value, ip: &str) -> Value {
    let user_id = req.gi("userId");
    let raw: String = req.gt("cdKeyCode").trim().to_uppercase().chars().filter(|c| c.is_ascii_uppercase() || c.is_ascii_digit()).collect();
    let s = session_of(user_id);
    if s.as_ref().map(|s| s.ip != ip).unwrap_or(true) || raw.is_empty() { return json!({ "code": Cd::WRONG }); }
    let link = CODES.with(|c| c.borrow_mut().remove(&raw));
    if let Some((pid, name, exp)) = link {
        if exp < now_ms() { return json!({ "code": Cd::EXPIRED }); }
        return json!({ "code": apply_link(pid, &name, user_id) });
    }
    match redeem_gift_code(&raw, user_id) {
        Gift::Unknown => json!({ "code": Cd::WRONG }),
        Gift::Expired => json!({ "code": Cd::EXPIRED }),
        Gift::Used => json!({ "code": Cd::USED }),
        Gift::Ok { title, text, items } => {
            let Some(mut p) = load_player(user_id) else { return json!({ "code": Cd::WRONG }) };
            send_mail_default(&mut p, &title, &text, &items);
            save_player(&p);
            json!({ "code": Cd::GIFT })
        }
    }
}

#[allow(dead_code)]
fn _u() { let _ = (Cd::OK, Cd::EXPIRED); }
