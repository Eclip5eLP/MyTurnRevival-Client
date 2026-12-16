//! Profile and cosmetics settings (PlayerController / CollectingController): 1606 signature, 1607 avatar, 1613 my collects,
//! 1614 favorite hero, 1619 like, 1611 buy a collectible, 1612 flash card.
use crate::awards::{grant, ig};
use crate::cfg::{global_ints, row, rows};
use crate::game::{on, SendOpts};
use crate::jx::*;
use crate::players::{add_item, load_player, save_player};
use crate::pstats::pstats_of;
use crate::tasks::{task_progress, TaskEvent};
use serde_json::{json, Value};

const SIGN_MAX: usize = 60;
const EMOJI_MAX: usize = 16;
fn owned(p: &Value, id: i64) -> bool { global_ints("defaultEmoji").contains(&id) || p.ga("items").iter().any(|i| i.gi("itemid") == id && i.gi("itemnum") > 0) }
fn type_of(id: i64) -> i64 { row("Cfg_Item_Json", id).gi("itemType") }
fn have(p: &Value, id: i64) -> i64 { p.ga("items").iter().find(|i| i.gi("itemid") == id).map(|i| i.gi("itemnum")).unwrap_or(0) }

/// request1611 itype = CollectingType + 1 -> the table that prices it.
fn buy_table(itype: i64) -> Option<&'static str> {
    Some(match itype { 1 => "Cfg_CardBack_Json", 2 => "Cfg_Emotion_Json", 3 => "Cfg_Monument_Json", 4 => "Cfg_FlashCard_Json", 5 => "Cfg_HeroSkin_Json", 6 => "Cfg_Portrait_Json", 7 => "Cfg_PortraitFrame_Json", _ => return None })
}

pub enum Buy { Err(i64), Ok { cost: Value, award: Value } }

/// Buy a collectible: consume 1 pays resourceType x consume, 2 pays resourceType2 x consume2.
pub fn buy_collectible(p: &mut Value, item_id: i64, consume: i64, itype: i64) -> Buy {
    let Some(t) = buy_table(itype) else { return Buy::Err(1) };
    if item_id == 0 { return Buy::Err(1); }
    let key = if itype == 5 { "itemId" } else { "activeItem" };
    let r = rows(t).into_iter().find(|r| r.gi(key) == item_id);
    // Skins are only sold in the shop.
    if itype == 5 { return Buy::Err(1); }
    let Some(r) = r else { return Buy::Err(1) };
    if r.gi("defaultPossess") == 1 { return Buy::Err(1); }
    if r.gf("beginPurchase") > crate::util::now_ms() as f64 / 1000.0 { return Buy::Err(1); }
    let (res, price) = if consume == 2 { (r.gi("resourceType2"), r.gi("consume2")) } else { (r.gi("resourceType"), r.gi("consume")) };
    if res == 0 || price <= 0 { return Buy::Err(1); }
    if have(p, item_id) > 0 { return Buy::Err(1); }
    if have(p, res) < price { return Buy::Err(2); }
    let left = add_item(p, res, -price);
    let award = grant(p, &[ig(item_id, 1)]).into_iter().next().unwrap_or(Value::Null);
    Buy::Ok { cost: json!({ "originAward": { "bagitem": { "itemid": res, "itemnum": price, "flashCard": 0 } }, "realAward": { "bagitem": { "itemid": res, "itemnum": left, "flashCard": 0 } } }), award }
}

