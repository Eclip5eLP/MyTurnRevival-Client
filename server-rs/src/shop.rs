//! M4 shop: Summon (card pools), the lobby SHOP page (gold exchange, card / collection / rainbow shops) and the draw history.
//! No real money anywhere: crystals (120601) are the premium currency and are only earned by playing.
use crate::admin::event;
use crate::awards::{grant, ig, is_released, resolve_award, select_option, ItemGrant};
use crate::career::career_event;
use crate::cfg::{global_str, row, rows, rows_shared};
use crate::config::config;
use crate::game::{on, SendOpts};
use crate::glowspar::glowspar_active;
use crate::jx::*;
use crate::mail::send_mail_default;
use crate::players::{add_item, load_player, save_player};
use crate::tasks::{task_progress, TaskEvent};
use crate::util::*;
use crate::{winfo, wwarn};
use rand::Rng;
use serde_json::{json, Value};
use std::cell::RefCell;
use std::collections::HashSet;

pub const ITEM_CRYSTAL: i64 = 120601;
const DAY: i64 = 86400;
fn ints(key: &str) -> Vec<f64> { global_str(key).split(';').map(|x| num(&Value::from(x))).collect() }

/// The save's shop record {general, poolDraws, pity, records}.
pub fn shop_of(p: &mut Value) -> &mut Value {
    if !p.g("shop").is_object() { p.put("shop", json!({ "general": {}, "poolDraws": {}, "pity": {}, "records": [] })); }
    p.get_mut("shop").unwrap()
}

// ---- card pools (Summon)
const STANDARD_POOL: i64 = 27;
const ROTATION_SECS: i64 = 7 * DAY;
const ROTATION_EPOCH: i64 = 1767571200; // 2026-01-05, a Monday

thread_local! { static DRAW_IDS: RefCell<Option<HashSet<i64>>> = RefCell::new(None); }
fn draw_id_exists(id: i64) -> bool {
    DRAW_IDS.with(|d| {
        let mut d = d.borrow_mut();
        if d.is_none() { *d = Some(rows_shared("Cfg_Draw_Json").iter().map(|x| x.gi("drawId")).collect()); }
        d.as_ref().unwrap().contains(&id)
    })
}

pub struct Pool { pub row: Value, pub end_time: i64 }

/// Pools on offer (the configs carry the original 2021 dates, so the revival runs its own schedule).
pub fn active_pools(p: Option<&mut Value>) -> Vec<Pool> { active_pools_at(p, now_sec()) }
/// `active_pools` at a given clock (seconds).
pub fn active_pools_at(p: Option<&mut Value>, now: i64) -> Vec<Pool> {
    let all = rows_shared("Cfg_DrawShop_Json");
    let mut out: Vec<Pool> = vec![];
    let draws: Value = match p { Some(p) => shop_of(p).g("poolDraws").clone(), None => json!({}) };
    for r in &all {
        if r.gi("beginDate") == 0 && r.gi("duration") == 0 { out.push(Pool { row: (**r).clone(), end_time: 0 }); }
        // The newbie pool (id 1) was switched off in 2.1; only offered if a config patch gives it a date and its images.
        else if r.gi("id") == 1 && r.gi("beginDate") <= now && draws.gi("1") < r.gi("buyLimit") { out.push(Pool { row: (**r).clone(), end_time: 0 }); }
    }
    let std = row("Cfg_DrawShop_Json", STANDARD_POOL);
    if !std.is_null() { out.push(Pool { row: std, end_time: 0 }); }
    let mut by_type: Vec<(i64, Vec<Value>)> = vec![];
    let mut seen: HashSet<String> = HashSet::new();
    let mut sorted: Vec<std::rc::Rc<Value>> = all.iter().cloned().collect();
    sorted.sort_by_key(|r| r.gi("id"));
    for r in sorted {
        let r: Value = (*r).clone();
        let t = r.gi("cardPoolType");
        let key = format!("{t}:{}", r.g("upItems"));
        if !(t == 4 || t == 5) || r.gi("duration") <= 0 || seen.contains(&key) { continue; }
        // A banner whose draw tables are missing would take the price and pull nothing: not offered.
        if !draw_id_exists(r.gi("singDraw")) { continue; }
        seen.insert(key);
        match by_type.iter_mut().find(|(ty, _)| *ty == t) { Some((_, l)) => l.push(r), None => by_type.push((t, vec![r])) }
    }
    let week = (now - ROTATION_EPOCH).div_euclid(ROTATION_SECS);
    let ends = ROTATION_EPOCH + (week + 1) * ROTATION_SECS;
    for (_, list) in &by_type { out.push(Pool { row: list[(week as usize) % list.len()].clone(), end_time: ends }); }
    out.sort_by(|a, b| b.row.gf("showPriority").partial_cmp(&a.row.gf("showPriority")).unwrap_or(std::cmp::Ordering::Equal));
    out
}

