//! Card stars: every hero, gear and battle item card collects stars by winning with it. Player.cards = {cardId, star, ...}.
use crate::cfg::{global_str, row};
use crate::jx::*;
use serde_json::{json, Value};
use std::collections::BTreeSet;

fn new_card() -> Value { json!({ "star": 0, "standardWinCount": 0, "rankingWinCount": 0 }) }

/// The save's card records (migrates old cardStars once, applies the star fix once). Returns the `cards` object.
pub fn cards_of(p: &mut Value) -> &mut Value {
    if !p.g("cards").is_object() {
        let mut cards = Obj::new();
        if let Some(old) = p.go("cardStars") {
            for (id, star) in old { cards.insert(id.clone(), json!({ "star": star, "standardWinCount": 0, "rankingWinCount": 0 })); }
        }
        p.put("cards", Value::Object(cards));
        if let Some(m) = p.as_object_mut() { m.remove("cardStars"); }
    }
    if !p.gb("cardStarFix") {
        // once: cards had the Star Road gain (up to +10 per Standard win); bring them back to 1 per counted win
        if let Some(cards) = p.get_mut("cards").and_then(|c| c.as_object_mut()) {
            for c in cards.values_mut() {
                let cap = c.gi("standardWinCount") + c.gi("rankingWinCount");
                let star = c.gi("star").min(cap);
                c.put("star", star);
            }
        }
        p.put("cardStarFix", 1);
    }
    p.get_mut("cards").unwrap()
}

/// The active deck's card ids (heroes, their gear, battle items).
pub fn deck_card_ids(p: &Value) -> Vec<i64> {
    let lineups = p.ga("lineups");
    let Some(lineup) = lineups.iter().find(|l| l.gi("used") == 1 && l.gi("itype") == 1).or_else(|| lineups.first()) else { return vec![] };
    let role_cfg = |uid: &str| p.ga("roles").iter().find(|r| r.gs("roleuid") == uid).map(|r| r.gi("rolecfgid")).unwrap_or(0);
    let mut out: Vec<i64> = vec![];
    for m in lineup.ga("members") { out.push(role_cfg(m.gs("roleuid"))); }
    for m in lineup.ga("members") { out.push(m.gi("equipId")); }
    for i in lineup.ga("itemsid") { out.push(int(i)); }
    out.into_iter().filter(|x| *x != 0).collect()
}

/// Apply a battle result to the deck's cards. Returns (before = cardOriginalStars, after = cardStars as the gain).
pub fn apply_card_stars(p: &mut Value, battle_type: i64, won: bool, _star_gain: i64) -> (Obj, Obj) {
    let ids = deck_card_ids(p);
    let cards = cards_of(p);
    let mut before = Obj::new();
    let mut after = Obj::new();
    let cap = { let v = num(&Value::from(global_str("starUpperLimit"))); if v != 0.0 { v as i64 } else { 9999999 } };
    let gain = if won { 1 } else { 0 };
    for id in ids {
        let key = id.to_string();
        let c = cards.obj_mut(&key);
        if c.as_object().map(|m| m.is_empty()).unwrap_or(true) { *c = new_card(); }
        let b = c.gi("star");
        before.insert(key.clone(), Value::from(b));
        let ns = cap.min(b + gain);
        c.put("star", ns);
        if won && battle_type == 5 { c.inc("standardWinCount", 1.0); }
        if won && battle_type == 7 { c.inc("rankingWinCount", 1.0); }
        after.insert(key, Value::from(ns - b));
    }
    (before, after)
}

