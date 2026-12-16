//! MyTurn revival server (Rust port of server/src/index.ts).
#![allow(dead_code, unused_imports, unused_variables, unused_mut, clippy::all)]

#[global_allocator]
static GLOBAL: mimalloc::MiMalloc = mimalloc::MiMalloc;

#[macro_use]
mod log;
mod jx;
mod fxhash;
mod util;
mod config;
mod cfg;
mod proto;
mod game;
mod http;
mod ws;
mod names;
mod pstats;
mod economy;
mod glowspar;
mod portraits;
mod schedule;
mod comeback;
mod cards;
mod awards;
mod tasks;
mod mail;
mod events;
mod upgrade;
mod collects;
mod career;
mod arena;
mod active;
mod peak_state;
mod profile;
mod signin;
mod shop;
mod players;
mod social_store;
mod ranking;
mod social;
mod circle;
mod friendbattle;
mod comments;
mod lobby;
mod homehero;
mod tutorial;
mod accounts;
mod link;
mod linkwindow;
mod account;
mod admin;
mod pay;
mod backup;
mod download;
mod switches;
mod live;
mod usercenter;
mod guild;
mod rankedmode;
mod script;
mod battle_engine;
mod battle_rules;
mod battle_builtins;
mod replay;
mod turnclock;
mod boss;
mod battle;
mod battle_flow;
mod battle_net;
mod peak;
mod bossmode;
mod cluster;
mod envfile;
#[cfg(test)]
mod tests_common;
#[cfg(test)]
mod tests_engine_1;
#[cfg(test)]
mod tests_engine_2;
#[cfg(test)]
mod tests_engine_3;
#[cfg(test)]
mod tests_engine_4;
#[cfg(test)]
mod tests_engine_5;
#[cfg(test)]
mod tests_engine_6;
#[cfg(test)]
mod tests_engine_7;
#[cfg(test)]
mod tests_engine_8;
#[cfg(test)]
mod tests_engine_9;
#[cfg(test)]
mod tests_modifiers;
#[cfg(test)]
mod tests_scale;
#[cfg(test)]
mod tests_talents;
#[cfg(test)]
mod tests_logic_1;
#[cfg(test)]
mod tests_logic_2;
#[cfg(test)]
mod tests_logic_3;
#[cfg(test)]
mod tests_logic_4;
#[cfg(test)]
mod tests_logic_5;
#[cfg(test)]
mod tests_logic_6;
#[cfg(test)]
mod tests_logic_7;
#[cfg(test)]
mod tests_link;
#[cfg(test)]
mod tests_session;
#[cfg(test)]
mod tests_cluster;

use crate::config::config;
use crate::game::*;
use crate::jx::*;
use crate::util::*;
use serde_json::{json, Value};

