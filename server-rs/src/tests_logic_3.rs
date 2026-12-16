//! Ports of server/tools/test_old_battles.ts, test_peak_pool.ts, test_peak_released.ts, test_pools.ts, test_portraits.ts,
//! test_progression.ts, test_rank_chest.ts, test_rank_history.ts, test_released.ts, test_rename.ts.
use crate::arena::*;
use crate::awards::*;
use crate::cfg::table;
use crate::jx::*;
use crate::players::{get_or_create_player, save_player};
use serde_json::{json, Value};

fn lang_en(key: &str) -> String { table("Cfg_Language_Json").g(key).gs("en").to_string() }

// Battles from before hero levels gave stats (no BattleRec.lvStats) are rebuilt with the stats they were played with; new ones get
// the level's HP / Attack.
#[test]
fn old_battles_keep_level_one_stats() {
    let (hero, lv) = (110001, 10);
    let hs = [hero, 110002, 110003, 110004];
    let role = |h: i64| json!({ "roleuid": format!("1_{h}"), "rolecfgid": h, "rolelv": lv, "skin": h * 10, "skins": [h * 10] });
    let human = |uid: i64| json!({ "human": { "userId": uid, "nickname": "x", "avatar": 0, "playerLv": 1, "roles": hs.iter().map(|h| role(*h)).collect::<Vec<_>>(), "equips": [],
        "lineups": [{ "itype": 1, "lineupId": 0, "used": 1, "name": "", "members": hs.iter().map(|h| json!({ "roleuid": format!("1_{h}"), "equipId": 0, "talentId": 0 })).collect::<Vec<_>>(), "itemsid": [] }] } });
    let cell = |lv_stats: bool| {
        let mut rec = json!({ "battleId": "bt_1", "battleType": 5, "seed": 1, "teams": [human(1), human(2)], "mulligan": false, "drawInit": 5, "actions": [] });
        if lv_stats { rec["lvStats"] = json!(true); }
        let b = crate::battle_flow::rebuild(rec).expect("rebuild");
        let g = b.borrow();
        let e = &g.engine;
        let c = e.teams_a[e.teams[0]].cells.iter().map(|i| &e.cells[*i]).find(|c| c.hero_id == hero).expect("hero cell");
        format!("{}/{}", c.hp_base, c.atk_base)
    };
    let t = table("Cfg_HeroLvUp_Json");
    let at = |l: i64| { let r = t.g(&(hero * 100 + l).to_string()); format!("{}/{}", r.gf("hpMax"), r.gf("attack")) };
    let (old, now, again) = (cell(false), cell(true), cell(false));
    assert!(at(1) != at(lv) && old == at(1) && now == at(lv) && again == at(1), "Squire level {lv}: old {old} (want {}), new {now} (want {}), old again {again}", at(1), at(lv));
}

// Draft mode pool by weekday (live report 2026-12-06): Saturday and Sunday are Random Pool days, Monday to Friday Today's Pool.
// is_random_pool reads the clock, so the rule it applies (duelModeDailyPlay counts DayOfWeek + 1) is checked on the config itself.
#[test]
fn peak_pool_by_weekday() {
    assert!(std::env::var("MT_PEAK_POOL").is_err());
    let days = crate::cfg::global_ints("duelModeDailyPlay");
    for (dow, name) in ["Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday"].iter().enumerate() {
        let want = dow == 0 || dow == 6;
        assert_eq!(days.contains(&(dow as i64 + 1)), want, "{name}");
    }
    use chrono::Datelike;
    let today = chrono::Utc::now().weekday().num_days_from_sunday() as usize;
    assert_eq!(crate::peak::is_random_pool(), today == 0 || today == 6, "today");
}

