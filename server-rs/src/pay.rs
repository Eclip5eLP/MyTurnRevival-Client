//! Crystal payments. The revival client posts the original Feiyu order to /usercenter/pay and the server charges crystals:
//!   price = ceil(USD price * economy.json crystalsPerUsd)   (Cfg_Recharge.currencyNum is in US cents)
//! The product is delivered and announced with a response1714 push. Trust: the order must come from the IP of the player's
//! current game connection. Crystal packs (module 0/1) are not sold; the Gold Pass (recharge 10) is owned by everyone.
use crate::active::current_season;
use crate::admin::event;
use crate::awards::{grant, resolve_award, ItemGrant};
use crate::cfg::{row, rows};
use crate::economy::{economy, ITEM_CRYSTAL};
use crate::game::session_of;
use crate::jx::*;
use crate::players::{add_item, load_player, save_player};
use crate::shop::{discount_offered, discounts_bought, general_shops_msg, shop_msg};
use crate::util::*;
use crate::wgame;
use serde_json::{json, Value};
use std::cell::RefCell;
use std::collections::HashSet;

thread_local! { static USED_ORDERS: RefCell<HashSet<String>> = RefCell::new(HashSet::new()); }

pub fn crystal_price(recharge_id: i64) -> i64 {
    let r = row("Cfg_Recharge_Json", recharge_id);
    // Products patched to currency CRY carry their crystal price (x100) directly.
    if r.gs("currency") == "CRY" { return (num(r.g("currencyNum")) / 100.0).ceil() as i64; }
    let usd = num(r.g("currencyNum")) / 100.0;
    let per = { let c = num(economy().g("crystalsPerUsd")); if c != 0.0 { c } else { 15.0 } };
    (usd * per).ceil() as i64
}

enum Mark { None, SpPass(i64), Discount(i64) }

/// What a recharge product gives. `shop_id` = the Cfg_Discount id the client bought it from (gift packs), when known.
fn product_items(p: &mut Value, recharge_id: i64, shop_id: i64) -> Result<(Vec<ItemGrant>, Mark), String> {
    let r = row("Cfg_Recharge_Json", recharge_id);
    if r.is_null() { return Err("unknown product".into()); }
    let module = r.gi("module");
    if module == 0 || module == 1 { return Err("crystal packs are not sold".into()); }
    if recharge_id == 10 { return Err("everyone owns the Gold Pass".into()); }
    if recharge_id == 11 {
        // Premium pass bundle: the season's spBattlePassReward, once per season.
        let season = current_season();
        if p.ga("spPass").iter().any(|x| int(x) == season) { return Err("already bought this season".into()); }
        let award = row("Cfg_ActiveSeason_Json", season).gi("spBattlePassReward");
        return Ok((resolve_award(award), Mark::SpPass(season)));
    }
    // Gift packs: the Cfg_Discount row the client bought it from (shopId), if it is on offer.
    let d = row("Cfg_Discount_Json", shop_id);
    if d.is_null() || d.gi("buyType") != 1 || d.gi("buyParam") != recharge_id { return Err("no gift pack behind this order".into()); }
    if !discount_offered(p, shop_id) { return Err("not on offer (sold out or locked)".into()); }
    let items = d.gt("award").split(';').map(|a| num(&Value::from(a)) as i64).filter(|a| *a != 0).flat_map(resolve_award).collect();
    Ok((items, Mark::Discount(shop_id)))
}

