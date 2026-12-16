//! Admin tools: maintenance mode, bans, kicks, mail/grants, gift codes, player lookup, audit log, event log, statistics.
//!   State: <dataDir>/admin/state.json. Audit trail: <dataDir>/admin/audit.jsonl. Events: <dataDir>/events/YYYY-MM-DD.jsonl.
//!   HTTP API on config.admin_port (bound to MT_ADMIN_BIND, default 127.0.0.1) and on the usercenter under /usercenter/admin/:
//!   GET / serves the admin page, /api/* needs "Authorization: Bearer <Penumbra access token>" of staff (role admin / owner via
//!   MT_ADMIN_PENUMBRA_IDS / the game staff list) or the static MT_ADMIN_TOKEN (local tools).
use crate::accounts::*;
use crate::awards::{grant, ItemGrant};
use crate::backup::backup_now;
use crate::battle::list_battles;
use crate::cfg::{row, rows, table};
use crate::circle::{list_tweets, remove_reply, remove_tweet};
use crate::comments::{list_comments, remove_comment};
use crate::config::config;
use crate::game::{session_of, sessions};
use crate::guild;
use crate::http::{Body, Req, Res};
use crate::jx::*;
use crate::link::penumbra_user;
use crate::mail::send_mail_default;
use crate::names::{badge_of, forget_badge, set_staff_badge_lookup, BADGES};
use crate::players::{all_players, archive_player, load_player, player_count, save_player};
use crate::social::social_summary;
use crate::util::*;
use crate::{winfo, wwarn};
use rand::RngCore;
use serde_json::{json, Value};
use std::cell::RefCell;
use std::collections::HashMap;
use std::path::PathBuf;
use std::rc::Rc;
use std::sync::LazyLock;

static START: LazyLock<std::time::Instant> = LazyLock::new(std::time::Instant::now);
const MOD_MAX_BAN_HOURS: i64 = 24 * 30;
/// Routes moderators may use; every other route needs admin.
const MOD_ROUTES: [&str; 21] = ["GET /api/me", "GET /api/overview", "GET /api/online", "GET /api/battles", "GET /api/players", "GET /api/player",
    "POST /api/ban", "POST /api/unban", "GET /api/bans", "POST /api/kick", "GET /api/events", "GET /api/comments",
    "POST /api/comments/delete", "GET /api/items", "GET /api/circle", "POST /api/circle/delete", "POST /api/circle/reply-delete",
    "GET /api/guilds", "POST /api/guilds/edit", "", ""];

fn dir() -> PathBuf { config().data_dir.join("admin") }
fn state_file() -> PathBuf { dir().join("state.json") }
fn audit_file() -> PathBuf { dir().join("audit.jsonl") }
fn event_dir() -> PathBuf { config().data_dir.join("events") }

thread_local! {
    static STATE: RefCell<Option<Value>> = RefCell::new(None);
    static AUTH_CACHE: RefCell<HashMap<String, (Who, i64)>> = RefCell::new(HashMap::new());
    static ITEM_CACHE: RefCell<Option<Rc<Vec<Value>>>> = RefCell::new(None);
}

/// Run `f` on the admin state ({staff, maintenance, bans, giftCodes, notices, downloads, appUpdate}).
fn st<R>(f: impl FnOnce(&mut Value) -> R) -> R {
    STATE.with(|s| {
        let mut s = s.borrow_mut();
        if s.is_none() {
            *s = Some(std::fs::read_to_string(state_file()).ok().and_then(|t| serde_json::from_str::<Value>(&t).ok())
                .unwrap_or_else(|| json!({ "maintenance": { "on": false, "message": "", "whitelist": [] }, "bans": {}, "giftCodes": {} })));
        }
        f(s.as_mut().unwrap())
    })
}
fn save() {
    let text = st(|s| serde_json::to_string_pretty(s).unwrap_or_default());
    let _ = std::fs::create_dir_all(dir());
    let tmp = format!("{}.tmp", state_file().display());
    if std::fs::write(&tmp, text).is_ok() { let _ = std::fs::rename(&tmp, state_file()); }
}
fn audit(by: &str, action: &str, detail: Value) {
    let _ = std::fs::create_dir_all(dir());
    let mut line = json!({ "at": iso_now(), "by": by, "action": action });
    if let Some(m) = detail.as_object() { for (k, v) in m { line.put(k, v.clone()); } }
    append_line(&audit_file(), &line.to_string());
    winfo!("admin {by}: {action} {}", detail);
}
fn append_line(path: &std::path::Path, line: &str) {
    use std::io::Write;
    if let Ok(mut f) = std::fs::OpenOptions::new().create(true).append(true).open(path) { let _ = writeln!(f, "{line}"); }
}

// ---- used by the game
/// Analytics/event log (one JSON line per event, per day).
pub fn event(ty: &str, user_id: i64, data: Value) {
    let _ = std::fs::create_dir_all(event_dir());
    let mut e = json!({ "t": now_ms(), "type": ty, "u": user_id });
    if let Some(m) = data.as_object() { for (k, v) in m { e.put(k, v.clone()); } }
    append_line(&event_dir().join(format!("{}.jsonl", today())), &e.to_string());
}

pub fn maintenance() -> Value { st(|s| s.g("maintenance").clone()) }
/// True when this user may not play right now (maintenance without whitelist).
pub fn blocked_by_maintenance(user_id: i64) -> bool {
    st(|s| { let m = s.g("maintenance"); m.gb("on") && !m.ga("whitelist").iter().any(|x| int(x) == user_id) })
}
/// The active ban of a user, if any (expired temporary bans are removed). {until, reason, by, at}
pub fn ban_of(user_id: i64) -> Option<Value> {
    let key = user_id.to_string();
    let b = st(|s| s.g("bans").g(&key).clone());
    if b.is_null() { return None; }
    if b.gi("until") != 0 && b.gi("until") < now_ms() {
        st(|s| { if let Some(m) = s.obj_mut("bans").as_object_mut() { m.shift_remove(&key); } });
        save();
        return None;
    }
    Some(b)
}
pub fn notices_override() -> Option<Value> { st(|s| { let n = s.g("notices"); if n.is_array() { Some(n.clone()) } else { None } }) }

