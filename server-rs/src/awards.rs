//! Award system: Cfg_Award / Cfg_Drop / Cfg_SelectAward -> items, granted to a player and reported as Protocol.CAwardMsg.
use crate::cfg::{global_str, row, rows, rows_shared};
use crate::glowspar::{grant_glowspar, GLOWSPAR_ITEM};
use crate::jx::*;
use crate::players::{add_item, equips_of, roles_of};
use crate::portraits::missing_portraits;
use crate::util::now_sec;
use crate::winfo;
use rand::Rng;
use serde_json::{json, Value};

#[derive(Clone, Copy, Debug, PartialEq)]
pub struct ItemGrant { pub item_id: i64, pub num: i64 }
pub fn ig(item_id: i64, num: i64) -> ItemGrant { ItemGrant { item_id, num } }
impl ItemGrant {
    pub fn from_value(v: &Value) -> ItemGrant { ItemGrant { item_id: v.gi("itemId"), num: v.gi("num") } }
    pub fn to_value(&self) -> Value { json!({ "itemId": self.item_id, "num": self.num }) }
}

fn weighted<'a>(rows: &'a [Value], key: &str) -> Option<&'a Value> {
    let total: f64 = rows.iter().map(|r| r.gf(key)).sum();
    let mut x = rand::thread_rng().gen::<f64>() * total;
    for r in rows {
        x -= r.gf(key);
        if x < 0.0 { return Some(r); }
    }
    rows.last()
}

/// Items dated in the future (Cfg_Item.beginDate) were never released: random drops skip them. Fixed awards still give what they name.
pub fn is_released(item_id: i64) -> bool { row("Cfg_Item_Json", item_id).gi("beginDate") <= now_sec() }

/// Items of a Cfg_Award id (drops rolled).
pub fn resolve_award(award_id: i64) -> Vec<ItemGrant> {
    let r = row("Cfg_Award_Json", award_id);
    if r.is_null() { return vec![]; }
    let mut out = vec![];
    for i in 1..=6 {
        let id = r.gi(&format!("itemId{i}"));
        if id != 0 { let n = r.gi(&format!("itemNum{i}")); out.push(ig(id, if n != 0 { n } else { 1 })); }
    }
    // The drop slots are alternatives: one roll, walked through their rates (out of 10000).
    let roll = rand::thread_rng().gen::<f64>() * 10000.0;
    let mut up_to = 0.0;
    for i in 1..=3 {
        let drop = r.gi(&format!("dropId{i}"));
        if drop == 0 { continue; }
        let from = up_to;
        up_to += r.gf(&format!("dropRate{i}"));
        if roll < from || roll >= up_to { continue; }
        let all: Vec<Value> = rows_shared("Cfg_Drop_Json").into_iter().filter(|d| d.gi("dropId") == drop).map(|d| (*d).clone()).collect();
        let released: Vec<Value> = all.iter().filter(|d| is_released(d.gi("itemId"))).cloned().collect();
        let pool = if !released.is_empty() { &released } else { &all };
        if let Some(pick) = weighted(pool, "dropWeight") {
            let n = pick.gi("itemNum");
            out.push(ig(pick.gi("itemId"), if n != 0 { n } else { 1 }));
        }
    }
    out
}

/// One option of a choice box (Cfg_SelectAward selectId). The client sends the option's ROW id, not its item id; both are accepted.
/// An option with needOwnItem needs that item, when the player record is given.
pub fn select_option(select_id: i64, pick: i64, p: Option<&Value>) -> Option<ItemGrant> {
    let rs: Vec<Value> = rows_shared("Cfg_SelectAward_Json").into_iter().filter(|x| x.gi("selectId") == select_id).map(|x| (*x).clone()).collect();
    let r = rs.iter().find(|x| x.gi("id") == pick).or_else(|| rs.iter().find(|x| x.gi("itemId") == pick))?;
    let need = r.gi("needOwnItem");
    if need != 0 { if let Some(p) = p { if !owns_item(p, need) { return None; } } }
    let n = r.gi("itemNum");
    Some(ig(r.gi("itemId"), if n != 0 { n } else { 1 }))
}

