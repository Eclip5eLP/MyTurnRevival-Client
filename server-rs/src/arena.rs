//! Standard / Ranked progression: Star Road stars, rank points per Cfg_Rank mode, monthly seasons, Rank Chest.
//! STANDARD (5) = battle type 5 / the mods-5 ladder; RANKED (7) = the client's BattleType.Ranking ("Draft" card, mods-7 ladder);
//! PEAK (6) = BattleType.Peak, the old run format.
use crate::awards::{grant, resolve_award, select_option, shape_dust, must_pick, ItemGrant};
use crate::cfg::{global_str, row, rows, rows_shared};
use crate::jx::*;
use chrono::{Datelike, TimeZone, Utc};
use serde_json::{json, Value};

pub const STANDARD: i64 = 5;
pub const RANKED: i64 = 7;
pub const PEAK: i64 = 6;

pub fn season_key_now() -> String { let d = Utc::now(); format!("{}{:02}", d.year(), d.month()) }

/// Draft (BattleType.Peak) rank tiers, built from the mode's rules text (Cfg_Rank has no mods-6 rows).
fn peak_rows() -> Vec<Value> {
    let mut out = vec![];
    let mut total = 0;
    for rank in 1..=15 {
        out.push(json!({ "id": 300 + rank, "mods": PEAK, "rank": rank, "totalPoint": total, "winPoint": 1, "failPoint": if rank <= 5 { 0 } else { 1 },
            "winStreakPoint": if rank <= 10 { 1 } else { 0 }, "rankProtect": if rank > 5 && rank <= 10 { 1 } else { 0 } }));
        total += if rank <= 5 { 5 } else if rank <= 10 { 6 } else { 7 };
    }
    out
}

/// The player's arena record (stars, starLv, winBattleCount, claimed, modes).
pub fn arena_of(p: &mut Value) -> &mut Value {
    if !p.g("arena").is_object() { p.put("arena", json!({ "stars": 0, "starLv": 1, "winBattleCount": 0 })); }
    p.get_mut("arena").unwrap()
}

fn rank_rows(mode: i64) -> Vec<Value> {
    if mode == PEAK { return peak_rows(); }
    let mut v: Vec<Value> = rows_shared("Cfg_Rank_Json").into_iter().filter(|r| r.gi("mods") == mode).map(|r| (*r).clone()).collect();
    v.sort_by(|a, b| a.gf("totalPoint").partial_cmp(&b.gf("totalPoint")).unwrap_or(std::cmp::Ordering::Equal));
    v
}
fn tier_row(mode: i64, score: f64) -> Value {
    let rs = rank_rows(mode);
    let mut r = rs.first().cloned().unwrap_or(Value::Null);
    for x in &rs { if x.gf("totalPoint") <= score { r = x.clone(); } }
    r
}
fn rank_of_score(mode: i64, score: f64) -> i64 { let r = tier_row(mode, score).gi("rank"); if r != 0 { r } else { 1 } }

/// The player's mutable record for a rank mode, with the month rollover applied.
pub fn rank_rec(p: &mut Value, mode: i64) -> &mut Value {
    let key = mode.to_string();
    let a = arena_of(p);
    a.obj_mut("modes");
    if a.g("modes").g(&key).is_null() {
        let mut rec = json!({ "score": 0, "rank": 1, "maxScore": 0, "streak": 0, "winBattleCount": 0, "season": season_key_now(), "lastMonthScore": 0, "monthRewardSt": 0 });
        if mode == STANDARD && a.has("score") {
            rec.put("score", a.g("score").clone());
            rec.put("maxScore", if a.has("maxScore") { a.g("maxScore").clone() } else { Value::from(0) });
            rec.put("streak", if a.has("streak") { a.g("streak").clone() } else { Value::from(0) });
        }
        if let Some(m) = a.as_object_mut() { for k in ["score", "rank", "maxScore", "streak"] { m.remove(k); } }
        let r = rank_of_score(mode, rec.gf("score"));
        rec.put("rank", r);
        a.obj_mut("modes").put(&key, rec);
    }
    let rec = a.obj_mut("modes").get_mut(&key).unwrap();
    let now = season_key_now();
    if rec.gs("season") != now {
        let prev_month: i64 = rec.gs("season").get(4..).map(|s| num(&Value::from(s)) as i64).unwrap_or(0);
        if rec.gf("score") > 0.0 || rec.gi("winBattleCount") > 0 {
            let id = tier_row(mode, rec.gf("score")).gi("id");
            rec.put("pendingReward", json!({ "rankId": id, "month": prev_month }));
            rec.put("monthRewardSt", 1);
        }
        let (score, season) = (rec.g("score").clone(), rec.g("season").clone());
        rec.put("lastMonthScore", score);
        rec.put("lastSeason", season);
        rec.put("score", 0); rec.put("rank", 1); rec.put("streak", 0); rec.put("maxScore", 0); rec.put("season", now); rec.put("chest", json!([]));
    }
    let r = rank_of_score(mode, rec.gf("score"));
    rec.put("rank", r);
    rec
}
/// A copy of the player's record for a rank mode (the season rollover is applied and kept in `p`).
pub fn rank_of(p: &mut Value, mode: i64) -> Value { rank_rec(p, mode).clone() }

