//! Ports of server/tools/test_bronze_progression.ts, test_collect.ts, test_pass_choice.ts, test_pick_sources.ts, test_summon.ts,
//! test_chosen_summon.ts.
use crate::active::{claim as pass_claim, current_season, take_extra};
use crate::awards::*;
use crate::cfg::{base_dir, base_table, table};
use crate::jx::*;
use crate::players::get_or_create_player;
use crate::shop::{active_pools, draw};
use serde_json::{json, Value};

fn have(p: &Value, id: i64) -> i64 { p.ga("items").iter().find(|i| i.gi("itemid") == id).map(|i| i.gi("itemnum")).unwrap_or(0) }
fn set_item(p: &mut Value, id: i64, n: i64) {
    let items = p["items"].as_array_mut().unwrap();
    match items.iter_mut().find(|i| i.gi("itemid") == id) { Some(i) => i["itemnum"] = json!(n), None => items.push(json!({ "itemid": id, "itemnum": n })) }
}

// Unreleased content (bronze heroes in summons and hero level stats): every pool's pull table has the bronze-hero row (~20% of single
// pulls), pulls really give them; Cfg_HeroLvUp: HP +1% per level up (rounded), Attack +1 at levels 5, 10 and 15, for every hero.
#[test]
fn bronze_heroes_in_summons_and_level_stats() {
    let items = table("Cfg_Item_Json"); let heroes = table("Cfg_Hero_Json");
    let bronze = |id: i64| { let it = items.g(&id.to_string()); it.gi("itemType") == 3 && heroes.g(&it.gt("para1")).gi("rare") == 1 };
    for pool in active_pools(None) {
        let row = pool.row;
        let rows: Vec<Value> = table("Cfg_Draw_Json").as_object().unwrap().values().filter(|r| r.gi("drawId") == row.gi("singDraw")).cloned().collect();
        let total: f64 = rows.iter().map(|r| r.gf("dropWeight")).sum();
        let br = rows.iter().find(|r| r.gi("award") == 9910).unwrap_or_else(|| panic!("pool {}: no bronze-hero row", row.gi("id")));
        assert!((br.gf("dropWeight") / total - 0.2).abs() < 0.001, "pool {}: bronze-hero row {:.1}%", row.gi("id"), 100.0 * br.gf("dropWeight") / total);
        let mut p = json!({ "userId": 1, "items": [{ "itemid": 120601, "itemnum": 1_000_000_000i64 }], "roles": [], "equips": [] });
        let (mut got, mut pulls) = (0, 0);
        for _ in 0..200 {
            p["shop"] = Value::Null;
            let r = draw(&mut p, row.gi("id"), 2);
            if r.err != 0 { break; }
            for a in &r.awards { pulls += 1; if bronze(a.g("award").g("originAward").g("bagitem").gi("itemid")) { got += 1; } }
        }
        let f = got as f64 / pulls as f64;
        assert!(pulls == 2000 && f > 0.14 && f < 0.23, "pool {}: {got}/{pulls} pulls were bronze heroes", row.gi("id"));
    }
    let base = base_table("Cfg_HeroLvUp_Json"); let lv = table("Cfg_HeroLvUp_Json");
    let mut bad = 0;
    for (k, r) in base.as_object().unwrap() {
        let l = r.gi("heroLv");
        let hp = (r.gf("hpMax") * (1.0 + (l - 1) as f64 / 100.0) + 1e-9).round() as i64;
        let atk = r.gi("attack") + [5, 10, 15].iter().filter(|t| l >= **t).count() as i64;
        let x = lv.g(k);
        if x.gi("hpMax") != hp || x.gi("attack") != atk { bad += 1; }
    }
    let sq = |l: i64| { let r = lv.g(&(110001 * 100 + l).to_string()); format!("{}/{}", r.gi("hpMax"), r.gi("attack")) };
    assert!(bad == 0 && sq(1) == "106/10" && sq(10) == "116/12", "{bad} rows off; Squire lv1 {}, lv5 {}, lv10 {}", sq(1), sq(5), sq(10));
}