/// Protocol.Shop (Player.newShop, response1711).
pub fn shop_msg(p: &mut Value) -> Value {
    let pool_draws = shop_of(p).g("poolDraws").clone();
    let total: i64 = pool_draws.as_object().map(|m| m.values().map(int).sum()).unwrap_or(0);
    let pools = active_pools(Some(p));
    json!({
        "discounts": discount_msgs(p),
        "drawCards": pools.iter().map(|x| json!({ "shopId": x.row.gi("id"), "buyCount": pool_draws.gi(&x.row.gt("id")), "endTime": x.end_time })).collect::<Vec<_>>(),
        "currencyNum": 0,
        "drawCardTimes": total,
    })
}

fn weighted<'a>(rs: &'a [Value], key: &str) -> Option<&'a Value> {
    let total: f64 = rs.iter().map(|r| r.gf(key)).sum();
    let mut x = rand::thread_rng().gen::<f64>() * total;
    for r in rs { x -= r.gf(key); if x < 0.0 { return Some(r); } }
    rs.last()
}

/// Whether a Cfg_Award can give anything: a fixed item or a drop group that has rows.
fn award_gives(award_id: i64) -> bool {
    let r = row("Cfg_Award_Json", award_id);
    if r.is_null() { return false; }
    if (1..=6).any(|i| r.gi(&format!("itemId{i}")) != 0) { return true; }
    let drops: Vec<i64> = (1..=3).map(|i| r.gi(&format!("dropId{i}"))).filter(|x| *x != 0).collect();
    let all = rows_shared("Cfg_Drop_Json");
    drops.iter().any(|d| all.iter().any(|x| x.gi("dropId") == *d))
}

/// One pull from a Cfg_Draw group. `min_ratio` 1 = at least gold, 2 = up gold. Returns the Cfg_Draw row.
fn pull(draw_id: i64, min_ratio: i64) -> Option<Value> {
    // Rows whose award is empty in the shipped config are never picked.
    let rs: Vec<Value> = rows_shared("Cfg_Draw_Json").into_iter().filter(|r| r.gi("drawId") == draw_id && award_gives(r.gi("award"))).map(|r| (*r).clone()).collect();
    let pool: Vec<Value> = if min_ratio != 0 { rs.iter().filter(|r| r.gi("guarantyRatioType") >= min_ratio).cloned().collect() } else { vec![] };
    let use_pool = if min_ratio != 0 && !pool.is_empty() { &pool } else { &rs };
    weighted(use_pool, "dropWeight").cloned()
}
fn gold_row(r: &Option<Value>) -> bool { r.as_ref().map(|r| r.gi("guarantyRatioType") >= 1).unwrap_or(false) }

fn bagmsg(id: i64, n: i64) -> Value { json!({ "bagitem": { "itemid": id, "itemnum": n, "flashCard": 0 } }) }
fn cost_msg(id: i64, n: i64, left: i64) -> Value { json!({ "originAward": bagmsg(id, n), "realAward": bagmsg(id, left) }) }
fn nz(v: i64, d: i64) -> i64 { if v != 0 { v } else { d } }
fn have(p: &Value, id: i64) -> i64 { p.ga("items").iter().find(|i| i.gi("itemid") == id).map(|i| i.gi("itemnum")).unwrap_or(0) }

pub struct DrawResult { pub err: i64, pub shop_data: Value, pub awards: Vec<Value>, pub cost: Vec<Value>, pub gift: Vec<Value> }
fn derr(e: i64) -> DrawResult { DrawResult { err: e, shop_data: Value::Null, awards: vec![], cost: vec![], gift: vec![] } }

