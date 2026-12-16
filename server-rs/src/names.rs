//! Staff badges next to player names: an invisible mark (MARK + one role character) appended to the name in everything the server
//! sends; the client's StaffBadges finds it and shows the Official icon. A name a player picks never keeps these characters.
use crate::jx::*;
use crate::players::load_player;
use crate::util::now_ms;
use serde_json::Value;
use std::cell::RefCell;
use std::collections::HashMap;

pub const BADGES: [&str; 4] = ["developer", "moderator", "tester", "official"];
const MARK: char = '\u{2063}';
fn role_char(b: &str) -> char {
    match b { "developer" => '\u{200B}', "moderator" => '\u{200C}', "tester" => '\u{200D}', _ => '\u{2060}' }
}
fn invisible(c: char) -> bool {
    matches!(c, '\u{200B}'..='\u{200F}' | '\u{202A}'..='\u{202E}' | '\u{2060}'..='\u{206F}' | '\u{FEFF}')
}

/// A name as a player typed it, without zero-width / direction characters.
pub fn clean_name(s: &str) -> String { s.chars().filter(|c| !invisible(*c)).collect() }

thread_local! {
    static STAFF: RefCell<fn(i64) -> Option<String>> = RefCell::new(|_| None);
    static CACHE: RefCell<HashMap<i64, (Option<String>, i64)>> = RefCell::new(HashMap::new());
}
/// admin.rs registers the staff lookup (staff roles live there).
pub fn set_staff_badge_lookup(f: fn(i64) -> Option<String>) {
    STAFF.with(|s| *s.borrow_mut() = f);
    CACHE.with(|c| c.borrow_mut().clear());
}

pub fn badge_of(user_id: i64, rec: Option<&Value>) -> Option<String> {
    if let Some((b, until)) = CACHE.with(|c| c.borrow().get(&user_id).cloned()) { if until > now_ms() { return b; } }
    let loaded;
    let p: Option<&Value> = match rec { Some(r) => Some(r), None => { loaded = load_player(user_id); loaded.as_ref() } };
    let own_badge = p.map(|p| p.gs("badge").to_string()).unwrap_or_default();
    let b: Option<String> = if own_badge == "none" { None }
        else if BADGES.contains(&own_badge.as_str()) { Some(own_badge) }
        else { let f = STAFF.with(|s| *s.borrow()); f(user_id).or_else(|| if p.map(|p| p.gb("tester")).unwrap_or(false) { Some("tester".to_string()) } else { None }) };
    CACHE.with(|c| c.borrow_mut().insert(user_id, (b.clone(), now_ms() + 30_000)));
    b
}
pub fn forget_badge(user_id: i64) { CACHE.with(|c| c.borrow_mut().remove(&user_id)); }

/// The name as the client should show it: the stored name plus the badge mark, if any.
pub fn shown_name(user_id: i64, nickname: &str, rec: Option<&Value>) -> String {
    if nickname.is_empty() || user_id == 0 { return nickname.to_string(); }
    match badge_of(user_id, rec) {
        Some(b) => format!("{nickname}{MARK}{}", role_char(&b)),
        None => nickname.to_string(),
    }
}
