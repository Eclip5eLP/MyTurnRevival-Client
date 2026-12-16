//! Website account page API (website/account.html; same origin through the /usercenter/ route). All POST, JSON.
//!   webConfig / globalStats / downloadState (public)   account / linkCode / linkConfirm / linkResolve (Penumbra bearer)
//! Model: Penumbra account <-> save is one-to-one (accounts.json `penumbra`); a device plays one save (`devices`). Detached saves
//! stay on disk and are listed in `detached` for admin recovery.
use crate::accounts::*;
use crate::admin::{downloads_state, event, staff_role, stats};
use crate::arena::{arena_of, rank_of, PEAK, STANDARD};
use crate::career::current_chapter;
use crate::cfg::{row, rows, rows_shared};
use crate::config::config;
use crate::game::{session_of, sessions};
use crate::jx::*;
use crate::link::*;
use crate::linkwindow::confirm_game_link;
use crate::players::load_player;
use crate::ranking::leaderboard;
use crate::util::*;
use crate::winfo;
use serde_json::{json, Value};
use std::cell::RefCell;
use std::collections::HashMap;

pub type Reply = (u16, Value);
fn ok(body: Value) -> Reply { (200, body) }

// Penumbra tokens are checked with Penumbra once a minute at most per token.
thread_local! {
    static USER_CACHE: RefCell<HashMap<String, (Option<PenUser>, i64)>> = RefCell::new(HashMap::new());
    static STATS_CACHE: RefCell<Option<(i64, Value)>> = RefCell::new(None);
}
async fn who(bearer: &str) -> Option<PenUser> {
    if bearer.is_empty() { return None; }
    if let Some((u, until)) = USER_CACHE.with(|c| c.borrow().get(bearer).cloned()) { if until > now_ms() { return u; } }
    let u = penumbra_user(bearer).await;
    USER_CACHE.with(|c| { let mut c = c.borrow_mut(); if c.len() > 5000 { c.clear(); } c.insert(bearer.to_string(), (u.clone(), now_ms() + 60_000)); });
    u
}

fn lang(key: &str) -> String { text(row("Cfg_Language_Json", key).g("en")) }
fn rank_name(mode: i64, rank: i64) -> String {
    if mode == PEAK { return format!("Tier {rank}"); }
    let r = rows_shared("Cfg_Rank_Json").into_iter().find(|r| r.gi("mods") == mode && r.gi("rank") == rank);
    let n = r.map(|r| lang(&r.gt("rankName_language"))).unwrap_or_default();
    if n.is_empty() { format!("Tier {rank}") } else { n }
}
fn star_road_level(stars: i64) -> i64 {
    let mut lv = 1;
    for r in rows_shared("Cfg_ArenaStarTotal_Json") { if r.gi("totalStar") <= stars { lv = lv.max(r.gi("lv")); } }
    lv
}

/// What the account page shows about a save (read-only: the season rollover is not saved here).
pub fn save_summary(p: &mut Value) -> Value {
    let item = |p: &Value, id: i64| p.ga("items").iter().find(|i| i.gi("itemid") == id).map(|i| i.gi("itemnum")).unwrap_or(0);
    let uid = p.gi("userId");
    let (wins, stars) = { let a = arena_of(p); (a.gi("winBattleCount"), a.gi("stars")) };
    let std = rank_of(p, STANDARD);
    let draft = rank_of(p, PEAK);
    json!({
        "userId": uid, "nickname": p.g("nickname"), "level": p.g("playerLv"), "createdAt": p.g("createdAt"), "lastLogin": p.g("lastLoginDate"), "loginDays": p.g("loginDays"),
        "online": session_of(uid).is_some(), "heroes": p.ga("roles").len(), "skins": p.ga("roles").iter().map(|r| r.ga("skins").len()).sum::<usize>(),
        "gold": item(p, 120600), "crystals": item(p, 120601), "likes": p.gi("likes"), "chapter": current_chapter(p), "wins": wins,
        "starRoad": { "stars": stars, "level": star_road_level(stars) },
        "ranked": { "rank": std.g("rank"), "name": rank_name(STANDARD, std.gi("rank")), "points": std.g("score"), "best": std.g("maxScore"), "season": std.g("season") },
        "draft": { "rank": draft.g("rank"), "name": rank_name(PEAK, draft.gi("rank")), "points": draft.g("score") },
    })
}
pub fn summary_of(user_id: i64) -> Option<Value> { load_player(user_id).map(|mut p| save_summary(&mut p)) }

