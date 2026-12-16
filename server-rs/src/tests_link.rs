//! Ports of server/tools/test_link.ts and test_link_window.ts: Penumbra link flows, the website account API, the admin restore and the
//! game's Link Account window, against a fake Penumbra (a thread on a fixed port; config() points at it under cfg(test)).
use crate::account::account_api;
use crate::accounts::*;
use crate::admin::handle_admin;
use crate::arena::arena_of;
use crate::http::Req;
use crate::jx::*;
use crate::link::{receive_cd_key, Cd};
use crate::linkwindow::*;
use crate::players::{get_or_create_player, load_player, save_player};
use crate::tests_session::{run, Client};
use serde_json::{json, Value};
use std::io::{Read, Write};
use std::sync::OnceLock;

const IP: &str = "10.0.0.9";

/// Fake Penumbra: token "tok-<id>" -> user <id>, issued to our app (000016).
fn fake_penumbra() {
    static ON: OnceLock<()> = OnceLock::new();
    ON.get_or_init(|| {
        let l = std::net::TcpListener::bind("127.0.0.1:18795").expect("fake penumbra port");
        std::thread::spawn(move || {
            for s in l.incoming() {
                let Ok(mut s) = s else { continue };
                std::thread::spawn(move || {
                    let mut buf = [0u8; 4096];
                    let n = s.read(&mut buf).unwrap_or(0);
                    let req = String::from_utf8_lossy(&buf[..n]).to_string();
                    let id = req.lines().find(|l| l.to_ascii_lowercase().starts_with("authorization:")).and_then(|l| l.split("Bearer tok-").nth(1)).and_then(|t| t.trim().parse::<i64>().ok());
                    let (status, body) = match id {
                        Some(id) if req.starts_with("GET /api/userinfo.php") => ("200 OK", json!({ "user": { "id": id, "username": format!("user{id}"), "role": "user" }, "app": "000016" }).to_string()),
                        _ => ("401 Unauthorized", "{}".to_string()),
                    };
                    let _ = s.write_all(format!("HTTP/1.1 {status}\r\nContent-Type: application/json\r\nContent-Length: {}\r\nConnection: close\r\n\r\n{body}", body.len()).as_bytes());
                });
            }
        });
    });
}

/// A phone: its device save and a live game session (receiveCdKey needs one from the same address).
fn phone(device: &str, played: bool, clients: &mut Vec<Client>) -> i64 {
    let uid = device_account(device);
    let mut p = get_or_create_player(uid, device, device, &format!("{device}-save"));
    if played { p.put("playerLv", 7); arena_of(&mut p).put("stars", 120); arena_of(&mut p).put("winBattleCount", 12); }
    save_player(&p);
    clients.push(Client::new(uid, IP));
    uid
}
async fn api(name: &str, token: &str, body: Value) -> (u16, Value) { account_api(name, token, &body).await.expect("route") }
async fn code(token: &str) -> String { api("linkCode", token, json!({})).await.1.gt("code") }
async fn redeem(uid: i64, token: &str) -> i64 { let c = code(token).await; receive_cd_key(&json!({ "userId": uid, "cdKeyCode": c }), IP).gi("code") }
async fn admin(method: &str, path: &str, body: Option<Value>) -> Value { admin_as(method, path, body, &std::env::var("MT_ADMIN_TOKEN").unwrap()).await.1 }
async fn admin_as(method: &str, path: &str, body: Option<Value>, token: &str) -> (u16, Value) {
    let mut headers = std::collections::HashMap::new();
    headers.insert("authorization".to_string(), format!("Bearer {token}"));
    let req = Req { method: method.into(), url: format!("/usercenter/admin{path}"), headers, body: body.map(|b| b.to_string().into_bytes()).unwrap_or_default(), peer: "127.0.0.1".into() };
    let res = handle_admin(req).await;
    (res.status, match res.body { crate::http::Body::Bytes(b) => serde_json::from_slice(&b).unwrap_or(Value::Null), _ => Value::Null })
}