/// One summon (request1713).
pub fn draw(p: &mut Value, shop_id: i64, ty: i64) -> DrawResult {
    let pool = match active_pools(Some(p)).into_iter().find(|x| x.row.gi("id") == shop_id) { Some(x) => x.row, None => return derr(1) };
    event("summon", p.gi("userId"), json!({ "pool": shop_id, "count": if ty == 2 { 10 } else { 1 } }));
    let count = if ty == 2 { 10 } else { 1 };
    let done = shop_of(p).g("poolDraws").gi(&shop_id.to_string());
    if done + count > pool.gi("buyLimit") { return derr(2); }
    // Cost: keys; missing keys are bought on the spot with crystals at drawItemPrice each.
    let key_id = if ty == 2 { nz(pool.gi("drawConsumeId"), pool.gi("singDrawConsumeId")) } else { pool.gi("singDrawConsumeId") };
    let key_num = if ty == 2 { nz(pool.gi("drawConsumeNum"), count) } else { nz(pool.gi("singDrawConsumeNum"), 1) };
    let keys_used = if key_id != 0 { have(p, key_id).min(key_num) } else { 0 };
    let price_id = nz(pool.gi("drawItemPriceType"), ITEM_CRYSTAL);
    let price_num = (key_num - keys_used) * pool.gi("drawItemPrice");
    if keys_used < key_num && (pool.gi("drawItemPrice") == 0 || have(p, price_id) < price_num) { return derr(3); }
    let mut costs: Vec<Value> = vec![];
    for (id, n) in [(key_id, keys_used), (price_id, price_num)] {
        if n == 0 { continue; }
        let left = add_item(p, id, -n);
        costs.push(cost_msg(id, n, left));
    }

    let pool_type = pool.gi("cardPoolType");
    let pity_max = rows_shared("Cfg_CardPoolType_Json").into_iter().find(|r| r.gi("cardPoolType") == pool_type).map(|r| r.gi("ensureGoldDrawNum")).unwrap_or(0);
    let mut pulled: Vec<Value> = vec![];
    for _ in 0..count {
        let pity = shop_of(p).g("pity").gi(&pool_type.to_string()) + 1;
        let r = if pity_max != 0 && pity >= pity_max { pull(pool.gi("ensureGoldDraw"), 0).or_else(|| pull(pool.gi("singDraw"), 1)) } else { pull(pool.gi("singDraw"), 0) };
        shop_of(p).obj_mut("pity").put(&pool_type.to_string(), if gold_row(&r) { 0 } else { pity });
        if let Some(r) = r { pulled.push(r); }
    }
    // Ten-draw: at least one silver-or-better (ensureSilverDraw group), replacing the last pull if none came up.
    if count == 10 && pool.gi("ensureSilverDraw") != 0 {
        let rare = |r: &Value| row("Cfg_Award_Json", r.gi("award")).gi("rare");
        if !pulled.iter().any(|r| gold_row(&Some(r.clone())) || rare(r) >= 3) {
            if let Some(g) = pull(pool.gi("ensureSilverDraw"), 0) { if let Some(last) = pulled.last_mut() { *last = g; } }
        }
    }
    shop_of(p).obj_mut("poolDraws").put(&shop_id.to_string(), done + count);
    task_progress(p, 12, count, &TaskEvent::default()); // pass task "summon N times"
    career_event(p, 12, count);

    let owned: HashSet<i64> = p.ga("roles").iter().map(|r| r.gi("rolecfgid")).collect();
    let mut awards = vec![];
    for r in &pulled {
        let items = resolve_award(r.gi("award"));
        let msgs = grant(p, &items);
        for it in &items {
            let hero_id = row("Cfg_Item_Json", it.item_id).gi("para1");
            let is_up = pool.ga("upItems").iter().any(|u| int(u) == it.item_id);
            let rec = json!({ "itemid": it.item_id, "itemnum": it.num, "isUp": is_up, "drawTime": now_sec(), "isNew": hero_id != 0 && !owned.contains(&hero_id), "poolType": pool_type });
            shop_of(p).arr_mut("records").insert(0, rec);
        }
        awards.push(json!({ "awardId": r.gi("award"), "award": msgs.into_iter().next().unwrap_or(json!({})) }));
    }
    shop_of(p).arr_mut("records").truncate(200);
    // Every draw also pays the pool's gift (Fantasy Plume). It goes in response1713.backAwards, not with the pulls.
    let gift_award = if ty == 2 { pool.gi("drawsGiftAward") } else { pool.gi("singDrawGiftAward") };
    let mut gift = grant(p, &resolve_award(gift_award));
    // The closing popup shows the gift's originAward as "+N": show the summon's whole Plume gain.
    let gift_item = gift.first().map(|g| g.g("originAward").g("bagitem").gi("itemid"));
    if let Some(gid) = gift_item {
        let mut add = 0;
        for a in &awards {
            let to = a.g("award").g("convertMsg").g("toOriginAward").g("bagitem");
            if to.gi("itemid") == gid { add += to.gi("itemnum"); }
        }
        if add != 0 { if let Some(g0) = gift.get_mut(0) { g0.obj_mut("originAward").obj_mut("bagitem").inc("itemnum", add as f64); } }
    }
    let end_time = active_pools(Some(p)).into_iter().find(|x| x.row.gi("id") == shop_id).map(|x| x.end_time).unwrap_or(0);
    DrawResult { err: 0, shop_data: json!({ "shopId": shop_id, "buyCount": done + count, "endTime": end_time }), awards, cost: costs, gift }
}

// ---- general shops (SHOP page)
/// The items a Cfg_Award always gives (itemId1..6; random drops are left out).
fn resolve_fixed(award_id: i64) -> Vec<i64> {
    let r = row("Cfg_Award_Json", award_id);
    if r.is_null() { vec![] } else { (1..=6).map(|i| r.gi(&format!("itemId{i}"))).filter(|x| *x != 0).collect() }
}
fn num_list(v: &Value) -> Vec<f64> { v.as_array().map(|a| a.iter().map(num).collect()).unwrap_or_default() }