/// Whether the website offers the APK. (on, message)
pub fn downloads_state() -> (bool, String) { st(|s| { let d = s.g("downloads"); if d.is_object() { (d.gb("on"), d.gt("message")) } else { (true, String::new()) } }) }
fn downloads_value() -> Value { let (on, message) = downloads_state(); json!({ "on": on, "message": message }) }

pub fn app_update_state() -> Value { st(|s| { let d = s.g("appUpdate"); if d.is_object() { d.clone() } else { json!({ "on": false, "message": "" }) } }) }
pub const APP_UPDATE_TEXT: &str = "A new version of My Turn is out! Tap Confirm to open the download page, then install the new app over this one: your account and progress stay.";
/// "Require the new app": the old APK (content version 3.0.x) gets the game's forced-update dialog at login.
pub fn old_app_must_update(res_version: &str) -> Option<String> {
    let u = app_update_state();
    if u.gb("on") && res_version.trim().starts_with("3.0.") { Some(if u.gb("message") { u.gt("message") } else { APP_UPDATE_TEXT.to_string() }) } else { None }
}

pub enum Gift { Unknown, Expired, Used, Ok { title: String, text: String, items: Vec<ItemGrant> } }
/// Gift code from the game's gift-code box (link.rs).
pub fn redeem_gift_code(code: &str, user_id: i64) -> Gift {
    let g = st(|s| s.g("giftCodes").g(code).clone());
    if g.is_null() { return Gift::Unknown; }
    if g.gi("expires") != 0 && g.gi("expires") < now_ms() { return Gift::Expired; }
    let used = g.ga("redeemed").iter().any(|x| int(x) == user_id) || (g.gi("maxUses") != 0 && g.ga("redeemed").len() as i64 >= g.gi("maxUses"));
    if used { return Gift::Used; }
    st(|s| s.obj_mut("giftCodes").obj_mut(code).arr_mut("redeemed").push(json!(user_id)));
    save();
    event("giftcode", user_id, json!({ "code": code }));
    Gift::Ok { title: g.gt("title"), text: g.gt("text"), items: g.ga("items").iter().map(ItemGrant::from_value).collect() }
}

fn kick(user_id: i64) {
    if let Some(s) = session_of(user_id) { s.user_id.set(0); s.destroy(); }
}

// ---- statistics
fn read_events(days: i64) -> Vec<Value> {
    let mut out = vec![];
    for i in (0..days).rev() {
        let f = event_dir().join(format!("{}.jsonl", &iso_of_ms(now_ms() - i * 86_400_000)[..10]));
        let Ok(t) = std::fs::read_to_string(f) else { continue };
        for line in t.split('\n') { if line.is_empty() { continue; } if let Ok(v) = serde_json::from_str::<Value>(line) { out.push(v); } }
    }
    out
}

pub fn stats(days: i64) -> Value {
    let ev = read_events(days);
    #[derive(Default)]
    struct Day { active: std::collections::HashSet<i64>, logins: i64, new_accounts: i64, battles: i64, summons: i64, earned: i64, spent: i64 }
    let mut per_day: std::collections::BTreeMap<String, Day> = Default::default();
    let mut heroes: Vec<(String, i64, i64)> = vec![]; // id, played, won
    let mut modes = Obj::new();
    for e in &ev {
        let date = iso_of_ms(e.gi("t"))[..10].to_string();
        let x = per_day.entry(date).or_default();
        let u = e.gi("u");
        if u != 0 { x.active.insert(u); }
        match e.gs("type") {
            "login" => x.logins += 1,
            "account" => x.new_accounts += 1,
            "summon" => x.summons += { let c = e.gi("count"); if c != 0 { c } else { 1 } },
            "crystals" => { let n = e.gi("delta"); if n > 0 { x.earned += n } else { x.spent -= n } }
            "battle" => {
                x.battles += 1;
                modes.insert(e.gt("mode"), json!(modes.get(&e.gt("mode")).map(int).unwrap_or(0) + 1));
                for h in e.ga("heroes") {
                    let id = text(h);
                    let i = match heroes.iter().position(|r| r.0 == id) { Some(i) => i, None => { heroes.push((id, 0, 0)); heroes.len() - 1 } };
                    heroes[i].1 += 1;
                    if e.gb("won") { heroes[i].2 += 1; }
                }
            }
            _ => {}
        }
    }
    let name = |id: &str| -> String {
        let key = rows("Cfg_Hero_Json").into_iter().find(|h| h.gt("hero_id") == id).map(|h| h.gt("hero_name_language")).unwrap_or_default();
        let n = text(row("Cfg_Language_Json", &key).g("en"));
        if n.is_empty() { id.to_string() } else { n }
    };
    let active_users: std::collections::HashSet<i64> = ev.iter().map(|e| e.gi("u")).filter(|u| *u != 0).collect();
    let mut hv: Vec<Value> = heroes.iter().map(|(id, played, won)| json!({ "id": num(&Value::from(id.as_str())) as i64, "name": name(id), "played": played,
        "winRate": if *played != 0 { *won as f64 / *played as f64 } else { 0.0 } })).collect();
    hv.sort_by(|a, b| b.gi("played").cmp(&a.gi("played")));
    json!({
        "days": per_day.iter().map(|(date, x)| json!({ "date": date, "active": x.active.len(), "logins": x.logins, "newAccounts": x.new_accounts, "battles": x.battles,
            "summons": x.summons, "crystalsEarned": x.earned, "crystalsSpent": x.spent })).collect::<Vec<_>>(),
        "activeUsers": active_users.len(), "modes": Value::Object(modes), "heroes": hv,
    })
}

