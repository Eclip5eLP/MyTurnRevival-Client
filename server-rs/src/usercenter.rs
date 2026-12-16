//! HTTP "usercenter": what mtlogin.feiyuapi.com:10819/usercenter/* used to answer (formats in docs/PROTOCOL.md §1).
use crate::account::account_api;
use crate::accounts::{device_account, new_session};
use crate::admin::{ban_of, blocked_by_maintenance, handle_admin, maintenance, notices_override, old_app_must_update};
use crate::config::config;
use crate::download::handle_download;
use crate::http::{client_ip, parse_form, Req, Res};
use crate::jx::*;
use crate::link::receive_cd_key;
use crate::linkwindow::{device_link_state, new_device_link_token};
use crate::live::live_now;
use crate::pay::pay_with_crystals;
use crate::schedule::schedule_text;
use crate::util::*;
use crate::{wgame, whttp, wwarn};
use regex::Regex;
use serde_json::{json, Value};
use std::cell::RefCell;
use std::collections::HashMap;
use std::rc::Rc;

const WEB_API: [&str; 7] = ["webConfig", "globalStats", "account", "linkCode", "linkConfirm", "linkResolve", "downloadState"];

thread_local! { static LOGIN_HITS: RefCell<HashMap<String, Vec<i64>>> = RefCell::new(HashMap::new()); }

/// loginWeb creates accounts: at most 20 calls per minute per address.
fn allow_login(ip: &str) -> bool {
    let now = now_ms();
    LOGIN_HITS.with(|h| {
        let mut h = h.borrow_mut();
        let hits = h.entry(ip.to_string()).or_default();
        hits.retain(|t| now - *t < 60_000);
        hits.push(now);
        let n = hits.len();
        if h.len() > 10_000 { h.clear(); }
        n <= 20
    })
}

/// content/notices.json, re-read on every request so notices can change without a restart.
fn read_notices() -> Value {
    std::fs::read_to_string(config().content_dir.join("notices.json")).ok().and_then(|t| serde_json::from_str(&t).ok()).unwrap_or_else(|| json!([]))
}

