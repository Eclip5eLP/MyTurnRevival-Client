//! M4 battle pass ("Set" / War Order, Protocol.Active; ActiveTaskController 2061-2073). Pass XP is cheese (item 120603).
//! Revival rules: every player owns the Gold Pass; the 12 themed seasons take turns by calendar month.
use crate::awards::{grant, item_records, must_pick, resolve_award, select_option, shape_dust, ItemGrant, ig};
use crate::cfg::{global_str, row, rows, rows_shared};
use crate::game::{on, SendOpts};
use crate::jx::*;
use crate::players::{add_item, load_player, save_player};
use crate::util::month_key;
use crate::winfo;
use chrono::{Datelike, Duration, TimeZone, Utc};
use serde_json::{json, Value};

pub const ITEM_CHEESE: i64 = 120603;
const SEASONS: [i64; 12] = [10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21];

fn week_key() -> String {
    let d = Utc::now();
    let start = Utc.with_ymd_and_hms(d.year(), d.month(), d.day(), 0, 0, 0).unwrap();
    let back = (d.weekday().num_days_from_sunday() as i64 + 6) % 7;
    (start - Duration::days(back)).format("%Y-%m-%d").to_string()
}

pub fn current_season() -> i64 {
    let d = Utc::now();
    let months = d.year() as i64 * 12 + d.month0() as i64;
    SEASONS[(months % SEASONS.len() as i64) as usize]
}

fn gnum(s: &str, d: f64) -> f64 { let v = num(&Value::from(global_str(s))); if v != 0.0 { v } else { d } }
fn cheese_of(p: &Value) -> i64 { p.ga("items").iter().find(|i| i.gi("itemid") == ITEM_CHEESE).map(|i| i.gi("itemnum")).unwrap_or(0) }

/// The pass state of the save, rolled over to the current month / season / week.
fn act(p: &mut Value) -> &mut Value {
    if !p.g("active").is_object() { p.put("active", json!({ "month": month_key(), "claimed": [], "week": week_key(), "weekCheese": 0 })); }
    if p.g("active").gs("month") != month_key() {
        // New season: XP (cheese) and claims start over.
        let a = p.get_mut("active").unwrap();
        a.put("month", month_key()); a.put("claimed", json!([])); a.put("extraClaimed", 0);
        if let Some(m) = a.as_object_mut() { m.remove("pendingExtra"); }
        let have = cheese_of(p);
        if have != 0 { add_item(p, ITEM_CHEESE, -have); }
    }
    let a = p.get_mut("active").unwrap();
    if !a.has("season") || a.gi("season") != current_season() {
        a.put("season", current_season()); a.put("claimed", json!([])); a.put("extraClaimed", 0);
        if let Some(m) = a.as_object_mut() { m.remove("pendingExtra"); }
    }
    if a.gs("week") != week_key() { a.put("week", week_key()); a.put("weekCheese", 0); }
    p.get_mut("active").unwrap()
}
fn claimed_has(a: &Value, key: &str) -> bool { a.ga("claimed").iter().any(|c| c.as_str() == Some(key)) }

pub fn active_level(exp: i64) -> i64 {
    let mut lv = 1;
    for r in rows_shared("Cfg_ActiveLevel_Json") { if r.gf("needActiveExp") <= exp as f64 { lv = lv.max(r.gi("activeLv")); } }
    lv
}

fn reward_row(season: i64, lv: i64, award_type: i64) -> Option<Value> {
    rows_shared("Cfg_ActiveReward_Json").into_iter().find(|r| r.gi("season") == season && r.gi("activeLv") == lv && r.gi("awardType") == award_type).map(|r| (*r).clone())
}

/// Past the last level, every cheeseNumForExtraReward cheese earns one extra reward. Returns how many are waiting.
fn extra_available(p: &mut Value) -> i64 {
    let top = rows_shared("Cfg_ActiveLevel_Json").iter().map(|r| r.gi("needActiveExp")).max().unwrap_or(0);
    let step = gnum("cheeseNumForExtraReward", 500.0) as i64;
    let total = (((cheese_of(p) - top) as f64 / step as f64).floor() as i64).max(0);
    let claimed = act(p).gi("extraClaimed");
    (total - claimed).max(0)
}

