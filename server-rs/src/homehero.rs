//! Home character (revival feature): a hero painting on the lobby whose hero and skin the player picks.
//! Revival-only ids 9101 / 9102 (schema in proto/Revival.proto). Stored as player.homeHero = {heroId, skinId}.
use crate::cfg::{row, table};
use crate::config::config;
use crate::game::on;
use crate::jx::*;
use crate::players::{load_player, save_player};
use serde_json::{json, Value};

/// Full painting texture of a skin: Cfg_HeroSkin.uiem without the sprite index.
fn tex_of(skin_id: i64) -> String { row("Cfg_HeroSkin_Json", skin_id).gt("uiem").split('|').next().unwrap_or("").to_string() }

/// Skins whose painting bundle is not on the CDN are left out.
fn available(tex: &str) -> bool {
    let dir = config().native_cdn_root.join("Android").join("Assetbundles").join("Android");
    if tex.is_empty() { return false; }
    if !dir.exists() { return true; }
    let lower = tex.to_lowercase();
    let name = lower.strip_suffix(".png").unwrap_or(&lower);
    dir.join(format!("{name}.bundle")).exists()
}

pub fn owned_heroes(p: &Value) -> Vec<Value> {
    let skins = table("Cfg_HeroSkin_Json");
    let heroes = table("Cfg_Hero_Json");
    let mut out = vec![];
    for r in p.ga("roles") {
        let hid = r.gi("rolecfgid");
        let Some(h) = heroes.get(&hid.to_string()) else { continue };
        let mut ids: Vec<i64> = vec![hid * 10];
        for s in r.ga("skins") { let s = int(s); if !ids.contains(&s) { ids.push(s); } }
        // isActive 0: hidden placeholder rows
        ids.retain(|id| skins.get(&id.to_string()).map(|s| s.gi("heroId") == hid && s.gi("isActive") != 0).unwrap_or(false) && available(&tex_of(*id)));
        ids.sort_by(|a, b| {
            let oa = skins.get(&a.to_string()).map(|s| s.gi("order")).unwrap_or(0);
            let ob = skins.get(&b.to_string()).map(|s| s.gi("order")).unwrap_or(0);
            oa.cmp(&ob).then(a.cmp(b))
        });
        if ids.is_empty() { continue; }
        out.push(json!({ "heroId": hid, "nameKey": h.gt("hero_name_language"),
            "skins": ids.iter().map(|id| json!({ "skinId": id, "nameKey": skins.get(&id.to_string()).map(|s| s.gt("skinName_language")).unwrap_or_default(), "tex": tex_of(*id) })).collect::<Vec<_>>() }));
    }
    out
}

fn valid(p: &Value, hero: i64, skin: i64) -> bool {
    owned_heroes(p).iter().any(|o| o.gi("heroId") == hero && o.ga("skins").iter().any(|s| s.gi("skinId") == skin))
}

/// The saved choice, or the first hero of the deck in use (its current skin), or the first owned hero.
pub fn home_hero_of(p: &Value) -> (i64, i64) {
    let saved = p.g("homeHero");
    if saved.is_object() && valid(p, saved.gi("heroId"), saved.gi("skinId")) { return (saved.gi("heroId"), saved.gi("skinId")); }
    let owned = owned_heroes(p);
    let lineups = p.ga("lineups");
    let deck = lineups.iter().find(|l| l.gb("used")).or(lineups.first());
    let first_uid = deck.and_then(|d| d.ga("members").first()).map(|m| m.gs("roleuid").to_string());
    let first = first_uid.and_then(|u| p.ga("roles").iter().find(|r| r.gs("roleuid") == u));
    let candidates: Vec<&Value> = first.into_iter().chain(p.ga("roles").iter()).collect();
    for r in candidates {
        if let Some(o) = owned.iter().find(|x| x.gi("heroId") == r.gi("rolecfgid")) {
            let has = o.ga("skins").iter().any(|s| s.gi("skinId") == r.gi("skin"));
            return (o.gi("heroId"), if has { r.gi("skin") } else { o.ga("skins")[0].gi("skinId") });
        }
    }
    (0, 0)
}

pub fn register() {
    on(9101, |s, _req, hdr| {
        let Some(p) = load_player(s.user_id.get()) else { return s.reply(9101, json!({ "heroId": 0, "skinId": 0, "heroes": [] }), hdr) };
        let (h, sk) = home_hero_of(&p);
        s.reply(9101, json!({ "heroId": h, "skinId": sk, "heroes": owned_heroes(&p) }), hdr);
    });
    on(9102, |s, req, hdr| {
        let p = load_player(s.user_id.get());
        let (hero, skin) = (req.gi("heroId"), req.gi("skinId"));
        // errcode stays 0 (a non-zero one makes the client show an error toast); the reply says whether it was taken
        let Some(mut p) = p.filter(|p| valid(p, hero, skin)) else {
            let cur = load_player(s.user_id.get()).map(|p| home_hero_of(&p)).unwrap_or((0, 0));
            return s.reply(9102, json!({ "heroId": cur.0, "skinId": cur.1, "ok": 0 }), hdr);
        };
        p.put("homeHero", json!({ "heroId": hero, "skinId": skin }));
        save_player(&p);
        s.reply(9102, json!({ "heroId": hero, "skinId": skin, "ok": 1 }), hdr);
    });
}
#[allow(dead_code)]
fn _t(_: &Value) {}