fn player_summary(p: &Value) -> Value {
    let item = |id: i64| p.ga("items").iter().find(|i| i.gi("itemid") == id).map(|i| i.gi("itemnum")).unwrap_or(0);
    let uid = p.gi("userId");
    json!({
        "userId": uid, "nickname": p.gt("nickname"), "level": p.g("playerLv"), "createdAt": p.g("createdAt"), "lastLogin": p.g("lastLoginDate"), "loginDays": p.g("loginDays"),
        "gold": item(120600), "crystals": item(120601), "heroes": p.ga("roles").len(), "online": session_of(uid).is_some(),
        "penumbra": penumbra_of(uid), "ban": ban_of(uid), "mails": p.ga("mails").len(),
        "badge": badge_of(uid, Some(p)), "badgeSet": p.gt("badge"),
    })
}

// ---- roles
#[derive(Clone)]
enum Who { Ok { by: String, role: String }, Denied(String) }

/// Badge of a game account from the game staff role of its linked Penumbra account (names.rs).
fn staff_badge(user_id: i64) -> Option<String> {
    let pid = penumbra_of(user_id)?;
    if config().admin_penumbra_ids.contains(&pid) { return Some("developer".into()); }
    let r = st(|s| s.g("staff").g(&pid.to_string()).gt("role"));
    match r.as_str() { "admin" => Some("developer".into()), "moderator" => Some("moderator".into()), _ => None }
}

/// Game staff role of a Penumbra user, or None. For the account page's staff button.
pub fn staff_role(u: &crate::link::PenUser) -> Value {
    if u.role == "admin" || config().admin_penumbra_ids.contains(&u.id) { return json!("owner"); }
    let r = st(|s| s.g("staff").g(&u.id.to_string()).g("role").clone());
    if r.is_null() { Value::Null } else { r }
}

fn ct_eq(a: &[u8], b: &[u8]) -> bool { a.len() == b.len() && a.iter().zip(b).fold(0u8, |acc, (x, y)| acc | (x ^ y)) == 0 }

async fn authorize(req: &Req) -> Option<Who> {
    let h = req.header("authorization");
    let token = h.strip_prefix("Bearer ").map(|t| t.trim().to_string()).unwrap_or_default();
    if token.is_empty() { return None; }
    let static_token = std::env::var("MT_ADMIN_TOKEN").unwrap_or_default();
    if static_token.len() >= 24 && ct_eq(token.as_bytes(), static_token.as_bytes()) { return Some(Who::Ok { by: "local-token".into(), role: "owner".into() }); }
    if let Some((w, until)) = AUTH_CACHE.with(|c| c.borrow().get(&token).cloned()) { if until > now_ms() { return Some(w); } }
    let u = penumbra_user(&token).await?;
    let by = format!("{}#{}", u.username, u.id);
    let staff_role = st(|s| s.g("staff").g(&u.id.to_string()).gt("role"));
    let who = if u.role == "admin" || config().admin_penumbra_ids.contains(&u.id) { Who::Ok { by, role: "owner".into() } }
        else if !staff_role.is_empty() { Who::Ok { by, role: staff_role } }
        else { Who::Denied(format!("{} (Penumbra id {}) is not on the staff list. An admin can add this id on the Staff page.", u.username, u.id)) };
    AUTH_CACHE.with(|c| c.borrow_mut().insert(token, (who.clone(), now_ms() + 60_000))); // short: role changes apply within a minute
    Some(who)
}

fn items_of(v: &Value) -> Vec<ItemGrant> {
    v.as_array().map(|a| a.as_slice()).unwrap_or(&[]).iter().map(|x| ItemGrant { item_id: x.gi("itemId"), num: x.gi("num") })
        .filter(|x| x.item_id > 0 && x.num > 0 && x.num <= 1_000_000 && !row("Cfg_Item_Json", x.item_id).is_null()).collect()
}
fn items_json(v: &[ItemGrant]) -> Value { json!(v.iter().map(|g| json!({ "itemId": g.item_id, "num": g.num })).collect::<Vec<_>>()) }

fn item_type_name(t: i64) -> String {
    match t {
        3 => "Hero card", 5 => "Gear card", 6 => "Battle item", 7 => "Currency / resource", 8 => "Skin", 9 => "Cheese", 10 => "Emote", 12 => "Soul Prism",
        14 => "Card back", 15 => "Monument", 16 => "Card frame", 17 => "Portrait", 18 => "Portrait frame", 20 => "Madust", 21 => "Random box",
        22 => "Cosmic box", 23 => "Pack", 24 => "Choice box (player picks a card)", _ => return format!("Type {t}"),
    }.to_string()
}
fn strip_tags(s: &str) -> String {
    let mut out = String::new();
    let mut in_tag = false;
    for c in s.chars() { match c { '<' => in_tag = true, '>' if in_tag => in_tag = false, _ if !in_tag => out.push(c), _ => {} } }
    out.split_whitespace().collect::<Vec<_>>().join(" ")
}
/// Item lookup for staff: every Cfg_Item with its English name, a type label, its hero, the description, and whether it was released.
fn item_catalog() -> Rc<Vec<Value>> {
    if let Some(c) = ITEM_CACHE.with(|c| c.borrow().clone()) { return c; }
    let en = |k: &str| strip_tags(&text(row("Cfg_Language_Json", k).g("en")));
    let hero_name = |id: i64| {
        let h = row("Cfg_Hero_Json", id);
        let (who, cls) = (en(&h.gt("hero_name1_language")), en(&h.gt("hero_name_language")));
        if !who.is_empty() && !cls.is_empty() && who != cls { format!("{who} ({cls})") } else if !who.is_empty() { who } else { cls }
    };
    let skin_hero: HashMap<i64, i64> = rows("Cfg_HeroSkin_Json").iter().map(|r| (r.gi("itemId"), r.gi("heroId"))).collect();
    let now = now_sec();
    let mut v: Vec<Value> = rows("Cfg_Item_Json").iter().map(|r| {
        let ty = r.gi("itemType");
        let hero = if ty == 3 || ty == 12 { hero_name(r.gi("para1")) } else if ty == 8 { hero_name(skin_hero.get(&r.gi("itemId")).copied().unwrap_or(0)) } else { String::new() };
        let name = en(&r.gt("itemName_language"));
        json!({ "id": r.g("itemId"), "name": if name.is_empty() { format!("#{}", r.gt("itemId")) } else { name }, "type": ty, "typeName": item_type_name(ty), "hero": hero,
            "desc": en(&r.gt("itemDesc_language")).chars().take(160).collect::<String>(), "released": r.gi("beginDate") <= now })
    }).collect();
    v.sort_by_key(|x| x.gi("id"));
    let rc = Rc::new(v);
    ITEM_CACHE.with(|c| *c.borrow_mut() = Some(rc.clone()));
    rc
}

