//! Ranking / Star Road requests (NewArenaController): 1441 info, 1442 leaderboard, 1446/1447 Star Road claims, 1449 season reward, 3000 lobby board.
use crate::arena::*;
use crate::cards::{card_star, cards_of};
use crate::game::{on, SendOpts};
use crate::jx::*;
use crate::names::shown_name;
use crate::peak_state::new_peak_msg;
use crate::players::{board_version, load_player, player_views, save_player};
use std::collections::HashMap;
use std::rc::Rc;
use crate::social_store::{save_store, store};
use serde_json::{json, Value};

pub fn register() {
    on(1441, |s, _req, hdr| {
        let Some(mut p) = load_player(s.user_id.get()) else { return s.send_with(1441, json!({}), SendOpts::err(hdr, 1)) };
        let uid = p.gi("userId");
        let body = json!({ "newArena": new_arena_msg(&mut p), "rankOrder": leaderboard_position(STANDARD, uid),
            "rank": ranking_msg(&mut p, RANKED), "standard": ranking_msg(&mut p, STANDARD), "newPeak": new_peak_msg(&mut p) });
        s.reply(1441, body, hdr);
        save_player(&p);
    });

    // request1442 {month, battleType}: leaderboard of a season (200 entries).
    on(1442, |s, req, hdr| {
        let mode = if req.gi("battleType") == RANKED { RANKED } else { STANDARD };
        let list = season_board(mode, &asked_season(req.g("month"), mode));
        let ranks: Vec<Value> = list.iter().take(200).enumerate().map(|(i, r)| { let mut r = r.clone(); r.put("order", i as i64 + 1); r }).collect();
        let uid = s.user_id.get();
        let mine = ranks.iter().find(|r| r.gi("userId") == uid).cloned()
            .unwrap_or_else(|| json!({ "order": 0, "userId": uid, "nickname": "", "signature": "", "avatar": "", "rank": tier_points(0), "score": 0, "ty": if mode == RANKED { 5 } else { 7 }, "star": 0 }));
        let months: Vec<String> = season_list(mode).iter().map(|m| month_label(m)).collect();
        s.reply(1442, json!({ "ranks": ranks, "selfRank": mine, "months": months, "battleType": mode }), hdr);
    });

    // request3000 {rankType, rankId, month}: lobby Leaderboard.
    on(3000, |s, req, hdr| {
        let rank_type = req.gi("rankType");
        let mode = if rank_type == 7 { STANDARD } else if rank_type == 5 { RANKED } else { 0 };
        let mut p = load_player(s.user_id.get());
        let uid = s.user_id.get();
        let (nick, sig, avatar) = match &p { Some(p) => (shown_name(p.gi("userId"), &p.gt("nickname"), Some(p)), p.gt("signature"), p.gt("avatar")), None => (String::new(), String::new(), String::new()) };
        if (1..=3).contains(&rank_type) {
            let card_id = req.gi("rankId");
            let months = board_months();
            let raw = req.gt("month");
            let asked = if raw == ALL_OPTION { ALL_TIME.to_string() } else { raw.trim_end_matches('/').to_string() };
            let month = if months.contains(&asked) { asked } else { ALL_TIME.to_string() };
            let ranks: Vec<Value> = card_board(card_id, &month).iter().take(200).enumerate().map(|(i, r)| { let mut r = r.clone(); r.put("ty", rank_type); r.put("order", i as i64 + 1); r }).collect();
            let mine = ranks.iter().find(|r| r.gi("userId") == uid).cloned();
            let own = p.as_mut().map(|p| card_wins(p, card_id, &month)).unwrap_or(0);
            let mine = mine.unwrap_or_else(|| json!({ "order": 0, "userId": uid, "nickname": nick, "signature": sig, "avatar": avatar, "rank": 0, "score": own, "ty": rank_type, "star": own }));
            let months_out: Vec<String> = months.iter().map(|m| if m == ALL_TIME { ALL_OPTION.to_string() } else { format!("{m}/") }).collect();
            return s.reply(3000, json!({ "rankType": rank_type, "ranks": ranks, "selfRank": mine, "months": months_out, "nextRefreshTime": season_end() }), hdr);
        }
        let season = if mode != 0 { asked_season(req.g("month"), mode) } else { season_key_now() };
        let ranks: Vec<Value> = if mode != 0 { season_board(mode, &season).iter().take(200).enumerate().map(|(i, r)| { let mut r = r.clone(); r.put("order", i as i64 + 1); r }).collect() } else { vec![] };
        let mine = ranks.iter().find(|r| r.gi("userId") == uid).cloned();
        let rec = match (&mut p, mode) { (Some(p), m) if m != 0 => Some(rank_of(p, m)), _ => None };
        let past = season != season_key_now();
        let score = if past { 0 } else { rec.as_ref().map(|r| r.gi("score")).unwrap_or(0) };
        let stars = p.as_mut().map(|p| arena_of(p).gi("stars")).unwrap_or(0);
        let mine = mine.unwrap_or_else(|| json!({ "order": 0, "userId": uid, "nickname": nick, "signature": sig, "avatar": avatar, "rank": tier_points(score), "score": score, "ty": rank_type, "star": stars }));
        let months: Vec<String> = if mode != 0 { season_list(mode).iter().map(|m| month_label(m)).collect() } else { vec![] };
        let next = p.as_mut().map(|p| ranking_msg(p, if mode != 0 { mode } else { STANDARD }).gi("nextSeasonEndTime")).unwrap_or(0);
        s.reply(3000, json!({ "rankType": rank_type, "ranks": ranks, "selfRank": mine, "months": months, "nextRefreshTime": next }), hdr);
    });

    // Star Road: request1446 {module 1 = StarReward, param = tier} claims a tier, request1447 {module, param, sItemId} a choice tier.
    on(1446, |s, req, hdr| {
        let module = if req.has("module") { req.gi("module") } else { 1 };
        let mut p = load_player(s.user_id.get());
        let res = match (&mut p, module) { (Some(p), 1) => claim_star_reward(p, req.gi("param"), 0), _ => None };
        let (Some(mut p), Some(res)) = (p, res) else {
            return s.send_with(1446, json!({ "rewardType": req.gi("module"), "module": req.gi("module"), "awards": [], "items": [] }), SendOpts::err(hdr, 1));
        };
        save_player(&p);
        s.reply(1446, json!({ "rewardType": module, "module": module, "awards": res.awards, "items": item_records(&res.items, 0), "newArena": new_arena_msg(&mut p),
            "rank": ranking_msg(&mut p, RANKED), "dcAwards": [], "unlock": 0 }), hdr);
    });
    on(1447, |s, req, hdr| {
        let module = if req.has("module") { req.gi("module") } else { 1 };
        let mut p = load_player(s.user_id.get());
        let res = match (&mut p, module) { (Some(p), 1) => claim_star_reward(p, req.gi("param"), req.gi("sItemId")), _ => None };
        let (Some(mut p), Some(res)) = (p, res) else {
            return s.send_with(1447, json!({ "awards": [], "animType": req.gi("animType"), "itemId": req.gi("sItemId") }), SendOpts::err(hdr, 1));
        };
        save_player(&p);
        let item_id = if res.dust_item_id != 0 { res.dust_item_id } else { req.gi("sItemId") };
        s.reply(1447, json!({ "awards": res.awards, "newArena": new_arena_msg(&mut p), "rank": ranking_msg(&mut p, RANKED), "animType": req.gi("animType"), "itemId": item_id,
            "showAwards": [], "secondAwards": [] }), hdr);
    });

    // request1448 "receive season reward": no caller in 2.1; season rewards go by mail.
    on(1448, |s, _req, hdr| s.reply(1448, json!({ "award": [] }), hdr));

    // request1449 {module, battleType, id}: module 2 = Rank Chest tier, otherwise the finished season's reward.
    on(1449, |s, req, hdr| {
        let mode = if req.gi("battleType") == RANKED { RANKED } else { STANDARD };
        let mut p = load_player(s.user_id.get());
        let awards = match &mut p { None => None, Some(p) => if req.gi("module") == 2 { claim_rank_chest(p, mode, req.gi("id")) } else { claim_season_reward(p, mode) } };
        let (Some(mut p), Some(awards)) = (p, awards) else { return s.send_with(1449, json!({ "battleType": mode, "awards": [] }), SendOpts::err(hdr, 1)) };
        save_player(&p);
        s.reply(1449, json!({ "battleType": mode, "awards": awards, "ranking": ranking_msg(&mut p, mode), "standard": ranking_msg(&mut p, STANDARD) }), hdr);
    });
}

