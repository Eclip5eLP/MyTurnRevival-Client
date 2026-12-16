//! Ports of server/tools/test_events.ts, test_gear_plumes.ts, test_glowspar_pass.ts, test_item_frame.ts, test_key_packs.ts,
//! test_key_packs_dec.ts, test_madust.ts.
use crate::active::{claim as pass_claim, current_season, repair_dust_claims, ITEM_CHEESE};
use crate::awards::*;
use crate::cfg::{set_override, table};
use crate::jx::*;
use crate::players::get_or_create_player;
use serde_json::{json, Value};
use chrono::{Datelike, TimeZone, Utc};

fn date_of(sec: i64) -> String { Utc.timestamp_opt(sec, 0).unwrap().format("%Y-%m-%d").to_string() }

fn have(p: &Value, id: i64) -> i64 { p.ga("items").iter().find(|i| i.gi("itemid") == id).map(|i| i.gi("itemnum")).unwrap_or(0) }

// Event tasks: an event re-dated to now shows as CommonActivity, battle wins count (conType 13), conType 19 counts finished listed
// tasks, claims pay once.
#[test]
fn event_tasks() {
    use crate::events::*;
    let mut ev = table("Cfg_EventConfig_Json").get("17").cloned().expect("event 17");
    let now = crate::util::now_sec();
    ev["startDate"] = json!(now - 100); ev["endDate"] = json!(now + 86400);
    let mut o = serde_json::Map::new(); o.insert("17".into(), ev.clone());
    set_override("Cfg_EventConfig_Json", o);
    let mut p = json!({ "userId": 1, "roles": [], "equips": [], "items": [], "lineups": [] });
    let ids: Vec<i64> = ev.ga("taskID").iter().map(int).collect();
    let tasks = table("Cfg_Task_Json");
    let t13 = ids.iter().copied().find(|id| tasks.g(&id.to_string()).gi("conType") == 13).expect("a win task");
    let need = tasks.g(&t13.to_string()).gi("conPara1");
    assert!(common_activities(&mut p).contains_key("17"), "event 17 listed");
    assert!(claim_event_task(&mut p, 17, t13, 0).is_none(), "claim before done refused");
    let mods: Vec<i64> = tasks.g(&t13.to_string()).gt("mods").split(';').map(|x| num(&Value::from(x)) as i64).filter(|x| *x != 0).collect();
    event_progress(&mut p, 13, need, &crate::tasks::TaskEvent { battle_type: Some(*mods.first().unwrap_or(&5)), won: Some(true), ..Default::default() });
    let finish = |p: &mut Value, id: i64| common_activities(p)["17"].ga("tasks").iter().find(|x| x.gi("taskId") == id).map(|x| x.gi("finishNum")).unwrap_or(-1);
    assert_eq!(finish(&mut p, t13), need, "win task {t13} at {need}");
    let a = claim_event_task(&mut p, 17, t13, 0);
    assert!(a.map(|a| !a.is_empty()).unwrap_or(false), "claimed");
    assert_eq!(claim_event_task(&mut p, 17, t13, 0).map(|a| a.len()), Some(0), "claim twice pays nothing");
    if let Some(t19) = ids.iter().copied().find(|id| tasks.g(&id.to_string()).gi("conType") == 19) {
        let lists = tasks.g(&t19.to_string()).gt("conPara2").split(';').map(|x| num(&Value::from(x)) as i64).collect::<Vec<_>>();
        assert!(finish(&mut p, t19) >= 1 || !lists.contains(&t13), "conType 19 task {t19} counts");
    }
    assert!(crate::signin::activities_msg(&mut p).g("activitys").as_object().map(|m| m.contains_key("17")).unwrap_or(false), "2506 encodes");
}