// Draft pools leave out unreleased cards (Cfg_Item.beginDate in the future): Kylin 110051, Bard, Shinobi, Onimusha, their gear and three
// battle items kept peakRandom > 0 and showed up in "Today's card pool". 2000 random pools.
#[test]
fn peak_pools_skip_unreleased_cards() {
    let mut unreleased = std::collections::HashSet::new();
    for i in table("Cfg_Item_Json").as_object().unwrap().values() {
        if !is_released(i.gi("itemId")) { unreleased.insert(if [3, 5].contains(&i.gi("itemType")) { i.gi("para1") } else { i.gi("itemId") }); }
    }
    let mut seed = 0x2545F491u64;
    let mut rnd = move || { seed ^= seed << 13; seed ^= seed >> 7; seed ^= seed << 17; (seed >> 11) as f64 / (1u64 << 53) as f64 };
    let (mut bad, mut seen, mut sizes) = (0, std::collections::HashSet::new(), std::collections::HashSet::new());
    for _ in 0..2000 {
        let p = crate::peak::make_pool(&mut rnd);
        sizes.insert(p.len());
        for c in p { seen.insert(c); if unreleased.contains(&c) { bad += 1; } }
    }
    assert!(bad == 0 && unreleased.contains(&110051) && sizes.len() == 1 && sizes.contains(&26), "bad {bad}, sizes {sizes:?}, {} different cards", seen.len());
}

// Summon banners: the standard pool always plus one banner per rotating type a week, no two weeks alike in a row.
#[test]
fn summon_banners_rotate_weekly() {
    use crate::shop::active_pools_at;
    let ids = |now: i64| { let mut v: Vec<i64> = active_pools_at(None, now).iter().map(|x| x.row.gi("id")).collect(); v.sort(); v };
    let base = chrono::TimeZone::with_ymd_and_hms(&chrono::Utc, 2026, 11, 30, 1, 0, 0).unwrap().timestamp();
    let mut weeks = vec![];
    for w in 0..3 {
        weeks.push(ids(base + w * 7 * 86400));
    }
    assert!(weeks.iter().all(|w| w.contains(&27) && w.contains(&2) && w.len() == 3), "weeks {weeks:?}");
    assert_ne!(weeks[0], weeks[1], "no two weeks alike in a row");
}

// Portraits with heroes and skins: the Squire gives "Squire Portrait", its skin Falcon Knight gives "Falcon Knight Portrait"; a summoned
// hero brings its portrait; every obtainable hero has one.
#[test]
fn portraits_come_with_heroes_and_skins() {
    use crate::portraits::*;
    let name = |it: i64| lang_en(&table("Cfg_Item_Json").g(&it.to_string()).gt("itemName_language"));
    let mut p = json!({ "userId": 1, "roles": [{ "roleuid": "1_110001", "rolecfgid": 110001, "rolelv": 1, "skin": 1100010, "skins": [1100010, 1100011] }], "equips": [], "items": [], "lineups": [] });
    let miss: Vec<String> = missing_portraits(&p).into_iter().map(name).collect();
    assert!(miss.contains(&"Squire Portrait".to_string()) && miss.contains(&"Falcon Knight Portrait".to_string()), "missing {miss:?}");
    let card = table("Cfg_Item_Json").as_object().unwrap().values().find(|r| r.gi("itemType") == 3 && r.gi("para1") == 110002).unwrap().gi("itemId");
    grant(&mut p, &[ig(card, 1)]);
    let got: Vec<String> = p.ga("items").iter().map(|i| name(i.gi("itemid"))).filter(|x| x.ends_with("Portrait")).collect();
    assert!(got.iter().any(|x| x.starts_with("Priest")), "after summoning the Priest: {got:?}");
    let without: Vec<i64> = table("Cfg_Hero_Json").as_object().unwrap().values().filter(|h| h.gi("active") != 0 && h.gi("selectable") != 0 && portrait_of(h.gi("hero_id") * 10) == 0).map(|h| h.gi("hero_id")).collect();
    assert!(without.is_empty(), "playable heroes without a portrait: {without:?}");
}