fn roll_shop(p: &Value, shop_type: i64) -> Vec<Value> {
    let mut rs: Vec<Value> = rows_shared("Cfg_Shop_Json").into_iter().filter(|r| r.gi("shopType") == shop_type && r.gf("needConNum") < 999999999.0).map(|r| (*r).clone()).collect();
    rs.sort_by(|a, b| a.gf("position").partial_cmp(&b.gf("position")).unwrap_or(std::cmp::Ordering::Equal));
    let mut taken: HashSet<i64> = HashSet::new();
    let mut slots = vec![];
    for r in rs {
        let special = !r.ga("specialAwardIds").is_empty();
        let ids: Vec<i64> = num_list(r.g(if special { "specialAwardIds" } else { "commonAwardIds" })).into_iter().map(|x| x as i64).collect();
        let weights = num_list(r.g(if special { "specialWeights" } else { "commonWeights" }));
        let prices = num_list(r.g(if special { "specialBuyNums" } else { "commonBuyNums" }));
        // entries naming an unreleased item are out
        let open: Vec<Value> = ids.iter().enumerate().filter(|(i, _)| { let f = resolve_fixed(ids[*i]); f.is_empty() || f.iter().all(|x| is_released(*x)) })
            .map(|(i, _)| json!({ "i": i, "w": weights.get(i).copied().unwrap_or(1.0) })).collect();
        if open.is_empty() { continue; }
        let mut pick = 0usize;
        let mut item = ig(0, 0);
        for _ in 0..8 {
            pick = weighted(&open, "w").map(|v| v.gi("i") as usize).unwrap_or(open[0].gi("i") as usize);
            if let Some(first) = resolve_award(ids[pick]).first() { item = *first; }
            if !is_released(item.item_id) { item = ig(0, 0); continue; }
            let owned = shop_type == 2 && p.ga("items").iter().any(|x| x.gi("itemid") == item.item_id && x.gi("itemnum") > 0);
            if r.gi("avoidDuplication") == 0 || (!taken.contains(&item.item_id) && !owned) { break; }
        }
        if item.item_id == 0 { continue; }
        taken.insert(item.item_id);
        // index = which entry of the award list was rolled: the client looks up its price itself.
        slots.push(json!({ "shopId": r.gi("id"), "index": pick, "special": special, "itemId": item.item_id, "num": item.num, "priceItem": r.gi("buyNeedItemId"),
            "price": prices.get(pick).copied().unwrap_or(0.0) as i64, "buyTimes": 0, "limit": nz(r.gi("buyTimesLimit"), 1) }));
    }
    slots
}

/// The rolled general shop of a type (rolled again when expired), as {until, slots}.
fn general_shop(p: &mut Value, shop_type: i64) -> Value {
    let key = shop_type.to_string();
    let cur = shop_of(p).g("general").g(&key).clone();
    // a shop rolled before unreleased items were left out: roll it again unless something in it was bought
    let stale = cur.ga("slots").iter().any(|x| !is_released(x.gi("itemId"))) && cur.ga("slots").iter().all(|x| x.gi("buyTimes") == 0);
    if !cur.is_object() || cur.gi("until") <= now_sec() || stale {
        let fresh = json!({ "until": if shop_type == 3 { next_monday() } else { next_midnight() }, "slots": roll_shop(p, shop_type) });
        shop_of(p).obj_mut("general").put(&key, fresh);
    }
    shop_of(p).g("general").g(&key).clone()
}
fn slot_msg(x: &Value) -> Value {
    json!({ "shopId": x.g("shopId"), "index": x.g("index"), "special": x.g("special"), "bagItem": { "itemid": x.g("itemId"), "itemnum": x.g("num") },
        "isBuy": x.gi("buyTimes") >= x.gi("limit"), "buyTimes": x.g("buyTimes") })
}

/// response1716: one page of the draw history (50 records).
pub fn history_page(p: Option<&mut Value>, card_pool_type: i64, page_index: i64) -> Value {
    let all: Vec<Value> = match p { Some(p) => shop_of(p).ga("records").iter().filter(|x| card_pool_type == 0 || x.gi("poolType") == card_pool_type).cloned().collect(), None => vec![] };
    let page = page_index.max(0) as usize;
    let recs: Vec<Value> = all.iter().skip(page * 50).take(50).map(|x| json!({ "cardItem": { "itemid": x.g("itemid"), "itemnum": x.g("itemnum") }, "isUp": x.g("isUp"), "drawTime": x.g("drawTime"), "isNew": x.g("isNew") })).collect();
    json!({ "cardPoolType": card_pool_type, "pageIndex": page, "count": all.len(), "drawCardRecords": recs })
}

fn choice_of(item_id: i64) -> i64 { let it = row("Cfg_Item_Json", item_id); if it.gi("itemType") == 24 { it.gi("para1") } else { 0 } }

fn refund_boxes(p: &mut Value, flag: &str, track_slot: bool, title: &str, body: &str) {
    if p.gb(flag) { return; }
    p.put(flag, 1);
    let shop_rows = rows("Cfg_Shop_Json");
    let mut refund: Vec<(i64, i64)> = vec![];
    let uid = p.gi("userId");
    let items: Vec<(i64, i64)> = p.ga("items").iter().map(|i| (i.gi("itemid"), i.gi("itemnum"))).collect();
    for (itemid, itemnum) in items {
        if itemnum <= 0 || choice_of(itemid) == 0 { continue; }
        let Some(r) = shop_rows.iter().find(|x| x.ga("commonAwardIds").iter().any(|a| resolve_award(int(a)).iter().any(|g| g.item_id == itemid))) else { continue };
        let price_item = r.gi("buyNeedItemId");
        let amount = itemnum * r.g("commonBuyNums").as_array().and_then(|a| a.first()).map(int).unwrap_or(0);
        match refund.iter_mut().find(|(i, _)| *i == price_item) { Some((_, n)) => *n += amount, None => refund.push((price_item, amount)) }
        if track_slot {
            let key = r.gi("shopType").to_string();
            if let Some(slots) = shop_of(p).get_mut("general").and_then(|g| g.get_mut(&key)).and_then(|g| g.get_mut("slots")).and_then(|s| s.as_array_mut()) {
                if let Some(slot) = slots.iter_mut().find(|x| x.gi("shopId") == r.gi("id")) { let nb = (slot.gi("buyTimes") - itemnum).max(0); slot.put("buyTimes", nb); }
            }
            winfo!("user {uid}: refunding {itemnum} x item {itemid} (Chosen Summon box, no card was given)");
        } else {
            winfo!("user {uid}: {itemnum} x choice box {itemid} from the pass replaced by its shop price");
        }
        if let Some(i) = p.get_mut("items").and_then(|i| i.as_array_mut()).and_then(|is| is.iter_mut().find(|i| i.gi("itemid") == itemid)) { i.put("itemnum", 0); }
    }
    let kept: Vec<Value> = p.ga("items").iter().filter(|i| i.gi("itemnum") > 0).cloned().collect();
    p.put("items", Value::Array(kept));
    if !refund.is_empty() {
        let atts: Vec<ItemGrant> = refund.into_iter().map(|(i, n)| ig(i, n)).collect();
        send_mail_default(p, title, body, &atts);
    }
}