fn register_login() {
    // M0 handlers: time sync.
    on(1001, |s, _req, hdr| s.send_with(1001, json!({ "userId": s.user_id.get(), "serverTime": now_ms().to_string(), "delayTime": 0 }), SendOpts::uid(hdr)));
    on(1010, |s, _req, hdr| s.send_with(1010, json!({ "serverTime": now_ms().to_string() }), SendOpts::uid(hdr)));
    // request1011 {languageStr}: the player changed the language (SystemLanguage name). Remembered for per-language content.
    on(1011, |s, req, hdr| {
        if let Some(mut p) = players::load_player(s.user_id.get()) {
            let l: String = req.gs("languageStr").chars().take(32).collect();
            p.put("language", l);
            players::save_player(&p);
        }
        s.send_with(1011, json!({ "languageStr": req.gt("languageStr") }), SendOpts::uid(hdr));
    });

    // request1002: TCP login. The client sends the userId it got from loginWeb (field `userid`).
    on(1002, |s, req, hdr| {
        let user_id = num(req.g("userid")) as i64;
        // The userid/logintoken pair must come from this server's loginWeb (accounts.rs); errcode 1 sends the client back to login.
        let token = req.gt("logintoken");
        if user_id == 0 || !accounts::check_session(user_id, &token) {
            wwarn!("#{} login refused for user {}: no valid session token", s.id, user_id);
            // 160497: "logged in on another device" (the client then returns to the login screen)
            s.send_with(1002, json!({}), SendOpts { uid: Some(hdr.uid.clone()), errcode: if accounts::was_replaced(&token) { 160497 } else { 1 } });
            return;
        }
        // One live connection per account: an older one is closed so two sessions never write the same player file. It gets push 1006 first.
        for other in sessions() {
            if !std::rc::Rc::ptr_eq(&other, s) && other.user_id.get() == user_id {
                wgame!("#{} replaced by #{}", other.id, s.id);
                let otok = other.token.borrow().clone();
                if let Some(t) = &otok { if *t != token { accounts::revoke_replaced(t); } }
                other.user_id.set(0);
                if otok.as_deref() != Some(token.as_str()) { other.send(1006, json!({ "pid": 1006 })); } // the same device reconnecting gets no dialog
                let o2 = other.clone();
                set_timeout(1000, move || o2.destroy()); // after the push has gone out (WebSocket relay)
            }
        }
        let ban = admin::ban_of(user_id);
        if ban.is_some() || admin::blocked_by_maintenance(user_id) {
            wwarn!("#{} login refused for user {}: {}", s.id, user_id, if ban.is_some() { "banned" } else { "maintenance" });
            s.send_with(1002, json!({}), SendOpts { uid: Some(hdr.uid.clone()), errcode: if ban.is_some() { 160495 } else { 160496 } });
            let s2 = s.clone();
            set_timeout(500, move || s2.destroy());
            return;
        }
        let is_new = players::load_player(user_id).is_none();
        s.user_id.set(user_id);
        *s.token.borrow_mut() = Some(token.clone());
        admin::event(if is_new { "account" } else { "login" }, user_id, json!({ "ip": s.ip }));
        if is_new { admin::event("login", user_id, json!({ "ip": s.ip })); }
        let mut p = players::get_or_create_player(user_id, &req.gt("uuid"), &req.gt("deviceUuid"), &names::clean_name(&req.gt("nickName")));
        tasks::task_progress(&mut p, 103, 1, &tasks::TaskEvent::default()); // pass task "log in"
        shop::refund_choice_boxes(&mut p); // one-time repair: Chosen Summon boxes bought before the fix
        shop::refund_pass_choice_boxes(&mut p); // one-time repair: choice boxes the Season Pass gave instead of the picked hero
        active::repair_dust_claims(&mut p); // one-time repair: pass levels that gave Madust instead of the picked hero's copies
        signin::repair_sign_in_boxes(&mut p); // one-time repair: sign-in days that gave the unopenable Star Pick box
        let plumes = awards::convert_spare_gear(&mut p); // one-time: spare gear copies from before duplicates were converted
        if plumes != 0 {
            mail::send_mail_default(&mut p, "Duplicate gear", "Gear you already own now turns into Fantasy Plumes. Here are the Plumes for the spare copies you had collected.", &[awards::ig(120607, plumes)]);
        }
        awards::attach_bag_skins(&mut p); // skins given before their hero
        circle::settle_swaps_at_login(&mut p); // card trades: pay finished offers, refund expired ones
        players::save_player(&p);
        let c = config();
        let pm = players::to_player_message(&mut p, c.server_id, if req.has("languageStr") { req.gs("languageStr") } else { "English" }, req.gs("channel"));
        let body = json!({
            "pid": 1002,
            "uuid": p.g("uuid").clone(),
            "password": "",
            "pyr": proto::with_defaults("Protocol.Player", pm, 4),
            "nowtime": now_sec(),
            // LoginController.OnRsp1002: 1 = full login (InitData + enter game), 2 = socket reconnect. The client sends reconnect = 1 even on a
            // cold start, so always answer 1; waitbattle = 1 flags a battle in progress.
            "reconnect": 1,
            "serverversion": c.res_version,
            "waitbattle": if battle::active_battle(user_id) { 1 } else { 0 },
            "marquees": [],
        });
        s.send_with(1002, body, SendOpts::uid(hdr));
        players::save_player(&p); // building the Player message can create data (welcome mail, season rollover, task rolls)
        // Function switches: a push, the client never asks.
        switches::push_switches(&p, Some(s.clone()), true);
        s.send(2506, signin::activities_msg(&mut p)); // lobby activity banner
        players::save_player(&p); // activities_msg can grant Glowspar days
        if battle::active_battle(user_id) { battle::resume_battle(s); }
    });
}

fn register_all() {
    register_login();
    lobby::register();
    battle_net::register();
    ranking::register();
    shop::register();
    active::register();
    tasks::register();
    mail::register();
    comments::register();
    collects::register();
    social::register();
    circle::register();
    friendbattle::register();
    signin::register();
    career::register();
    upgrade::register();
    homehero::register();
    peak::register();
    rankedmode::register();
    linkwindow::register();
    guild::register();
    tutorial::register();
    profile::register();
    comeback::register();
    events::register();
    bossmode::register();
    switches::register();
}

fn main() {
    let env_file = envfile::load();
    let argv: Vec<String> = std::env::args().skip(1).collect();
    if argv.first().map(|a| a.as_str()) == Some("schedule-write") {
        if let Err(e) = schedule::write_patches(&argv[1..]) { eprintln!("{e}"); std::process::exit(2); }
        return;
    }
    // Last line of defence: a panic in a timer or callback is logged instead of taking every player offline.
    std::panic::set_hook(Box::new(|info| { wwarn!("uncaught: {}", info); }));
    let rt = tokio::runtime::Builder::new_current_thread().enable_all().build().expect("tokio runtime");
    let local = tokio::task::LocalSet::new();
    local.block_on(&rt, async {
        winfo!("loaded {} protobuf types", proto::msg_count());
        if let Some((f, n)) = &env_file { winfo!("settings: {n} variable(s) from {f}"); }
        if std::env::var("MT_CLUSTER_ROLE").as_deref() == Ok("node") {
            // A regional node (cluster.rs): the clients' nearest entry and a battle host. No accounts, saves, usercenter or admin: central has them.
            battle_net::register_in_battle();
            if !cluster::start_node_from_env() { std::process::exit(2); }
            game::start_game().await;
            ws::start_ws().await;
            std::future::pending::<()>().await;
            return;
        }
        register_all();
        social_store::start_flusher();
        // Leaderboard views of every player (players.rs), built before players connect instead of during the first leaderboard request.
        { let t = std::time::Instant::now(); let n = players::player_count(); winfo!("player views: {n} players in {} ms", t.elapsed().as_millis()); }
        usercenter::start_usercenter();
        game::start_game().await;
        ws::start_ws().await;
        cluster::start_central_from_env().await;
        live::start_live();
        backup::start_backups();
        admin::start_admin();
        std::future::pending::<()>().await;
    });
}