fn row_of(p: &mut Value, mode: i64) -> Value {
    let rec = rank_of(p, mode);
    let name = shown_name(p.gi("userId"), &p.gt("nickname"), Some(p));
    json!({ "userId": p.g("userId"), "nickname": name, "signature": p.g("signature"), "avatar": p.g("avatar"), "rank": tier_points(rec.gi("score")), "score": rec.g("score"),
        "ty": if mode == RANKED { 5 } else { 7 }, "star": arena_of(p).g("stars") })
}
fn by_score(a: &Value, b: &Value) -> std::cmp::Ordering { b.gf("score").partial_cmp(&a.gf("score")).unwrap().then(b.gf("star").partial_cmp(&a.gf("star")).unwrap()) }

/// NewArenaRank.rank: the points the client picks the tier icon from. UILobbyArenaNormalRankItem only sets the icon when rank >= 1, and
/// the list reuses its rows, so a player at 0 points (not played since the season reset) showed the icon of whoever that row showed
/// before (live report 2026-12-13). 0 and 1 are the same lowest tier, and the score column shows `score`, so 1 is sent instead of 0.
fn tier_points(score: i64) -> i64 { score.max(1) }

// Boards are built from the in-memory player views (players.rs player_views, no disk reads) and kept until a view changes (board_version),
// the season / month changes (part of the key) or 30 s pass (names carry staff badges from outside the save, names.rs caches those for
// 30 s too). The rows are shared: callers must not change them.
struct Board { ver: u64, at: std::time::Instant, rows: Rc<Vec<Value>>, pos: Option<Rc<HashMap<i64, i64>>> }
thread_local! { static BOARDS: std::cell::RefCell<HashMap<String, Board>> = std::cell::RefCell::new(HashMap::new()); }
fn with_board<R>(key: &str, build: impl FnOnce() -> Vec<Value>, f: impl FnOnce(&mut Board) -> R) -> R {
    let ver = board_version();
    let fresh = BOARDS.with(|b| b.borrow().get(key).map(|e| e.ver == ver && e.at.elapsed().as_secs() <= 30).unwrap_or(false));
    if !fresh {
        let rows = Rc::new(build());
        BOARDS.with(|b| { let mut b = b.borrow_mut(); if b.len() > 500 { b.clear(); } b.insert(key.to_string(), Board { ver, at: std::time::Instant::now(), rows, pos: None }); });
    }
    BOARDS.with(|b| f(b.borrow_mut().get_mut(key).unwrap()))
}
fn cached_board(key: &str, build: impl FnOnce() -> Vec<Value>) -> Rc<Vec<Value>> { with_board(key, build, |e| e.rows.clone()) }