pub async fn account_api(name: &str, bearer: &str, body: &Value) -> Option<Reply> {
    match name {
        "webConfig" => Some(ok(json!({ "penumbraUrl": config().penumbra_url, "appId": config().penumbra_app_id }))),
        "globalStats" => Some(ok(global_stats())),
        "downloadState" => { let (on, message) = downloads_state(); Some(ok(json!({ "on": on, "message": message }))) }
        "linkConfirm" => Some(confirm_game_link(bearer, &body.gt("token")).await),
        "linkCode" => Some(issue_link_code(bearer).await),
        "account" => {
            let Some(u) = who(bearer).await else { return Some((401, json!({ "error": "Sign in again." }))) };
            let save_id = account_of_penumbra(u.id);
            let pend = pending_of(u.id);
            Some(ok(json!({
                "user": { "id": u.id, "username": u.username },
                "staff": staff_role(&u), // owner / admin / moderator: the page shows a button to the admin panel
                "save": save_id.and_then(summary_of),
                "devices": save_id.map(|s| devices_of_user(s).len()).unwrap_or(0),
                "pending": pend.map(|p| json!({ "linked": summary_of(p.linked_save), "device": summary_of(p.device_save), "expires": p.exp / 1000 })),
            })))
        }
        "linkResolve" => {
            let Some(u) = who(bearer).await else { return Some((401, json!({ "error": "Sign in again." }))) };
            match resolve_pending(u.id, &body.gt("choice")) {
                Ok((save, kept)) => { set_penumbra_name(kept, &u.username); Some(ok(json!({ "ok": true, "save": save }))) }
                Err((status, error)) => Some((status, json!({ "error": error }))),
            }
        }
        _ => None,
    }
}

/// Answer a pending link of Penumbra user `pid`: "keep" keeps the linked save (the asking device switches to it, its own save is
/// detached); "device" moves the Penumbra account to the device's save (the old linked save is detached, its devices follow).
/// Ok((summary of the kept save, kept save id)).
pub fn resolve_pending(pid: i64, choice: &str) -> Result<(Value, i64), (u16, String)> {
    let Some(pend) = pending_of(pid) else { return Err((409, "There is no link waiting for a choice (it may have expired). Start the link again.".into())) };
    clear_pending(pid);
    // the situation must still be the one the player saw
    if account_of_penumbra(pid) != Some(pend.linked_save) || device_of_user(pend.device_save).is_none() {
        return Err((409, "Something changed in the meantime. Start the link again.".into()));
    }
    if choice == "keep" {
        move_device(&pend.device, pend.linked_save);
        mark_detached(pend.device_save, pid, "link choice: kept the linked save");
        event("link", pend.device_save, json!({ "penumbra": pid, "choice": choice, "kept": pend.linked_save, "detached": pend.device_save }));
        winfo!("penumbra {pid}: kept save {}; device save {} detached", pend.linked_save, pend.device_save);
        kick(pend.device_save);
        return Ok((summary_of(pend.linked_save).unwrap_or(Value::Null), pend.linked_save));
    }
    if choice == "device" {
        link_penumbra(pid, pend.device_save);
        for d in devices_of_user(pend.linked_save) { move_device(&d, pend.device_save); }
        mark_detached(pend.linked_save, pid, "link choice: replaced by a device save");
        event("link", pend.device_save, json!({ "penumbra": pid, "choice": choice, "kept": pend.device_save, "detached": pend.linked_save }));
        winfo!("penumbra {pid}: moved to save {}; old save {} detached", pend.device_save, pend.linked_save);
        kick(pend.linked_save);
        return Ok((summary_of(pend.device_save).unwrap_or(Value::Null), pend.device_save));
    }
    set_pending(pend); // unknown choice: keep waiting
    Err((400, "Unknown choice.".into()))
}

/// End a save's live connection; its client reconnects and logs in with whatever its device now points at.
fn kick(user_id: i64) {
    if let Some(s) = session_of(user_id) { std::mem::forget(set_timeout(1000, move || s.destroy())); }
}

fn global_stats() -> Value {
    if let Some((at, v)) = STATS_CACHE.with(|c| c.borrow().clone()) { if now_ms() - at < 5 * 60_000 { return v; } }
    let week = stats(7);
    let today = stats(1);
    let acc = account_stats();
    let ranks = rows_shared("Cfg_Rank_Json");
    let top: Vec<Value> = leaderboard(STANDARD).iter().take(10).enumerate().map(|(i, r)| {
        let score = r.gf("score");
        let rank = ranks.iter().filter(|x| x.gi("mods") == STANDARD && x.gf("totalPoint") <= score).map(|x| x.gi("rank")).fold(1, i64::max);
        json!({ "place": i + 1, "nickname": r.g("nickname"), "points": r.g("score"), "rank": rank_name(STANDARD, rank) })
    }).collect();
    let sum_days = |s: &Value| -> i64 { s.ga("days").iter().map(|d| d.gi("battles")).sum() };
    let v = json!({
        "players": acc.g("accounts"), "online": sessions().iter().filter(|s| s.user_id.get() != 0).count(), "battlesToday": sum_days(&today), "battlesWeek": sum_days(&week),
        "activeWeek": week.g("activeUsers"),
        "topHeroes": week.ga("heroes").iter().take(5).map(|h| json!({ "name": h.g("name"), "played": h.g("played"), "winRate": (h.gf("winRate") * 100.0).round() })).collect::<Vec<_>>(),
        "leaderboard": top, "updated": now_ms() / 1000,
    });
    STATS_CACHE.with(|c| *c.borrow_mut() = Some((now_ms(), v.clone())));
    v
}