/// Repair (once per player): a Chosen Summon purchase gave the box item instead of the picked card; refund by mail.
pub fn refund_choice_boxes(p: &mut Value) {
    refund_boxes(p, "choiceBoxRefund", true, "Chosen Summon refund",
        "Sorry! Your Chosen Summon purchase did not give you the card you picked. The price is refunded here, and the purchase no longer counts against the limit. Please pick your card again in the shop.");
}
/// One-time repair: Season Pass levels that gave the choice box itself.
pub fn refund_pass_choice_boxes(p: &mut Value) {
    refund_boxes(p, "passBoxRefund", false, "Season Pass hero choice",
        "Sorry! A Season Pass reward gave you a \"choose a hero\" box that could not be opened. It was replaced by its price: pick your hero with Chosen Summon in the shop. From now on the pass asks you to pick the hero when you claim the reward.");
}

pub fn general_shops_msg(p: &mut Value) -> Value {
    let card = general_shop(p, 1);
    let coll = general_shop(p, 2);
    let rainbow = general_shop(p, 3);
    let lim = limited_shop();
    let limited: Vec<Value> = lim.iter().map(|x| json!({ "shopId": x.row.gi("id"), "buyCount": limited_bought(p, x.row.gi("id")), "endTime": x.end_time })).collect();
   
    json!({
        "nextFreshTime": card.g("until"), "firstChargeIds": [], "cardShops": card.ga("slots").iter().map(slot_msg).collect::<Vec<_>>(),
        "collectionShops": coll.ga("slots").iter().map(slot_msg).collect::<Vec<_>>(), "collectionNextFreshTime": coll.g("until"), "discounts": discount_msgs(p),
        "rainbowShops": rainbow.ga("slots").iter().map(slot_msg).collect::<Vec<_>>(), "rainbowNextFreshTime": rainbow.g("until"),
        "limitTimeShop": limited, "limitTimeNextFreshTime": next_monday(),
    })
}

pub struct Bought { pub slot: Value, pub awards: Vec<Value>, pub item_id: i64, pub cost: Value }

pub fn buy_general(p: &mut Value, shop_id: i64, pick_id: i64) -> Option<Bought> {
    let ty = row("Cfg_Shop_Json", shop_id).gi("shopType");
    if ty == 0 { return None; }
    let shop = general_shop(p, ty);
    let slot = shop.ga("slots").iter().find(|x| x.gi("shopId") == shop_id)?.clone();
    if slot.gi("buyTimes") >= slot.gi("limit") { return None; }
    let select_id = choice_of(slot.gi("itemId"));
    let picked = if select_id != 0 { select_option(select_id, pick_id, Some(p)) } else { None };
    if select_id != 0 && picked.is_none() { return None; } // no valid pick: nothing is charged
    // Glowspar: Madust (itemType 20) at distillerMagicDustDiscount %.
    let madust = row("Cfg_Item_Json", slot.gi("itemId")).gi("itemType") == 20 && glowspar_active(p);
    let price = if madust { (nz(num(&Value::from(global_str("distillerMagicDustDiscount"))) as i64, 100) as f64 * slot.gf("price") / 100.0).ceil() as i64 } else { slot.gi("price") };
    if have(p, slot.gi("priceItem")) < price { return None; }
    let left = add_item(p, slot.gi("priceItem"), -price);
    let key = ty.to_string();
    let mut new_slot = slot.clone();
    if let Some(slots) = shop_of(p).get_mut("general").and_then(|g| g.get_mut(&key)).and_then(|g| g.get_mut("slots")).and_then(|s| s.as_array_mut()) {
        if let Some(s2) = slots.iter_mut().find(|x| x.gi("shopId") == shop_id) { s2.inc("buyTimes", 1.0); new_slot = s2.clone(); }
    }
    if ty == 1 { career_event(p, 34, 1); } // career "buy in the card shop"
    let give = match &picked { Some(pk) => ig(pk.item_id, pk.num * slot.gi("num")), None => ig(slot.gi("itemId"), slot.gi("num")) };
    let awards = grant(p, &[give]);
    Some(Bought { slot: new_slot, awards, item_id: picked.map(|x| x.item_id).unwrap_or(slot.gi("itemId")), cost: cost_msg(slot.gi("priceItem"), price, left) })
}

