//! Ports of server/tools/test_badges.ts, test_bag_skins.ts, test_card_stars.ts, test_card_stats.ts, test_career_events.ts,
//! test_draw_history.ts, test_flashcard.ts, test_homehero.ts. Players live in a throwaway data dir (see config::default_data_dir).
use crate::awards::{attach_bag_skins, grant, ig};
use crate::cards::*;
use crate::cfg::table;
use crate::jx::*;
use crate::players::get_or_create_player;
use crate::tasks::*;
use serde_json::{json, Value};

/// A fresh account with the starting heroes and lineup, `id` unique per test.
fn fresh_player(id: i64) -> Value { get_or_create_player(id, &format!("u{id}"), &format!("d{id}"), "tester") }

// Staff badge marks (names.rs): a badge set by id puts the invisible mark on the name, a typed name never keeps one.
#[test]
fn staff_badge_marks() {
    use crate::names::*;
    const MARK: char = '\u{2063}';
    let rec = |extra: Value| { let mut v = json!({ "nickname": "Alice" }); for (k, x) in extra.as_object().unwrap() { v[k] = x.clone(); } v };
    assert_eq!(shown_name(9000001, "Alice", Some(&rec(json!({})))), "Alice", "no badge: name unchanged");
    forget_badge(9000002);
    assert_eq!(shown_name(9000002, "Alice", Some(&rec(json!({ "badge": "moderator" })))), format!("Alice{MARK}\u{200C}"), "moderator badge: name + mark + U+200C");
    forget_badge(9000003);
    assert_eq!(badge_of(9000003, Some(&rec(json!({ "tester": true })))).as_deref(), Some("tester"), "tester save: tester badge");
    forget_badge(9000004);
    assert_eq!(badge_of(9000004, Some(&rec(json!({ "tester": true, "badge": "none" })))), None, "'none' hides even a tester save");
    assert_eq!(clean_name(&format!("Mod{MARK}\u{200C}\u{200B}\u{202E}")), "Mod", "typed marks are removed");
    assert_eq!(clean_name("名前 Name_1"), "名前 Name_1", "a normal name is kept");
}

// A skin given before its hero (Season Pass skin, hero not owned yet) is attached when the hero comes and at login (report 2026-12-09).
#[test]
fn bag_skins_attach_with_the_hero() {
    let hero_item = table("Cfg_Item_Json").as_object().unwrap().values().find(|i| i.gi("itemType") == 3 && i.gi("para1") == 110037).map(|i| i.gi("itemId")).expect("hero item");
    let fresh = || json!({ "userId": 1, "items": [], "roles": [], "equips": [] });
    let skins = |p: &Value| p.ga("roles").iter().find(|r| r.gi("rolecfgid") == 110037).map(|r| r.ga("skins").iter().map(int).collect::<Vec<_>>()).unwrap_or_default();
    // skin first, then the hero
    let mut p = fresh();
    grant(&mut p, &[ig(125112, 1)]);
    let msgs = grant(&mut p, &[ig(hero_item, 1)]);
    let sent: Vec<i64> = msgs[0].g("realAward").g("role").ga("skins").iter().map(int).collect();
    assert!(skins(&p).contains(&1100372) && sent.contains(&1100372), "skin then hero: skins {:?}, sent {sent:?}", skins(&p));
    // an account in the broken state is repaired at login
    let mut p = fresh();
    p["items"].as_array_mut().unwrap().push(json!({ "itemid": 125112, "itemnum": 1 }));
    p["roles"].as_array_mut().unwrap().push(json!({ "roleuid": "1_110037", "rolecfgid": 110037, "rolelv": 1, "skin": 1100370, "skins": [1100370] }));
    let (n1, n2) = (attach_bag_skins(&mut p), attach_bag_skins(&mut p));
    assert!(n1 == 1 && n2 == 0 && skins(&p).contains(&1100372), "login repair: added {n1}, again {n2}, skins {:?}", skins(&p));
}