/// Protocol.Active (Player.active and the 206x answers).
pub fn active_msg(p: &mut Value) -> Value {
    act(p);
    let season = current_season();
    let exp = cheese_of(p);
    let lv = active_level(exp);
    let mut awards = vec![];
    let a = p.g("active").clone();
    for l in 1..=lv {
        for t in [1, 2] {
            let Some(r) = reward_row(season, l, t) else { continue };
            if r.gi("commonAward") == 0 && r.gi("selectAward") == 0 { continue; }
            awards.push(json!({ "activeLv": l, "awardType": t, "receiveState": if claimed_has(&a, &format!("{l}:{t}")) { 1 } else { 0 }, "items": [] }));
        }
    }
    let extra = extra_available(p);
    json!({ "allExp": exp, "awards": awards, "pState": 1, "resetPrompt": 0, "seasonId": season, "weekExp": a.g("weekCheese"), "extraAwardNum": extra, "extraAwards": [] })
}

/// Cheese for a won battle (response1444.cheese). None when the weekly limit is reached.
pub fn battle_cheese(p: &mut Value) -> Option<Value> {
    let st_week = act(p).gi("weekCheese");
    let limit = gnum("cheeseWeeklyLimit", 10000.0) as i64;
    let amount = (gnum("cheeseBattleBonus", 10.0) as i64).min(limit - st_week);
    if amount <= 0 { return None; }
    act(p).put("weekCheese", st_week + amount);
    let award = grant(p, &[ig(ITEM_CHEESE, amount)]).into_iter().next();
    Some(json!({ "award": award, "cheeseUpdateTime": crate::util::now_sec().to_string() }))
}

pub struct Claim { pub items: Vec<ItemGrant>, pub awards: Vec<Value>, pub dust_item_id: i64 }

pub fn claim(p: &mut Value, lv: i64, award_type: i64, pick: i64) -> Option<Claim> {
    act(p);
    let r = reward_row(current_season(), lv, award_type)?;
    let key = format!("{lv}:{award_type}");
    if lv > active_level(cheese_of(p)) || claimed_has(p.g("active"), &key) { return None; }
    let mut items = resolve_award(r.gi("commonAward"));
    let mut dust = 0;
    if r.gi("selectAward") != 0 {
        let opt = if pick != 0 { select_option(r.gi("selectAward"), pick, Some(p)) } else { None };
        items.push(opt?);
    } else if pick != 0 {
        // a Madust reward or a choice box: the picked hero's copies / the picked option instead
        let (it, d) = shape_dust(p, &items, pick)?;
        items = it; dust = d;
    } else if items.iter().any(must_pick) { return None; } // a choice box / Madust needs the pick
    act(p).arr_mut("claimed").push(Value::from(key));
    let awards = grant(p, &items);
    Some(Claim { items, awards, dust_item_id: dust })
}

fn dust_in(items: &[ItemGrant]) -> Vec<ItemGrant> { items.iter().filter(|g| row("Cfg_Item_Json", g.item_id).gi("itemType") == 20).copied().collect() }

/// Repair (once per player): a pass level whose reward is Madust gave the Madust itself; take it back so it can be claimed again.
pub fn repair_dust_claims(p: &mut Value) -> i64 {
    if p.gb("dustRepair") { return 0; }
    p.put("dustRepair", 1);
    act(p);
    let mut undone = 0;
    let keys: Vec<String> = p.g("active").ga("claimed").iter().map(|k| text(k)).collect();
    for key in keys {
        let mut it = key.split(':').map(|x| num(&Value::from(x)) as i64);
        let (lv, ty) = (it.next().unwrap_or(0), it.next().unwrap_or(0));
        let Some(r) = reward_row(current_season(), lv, ty) else { continue };
        if r.gi("selectAward") != 0 { continue; }
        let dust = dust_in(&resolve_award(r.gi("commonAward")));
        let have = |p: &Value, id: i64| p.ga("items").iter().find(|i| i.gi("itemid") == id).map(|i| i.gi("itemnum")).unwrap_or(0);
        if dust.is_empty() || !dust.iter().all(|g| have(p, g.item_id) >= g.num) { continue; }
        for g in &dust { add_item(p, g.item_id, -g.num); }
        let kept: Vec<Value> = p.g("active").ga("claimed").iter().filter(|k| k.as_str() != Some(key.as_str())).cloned().collect();
        act(p).put("claimed", Value::Array(kept));
        undone += 1;
        winfo!("user {}: pass level {} gave Madust; taken back, claimable again", p.gi("userId"), key);
    }
    undone
}

