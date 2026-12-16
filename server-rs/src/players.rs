//! Player storage + construction of the Protocol.Player message (ShareData.proto).
//! One JSON file per user in <dataDir>/players/<id>.json; every `load_player` is a copy of its own.
use crate::active::active_msg;
use crate::arena::{new_arena_msg, ranking_msg, RANKED, STANDARD};
use crate::cards::cards_msg;
use crate::career::{achievement_msg, sync_level};
use crate::cfg::{global_ints, row, rows, rows_shared, table};
use crate::circle::{cools_msg, duels_msg, swaps_msg};
use crate::comeback::{check_comeback, comeback_time};
use crate::config::config;
use crate::glowspar::glowspar_expires;
use crate::jx::*;
use crate::mail::mails_msg;
use crate::names::shown_name;
use crate::peak_state::new_peak_msg;
use crate::portraits::missing_portraits;
use crate::profile::rename_cool;
use crate::pstats::note_gain;
use crate::shop::shop_msg;
use crate::signin::sign_data_msg;
use crate::tasks::{task_progress, TaskEvent};
use crate::util::*;
use crate::wwarn;
use serde_json::{json, Value};
use std::cell::RefCell;
use std::path::PathBuf;

pub type Player = Value;
pub const ITEM_GOLD: i64 = 120600;
/// Deck chooser buttons 1-7: every slot exists from the start, as a copy of the first deck (unused).
pub const DECK_SLOTS: i64 = 7;

fn dir() -> PathBuf {
    let d = config().data_dir.join("players");
    let _ = std::fs::create_dir_all(&d);
    d
}
fn file(id: i64) -> PathBuf { dir().join(format!("{id}.json")) }

/// The profile's "Favorite hero": the one set by 1614, else the highest-level hero (the first owned on a tie).
pub fn favourite_card_of(p: &Value) -> i64 {
    let set = p.gi("favouriteCardId");
    if set != 0 { return set; }
    let mut best: Option<&Value> = None;
    for r in p.ga("roles") { if best.map(|b| r.gf("rolelv") > b.gf("rolelv")).unwrap_or(true) { best = Some(r); } }
    best.map(|b| b.gi("rolecfgid")).unwrap_or(0)
}

fn has_item(p: &Value, id: i64) -> bool { p.ga("items").iter().any(|i| i.gi("itemid") == id) }

/// Free cosmetics (default emotes, card back, portraits) are owned by everyone; myCollects must never be empty.
fn grant_default_cosmetics(p: &mut Value) {
    for itemid in global_ints("defaultEmoji") {
        if !has_item(p, itemid) { p.arr_mut("items").push(json!({ "itemid": itemid, "itemnum": 1 })); }
    }
    if p.ga("myCollects").is_empty() { p.put("myCollects", json!([121000, 121100])); }
    if !p.gb("avatar") {
        let icon = global_ints("defaultPlayerIcon").first().copied().unwrap_or(0);
        p.put("avatar", format!("{}_0", if icon != 0 { icon } else { 126085 }));
    }
    for itemid in missing_portraits(p) { p.arr_mut("items").push(json!({ "itemid": itemid, "itemnum": 1 })); }
}

fn ensure_deck_slots(p: &mut Value) {
    let decks: Vec<Value> = p.ga("lineups").iter().filter(|l| l.gi("itype") == 1).cloned().collect();
    let Some(base) = decks.iter().find(|l| l.gi("used") == 1).or(decks.first()).cloned() else { return };
    for id in 0..DECK_SLOTS {
        if decks.iter().any(|l| l.gi("lineupId") == id) { continue; }
        let mut c = base.clone();
        c.put("lineupId", id);
        c.put("used", 0);
        c.put("name", "");
        p.arr_mut("lineups").push(c);
    }
}