// Star Road, Ranked scores and the month rollover on a throwaway player.
#[test]
fn star_road_and_season_rollover() {
    let mut p = json!({ "userId": 1, "roles": [{ "roleuid": "1_110001", "rolecfgid": 110001, "rolelv": 1, "skin": 1100010, "skins": [1100010] }], "equips": [], "items": [], "lineups": [], "nickname": "t" });
    for _ in 0..6 { apply_result(&mut p, STANDARD, true, false); }
    let a = arena_of(&mut p).clone();
    assert!(a.gi("stars") > 0 && a.gi("starLv") >= 1, "stars {} starLv {}", a.gi("stars"), a.gi("starLv"));
    assert!(new_arena_msg(&mut p).g("rewards").is_array(), "tiers listed");
    let first = claim_star_reward(&mut p, 50, 0);
    let again = claim_star_reward(&mut p, 50, 0);
    assert!(first.is_some() || again.is_none(), "a claimed tier is not paid twice");
    if first.is_some() { assert!(again.is_none(), "claim again refused"); }
    for _ in 0..3 { apply_result(&mut p, RANKED, false, true); }
    assert!(rank_of(&mut p, RANKED).gi("score") >= 0, "ranked score never below zero");
    p["arena"]["modes"][STANDARD.to_string()]["season"] = json!("202601"); // force a finished season
    let r2 = rank_of(&mut p, STANDARD);
    assert!(r2.gi("monthRewardSt") == 1 || r2.gi("score") == 0, "rollover pays the old tier out or starts empty");
    if r2.gi("monthRewardSt") == 1 { assert!(claim_season_reward(&mut p, STANDARD).is_some(), "season reward claimable"); }
    assert!(!crate::players::talents_of(&p["roles"][0]).is_empty(), "talents");
}

// Rank Chest across the month boundary: the client shows the rows of its local month, the server's season is the UTC month. A claim of
// another month's row takes the same tier of the season month, and a taken tier is reported under both months' ids.
#[test]
fn rank_chest_across_months() {
    let mut p = get_or_create_player(9_100_010, "u9100010", "d9100010", "chest");
    {
        let rec = rank_rec(&mut p, STANDARD);
        rec.put("maxScore", 1000); rec.put("score", 1000); rec.put("chest", json!([]));
    }
    let rec = rank_of(&mut p, STANDARD);
    let m: i64 = rec.gs("season")[4..].parse().unwrap();
    let next = if m == 12 { 1 } else { m + 1 };
    let id = |month: i64, tier: i64| 1_000_000 + month * 10_000 + STANDARD * 100 + tier;
    assert!(claim_rank_chest(&mut p, STANDARD, id(next, 1)).map(|a| !a.is_empty()).unwrap_or(false), "claim next month row (tier 1) gives the season tier");
    assert!(rank_of(&mut p, STANDARD).ga("chest").iter().any(|c| int(c) == id(m, 1)), "stored as the season row");
    assert!(claim_rank_chest(&mut p, STANDARD, id(m, 1)).is_none(), "same tier again (season id) refused");
    assert!(claim_rank_chest(&mut p, STANDARD, id(next, 1)).is_none(), "same tier again (next month id) refused");
    let taken: std::collections::HashSet<i64> = ranking_msg(&mut p, STANDARD).ga("seasonRewards").iter().map(|x| x.gi("index")).collect();
    assert!(taken.contains(&id(m, 1)) && taken.contains(&id(next, 1)), "reported as taken under both months");
    assert!(claim_rank_chest(&mut p, STANDARD, id(m, 2)).map(|a| !a.is_empty()).unwrap_or(false), "tier 2 of the season month still claimable");
    assert!(claim_rank_chest(&mut p, STANDARD, id(m, 1) + 200).is_none(), "other mode row refused");
}