#[test]
fn penumbra_link_flows_account_api_and_admin_restore() {
    fake_penumbra();
    run(&[("MT_ADMIN_TOKEN", "test-token-0123456789abcdefghij")], async {
        let mut cl: Vec<Client> = vec![];
        let tag = crate::util::now_ms();
        let d = |n: &str| format!("{n}-{tag}");
        // 1. first link
        let a = phone(&d("phoneA"), true, &mut cl);
        assert!(api("account", "tok-42", json!({})).await.1.g("save").is_null());
        assert_eq!(redeem(a, "tok-42").await, Cd::LINKED);
        assert_eq!(api("account", "tok-42", json!({})).await.1.g("save").gi("userId"), a);
        assert_eq!(redeem(a, "tok-42").await, Cd::LINKED, "same save again: just \"linked\"");

        // 2. new phone, fresh save -> switches at once
        let b = phone(&d("phoneB"), false, &mut cl);
        assert_eq!(redeem(b, "tok-42").await, Cd::SWITCHED);
        assert_eq!(device_account(&d("phoneB")), a);

        // 3. played phone -> choose on the website
        let c = phone(&d("phoneC"), true, &mut cl);
        assert_eq!(redeem(c, "tok-42").await, Cd::CHOOSE);
        assert_eq!(device_account(&d("phoneC")), c, "nothing changes before the choice");
        let acc = api("account", "tok-42", json!({})).await.1;
        assert_eq!(acc.g("pending").g("linked").gi("userId"), a);
        assert_eq!(acc.g("pending").g("device").gi("userId"), c);
        assert_eq!(acc.g("pending").g("device").gi("level"), 7);

        // 4. keep the linked save
        assert_eq!(api("linkResolve", "tok-42", json!({ "choice": "keep" })).await.1.g("save").gi("userId"), a);
        assert_eq!(device_account(&d("phoneC")), a, "phone C now plays the linked save");
        assert!(api("account", "tok-42", json!({})).await.1.g("pending").is_null());
        assert_eq!(api("linkResolve", "tok-42", json!({ "choice": "keep" })).await.0, 409, "nothing left to resolve");

        // 5. another played phone, take the phone's save
        let dd = phone(&d("phoneD"), true, &mut cl);
        assert_eq!(redeem(dd, "tok-42").await, Cd::CHOOSE);
        assert_eq!(api("linkResolve", "tok-42", json!({ "choice": "bogus" })).await.0, 400);
        assert_eq!(api("linkResolve", "tok-42", json!({ "choice": "device" })).await.1.g("save").gi("userId"), dd);
        assert_eq!(api("account", "tok-42", json!({})).await.1.g("save").gi("userId"), dd, "account moved to phone D's save");
        for ph in ["phoneA", "phoneB", "phoneC", "phoneD"] { assert_eq!(device_account(&d(ph)), dd, "{ph} follows the account"); }
        assert_eq!(api("account", "tok-42", json!({})).await.1.gi("devices"), 4);
        let detached = detached_saves();
        assert!(detached.has(&c.to_string()) && detached.has(&a.to_string()), "both left-behind saves are recorded as detached");
        assert!(load_player(a).is_some() && load_player(c).is_some(), "detached saves stay on disk");

        // 6. a save linked to someone else is protected; a second Penumbra user can't take it
        let e = phone(&d("phoneE"), true, &mut cl);
        assert_eq!(redeem(e, "tok-77").await, Cd::LINKED, "user 77 links phone E");
        // user 42 redeems on phone E: E's save belongs to user 77, so phone E just switches to 42's save (nothing lost)
        assert_eq!(redeem(e, "tok-42").await, Cd::SWITCHED);
        assert_eq!(api("account", "tok-77", json!({})).await.1.g("save").gi("userId"), e, "user 77's save is untouched");

        assert_eq!(api("account", "nope", json!({})).await.0, 401);
        assert_eq!(api("linkResolve", "nope", json!({ "choice": "keep" })).await.0, 401);
        let g = api("globalStats", "", json!({})).await.1;
        assert!(g.g("players").is_number());
        assert!(g.ga("leaderboard").len() >= 1, "played saves appear on the leaderboard");
        assert_eq!(api("webConfig", "", json!({})).await.1.gs("appId"), "000016");

        // 7. admin: list detached saves, restore one (swap back)
        let list = admin("GET", "/api/detached", None).await;
        let mut ids: Vec<i64> = list.as_array().unwrap().iter().map(|x| x.gi("userId")).collect(); ids.sort();
        let mut want = vec![a, c]; want.sort();
        assert!(want.iter().all(|w| ids.contains(w)), "detached list {ids:?} has {want:?}");
        assert_eq!(list.as_array().unwrap().iter().find(|x| x.gi("userId") == c).unwrap().gi("current"), dd);
        let r = admin("POST", "/api/detached/restore", Some(json!({ "userId": c }))).await;
        assert!(r.gb("ok") && r.gi("replaced") == dd, "restore answered {r}");
        assert_eq!(api("account", "tok-42", json!({})).await.1.g("save").gi("userId"), c, "account 42 plays save C again");
        for ph in ["phoneA", "phoneB", "phoneC", "phoneD"] { assert_eq!(device_account(&d(ph)), c, "{ph} follows the restore"); }
        let after: Vec<i64> = admin("GET", "/api/detached", None).await.as_array().unwrap().iter().map(|x| x.gi("userId")).collect();
        assert!(after.contains(&a) && after.contains(&dd) && !after.contains(&c), "C is back, D is detached now: {after:?}");
        assert!(admin("POST", "/api/detached/restore", Some(json!({ "userId": 123 }))).await.has("error"));

        // 8. staff button: role in the account answer
        assert!(api("account", "tok-77", json!({})).await.1.g("staff").is_null());
        let r = admin("POST", "/api/staff", Some(json!({ "id": 77, "name": "Mod", "role": "moderator" }))).await;
        assert!(r.gb("ok"), "staff add: {r}");
        assert_eq!(api("account", "tok-77", json!({})).await.1.gs("staff"), "moderator");
    });
}

