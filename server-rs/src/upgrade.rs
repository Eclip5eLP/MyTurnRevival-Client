//! M4 hero / gear level-up (request1301 {roleuid}, request1303 {equipId}), skin wear (1304), overflow convert (1305).
use crate::awards::{grant, resolve_award};
use crate::cfg::row;
use crate::game::{on, SendOpts};
use crate::jx::*;
use crate::players::{add_item, equips_of, load_player, roles_of, save_player};
use crate::tasks::{task_progress, TaskEvent};
use serde_json::{json, Value};

fn bag(itemid: i64, itemnum: i64) -> Value { json!({ "bagitem": { "itemid": itemid, "itemnum": itemnum, "flashCard": 0 } }) }

/// Pay a level-up row's costs; None when not affordable or at max level.
fn pay(p: &mut Value, r: &Value) -> Option<Vec<Value>> {
    if r.is_null() || r.gi("consumeNum1") < 0 || r.gi("consumeNum2") < 0 { return None; }
    let costs = [(r.gi("consumeId1"), r.gi("consumeNum1")), (r.gi("consumeId2"), r.gi("consumeNum2"))];
    let have = |p: &Value, id: i64| p.ga("items").iter().find(|i| i.gi("itemid") == id).map(|i| i.gi("itemnum")).unwrap_or(0);
    if costs.iter().any(|(id, n)| *n > 0 && have(p, *id) < *n) { return None; }
    let mut out = vec![];
    for (id, n) in costs { if id != 0 && n > 0 { let left = add_item(p, id, -n); out.push(json!({ "originAward": bag(id, n), "realAward": bag(id, left) })); } }
    Some(out)
}