/// New-account contents from Cfg_GlobalConfig (`full` = what finishing the tutorial grants).
pub fn grant_starter(p: &mut Value, full: bool) {
    let uid = p.gi("userId");
    let heroes = global_ints(if full { "HeroesDefaultValue" } else { "initHeroes" });
    let equips: Vec<i64> = global_ints(if full { "EquipsDefaultValue" } else { "initEquips" }).into_iter().filter(|x| *x != 0).collect();
    let hero_cfg = table("Cfg_Hero_Json");
    for id in heroes {
        let Some(h) = hero_cfg.get(&id.to_string()) else { continue };
        if id == 0 || p.ga("roles").iter().any(|r| r.gi("rolecfgid") == id) { continue; }
        let skin = id * 10; // Cfg_HeroSkin: <heroId>0 is the base skin of every hero
        let lv = { let l = h.gi("initLevel"); if l != 0 { l } else { 1 } };
        p.arr_mut("roles").push(json!({ "roleuid": format!("{uid}_{id}"), "rolecfgid": id, "rolelv": lv, "skin": skin, "skins": [skin] }));
    }
    let equip_cfg = table("Cfg_Equip_Json");
    for id in &equips {
        let Some(e) = equip_cfg.get(&id.to_string()) else { continue };
        if p.ga("equips").iter().any(|x| x.gi("equipId") == *id) { continue; }
        let lv = { let l = e.gi("initLevel"); if l != 0 { l } else { 1 } };
        p.arr_mut("equips").push(json!({ "equipId": id, "equipLv": lv }));
    }
    let ids = global_ints("initItemIds");
    let nums = global_ints("initItemNums");
    let mut all: Vec<(i64, i64)> = ids.iter().enumerate().map(|(i, id)| (*id, nums.get(i).copied().unwrap_or(1))).collect();
    if full { all.extend(global_ints("ItemIdsDefaultValue").into_iter().map(|id| (id, 1))); }
    for (itemid, itemnum) in all {
        if itemid != 0 && !has_item(p, itemid) { p.arr_mut("items").push(json!({ "itemid": itemid, "itemnum": itemnum })); }
    }
    if p.ga("lineups").is_empty() {
        let team = global_ints(if full { "initTeam" } else { "newerLevelInitTeam" });
        let members: Vec<Value> = team.iter().enumerate().map(|(i, hero)| {
            let uid_ = p.ga("roles").iter().find(|r| r.gi("rolecfgid") == *hero).map(|r| r.gs("roleuid").to_string()).unwrap_or_default();
            json!({ "roleuid": uid_, "equipId": if full { equips.get(i).copied().unwrap_or(0) } else { 0 }, "talentId": 0 })
        }).collect();
        let items: Vec<i64> = if full { global_ints("ItemIdsDefaultValue").into_iter().take(2).collect() } else { global_ints("initBattleItem") };
        p.arr_mut("lineups").push(json!({ "itype": 1, "lineupId": 0, "used": 1, "name": "", "members": members, "itemsid": items }));
    }
}

/// The tutorial is over: everything a skipped start gets and the starting deck in every deck slot still holding the tutorial's one-hero lineup.
pub fn finish_tutorial_grant(p: &mut Value) {
    grant_starter(p, true);
    let team = global_ints("initTeam");
    let equips = global_ints("EquipsDefaultValue");
    let tutorial_team: Vec<i64> = global_ints("newerLevelInitTeam").into_iter().filter(|x| *x != 0).collect();
    let roles: Vec<Value> = p.ga("roles").to_vec();
    let find = |hero: i64| roles.iter().find(|r| r.gi("rolecfgid") == hero).map(|r| r.gs("roleuid").to_string()).unwrap_or_default();
    for l in p.arr_mut("lineups").iter_mut() {
        if l.gi("itype") != 1 { continue; }
        let heroes = l.ga("members").iter().filter(|m| roles.iter().any(|r| r.gs("roleuid") == m.gs("roleuid"))).count();
        if heroes > tutorial_team.len() { continue; } // already a real deck
        let members: Vec<Value> = team.iter().enumerate().map(|(i, h)| json!({ "roleuid": find(*h), "equipId": equips.get(i).copied().unwrap_or(0), "talentId": 0 })).collect();
        l.put("members", members);
        l.put("itemsid", global_ints("ItemIdsDefaultValue").into_iter().take(2).collect::<Vec<_>>());
    }
}

/// The stored player, or None if there is none. A save that does not parse falls back to <id>.json.bak; if that fails too it
/// panics, so a damaged save is never replaced by a fresh account.
pub fn load_player(user_id: i64) -> Option<Value> {
    #[cfg(test)] assert!(!crate::cluster::is_node(), "a cluster node must never read player data");
    let _t = Timer::new(0);
    if user_id <= 0 { return None; }
    let f = file(user_id);
    let meta = std::fs::metadata(&f).ok()?;
    let stamp = (meta.len(), meta.modified().ok());
    if let Some(v) = CACHE.with(|c| c.borrow().get(&user_id).filter(|e| (e.0, e.1) == stamp).map(|e| e.2.clone())) { return Some(v); }
    let text = std::fs::read_to_string(&f).ok()?;
    match serde_json::from_str::<Value>(&text) {
        Ok(v) => { let v = deep_js_order(v); cache_put(user_id, stamp.0, stamp.1, v.clone()); Some(v) }
        Err(_) => {
            let bak = PathBuf::from(format!("{}.bak", f.display()));
            match std::fs::read_to_string(bak).ok().and_then(|t| serde_json::from_str::<Value>(&t).ok()) {
                Some(v) => Some(v),
                None => panic!("player {user_id}: save file damaged and no usable backup"),
            }
        }
    }
}