/// Count a finished battle for the Profile's Card stats tab. mode: 0 Standard, 1 Ranked, 2 Draft.
pub fn record_card_battle(p: &mut Value, mode: usize, won: bool, ids: &[i64], season: i64) {
    let cards = cards_of(p);
    let uniq: BTreeSet<i64> = ids.iter().copied().filter(|x| *x != 0).collect();
    // keep first-seen order like a JS Set
    let mut order: Vec<i64> = vec![];
    for id in ids { if *id != 0 && !order.contains(id) { order.push(*id); } }
    let _ = uniq;
    for id in order {
        let c = cards.obj_mut(&id.to_string());
        if c.as_object().map(|m| m.is_empty()).unwrap_or(true) { *c = new_card(); }
        let seasons = c.obj_mut("seasons");
        let rowv = seasons.arr_mut(&season.to_string());
        if rowv.is_empty() { *rowv = vec![Value::from(0); 6]; }
        if won { let x = int(&rowv[mode * 2]); rowv[mode * 2] = Value::from(x + 1); }
        let x = int(&rowv[mode * 2 + 1]);
        rowv[mode * 2 + 1] = Value::from(x + 1);
        if won {
            let m = crate::util::iso_now()[..7].to_string();
            c.obj_mut("months").inc(&m, 1.0);
        }
    }
}

fn win_data(c: Option<&Value>) -> Vec<Value> {
    let Some(seasons) = c.and_then(|c| c.go("seasons")) else { return vec![] };
    seasons.iter().map(|(season, r)| {
        let a = r.as_array().cloned().unwrap_or_default();
        let g = |i: usize| a.get(i).map(int).unwrap_or(0);
        json!({ "seasonId": season.parse::<f64>().unwrap_or(0.0) as i64, "arenaWinCount": g(0), "arenaBattleCount": g(1),
            "rankingWinCount": g(2), "rankBattleCount": g(3), "peakWinCount": g(4), "peakBattleCount": g(5) })
    }).collect()
}

/// Player.cards.
pub fn cards_msg(p: &mut Value) -> Vec<Value> {
    // JS lists integer-like keys ascending whatever the insertion order (cards just earned are appended here)
    let ordered = crate::jx::js_order(cards_of(p).as_object().unwrap().clone());
    ordered.iter().map(|(id, c)| json!({ "cardId": id.parse::<f64>().unwrap_or(0.0) as i64, "star": c.g("star"), "maxStar": c.g("star"),
        "standardWinCount": c.g("standardWinCount"), "rankingWinCount": c.g("rankingWinCount") })).collect()
}

/// Profile (response1608.cards): every card the player owns with its cardType plus its stars and wins.
pub fn profile_cards_msg(p: &mut Value) -> Vec<Value> {
    let cards = cards_of(p).clone();
    let mut out: Vec<(i64, Value)> = vec![];
    let mut add = |id: i64, ty: i64, out: &mut Vec<(i64, Value)>| {
        if id == 0 || out.iter().any(|(i, _)| *i == id) { return; }
        let c = cards.get(&id.to_string());
        let star = c.map(|c| c.gi("star")).unwrap_or(0);
        out.push((id, json!({ "cardId": id, "cardType": ty, "star": star, "maxStar": star,
            "standardWinCount": c.map(|c| c.gi("standardWinCount")).unwrap_or(0), "rankingWinCount": c.map(|c| c.gi("rankingWinCount")).unwrap_or(0),
            "battleWinData": win_data(c) })));
    };
    for r in p.ga("roles") { add(r.gi("rolecfgid"), 3, &mut out); }
    for e in p.ga("equips") { add(e.gi("equipId"), 5, &mut out); }
    for i in p.ga("items") { if i.gi("itemnum") > 0 && row("Cfg_Item_Json", i.gi("itemid")).gi("itemType") == 6 { add(i.gi("itemid"), 6, &mut out); } }
    for (id, c) in cards.as_object().unwrap() {
        let idn = id.parse::<f64>().unwrap_or(0.0) as i64;
        if out.iter().any(|(i, _)| *i == idn) { continue; }
        out.push((idn, json!({ "cardId": idn, "cardType": 0, "star": c.g("star"), "maxStar": c.g("star"), "standardWinCount": c.g("standardWinCount"),
            "rankingWinCount": c.g("rankingWinCount"), "battleWinData": win_data(Some(c)) })));
    }
    out.into_iter().map(|(_, v)| v).collect()
}

pub fn card_star(p: &mut Value, id: i64) -> i64 { cards_of(p).g(&id.to_string()).gi("star") }