// Duplicate gear turns into Fantasy Plumes (25 / 100 / 1000 by rarity); trades keep the copies; spare copies are paid once.
// Sign-in: week 1 and 2 once, then the Daily Check-in (section 3, day 1 = 20 Crystals) over and over.
#[test]
fn duplicate_gear_and_the_daily_check_in() {
    const PLUME: i64 = 120607; const CRYSTAL: i64 = 120601;
    let mut p = get_or_create_player(970_001, "t970001", "t970001", "gear");
    let gear = |p: &Value, rare: i64| table("Cfg_Item_Json").as_object().unwrap().values()
        .find(|i| i.gi("itemType") == 5 && table("Cfg_Equip_Json").g(&i.gt("para1")).gi("rare") == rare && have(p, i.gi("itemId")) == 0).map(|i| i.gi("itemId")).unwrap();
    for (rare, pay) in [(1, 25), (2, 100), (3, 1000)] {
        let g = gear(&p, rare);
        let before = have(&p, PLUME);
        let first = grant(&mut p, &[ig(g, 1)]);
        assert!(have(&p, g) == 1 && have(&p, PLUME) == before && first[0].g("convertMsg").is_null(), "rarity {rare}: a new gear is kept");
        let dup = grant(&mut p, &[ig(g, 2)]);
        assert!(have(&p, g) == 1 && have(&p, PLUME) == before + 2 * pay && dup.len() == 1
            && dup[0].g("convertMsg").g("toRealAward").g("bagitem").gi("itemnum") == have(&p, PLUME) && dup[0].g("convertMsg").g("toOriginAward").g("bagitem").gi("itemid") == PLUME,
            "rarity {rare}: 2 duplicates give {} Plumes", 2 * pay);
        grant_with(&mut p, &[ig(g, 1)], 0, true);
        assert!(have(&p, g) == 2 && have(&p, PLUME) == before + 2 * pay, "rarity {rare}: a traded copy stays");
    }
    let hero = table("Cfg_Item_Json").as_object().unwrap().values().find(|i| i.gi("itemType") == 3).map(|i| i.gi("itemId")).unwrap();
    let h = have(&p, hero);
    grant(&mut p, &[ig(hero, 2)]);
    assert_eq!(have(&p, hero), h + 2, "hero copies stay");
    let total: i64 = p.ga("items").iter().map(|i| if table("Cfg_Item_Json").g(&i.gt("itemid")).gi("itemType") == 5 { i.gi("itemnum") - 1 } else { 0 }).sum();
    assert!(convert_spare_gear(&mut p) == 1125 && total == 3, "spare copies ({total}) paid");
    assert_eq!(convert_spare_gear(&mut p), 0, "only once");

    use crate::signin::{claim, sign_data_msg};
    let yesterday = date_of(crate::util::now_sec() - 86400);
    p["signIn"] = json!({ "section": 2, "day": 7, "last": yesterday });
    let mut seen = vec![];
    let c0 = have(&p, CRYSTAL);
    for _ in 0..15 {
        claim(&mut p, 0, 0);
        let m = sign_data_msg(&mut p);
        seen.push(format!("{}:{}", m.gi("section"), m.gi("signId")));
        p["signIn"]["last"] = json!(yesterday);
    }
    let want: Vec<String> = (0..15).map(|i| format!("3:{}", 15 + (i % 7))).collect();
    assert_eq!(seen, want, "after week 2 section 3 repeats");
    assert_eq!(have(&p, CRYSTAL), c0 + 60, "day 1 gives 20 Crystals each round");
    p["signIn"] = json!({ "section": 1, "day": 7, "last": yesterday });
    assert_eq!(sign_data_msg(&mut p).gi("signId"), 8, "week 1 goes on to week 2");
}

// Season Pass level 20 (activeLv 21): the free reward is 100 Crystals, claiming the Limited one grants Glowspar days + 50 Crystals.
#[test]
fn glowspar_pass_level_twenty() {
    use crate::glowspar::*;
    let need = table("Cfg_ActiveLevel_Json").as_object().unwrap().values().find(|r| r.gi("activeLv") == 21).map(|r| r.gi("needActiveExp")).unwrap();
    let mut p = json!({ "userId": 1, "roles": [], "equips": [], "lineups": [], "items": [{ "itemid": ITEM_CHEESE, "itemnum": need }] });
    let crystals = |p: &Value| have(p, 120601);
    pass_claim(&mut p, 21, 1, 0);
    assert_eq!(crystals(&p), 100, "free lv20 = 100 crystals (season {})", current_season());
    assert!(!glowspar_active(&p), "no glowspar yet");
    pass_claim(&mut p, 21, 2, 0);
    assert!(glowspar_active(&p) && crystals(&p) == 150, "limited lv20 = glowspar + 50 crystals");
    let (a, b) = (claim_glowspar(&mut p).map(|x| x.len()), claim_glowspar(&mut p).map(|x| x.len()));
    assert!(a == Some(1) && b == Some(0) && crystals(&p) == 170, "daily claim pays, again: nothing, no error");
}

// A battle item's frame survives a bag update (report 2026-12-12): every realAward of a framed bag item carries its frame.
#[test]
fn item_frame_survives_a_bag_update() {
    let mut p = json!({ "userId": 1, "roles": [], "equips": [], "lineups": [], "items": [{ "itemid": 120471, "itemnum": 1 }, { "itemid": 122148, "itemnum": 1 }], "flashCards": { "120471": 122148 } });
    let msgs = grant(&mut p, &[ig(120471, 1)]);
    let reals: Vec<Value> = msgs.iter().flat_map(|m| [m.g("realAward").g("bagitem").clone(), m.g("convertMsg").g("realAward").g("bagitem").clone()]).filter(|b| b.gi("itemid") == 120471).collect();
    assert!(!reals.is_empty() && reals.iter().all(|b| b.gi("flashCard") == 122148), "second Merry's Clay: frames {:?}", reals.iter().map(|b| b.gi("flashCard")).collect::<Vec<_>>());
    let mut q = json!({ "userId": 2, "roles": [], "equips": [], "lineups": [], "items": [] });
    let first = grant(&mut q, &[ig(120471, 1)]).iter().map(|m| m.g("realAward").g("bagitem").clone()).find(|b| b.gi("itemid") == 120471).unwrap();
    assert_eq!(first.gi("flashCard"), 0, "an unframed item still reports frame 0");
}