#[test]
fn link_window_state_offline_confirm_choices_and_login_screen_links() {
    fake_penumbra();
    run(&[], async {
        let mut cl: Vec<Client> = vec![];
        let tag = crate::util::now_ms();
        let d = |n: &str| format!("{n}-{tag}");
        let confirm = |token: String, bearer: &'static str| async move { api("linkConfirm", bearer, json!({ "token": token })).await };
        let pushed = |cl: &mut Vec<Client>, uid: i64| -> Option<Value> { let c = cl.iter_mut().find(|c| c.uid == uid)?; c.drain(); c.last(9112).map(|f| f.body.clone()) };
        // the played phones of this test use a different address range than the first test's sessions
        let mut ph = |n: &str, played: bool, online: bool, cl: &mut Vec<Client>| -> i64 {
            let uid = device_account(&d(n));
            let mut p = get_or_create_player(uid, &d(n), &d(n), &format!("{n}-save"));
            if played { p.put("playerLv", 9); arena_of(&mut p).put("winBattleCount", 30); }
            save_player(&p);
            if online { cl.push(Client::new(uid, "10.0.0.5")); }
            uid
        };
        // 1
        let a = ph("winA", true, true, &mut cl);
        assert_eq!(link_state(a).gi("linked"), 0);
        assert_eq!(link_state(a).gi("result"), 0);

        // 2: the game went to the background (disconnected) while the player signs in
        let t = new_link_token(a);
        cl.retain(|c| c.uid != a);
        let r = confirm(t.clone(), "tok-142").await;
        assert_eq!(r.0, 200);
        assert_eq!(r.1.gi("result"), Cd::LINKED);
        let st = link_state(a);
        assert_eq!(st.gi("linked"), 1);
        assert_eq!(st.gs("penumbraName"), "user142");
        assert_eq!(st.gi("result"), Cd::LINKED, "the window gets the result it missed");
        assert_eq!(link_state(a).gi("result"), 0, "... only once");

        // 3
        assert_eq!(confirm(t, "tok-142").await.0, 410, "a token works once");
        assert_eq!(confirm("nope".into(), "tok-142").await.0, 410);
        assert_eq!(confirm(new_link_token(a), "bad").await.0, 401);

        // 4: same Penumbra user on a played phone -> choose in the game
        let c = ph("winC", true, true, &mut cl);
        let rc = confirm(new_link_token(c), "tok-142").await;
        assert_eq!(rc.1.gi("result"), Cd::CHOOSE);
        assert_eq!(pushed(&mut cl, c), Some(json!({ "result": Cd::CHOOSE, "username": "user142" })), "connected: pushed at once");
        let sc = link_state(c);
        assert_eq!(sc.gi("pending"), 1);
        assert_eq!(sc.g("pendLinked").gi("userId"), a);
        assert_eq!(sc.g("pendDevice").gi("userId"), c);
        assert_eq!(choose_for(c, 1).gi("ok"), 1, "keep the linked save");
        assert_eq!(device_account(&d("winC")), a, "phone C now plays the linked save");
        assert_eq!(link_state(c).gi("pending"), 0);

        // 5: another played phone keeps its own save
        let dd = ph("winD", true, true, &mut cl);
        assert_eq!(confirm(new_link_token(dd), "tok-142").await.1.gi("result"), Cd::CHOOSE);
        assert_eq!(choose_for(dd, 2).gi("ok"), 1, "keep the phone's save");
        assert_eq!(link_state(dd).gi("linked"), 1);
        assert_eq!(link_state(dd).gs("penumbraName"), "user142");
        for p in ["winA", "winC", "winD"] { assert_eq!(device_account(&d(p)), dd, "{p} follows the account"); }
        assert_eq!(choose_for(dd, 1).gi("ok"), 0, "nothing left to choose");

        // 6: a new player links on the login screen with a new Penumbra account
        let t6 = new_device_link_token(&d("winE"));
        assert_eq!(device_link_state(&t6).gi("result"), 0, "waiting");
        assert!(device_user_of(&d("winE")).is_none(), "no guest save made by asking");
        let r6 = confirm(t6.clone(), "tok-177").await;
        assert_eq!(r6.1.gi("result"), Cd::LINKED);
        let e = device_user_of(&d("winE")).expect("the save id is made at the link");
        assert_eq!(account_of_penumbra(177), Some(e));
        assert_eq!(device_link_state(&t6), json!({ "result": Cd::LINKED, "username": "user177" }));
        assert_eq!(device_account(&d("winE")), e, "the first login (loginWeb) gets the linked id");
        ph("winE", false, false, &mut cl); // the first login makes the save
        assert_eq!(link_state(e).gi("linked"), 1);
        assert_eq!(link_state(e).gs("penumbraName"), "user177", "the name is kept once the save exists");
        assert_eq!(confirm(t6, "tok-177").await.0, 410, "one-time");

        // 7: a returning player on a new phone: no save made, the linked one is played
        let t7 = new_device_link_token(&d("winF"));
        assert_eq!(confirm(t7.clone(), "tok-177").await.1.gi("result"), Cd::SWITCHED);
        assert_eq!(device_account(&d("winF")), e, "the new phone plays the linked save");
        assert_eq!(device_link_state(&t7).gi("result"), Cd::SWITCHED);

        // 8: a phone that already plays a save of its own -> as linking in the game
        ph("winG", true, false, &mut cl);
        let g = device_user_of(&d("winG")).unwrap();
        let t8 = new_device_link_token(&d("winG"));
        assert_eq!(confirm(t8, "tok-177").await.1.gi("result"), Cd::CHOOSE);
        assert_eq!(link_state(g).gi("pending"), 1, "the choice waits in Settings -> Link Account");
        assert_eq!(device_link_state("nope").gi("result"), -1, "unknown token");
    });
}