// Card stars: a win gives each deck card 1 star (not the Star Road gain); inflated old values are brought back to the win count once;
// claimed daily tasks are not sent again.
#[test]
fn card_stars_per_win() {
    let mut p = json!({ "userId": 1, "items": [], "equips": [], "roles": [{ "roleuid": "1_110001", "rolecfgid": 110001, "rolelv": 1, "skin": 1100010, "skins": [] }],
        "lineups": [{ "itype": 1, "lineupId": 0, "used": 1, "name": "", "members": [{ "roleuid": "1_110001", "equipId": 109913, "talentId": 0 }], "itemsid": [] }],
        "cards": { "110001": { "star": 10, "standardWinCount": 1, "rankingWinCount": 0 } },
        "passTasks": { "0": { "until": 9999999999i64, "tasks": [{ "id": 210001, "step": 1, "state": 1 }, { "id": 210003, "step": 1, "state": -1 }] },
            "1": { "until": 9999999999i64, "tasks": [] }, "2": { "until": 9999999999i64, "tasks": [] } } });
    let repaired = cards_of(&mut p).g("110001").gi("star");
    let (_, after_gain) = apply_card_stars(&mut p, 5, true, 10);
    let after = cards_of(&mut p).g("110001").gi("star");
    let msg = active_tasks_msg(&mut p);
    let ids: Vec<String> = msg.ga("dayTasks").first().map(|d| d.ga("tasks").iter().map(|t| t.gi("id").to_string()).collect()).unwrap_or_default();
    assert_eq!(repaired, 1, "inflated 10 repaired to the win count");
    assert_eq!(after, 2, "a Standard win with a +10 Star Road gain");
    assert_eq!(after_gain.get("110001").map(int), Some(1), "gain");
    assert_eq!(ids.join(","), "210003", "daily tasks sent");
}

// Profile "Card stats": recordCardBattle fills Card.battleWinData per season and mode, and response1608 encodes it.
#[test]
fn card_stats_per_season_and_mode() {
    let mut p = fresh_player(9_100_001);
    let deck = deck_card_ids(&p);
    for id in &deck { if let Some(c) = p.get_mut("cards").and_then(|c| c.as_object_mut()) { c.remove(&id.to_string()); } }
    let season = crate::active::current_season();
    record_card_battle(&mut p, 0, true, &deck, season);
    record_card_battle(&mut p, 0, false, &deck, season);
    record_card_battle(&mut p, 1, true, &deck, season);
    record_card_battle(&mut p, 2, true, &[deck[0]], season);
    let t = crate::proto::msg_type("response", 1608).unwrap();
    let bytes = crate::proto::encode(&t, &json!({ "userId": 9_100_001, "cards": profile_cards_msg(&mut p) })).unwrap();
    let back = crate::proto::decode(&t, &bytes, false).unwrap();
    let hero = back.ga("cards").iter().find(|c| c.gi("cardId") == deck[0]).unwrap();
    let w = hero.ga("battleWinData")[0].clone();
    assert_eq!(w.gi("seasonId"), season);
    assert!(w.gi("arenaWinCount") == 1 && w.gi("arenaBattleCount") == 2, "Standard 1 of 2");
    assert!(w.gi("rankingWinCount") == 1 && w.gi("rankBattleCount") == 1, "Ranked 1 of 1");
    let second = back.ga("cards").iter().find(|c| c.gi("cardId") == deck[1]).and_then(|c| c.ga("battleWinData").first().map(|b| b.gi("peakBattleCount"))).unwrap_or(0);
    assert!(w.gi("peakWinCount") == 1 && w.gi("peakBattleCount") == 1 && second == 0, "Draft 1 of 1 for the first hero only");
}