thread_local! { pub static STORE_US: std::cell::Cell<[u64; 6]> = const { std::cell::Cell::new([0; 6]) }; }
/// MT_PROF: microseconds and calls spent loading (0), saving (1) and in the save hooks (2); see game.rs.
struct Timer(usize, std::time::Instant);
impl Timer { fn new(k: usize) -> Timer { Timer(k, std::time::Instant::now()) } }
impl Drop for Timer { fn drop(&mut self) { STORE_US.with(|c| { let mut a = c.get(); a[self.0] += self.1.elapsed().as_micros() as u64; a[self.0 + 3] += 1; c.set(a); }); } }

/// Every stored player (leaderboards).
pub fn all_players() -> Vec<Value> {
    let Ok(rd) = std::fs::read_dir(dir()) else { return vec![] };
    let mut names: Vec<String> = rd.flatten().map(|e| e.file_name().to_string_lossy().to_string()).filter(|n| n.ends_with(".json")).collect();
    names.sort();
    names.iter().filter_map(|n| {
        let id: i64 = n[..n.len() - 5].parse().ok()?;
        std::panic::catch_unwind(|| load_player(id)).ok().flatten() // a damaged save is reported when that player logs in
    }).collect()
}

// ---- board views
// Leaderboards (ranking.rs), the profile lookup by uuid and the website's counts read every player. Reading every save for that blocks
// everyone meanwhile, so the server keeps a small copy of each player in memory with only what those read: built from disk once,
// refreshed by every save_player. Views are copies: changing one never changes a save.
const VIEW_KEYS: [&str; 12] = ["userId", "uuid", "nickname", "signature", "avatar", "playerLv", "arena", "cards", "cardStars", "cardStarFix", "badge", "tester"];
type Views = std::collections::BTreeMap<i64, (Value, u64)>; // the view and a hash of its JSON: tells a changed view from an unchanged one
thread_local! {
    static VIEWS: RefCell<Option<Views>> = const { RefCell::new(None) };
    static VIEW_VERSION: std::cell::Cell<u64> = const { std::cell::Cell::new(0) };
}
fn view_of(p: &Value) -> (Value, u64) {
    let mut o = Obj::new();
    for k in VIEW_KEYS { if let Some(v) = p.get(k) { o.insert(k.to_string(), v.clone()); } }
    let v = Value::Object(o);
    use std::hash::{Hash, Hasher};
    let mut h = std::collections::hash_map::DefaultHasher::new();
    v.to_string().hash(&mut h);
    (v, h.finish())
}
fn with_views<R>(f: impl FnOnce(&mut Views) -> R) -> R {
    VIEWS.with(|c| {
        if c.borrow().is_none() {
            let mut m = Views::new();
            for p in all_players() { let id = p.gi("userId"); m.insert(id, view_of(&p)); }
            *c.borrow_mut() = Some(m);
            VIEW_VERSION.with(|v| v.set(v.get() + 1));
        }
        f(c.borrow_mut().as_mut().unwrap())
    })
}
fn note_view(p: &Value) {
    if VIEWS.with(|c| c.borrow().is_none()) { return; } // built from disk on first use
    let (v, h) = view_of(p);
    let uid = p.gi("userId");
    let changed = VIEWS.with(|c| {
        let mut c = c.borrow_mut();
        let m = c.as_mut().unwrap();
        if m.get(&uid).map(|x| x.1) == Some(h) { return false; } // nothing a board shows changed (most saves)
        m.insert(uid, (v, h));
        true
    });
    if changed { VIEW_VERSION.with(|x| x.set(x.get() + 1)); }
}
/// Every stored player with only the fields boards read (VIEW_KEYS), in user id order. Copies: a caller may change them.
pub fn player_views() -> Vec<Value> { with_views(|m| m.values().map(|x| x.0.clone()).collect()) }
/// Number of stored players.
pub fn player_count() -> usize { with_views(|m| m.len()) }
/// Changes whenever a view changes: leaderboard caches compare it.
pub fn board_version() -> u64 { with_views(|_| ()); VIEW_VERSION.with(|v| v.get()) }