// ---- gift packs (Cfg_Discount)
const CHAINS: [[i64; 5]; 2] = [[411, 412, 413, 414, 415], [421, 422, 423, 424, 425]];
fn this_month() -> String { iso_now()[..7].to_string() }
fn next_month_start() -> i64 {
    use chrono::{Datelike, TimeZone, Utc};
    let d = Utc::now();
    Utc.with_ymd_and_hms(if d.month() == 12 { d.year() + 1 } else { d.year() }, if d.month() == 12 { 1 } else { d.month() + 1 }, 1, 0, 0, 0).unwrap().timestamp()
}

thread_local! { static RESTORE_MAP: RefCell<Option<Value>> = RefCell::new(None); }

fn build_pre_reset_map() -> Result<Value, String> {
    let mut map = json!({});
    let chain: HashSet<i64> = CHAINS.iter().flatten().copied().collect();
    let dir = config().data_dir.join("backups").join("2026-12-09").join("players");
    for f in std::fs::read_dir(&dir).map_err(|e| e.to_string())?.flatten() {
        let name = f.file_name().to_string_lossy().to_string();
        if !(name.ends_with(".json") && name.len() > 5 && name[..name.len() - 5].chars().all(|c| c.is_ascii_digit())) { continue; }
        let old: Value = serde_json::from_str(&std::fs::read_to_string(f.path()).map_err(|e| e.to_string())?).map_err(|e| e.to_string())?;
        if let Some(o) = old.go("discountsBought") {
            for (id, cnt) in o {
                let idn = num(&Value::from(id.as_str())) as i64;
                if chain.contains(&idn) && num(cnt) > 0.0 { map.obj_mut(&name[..name.len() - 5]).put(&idn.to_string(), 1); }
            }
        }
    }
    let ev = config().data_dir.join("events");
    for f in std::fs::read_dir(&ev).map_err(|e| e.to_string())?.flatten() {
        let name = f.file_name().to_string_lossy().to_string();
        if !(name.starts_with("2026-12-") && name.ends_with(".jsonl")) { continue; }
        for line in std::fs::read_to_string(f.path()).map_err(|e| e.to_string())?.split('\n') {
            if !line.contains("gift pack") { continue; }
            let Ok(e) = serde_json::from_str::<Value>(line) else { continue };
            let id = e.gs("reason").strip_prefix("gift pack ").map(|s| num(&Value::from(s)) as i64).unwrap_or(0);
            if e.gs("type") == "crystals" && e.gi("u") != 0 && chain.contains(&id) { map.obj_mut(&e.gi("u").to_string()).put(&id.to_string(), 1); }
        }
    }
    Ok(map)
}

/// Each player's key-pack steps as they were before the first monthly reset (2026-12-10), kept in data/keypacks-2026-12.json.
fn pre_reset_packs(user_id: i64) -> Value {
    RESTORE_MAP.with(|m| {
        let mut m = m.borrow_mut();
        if m.is_none() {
            let file = config().data_dir.join("keypacks-2026-12.json");
            let map: Value = match std::fs::read_to_string(&file).ok().and_then(|t| serde_json::from_str::<Value>(&t).ok()) {
                Some(v) => v,
                None => match build_pre_reset_map() {
                    Ok(map) => {
                        let _ = std::fs::write(&file, map.to_string());
                        winfo!("key packs: pre-reset state of {} players kept in {}", map.as_object().map(|o| o.len()).unwrap_or(0), file.display());
                        map
                    }
                    Err(e) => { wwarn!("key packs: pre-reset state not built ({e})"); json!({}) }
                },
            };
            *m = Some(map);
        }
        m.as_ref().unwrap().g(&user_id.to_string()).clone()
    })
}

/// The player's bought counts of gift packs; the key-pack chains start over every month.
pub fn discounts_bought(p: &mut Value) -> &mut Value {
    p.obj_mut("discountsBought");
    // The first version (2026-12-10) cleared every chain at once instead of from January: undone once in December 2026.
    if !p.gb("keyPacksUndo") {
        if this_month() == "2026-12" {
            let pre = pre_reset_packs(p.gi("userId"));
            let b = p.obj_mut("discountsBought");
            if let Some(m) = b.as_object_mut() { for id in CHAINS.iter().flatten() { m.shift_remove(&id.to_string()); } }
            if let Some(po) = pre.as_object() { for (k, v) in po { b.put(k, v.clone()); } }
            p.put("keyPacksMonth", "2026-12");
        }
        p.put("keyPacksUndo", 1);
    }
    if p.gs("keyPacksMonth") != this_month() {
        let b = p.obj_mut("discountsBought");
        if let Some(m) = b.as_object_mut() { for id in CHAINS.iter().flatten() { m.shift_remove(&id.to_string()); } }
        p.put("keyPacksMonth", this_month());
    }
    p.obj_mut("discountsBought")
}