/// Madust (itemType 20) and choice boxes (24) turn into the picked option; returns the items and the Madust item id, None when the
/// pick is not a valid option. Without a pick the items are returned as they are.
pub fn shape_dust(p: &Value, items: &[ItemGrant], pick: i64) -> Option<(Vec<ItemGrant>, i64)> {
    if pick == 0 { return Some((items.to_vec(), 0)); }
    let mut dust = 0;
    let mut out = vec![];
    for g in items {
        let it = row("Cfg_Item_Json", g.item_id);
        let choice = choice_select_id(g.item_id);
        if choice != 0 {
            let opt = select_option(choice, pick, Some(p))?;
            out.push(ig(opt.item_id, opt.num * g.num));
            continue;
        }
        if it.gi("itemType") != 20 { out.push(*g); continue; }
        let opt = select_option(it.gi("para1"), pick, Some(p))?;
        if !owns_item(p, opt.item_id) { return None; }
        let per = { let v = num(&Value::from(global_str("dustNumOfGoldCard"))); if v != 0.0 { v } else { 6.0 } };
        out.push(ig(opt.item_id, ((opt.num * g.num) as f64 / per).floor().max(1.0) as i64));
        dust = g.item_id;
    }
    Some((out, dust))
}

/// Choice boxes (itemType 24): para1 is their Cfg_SelectAward selectId.
pub fn choice_select_id(item_id: i64) -> i64 {
    let it = row("Cfg_Item_Json", item_id);
    if it.gi("itemType") == 24 { it.gi("para1") } else { 0 }
}
/// Items that can't be used from the bag and must be turned into a pick when given: choice boxes (24) and Madust (20).
pub fn must_pick(g: &ItemGrant) -> bool { matches!(row("Cfg_Item_Json", g.item_id).gi("itemType"), 20 | 24) }

/// Whether the player has an item: a hero / gear card item as the hero or gear itself, anything else in the bag.
fn owns_item(p: &Value, item_id: i64) -> bool {
    let it = row("Cfg_Item_Json", item_id);
    let (ty, para) = (it.gi("itemType"), it.gi("para1"));
    if ty == 3 { return p.ga("roles").iter().any(|r| r.gi("rolecfgid") == para); }
    if ty == 5 { return p.ga("equips").iter().any(|e| e.gi("equipId") == para); }
    p.ga("items").iter().any(|i| i.gi("itemid") == item_id && i.gi("itemnum") > 0)
}

const OVERFLOW_TYPES: [i64; 8] = [6, 8, 10, 14, 15, 16, 17, 18];
const ITEM_PLUME: i64 = 120607;
fn gear_plumes(equip_id: i64) -> i64 {
    let s = global_str("drawOwnedEquipAward");
    let idx = row("Cfg_Equip_Json", equip_id).gi("rare") - 1;
    let award = if idx < 0 { 0 } else { s.split(';').nth(idx as usize).map(|x| num(&Value::from(x)) as i64).unwrap_or(0) };
    row("Cfg_Award_Json", award).gi("itemNum1")
}

/// One-time (login): the spare gear copies collected before they were converted; returns the Plumes to pay by mail.
pub fn convert_spare_gear(p: &mut Value) -> i64 {
    if p.gb("spareGearPaid") { return 0; }
    p.put("spareGearPaid", 1);
    let mut plumes = 0;
    let uid = p.gi("userId");
    if let Some(items) = p.get_mut("items").and_then(|i| i.as_array_mut()) {
        for i in items.iter_mut() {
            let it = row("Cfg_Item_Json", i.gi("itemid"));
            if it.gi("itemType") != 5 || i.gi("itemnum") <= 1 { continue; }
            plumes += (i.gi("itemnum") - 1) * gear_plumes(it.gi("para1"));
            i.put("itemnum", 1);
        }
    }
    if plumes != 0 { winfo!("user {uid}: spare gear copies paid as {plumes} Fantasy Plumes"); }
    plumes
}