thread_local! { static SAVE_HOOKS: RefCell<Vec<fn(&Value)>> = RefCell::new(vec![]); }
/// Run after every save (career pushes changed Chronicles progress to the player's client).
pub fn add_save_hook(h: fn(&Value)) { SAVE_HOOKS.with(|x| x.borrow_mut().push(h)); }

/// Atomic save: write a temp file, keep the previous save as .bak, then rename.
type Stamp = (u64, Option<std::time::SystemTime>, Value);
thread_local! { static CACHE: RefCell<std::collections::HashMap<i64, Stamp>> = RefCell::new(std::collections::HashMap::new()); }
/// Parsed players, valid while their file keeps the size and modification time they were read or written with (at most 4096 kept).
fn cache_put(uid: i64, len: u64, mtime: Option<std::time::SystemTime>, v: Value) {
    CACHE.with(|c| { let mut c = c.borrow_mut(); if c.len() >= 4096 { c.clear(); } c.insert(uid, (len, mtime, v)); });
}

/// Whether two players are the same document. A copy keeps its keys in the same order, so the maps are compared pairwise
/// without the key lookups (hashing every key) that `==` on an ordered map does; reordered keys just count as changed.
fn same(a: &Value, b: &Value) -> bool {
    match (a, b) {
        (Value::Object(x), Value::Object(y)) => x.len() == y.len() && x.iter().zip(y.iter()).all(|((k1, v1), (k2, v2))| k1 == k2 && same(v1, v2)),
        (Value::Array(x), Value::Array(y)) => x.len() == y.len() && x.iter().zip(y.iter()).all(|(p, q)| same(p, q)),
        _ => a == b,
    }
}
thread_local! { static BAK_AT: RefCell<std::collections::HashMap<i64, std::time::Instant>> = RefCell::new(std::collections::HashMap::new()); }
pub fn save_player(p: &Value) {
    #[cfg(test)] assert!(!crate::cluster::is_node(), "a cluster node must never write player data");
    let _t = Timer::new(1);
    let uid = p.gi("userId");
    let f = file(uid);
    // Most requests only read: when the player equals what the file holds (the cached copy is valid for the file's size and
    // modification time) there is nothing to write.
    let on_disk = std::fs::metadata(&f).ok().map(|m| (m.len(), m.modified().ok()));
    let unchanged = CACHE.with(|c| c.borrow().get(&uid).map(|e| Some((e.0, e.1)) == on_disk && same(&e.2, p)).unwrap_or(false));
    if !unchanged {
        let text = serde_json::to_string(p).unwrap_or_default(); // compact: a third smaller and faster than indented
        let tmp = PathBuf::from(format!("{}.tmp", f.display()));
        if let Err(e) = std::fs::write(&tmp, text) { panic!("save {}: {e}", f.display()); }
        // The .bak is the previous version, kept as insurance: refreshing it every few seconds is as good as on every write
        // (the write itself is atomic) and saves a file copy per request.
        let stale = BAK_AT.with(|m| m.borrow().get(&uid).map(|t| t.elapsed().as_secs() >= 10).unwrap_or(true));
        if stale {
            let _ = std::fs::copy(&f, format!("{}.bak", f.display()));
            BAK_AT.with(|m| { m.borrow_mut().insert(uid, std::time::Instant::now()); });
        }
        if let Err(e) = std::fs::rename(&tmp, &f) { panic!("save {}: {e}", f.display()); }
        if let Ok(m) = std::fs::metadata(&f) { cache_put(uid, m.len(), m.modified().ok(), p.clone()); }
        note_view(p);
    }
    let hooks: Vec<fn(&Value)> = SAVE_HOOKS.with(|x| x.borrow().clone());
    let _t2 = Timer::new(2);
    for h in hooks {
        if std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| h(p))).is_err() { wwarn!("save hook panicked"); }
    }
}

/// Admin delete: the save (and its .bak) moves to <dataDir>/deleted/<id>-<time>.json.
pub fn archive_player(user_id: i64) -> Option<PathBuf> {
    let f = file(user_id);
    if !f.exists() { return None; }
    let out = config().data_dir.join("deleted");
    let _ = std::fs::create_dir_all(&out);
    let to = out.join(format!("{user_id}-{}.json", now_ms()));
    std::fs::rename(&f, &to).ok()?;
    if VIEWS.with(|c| c.borrow_mut().as_mut().map(|m| m.remove(&user_id).is_some()).unwrap_or(false)) { VIEW_VERSION.with(|x| x.set(x.get() + 1)); }
    let bak = PathBuf::from(format!("{}.bak", f.display()));
    if bak.exists() { let _ = std::fs::rename(&bak, format!("{}.bak", to.display())); }
    Some(to)
}