/// Put flash card `itemid` (0 = the base frame) on card `target` of kind itype (1 hero, 2 gear, 3 battle item).
pub fn use_flash_card(p: &mut Value, target: i64, itemid: i64, itype: i64) -> bool {
    let has_role = itype == 1 && p.ga("roles").iter().any(|r| r.gi("rolecfgid") == target);
    // Merry's Clay is gear (equip 109801, bag item 120471 of type 5), but its frames say cardType 3 (battle item): a frame like that goes
    // on the gear, which is where the client reads gear frames at login (Protocol.Equip.flashCard).
    let gear: Option<i64> = match itype {
        2 => p.ga("equips").iter().find(|e| e.gi("equipId") == target).map(|e| e.gi("equipId")),
        3 => { let para = row("Cfg_Item_Json", target).gi("para1"); p.ga("equips").iter().find(|e| e.gi("equipId") == target || e.gi("equipId") == para).map(|e| e.gi("equipId")) }
        _ => None,
    };
    // A battle item is a bag item (Anger Spirit 120505) whose Cfg_Item para1 is its card (109945); the bag list shows its frame by the bag
    // item id. The target may be either. Cfg_FlashCard names the bag item for those (100 of the 104 item frames).
    let bag = if itype == 3 && gear.is_none() {
        if have(p, target) > 0 { target } else { p.ga("items").iter().find(|i| i.gi("itemnum") > 0 && row("Cfg_Item_Json", i.gi("itemid")).gi("para1") == target).map(|i| i.gi("itemid")).unwrap_or(0) }
    } else { 0 };
    let card = match gear { Some(g) => g, None => if bag != 0 && bag == target { let c = row("Cfg_Item_Json", bag).gi("para1"); if c != 0 { c } else { target } } else { target } };
    let missing = match itype { 1 => !has_role, 2 => gear.is_none(), 3 => gear.is_none() && bag == 0, _ => true };
    if missing { return false; }
    if itemid != 0 {
        let fc = row("Cfg_FlashCard_Json", row("Cfg_Item_Json", itemid).gi("para1"));
        if type_of(itemid) != 16 || have(p, itemid) <= 0 || fc.is_null() || (fc.gi("cardId") != card && fc.gi("cardId") != if bag != 0 { bag } else { card }) || fc.gi("cardType") != itype { return false; }
    }
    if has_role {
        if let Some(r) = p.get_mut("roles").and_then(|r| r.as_array_mut()).and_then(|rs| rs.iter_mut().find(|r| r.gi("rolecfgid") == target)) { r.put("flashCard", itemid); }
    } else if let Some(g) = gear {
        if let Some(e) = p.get_mut("equips").and_then(|r| r.as_array_mut()).and_then(|es| es.iter_mut().find(|e| e.gi("equipId") == g)) { e.put("flashCard", itemid); }
        // the old place: a gear frame kept in flashCards under the gear's bag item
        let stale: Vec<String> = p.go("flashCards").map(|m| m.keys().filter(|k| row("Cfg_Item_Json", k.parse().unwrap_or(0)).gi("para1") == g).cloned().collect()).unwrap_or_default();
        if let Some(m) = p.get_mut("flashCards").and_then(|m| m.as_object_mut()) { for k in stale { m.shift_remove(&k); } }
    } else {
        p.obj_mut("flashCards").put(&bag.to_string(), itemid);
    }
    true
}

pub fn my_collects_of(p: &Value) -> Vec<Value> { p.ga("myCollects").to_vec() }