/// Skins in the bag whose hero the player owns become the hero's skins. Returns how many it added.
pub fn attach_bag_skins(p: &mut Value) -> i64 {
    let mut added = 0;
    let uid = p.gi("userId");
    let skins: Vec<i64> = p.ga("items").iter().filter(|i| i.gi("itemnum") > 0 && row("Cfg_Item_Json", i.gi("itemid")).gi("itemType") == 8)
        .map(|i| row("Cfg_Item_Json", i.gi("itemid")).gi("para1")).collect();
    for skin in skins {
        let hero = row("Cfg_HeroSkin_Json", skin).gi("heroId");
        if let Some(role) = p.get_mut("roles").and_then(|r| r.as_array_mut()).and_then(|rs| rs.iter_mut().find(|r| r.gi("rolecfgid") == hero)) {
            if skin != 0 && !role.ga("skins").iter().any(|s| int(s) == skin) { role.arr_mut("skins").push(Value::from(skin)); added += 1; }
        }
    }
    if added != 0 { winfo!("user {uid}: {added} skin(s) from the bag added to their heroes"); }
    added
}

/// The frame (flash card) on a bag item: a battle item's frame is kept by its bag item id.
pub fn frame_of(p: &Value, itemid: i64) -> i64 { p.g("flashCards").gi(&itemid.to_string()) }

fn bag(itemid: i64, itemnum: i64, flash: i64) -> Value { json!({ "bagitem": { "itemid": itemid, "itemnum": itemnum, "flashCard": flash } }) }

/// Give items to a player (caller saves). Returns CAwardMsg list. keepGear: gear copies stay copies (card trades).
pub fn grant(p: &mut Value, items: &[ItemGrant]) -> Vec<Value> { grant_with(p, items, 0, false) }
pub fn grant_keep_gear(p: &mut Value, items: &[ItemGrant]) -> Vec<Value> { grant_with(p, items, 0, true) }