fn tutorials_done() -> Value { json!((1..=5).map(|i| json!({ "tutorialID": i, "num": 1 })).collect::<Vec<_>>()) }

pub fn get_or_create_player(user_id: i64, uuid: &str, device_uuid: &str, nickname: &str) -> Value {
    let day = today();
    let mut p = match load_player(user_id) {
        Some(p) => p,
        None => json!({
            "userId": user_id, "uuid": uuid, "deviceUuid": device_uuid,
            "nickname": if nickname.is_empty() { format!("Player{user_id}") } else { nickname.to_string() },
            "createdAt": now_ms(), "playerLv": 1, "playerExp": 0, "avatar": "", "signature": "", "loginDays": 0, "lastLoginDate": "",
            "tutorials": if config().skip_tutorial { tutorials_done() } else { json!([]) },
            "roles": [], "equips": [], "items": [], "lineups": [],
        }),
    };
    // Dev accounts from before the lineup fix (itype 0 / id 1).
    for l in p.arr_mut("lineups").iter_mut() { if l.gi("itype") == 0 && l.gi("lineupId") == 1 { l.put("itype", 1); l.put("lineupId", 0); } }
    for k in ["roles", "equips", "items", "lineups"] { p.arr_mut(k); }
    grant_starter(&mut p, config().skip_tutorial);
    ensure_deck_slots(&mut p);
    grant_default_cosmetics(&mut p);
    if config().skip_tutorial && !p.ga("tutorials").iter().any(|t| t.gi("tutorialID") == 5) { p.put("tutorials", tutorials_done()); }
    if p.gs("lastLoginDate") != day {
        let prev = p.gs("lastLoginDate").to_string();
        check_comeback(&mut p, &prev, &day);
        p.inc("loginDays", 1.0);
        p.put("lastLoginDate", day);
    }
    save_player(&p);
    p
}

/// Protocol.Player for response1002.
pub fn to_player_message(p: &mut Value, server_id: i64, language_str: &str, channel: &str) -> Value {
    let nick = shown_name(p.gi("userId"), &p.gt("nickname"), Some(p));
    let actinfo = json!({ "uuid": p.g("uuid"), "deviceUuid": p.g("deviceUuid"), "userId": p.g("userId"), "nickname": nick, "password": "",
        "subExpires": glowspar_expires(p).to_string(), "comebackAwardTime": comeback_time(p) });
    let sign_data = sign_data_msg(p);
    let lv = sync_level(p);
    let baseinfo = json!({
        "userState": 0, "stateTime": "", "channel": channel, "gameId": 20035, "vipLevel": 0, "vipExp": 0, "language": 0, "languageStr": language_str,
        "serverId": server_id, "battleCount": 0, "countAwardFlag": 0, "playerLv": lv, "playerExp": p.g("playerExp"), "signature": p.g("signature"),
        "avatar": p.g("avatar"), "offlineTime": 0, "friendReceiveGold": 0, "questionnaire": 0, "loginDays": p.g("loginDays"), "loginDate": p.g("lastLoginDate"),
        "cheeseUpdateTime": "0", "myCollects": p.ga("myCollects"), "favouriteCardId": favourite_card_of(p), "signData": sign_data,
    });
    let bag: Vec<Value> = p.ga("items").iter().map(|i| json!({ "itemid": i.g("itemid"), "itemnum": i.g("itemnum"), "flashCard": p.g("flashCards").gi(&i.gt("itemid")) })).collect();
    let uid = p.gi("userId");
    let mut cools = cools_msg(uid);
    cools.push(rename_cool(p));
    let roles = roles_of(p);
    let equips = equips_of(p);
    let new_arena = new_arena_msg(p);
    let standard = ranking_msg(p, STANDARD);
    let ranking = ranking_msg(p, RANKED);
    let new_peak = new_peak_msg(p);
    let new_shop = shop_msg(p);
    let active = active_msg(p);
    let mails = mails_msg(p);
    let ach = achievement_msg(p);
    let cards = cards_msg(p);
    json!({
        "actinfo": actinfo, "baseinfo": baseinfo, "tutorials": p.g("tutorials"), "roles": roles, "equips": equips, "bagitems": bag,
        "lineups": p.g("lineups"), "newArena": new_arena, "standard": standard, "ranking": ranking,
        "newPeak": new_peak, "newShop": new_shop, "active": active, "mails": mails, "achievementTask": ach,
        "cards": cards, "swaps": swaps_msg(uid), "cools": cools, "duels": duels_msg(uid),
    })
}