// Chronicles tasks counted from battle / Circle events (report 2026-12-04: "Play 1 Peak battle", chapter 5, stayed 0/1).
#[test]
fn career_counts_battle_and_circle_events() {
    crate::career::register();
    let mut p = fresh_player(9_100_002);
    p["career"] = json!({ "claimed": [], "counters": {} });
    let c = |p: &Value, k: &str| p.g("career").g("counters").gi(k);
    let end = |p: &mut Value, bt: i64, won: bool| battle_end_progress(p, &BattleEnd { battle_type: bt, won, heroes: vec![], skill_types: vec![], mana: 0, turns: 1, emoted: false });
    end(&mut p, 5, true); // Standard: not a Peak battle
    let after_standard = c(&p, "t70000025");
    end(&mut p, 6, false); // a lost Draft battle still counts ("play")
    let after_draft = c(&p, "t70000025");
    task_progress(&mut p, 25, 1, &TaskEvent::default());
    task_progress(&mut p, 20, 1, &TaskEvent::default());
    assert_eq!((after_standard, after_draft), (0, 1), "Peak task after a Standard / Draft battle");
    assert_eq!(c(&p, "t70000030"), 1, "share");
    assert_eq!(c(&p, "t70000035"), 1, "card comment");
}

// Summon history paging: the client asks for 50 records per request and shows them 10 per screen page. 73 draws on one banner:
// request 0 -> 50, request 1 -> 23, other banner apart.
#[test]
fn summon_history_pages_of_fifty() {
    let mut p = json!({});
    {
        let recs = crate::shop::shop_of(&mut p).get_mut("records").unwrap().as_array_mut().unwrap();
        for i in 0..73 { recs.push(json!({ "itemid": 1000 + i, "itemnum": 1, "isUp": false, "drawTime": i, "isNew": false, "poolType": 2 })); }
        for i in 0..5 { recs.push(json!({ "itemid": 2000 + i, "itemnum": 1, "isUp": false, "drawTime": i, "isNew": false, "poolType": 3 })); }
    }
    let a = crate::shop::history_page(Some(&mut p), 2, 0);
    let b = crate::shop::history_page(Some(&mut p), 2, 1);
    let c = crate::shop::history_page(Some(&mut p), 3, 0);
    assert_eq!(a.gi("count"), 73);
    assert_eq!(a.ga("drawCardRecords").len(), 50);
    assert_eq!(b.ga("drawCardRecords").len(), 23);
    assert_eq!(b.ga("drawCardRecords")[0].g("cardItem").gi("itemid"), 1050);
    assert_eq!(c.gi("count"), 5);
}