// Leaderboard past seasons: the month dropdown lists the current season and the saved past ones; a past season's board is the final
// scores of that month (rebuilt from score / lastMonthScore the first time a board is asked for in the new month).
#[test]
fn leaderboard_past_seasons() {
    use crate::ranking::{season_board, season_list};
    let now = season_key_now();
    let (y, m): (i64, i64) = (now[..4].parse().unwrap(), now[4..].parse().unwrap());
    let prev = if m == 1 { format!("{}12", y - 1) } else { format!("{y}{:02}", m - 1) };
    let mut want = std::collections::HashMap::new();
    for (i, score) in [300i64, 120, 450].iter().enumerate() {
        let uid = 9_100_020 + i as i64;
        let mut p = get_or_create_player(uid, &format!("u{uid}"), &format!("d{uid}"), &format!("lb{i}"));
        p["arena"] = json!({ "stars": 0, "starLv": 1, "winBattleCount": 0, "modes": { STANDARD.to_string(): { "score": score, "rank": 1, "maxScore": score, "streak": 0, "winBattleCount": 0,
            "season": prev, "lastMonthScore": 0, "monthRewardSt": 0 } } });
        save_player(&p);
        want.insert(uid, *score);
    }
    let list = season_list(STANDARD);
    let board = season_board(STANDARD, &prev);
    assert_eq!(list[0], now, "dropdown starts with the current season");
    assert!(list.contains(&prev), "previous season {prev} listed");
    assert!(want.iter().all(|(u, s)| board.iter().any(|r| r.gi("userId") == *u && r.gi("score") == *s)), "scores match");
    assert!(board.windows(2).all(|w| w[0].gi("score") >= w[1].gi("score")), "sorted by score");
    // a player rolling over now does not change the saved board
    for uid in want.keys() { let mut p = crate::players::load_player(*uid).unwrap(); rank_of(&mut p, STANDARD); }
    assert_eq!(season_board(STANDARD, &prev), board, "saved board stays the same");
}

// Random drops skip unreleased items (Cfg_Item.beginDate in the future, e.g. Kylin 120251): roll every drop group 300 times.
#[test]
fn random_drops_skip_unreleased_items() {
    let unreleased: Vec<i64> = table("Cfg_Item_Json").as_object().unwrap().values().filter(|r| !is_released(r.gi("itemId"))).map(|r| r.gi("itemId")).collect();
    let awards: Vec<i64> = table("Cfg_Award_Json").as_object().unwrap().values().filter(|r| r.gi("dropId1") != 0 || r.gi("dropId2") != 0 || r.gi("dropId3") != 0)
        .map(|r| if r.has("id") { r.gi("id") } else { r.gi("awardId") }).collect();
    let mut bad = 0;
    for a in &awards { for _ in 0..300 { for g in resolve_award(*a) { if unreleased.contains(&g.item_id) { bad += 1; } } } }
    assert!(bad == 0 && unreleased.contains(&120251), "{} unreleased items, {} drop awards, {bad} unreleased rolled", unreleased.len(), awards.len());
}

// request1602 rename rules: first free, then renamedCost Crystals, once a day; changeName CoolDown counts -1 / 1.
#[test]
fn rename_rules() {
    use crate::profile::{rename, rename_cool, Rename};
    let mut p = json!({ "userId": 1, "nickname": "a", "items": [{ "itemid": 120601, "itemnum": 150 }] });
    let err = |r: Rename| match r { Rename::Err(e) => e, Rename::Ok { .. } => 0 };
    assert_eq!(rename_cool(&p).gi("count"), -1, "cool before = -1");
    assert_eq!(err(rename(&mut p, "  ")), 160201, "empty");
    assert_eq!(err(rename(&mut p, &"x".repeat(17))), 160202, "too long");
    assert_eq!(err(rename(&mut p, &"名".repeat(9))), 160202, "cjk counts 2");
    let r1 = rename(&mut p, " Leah ");
    assert!(matches!(&r1, Rename::Ok { cost: None, .. }) && p.gs("nickname") == "Leah" && p["items"][0].gi("itemnum") == 150, "first free");
    assert_eq!(rename_cool(&p).gi("count"), 1, "cool after = 1");
    assert_eq!(err(rename(&mut p, "B")), 160203, "again today refused");
    p["renameDay"] = json!("2000-01-01");
    assert_eq!(rename_cool(&p).gi("count"), 0, "cool next day = 0");
    let r2 = rename(&mut p, "B");
    assert!(matches!(&r2, Rename::Ok { cost: Some(_), .. }) && p["items"][0].gi("itemnum") == 50, "paid 100");
    p["renameDay"] = json!("2000-01-01");
    assert_eq!(err(rename(&mut p, "C")), 145102, "short of crystals");
}