/// Protocol.Skill list for a hero: Cfg_Hero.skills (';' list), all at level 1.
fn hero_skills(hero_id: i64) -> Vec<Value> {
    row("Cfg_Hero_Json", hero_id).gt("skills").split(';').map(|x| num(&Value::from(x)) as i64).filter(|x| *x != 0)
        .map(|id| json!({ "skillid": id, "skilllv": 1, "skillrevol": 0, "mpreduce": 0 })).collect()
}

/// Protocol.Role list of a player.
pub fn roles_of(p: &Value) -> Vec<Value> {
    p.ga("roles").iter().map(|r| json!({
        "roleuid": r.g("roleuid"), "rolecfgid": r.g("rolecfgid"), "rolelv": r.g("rolelv"),
        // 0 = the base skin (<heroId>0)
        "skin": if r.gi("skin") == r.gi("rolecfgid") * 10 { 0 } else { r.gi("skin") },
        "skins": r.g("skins"), "skills": hero_skills(r.gi("rolecfgid")), "talents": talents_of(r), "flashCard": r.gi("flashCard"),
    })).collect()
}

/// Protocol.Talent list of a hero: state 0 locked, 1 unlocked, 2 in use.
pub fn talents_of(r: &Value) -> Vec<Value> {
    let hero = r.gi("rolecfgid");
    let mut ts: Vec<std::rc::Rc<Value>> = rows_shared("Cfg_HeroTalent_Json").into_iter().filter(|t| t.gi("heroId") == hero && t.gi("visible") != 0).collect();
    ts.sort_by(|a, b| a.gf("sort").partial_cmp(&b.gf("sort")).unwrap_or(std::cmp::Ordering::Equal));
    ts.iter().map(|t| {
        let id = t.gi("id");
        let state = if r.has("talentInUse") && r.gi("talentInUse") == id { 2 } else if r.ga("talents").iter().any(|x| int(x) == id) { 1 } else { 0 };
        json!({ "talentId": id, "state": state, "forget": 0 })
    }).collect()
}

/// Protocol.Equip list of a player. A gear frame kept in flashCards under the gear's bag item (Merry's Clay 120471, before 2026-12-14
/// use_flash_card put those there) counts for the gear until the frame is changed again.
pub fn equips_of(p: &Value) -> Vec<Value> {
    let mut old: std::collections::HashMap<i64, i64> = std::collections::HashMap::new();
    if let Some(m) = p.go("flashCards") {
        for (k, v) in m {
            let r = row("Cfg_Item_Json", k.parse().unwrap_or(0));
            if r.gi("itemType") == 5 && int(v) != 0 { old.insert(r.gi("para1"), int(v)); }
        }
    }
    p.ga("equips").iter().map(|e| {
        let own = e.gi("flashCard");
        json!({ "equipId": e.g("equipId"), "equipLv": e.g("equipLv"), "flashCard": if own != 0 { own } else { old.get(&e.gi("equipId")).copied().unwrap_or(0) } })
    }).collect()
}

/// Add (or remove, n < 0) bag items; returns the new count.
pub fn add_item(p: &mut Value, itemid: i64, n: i64) -> i64 {
    if n < 0 && itemid == ITEM_GOLD { task_progress(p, 30, -n, &TaskEvent::default()); } // pass task "spend N gold"
    if n < 0 && itemid == 120607 { task_progress(p, 31, -n, &TaskEvent::default()); } // "spend N Fantasy Plume"
    let items = p.arr_mut("items");
    let idx = match items.iter().position(|x| x.gi("itemid") == itemid) {
        Some(i) => i,
        None => { items.push(json!({ "itemid": itemid, "itemnum": 0 })); items.len() - 1 }
    };
    let nv = (items[idx].gi("itemnum") + n).max(0);
    items[idx].put("itemnum", nv);
    if n > 0 { task_progress(p, 38, n, &TaskEvent { item: Some(itemid), ..Default::default() }); } // event: collect N candies
    note_gain(p, itemid, n); // Profile > Career: gold / crystals / Fantasy Plumes earned
    nv
}
