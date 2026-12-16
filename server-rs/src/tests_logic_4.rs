//! Ports of server/tools/test_reveal.ts, test_schedule_login.ts, test_shop_cosmetics.ts, test_shop_released.ts, test_signin_pick.ts.
use crate::awards::is_released;
use crate::battle_engine::Ev;
use crate::cfg::table;
use crate::jx::*;
use crate::players::get_or_create_player;
use serde_json::{json, Value};

fn have(p: &Value, id: i64) -> i64 { p.ga("items").iter().find(|i| i.gi("itemid") == id).map(|i| i.gi("itemnum")).unwrap_or(0) }

// PvP masking (live report 2026-12-05/07): the opponent's hand reaches a player face down; a card leaving the other hand is revealed
// first with ReplaceCard (ty 3, same uid, the real card), one reveal event per card.
#[test]
fn opponent_cards_are_revealed_when_played() {
    let card = |uid: &str, cardid: i64, ty: i64| json!({ "uid": uid, "cardid": cardid, "ty": ty, "mp": 1, "cellid": "B_1", "level": 1, "revol": 0, "states": [] });
    let ev = |team: &str, cards: Vec<Value>| Ev { ty: "CardGroupEvent".into(), body: json!({ "teamid": team, "skuid": "", "cards": cards }) };
    let evs = vec![ev("B", vec![card("skill9", 100110, 2)]), ev("B", vec![card("skill10", 100120, 1)]), ev("A", vec![card("skill3", 100130, 2)])];
    let out = crate::battle::mask_for(&evs, "A", false);
    assert_eq!(out.len(), 4, "stream for A");
    let c = |i: usize, j: usize| out[i].body.ga("cards")[j].clone();
    assert!(c(0, 0).gi("ty") == 3 && c(0, 0).gi("cardid") == 100110 && c(0, 0).gs("uid") == "skill9" && c(1, 0).gi("ty") == 2, "the other side's played card is revealed (ty 3, real id) before its RemoveCard");
    assert_eq!(c(2, 0).gi("cardid"), 1000, "the other side's draw stays face down");
    assert!(c(3, 0).gi("ty") == 2 && c(3, 0).gi("cardid") == 100130, "the own play is untouched (no reveal)");
    // several cards leaving at once: every reveal is an event of its own (live report 2026-12-07: frozen battles)
    let many = crate::battle::mask_for(&[ev("B", vec![card("skill1", 100110, 2), card("skill2", 100120, 2), card("skill3", 100130, 1)])], "A", false);
    let last: Vec<String> = many[2].body.ga("cards").iter().map(|c| format!("{}/{}", c.gi("cardid"), c.gi("ty"))).collect();
    assert!(many.len() == 3 && many[..2].iter().all(|e| e.body.ga("cards").len() == 1 && e.body.ga("cards")[0].gi("ty") == 3) && last.join(" ") == "100110/2 100120/2 1000/1", "several cards leaving: {last:?}");
}

// The rotation the Unity port gets at login: for every sixth hour of three years one main event, one hero event and one season are running.
#[test]
fn login_schedule_has_one_of_each_every_hour() {
    use crate::schedule::*;
    let t0 = crate::util::now_sec();
    let hero = hero_events();
    let (mut bad, mut n) = (0, 0);
    let mut runs: std::collections::HashMap<String, std::collections::HashSet<i64>> = Default::default();
    let mut t = t0;
    while t < t0 + 3 * 365 * 86400 {
        n += 1;
        let s = schedule(t);
        let text = schedule_text(t);
        let rows: Vec<Vec<&str>> = text.split(';').map(|x| x.split(':').collect()).collect();
        let num = |x: &str| x.parse::<i64>().unwrap();
        let on: Vec<&Vec<&str>> = rows.iter().filter(|r| num(r[2]) <= t && t < num(r[3])).collect();
        let main = on.iter().filter(|r| r[0] == "e" && MAIN_EVENTS.contains(&num(r[1]))).count();
        let heroes = on.iter().filter(|r| r[0] == "e" && hero.contains(&num(r[1]))).count();
        let season = on.iter().filter(|r| r[0] == "s").count();
        let same = rows.iter().all(|r| if r[0] == "e" { let e = s.events.get(r[1]).unwrap(); e.gi("startDate") == num(r[2]) && e.gi("endDate") == num(r[3]) }
            else { let e = s.seasons.get(r[1]).unwrap(); e.gi("beginDate") == num(r[2]) && e.gi("endDate") == num(r[3]) });
        if main != 1 || heroes != 1 || season != 1 || !same { bad += 1; }
        for r in on { runs.entry(format!("{}{}", r[0], r[1])).or_default().insert(num(r[2])); }
        t += 6 * 3600; // the TS check steps hourly; schedule() rereads the base table each call, so the debug build steps by 6 hours
    }
    let all = MAIN_EVENTS.len() + hero.len() + 12;
    let least = runs.values().map(|x| x.len()).min().unwrap_or(0);
    assert!(bad == 0 && runs.len() == all && least >= 2, "{n} hours: {bad} wrong; {}/{all} events and seasons ran, each at least {least} times", runs.len());
}