/// A player's place on the current board of a mode (1 = first), 0 if not on it.
pub fn leaderboard_position(mode: i64, uid: i64) -> i64 {
    with_board(&format!("lb:{mode}:{}", season_key_now()), || build_leaderboard(mode), |e| {
        let rows = e.rows.clone();
        let pos = e.pos.get_or_insert_with(|| {
            let mut m = HashMap::new();
            for (i, r) in rows.iter().enumerate() { m.entry(r.gi("userId")).or_insert(i as i64 + 1); }
            Rc::new(m)
        });
        pos.get(&uid).copied().unwrap_or(0)
    })
}

/// All players by score (desc) for a mode, as Protocol.NewArenaRank without order.
pub fn leaderboard(mode: i64) -> Rc<Vec<Value>> { cached_board(&format!("lb:{mode}:{}", season_key_now()), || build_leaderboard(mode)) }
fn build_leaderboard(mode: i64) -> Vec<Value> {
    let mut v: Vec<Value> = player_views().into_iter().map(|mut p| row_of(&mut p, mode)).filter(|r| r.gf("score") > 0.0 || r.gf("star") > 0.0).collect();
    v.sort_by(by_score);
    v
}

// ---- past seasons
fn archive() -> std::rc::Rc<std::cell::RefCell<Value>> { store("rank_history", || json!({})) }
fn prev_season(season: &str) -> String {
    let y: i64 = season[..4].parse().unwrap_or(0);
    let m: i64 = season[4..].parse().unwrap_or(0);
    if m == 1 { format!("{}12", y - 1) } else { format!("{y}{:02}", m - 1) }
}
fn archive_seasons(mode: i64) {
    let a = archive();
    let now = season_key_now();
    let prev = prev_season(&now);
    if !a.borrow().g(&mode.to_string()).g(&prev).is_null() { return; }
    let mut rows: Vec<Value> = vec![];
    for mut p in player_views() {
        let Some(rec) = p.g("arena").g("modes").g(&mode.to_string()).as_object().map(|o| Value::Object(o.clone())) else { continue };
        let score = if rec.gs("season") == prev { rec.gi("score") }
            else if rec.gs("season") == now && (if rec.has("lastSeason") { rec.gs("lastSeason").to_string() } else { prev_season(rec.gs("season")) }) == prev { rec.gi("lastMonthScore") } else { 0 };
        if score <= 0 { continue; }
        let name = shown_name(p.gi("userId"), &p.gt("nickname"), Some(&p));
        rows.push(json!({ "userId": p.g("userId"), "nickname": name, "signature": p.g("signature"), "avatar": p.g("avatar"), "rank": tier_points(score), "score": score,
            "ty": if mode == RANKED { 5 } else { 7 }, "star": arena_of(&mut p).g("stars") }));
    }
    rows.sort_by(by_score);
    rows.truncate(200);
    a.borrow_mut().obj_mut(&mode.to_string()).put(&prev, Value::Array(rows));
    save_store("rank_history");
}
/// The board of a season (YYYYMM): live for the current one, the saved final board for a past one.
pub(crate) fn season_board(mode: i64, season: &str) -> Rc<Vec<Value>> {
    archive_seasons(mode);
    if season == season_key_now() { return leaderboard(mode); }
    Rc::new(archive().borrow().g(&mode.to_string()).g(season).as_array().cloned().unwrap_or_default())
}
/// Seasons offered in the dropdown: the current one first, then the saved ones, newest first.
pub(crate) fn season_list(mode: i64) -> Vec<String> {
    archive_seasons(mode);
    let a = archive();
    let a = a.borrow();
    let mut past: Vec<String> = a.g(&mode.to_string()).as_object().map(|o| o.iter().filter(|(_, v)| !v.as_array().map(|x| x.is_empty()).unwrap_or(true)).map(|(k, _)| k.clone()).collect()).unwrap_or_default();
    past.sort();
    past.reverse();
    let now = season_key_now();
    let mut out = vec![now.clone()];
    out.extend(past.into_iter().filter(|x| *x != now));
    out
}
/// The season a request names ("2026-11/", "2026-11" or empty = current).
fn asked_season(raw: &Value, mode: i64) -> String {
    let t = text(raw);
    let b = t.as_bytes();
    let season = if b.len() >= 7 && b[..4].iter().all(|c| c.is_ascii_digit()) && b[4] == b'-' && b[5].is_ascii_digit() && b[6].is_ascii_digit() { format!("{}{}", &t[..4], &t[5..7]) } else { season_key_now() };
    if season_list(mode).contains(&season) { season } else { season_key_now() }
}