pub fn register() {
    // request1304 {roleuid, skin}: wear an owned skin (0 = the base skin)
    on(1304, |s, req, hdr| {
        let fail = || s.send_with(1304, json!({}), SendOpts::err(hdr, 1));
        let Some(mut p) = load_player(s.user_id.get()) else { return fail() };
        let uid = req.gt("roleuid");
        let Some(role) = p.ga("roles").iter().find(|x| x.gs("roleuid") == uid).cloned() else { return fail() };
        let base = role.gi("rolecfgid") * 10;
        let skin = { let v = req.gi("skin"); if v != 0 { v } else { base } };
        if skin != base && !role.ga("skins").iter().any(|x| int(x) == skin) { return fail(); }
        if let Some(r) = p.get_mut("roles").and_then(|r| r.as_array_mut()).and_then(|rs| rs.iter_mut().find(|x| x.gs("roleuid") == uid)) { r.put("skin", skin); }
        save_player(&p);
        let r = roles_of(&p).into_iter().find(|x| x.gs("roleuid") == uid);
        s.reply(1304, json!({ "role": r }), hdr);
    });

    on(1301, |s, req, hdr| {
        let fail = || s.send_with(1301, json!({}), SendOpts::err(hdr, 1));
        let Some(mut p) = load_player(s.user_id.get()) else { return fail() };
        let uid = req.gt("roleuid");
        let Some(role) = p.ga("roles").iter().find(|r| r.gs("roleuid") == uid).cloned() else { return fail() };
        let lvrow = row("Cfg_HeroLvUp_Json", role.gi("rolecfgid") * 100 + role.gi("rolelv"));
        let Some(cost) = pay(&mut p, &lvrow) else { return fail() };
        if let Some(r) = p.get_mut("roles").and_then(|r| r.as_array_mut()).and_then(|rs| rs.iter_mut().find(|x| x.gs("roleuid") == uid)) { r.inc("rolelv", 1.0); }
        task_progress(&mut p, 21, 1, &TaskEvent::default()); // upgrade cards N times
        let awards = grant(&mut p, &resolve_award(lvrow.gi("levelUpAward")));
        save_player(&p);
        let r = roles_of(&p).into_iter().find(|r| r.gs("roleuid") == uid);
        s.reply(1301, json!({ "role": r, "awards": awards, "cost": cost }), hdr);
    });
    on(1303, |s, req, hdr| {
        let fail = || s.send_with(1303, json!({}), SendOpts::err(hdr, 1));
        let Some(mut p) = load_player(s.user_id.get()) else { return fail() };
        let eid = req.gi("equipId");
        let Some(eq) = p.ga("equips").iter().find(|e| e.gi("equipId") == eid).cloned() else { return fail() };
        let max = { let m = row("Cfg_Equip_Json", eid).gi("maxLevel"); if m != 0 { m } else { 15 } };
        if eq.gi("equipLv") >= max { return fail(); }
        let lvrow = row("Cfg_EquipLvUp_Json", eid * 100 + eq.gi("equipLv"));
        let Some(cost) = pay(&mut p, &lvrow) else { return fail() };
        if let Some(e) = p.get_mut("equips").and_then(|r| r.as_array_mut()).and_then(|es| es.iter_mut().find(|x| x.gi("equipId") == eid)) { e.inc("equipLv", 1.0); }
        task_progress(&mut p, 21, 1, &TaskEvent::default());
        save_player(&p);
        let e = equips_of(&p).into_iter().find(|e| e.gi("equipId") == eid);
        s.reply(1303, json!({ "equip": e, "awards": cost }), hdr);
    });

    // request1305 {itemId}: overflow convert (only offered at max level)
    on(1305, |s, req, hdr| {
        let Some(mut p) = load_player(s.user_id.get()) else { return s.send_with(1305, json!({}), SendOpts::err(hdr, 1)) };
        let Some(res) = convert_overflow(&mut p, req.gi("itemId")) else { return s.send_with(1305, json!({}), SendOpts::err(hdr, 1)) };
        save_player(&p);
        s.reply(1305, json!({ "convertMsg": res }), hdr);
    });

    // Unused by the 2.1 client: per-hero leaderboard (1306) acknowledged; per-card star rewards (1307) refused.
    on(1306, |s, req, hdr| s.reply(1306, json!({ "ranks": [], "months": [req.gt("month")], "nextRefreshTime": 0 }), hdr));
    on(1307, |s, _req, hdr| s.send_with(1307, json!({}), SendOpts::err(hdr, 1)));
}

/// Convert a max-level hero's / gear's spare copies; None when not allowed.
pub fn convert_overflow(p: &mut Value, item_id: i64) -> Option<Value> {
    let it = row("Cfg_Item_Json", item_id);
    let have = p.ga("items").iter().find(|i| i.gi("itemid") == item_id).map(|i| i.gi("itemnum")).unwrap_or(0);
    let to = it.gi("overflowChangeItem");
    let rate = it.gf("overflowChangeItemNum");
    if it.is_null() || to == 0 || rate <= 0.0 || have <= 0 { return None; }
    let (ty, para) = (it.gi("itemType"), it.gi("para1"));
    let at_max = |r: &Value| r.is_null() || r.gi("consumeNum1") < 0;
    if ty == 3 {
        let role = p.ga("roles").iter().find(|r| r.gi("rolecfgid") == para)?.clone();
        if !at_max(&row("Cfg_HeroLvUp_Json", para * 100 + role.gi("rolelv"))) { return None; }
    } else if ty == 5 {
        let eq = p.ga("equips").iter().find(|e| e.gi("equipId") == para)?.clone();
        if !at_max(&row("Cfg_EquipLvUp_Json", para * 100 + eq.gi("equipLv"))) { return None; }
    } else { return None; }
    let gain = (have as f64 * rate).floor() as i64;
    let left = add_item(p, item_id, -have);
    let total = add_item(p, to, gain);
    Some(json!({ "originAward": bag(item_id, have), "realAward": bag(item_id, left), "toOriginAward": bag(to, gain), "toRealAward": bag(to, total) }))
}