fn discount_offers(p: &mut Value) -> Vec<Value> {
    let bought = discounts_bought(p).clone();
    let mut out = vec![];
    let daily = p.gs("mysteryDay") == today();
    let r1 = row("Cfg_Discount_Json", 1);
    if !r1.is_null() && !daily { out.push(r1); }
    for chain in CHAINS.iter() {
        if let Some(next) = chain.iter().find(|id| bought.gi(&id.to_string()) == 0) {
            let r = row("Cfg_Discount_Json", *next);
            if !r.is_null() { out.push(r); }
        }
    }
    out
}
fn discount_msgs(p: &mut Value) -> Vec<Value> {
    let offers = discount_offers(p);
    let bought = discounts_bought(p).clone();
    offers.iter().map(|r| json!({ "shopId": r.g("id"), "buyCount": bought.gi(&r.gt("id")), "endTime": if r.gi("id") == 1 { next_midnight() } else { next_month_start() } })).collect()
}
/// May this gift pack be bought now (offered, not sold out)?
pub fn discount_offered(p: &mut Value, id: i64) -> bool { discount_offers(p).iter().any(|r| r.gi("id") == id) }

/// Result of buying something: shopData + awards + cost.
fn buy_discount(p: &mut Value, id: i64) -> Option<Value> {
    let r = row("Cfg_Discount_Json", id);
    if r.is_null() || r.gi("buyType") == 1 || !discount_offered(p, id) { return None; }
    let price_item = if r.gi("buyType") == 2 { ITEM_CRYSTAL } else { 120600 };
    let price = r.gi("buyParam");
    if have(p, price_item) < price { return None; }
    let cost: Vec<Value> = if price != 0 { let left = add_item(p, price_item, -price); vec![cost_msg(price_item, price, left)] } else { vec![] };
    if price != 0 && price_item == ITEM_CRYSTAL { event("crystals", p.gi("userId"), json!({ "delta": -price, "reason": format!("gift pack {id}") })); }
    let count = { let b = discounts_bought(p); b.inc(&id.to_string(), 1.0); b.gi(&id.to_string()) };
    if id == 1 { p.put("mysteryDay", today()); }
    let items: Vec<ItemGrant> = r.gt("award").split(';').map(|x| num(&Value::from(x)) as i64).filter(|x| *x != 0).flat_map(resolve_award).collect();
    let awards: Vec<Value> = grant(p, &items).into_iter().map(|a| json!({ "awardId": 0, "award": a })).collect();
    Some(json!({ "shopData": { "shopId": id, "buyCount": count, "endTime": 0 }, "awards": awards, "cost": cost }))
}

// ---- limited-time appearances
fn limited_batches() -> Vec<Vec<std::rc::Rc<Value>>> {
    let rs: Vec<std::rc::Rc<Value>> = rows_shared("Cfg_Discount_Json").into_iter().filter(|r| r.gi("discountType") == 3 && r.gi("beginDate") > 0 && r.gi("beginDate") < 1900000000).collect();
    let mut by_date: Vec<(i64, Vec<std::rc::Rc<Value>>)> = vec![];
    for r in rs { let d = r.gi("beginDate"); match by_date.iter_mut().find(|(k, _)| *k == d) { Some((_, l)) => l.push(r), None => by_date.push((d, vec![r])) } }
    by_date.sort_by_key(|(d, _)| *d);
    by_date.into_iter().map(|(_, mut l)| { l.sort_by(|a, b| a.gf("position").partial_cmp(&b.gf("position")).unwrap_or(std::cmp::Ordering::Equal)); l }).collect()
}
fn limited_shop() -> Vec<Pool> {
    let batches = limited_batches();
    if batches.is_empty() { return vec![]; }
    let week = (now_sec() - ROTATION_EPOCH).div_euclid(7 * DAY);
    batches[(week as usize) % batches.len()].iter().map(|r| Pool { row: (**r).clone(), end_time: next_monday() }).collect()
}
fn limited_bought(p: &mut Value, id: i64) -> i64 { shop_of(p).g("limited").gi(&id.to_string()) }

fn buy_limited(p: &mut Value, id: i64) -> Option<Value> {
    let offer = limited_shop().into_iter().find(|x| x.row.gi("id") == id)?;
    let r = &offer.row;
    if limited_bought(p, id) >= nz(r.gi("buyLimit"), 1) { return None; }
    let price_item = 120600 + r.gi("buyType");
    let price = r.gi("buyParam");
    if have(p, price_item) < price { return None; }
    let left = add_item(p, price_item, -price);
    let count = { let l = shop_of(p).obj_mut("limited"); l.inc(&id.to_string(), 1.0); l.gi(&id.to_string()) };
    let items: Vec<ItemGrant> = r.gt("award").split(';').map(|x| num(&Value::from(x)) as i64).filter(|x| *x != 0).flat_map(resolve_award).collect();
    let awards: Vec<Value> = grant(p, &items).into_iter().map(|a| json!({ "awardId": 0, "award": a })).collect();
    Some(json!({ "shopData": { "shopId": id, "buyCount": count, "endTime": offer.end_time }, "awards": awards, "cost": [cost_msg(price_item, price, left)] }))
}