pub fn register() {
    on(1606, |s, req, hdr| {
        let Some(mut p) = load_player(s.user_id.get()) else { return s.send_with(1606, json!({}), SendOpts::err(hdr, 1)) };
        let raw: String = req.gt("sign").chars().map(|c| if (c as u32) < 0x20 || c as u32 == 0x7f { ' ' } else { c }).collect();
        let sign: String = raw.trim().chars().take(SIGN_MAX).collect();
        p.put("signature", sign.clone());
        save_player(&p);
        s.reply(1606, json!({ "sign": sign }), hdr);
    });

    on(1607, |s, req, hdr| {
        let p = load_player(s.user_id.get());
        let avatar_id = req.gt("avatarID");
        let parts: Vec<f64> = avatar_id.split('_').map(|x| num(&Value::from(x))).collect();
        let ok = p.as_ref().map(|p| parts.len() == 2 && parts.iter().all(|id| id.fract() == 0.0 && (*id == 0.0 || owned(p, *id as i64)))).unwrap_or(false);
        if !ok { return s.send_with(1607, json!({ "avatarID": p.as_ref().map(|p| p.gt("avatar")).unwrap_or_default() }), SendOpts::err(hdr, 1)); }
        let mut p = p.unwrap();
        p.put("avatar", avatar_id.clone());
        save_player(&p);
        s.reply(1607, json!({ "avatarID": avatar_id }), hdr);
    });

    on(1613, |s, req, hdr| {
        let p = load_player(s.user_id.get());
        let mut ids: Vec<i64> = vec![];
        for x in req.ga("myCollects") { let i = int(x); if i != 0 && !ids.contains(&i) { ids.push(i); } }
        let count = |t: i64| ids.iter().filter(|id| type_of(**id) == t).count();
        if let Some(p) = &p { if ids.is_empty() { return s.reply(1613, json!({ "myCollects": my_collects_of(p) }), hdr); } }
        let ok = p.as_ref().map(|p| ids.iter().all(|id| [10, 14, 15].contains(&type_of(*id)) && owned(p, *id)) && count(14) <= 1 && count(15) <= 1 && count(10) <= EMOJI_MAX).unwrap_or(false);
        if !ok { return s.send_with(1613, json!({ "myCollects": p.as_ref().map(my_collects_of).unwrap_or_default() }), SendOpts::err(hdr, 1)); }
        let mut p = p.unwrap();
        p.put("myCollects", ids.clone());
        save_player(&p);
        s.reply(1613, json!({ "myCollects": ids }), hdr);
    });

    on(1614, |s, req, hdr| {
        let p = load_player(s.user_id.get());
        let card_id = req.gi("cardId");
        let Some(mut p) = p.filter(|p| card_id == 0 || p.ga("roles").iter().any(|r| r.gi("rolecfgid") == card_id)) else {
            return s.send_with(1614, json!({ "cardId": 0 }), SendOpts::err(hdr, 1));
        };
        p.put("favouriteCardId", card_id);
        save_player(&p);
        s.reply(1614, json!({ "cardId": card_id }), hdr);
    });

    on(1619, |s, req, hdr| {
        let id = req.gi("likeId");
        let me_id = s.user_id.get();
        let t = load_player(id);
        let Some(mut t) = t.filter(|_| id != me_id) else {
            let likes = load_player(id).map(|t| t.gi("likes")).unwrap_or(0);
            return s.send_with(1619, json!({ "likeId": id, "likeNum": likes }), SendOpts::err(hdr, 1));
        };
        let today = crate::util::today();
        if t.g("likedBy").gt(&me_id.to_string()) != today {
            t.obj_mut("likedBy").put(&me_id.to_string(), today);
            t.inc("likes", 1.0);
            save_player(&t);
            if let Some(mut me) = load_player(me_id) {
                task_progress(&mut me, 37, 1, &TaskEvent::default());
                task_progress(&mut me, 24, 1, &TaskEvent::default()); // like your opponent / give N likes
                pstats_of(&mut me).inc("likesGiven", 1.0);
                save_player(&me);
            }
        }
        s.reply(1619, json!({ "likeId": id, "likeNum": t.gi("likes") }), hdr);
    });

    on(1611, |s, req, hdr| {
        let p = load_player(s.user_id.get());
        let item_id = req.gi("itemId");
        let itype = req.gi("itype");
        let consume = { let c = req.gi("consume"); if c != 0 { c } else { 1 } };
        let Some(mut p) = p else { return s.send_with(1611, json!({}), SendOpts::err(hdr, 1)) };
        match buy_collectible(&mut p, item_id, consume, itype) {
            Buy::Err(e) => s.send_with(1611, json!({}), SendOpts::err(hdr, e)),
            Buy::Ok { cost, award } => { save_player(&p); s.reply(1611, json!({ "itemId": item_id, "itype": itype, "cost": cost, "award": award }), hdr); }
        }
    });

    on(1612, |s, req, hdr| {
        let p = load_player(s.user_id.get());
        let (target, itemid, itype) = (req.gi("target"), req.gi("itemid"), req.gi("itype"));
        let Some(mut p) = p else { return s.send_with(1612, json!({}), SendOpts::err(hdr, 1)) };
        if !use_flash_card(&mut p, target, itemid, itype) { return s.send_with(1612, json!({}), SendOpts::err(hdr, 1)); }
        save_player(&p);
        s.reply(1612, json!({ "target": target, "itemid": itemid, "itype": itype }), hdr);
    });
}