// Key-pack chains (Cfg_Discount 411-415 Star Keys, 421-425 Cosmic Keys) start over on the 1st of every month (UTC), and their timer
// counts down to it. The summon bonus is 75 Fantasy Plumes per key in every pool, duplicate Silver / Gold gear still turn into 100 / 1000.
fn find_shop(v: &Value, id: i64) -> Option<Value> {
    match v {
        Value::Object(m) => { if m.get("shopId").map(|x| int(x) == id).unwrap_or(false) { return Some(v.clone()); } m.values().find_map(|x| find_shop(x, id)) }
        Value::Array(a) => a.iter().find_map(|x| find_shop(x, id)),
        _ => None,
    }
}
#[test]
fn key_pack_chains_reset_monthly() {
    use crate::shop::{discount_offered, discounts_bought, shop_msg};
    let mut p = json!({});
    assert!(discount_offered(&mut p, 411) && discount_offered(&mut p, 421), "a new player is offered the first step of both chains");
    {
        let b = discounts_bought(&mut p);
        for id in [411, 412, 413, 414, 415, 421, 422] { b.put(&id.to_string(), 1); }
        b.put("1", 1); // the daily Mystery Gift's count is not touched
    }
    assert!(!discount_offered(&mut p, 411) && !discount_offered(&mut p, 415) && discount_offered(&mut p, 423), "this month: Star chain done, Cosmic chain at step 3");
    p["keyPacksMonth"] = json!("2000-01"); // a month later
    assert!(discount_offered(&mut p, 411) && discount_offered(&mut p, 421) && !discount_offered(&mut p, 423), "next month: both chains start over at step 1");
    assert_eq!(discounts_bought(&mut p).gi("1"), 1, "the Mystery Gift count is kept");
    let now = Utc::now();
    let (y, m) = if now.month() == 12 { (now.year() + 1, 1) } else { (now.year(), now.month() + 1) };
    let first = Utc.with_ymd_and_hms(y, m, 1, 0, 0, 0).unwrap().timestamp();
    let offer = find_shop(&shop_msg(&mut p), 411).expect("shopId 411 offered");
    assert!(offer.gi("buyCount") == 0 && offer.gi("endTime") == first, "key-pack timer ends on the 1st of next month ({first}), got {}", offer.gi("endTime"));
}
#[test]
fn key_pack_summon_bonus_and_gear_conversion() {
    let plumes = |award: i64| resolve_award(award).iter().filter(|g| g.item_id == 120607).map(|g| g.num).sum::<i64>();
    let pools: Vec<Value> = table("Cfg_DrawShop_Json").as_object().unwrap().values().cloned().collect();
    let mut single: Vec<i64> = pools.iter().map(|r| plumes(r.gi("singDrawGiftAward"))).collect(); single.sort(); single.dedup();
    let mut ten: Vec<i64> = pools.iter().map(|r| plumes(r.gi("drawsGiftAward"))).collect(); ten.sort(); ten.dedup();
    assert!(single == [75] && ten == [750], "summon bonus in all {} pools: single {single:?}, ten {ten:?}", pools.len());
    assert!(plumes(67) == 25 && plumes(68) == 100 && plumes(69) == 1000, "duplicate gear converts to 25 / 100 / 1000");
}

