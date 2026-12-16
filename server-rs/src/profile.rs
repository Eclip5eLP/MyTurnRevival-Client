//! Profile and small client requests: 1602 rename, 1012 SDK link role, 1603 questionnaire, 2301, 1921.
use crate::arena::arena_of;
use crate::cfg::global_str;
use crate::game::{on, SendOpts};
use crate::jx::*;
use crate::names::{clean_name, shown_name};
use crate::peak_state::{day_key, next_refresh};
use crate::players::{add_item, load_player, player_views, save_player};
use serde_json::{json, Value};

const ITEM_CRYSTAL: i64 = 120601;

fn wide(c: char) -> bool {
    let u = c as u32;
    (0x2e80..=0x9fff).contains(&u) || (0xac00..=0xd7af).contains(&u) || (0xf900..=0xfaff).contains(&u) || (0xff00..=0xffef).contains(&u)
}
/// Display width as the client counts it (CJK = 2).
fn width(s: &str) -> i64 { s.chars().map(|c| if wide(c) { 2 } else { 1 }).sum() }

/// The "changeName" CoolDown for Player.cools / response1602.cd.
pub fn rename_cool(p: &Value) -> Value {
    let count = if p.gi("renames") == 0 { -1 } else if p.gs("renameDay") == day_key() { 1 } else { 0 };
    json!({ "hour": 24, "what": "changeName", "count": count, "nextTime": next_refresh() })
}

pub enum Rename { Err(i64), Ok { name: String, cost: Option<Value> } }

pub fn rename(p: &mut Value, raw: &str) -> Rename {
    let cleaned: String = clean_name(raw).chars().filter(|c| !((*c as u32) < 0x20 || *c as u32 == 0x7f)).collect();
    let name = cleaned.trim().to_string();
    if name.is_empty() { return Rename::Err(160201); }
    let max = { let v = num(&Value::from(global_str("maxCharNiceName"))); if v != 0.0 { v as i64 } else { 16 } };
    if width(&name) > max { return Rename::Err(160202); }
    let first = p.gi("renames") == 0;
    if !first && p.gs("renameDay") == day_key() { return Rename::Err(160203); }
    let price = if first { 0 } else { let v = num(&Value::from(global_str("renamedCost"))) as i64; if v != 0 { v } else { 100 } };
    let have = p.ga("items").iter().find(|i| i.gi("itemid") == ITEM_CRYSTAL).map(|i| i.gi("itemnum")).unwrap_or(0);
    if price != 0 && have < price { return Rename::Err(145102); }
    let left = if price != 0 { add_item(p, ITEM_CRYSTAL, -price) } else { 0 };
    p.put("nickname", name.clone());
    p.inc("renames", 1.0);
    p.put("renameDay", day_key());
    let cost = if price != 0 { Some(json!({ "originAward": { "bagitem": { "itemid": ITEM_CRYSTAL, "itemnum": price, "flashCard": 0 } },
        "realAward": { "bagitem": { "itemid": ITEM_CRYSTAL, "itemnum": left, "flashCard": 0 } } })) } else { None };
    Rename::Ok { name, cost }
}

pub fn register() {
    on(1602, |s, req, hdr| {
        let Some(mut p) = load_player(s.user_id.get()) else { return s.send_with(1602, json!({}), SendOpts::err(hdr, 1)) };
        match rename(&mut p, &req.gt("nickName")) {
            Rename::Err(e) => s.send_with(1602, json!({}), SendOpts::err(hdr, e)),
            Rename::Ok { name, cost } => {
                save_player(&p);
                let mut body = json!({ "nickName": if name.is_empty() { name.clone() } else { shown_name(p.gi("userId"), &name, Some(&p)) }, "cd": rename_cool(&p) });
                if let Some(c) = cost { body.put("cost", c); }
                s.reply(1602, body, hdr);
            }
        }
    });

    on(1012, |s, req, hdr| {
        let key = req.gt("uuid");
        let p = if key.is_empty() { None } else { player_views().into_iter().find(|x| x.gs("uuid") == key || x.gt("userId") == key) };
        let role = p.map(|mut p| json!({ "userId": p.g("userId"), "level": p.g("playerLv"), "userName": shown_name(p.gi("userId"), p.gs("nickname"), Some(&p)),
            "avatar": p.g("avatar"), "cardsLevel": 0, "starts": arena_of(&mut p).gi("stars") }));
        s.reply(1012, match role { Some(r) => json!({ "role": r }), None => json!({}) }, hdr);
    });

    on(1603, |s, _req, hdr| s.send_with(1603, json!({}), SendOpts::err(hdr, 160302)));
    on(2301, |s, _req, hdr| s.reply(2301, json!({}), hdr));
    on(1921, |s, _req, hdr| s.reply(1921, json!({}), hdr));
}