struct Ctx<'a> { by: &'a str, role: &'a str, body: Value, req: &'a Req }
impl Ctx<'_> { fn q(&self, k: &str) -> String { self.req.query(k).unwrap_or_default() } fn qn(&self, k: &str) -> i64 { num(&Value::from(self.q(k))) as i64 } }

fn clip(s: &str, max: usize) -> String { s.chars().take(max).collect() }
fn err(m: &str) -> Value { json!({ "error": m }) }
fn rand_hex(n: usize) -> String { let mut b = vec![0u8; n]; rand::thread_rng().fill_bytes(&mut b); b.iter().map(|x| format!("{x:02X}")).collect() }

/// Run a route; None = no such route.
fn route(key: &str, c: &Ctx) -> Option<Value> {
    let body = &c.body;
    Some(match key {
        "GET /api/overview" => {
            let acc = account_stats();
            json!({ "online": sessions().iter().filter(|s| s.user_id.get() != 0).count(), "accounts": acc.g("accounts"), "devices": acc.g("devices"), "linked": acc.g("linked"), "sessions": acc.g("sessions"),
                "maintenance": maintenance(), "bans": st(|s| s.g("bans").as_object().map(|o| o.len()).unwrap_or(0)), "battles": list_battles().len(),
                "uptime": START.elapsed().as_secs(), "downloads": downloads_value(), "appUpdate": app_update_state(), "saves": player_count() })
        }
        // battles in progress with the players' nicknames (AI opponents are 0)
        "GET /api/battles" => json!(list_battles().into_iter().map(|mut b| {
            let names: Vec<Value> = b.ga("players").iter().map(|u| { let u = int(u); json!(if u != 0 { load_player(u).map(|p| p.gt("nickname")).unwrap_or_default() } else { "AI".to_string() }) }).collect();
            b.put("names", names);
            b
        }).collect::<Vec<_>>()),
        "GET /api/online" => json!(sessions().iter().filter(|s| s.user_id.get() != 0).map(|s| json!({ "userId": s.user_id.get(), "ip": s.ip, "nickname": load_player(s.user_id.get()).map(|p| p.gt("nickname")).unwrap_or_default() })).collect::<Vec<_>>()),
        "GET /api/players" => {
            let term = c.q("q").trim().to_lowercase();
            let mut list: Vec<Value> = all_players().into_iter().filter(|p| term.is_empty() || p.gt("userId") == term || p.gt("nickname").to_lowercase().contains(&term)).collect();
            list.sort_by(|a, b| b.gt("lastLoginDate").cmp(&a.gt("lastLoginDate")).then(b.gi("userId").cmp(&a.gi("userId"))));
            let limit = { let l = c.qn("limit"); if l != 0 { l } else { 200 } }.min(1000) as usize;
            json!({ "total": list.len(), "players": list.iter().take(limit).map(player_summary).collect::<Vec<_>>() })
        }
        "GET /api/player" => {
            let Some(p) = load_player(c.qn("id")) else { return Some(err("not found")) };
            // with the hero: "Alvis (Squire)" for the hero card "Squire"
            let label = |name: &str, hero: &str| if hero.is_empty() || name.contains(hero) { name.to_string() } else if hero.contains(name) { hero.to_string() } else { format!("{name} · {hero}") };
            let names: HashMap<i64, String> = item_catalog().iter().map(|i| (i.gi("id"), label(i.gs("name"), i.gs("hero")))).collect();
            let mut out = player_summary(&p);
            out.put("items", p.ga("items").iter().map(|i| { let mut x = i.clone(); x.put("name", names.get(&i.gi("itemid")).cloned().unwrap_or_default()); x }).collect::<Vec<_>>());
            out.put("roles", p.ga("roles").iter().map(|r| json!({ "id": r.g("rolecfgid"), "lv": r.g("rolelv") })).collect::<Vec<_>>());
            out.put("social", social_summary(p.gi("userId")));
            out
        }
        "POST /api/mail" => {
            let title = clip(&body.gt("title"), 80);
            let text = clip(&body.gt("text"), 2000);
            if title.is_empty() { return Some(err("title missing")); }
            let att = items_of(body.g("items"));
            let targets: Vec<Value> = if body.g("to").as_str() == Some("all") { all_players() } else { load_player(body.gi("to")).into_iter().collect() };
            for mut p in targets.clone() { send_mail_default(&mut p, &title, &text, &att); save_player(&p); }
            audit(c.by, "mail", json!({ "to": body.g("to"), "title": title, "items": items_json(&att), "count": targets.len() }));
            json!({ "sent": targets.len() })
        }
        "POST /api/ban" => {
            let id = body.gi("userId");
            if load_player(id).is_none() { return Some(err("no such player")); }
            let hours = body.gi("hours");
            if c.role == "moderator" && (hours <= 0 || hours > MOD_MAX_BAN_HOURS) { return Some(err(&format!("moderators can ban for 1 to {MOD_MAX_BAN_HOURS} hours"))); }
            st(|s| s.obj_mut("bans").put(&id.to_string(), json!({ "until": if hours > 0 { now_ms() + hours * 3_600_000 } else { 0 }, "reason": clip(&body.gt("reason"), 200), "by": c.by, "at": now_ms() })));
            save();
            end_sessions(id);
            kick(id);
            audit(c.by, "ban", json!({ "userId": id, "hours": if hours != 0 { json!(hours) } else { json!("permanent") }, "reason": body.g("reason") }));
            json!({ "ok": true })
        }
        // Delete a save (admins): kicked, archived to data/deleted/, devices/Penumbra link/sessions forgotten.
        "POST /api/player/delete" => {
            let id = body.gi("userId");
            let Some(p) = load_player(id) else { return Some(err("no such player")) };
            if body.gi("confirm") != id { return Some(err("confirmation does not match the user id")); }
            end_sessions(id);
            kick(id);
            forget_user(id);
            st(|s| { if let Some(m) = s.obj_mut("bans").as_object_mut() { m.shift_remove(&id.to_string()); } });
            save();
            let where_ = archive_player(id);
            audit(c.by, "delete-save", json!({ "userId": id, "nickname": p.g("nickname"), "archived": where_.and_then(|w| w.file_name().map(|n| n.to_string_lossy().to_string())) }));
            json!({ "ok": true })
        }
        "POST /api/downloads" => {
            let d = json!({ "on": body.gb("on"), "message": clip(&body.gt("message"), 300) });
            st(|s| s.put("downloads", d.clone()));
            save();
            audit(c.by, "downloads", d.clone());
            d
        }
        "POST /api/app-update" => {
            let d = json!({ "on": body.gb("on"), "message": clip(&body.gt("message"), 300) });
            st(|s| s.put("appUpdate", d.clone()));
            save();
            audit(c.by, "app-update", d.clone());
            d
        }
        "POST /api/unban" => {
            st(|s| { if let Some(m) = s.obj_mut("bans").as_object_mut() { m.shift_remove(&body.gi("userId").to_string()); } });
            save();
            audit(c.by, "unban", json!({ "userId": body.gi("userId") }));
            json!({ "ok": true })
        }
        "GET /api/bans" => json!(st(|s| s.g("bans").as_object().cloned().unwrap_or_default()).iter().map(|(id, b)| {
            let mut x = json!({ "userId": num(&Value::from(id.as_str())) as i64, "nickname": load_player(num(&Value::from(id.as_str())) as i64).map(|p| p.gt("nickname")).unwrap_or_default() });
            if let Some(m) = b.as_object() { for (k, v) in m { x.put(k, v.clone()); } }
            x
        }).collect::<Vec<_>>()),
        // Test accounts: every released hero card, gear card and battle item the save does not have yet.
        "POST /api/player/unlock-all" => {
            let Some(mut p) = load_player(body.gi("userId")) else { return Some(err("not found")) };
            let now = now_sec();
            let heroes: std::collections::HashSet<i64> = p.ga("roles").iter().map(|r| r.gi("rolecfgid")).collect();
            let gear: std::collections::HashSet<i64> = p.ga("equips").iter().map(|e| e.gi("equipId")).collect();
            let mut want: Vec<ItemGrant> = vec![];
            for r in rows("Cfg_Item_Json") {
                let ty = r.gi("itemType");
                if ![3, 5, 6].contains(&ty) || r.gi("beginDate") > now { continue; }
                let owned = match ty { 3 => heroes.contains(&r.gi("para1")), 5 => gear.contains(&r.gi("para1")),
                    _ => p.ga("items").iter().any(|i| i.gi("itemid") == r.gi("itemId") && i.gi("itemnum") > 0) };
                if !owned { want.push(ItemGrant { item_id: r.gi("itemId"), num: 1 }); }
            }
            grant(&mut p, &want);
            p.put("tester", true);
            save_player(&p);
            forget_badge(p.gi("userId")); // a tester save wears the Tester badge unless set otherwise
            kick(p.gi("userId")); // the client reloads the save at its next login
            audit(c.by, "unlock-all", json!({ "userId": p.g("userId"), "items": want.len() }));
            json!({ "granted": want.len() })
        }
        // Name badge next to the player's name in the game. '' = automatic, 'none' = hidden.
        "POST /api/player/badge" => {
            let Some(mut p) = load_player(body.gi("userId")) else { return Some(err("not found")) };
            let b = body.gt("badge");
            if !b.is_empty() && b != "none" && !BADGES.contains(&b.as_str()) { return Some(err(&format!("badge must be {}, none or empty", BADGES.join(", ")))); }
            if !b.is_empty() { p.put("badge", b.as_str()); } else if let Some(m) = p.as_object_mut() { m.shift_remove("badge"); }
            save_player(&p);
            forget_badge(p.gi("userId"));
            kick(p.gi("userId")); // a fresh login shows it everywhere
            audit(c.by, "badge", json!({ "userId": p.g("userId"), "badge": if b.is_empty() { "auto".to_string() } else { b.clone() } }));
            json!({ "ok": true, "badge": badge_of(p.gi("userId"), Some(&p)) })
        }
        "POST /api/kick" => { kick(body.gi("userId")); audit(c.by, "kick", json!({ "userId": body.gi("userId") })); json!({ "ok": true }) }
        "POST /api/maintenance" => {
            let m = st(|s| {
                let m = s.obj_mut("maintenance");
                m.put("on", body.gb("on"));
                if body.has("message") { m.put("message", clip(&body.gt("message"), 500)); } else if !m.has("message") { m.put("message", ""); }
                if body.g("whitelist").is_array() { m.put("whitelist", body.ga("whitelist").iter().map(int).filter(|x| *x != 0).collect::<Vec<_>>()); }
                m.clone()
            });
            save();
            if m.gb("on") {
                for s in sessions() { let u = s.user_id.get(); if u != 0 && !m.ga("whitelist").iter().any(|x| int(x) == u) { kick(u); } }
            }
            audit(c.by, "maintenance", json!({ "on": m.g("on"), "message": m.g("message"), "whitelist": m.g("whitelist") }));
            m
        }
        "GET /api/giftcodes" => json!(st(|s| s.g("giftCodes").as_object().cloned().unwrap_or_default()).iter().map(|(code, g)| {
            let mut x = json!({ "code": code });
            if let Some(m) = g.as_object() { for (k, v) in m { x.put(k, v.clone()); } }
            x.put("redeemed", g.ga("redeemed").len());
            x
        }).collect::<Vec<_>>()),
        "POST /api/giftcodes" => {
            let cleaned: String = body.gt("code").to_uppercase().chars().filter(|c| c.is_ascii_uppercase() || c.is_ascii_digit()).collect();
            let code = clip(&if cleaned.is_empty() { rand_hex(5) } else { cleaned }, 20);
            let att = items_of(body.g("items"));
            if att.is_empty() { return Some(err("no valid items")); }
            let title = if body.has("title") { clip(&body.gt("title"), 80) } else { "Gift".to_string() };
            st(|s| s.obj_mut("giftCodes").put(&code, json!({ "title": title, "text": clip(&body.gt("text"), 1000), "items": items_json(&att), "maxUses": body.gi("maxUses"),
                "expires": if body.gi("days") != 0 { now_ms() + body.gi("days") * 86_400_000 } else { 0 }, "redeemed": [], "by": c.by, "at": now_ms() })));
            save();
            audit(c.by, "giftcode", json!({ "code": code, "items": items_json(&att), "maxUses": body.gi("maxUses"), "days": body.gi("days") }));
            json!({ "code": code })
        }
        "POST /api/giftcodes/delete" => {
            st(|s| { if let Some(m) = s.obj_mut("giftCodes").as_object_mut() { m.shift_remove(&body.gt("code")); } });
            save();
            audit(c.by, "giftcode-delete", json!({ "code": body.g("code") }));
            json!({ "ok": true })
        }
        // News: the admin list replaces content/notices.json while set; reset = back to the file.
        "GET /api/notices" => json!({ "custom": notices_override().is_some(), "notices": notices_override().unwrap_or_else(|| json!(file_notices())) }),
        "POST /api/notices" => {
            let list: Option<Vec<Value>> = body.g("notices").as_array().map(|a| a.iter().take(20).map(clean_notice).collect());
            let n = list.as_ref().map(|l| l.len()).unwrap_or(0);
            st(|s| { match list { Some(l) => s.put("notices", l), None => { if let Some(m) = s.as_object_mut() { m.shift_remove("notices"); } } } });
            save();
            audit(c.by, "notices", json!({ "count": n }));
            json!({ "ok": true })
        }
        "GET /api/stats" => stats({ let d = c.qn("days"); if d != 0 { d } else { 7 } }.clamp(1, 90)),
        "GET /api/audit" => {
            let t = std::fs::read_to_string(audit_file()).unwrap_or_default();
            let lines: Vec<&str> = t.trim().split('\n').filter(|l| !l.is_empty()).collect();
            let skip = lines.len().saturating_sub(200);
            json!(lines.iter().skip(skip).rev().filter_map(|l| serde_json::from_str::<Value>(l).ok()).collect::<Vec<_>>())
        }
        "GET /api/items" => json!(&*item_catalog()),
        "GET /api/me" => json!({ "by": c.by, "role": c.role }),
        "GET /api/staff" => {
            let mut v: Vec<Value> = st(|s| s.g("staff").as_object().cloned().unwrap_or_default()).iter().map(|(id, x)| { let mut o = json!({ "id": id }); if let Some(m) = x.as_object() { for (k, v) in m { o.put(k, v.clone()); } } o }).collect();
            for id in &config().admin_penumbra_ids { v.push(json!({ "id": id.to_string(), "role": "owner", "name": "(MT_ADMIN_PENUMBRA_IDS)", "by": "config", "at": 0 })); }
            json!(v)
        }
        "POST /api/staff" => {
            let id = { let n = body.gi("id"); if n != 0 { n.to_string() } else { String::new() } };
            let r = body.gt("role");
            if id.is_empty() { return Some(err("Penumbra user id missing")); }
            if r == "admin" || r == "moderator" { st(|s| s.obj_mut("staff").put(&id, json!({ "role": r, "name": clip(&body.gt("name"), 60), "by": c.by, "at": now_ms() }))); }
            else if r.is_empty() { st(|s| { if let Some(m) = s.obj_mut("staff").as_object_mut() { m.shift_remove(&id); } }); }
            else { return Some(err("role must be admin, moderator or empty")); }
            save();
            AUTH_CACHE.with(|a| a.borrow_mut().clear());
            set_staff_badge_lookup(staff_badge); // clears the badge cache
            audit(c.by, "staff", json!({ "id": id, "role": if r.is_empty() { "removed".to_string() } else { r.clone() }, "name": body.g("name") }));
            json!({ "ok": true })
        }
        "GET /api/events" => {
            let user = c.qn("userId");
            let ty = c.q("type");
            let days = { let d = c.qn("days"); if d != 0 { d } else { 1 } }.clamp(1, 30);
            let mut v: Vec<Value> = read_events(days).into_iter().filter(|e| (user == 0 || e.gi("u") == user) && (ty.is_empty() || e.gs("type") == ty)).collect();
            let skip = v.len().saturating_sub(500);
            v.drain(0..skip);
            v.reverse();
            json!(v)
        }
        "GET /api/comments" => {
            let card = c.qn("cardId");
            let mut v = list_comments(if card != 0 { Some(card) } else { None });
            v.sort_by(|a, b| b.gi("publishTime").cmp(&a.gi("publishTime")));
            json!(v.into_iter().take(300).map(|mut x| { let n = load_player(x.gi("userId")).map(|p| p.gt("nickname")).unwrap_or_default(); x.put("nickname", n); x }).collect::<Vec<_>>())
        }
        "POST /api/comments/delete" => {
            let ok = remove_comment(body.gi("commentId"));
            audit(c.by, "comment-delete", json!({ "commentId": body.gi("commentId") }));
            if ok { json!({ "ok": ok }) } else { err("no such comment") }
        }
        // Circle moderation
        "GET /api/circle" => { let u = c.qn("userId"); json!(list_tweets(u)) }
        // guilds: moderators list and edit (name / description), the owner also disbands and grants guild cheese
        "GET /api/guilds" => guild::admin_list(),
        "POST /api/guilds/edit" => {
            let r = guild::admin_edit(body.gi("id"), if body.has("name") { Some(body.gt("name")) } else { None }, if body.has("desc") { Some(body.gt("desc")) } else { None });
            if r.gb("ok") { audit(c.by, "guild-edit", json!({ "id": body.g("id"), "name": body.g("name"), "desc": body.g("desc") })); }
            r
        }
        "POST /api/guilds/disband" => {
            let r = guild::admin_disband(body.gi("id"));
            if r.gb("ok") { audit(c.by, "guild-disband", json!({ "id": body.g("id") })); }
            r
        }
        "POST /api/guilds/cheese" => {
            let r = guild::admin_cheese(body.gi("id"), body.gi("amount"), body.gi("userId"));
            if r.gb("ok") { audit(c.by, "guild-cheese", json!({ "id": body.g("id"), "amount": body.g("amount"), "userId": body.g("userId") })); }
            r
        }
        "POST /api/circle/delete" => {
            let ok = remove_tweet(&body.gt("tweetId"));
            audit(c.by, "circle-delete", json!({ "tweetId": body.g("tweetId") }));
            if ok { json!({ "ok": ok }) } else { err("no such post") }
        }
        "POST /api/circle/reply-delete" => {
            let ok = remove_reply(&body.gt("tweetId"), &body.gt("replyId"));
            audit(c.by, "circle-reply-delete", json!({ "tweetId": body.g("tweetId"), "replyId": body.g("replyId") }));
            if ok { json!({ "ok": ok }) } else { err("no such comment") }
        }
        // Saves detached by a player's link choice (account.rs). Restore = the same swap as the player's choice.
        "GET /api/detached" => {
            let mut v: Vec<Value> = detached_saves().as_object().cloned().unwrap_or_default().iter().map(|(id, d)| {
                let uid = num(&Value::from(id.as_str())) as i64;
                let current = account_of_penumbra(d.gi("penumbraId"));
                let mut x = json!({ "userId": uid, "nickname": load_player(uid).map(|p| p.gt("nickname")).unwrap_or_default() });
                if let Some(m) = d.as_object() { for (k, v) in m { x.put(k, v.clone()); } }
                x.put("current", current);
                x.put("currentNickname", current.and_then(load_player).map(|p| p.gt("nickname")).unwrap_or_default());
                x
            }).collect();
            v.sort_by(|a, b| b.gi("at").cmp(&a.gi("at")));
            json!(v)
        }
        "POST /api/detached/restore" => {
            let id = body.gi("userId");
            let d = detached_saves().g(&id.to_string()).clone();
            if d.is_null() || load_player(id).is_none() { return Some(err("not a detached save")); }
            let pid = d.gi("penumbraId");
            if let Some(owner) = penumbra_of(id) { if owner != pid { return Some(err(&format!("this save is linked to Penumbra {owner} now"))); } }
            let current = account_of_penumbra(pid);
            link_penumbra(pid, id);
            clear_detached(id);
            if let Some(cur) = current.filter(|c| *c != id) {
                for dev in devices_of_user(cur) { move_device(&dev, id); }
                mark_detached(cur, pid, &format!("admin {} restored {id}", c.by));
                if let Some(s) = session_of(cur) { s.destroy(); }
            }
            audit(c.by, "restore-save", json!({ "userId": id, "penumbraId": pid, "replaced": current }));
            json!({ "ok": true, "replaced": current })
        }
        "POST /api/backup" => { let w = backup_now(); audit(c.by, "backup", json!({ "where": w })); json!({ "ok": true }) }
        _ => return None,
    })
}