// The first monthly key-pack reset (2026-12-10) cleared every chain at once; undone: in December 2026 each player's chain steps go
// back once to what they were before (the 2026-12-09 backup + December chain purchases from the crystal log), kept in
// data/keypacks-2026-12.json. Only meaningful while it is December 2026.
#[test]
fn key_pack_december_repair() {
    use crate::shop::{discount_offered, discounts_bought};
    if date_of(crate::util::now_sec())[..7] != *"2026-12" { eprintln!("not December 2026: the repair is a no-op, nothing to check"); return; }
    let dir = crate::config::config().data_dir.clone();
    std::fs::create_dir_all(dir.join("events")).unwrap();
    std::fs::create_dir_all(dir.join("backups/2026-12-09/players")).unwrap();
    let _ = std::fs::remove_file(dir.join("keypacks-2026-12.json"));
    let ev = |u: i64, id: i64| json!({ "t": 0, "type": "crystals", "u": u, "delta": -30, "reason": format!("gift pack {id}") }).to_string();
    // player 5: step 1 bought in November (backup), steps 2-3 in December after the backup (log only)
    std::fs::write(dir.join("backups/2026-12-09/players/5.json"), json!({ "userId": 5, "discountsBought": { "1": 1, "411": 1 } }).to_string()).unwrap();
    // player 8: whole Cosmic chain to step 4 in November, nothing since
    std::fs::write(dir.join("backups/2026-12-09/players/8.json"), json!({ "userId": 8, "discountsBought": { "421": 1, "422": 1, "423": 1, "424": 1 } }).to_string()).unwrap();
    std::fs::write(dir.join("events/2026-12-10.jsonl"), [ev(5, 412), ev(5, 413), ev(8, 1), ev(7, 421)].join("\n") + "\n").unwrap();
    // the reset had cleared them (stamp set, steps gone; player 5 even had the first try's flag)
    let mut p5 = json!({ "userId": 5, "discountsBought": { "1": 1 }, "keyPacksMonth": "2026-12", "keyPacksDec": 1 });
    assert!(discount_offered(&mut p5, 414) && discount_offered(&mut p5, 421) && !discount_offered(&mut p5, 411), "Nov step 1 + Dec steps 2-3: offered Star step 4, Cosmic step 1");
    assert_eq!(discounts_bought(&mut p5).gi("1"), 1, "Mystery Gift count kept");
    let mut p8 = json!({ "userId": 8, "discountsBought": {}, "keyPacksMonth": "2026-12" });
    assert!(discount_offered(&mut p8, 425) && discount_offered(&mut p8, 411), "November-only buyer keeps the chain position (Cosmic step 5)");
    let mut p7 = json!({ "userId": 7 }); // a new player since the backup
    assert!(discount_offered(&mut p7, 422), "player newer than the backup: Cosmic step 1 from the log");
    discounts_bought(&mut p5).put("414", 1);
    assert!(discount_offered(&mut p5, 415), "runs once (a later purchase is kept)");
    assert!(dir.join("keypacks-2026-12.json").exists(), "state kept in data/keypacks-2026-12.json");
}

// Madust pass rewards (Cosmic Madust x6 at pass level 6): claiming with a hero pick gives that hero's copies, not the Madust; a hero
// the player does not own is refused; the one-time repair takes back Madust that an earlier claim put in the bag.
#[test]
fn madust_pass_rewards() {
    let season = current_season();
    let row = table("Cfg_ActiveReward_Json").as_object().unwrap().values().find(|r| r.gi("season") == season && r.gi("awardType") == 1 && r.gs("awardIcon").contains("MagicDust")).cloned().expect("a Madust level");
    let lv = row.gi("activeLv");
    let need = table("Cfg_ActiveLevel_Json").as_object().unwrap().values().find(|r| r.gi("activeLv") == lv).map(|r| r.gi("needActiveExp")).unwrap();
    const SQUIRE_ROW: i64 = 113044; // Cfg_SelectAward 113: Squire card 120201 x6 per 6 Madust
    let mk = || json!({ "userId": 1, "roles": [{ "roleuid": "1_110001", "rolecfgid": 110001, "rolelv": 1, "skin": 1100010, "skins": [] }], "equips": [], "lineups": [],
        "items": [{ "itemid": ITEM_CHEESE, "itemnum": need }] });
    let mut p = mk();
    let res = pass_claim(&mut p, lv, 1, SQUIRE_ROW);
    assert!(have(&p, 120201) == 6 && have(&p, 120615) == 0 && res.map(|r| r.dust_item_id) == Some(120615), "season {season} lv {lv}: pick Squire -> Squire copies {}, Madust {}", have(&p, 120201), have(&p, 120615));
    let mut q = mk();
    assert!(pass_claim(&mut q, lv, 1, 113002).is_none() && have(&q, 120615) == 0, "a hero not owned (Warlord 113002) is refused");
    let mut r = mk();
    assert!(pass_claim(&mut r, lv, 1, 0).is_none() && have(&r, 120615) == 0, "claim without a pick refused (Madust never lands in the bag)");
    // what such a claim did before 2026-11-28: the level taken, the Madust in the bag
    r["active"]["claimed"].as_array_mut().unwrap().push(json!(format!("{lv}:1")));
    r["items"].as_array_mut().unwrap().push(json!({ "itemid": 120615, "itemnum": 6 }));
    let before = have(&r, 120615);
    let undone = repair_dust_claims(&mut r);
    let again = pass_claim(&mut r, lv, 1, SQUIRE_ROW);
    assert!(before == 6 && have(&r, 120615) == 0 && undone == 1 && again.is_some() && have(&r, 120201) == 6, "repair: Madust {before} -> {}, {undone} level reopened", have(&r, 120615));
}