/// Apply a battle result. Returns the star change (Standard). A Standard battle moves the Standard rank only when played as Ranked.
pub fn apply_result(p: &mut Value, battle_type: i64, won: bool, ranked: bool) -> i64 {
    let mut star_delta = 0;
    if battle_type == STANDARD {
        let a = arena_of(p);
        let stars = a.gf("stars");
        let bracket = rows_shared("Cfg_ArenaStar_Json").into_iter().find(|r| r.gf("lowerLimit") <= stars && stars <= r.gf("upperLimit"));
        star_delta = bracket.as_ref().map(|b| b.gi(if won { "winStarChange" } else { "loseStarChange" })).unwrap_or(0);
        let ns = (a.gi("stars") + star_delta).max(0);
        a.put("stars", ns);
        let mut lv = 1;
        for r in rows_shared("Cfg_ArenaStarTotal_Json") { if r.gf("totalStar") <= ns as f64 { lv = lv.max(r.gi("lv")); } }
        a.put("starLv", lv);
        if won { a.inc("winBattleCount", 1.0); }
    }
    if battle_type != STANDARD && battle_type != RANKED && battle_type != PEAK { return star_delta; }
    if battle_type == STANDARD && !ranked { return star_delta; } // casual Standard
    let rec = rank_rec(p, battle_type);
    let row = tier_row(battle_type, rec.gf("score"));
    if won {
        rec.inc("winBattleCount", 1.0);
        let st = (rec.gi("streak") + 1).max(1);
        rec.put("streak", st);
        rec.inc("score", row.gf("winPoint"));
        if st >= 2 { rec.inc("score", row.gf("winStreakPoint")); }
    } else {
        rec.put("streak", 0);
        let floor = if row.gi("rankProtect") != 0 { row.gf("totalPoint") } else { 0.0 };
        let ns = floor.max(rec.gf("score") - row.gf("failPoint"));
        rec.put("score", jn(ns));
    }
    let ms = rec.gf("maxScore").max(rec.gf("score"));
    rec.put("maxScore", jn(ms));
    let r = rank_of_score(battle_type, rec.gf("score"));
    rec.put("rank", r);
    star_delta
}

/// Ranked mode needs Cfg_GlobalConfig rankModeUnlock stars.
pub fn ranked_unlocked(p: &mut Value) -> bool { arena_of(p).gf("stars") >= num(&Value::from(global_str("rankModeUnlock"))) }

/// Star Road tiers reached so far.
fn reached_tiers(a: &Value) -> Vec<Value> {
    let stars = a.gf("stars");
    let mut v: Vec<Value> = rows_shared("Cfg_ArenaStarTotal_Json").into_iter().filter(|r| r.gf("totalStar") > 0.0 && r.gf("totalStar") <= stars && (r.gi("commonAward") != 0 || r.gi("selectAward") != 0)).map(|r| (*r).clone()).collect();
    v.sort_by(|x, y| x.gf("totalStar").partial_cmp(&y.gf("totalStar")).unwrap_or(std::cmp::Ordering::Equal));
    v
}

/// Protocol.NewArena.
pub fn new_arena_msg(p: &mut Value) -> Value {
    let a = arena_of(p).clone();
    let rewards: Vec<Value> = reached_tiers(&a).iter().map(|r| json!({ "star": r.gi("totalStar"), "receiveState": if a.ga("claimed").iter().any(|c| int(c) == r.gi("awardCode")) { 1 } else { 0 },
        "items": [], "awardCode": r.gi("awardCode") })).collect();
    json!({ "stars": a.gi("stars"), "rewards": rewards, "firstWinSt": 0, "matchHistory": [], "winBattleCount": a.gi("winBattleCount"), "firstWinNextRefreshTime": 0, "starLv": a.gi("starLv") })
}

fn next_month_start() -> i64 {
    let d = Utc::now();
    Utc.with_ymd_and_hms(if d.month() == 12 { d.year() + 1 } else { d.year() }, if d.month() == 12 { 1 } else { d.month() + 1 }, 1, 0, 0, 0).unwrap().timestamp()
}
fn month_str(season: &str) -> String { format!("{}-{}", &season[..4.min(season.len())], season.get(4..).unwrap_or("")) }

/// Protocol.Ranking for a mode (Player.standard = 5, Player.ranking = 7).
pub fn ranking_msg(p: &mut Value, mode: i64) -> Value {
    let r = rank_of(p, mode);
    let season_rewards: Vec<Value> = r.ga("chest").iter().flat_map(|id| same_tier_rows(int(id))).map(|id| json!({ "index": id, "itemId": 0, "itemNum": 0, "receive": 1,
        "awardid": row("Cfg_RankReward_Json", id).gi("award"), "awardSelectId": 0 })).collect();
    json!({ "score": r.g("score"), "rank": r.g("rank"), "month": month_str(r.gs("season")), "weekWinBc": 0, "weekRewardSt": 0, "seasonRewards": season_rewards,
        "nextSeasonEndTime": next_month_start(), "lastWeekScore": 0, "maxScore": r.g("maxScore"), "maxWeekScore": 0, "winBattleCount": r.g("winBattleCount"),
        "monthRewardSt": r.g("monthRewardSt"), "lastMonthScore": r.g("lastMonthScore"), "extraRate": 0, "freeTimes": 0, "totalTimes": 0 })
}