fn file_notices() -> Vec<Value> {
    std::fs::read_to_string(config().content_dir.join("notices.json")).ok().and_then(|t| serde_json::from_str::<Value>(&t).ok()).and_then(|v| v.as_array().cloned()).unwrap_or_default()
}
/// One notice as the client reads it: these keys only, strings, dates as unix seconds.
fn clean_notice(x: &Value) -> Value {
    let mut out = json!({});
    for (k, max) in [("ty", 8usize), ("title", 120), ("content", 6000), ("startDate", 12), ("endDate", 12), ("image", 600)] { out.put(k, clip(&x.gt(k), max)); }
    if out.gs("ty").is_empty() { out.put("ty", "1"); }
    for k in ["startDate", "endDate"] { let v = out.gf(k).floor().max(0.0) as i64; out.put(k, v.to_string()); }
    if out.gs("endDate") == "0" { out.put("endDate", "4102444800"); } // no end
    out
}

fn json_res(status: u16, body: &Value) -> Res {
    Res::json(status, body).header("Cache-Control", "no-store").header("X-Content-Type-Options", "nosniff")
}
fn page_path() -> PathBuf { config().repo_root.join("server-rs").join("admin").join("index.html") }
fn admin_dir() -> PathBuf {
    let a = std::path::Path::new(env!("CARGO_MANIFEST_DIR")).join("admin");
    if a.exists() { a } else { config().repo_root.join("server-rs").join("admin") }
}