// Staff roles on the admin API (admin.rs): the local token acts as owner; /api/me reports the role; staff list add/remove. Moderator route
// limits need a Penumbra moderator, so this covers the owner paths and the endpoints around them.
#[test]
fn staff_roles_on_the_admin_api() {
    fake_penumbra();
    run(&[("MT_ADMIN_TOKEN", "test-token-0123456789abcdefghij")], async {
        assert_eq!(admin("GET", "/api/me", None).await.gs("role"), "owner");
        assert_eq!(admin_as("GET", "/api/me", None, "wrong-token-wrong-token-wrong").await.0, 401);
        assert_eq!(admin("POST", "/api/staff", Some(json!({ "id": 4242, "name": "Mod", "role": "moderator" }))).await, json!({ "ok": true }));
        assert!(admin("GET", "/api/staff", None).await.as_array().unwrap().iter().any(|x| x.gs("id") == "4242" && x.gs("role") == "moderator"));
        assert!(admin("POST", "/api/staff", Some(json!({ "id": 4242, "role": "superuser" }))).await.has("error"));
        assert_eq!(admin("POST", "/api/staff", Some(json!({ "id": 4242, "role": "" }))).await, json!({ "ok": true }));
        assert!(!admin("GET", "/api/staff", None).await.as_array().unwrap().iter().any(|x| x.gs("id") == "4242"));
        assert!(admin("GET", "/api/events?days=1", None).await.is_array());
        assert!(admin("GET", "/api/comments", None).await.is_array());
    });
}

