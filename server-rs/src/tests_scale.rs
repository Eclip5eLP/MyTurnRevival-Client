//! Port of server/tools/test_scale_index.ts. Scalability pass (2026-12-14): leaderboards from in-memory player views, coalesced social
//! store writes, compact saves. Boards must match a full read of every save from disk (what they did before), follow every change, and
//! never touch saves.
#![cfg(test)]
use crate::arena::*;
use crate::jx::*;
use crate::players::{all_players, archive_player, board_version, load_player, player_views, save_player};
use crate::ranking::{leaderboard, leaderboard_position};
use serde_json::{json, Value};
use std::rc::Rc;

const FIRST: i64 = 7_300_000;
fn base(id: i64, score: i64, stars: i64, wins: i64) -> Value {
    json!({ "userId": id, "uuid": format!("u-{id}"), "nickname": format!("P{id}"), "signature": "", "avatar": "", "playerLv": 1, "items": [], "roles": [], "equips": [], "lineups": [],
        "arena": { "stars": stars, "starLv": 1, "winBattleCount": 0, "modes": { "5": { "score": score, "rank": 1, "maxScore": 0, "streak": 0, "winBattleCount": 0,
            "season": season_key_now(), "lastMonthScore": 0, "monthRewardSt": 0 } } },
        "cards": { "109909": { "star": wins, "standardWinCount": wins, "rankingWinCount": 0 } }, "cardStarFix": 1 })
}
fn mine(id: i64) -> bool { (FIRST..FIRST + 1000).contains(&id) }
/// This test's players on the board, as "userId:score:star" (other tests' players share the data dir).
fn board() -> String { leaderboard(STANDARD).iter().filter(|r| mine(r.gi("userId"))).map(|r| format!("{}:{}:{}", r.gi("userId"), r.gi("score"), r.gi("star"))).collect::<Vec<_>>().join(",") }
/// The old way: every save from disk.
fn from_disk() -> String {
    let mut v: Vec<(i64, i64, i64)> = all_players().into_iter().filter(|p| mine(p.gi("userId"))).map(|mut p| (p.gi("userId"), rank_of(&mut p, STANDARD).gi("score"), arena_of(&mut p).gi("stars")))
        .filter(|r| r.1 > 0 || r.2 > 0).collect();
    v.sort_by(|a, b| b.1.cmp(&a.1).then(b.2.cmp(&a.2)));
    v.iter().map(|r| format!("{}:{}:{}", r.0, r.1, r.2)).collect::<Vec<_>>().join(",")
}
fn same() -> bool { let a = board(); !a.is_empty() && a == from_disk() }

#[test]
fn boards_follow_the_player_views() {
    for i in 0..40i64 { save_player(&base(FIRST + i, (i * 7) % 11 * 100, i % 5, i % 4)); }
    assert!(same(), "board = full read of every save");
    let first = leaderboard(STANDARD);
    assert!(Rc::ptr_eq(&first, &leaderboard(STANDARD)), "second call is the cached board (no rebuild)");
    assert!(first.iter().enumerate().all(|(i, r)| leaderboard_position(STANDARD, r.gi("userId")) == i as i64 + 1) && leaderboard_position(STANDARD, 1) == 0, "position = index in the board");

    // a save that changes nothing a board shows keeps the cache
    let mut p = load_player(FIRST + 5).unwrap();
    let ver = board_version();
    p.put("playerExp", 12345);
    save_player(&p);
    assert!(board_version() == ver && Rc::ptr_eq(&leaderboard(STANDARD), &first), "save without a board change keeps the version and the cache");

    // score, name, card wins: shown at once
    let mut p = load_player(FIRST + 5).unwrap();
    rank_rec(&mut p, STANDARD).put("score", 99999);
    p.put("nickname", "Renamed");
    save_player(&p);
    let top = leaderboard(STANDARD);
    assert!(top[0].gi("userId") == FIRST + 5 && leaderboard_position(STANDARD, FIRST + 5) == 1 && same(), "a new score moves the player to first place");
    assert!(top[0].gs("nickname").starts_with("Renamed"), "a new name shows");
    let mut p = load_player(FIRST + 6).unwrap();
    p.obj_mut("cards").obj_mut("109909").put("standardWinCount", 500);
    save_player(&p);
    let ranks = crate::ranking::card_board(109909, "All time");
    assert!(ranks[0].gi("userId") == FIRST + 6 && ranks[0].gi("score") == 500, "card board follows card wins");

    // new player, archived player
    save_player(&base(FIRST + 100, 1, 0, 0));
    assert!(leaderboard(STANDARD).iter().any(|r| r.gi("userId") == FIRST + 100) && same(), "a new player shows");
    archive_player(FIRST + 5);
    assert!(!leaderboard(STANDARD).iter().any(|r| r.gi("userId") == FIRST + 5) && player_views().iter().all(|v| v.gi("userId") != FIRST + 5) && same(), "an archived player is gone");

    // views are copies: changing one changes no save
    let top_id = leaderboard(STANDARD).iter().find(|r| mine(r.gi("userId"))).unwrap().gi("userId");
    let file = crate::config::config().data_dir.join("players").join(format!("{top_id}.json"));
    let text = std::fs::read_to_string(&file).unwrap();
    let mut v = player_views().into_iter().find(|x| x.gi("userId") == top_id).unwrap();
    v.put("nickname", "hacked");
    rank_rec(&mut v, STANDARD).put("season", "200001"); // a season rollover on the view
    assert!(load_player(top_id).unwrap().gs("nickname") != "hacked" && std::fs::read_to_string(&file).unwrap() == text, "changing a view changes no save");

    // compact saves, still with a backup
    let mut p = load_player(FIRST + 9).unwrap();
    p.put("playerExp", 7);
    save_player(&p);
    let saved = std::fs::read_to_string(crate::config::config().data_dir.join("players").join(format!("{}.json", FIRST + 9))).unwrap();
    assert!(!saved.contains("\n  ") && load_player(FIRST + 9).unwrap().gi("userId") == FIRST + 9, "saves are compact JSON and load back");
}

// coalesced store writes: a burst of saves is one write, flush_stores writes at once
#[test]
fn social_store_writes_are_coalesced() {
    use crate::social_store::{coalesce_for_test, flush_stores, save_store, store};
    coalesce_for_test();
    let f = crate::config::config().data_dir.join("social").join("scaletest.json");
    let _ = std::fs::remove_file(&f);
    let st = store("scaletest", || json!({ "n": 0 }));
    for i in 1..=5 { st.borrow_mut().put("n", i); save_store("scaletest"); }
    assert!(!f.exists(), "a burst of saves is not written at once");
    flush_stores();
    let n = |f: &std::path::Path| serde_json::from_str::<Value>(&std::fs::read_to_string(f).unwrap()).unwrap().gi("n");
    assert_eq!(n(&f), 5, "flush_stores writes the last value");
    st.borrow_mut().put("n", 6);
    save_store("scaletest");
    flush_stores();
    assert_eq!(n(&f), 6);
}