/// Admin requests: served on the usercenter under /usercenter/admin/ and, for LAN use, on MT_ADMIN_PORT.
pub async fn handle_admin(req: Req) -> Res {
    let path = req.path().to_string();
    let p0 = path.strip_prefix("/usercenter/admin").or_else(|| path.strip_prefix("/admin")).unwrap_or(&path);
    let p = if p0.is_empty() { "/" } else { p0 }.to_string();
    if path == "/usercenter/admin" { // relative asset links need the trailing slash
        let q = req.url.split_once('?').map(|x| format!("?{}", x.1)).unwrap_or_default();
        return Res::new(301).header("Location", &format!("/usercenter/admin/{q}"));
    }
    if req.method == "GET" && (p == "/" || p == "/index.html") {
        let f = admin_dir().join("index.html");
        let _ = page_path();
        return match std::fs::read(&f) {
            Ok(b) => Res::new(200).header("Content-Type", "text/html; charset=utf-8").header("Cache-Control", "no-store").header("X-Frame-Options", "DENY")
                .header("Content-Security-Policy", "default-src 'self'; script-src 'self' 'unsafe-inline'; style-src 'self' 'unsafe-inline'; connect-src 'self' https://accounts.eclip5e.com; img-src 'self' data:; frame-ancestors 'none'").body(b),
            Err(_) => json_res(404, &err("not found")),
        };
    }
    if req.method == "GET" && p.starts_with("/assets/") {
        let name = &p["/assets/".len()..];
        let ext = name.rsplit('.').next().unwrap_or("");
        let valid = !name.is_empty() && name.chars().all(|c| c.is_ascii_lowercase() || c.is_ascii_digit() || c == '_' || c == '-' || c == '.') && matches!(ext, "png" | "webp" | "woff2") && !name.contains("..");
        if valid {
            let f = admin_dir().join("assets").join(name);
            if let Ok(meta) = std::fs::metadata(&f) {
                let ty = match ext { "png" => "image/png", "webp" => "image/webp", _ => "font/woff2" };
                return Res { status: 200, headers: vec![("Content-Type".into(), ty.into()), ("Cache-Control".into(), "public, max-age=86400".into()), ("X-Content-Type-Options".into(), "nosniff".into())],
                    body: Body::File { path: f, start: 0, end: meta.len().saturating_sub(1) } };
            }
        }
        return json_res(404, &err("not found"));
    }
    if req.method == "GET" && p == "/config" { return json_res(200, &json!({ "penumbraUrl": config().penumbra_url, "appId": config().penumbra_app_id })); }
    let key = format!("{} {}", req.method, p);
    // does the route exist? (the check runs the table with a dummy only after auth, so probe the key list)
    if !ROUTE_KEYS.contains(&key.as_str()) { return json_res(404, &err("not found")); }
    if req.body.len() > 256 * 1024 { return json_res(400, &err("bad JSON")); }
    let who = match authorize(&req).await { Some(w) => w, None => return json_res(401, &err("sign in with a staff account")) };
    let (by, role) = match who {
        Who::Denied(d) => return json_res(403, &json!({ "error": d, "denied": true })),
        Who::Ok { by, role } => (by, role),
    };
    if role == "moderator" && !MOD_ROUTES.contains(&key.as_str()) { return json_res(403, &err("admins only")); }
    let raw = req.body_text();
    let body: Value = if raw.is_empty() { json!({}) } else { match serde_json::from_str(&raw) { Ok(b) => b, Err(_) => return json_res(400, &err("bad JSON")) } };
    let ctx = Ctx { by: &by, role: &role, body, req: &req };
    match std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| route(&key, &ctx))) {
        Ok(Some(v)) => json_res(200, &v),
        Ok(None) => json_res(404, &err("not found")),
        Err(_) => { wwarn!("admin {p} panicked"); json_res(500, &err("server error")) }
    }
}