// request1611 (buy a collectible), 1612 (flash card on a card) and 1305 (overflow convert) on a throwaway player record.
#[test]
fn collectibles_flash_cards_and_overflow() {
    use crate::collects::{buy_collectible, use_flash_card, Buy};
    use crate::upgrade::convert_overflow;
    let mut p = json!({ "userId": 1, "roles": [{ "roleuid": "1_110001", "rolecfgid": 110001, "rolelv": 1, "skin": 1100010, "skins": [1100010] }], "equips": [],
        "items": [{ "itemid": 120607, "itemnum": 1000 }, { "itemid": 120601, "itemnum": 100 }, { "itemid": 122001, "itemnum": 1 }, { "itemid": 120201, "itemnum": 7 }], "lineups": [] });
    // skins are sold in the shop only: the Collection shows them without selling them
    assert!(matches!(buy_collectible(&mut p, 120303, 1, 5), Buy::Err(_)) && have(&p, 120607) == 1000, "Collection skin refused");
    assert!(matches!(buy_collectible(&mut p, 120610, 1, 2), Buy::Ok { .. }) && have(&p, 120607) == 500 && have(&p, 120610) == 1, "emote 120610 for 500 plumes");
    // a second copy of an owned cosmetic converts (emote 120610: overflowChangeItem x overflowChangeItemNum)
    let it = table("Cfg_Item_Json").g("120610").clone();
    let (to, per) = (it.gi("overflowChangeItem"), it.gi("overflowChangeItemNum"));
    let before = have(&p, to);
    let dup = grant(&mut p, &[ig(120610, 1)]);
    assert!(have(&p, 120610) == 1 && !dup[0].g("convertMsg").is_null() && have(&p, to) == before + per, "duplicate emote -> {per} x {to}");
    // a skin of an owned hero: first copy joins role.skins, the second converts
    grant(&mut p, &[ig(120303, 1)]);
    let g0 = have(&p, 120600);
    grant(&mut p, &[ig(120303, 1)]);
    let skin_rate = table("Cfg_Item_Json").g("120303").gi("overflowChangeItemNum");
    assert!(p["roles"][0].ga("skins").iter().any(|s| int(s) == 1100011) && have(&p, 120600) == g0 + skin_rate, "skin granted then converted");
    assert!(matches!(buy_collectible(&mut p, 121001, 1, 1), Buy::Err(_)), "card back not on sale yet");
    // flash card 122001 = Cfg_FlashCard 1001 on hero 110001
    assert!(use_flash_card(&mut p, 110001, 122001, 1) && p["roles"][0].gi("flashCard") == 122001, "flash card on hero");
    assert!(!use_flash_card(&mut p, 110002, 122001, 1), "flash card wrong hero refused");
    assert!(use_flash_card(&mut p, 110001, 0, 1) && p["roles"][0].gi("flashCard") == 0, "base frame");
    // overflow: level 1 refused, at max level 7 copies -> gold
    assert!(convert_overflow(&mut p, 120201).is_none(), "overflow below max refused");
    let mut lv = 1;
    while table("Cfg_HeroLvUp_Json").g(&(110001 * 100 + lv).to_string()).gf("consumeNum1") >= 0.0 && !table("Cfg_HeroLvUp_Json").g(&(110001 * 100 + lv).to_string()).is_null() { lv += 1; }
    p["roles"][0]["rolelv"] = json!(lv);
    let gold0 = have(&p, 120600);
    let rate = table("Cfg_Item_Json").g("120201").gf("overflowChangeItemNum");
    let c = convert_overflow(&mut p, 120201);
    assert!(c.is_some() && have(&p, 120201) == 0 && have(&p, 120600) == gold0 + (7.0 * rate).floor() as i64, "overflow at max lv {lv}: 7 x {rate}");
}

fn pass_player(uid: i64) -> Value {
    let mut p = get_or_create_player(uid, &format!("u{uid}"), &format!("d{uid}"), "pass");
    set_item(&mut p, 120603, 30_000);
    if p.g("active").is_object() { p["active"]["claimed"] = json!([]); }
    p
}

// Season Pass levels whose reward is a choice box (120630 "choose a Silver hero", levels 31/41/51): the pass sends the pick; the picked
// hero comes instead of the box. No pick = refused. The one-time repair swaps a box left in the bag for its Chosen Summon price.
#[test]
fn pass_choice_boxes_need_a_pick() {
    let row = table("Cfg_ActiveReward_Json").as_object().unwrap().values().find(|r| r.gi("season") == current_season() && r.gi("activeLv") == 31 && r.gi("awardType") == 1).cloned().unwrap();
    let options: Vec<Value> = table("Cfg_SelectAward_Json").as_object().unwrap().values().filter(|x| x.gi("selectId") == 103 && x.gi("needOwnItem") == 0).cloned().collect();
    assert_eq!(row.gi("commonAward"), 400, "level 31 reward is award {}", row.gi("commonAward"));
    let mut p = pass_player(9_100_050);
    assert!(pass_claim(&mut p, 31, 1, 0).is_none(), "claim without a pick refused");
    let opt = &options[0];
    let r = pass_claim(&mut p, 31, 1, opt.gi("id"));
    assert!(r.map(|r| r.items.len() == 1 && r.items[0].item_id == opt.gi("itemId")).unwrap_or(false), "pick row {} gives item {}", opt.gi("id"), opt.gi("itemId"));
    assert!(!p.ga("items").iter().any(|i| i.gi("itemid") == 120630 && i.gi("itemnum") > 0), "no box in the bag");
    assert!(pass_claim(&mut p, 31, 1, opt.gi("id")).is_none(), "claimed once");
    let mut p = pass_player(9_100_051);
    assert!(pass_claim(&mut p, 31, 1, 999_999).is_none(), "invalid pick refused");
    // repair
    let mut p = pass_player(9_100_052);
    if let Some(o) = p.as_object_mut() { o.remove("passBoxRefund"); }
    p["items"].as_array_mut().unwrap().push(json!({ "itemid": 120630, "itemnum": 2 }));
    let mails = p.ga("mails").len();
    crate::shop::refund_pass_choice_boxes(&mut p);
    assert!(!p.ga("items").iter().any(|i| i.gi("itemid") == 120630 && i.gi("itemnum") > 0), "repair: box gone");
    assert_eq!(p.ga("mails").len(), mails + 1, "repair: one mail");
    crate::shop::refund_pass_choice_boxes(&mut p);
    assert_eq!(p.ga("mails").len(), mails + 1, "repair runs once");
}