pub fn pay_with_crystals(order: &Value, ip: &str) -> Value {
    let user_id = order.gi("roleId");
    let s = session_of(user_id);
    wgame!("pay order from {ip}: {order}");
    let Some(s) = s.filter(|s| s.ip == ip) else { return json!({ "code": 1, "msg": "no game session for this player from this address" }) };
    // The HTTP call carries no secret, so it must look like the player's own purchase: the session opened a shop screen in the last
    // 10 minutes, and the order id (userId_rechargeId_clientMs) is fresh and new.
    if s.last_shop_at.get() == 0 || now_ms() - s.last_shop_at.get() > 10 * 60_000 { return json!({ "code": 1, "msg": "no shop open in this session" }); }
    let oid = order.gt("orderId");
    let parts: Vec<&str> = oid.split('_').collect();
    let o_user = num(&Value::from(parts.first().copied().unwrap_or(""))) as i64;
    let o_ms = num(&Value::from(parts.get(2).copied().unwrap_or("")));
    let used = USED_ORDERS.with(|u| u.borrow().contains(&oid));
    if o_user != user_id || o_ms.is_nan() || (now_ms() as f64 - o_ms).abs() > 5.0 * 60_000.0 || used { return json!({ "code": 1, "msg": "stale or repeated order" }); }
    USED_ORDERS.with(|u| { let mut u = u.borrow_mut(); u.insert(oid.clone()); if u.len() > 50_000 { u.clear(); } });
    // extra = "productId;amountExchange;currency;rechargeId;serverId;userId;shopId"
    let extra_s = order.gt("extra");
    let extra: Vec<&str> = extra_s.split(';').collect();
    let product_id = order.g("productId").clone();
    let sells = |id: i64| text(row("Cfg_Recharge_Json", id).g("productIdentity")) == text(&product_id) && !product_id.is_null();
    let from_extra = num(&Value::from(extra.get(3).copied().unwrap_or(""))) as i64;
    let recharge_id = if from_extra != 0 && sells(from_extra) { from_extra }
        else { rows("Cfg_Recharge_Json").iter().find(|r| text(r.g("productIdentity")) == text(&product_id)).map(|r| r.gi("id")).unwrap_or(0) };
    let shop_id = num(&Value::from(extra.get(6).copied().unwrap_or(""))) as i64;
    let Some(mut p) = load_player(user_id) else { return json!({ "code": 1 }) };
    let what = product_items(&mut p, recharge_id, shop_id);
    let price = crystal_price(recharge_id);
    let have = p.ga("items").iter().find(|i| i.gi("itemid") == ITEM_CRYSTAL).map(|i| i.gi("itemnum")).unwrap_or(0);
    let (items, mark) = match what {
        Ok(x) if have >= price => x,
        other => {
            let why = match other { Err(e) => e, _ => format!("needs {price} crystals, has {have}") };
            wgame!("pay {user_id} recharge {recharge_id}: refused ({why})");
            return json!({ "code": 1, "msg": why });
        }
    };
    let left = add_item(&mut p, ITEM_CRYSTAL, -price);
    match mark {
        Mark::SpPass(season) => p.arr_mut("spPass").push(json!(season)),
        Mark::Discount(id) => { let b = discounts_bought(&mut p); let k = id.to_string(); let n = b.gi(&k) + 1; b.put(&k, n); }
        Mark::None => {}
    }
    let awards = grant(&mut p, &items);
    event("crystals", user_id, json!({ "delta": -price, "reason": format!("recharge {recharge_id}") }));
    save_player(&p);
    wgame!("pay {user_id} recharge {recharge_id} (shop {shop_id}): {price} crystals -> {}", items.iter().map(|i| format!("{}x{}", i.item_id, i.num)).collect::<Vec<_>>().join(" "));
    // Client side of a purchase (absolute totals, so repeats are harmless).
    s.send(1604, json!({ "awards": [{ "originAward": { "bagitem": { "itemid": ITEM_CRYSTAL, "itemnum": price, "flashCard": 0 } },
        "realAward": { "bagitem": { "itemid": ITEM_CRYSTAL, "itemnum": left, "flashCard": 0 } } }], "isAlert": 1 }));
    s.send(1714, json!({ "rechargeId": recharge_id, "awards": awards }));
    s.send(1604, json!({ "awards": awards, "isAlert": 0 }));
    s.send(1711, json!({ "shop": shop_msg(&mut p) }));
    s.send(1741, general_shops_msg(&mut p));
    json!({ "code": 0, "price": price })
}