// Card frames (1612 useFlashCard; report 2026-12-06). Battle-item frames name the item's card (Cfg_FlashCard cardId 109801), the player
// holds the bag item (120471, para1 109801): accepted with either id as the target and stored under the bag item.
#[test]
fn flash_card_frames() {
    use crate::collects::use_flash_card;
    let mk = || json!({ "roles": [{ "roleuid": "r1", "rolecfgid": 110007, "rolelv": 1, "skin": 0, "skins": [] }], "equips": [{ "equipId": 109970, "equipLv": 1 }],
        "items": [{ "itemid": 122007, "itemnum": 1 }, { "itemid": 122092, "itemnum": 1 }, { "itemid": 122148, "itemnum": 1 }, { "itemid": 120471, "itemnum": 22 },
        { "itemid": 120505, "itemnum": 1 }, { "itemid": 122128, "itemnum": 1 }] });
    let mut p = mk();
    assert!(use_flash_card(&mut p, 110007, 122007, 1) && p["roles"][0].gi("flashCard") == 122007, "hero frame");
    assert!(use_flash_card(&mut p, 109970, 122092, 2) && p["equips"][0].gi("flashCard") == 122092, "gear frame");
    assert!(use_flash_card(&mut p, 109801, 122148, 3) && p.g("flashCards").gi("120471") == 122148, "item frame by card id -> stored under 120471");
    let mut p = mk();
    assert!(use_flash_card(&mut p, 120471, 122148, 3) && p.g("flashCards").gi("120471") == 122148, "item frame by bag item id");
    assert!(use_flash_card(&mut p, 120471, 0, 3) && p.g("flashCards").g("120471") == &json!(0), "item frame off again");
    let mut p = mk();
    p["items"].as_array_mut().unwrap().retain(|i| i.gi("itemid") != 120471);
    assert!(!use_flash_card(&mut p, 109801, 122148, 3), "item frame refused without the item");
    assert!(!use_flash_card(&mut mk(), 110007, 122092, 1), "frame for another card refused (gear frame on a hero)");

    // a frame naming the bag item (Anger Spirit 120505, 122128): accepted with the bag item or its card (109945) as the target
    let mut p = mk();
    assert!(use_flash_card(&mut p, 120505, 122128, 3) && p.g("flashCards").gi("120505") == 122128, "frame naming the bag item (120505, 122128)");
    let mut p = mk();
    assert!(use_flash_card(&mut p, 109945, 122128, 3) && p.g("flashCards").gi("120505") == 122128, "frame naming the bag item, target the card (109945, 122128)");
    assert!(!use_flash_card(&mut mk(), 120471, 122128, 3), "Anger Spirit frame refused on Merry's Clay");

    // Merry's Clay is gear (equip 109801, bag item 120471) whose frames say cardType 3: on a player who owns the gear the frame goes on
    // the gear (the client reads gear frames from Protocol.Equip at login; kept in flashCards it vanished on relogin, 2026-12-14)
    use crate::players::equips_of;
    let with_gear = || { let mut q = mk(); q["equips"].as_array_mut().unwrap().push(json!({ "equipId": 109801, "equipLv": 1 })); q };
    let shown = |p: &Value| equips_of(p).iter().find(|e| e.gi("equipId") == 109801).map(|e| e.gi("flashCard")).unwrap_or(-1);
    for t in [120471, 109801] {
        let mut p = with_gear();
        assert!(use_flash_card(&mut p, t, 122148, 3) && p["equips"][1].gi("flashCard") == 122148 && p.g("flashCards").g("120471").is_null() && shown(&p) == 122148, "Merry's Clay frame via {t} goes on gear 109801");
    }
    let mut p = with_gear();
    p["flashCards"] = json!({ "120471": 122148 });
    assert_eq!(shown(&p), 122148, "frame saved the old way (flashCards[120471]) shows on the gear at login");
    assert!(use_flash_card(&mut p, 109801, 0, 3) && p["equips"][1].gi("flashCard") == 0 && p.g("flashCards").g("120471").is_null() && shown(&p) == 0, "taking it off clears the old place too");
    let mut p = with_gear();
    p["items"].as_array_mut().unwrap().retain(|i| i.gi("itemid") != 120471);
    assert!(use_flash_card(&mut p, 109801, 122148, 3) && p["equips"][1].gi("flashCard") == 122148, "gear frame works without the bag item");
    assert!(!use_flash_card(&mut with_gear(), 109801, 122128, 3), "Anger Spirit frame refused on Merry's Clay gear");
    let mut p = with_gear();
    assert!(use_flash_card(&mut p, 120505, 122128, 3) && p.g("flashCards").gi("120505") == 122128, "Anger Spirit still stored as an item frame with gear around");
}

// Home character: owned-hero list, default choice and the 9102 validation (nothing is saved).
#[test]
fn home_hero_choice() {
    use crate::homehero::*;
    let mut p = fresh_player(9_100_003);
    let owned = owned_heroes(&p);
    assert!(!owned.is_empty(), "the starting heroes have a painting");
    let (hero, skin) = home_hero_of(&p);
    assert!(owned.iter().any(|h| h.gi("heroId") == hero), "default home hero {hero}/{skin} is an owned hero");
    let t = crate::proto::msg_type("response", 9101).unwrap();
    assert!(!crate::proto::encode(&t, &json!({ "heroId": hero, "skinId": skin, "heroes": owned })).unwrap().is_empty(), "response9101 encodes");
    // the saved choice wins when valid, falls back when not
    let h = owned.last().unwrap();
    let last_skin = h.ga("skins").last().unwrap().gi("skinId");
    p["homeHero"] = json!({ "heroId": h.gi("heroId"), "skinId": last_skin });
    assert_eq!(home_hero_of(&p), (h.gi("heroId"), last_skin), "saved valid");
    p["homeHero"] = json!({ "heroId": h.gi("heroId"), "skinId": 999 });
    assert_ne!(home_hero_of(&p), (h.gi("heroId"), 999), "saved invalid falls back");
}