pub fn grant_with(p: &mut Value, items: &[ItemGrant], depth: i32, keep_gear: bool) -> Vec<Value> {
    let mut msgs: Vec<Value> = vec![];
    let uid = p.gi("userId");
    for &ItemGrant { item_id, num: count } in items {
        let it = row("Cfg_Item_Json", item_id);
        let ty = it.gi("itemType");
        let para = it.gi("para1");
        if ty == 23 && para != 0 && depth < 3 {
            for _ in 0..count { let a = resolve_award(para); msgs.extend(grant_with(p, &a, depth + 1, keep_gear)); }
            continue;
        }
        if ty == 3 && para != 0 && !p.ga("roles").iter().any(|r| r.gi("rolecfgid") == para) && !row("Cfg_Hero_Json", para).is_null() {
            let hero = row("Cfg_Hero_Json", para);
            let lv = { let l = hero.gi("initLevel"); if l != 0 { l } else { 1 } };
            p.arr_mut("roles").push(json!({ "roleuid": format!("{uid}_{para}"), "rolecfgid": para, "rolelv": lv, "skin": para * 10, "skins": [para * 10] }));
            attach_bag_skins(p);
        }
        if ty == 5 && para != 0 && !p.ga("equips").iter().any(|e| e.gi("equipId") == para) && !row("Cfg_Equip_Json", para).is_null() {
            let lv = { let l = row("Cfg_Equip_Json", para).gi("initLevel"); if l != 0 { l } else { 1 } };
            p.arr_mut("equips").push(json!({ "equipId": para, "equipLv": lv }));
        }
        // A cosmetic already owned turns into overflowChangeItem x overflowChangeItemNum per copy; owned gear turns into Plumes.
        let limit = { let l = it.gi("overflowLimit"); if l != 0 { l } else { 1 } };
        let plumes = if ty == 5 && !keep_gear { gear_plumes(para) } else { 0 };
        if plumes != 0 || (OVERFLOW_TYPES.contains(&ty) && it.gi("overflowChangeItem") != 0) {
            let hero_id = if ty == 8 { row("Cfg_HeroSkin_Json", para).gi("heroId") } else { 0 };
            let role = if ty == 8 { p.ga("roles").iter().find(|r| r.gi("rolecfgid") == hero_id).cloned() } else { None };
            let owned = if ty == 8 {
                if role.as_ref().map(|r| r.ga("skins").iter().any(|s| int(s) == para)).unwrap_or(false) { 1 } else { 0 }
            } else { p.ga("items").iter().find(|i| i.gi("itemid") == item_id).map(|i| i.gi("itemnum")).unwrap_or(0) };
            let keep = if ty == 8 && role.is_none() { count } else { 0.max(count.min(limit - owned)) };
            let extra = count - keep;
            if extra > 0 {
                if keep > 0 { msgs.extend(grant_with(p, &[ig(item_id, keep)], depth + 1, keep_gear)); }
                let to = if plumes != 0 { ITEM_PLUME } else { it.gi("overflowChangeItem") };
                let per = if plumes != 0 { plumes as f64 } else { it.gf("overflowChangeItemNum") };
                let gain = (extra as f64 * per).floor() as i64;
                let total = add_item(p, to, gain);
                let have = p.ga("items").iter().find(|i| i.gi("itemid") == item_id).map(|i| i.gi("itemnum")).unwrap_or(if ty == 8 { 1 } else { 0 });
                let kept = bag(item_id, have, frame_of(p, item_id));
                msgs.push(json!({ "originAward": bag(item_id, extra, 0), "realAward": kept.clone(),
                    "convertMsg": { "originAward": bag(item_id, extra, 0), "realAward": kept, "toOriginAward": bag(to, gain, 0), "toRealAward": bag(to, total, 0) } }));
                continue;
            }
        }
        if ty == 8 && para != 0 {
            let hero_id = row("Cfg_HeroSkin_Json", para).gi("heroId");
            if let Some(role) = p.get_mut("roles").and_then(|r| r.as_array_mut()).and_then(|rs| rs.iter_mut().find(|r| r.gi("rolecfgid") == hero_id)) {
                if !role.ga("skins").iter().any(|s| int(s) == para) { role.arr_mut("skins").push(Value::from(para)); }
            }
        }
        if item_id == GLOWSPAR_ITEM {
            for _ in 0..count { grant_glowspar(p); }
            msgs.push(json!({ "originAward": bag(item_id, count, 0), "realAward": bag(item_id, 0, 0) }));
            continue;
        }
        if (ty == 20 || ty == 24) && depth == 0 { crate::wwarn!("user {uid}: {count} x {item_id} (itemType {ty}) given without a pick"); }
        let total = add_item(p, item_id, count);
        // a new hero or skin brings its portrait
        if ty == 3 || ty == 8 { for it2 in missing_portraits(p) { add_item(p, it2, 1); } }
        let hero_id = if ty == 3 { para } else if ty == 8 { row("Cfg_HeroSkin_Json", para).gi("heroId") } else { 0 };
        let role = if hero_id != 0 { roles_of(p).into_iter().find(|r| r.gi("rolecfgid") == hero_id) } else { None };
        let equip = if ty == 5 { equips_of(p).into_iter().find(|e| e.gi("equipId") == para) } else { None };
        let mut real = bag(item_id, total, frame_of(p, item_id));
        if let Some(r) = role { real.put("role", r); }
        if let Some(e) = equip { real.put("equip", e); }
        msgs.push(json!({ "originAward": bag(item_id, count, 0), "realAward": real }));
    }
    msgs
}

/// Protocol.ItemRecord list for showing what an award contains.
pub fn item_records(items: &[ItemGrant], awardid: i64) -> Vec<Value> {
    items.iter().enumerate().map(|(index, g)| json!({ "index": index, "itemId": g.item_id, "itemNum": g.num, "receive": 0, "awardid": awardid, "awardSelectId": 0 })).collect()
}