/// The client's JSON is hand-built without escaping, so values such as `debugInfo` can contain raw newlines or quotes. Parse strictly
/// first, then with control characters escaped, then by extracting "key":value pairs with a regex.
pub fn lenient_json(text: &str) -> Value {
    if let Ok(v) = serde_json::from_str::<Value>(text) { return v; }
    let escaped: String = text.chars().map(|c| if (c as u32) < 0x20 { format!("\\u{:04x}", c as u32) } else { c.to_string() }).collect();
    if let Ok(v) = serde_json::from_str::<Value>(&escaped) { return v; }
    let re = Regex::new(r#""([A-Za-z_][A-Za-z0-9_]*)"\s*:\s*(?:"((?:[^"\\]|\\.)*?)"(?:\s*[,}]\s*(?:"[A-Za-z_]|$))|(-?\d+(?:\.\d+)?|true|false|null))"#).unwrap();
    let mut out = serde_json::Map::new();
    let mut pos = 0;
    while pos <= text.len() {
        let Some(c) = re.captures_at(text, pos) else { break };
        let whole = c.get(0).unwrap();
        let key = c.get(1).unwrap().as_str().to_string();
        if let Some(s) = c.get(2) { out.insert(key, Value::from(s.as_str())); pos = s.end() + 1; }
        else if let Some(n) = c.get(3) { out.insert(key, serde_json::from_str(n.as_str()).unwrap_or(Value::Null)); pos = whole.end(); }
        else { pos = whole.end(); }
        if whole.end() == whole.start() { pos += 1; }
    }
    Value::Object(out)
}

/// Client posts form-urlencoded `data=<json>`. Accept raw JSON too (handy for curl tests).
fn parse_body(raw: &str, content_type: &str) -> Value {
    if content_type.contains("application/json") { return lenient_json(raw); }
    match parse_form(raw).into_iter().find(|(k, _)| k == "data") {
        Some((_, d)) if !d.is_empty() => lenient_json(&d),
        _ => json!({}),
    }
}

fn first_text(req: &Value, keys: &[&str]) -> String {
    for k in keys { let v = req.g(k); if truthy(v) { return text(v); } }
    String::new()
}

fn handler(name: &str, req: &Value, ip: &str, hint: &crate::cluster::RegionHint) -> Option<Value> {
    Some(match name {
        "getSvrList" => json!({
            "svrlist": [{ "serverId": config().server_id, "name": config().server_name, "status": config().server_status, "svrOpenDate": "2026-11-25" }],
            "iswhitelist": 0, "hideweb": 0, "debugInfo": 1, "obbUrl": config().obb_url, "isLog": 1,
        }),
        "loginWeb" => {
            // Guest account of this device (accounts.rs) + a fresh session token the TCP login must present.
            let key = first_text(req, &["uuid", "phoneUuid"]);
            if key.is_empty() { return Some(json!({ "code": 1, "desct": "no device id", "descc": "" })); }
            let user_id = device_account(&key);
            // maintenance and bans: refused here with a message; the TCP login checks again
            let ban = ban_of(user_id);
            if ban.is_some() || blocked_by_maintenance(user_id) {
                let text = match &ban {
                    Some(b) => format!("This account is suspended{}.{}",
                        if b.gi("until") != 0 { format!(" until {} UTC", iso_of_ms(b.gi("until"))[..16].replace('T', " ")) } else { String::new() },
                        if truthy(b.g("reason")) { format!(" Reason: {}", b.gt("reason")) } else { String::new() }),
                    None => { let m = maintenance().gt("message"); if m.is_empty() { "The server is under maintenance. Please try again later.".to_string() } else { m } }
                };
                return Some(json!({ "code": 20, "desct": if ban.is_some() { "Account suspended" } else { "Maintenance" }, "descc": text, "maintainUrl": config().maintain_url, "maintainImgUrl": "" }));
            }
            // the old APK while "Require the new app" is on: the client's forced-update dialog, Confirm opens the download page
            if let Some(u) = old_app_must_update(&text(req.g("resVersion"))) {
                let base = format!("{}/", config().app_url.trim_end_matches('/'));
                return Some(json!({ "code": 30, "desct": "Update required", "descc": u, "maintainUrl": format!("{base}download.html"), "maintainImgUrl": "" }));
            }
            // with regional nodes (cluster.rs) the client is sent to the one nearest to it: its address, and its WebSocket URL for the production relay
            let place = crate::cluster::place_login(hint);
            let (game_ip, game_port) = match &place { Some(p) => (p.ip.clone(), p.port), None => (config().public_game_host.clone(), config().public_game_port) };
            let mut out = json!({
                "code": config().server_status, "desct": "", "descc": "", "ip": game_ip, "port": game_port, "userId": user_id,
                "loginTime": now_sec(), "loginToken": new_session(user_id), "appUrl": config().app_url, "resVersion": config().res_version, "resUrl": config().res_url,
                "payNotifyUrl": "", "serverID": config().server_id, "serverName": config().server_name, "localIp": game_ip,
                "maintainUrl": config().maintain_url, "maintainImgUrl": "",
                // event / Season Pass dates for the port's config
                "schedule": schedule_text(live_now()),
            });
            if let Some(p) = place { if !p.ws_url.is_empty() { out.put("wsUrl", p.ws_url.clone()); } wgame!("loginWeb: user {user_id} sent to node {}", p.node); }
            out
        }
        // The login screen's Link Account button (linkwindow.rs): link a device before it has played (no guest save is made).
        "preLink" => {
            let key = first_text(req, &["uuid", "phoneUuid"]); // the same key as loginWeb
            if key.is_empty() { return Some(json!({ "code": 1, "url": "", "token": "" })); }
            let token = new_device_link_token(&key);
            json!({ "code": 0, "token": token, "url": format!("{}/account.html#link={token}", config().app_url.trim_end_matches('/')) })
        }
        "preLinkState" => device_link_state(&text(req.g("token"))),
        // NoticeModel.ParseNotice: the body is a bare JSON array of {ty, title, content, startDate, endDate, image}, all strings.
        "getNewNotify" => notices_override().unwrap_or_else(read_notices),
        // gift-code box: Penumbra link codes and admin gift codes (link.rs)
        "receiveCdKey" => receive_cd_key(req, ip),
        "log" => json!({ "code": 1 }),
        // Crystal payments from the patched client: see pay.rs.
        "pay" => pay_with_crystals(req, ip),
        _ => return None,
    })
}

fn redact(s: &str) -> String {
    thread_local! { static RES: Vec<(Regex, &'static str)> = vec![
        (Regex::new(r#""loginToken":"[^"]*""#).unwrap(), r#""loginToken":"***""#), (Regex::new(r#""token":"[^"]*""#).unwrap(), r#""token":"***""#),
        (Regex::new(r#"#link=[^"]*"#).unwrap(), "#link=***"), (Regex::new(r#""schedule":"[^"]*""#).unwrap(), r#""schedule":"...""#)]; }
    RES.with(|r| { let mut o = s.to_string(); for (re, to) in r { o = re.replace_all(&o, *to).into_owned(); } o })
}

async fn handle(req: Req) -> Res {
    let path = req.path().to_string();
    if path.starts_with("/usercenter/admin") { return handle_admin(req).await; } // admin page + API (admin.rs)
    if let Some(rest) = path.strip_prefix("/usercenter/download/") {
        let name = rest.split('/').next().unwrap_or("");
        if !name.is_empty() && (req.method == "GET" || req.method == "HEAD") { return handle_download(&req, &crate::http::url_decode(name)); }
    }
    let name = path.strip_prefix("/usercenter/").unwrap_or(path.trim_start_matches('/')).to_string();
    let raw = req.body_text();
    if req.method == "POST" && WEB_API.contains(&name.as_str()) {
        // website account page (account.rs): Penumbra bearer token where needed, JSON in and out
        let auth = req.header("authorization");
        let body: Value = if raw.is_empty() { json!({}) } else { serde_json::from_str(&raw).unwrap_or_else(|_| json!({})) };
        let r = account_api(&name, auth.strip_prefix("Bearer ").map(|t| t.trim()).unwrap_or(""), &body).await;
        let (status, out) = r.map(|(s, b)| (s, b)).unwrap_or((404, json!({})));
        whttp!("POST {path} -> {status}");
        return Res::json(status, &out).header("Cache-Control", "no-store");
    }
    let body = parse_body(&raw, req.header("content-type"));
    let known = path.starts_with("/usercenter/") && matches!(name.as_str(), "getSvrList" | "loginWeb" | "preLink" | "preLinkState" | "getNewNotify" | "receiveCdKey" | "log" | "pay");
    if !known { whttp!("{} {path} -> 404", req.method); return Res::new(404); }
    let ip = client_ip(&req);
    if (name == "loginWeb" || name == "preLink") && !allow_login(&ip) { return Res::new(429); }
    let hint = crate::cluster::RegionHint { explicit: { let h = req.header("x-region"); if h.is_empty() { text(body.g("region")) } else { h.to_string() } },
        country: req.header("cf-ipcountry").to_string(), continent: req.header("cf-ipcontinent").to_string() };
    let out = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| handler(&name, &body, &ip, &hint)));
    let out = match out { Ok(Some(o)) => o, _ => { wwarn!("{path} threw"); return Res::new(500); } };
    let shown = if body.as_object().map(|o| !o.is_empty()).unwrap_or(false) { body.to_string() } else { format!("RAW({}): {}", req.header("content-type"), raw.chars().take(300).collect::<String>()) };
    whttp!("{} {path} {} -> {}", req.method, redact(&shown), redact(&out.to_string()));
    Res::json(200, &out)
}

pub fn start_usercenter() {
    let port = config().usercenter_port;
    let h: crate::http::HttpHandler = Rc::new(|req| Box::pin(handle(req)));
    spawn(async move { crate::http::serve("0.0.0.0", port, "usercenter", h).await; });
}