/// The rolled extra reward with the client's pick (request2072 selectItemId). None = refused.
pub fn take_extra(p: &Value, extra: &[ItemGrant], pick: i64) -> Option<(Vec<ItemGrant>, i64)> {
    if extra.iter().any(must_pick) {
        let shaped = shape_dust(p, extra, pick)?;
        return if !shaped.0.iter().any(must_pick) { Some(shaped) } else { None };
    }
    if extra.iter().any(|g| g.item_id == pick) { Some((extra.to_vec(), 0)) } else { None }
}

fn bagmsg(id: i64, n: i64) -> Value { json!({ "bagitem": { "itemid": id, "itemnum": n, "flashCard": 0 } }) }

pub fn register() {
    on(2061, |s, _req, hdr| {
        let Some(mut p) = load_player(s.user_id.get()) else { return s.send_with(2061, json!({}), SendOpts::err(hdr, 1)) };
        let active = active_msg(&mut p);
        save_player(&p);
        s.reply(2061, json!({ "active": active }), hdr);
    });
    // request2064 {activeLv, awardType}: take a level reward.
    on(2064, |s, req, hdr| {
        let (lv, at) = (req.gi("activeLv"), req.gi("awardType"));
        let at1 = if at != 0 { at } else { 1 };
        let p = load_player(s.user_id.get());
        let res = p.and_then(|mut p| claim(&mut p, lv, at1, 0).map(|r| (p, r)));
        let Some((mut p, res)) = res else { return s.send_with(2064, json!({ "activeLv": lv, "awardType": at }), SendOpts::err(hdr, 1)) };
        save_player(&p);
        // `active` refreshes the pass screen
        s.reply(2064, json!({ "rewardType": 1, "awards": res.awards, "active": active_msg(&mut p), "activeLv": lv, "awardType": at1 }), hdr);
    });
    // request2065 {activeLv, awardType, sItemId, animType}: take a choice reward.
    on(2065, |s, req, hdr| {
        let (lv, at, pick) = (req.gi("activeLv"), req.gi("awardType"), req.gi("sItemId"));
        let at1 = if at != 0 { at } else { 1 };
        let p = load_player(s.user_id.get());
        let res = p.and_then(|mut p| claim(&mut p, lv, at1, pick).map(|r| (p, r)));
        let Some((mut p, res)) = res else { return s.send_with(2065, json!({ "activeLv": lv, "awardType": at }), SendOpts::err(hdr, 1)) };
        save_player(&p);
        s.reply(2065, json!({ "awards": res.awards, "active": active_msg(&mut p), "activeLv": lv, "awardType": at1, "animType": req.gi("animType"),
            "showAwards": [], "secondAwards": [], "itemId": if res.dust_item_id != 0 { res.dust_item_id } else { pick } }), hdr);
    });
    // request2067: the "Season Pass was reset" notice was confirmed.
    on(2067, |s, _req, hdr| s.reply(2067, json!({}), hdr));

    // request2071: roll the extra reward (kept until taken, so asking again can't reroll).
    on(2071, |s, _req, hdr| {
        let p = load_player(s.user_id.get());
        let Some(mut p) = p.filter(|_| true) else { return s.send_with(2071, json!({ "showAwards": [] }), SendOpts::err(hdr, 1)) };
        if extra_available(&mut p) < 1 { return s.send_with(2071, json!({ "showAwards": [] }), SendOpts::err(hdr, 1)); }
        let award = gnum("extraCheeseAward", 66.0) as i64;
        if act(&mut p).ga("pendingExtra").is_empty() {
            let items: Vec<Value> = resolve_award(award).iter().map(|g| g.to_value()).collect();
            act(&mut p).put("pendingExtra", Value::Array(items));
        }
        save_player(&p);
        let pend: Vec<ItemGrant> = p.g("active").ga("pendingExtra").iter().map(ItemGrant::from_value).collect();
        s.reply(2071, json!({ "showAwards": item_records(&pend, award) }), hdr);
    });
    // request2072 {selectItemId, animType}: take the rolled extra reward.
    on(2072, |s, req, hdr| {
        let pick = req.gi("selectItemId");
        let p = load_player(s.user_id.get());
        let Some(mut p) = p else { return s.send_with(2072, json!({ "extraAwardNum": 0 }), SendOpts::err(hdr, 1)) };
        act(&mut p);
        let pend: Vec<ItemGrant> = p.g("active").ga("pendingExtra").iter().map(ItemGrant::from_value).collect();
        let shaped = if pend.is_empty() { None } else { take_extra(&p, &pend, pick) };
        let (Some((items, dust)), true) = (shaped, extra_available(&mut p) >= 1) else {
            let n = extra_available(&mut p);
            return s.send_with(2072, json!({ "extraAwardNum": n }), SendOpts::err(hdr, 1));
        };
        let awards = grant(&mut p, &items);
        let a = act(&mut p);
        if let Some(m) = a.as_object_mut() { m.remove("pendingExtra"); }
        a.inc("extraClaimed", 1.0);
        save_player(&p);
        let n = extra_available(&mut p);
        s.reply(2072, json!({ "extraAwardNum": n, "awards": awards, "animType": req.gi("animType"), "itemId": if dust != 0 { dust } else { pick } }), hdr);
    });
    // request2073: no caller in 2.1; acknowledged.
    on(2073, |s, _req, hdr| s.reply(2073, json!({}), hdr));

    // request2070: "Purchase Lv." - buy the cheese missing to the next level with crystals.
    on(2070, |s, _req, hdr| {
        let Some(mut p) = load_player(s.user_id.get()) else { return s.send_with(2070, json!({}), SendOpts::err(hdr, 1)) };
        let exp = cheese_of(&p);
        let lv = active_level(exp);
        let next = rows_shared("Cfg_ActiveLevel_Json").into_iter().find(|r| r.gi("activeLv") == lv + 1);
        let need = next.as_ref().map(|n| n.gi("needActiveExp") - exp).unwrap_or(0);
        let price = need * (gnum("cheeseCostMultiply", 1.0) as i64);
        let crystals = p.ga("items").iter().find(|i| i.gi("itemid") == 120601).map(|i| i.gi("itemnum")).unwrap_or(0);
        if next.is_none() || need <= 0 || lv + 1 > gnum("buyBattlePassLv", 50.0) as i64 || crystals < price {
            return s.send_with(2070, json!({ "active": active_msg(&mut p) }), SendOpts::err(hdr, 1));
        }
        let left = add_item(&mut p, 120601, -price);
        add_item(&mut p, ITEM_CHEESE, need);
        save_player(&p);
        s.reply(2070, json!({ "active": active_msg(&mut p), "consumeAwards": { "originAward": bagmsg(120601, price), "realAward": bagmsg(120601, left) } }), hdr);
    });
    // request1609: cheese state poll.
    on(1609, |s, _req, hdr| {
        let have = load_player(s.user_id.get()).map(|p| cheese_of(&p)).unwrap_or(0);
        s.reply(1609, json!({ "cheese": { "award": { "originAward": bagmsg(ITEM_CHEESE, 0), "realAward": bagmsg(ITEM_CHEESE, have) },
            "cheeseUpdateTime": crate::util::now_sec().to_string() } }), hdr);
    });
    // request1743: buy cheeseBuyNum cheese for cheesePrice crystals.
    on(1743, |s, _req, hdr| {
        let p = load_player(s.user_id.get());
        let n = gnum("cheeseBuyNum", 200.0) as i64;
        let price = gnum("cheesePrice", 10.0) as i64;
        let Some(mut p) = p.filter(|p| p.ga("items").iter().find(|i| i.gi("itemid") == 120601).map(|i| i.gi("itemnum")).unwrap_or(0) >= price) else {
            return s.send_with(1743, json!({}), SendOpts::err(hdr, 1));
        };
        let left = add_item(&mut p, 120601, -price);
        let cheese = grant(&mut p, &[ig(ITEM_CHEESE, n)]).into_iter().next();
        save_player(&p);
        s.reply(1743, json!({ "cost": { "originAward": bagmsg(120601, price), "realAward": bagmsg(120601, left) }, "cheese": cheese }), hdr);
    });
    // request2066: take every available reward at once.
    on(2066, |s, _req, hdr| {
        let Some(mut p) = load_player(s.user_id.get()) else { return s.send_with(2066, json!({}), SendOpts::err(hdr, 1)) };
        let mut awards: Vec<Value> = vec![];
        let msg = active_msg(&mut p);
        for a in msg.ga("awards") {
            if a.gi("receiveState") != 0 { continue; }
            let r = reward_row(current_season(), a.gi("activeLv"), a.gi("awardType"));
            if r.map(|r| r.gi("selectAward") != 0).unwrap_or(false) { continue; } // choices need the player's pick
            if let Some(c) = claim(&mut p, a.gi("activeLv"), a.gi("awardType"), 0) { awards.extend(c.awards); }
        }
        save_player(&p);
        s.reply(2066, json!({ "active": active_msg(&mut p), "awards": awards }), hdr);
    });
}