const ALL_TIME: &str = "All time";
const ALL_OPTION: &str = "-All time";
const FIRST_MONTH: &str = "2026-11";
fn this_month() -> String { crate::util::iso_now()[..7].to_string() }

/// Wins with a card in a month ("YYYY-MM") or in total (ALL_TIME).
fn card_wins(p: &mut Value, card_id: i64, month: &str) -> i64 {
    let c = match cards_of(p).get(card_id.to_string()) { Some(c) => c.clone(), None => return 0 };
    let sum = |idx: &[usize]| -> i64 { c.g("seasons").as_object().map(|o| o.values().map(|r| idx.iter().map(|i| r.as_array().and_then(|a| a.get(*i)).map(int).unwrap_or(0)).sum::<i64>()).sum()).unwrap_or(0) };
    let draft = sum(&[4]);
    let recorded = sum(&[0, 2, 4]);
    let all = (c.gi("standardWinCount") + c.gi("rankingWinCount") + draft).max(recorded);
    if month == ALL_TIME { return all; }
    let months = c.g("months");
    if month == FIRST_MONTH {
        let later: i64 = months.as_object().map(|o| o.iter().filter(|(m, _)| m.as_str() > FIRST_MONTH).map(|(_, v)| int(v)).sum()).unwrap_or(0);
        return months.gi(FIRST_MONTH).max(all - later);
    }
    months.gi(month)
}