// ---- handlers
pub fn register() {
    on(1711, |s, _req, hdr| {
        let Some(mut p) = load_player(s.user_id.get()) else { return s.send_with(1711, json!({}), SendOpts::err(hdr, 1)) };
        s.reply(1711, json!({ "shop": shop_msg(&mut p) }), hdr);
    });

    // request1713 {shopId, type}: Summon single (1) or ten (2) draw.
    on(1713, |s, req, hdr| {
        let (shop_id, ty) = (req.gi("shopId"), req.gi("type"));
        let p = load_player(s.user_id.get());
        let refuse = |err: i64| {
            crate::wgame!("#{} draw {}/{} refused ({})", s.id, shop_id, ty, err);
            s.send_with(1713, json!({ "shopResult": { "shopData": { "shopId": shop_id, "buyCount": 0, "endTime": 0 }, "awards": [], "cost": [] }, "backAwards": [] }), SendOpts::err(hdr, if err != 0 { err } else { 1 }));
        };
        let Some(mut p) = p else { return refuse(1) };
        let res = draw(&mut p, shop_id, if ty == 2 { 2 } else { 1 });
        if res.err != 0 { return refuse(res.err); }
        save_player(&p);
        s.reply(1713, json!({ "shopResult": { "shopData": res.shop_data, "awards": res.awards, "cost": res.cost }, "backAwards": res.gift }), hdr);
    });

    // request1716 {cardPoolType, pageIndex}: draw history, 50 per page.
    on(1716, |s, req, hdr| {
        let mut p = load_player(s.user_id.get());
        s.reply(1716, history_page(p.as_mut(), req.gi("cardPoolType"), req.gi("pageIndex")), hdr);
    });

    // request1740 {index}: buy gold with crystals.
    on(1740, |s, req, hdr| {
        let i = req.gi("index").max(0) as usize;
        let gold = ints("buyGoldNums").get(i).copied().unwrap_or(0.0) as i64;
        let price = ints("goldPrices").get(i).copied().unwrap_or(0.0) as i64;
        let p = load_player(s.user_id.get());
        let Some(mut p) = p.filter(|p| gold != 0 && price != 0 && have(p, ITEM_CRYSTAL) >= price) else { return s.send_with(1740, json!({}), SendOpts::err(hdr, 1)) };
        let left = add_item(&mut p, ITEM_CRYSTAL, -price);
        let award = grant(&mut p, &[ig(120600, gold)]).into_iter().next();
        save_player(&p);
        s.reply(1740, json!({ "cost": cost_msg(ITEM_CRYSTAL, price, left), "award": award }), hdr);
    });

    on(1741, |s, _req, hdr| {
        let Some(mut p) = load_player(s.user_id.get()) else { return s.send_with(1741, json!({}), SendOpts::err(hdr, 1)) };
        let body = general_shops_msg(&mut p);
        save_player(&p);
        s.reply(1741, body, hdr);
    });

    // request1742 {shopId, itemId, animType}: buy a general shop slot.
    on(1742, |s, req, hdr| {
        let (shop_id, item_id, anim) = (req.gi("shopId"), req.gi("itemId"), req.gi("animType"));
        let mut p = load_player(s.user_id.get());
        let res = p.as_mut().and_then(|p| buy_general(p, shop_id, item_id));
        let (Some(p), Some(res)) = (p, res) else {
            return s.send_with(1742, json!({ "shopId": shop_id, "cards": [], "animType": anim, "itemId": item_id, "buyTimes": 0 }), SendOpts::err(hdr, 1));
        };
        save_player(&p);
        s.reply(1742, json!({ "shopId": shop_id, "cost": res.cost, "cards": res.awards.into_iter().map(|a| json!({ "awardId": 0, "award": a })).collect::<Vec<_>>(),
            "animType": anim, "itemId": res.item_id, "buyTimes": res.slot.g("buyTimes") }), hdr);
    });

    // request1715 {shopId}: buy a limited-time appearance (crystals or gold).
    on(1715, |s, req, hdr| {
        let id = req.gi("shopId");
        let mut p = load_player(s.user_id.get());
        let res = p.as_mut().and_then(|p| buy_limited(p, id));
        let (Some(p), Some(res)) = (p, res) else {
            return s.send_with(1715, json!({ "shopResult": { "shopData": { "shopId": id, "buyCount": 0, "endTime": 0 }, "awards": [], "cost": [] } }), SendOpts::err(hdr, 1));
        };
        save_player(&p);
        s.reply(1715, json!({ "shopResult": res }), hdr);
    });
    // request1712 {shopId}: gift pack for crystals / gold / free (former money packs go through pay.rs).
    on(1712, |s, req, hdr| {
        let id = req.gi("shopId");
        let mut p = load_player(s.user_id.get());
        let res = p.as_mut().and_then(|p| buy_discount(p, id));
        let (Some(mut p), Some(res)) = (p, res) else {
            return s.send_with(1712, json!({ "shopResult": { "shopData": { "shopId": id, "buyCount": 0, "endTime": 0 }, "awards": [], "cost": [] } }), SendOpts::err(hdr, 1));
        };
        save_player(&p);
        s.reply(1712, json!({ "shopResult": res }), hdr);
        // a bought gift pack unlocks the next step of its chain: refresh the offers
        if row("Cfg_Discount_Json", id).gi("discountType") == 2 {
            s.send(1711, json!({ "shop": shop_msg(&mut p) }));
            s.send(1741, general_shops_msg(&mut p));
        }
    });
}