// Collection shop random cosmetic slot (Cfg_Shop 11): rolls portrait frames, card backs, monuments and Mini portraits. Over many rolls
// for a player without them, every newly released cosmetic shows up, at its price index.
#[test]
fn collection_shop_rolls_every_new_cosmetic() {
    let mut p = get_or_create_player(9_100_030, "u9100030", "d9100030", "cosmetics");
    let mut want: Vec<i64> = vec![120112, 121108, 121112];
    want.extend((0..44).map(|i| 126093 + i));
    let prices: Vec<i64> = table("Cfg_Shop_Json").g("11").ga("commonBuyNums").iter().map(int).collect();
    let items = table("Cfg_Item_Json");
    let mut seen: std::collections::HashMap<i64, i64> = Default::default();
    let mut bad_price = 0;
    for _ in 0..3000 {
        if p.g("shop").is_object() { p["shop"]["general"] = json!({}); }
        let m = crate::shop::general_shops_msg(&mut p);
        for x in m.ga("collectionShops") {
            if x.gi("shopId") != 11 { continue; }
            let id = x.g("bagItem").gi("itemid");
            *seen.entry(id).or_default() += 1;
            if items.g(&id.to_string()).gi("itemType") == 17 && prices.get(x.gi("index") as usize).copied() != Some(2500) { bad_price += 1; }
        }
    }
    let missing: Vec<i64> = want.iter().copied().filter(|id| !seen.contains_key(id) && !items.g(&id.to_string()).is_null()).collect();
    assert!(missing.is_empty() && bad_price == 0, "not seen: {missing:?}; wrong price: {bad_price}");
}

// The card / collection / rainbow shops never offer unreleased items (Cfg_Item.beginDate in the future, e.g. Shinobi 120266).
#[test]
fn shops_never_offer_unreleased_items() {
    let mut p = get_or_create_player(9_100_031, "u9100031", "d9100031", "released");
    let (mut bad, mut seen) = (0, 0);
    for _ in 0..300 {
        if p.g("shop").is_object() { p["shop"]["general"] = json!({}); }
        let m = crate::shop::general_shops_msg(&mut p);
        for k in ["cardShops", "collectionShops", "rainbowShops"] {
            for x in m.ga(k) { seen += 1; if !is_released(x.g("bagItem").gi("itemid")) { bad += 1; } }
        }
    }
    assert!(seen > 0 && bad == 0, "{seen} slots rolled, {bad} unreleased");
}

// Sign-in week 1 day 2 gives "Star Pick: Silver Hero" (choice box 120628, Cfg_SelectAward 101): the claim carries the picked option; the
// picked hero card is given, never the box, and a claim without a valid pick is refused. A box given before the fix is taken back once.
#[test]
fn sign_in_choice_box_needs_a_pick() {
    use crate::signin::{claim, repair_sign_in_boxes};
    const BOX: i64 = 120628; const ROW: i64 = 101002; const CARD: i64 = 120213;
    let day = |off: i64| chrono::Utc.timestamp_opt(crate::util::now_sec() - off, 0).unwrap().format("%Y-%m-%d").to_string();
    use chrono::TimeZone;
    let yesterday = day(86400);
    let mk = |uid: i64| {
        let mut p = get_or_create_player(uid, &format!("u{uid}"), &format!("d{uid}"), "pick");
        p["signIn"] = json!({ "section": 1, "day": 1, "last": yesterday }); // day 1 done yesterday: today is day 2
        p["items"].as_array_mut().unwrap().retain(|i| i.gi("itemid") != BOX && i.gi("itemid") != CARD);
        p
    };
    let mut a = mk(9_100_040);
    assert!(claim(&mut a, 0, 0).is_none() && a["signIn"].gi("day") == 1, "claim without a pick is refused");
    assert!(claim(&mut a, 0, 999_999).is_none(), "claim with an invalid pick is refused");
    let got = claim(&mut a, 0, ROW);
    assert!(got.is_some() && have(&a, CARD) >= 1 && have(&a, BOX) == 0 && a["signIn"].gi("day") == 2, "claim with a pick gives the card (card {}, box {})", have(&a, CARD), have(&a, BOX));

    let mut b = mk(9_100_041);
    b["signIn"]["day"] = json!(2); b["signIn"]["last"] = json!(day(0));
    b["items"].as_array_mut().unwrap().push(json!({ "itemid": BOX, "itemnum": 1 }));
    repair_sign_in_boxes(&mut b);
    assert!(have(&b, BOX) == 0 && b["signIn"].gi("day") == 1 && b["signIn"].gs("last") == "", "repair takes the box back and reopens day 2: {}", b["signIn"]);
    assert!(claim(&mut b, 0, ROW).is_some() && have(&b, CARD) >= 1, "reclaiming day 2 with a pick works");
    repair_sign_in_boxes(&mut b);
    assert_eq!(b["signIn"].gi("day"), 2, "repair runs once");
}