// Cross-device check: device B is linked to device A's account (what a redeemed link code leaves behind); both log in with a plain
// loginWeb + TCP login, no code, and both get A's account; the later login closes the earlier session (one live session per account).
#[test]
fn two_devices_one_account_one_live_session() {
    run(&[], async {
        crate::register_login();
        let tag = crate::util::now_ms();
        let (da, db) = (format!("devtest-A-{tag}"), format!("devtest-B-{tag}"));
        let a = device_account(&da);
        let guest_b = device_account(&db);
        assert_ne!(a, guest_b);
        move_device(&db, a);
        let b = device_account(&db);
        assert_eq!(b, a, "after linking, device B is the same account, no code needed");
        let (ta, tb) = (new_session(a), new_session(b));
        let login = |ip: &str, token: &str| { let c = Client::new(a, ip); c.s.user_id.set(0); let _ = token; c };
        let mut s1 = login("10.8.0.1", &ta);
        s1.call(1002, json!({ "pid": 1002, "userid": a, "logintoken": ta, "languageStr": "English" }));
        assert_eq!(s1.last(1002).unwrap().err, 0, "device A TCP login");
        let mut s2 = login("10.8.0.2", &tb);
        s2.call(1002, json!({ "pid": 1002, "userid": b, "logintoken": tb, "languageStr": "English" }));
        assert_eq!(s2.last(1002).unwrap().err, 0, "device B TCP login");
        crate::tests_session::wait_on(&mut s1, 1300).await;
        assert!(s1.s.is_destroyed(), "device A's session is closed by B's login");
        assert!(s1.log.iter().any(|f| f.cmd == 1006), "device A got push 1006 (logged in from another device)");
        let mut again = login("10.8.0.1", &ta); // device A's automatic reconnect with its old token
        again.call(1002, json!({ "pid": 1002, "userid": a, "logintoken": ta, "languageStr": "English" }));
        assert_eq!(again.last(1002).unwrap().err, 160497, "device A reconnect with its old token: signed in on another device");
        assert!(!s2.s.is_destroyed(), "device B still connected");
        assert_eq!(device_account(&db), a, "next start of device B is the same account, instant");
    });
}