pub(crate) fn card_board(card_id: i64, month: &str) -> Rc<Vec<Value>> { cached_board(&format!("card:{card_id}:{month}:{}", this_month()), || build_card_board(card_id, month)) }
fn build_card_board(card_id: i64, month: &str) -> Vec<Value> {
    let mut rows: Vec<(Value, i64)> = player_views().into_iter().map(|mut p| {
        let w = card_wins(&mut p, card_id, month);
        let name = shown_name(p.gi("userId"), &p.gt("nickname"), Some(&p));
        (json!({ "userId": p.g("userId"), "nickname": name, "signature": p.g("signature"), "avatar": p.g("avatar"), "rank": 0, "score": w, "star": w }), card_star(&mut p, card_id))
    }).filter(|(r, _)| r.gi("score") > 0).collect();
    rows.sort_by(|a, b| b.0.gi("score").cmp(&a.0.gi("score")).then(b.1.cmp(&a.1)));
    rows.into_iter().map(|(r, _)| r).collect()
}

fn board_months() -> Vec<String> {
    let mut out = vec![];
    let mut m = this_month();
    while m.as_str() >= FIRST_MONTH {
        out.push(m.clone());
        let y: i64 = m[..4].parse().unwrap_or(0);
        let mo: i64 = m[5..].parse().unwrap_or(0);
        m = if mo == 1 { format!("{}-12", y - 1) } else { format!("{y}-{:02}", mo - 1) };
    }
    let mut v = vec![ALL_TIME.to_string()];
    v.extend(out);
    v
}

fn season_end() -> i64 {
    use chrono::{Datelike, TimeZone, Utc};
    let d = Utc::now();
    Utc.with_ymd_and_hms(if d.month() == 12 { d.year() + 1 } else { d.year() }, if d.month() == 12 { 1 } else { d.month() + 1 }, 1, 0, 0, 0).unwrap().timestamp()
}
fn month_label(season: &str) -> String { format!("{}-{}/", &season[..4], &season[4..]) }