// Choice boxes (itemType 24) and Madust (20) can't be opened from the bag: each reward that holds one must take the player's pick. This
// scans every config table for rewards that can give one and fails on a source no claim handles. Then the pass extra reward.
fn ints_of(v: &Value) -> Vec<i64> {
    match v {
        Value::Array(a) => a.iter().map(int).collect(),
        Value::String(s) => { let mut out = vec![]; let mut cur = String::new();
            for c in s.chars().chain(std::iter::once(' ')) { if c.is_ascii_digit() { cur.push(c); } else if !cur.is_empty() { out.push(cur.parse().unwrap_or(0)); cur.clear(); } }
            out }
        o => vec![int(o)],
    }
}
fn not_award_column(c: &str) -> bool {
    let l = c.to_lowercase();
    if ["awardcode", "itemnumadd", "awardcount", "awardicon", "_language"].iter().any(|s| l.contains(s)) { return true; }
    let t = l.trim_end_matches(|c: char| c.is_ascii_digit());
    t.ends_with("num")
}
#[test]
fn every_pick_reward_has_a_claim_that_takes_the_pick() {
    let items = table("Cfg_Item_Json");
    let pick_items: std::collections::HashSet<i64> = items.as_object().unwrap().iter().filter(|(_, r)| [20, 24].contains(&r.gi("itemType"))).map(|(k, _)| k.parse().unwrap()).collect();
    let pick_drops: std::collections::HashSet<i64> = table("Cfg_Drop_Json").as_object().unwrap().values().filter(|d| pick_items.contains(&d.gi("itemId"))).map(|d| d.gi("dropId")).collect();
    let mut pick_awards = std::collections::HashSet::new();
    for (k, r) in table("Cfg_Award_Json").as_object().unwrap() {
        if (1..=6).any(|i| pick_items.contains(&r.gi(&format!("itemId{i}")))) || (1..=3).any(|i| pick_drops.contains(&r.gi(&format!("dropId{i}")))) { pick_awards.insert(k.parse::<i64>().unwrap()); }
    }
    let handled = ["Cfg_ActiveReward_Json.commonAward", "Cfg_Shop_Json.commonAwardIds", "Cfg_SignInReward_Json.award", "Cfg_GlobalConfig_Json.extraCheeseAward"];
    let mut found: std::collections::BTreeMap<String, std::collections::BTreeSet<String>> = Default::default();
    let mut files: Vec<String> = std::fs::read_dir(base_dir()).unwrap().filter_map(|e| e.ok()).map(|e| e.file_name().to_string_lossy().to_string()).collect();
    files.sort();
    for f in files {
        if ["Cfg_Award_Json", "Cfg_Drop_Json", "Cfg_Item_Json", "Cfg_SelectAward_Json"].contains(&f.as_str()) { continue; }
        let tb = table(&f);
        let Some(tb) = tb.as_object() else { continue };
        for (k, r) in tb {
            let Some(r) = r.as_object() else { continue };
            for (c, v) in r {
                let gc = f == "Cfg_GlobalConfig_Json";
                let lk = k.to_lowercase(); let lc = c.to_lowercase();
                if gc { if !(lk.contains("award") || lk.contains("reward")) { continue; } }
                else if !(lc.contains("award") || lc.contains("reward") || lc.contains("item")) || not_award_column(c) { continue; }
                let vals = ints_of(v);
                if gc { if !vals.iter().any(|x| pick_awards.contains(x)) { continue; } }
                else if !vals.iter().any(|x| pick_awards.contains(x) || pick_items.contains(x)) { continue; }
                let key = if gc { format!("{f}.{k}") } else { format!("{f}.{c}") };
                found.entry(key).or_default().insert(k.clone());
            }
        }
    }
    let unhandled: Vec<String> = found.iter().filter(|(k, _)| !handled.contains(&k.as_str())).map(|(k, v)| format!("{k} ({} rows)", v.len())).collect();
    assert!(unhandled.is_empty(), "NOT HANDLED: {unhandled:?}");

    let p = get_or_create_player(9_100_053, "u9100053", "d9100053", "extra");
    let owned = p.ga("roles")[0].gi("rolecfgid");
    let sel = items.g("120623").gi("para1");
    let opt = table("Cfg_SelectAward_Json").as_object().unwrap().values().find(|x| x.gi("selectId") == sel && items.g(&x.gt("itemId")).gi("para1") == owned).cloned();
    let madust = [ig(120623, 1)];
    assert!(take_extra(&p, &madust, 120623).is_none(), "extra reward: rolled Madust without a pick refused");
    let t = opt.as_ref().and_then(|o| take_extra(&p, &madust, o.gi("id")));
    assert!(t.as_ref().map(|t| !t.0.iter().any(|g| g.item_id == 120623)).unwrap_or(false), "extra reward: Madust + pick {:?}", opt.map(|o| o.gi("id")));
    assert_eq!(take_extra(&p, &[ig(120600, 200)], 120600).map(|t| t.0[0].item_id), Some(120600), "extra reward: plain item taken as rolled");
}