const ROUTE_KEYS: [&str; 52] = [
    "GET /api/overview", "GET /api/battles", "GET /api/online", "GET /api/players", "GET /api/player", "POST /api/mail", "POST /api/ban", "POST /api/player/delete",
    "POST /api/downloads", "POST /api/app-update", "POST /api/unban", "GET /api/bans", "POST /api/player/unlock-all", "POST /api/player/badge", "POST /api/kick",
    "POST /api/maintenance", "GET /api/giftcodes", "POST /api/giftcodes", "POST /api/giftcodes/delete", "GET /api/notices", "POST /api/notices", "GET /api/stats",
    "GET /api/audit", "GET /api/items", "GET /api/me", "GET /api/staff", "POST /api/staff", "GET /api/events", "GET /api/comments", "POST /api/comments/delete",
    "GET /api/circle", "GET /api/guilds", "POST /api/guilds/edit", "POST /api/guilds/disband", "POST /api/guilds/cheese", "POST /api/circle/delete",
    "POST /api/circle/reply-delete", "GET /api/detached", "POST /api/detached/restore", "POST /api/backup", "", "", "", "", "", "", "", "", "", "", "", "",
];

pub fn start_admin() {
    set_staff_badge_lookup(staff_badge);
    LazyLock::force(&START);
    let port = config().admin_port;
    if port == 0 { return; }
    let bind = std::env::var("MT_ADMIN_BIND").unwrap_or_else(|_| "127.0.0.1".into());
    let handler: crate::http::HttpHandler = Rc::new(|req| Box::pin(handle_admin(req)));
    spawn(async move { crate::http::serve(&bind, port, "admin", handler).await; });
}