/// Protocol.ArenaRecord list for the profile: this season first; never empty.
pub fn profile_arena_records(p: &mut Value, mode: i64) -> Vec<Value> {
    let r = rank_of(p, mode);
    vec![json!({ "score": r.g("score"), "segment": r.g("rank"), "winBattleCount": r.g("winBattleCount"), "maxWinningStreak": r.g("streak"), "month": month_str(r.gs("season")) })]
}

pub struct StarClaim { pub awards: Vec<Value>, pub items: Vec<ItemGrant>, pub dust_item_id: i64 }

/// Claim a Star Road tier (request1446 / 1447 with a choice). `param` is the tier's star count or awardCode.
pub fn claim_star_reward(p: &mut Value, param: i64, pick: i64) -> Option<StarClaim> {
    let a = arena_of(p).clone();
    let r = reached_tiers(&a).into_iter().find(|r| r.gi("totalStar") == param || r.gi("awardCode") == param)?;
    if a.ga("claimed").iter().any(|c| int(c) == r.gi("awardCode")) { return None; }
    let mut items = resolve_award(r.gi("commonAward"));
    let mut dust = 0;
    let sel = r.gi("selectAward");
    if sel != 0 {
        let opt = if pick != 0 { select_option(sel, pick, Some(p)) } else { None };
        items.push(opt?); // a choice tier needs a valid pick (1447)
    } else if pick != 0 {
        let (it, d) = shape_dust(p, &items, pick)?;
        items = it; dust = d;
    } else if items.iter().any(must_pick) { return None; }
    arena_of(p).arr_mut("claimed").push(Value::from(r.gi("awardCode")));
    Some(StarClaim { awards: grant(p, &items), items, dust_item_id: dust })
}

/// The Cfg_RankReward row of the season month for a claimed row id (a row of another month counts as the same tier).
fn rank_chest_row(mode: i64, month: i64, id: i64) -> Option<Value> {
    let r = row("Cfg_RankReward_Json", id);
    if r.is_null() || r.gi("mods") != mode { return None; }
    if r.gi("month") == month { return Some(r); }
    rows_shared("Cfg_RankReward_Json").into_iter().find(|x| x.gi("mods") == mode && x.gi("month") == month && x.gi("rankId") == r.gi("rankId")).map(|x| (*x).clone())
}

/// Rank Chest (request1449 module 2, id = Cfg_RankReward id): once per season.
pub fn claim_rank_chest(p: &mut Value, mode: i64, id: i64) -> Option<Vec<Value>> {
    let rec = rank_of(p, mode);
    let month = rec.gs("season").get(4..).map(|s| num(&Value::from(s)) as i64).unwrap_or(0);
    let r = rank_chest_row(mode, month, id)?;
    if rec.ga("chest").iter().any(|c| int(c) == r.gi("id")) { return None; }
    let id = r.gi("id");
    let need = { let n = row("Cfg_Rank_Json", r.gi("rankId")).gi("rank"); if n != 0 { n } else { 99 } };
    let best = rank_of_score(mode, rec.gf("maxScore"));
    if best < need { return None; }
    rank_rec(p, mode).arr_mut("chest").push(Value::from(id));
    Some(grant(p, &resolve_award(r.gi("award"))))
}

/// A Rank Chest row id and the same tier's rows of the months before and after (12 wraps to 1).
fn same_tier_rows(id: i64) -> Vec<i64> {
    let r = row("Cfg_RankReward_Json", id);
    if r.is_null() { return vec![id]; }
    let m = r.gi("month");
    let near = [if m == 1 { 12 } else { m - 1 }, if m == 12 { 1 } else { m + 1 }];
    let mut out = vec![id];
    out.extend(rows_shared("Cfg_RankReward_Json").into_iter().filter(|x| x.gi("mods") == r.gi("mods") && x.gi("rankId") == r.gi("rankId") && near.contains(&x.gi("month"))).map(|x| x.gi("id")));
    out
}

/// Claim the settled season reward of a mode (request1449).
pub fn claim_season_reward(p: &mut Value, mode: i64) -> Option<Vec<Value>> {
    let rec = rank_of(p, mode);
    if rec.gi("monthRewardSt") != 1 || !rec.g("pendingReward").is_object() { return None; }
    let pr = rec.g("pendingReward").clone();
    let r = rows_shared("Cfg_RankReward_Json").into_iter().find(|x| x.gi("mods") == mode && x.gi("rankId") == pr.gi("rankId") && x.gi("month") == pr.gi("month"));
    let m = rank_rec(p, mode);
    m.put("monthRewardSt", 2);
    if let Some(o) = m.as_object_mut() { o.remove("pendingReward"); }
    Some(match r { Some(r) => grant(p, &resolve_award(r.gi("award"))), None => vec![] })
}
pub use crate::awards::item_records;