// Summons: the reveal screen needs exactly one award per pull, so x1 -> 1 award, x10 -> 10; the Fantasy Plume gift comes separately
// (backAwards). No offered banner may be empty (draw tables missing).
#[test]
fn every_banner_gives_one_award_per_pull() {
    let base = get_or_create_player(9_100_060, "u9100060", "d9100060", "summon");
    for pool in active_pools(None) {
        let id = pool.row.gi("id");
        for ty in [1, 2] {
            let mut counts = std::collections::BTreeSet::new();
            for _ in 0..60 {
                let mut p = base.clone();
                for i in [120608, 120609, 120601, 120610] { set_item(&mut p, i, 99_999); }
                let r = draw(&mut p, id, ty);
                if r.err != 0 { counts.insert(-r.err); continue; }
                counts.insert(r.awards.len() as i64);
                // every pull must hold an item (an empty one leaves its orb unopenable)
                if r.awards.iter().any(|x| x.g("award").g("originAward").is_null()) { counts.insert(0); }
            }
            let want = if ty == 2 { 10 } else { 1 };
            assert!(counts.len() == 1 && counts.contains(&want), "pool {id} x{want}: awards per draw {counts:?}");
        }
    }
}

// Chosen Summon (Rainbow shop slots 24/25, item 120630/120631 = choice box): buying with a picked card grants that card, an invalid pick
// charges nothing, and boxes bought before the fix are refunded once by mail.
#[test]
fn chosen_summon_grants_the_picked_card() {
    let mut p = get_or_create_player(9_100_061, "u9100061", "d9100061", "chosen");
    const PLUME: i64 = 120607; const PICK: i64 = 120213; const ROW: i64 = 103002;
    set_item(&mut p, PLUME, 20_000);
    assert!(select_option(103, PICK, None).is_some() || select_option(103, ROW, None).map(|g| g.item_id) == Some(PICK), "pick or row valid");
    assert_eq!(select_option(103, ROW, None).map(|g| g.item_id), Some(PICK), "row valid");
    let bad = crate::shop::buy_general(&mut p, 24, 999_999);
    let after_bad = have(&p, PLUME);
    let ok = crate::shop::buy_general(&mut p, 24, ROW);
    assert!(bad.is_none() && after_bad == 20_000, "invalid pick refused, plumes {after_bad}");
    assert!(ok.as_ref().map(|o| o.item_id) == Some(PICK) && have(&p, PICK) >= 1 && have(&p, 120630) == 0 && have(&p, PLUME) == 17_500, "valid pick: card {}, box {}, plumes {}", have(&p, PICK), have(&p, 120630), have(&p, PLUME));
    // an old box from before the fix
    p["items"].as_array_mut().unwrap().push(json!({ "itemid": 120630, "itemnum": 1 }));
    let before = have(&p, PLUME);
    crate::shop::refund_choice_boxes(&mut p);
    let mail = p.ga("mails").first().cloned().unwrap_or(Value::Null);
    let att = mail.ga("attachment").first().cloned().unwrap_or(Value::Null);
    assert!(have(&p, 120630) == 0 && have(&p, PLUME) == before, "box refunded");
    assert!(att.gi("itemId") == PLUME && att.gi("num") == 2500, "refund mail {}", mail);
}
