//! In-process session tests: ports of the TS tools that drive request handlers against a throwaway data dir (test_task_triggers,
//! test_start_state, test_trial_dummy, test_trial_deck, test_turn_clock). A `Client` is a real session (game::open_session): requests go
//! straight to the registered handler, responses come back through the session's outgoing channel and are decoded again.
//! The tests share process-wide environment switches (MT_FAST, MT_HUMAN_FIRST, ...), so they run one at a time (`run`).
use crate::game::*;
use crate::jx::*;
use crate::players::get_or_create_player;
use crate::proto;
use serde_json::{json, Value};
use std::sync::Mutex;
use std::time::{Duration, Instant};

pub static LOCK: Mutex<()> = Mutex::new(());

pub struct Frame { pub cmd: i64, pub body: Value, pub err: i64, pub at: Instant }

pub struct Client { pub s: S, feeder: Feeder, rx: tokio::sync::mpsc::UnboundedReceiver<Out>, pub uid: i64, pub log: Vec<Frame> }

impl Client {
    pub fn new(uid: i64, ip: &str) -> Client {
        get_or_create_player(uid, &format!("u{uid}"), &format!("d{uid}"), &format!("n{uid}"));
        let (feeder, rx) = open_session(ip, "test").expect("session");
        let s = feeder.sess().clone();
        s.user_id.set(uid);
        Client { s, feeder, rx, uid, log: vec![] }
    }
    /// Run a request handler (as handle_frame would) and collect what the session sent so far.
    pub fn call(&mut self, cmd: i64, req: Value) {
        let h = handler_for_test(cmd).unwrap_or_else(|| panic!("no handler for request{cmd}"));
        let hdr = Hdr { uid: json!("1"), cmdid: cmd, ..Default::default() };
        h(&self.s, &req, &hdr);
        self.drain();
    }
    /// A client event (request1112): UseCardEvent, DiscardEvent, ...
    pub fn event(&mut self, name: &str, body: Value) { self.call(1112, json!({ "clntevents": [proto::any_of(name, &body)] })); }
    pub fn drain(&mut self) {
        while let Ok(o) = self.rx.try_recv() {
            let Out::Data(d) = o else { continue };
            let lv1 = proto::lookup("Protocol.Lv1Msg").unwrap();
            let env = proto::decode(&lv1, &d[4..], true).expect("envelope");
            let f = env.g("fields");
            let cmd = f.gi("cmdid");
            let lv2 = { use base64::Engine; base64::engine::general_purpose::STANDARD.decode(env.gs("lv2Msg")).unwrap_or_default() };
            let body = proto::msg_type("response", cmd).and_then(|t| proto::decode(&t, &lv2, true).ok()).unwrap_or(json!({}));
            self.log.push(Frame { cmd, body, err: f.gi("errcode"), at: Instant::now() });
        }
    }
    pub fn clear(&mut self) { self.drain(); self.log.clear(); }
    pub fn last(&self, cmd: i64) -> Option<&Frame> { self.log.iter().rev().find(|f| f.cmd == cmd) }
    pub fn first(&self, cmd: i64) -> Option<&Frame> { self.log.iter().find(|f| f.cmd == cmd) }
}
impl Drop for Client { fn drop(&mut self) { self.s.destroy(); self.feeder.closed(); } }

/// One session test at a time, on a fresh runtime (the handlers are registered per test thread).
pub fn run<F: std::future::Future<Output = ()>>(env: &[(&str, &str)], f: F) {
    let _g = LOCK.lock().unwrap_or_else(|e| e.into_inner());
    for (k, v) in env { std::env::set_var(k, v); }
    let rt = tokio::runtime::Builder::new_current_thread().enable_all().build().unwrap();
    let local = tokio::task::LocalSet::new();
    let r = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| local.block_on(&rt, f)));
    for (k, _) in env { std::env::remove_var(k); }
    if let Err(e) = r { std::panic::resume_unwind(e); }
}
/// Wait `ms`, collecting what the session sends meanwhile (timestamps stay close to the real send time).
pub async fn wait_on(c: &mut Client, ms: u64) { let end = Instant::now() + Duration::from_millis(ms); while Instant::now() < end { wait(50).await; c.drain(); } }
pub async fn wait(ms: u64) { tokio::time::sleep(Duration::from_millis(ms)).await; }

fn events_of(c: &Client, after: usize) -> Vec<(String, Value)> {
    c.log.iter().skip(after).filter(|f| f.cmd == 1112).flat_map(|f| crate::battle_flow::unpack_events(f.body.g("srvevents"))).collect()
}

fn team_of<'a>(state: &'a Value, uid: i64, mine: bool) -> Option<&'a Value> {
    state.ga("teams").iter().find(|t| (t.gt("teamid") == uid.to_string()) == mine)
}

// ----------------------------------------------------------------------------------------------------------------------------------
// Social task triggers: every pass task is put on two players, then the real handlers run (post, like a player's post, like a card
// comment, like a profile, card comment, card trade) and the task counters are checked. Live report 2026-12-01: "Give 1 like" (24).
fn pass_ids() -> Vec<i64> {
    let groups: std::collections::HashSet<i64> = crate::cfg::table("Cfg_PassTask_Json").as_object().unwrap().values().filter(|r| r.gi("enabled") != 0).map(|r| r.gi("taskGroup")).collect();
    crate::cfg::table("Cfg_Task_Json").as_object().unwrap().iter().filter(|(_, r)| groups.contains(&r.gi("group"))).map(|(k, _)| k.parse().unwrap()).collect()
}
fn reset_tasks(uid: i64) {
    let mut p = crate::players::load_player(uid).unwrap();
    p["passTasks"] = json!({ "0": { "until": crate::util::now_sec() + 86400, "tasks": pass_ids().iter().map(|id| json!({ "id": id, "step": 0, "state": -1 })).collect::<Vec<_>>() },
        "1": { "until": 2_000_000_000i64, "tasks": [] }, "2": { "until": 2_000_000_000i64, "tasks": [] } });
    crate::players::save_player(&p);
}
fn step_of(uid: i64, con_type: i64) -> i64 {
    let p = crate::players::load_player(uid).unwrap();
    let tasks = crate::cfg::table("Cfg_Task_Json");
    p["passTasks"]["0"].ga("tasks").iter().filter(|t| tasks.g(&t.gt("id")).gi("conType") == con_type).map(|t| t.gi("step")).max().unwrap_or(0)
}
fn read_json(rel: &str) -> Value {
    serde_json::from_str(&std::fs::read_to_string(crate::config::config().data_dir.join(rel)).unwrap_or_else(|_| "{}".into())).unwrap_or(json!({}))
}

#[test]
fn social_actions_move_the_task_counters() {
    run(&[], async {
        crate::circle::register(); crate::comments::register(); crate::collects::register();
        let (a, b) = (9_200_001, 9_200_002);
        let mut ca = Client::new(a, "10.9.0.1");
        let mut cb = Client::new(b, "10.9.0.2");
        reset_tasks(a); reset_tasks(b);
        // A posts, B likes it (a player's post, Circle 3)
        ca.call(1931, json!({ "publisherId": a, "tweet": "task test", "tweetType": 0 }));
        assert_eq!(step_of(a, 11), 1, "A posts (1931 err {}): \"Make 1 Circle post\" (11)", ca.last(1931).map(|f| f.err).unwrap_or(0));
        let db = read_json("social/circle.json");
        let tw = db.ga("tweets").iter().filter(|t| t.gi("uid") == a).last().cloned().expect("A's tweet");
        cb.call(1939, json!({ "userId": a, "tweetId": tw.g("id"), "cricleType": 3 }));
        assert_eq!(step_of(b, 24), 1, "B likes A's post: \"Give 1 like\" (24)");
        // card comment (20) by A, liked by B
        reset_tasks(b);
        ca.call(4001, json!({ "cardId": 100110, "comment": "nice card" }));
        assert_eq!(step_of(a, 20), 1, "A comments a card: \"Post 1 card comment\" (20)");
        let comments = read_json("comments.json");
        let c = comments.g("cards").g("100110").ga("").iter().chain(comments.g("cards").g("100110").as_array().into_iter().flatten()).filter(|x| x.gi("userId") == a).last().cloned().expect("A's comment");
        cb.call(4004, json!({ "cardId": 100110, "commentId": c.g("commentId"), "operation": true }));
        assert_eq!(step_of(b, 24), 1, "B likes A's card comment: (24)");
        // profile like ("Respect" after a battle)
        reset_tasks(b);
        cb.call(1619, json!({ "likeId": a }));
        assert_eq!(step_of(b, 24), 1, "B likes A's profile: (24)");
        // card trade: both sides count
        reset_tasks(a); reset_tasks(b);
        let items: Vec<i64> = crate::cfg::table("Cfg_Item_Json").as_object().unwrap().iter().filter(|(_, r)| r.gi("itemType") == 3).map(|(k, _)| k.parse().unwrap()).collect();
        let (x, y) = (items[0], items[1]);
        for u in [a, b] { let mut p = crate::players::load_player(u).unwrap(); crate::players::add_item(&mut p, x, 30); crate::players::add_item(&mut p, y, 30); crate::players::save_player(&p); }
        ca.call(1940, json!({ "swapOutItemId": x, "swapInItemId": y }));
        let db2 = read_json("social/circle.json");
        let sw = db2.ga("tweets").iter().filter(|t| t.gi("uid") == a && !t.g("swap").is_null()).last().cloned().expect("A's offer");
        cb.call(1941, json!({ "tweetId": sw.g("id") }));
        assert!(step_of(a, 16) == 1 && step_of(b, 16) == 1, "trade: \"Complete 3 card exchanges\" (16) A {} B {}", step_of(a, 16), step_of(b, 16));
    });
}

// Coverage: every condition type a reachable task uses (pass groups, events still to run, career) has a trigger in the server.
#[test]
fn every_reachable_task_condition_has_a_trigger() {
    let triggered: std::collections::HashSet<i64> = [1, 2, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 18, 19, 20, 21, 24, 25, 26, 27, 28, 30, 31, 32, 33, 34, 35, 36, 37, 38, 41, 103].into_iter().collect();
    let now = crate::util::now_sec();
    let tasks = crate::cfg::table("Cfg_Task_Json");
    let mut reach: std::collections::BTreeSet<i64> = pass_ids().into_iter().collect();
    for e in crate::cfg::table("Cfg_EventConfig_Json").as_object().unwrap().values() {
        if e.gi("eventType") == 0 && e.gi("isValid") == 1 && e.gi("startDate") > 0 && e.gi("endDate") as i64 > now {
            let ids: Vec<i64> = match e.g("taskID") { Value::Array(a) => a.iter().map(int).collect(), v => v.as_str().unwrap_or("").split(';').map(|x| x.parse().unwrap_or(0)).collect() };
            for x in ids { if x != 0 { reach.insert(x); } }
        }
    }
    for ch in crate::cfg::table("Cfg_CareerTask_Json").as_object().unwrap().values() { for i in 1..=5 { let t = ch.gi(&format!("taskID{i}")); if t != 0 { reach.insert(t); } } }
    let missing: Vec<String> = reach.iter().filter(|id| !tasks.g(&id.to_string()).is_null() && !triggered.contains(&tasks.g(&id.to_string()).gi("conType"))).map(|id| format!("{id}:{}", tasks.g(&id.to_string()).gi("conType"))).collect();
    assert!(missing.is_empty(), "every reachable task ({}) has a trigger; missing: {missing:?}", reach.len());
}

// ----------------------------------------------------------------------------------------------------------------------------------
// Battle start after the mulligan (live report 2026-12-04/05): startFight sends each human the battle state once more (response1111
// reconnect 2, no offer) with the OFFERED hands (own ty 0), and the mulligan swaps still follow as RemoveCard / NewCard events.
#[test]
fn battle_start_state_after_the_mulligan() {
    run(&[("MT_HUMAN_FIRST", "1")], async {
        crate::battle_net::register();
        let uid = 9_200_010;
        let mut c = Client::new(uid, "10.9.0.3");
        crate::battle_flow::start_battle(&[c.s.clone()], 5, None, Default::default());
        c.call(1605, json!({ "ty": 1 })); // scene loaded: the mulligan is offered
        wait(600).await; // begin() runs 300 ms after the scene is up
        c.drain();
        let offer = c.log.iter().rev().find(|f| f.cmd == 1111 && f.body.gi("reconnect") == 2).map(|f| f.body.clone()).expect("offer 1111");
        let my_offer = team_of(&offer, uid, true).expect("my team");
        let offered: Vec<String> = my_offer.ga("initskills").iter().map(|x| x.gt("uid")).collect();
        assert_eq!(offered.len(), 5, "mulligan offered: {} cards", offered.len());
        let swap: Vec<String> = offered[..2].to_vec();
        c.clear();
        c.event("DiscardEvent", json!({ "cardids": swap }));
        wait(300).await; c.drain();
        let state = c.first(1111).map(|f| f.body.clone()).expect("state after the mulligan");
        let mine = team_of(&state, uid, true).unwrap();
        let hand: Vec<String> = mine.ga("nowskills").iter().map(|x| x.gt("uid")).collect();
        assert!(state.gi("reconnect") == 2 && state.gi("roundIdx") == 0 && state.gt("teamid") == uid.to_string(), "battle state: reconnect {}, round {}, turn of {}", state.gi("reconnect"), state.gi("roundIdx"), state.gt("teamid"));
        // manamax is the base (initMana) without the max-mana states: the client adds their LE30 itself
        assert_eq!(mine.gi("manamax"), 3, "manamax is the base (initMana 3)");
        let tys: std::collections::BTreeSet<i64> = mine.ga("nowskills").iter().map(|x| x.gi("ty")).collect();
        assert!(hand.len() == 5 && offered.iter().all(|u| hand.contains(u)) && mine.ga("initskills").is_empty() && tys.len() == 1 && tys.contains(&0), "own hand = the offered {} cards, ty {tys:?}, no offer", hand.len());
        let foe = team_of(&state, uid, false).unwrap();
        assert!(foe.ga("nowskills").len() == 5 && foe.ga("nowskills").iter().all(|x| x.gi("ty") == 4), "other side's hand as ty 4");
        let after = c.log.iter().position(|f| f.cmd == 1111).unwrap();
        let evs = events_of(&c, after + 1);
        let mine_ev: Vec<&(String, Value)> = evs.iter().filter(|(t, b)| t == "CardGroupEvent" && b.gt("teamid") == uid.to_string()).collect();
        let uids = |ty: i64| -> Vec<String> { mine_ev.iter().filter(|(_, b)| b.ga("cards").iter().all(|c| c.gi("ty") == ty)).flat_map(|(_, b)| b.ga("cards").iter().map(|c| c.gt("uid")).collect::<Vec<_>>()).collect() };
        let (removed, added) = (uids(2), uids(1));
        assert!(evs.iter().any(|(t, _)| t == "StartFightEvent") && swap.iter().all(|u| removed.contains(u)) && added.len() == swap.len(), "StartFightEvent follows; removed {removed:?} / added {}", added.len());
        assert_eq!(evs.iter().find(|(t, _)| t == "TurnEvent").map(|(_, b)| b.gt("teamid")), Some(uid.to_string()), "first TurnEvent is the player's");
        crate::battle_flow::abandon_battle(uid);
    });
}

// ----------------------------------------------------------------------------------------------------------------------------------
// Skin trials (request1501 ty 9): the opponent is a training-dummy lineup (trialLineup = Cfg_ArenaNPC 7001 / 7002, four H099 dummies),
// the player's allies are dummies too (all but the tried hero) and the player always goes first (live reports 2026-12-04).
#[test]
fn skin_trial_is_hero_plus_dummies_vs_dummies() {
    run(&[], async {
        crate::battle_net::register();
        let uid = 9_200_020;
        let mut c = Client::new(uid, "10.9.0.4");
        let (mut first_ok, mut dummy_ok, mut allies_ok) = (0, 0, 0);
        let n = 20;
        for i in 0..n {
            c.clear();
            c.call(1501, json!({ "ty": 9, "cfgid": 110037, "skinId": 1100372 }));
            let start = c.first(1111).map(|f| f.body.clone()).unwrap_or(json!({}));
            let teams = start.ga("teams");
            let (first, second) = (teams.first().cloned().unwrap_or(Value::Null), teams.get(1).cloned().unwrap_or(Value::Null));
            if first.gt("teamid") == uid.to_string() { first_ok += 1; }
            if second.ga("cells").len() == 4 && second.ga("cells").iter().all(|c| c.gi("heroid") == 110099) { dummy_ok += 1; }
            let mine: Vec<i64> = first.ga("cells").iter().map(|c| c.gi("heroid")).collect();
            if mine.len() == 4 && mine.iter().filter(|h| **h == 110037).count() == 1 && mine.iter().filter(|h| **h == 110099).count() == 3 { allies_ok += 1; }
            if i < n - 1 { crate::battle_flow::abandon_battle(uid); }
        }
        assert_eq!(first_ok, n, "player goes first in {first_ok}/{n} trials");
        assert_eq!(dummy_ok, n, "opponent is four training dummies (110099) in {dummy_ok}/{n} trials");
        assert_eq!(allies_ok, n, "own side is the tried hero (110037) + three dummies in {allies_ok}/{n} trials");
        crate::battle_flow::abandon_battle(uid);
    });
}

// Skin trial deck and start (live report 2026-12-06): a player whose deck has no gear and no battle items tries a hero: the tried hero
// gets the trialLineup gear (109909), the deck the two default items, and the battle starts without the opening-hand exchange.
#[test]
fn skin_trial_deck_and_start() {
    run(&[], async {
        crate::battle_net::register();
        let uid = 9_200_030;
        let mut c = Client::new(uid, "10.9.0.5");
        let mut p = crate::players::load_player(uid).unwrap();
        for l in p["lineups"].as_array_mut().unwrap() { l["itemsid"] = json!([]); for m in l["members"].as_array_mut().unwrap() { m["equipId"] = json!(0); } }
        crate::players::save_player(&p);
        c.call(1501, json!({ "ty": 9, "cfgid": 110024, "skinId": 0 }));
        c.call(1605, json!({ "ty": 33 }));
        // the fight starts after the client's loading wait: poll for the player's own CardLib event
        let has_lib = |c: &Client| c.log.iter().filter(|f| f.cmd == 1112).flat_map(|f| crate::battle_flow::unpack_events(f.body.g("srvevents"))).any(|(t, b)| t == "CardLibEvent" && b.gt("teamid") == uid.to_string());
        for _ in 0..30 { if has_lib(&c) { break; } wait_on(&mut c, 1000).await; }
        // the first 1111 carries the deck (own library) as the client sees it
        let state = c.first(1111).map(|f| f.body.clone()).expect("1111");
        let mine = team_of(&state, uid, true).unwrap();
        let ids: Vec<i64> = mine.ga("cardlib").iter().chain(mine.ga("nowskills").iter()).chain(mine.ga("initskills").iter()).map(|x| x.gi("cardid")).collect();
        let lib = c.log.iter().filter(|f| f.cmd == 1112).flat_map(|f| crate::battle_flow::unpack_events(f.body.g("srvevents"))).find(|(t, b)| t == "CardLibEvent" && b.gt("teamid") == uid.to_string());
        let deck: Vec<i64> = match lib { Some((_, b)) => b.ga("cards").iter().map(|x| x.gi("cardid")).collect(), None => ids };
        assert_eq!(deck.len(), 8, "deck has 8 cards ({deck:?})");
        assert!(deck.contains(&109909), "deck has the trial gear 109909");
        assert_eq!(deck.iter().filter(|id| **id >= 109940 && **id < 109999 && **id != 109909).count(), 2, "deck has two battle items");
        assert!(!c.log.iter().any(|f| f.cmd == 1111 && f.body.gi("reconnect") == 2 && !team_of(&f.body, uid, true).map(|t| t.ga("initskills").is_empty()).unwrap_or(true)), "no exchange offered");
        crate::battle_flow::abandon_battle(uid);
    });
}

// ----------------------------------------------------------------------------------------------------------------------------------
// The turn clock (turnclock.rs): the rules, then a battle vs the AI in real time: a turn that runs out without a card is followed by a
// 20 s one, a card brings the full time back and later cards add time; both clocks (1117).
#[test]
fn turn_clock_rules() {
    use crate::turnclock::extend_turn;
    assert_eq!(extend_turn(30_000, 0, 60_000, 60, false), 61_500, "mid-turn: +1.5 s");
    assert_eq!(extend_turn(500, 0, 60_000, 60, false), 60_500, "never more than 60 s on the clock");
    assert_eq!(extend_turn(100_000, 0, 119_000, 60, false), 120_000, "not past 120 s");
    assert_eq!(extend_turn(100_000, 0, 120_000, 60, false), 120_000, "at 120 s nothing");
    assert_eq!(extend_turn(58_000, 0, 60_000, 60, false), 60_000, "too late (the client has locked the hand)");
    assert_eq!(extend_turn(5_000, 0, 20_000, 60, true), 61_500, "back from away: full time");
    let mut end = 60_000;
    for i in 1..=15 { end = extend_turn(i * 5000, 0, end, 60, false); }
    assert_eq!(end, 82_500, "15 cards, one every 5 s");
}

#[test]
fn turn_clock_in_a_live_battle() {
    run(&[("MT_HUMAN_FIRST", "1"), ("MT_FAST", "1"), ("MT_NO_MULLIGAN", "1"), ("MT_TURN_SECS", "30")], async {
        crate::battle_net::register();
        let uid = 9_200_040;
        let mut c = Client::new(uid, "10.9.0.6");
        let clocks = |c: &Client| -> Vec<(f64, f64)> { c.log.iter().filter(|f| f.cmd == 1117 && f.body.gt("teamid") == uid.to_string()).map(|f| (f.body.gf("endtime"), f.at.elapsed().as_secs_f64())).collect() };
        let t0 = crate::util::now_ms() as f64 / 1000.0;
        let left = |c: &Client, i: usize| -> f64 { let f = c.log.iter().filter(|f| f.cmd == 1117 && f.body.gt("teamid") == uid.to_string()).nth(i).unwrap(); let age = f.at.elapsed().as_secs_f64(); f.body.gf("endtime") - (crate::util::now_ms() as f64 / 1000.0 - age) };
        let _ = (t0, &clocks);
        crate::battle_flow::start_battle(&[c.s.clone()], 5, None, Default::default());
        c.call(1605, json!({ "ty": 1 }));
        wait_on(&mut c, 1500).await;
        let n = |c: &Client| c.log.iter().filter(|f| f.cmd == 1117 && f.body.gt("teamid") == uid.to_string()).count();
        assert!((left(&c, 0) - 30.0).abs() <= 1.6, "first turn: {:.1} s", left(&c, 0));
        for _ in 0..900 { if n(&c) >= 2 { break; } wait_on(&mut c, 100).await; }
        assert_eq!(n(&c), 2, "the idle turn ran out, next own turn came");
        assert!((left(&c, 1) - 20.0).abs() <= 1.6, "turn after an idle one: {:.1} s", left(&c, 1));
        wait_on(&mut c, 5000).await;
        c.call(1111, json!({}));
        wait(50).await; c.drain();
        let last = c.last(1111).unwrap().body.clone();
        let me = team_of(&last, uid, true).unwrap().clone();
        let foe = team_of(&last, uid, false).unwrap().clone();
        c.clear();
        let target = foe.ga("cells").iter().find(|x| x.gf("hpnow") > 0.0).map(|x| x.gt("cellid")).unwrap_or_default();
        let mut plays = 0;
        for card in me.ga("nowskills") {
            let before = n(&c);
            c.event("UseCardEvent", json!({ "cardid": card.gt("uid"), "atkteamid": uid.to_string(), "atkcellid": card.gt("cellid"), "defcellid": target }));
            wait_on(&mut c, 1000).await;
            if n(&c) > before { plays += 1; }
        }
        assert!(plays >= 2, "cards that moved the clock: {plays}");
        let ends: Vec<f64> = c.log.iter().filter(|f| f.cmd == 1117 && f.body.gt("teamid") == uid.to_string()).map(|f| f.body.gf("endtime")).collect();
        assert!(ends.windows(2).all(|w| w[1] >= w[0]), "the end only moves later: {ends:?}");
        crate::battle_flow::abandon_battle(uid);
    });
}

// ----------------------------------------------------------------------------------------------------------------------------------
// Card trades (live report 2026-12-05): the publisher is paid through 1942 "collect", which the 2.1 client never sends, so the server
// settles by itself: a push to an online publisher on accept, when the Circle opens, at login. Expired offers are refunded the same way.
#[test]
fn card_trades_settle_without_the_collect_request() {
    run(&[], async {
        crate::circle::register();
        const GOLD_A: i64 = 120248; const GOLD_B: i64 = 120237; // two gold hero cards (1 copy per side)
        let (ua, ub, uc) = (9_200_051, 9_200_052, 9_200_053);
        let have = |uid: i64, id: i64| crate::players::load_player(uid).unwrap().ga("items").iter().find(|i| i.gi("itemid") == id).map(|i| i.gi("itemnum")).unwrap_or(0);
        let set_item = |uid: i64, id: i64, n: i64| { let mut p = crate::players::load_player(uid).unwrap(); let h = have(uid, id); crate::players::add_item(&mut p, id, n - h); crate::players::save_player(&p); };
        let mut a = Client::new(ua, "10.9.1.1");
        let mut b = Client::new(ub, "10.9.1.2");
        for u in [ua, ub] { set_item(u, GOLD_A, 1); set_item(u, GOLD_B, 1); }

        // 1. both online: A offers GOLD_A for GOLD_B, B accepts -> A is paid at once by a pushed response1942
        a.call(1940, json!({ "swapOutItemId": GOLD_A, "swapInItemId": GOLD_B }));
        let offer = a.last(1940).map(|f| f.body.g("info").clone()).unwrap_or(Value::Null);
        assert!(offer.gi("tweetId") != 0 && have(ua, GOLD_A) == 0, "offer posted (tweet {}), A holds GOLD_A {}", offer.gi("tweetId"), have(ua, GOLD_A));
        b.call(1941, json!({ "tweetId": offer.g("tweetId") }));
        assert!(have(ub, GOLD_A) == 2 && have(ub, GOLD_B) == 0, "B after accepting: GOLD_A {}, GOLD_B {}", have(ub, GOLD_A), have(ub, GOLD_B));
        a.drain();
        let push = a.last(1942).map(|f| f.body.clone()).expect("A gets response1942 pushed");
        assert!(push.gi("tweetId") == offer.gi("tweetId") && push.ga("items").iter().any(|i| i.g("realAward").g("bagitem").gi("itemid") == GOLD_B && i.g("realAward").g("bagitem").gi("itemnum") == 2), "1942 payload {push}");
        assert!(have(ua, GOLD_A) == 0 && have(ua, GOLD_B) == 2, "A after the trade: GOLD_A {}, GOLD_B {}", have(ua, GOLD_A), have(ua, GOLD_B));
        a.clear();
        a.call(1933, json!({ "page": 0, "cricleType": 4 }));
        assert!(a.last(1942).is_none() && have(ua, GOLD_B) == 2, "no second payout when the Circle opens");

        // 2. publisher offline: paid at the next login. This time B publishes (A used today's gold offer) and goes offline before A accepts.
        set_item(ua, GOLD_A, 1); set_item(ua, GOLD_B, 1); set_item(ub, GOLD_A, 1); set_item(ub, GOLD_B, 1);
        b.call(1940, json!({ "swapOutItemId": GOLD_B, "swapInItemId": GOLD_A }));
        let offer2 = b.last(1940).map(|f| f.body.g("info").clone()).unwrap_or(Value::Null);
        drop(b); // B goes offline
        a.call(1941, json!({ "tweetId": offer2.g("tweetId") }));
        assert!(offer2.gi("tweetId") != 0 && have(ub, GOLD_A) == 1 && have(ub, GOLD_B) == 0, "offline publisher: nothing paid yet (B GOLD_A {})", have(ub, GOLD_A));
        let mut pb = crate::players::load_player(ub).unwrap();
        crate::circle::settle_swaps_at_login(&mut pb);
        crate::players::save_player(&pb);
        assert!(have(ub, GOLD_A) == 2 && have(ub, GOLD_B) == 0, "paid at login: B GOLD_A {}, GOLD_B {}", have(ub, GOLD_A), have(ub, GOLD_B));
        let mut pb = crate::players::load_player(ub).unwrap();
        crate::circle::settle_swaps_at_login(&mut pb);
        crate::players::save_player(&pb);
        assert_eq!(have(ub, GOLD_A), 2, "second login pays nothing more");

        // 3. cancel then post again the same day (live report 2026-12-06: "cancel post -> error 2, can't post any change")
        let mut c = Client::new(uc, "10.9.1.3");
        set_item(uc, GOLD_A, 1);
        c.call(1940, json!({ "swapOutItemId": GOLD_A, "swapInItemId": GOLD_B }));
        let offer3 = c.log.iter().rev().find(|f| f.cmd == 1940 && f.err == 0).map(|f| f.body.g("info").clone()).unwrap_or(Value::Null);
        c.call(1943, json!({ "tweetId": offer3.g("tweetId") }));
        assert!(offer3.gi("tweetId") != 0 && have(uc, GOLD_A) == 1, "cancel refunds the card: C GOLD_A {}", have(uc, GOLD_A));
        c.clear();
        c.call(1940, json!({ "swapOutItemId": GOLD_A, "swapInItemId": GOLD_B }));
        let again = c.last(1940).unwrap();
        assert!(again.err == 0 && again.body.g("info").gi("tweetId") != 0, "posting again after a cancel works (errcode {})", again.err);
        c.clear();
        set_item(uc, GOLD_A, 1);
        c.call(1940, json!({ "swapOutItemId": GOLD_A, "swapInItemId": GOLD_B }));
        assert_eq!(c.last(1940).map(|f| f.err), Some(160498), "a second open offer is still refused");
    });
}

// Matchmaking (live report 2026-12-05: phone 331 stars + PC 0 stars queued Standard together, no match). Two waiting humans in the same
// queue now always meet; ranked stays apart from casual.
#[test]
fn matchmaking_pairs_waiting_humans() {
    run(&[("MT_AI_MATCH_SECS", "60")], async {
        crate::battle_net::register();
        let set = |uid: i64, stars: i64, ranked: bool| {
            let mut p = crate::players::load_player(uid).unwrap();
            crate::arena::arena_of(&mut p).put("stars", stars);
            p["rankedMode"] = json!(ranked);
            crate::players::save_player(&p);
        };
        let queue = |c: &mut Client| c.call(1443, json!({ "itype": 1, "battleType": 5 }));
        let cancel = |c: &mut Client| c.call(1443, json!({ "itype": 2, "battleType": 5 }));
        // 1. 331 vs 0 stars, both casual: matched
        let (ua, ub, uc, ud, ue) = (9_200_061, 9_200_062, 9_200_063, 9_200_064, 9_200_065);
        let mut a = Client::new(ua, "10.9.2.1"); let mut b = Client::new(ub, "10.9.2.2");
        set(ua, 331, false); set(ub, 0, false);
        queue(&mut a); queue(&mut b);
        wait(1500).await;
        assert!(crate::battle_flow::active_battle(ua) && crate::battle_flow::active_battle(ub), "casual 331 vs 0 stars matched");
        // 2. ranked does not meet casual
        let mut c = Client::new(uc, "10.9.2.3"); let mut d = Client::new(ud, "10.9.2.4");
        set(uc, 10, true); set(ud, 10, false);
        queue(&mut c); queue(&mut d);
        wait(1500).await;
        assert!(!crate::battle_flow::active_battle(uc) && !crate::battle_flow::active_battle(ud), "ranked vs casual not matched");
        cancel(&mut c); cancel(&mut d);
        // 3. ranked 10 vs 310 stars: matched (ranked)
        let mut e = Client::new(ue, "10.9.2.5");
        set(ue, 310, true);
        queue(&mut c); queue(&mut e);
        wait(1500).await;
        assert!(crate::battle_flow::active_battle(uc) && crate::battle_flow::active_battle(ue), "ranked 10 vs 310 stars matched");
        for u in [ua, ub, uc, ue] { crate::battle_flow::abandon_battle(u); }
    });
}

// A planned battle is self-contained (battle_flow::plan_battle / launch_battle): the record alone carries what running the battle needs from the
// players (snapshots, collects, flash cards), so a battle host can run it with no player data. Rebuilt from the record only, a team's meta is
// what the normal start gives it.
#[test]
fn planned_battle_record_is_self_contained() {
    run(&[("MT_AI_MATCH_SECS", "60")], async {
        let (ua, ub) = (9_200_071, 9_200_072);
        let a = Client::new(ua, "10.9.3.1"); let b = Client::new(ub, "10.9.3.2");
        let mut p = crate::players::load_player(ua).unwrap();
        p["myCollects"] = json!([101, 102]);
        p["flashCards"] = json!({ "5": 7 });
        crate::players::save_player(&p);
        let opts = crate::battle_flow::StartOpts::default();
        let rec = crate::battle_flow::plan_battle(&[ua, ub], 5, None, &opts).expect("planned");
        assert_eq!(rec.ga("teams").len(), 2);
        let (_, meta) = crate::battle_flow::assemble(&rec, None).expect("assembled from the record alone");
        let mine = meta.iter().find(|m| m.user_id == ua).expect("team of ua");
        assert_eq!(mine.my_collects, vec![101, 102]);
        assert_eq!(mine.flash_cards.get(&5), Some(&7));
        // launching from the record starts the battle for both players
        crate::battle_flow::launch_battle(&[a.s.clone(), b.s.clone()], rec, None, &opts);
        assert!(crate::battle_flow::active_battle(ua) && crate::battle_flow::active_battle(ub), "battle launched from its record");
        for u in [ua, ub] { crate::battle_flow::abandon_battle(u); }
    });
}

// Boss mode (bossmode.rs): ranking order, best fight only, tries a day, rewards once a week by mail, a fight that ends just after the reset.
#[test]
fn boss_mode_weeks_tries_and_rewards() {
    run(&[], async {
        use crate::bossmode as B;
        crate::battle_net::register();
        B::register();
        let users: Vec<i64> = (0..12).map(|i| 9_200_100 + i).collect();
        let mut clients: Vec<Client> = users.iter().enumerate().map(|(i, u)| Client::new(*u, &format!("10.9.3.{}", i + 1))).collect();
        let now = crate::util::now_sec();
        let w = B::week_of(now);
        let boss = B::boss_of_week(w);
        for (i, u) in users.iter().enumerate() { B::record_score(*u, &boss, 100 * (i as i64 + 1), now + i as i64); }
        let order: Vec<i64> = B::ranking(w).iter().map(|r| r.0).collect();
        let mut rev = users.clone(); rev.reverse();
        assert_eq!(order, rev, "ranking");
        assert_eq!(B::record_score(users[0], &boss, 50, now).gi("best"), 100, "a worse fight does not count");
        let same = B::record_score(users[0], &boss, 100 * users.len() as i64, now + 500);
        assert_eq!(same.gi("rank"), 2, "same damage later: behind");
        assert_eq!(same.gi("record"), 1, "new best");

        let c = &mut clients[3];
        let u3 = users[3];
        c.call(9140, json!({}));
        assert_eq!(c.last(9140).unwrap().body.gi("tries"), 3, "tries at first");
        let mut errs: Vec<String> = vec![];
        for i in 0..4 {
            c.clear();
            c.call(9141, json!({}));
            errs.push(c.last(9141).unwrap().body.gt("err"));
            if i == 0 {
                assert_eq!(crate::battle_flow::battle_type_of(u3), 15, "the battle starts");
                c.clear();
                c.call(9141, json!({}));
                assert_eq!(c.last(9141).unwrap().body.gt("err"), "busy", "not while in it");
            }
            crate::battle_flow::abandon_battle(u3);
        }
        assert_eq!(errs, ["", "", "", "tries"], "3 fights, then no more");
        c.clear();
        c.call(9140, json!({}));
        let st = c.last(9140).unwrap().body.clone();
        let want_rank = 1 + B::ranking(w).iter().position(|r| r.0 == u3).unwrap() as i64;
        assert!(st.gt("boss") == boss && st.gi("tries") == 0 && st.gi("best") == 400 && st.gi("rank") == want_rank && st.gi("players") == users.len() as i64 && st.ga("rows").len() == users.len(),
            "window: boss {}, tries {}, best {}, rank {} (want {want_rank}), players {}, rows {}", st.gt("boss"), st.gi("tries"), st.gi("best"), st.gi("rank"), st.gi("players"), st.ga("rows").len());

        let mails = |u: i64| -> Vec<Value> { crate::players::load_player(u).unwrap().ga("mails").iter().filter(|m| m.gs("title") == "Weekly Boss rewards").cloned().collect() };
        let end = crate::schedule::EPOCH + (w + 1) * 7 * 86400;
        B::settle(end + 60);
        assert!(users.iter().all(|u| mails(*u).is_empty()), "no rewards right after the reset");
        let order: Vec<i64> = B::ranking(w).iter().map(|r| r.0).collect();
        B::settle(end + 2 * 3600);
        B::settle(end + 3 * 3600);
        assert!(users.iter().all(|u| mails(*u).len() == 1), "one mail each");
        let got: Vec<Vec<i64>> = [0, 1, 2, 3, 9, 10].iter().map(|i| mails(order[*i])[0].ga("attachment").iter().map(|a| a.gi("num")).collect()).collect();
        assert_eq!(got, vec![vec![60, 3, 2], vec![45, 3, 1], vec![45, 3, 1], vec![30, 2], vec![30, 2], vec![15, 1]], "rewards by rank");
        assert_eq!(B::record_score(users[1], &boss, 99_999, end + 3 * 3600).gi("record"), 0, "a fight that ends after the rewards counts for nothing");
        assert!(B::ranking(w + 1).is_empty() && B::boss_of_week(w + 1) != boss, "next week starts empty, with another boss");
        let next = B::boss_of_week(w + 1);
        let end2 = end + 7 * 86400;
        B::record_score(users[2], &next, 700, end2 - 60);
        let r = B::record_score(users[1], &next, 800, end2 + 600).gi("rank");
        assert_eq!((r, B::ranking(w + 1).len(), B::ranking(w + 2).len()), (1, 2, 0), "a fight that ends just after the reset counts for last week");
    });
}

// ----------------------------------------------------------------------------------------------------------------------------------
// Social system check with scripted accounts (follows, profile, Circle, card trade, friendly match). The TS tool ran against a live
// server over TCP; here the same requests go through the registered handlers and the pushes are read from each session's channel.
fn any_of_frame(a: &Value) -> (String, Value) {
    crate::battle_flow::unpack_events(&json!([a.clone()])).into_iter().next().unwrap_or_default()
}
fn pushes<'a>(c: &'a Client, cmd: i64) -> impl Iterator<Item = &'a Frame> { c.log.iter().filter(move |f| f.cmd == cmd) }
async fn pump(ms: u64, cs: &mut [&mut Client]) {
    let end = Instant::now() + Duration::from_millis(ms);
    while Instant::now() < end { wait(50).await; for c in cs.iter_mut() { c.drain(); } }
}

#[test]
fn social_follows_circle_trade_and_friendly_match() {
    run(&[], async {
        crate::social::register(); crate::circle::register(); crate::friendbattle::register(); crate::battle_net::register(); crate::lobby::register();
        crate::profile::register(); crate::collects::register();
        let (ua, ub, uc) = (9_200_201, 9_200_202, 9_200_203);
        let mut a = Client::new(ua, "10.9.4.1");
        let mut b = Client::new(ub, "10.9.4.2");
        let name_b = crate::players::load_player(ub).unwrap().gt("nickname");
        macro_rules! sync { () => {{ a.drain(); b.drain(); }}; }

        // ---- search + follow
        a.call(1901, json!({ "friendID": ub }));
        assert_eq!(a.last(1901).unwrap().body.ga("friends")[0].g("friend").gi("friendID"), ub, "1901 finds B by id");
        a.clear();
        a.call(1901, json!({ "friendID": 99_999_999 }));
        assert!(a.last(1901).unwrap().body.ga("friends").is_empty(), "1901 unknown id -> empty list");
        a.clear(); b.clear();
        a.call(1902, json!({ "friendIDs": [ub], "status": 2 })); sync!();
        let r = a.last(1902).unwrap();
        assert!(r.err == 0 && r.body.gi("status") == 0, "1902 follow answered status 0");
        let fan = pushes(&b, 1910).find(|f| f.body.ga("friends").first().map(|x| x.gi("ty")) == Some(2)).expect("B gets 1910 ty 2");
        assert_eq!(fan.body.ga("friends")[0].g("friend").gi("friendID"), ua, "B gets 1910 ty 2 (new follower A)");
        let fol = pushes(&a, 1910).find(|f| f.body.ga("friends").first().map(|x| x.gi("ty")) == Some(1)).expect("A gets 1910 ty 1");
        assert_eq!(fol.body.ga("friends")[0].g("friend").gi("followStat"), 1, "A gets 1910 ty 1 with followStat 1 (I follow)");
        a.clear();
        a.call(1608, json!({ "userId": ub }));
        let prof = a.last(1608).unwrap().body.clone();
        assert!(prof.gi("friendState") == 3 && prof.gb("attention") && prof.gi("fans") == 1, "1608 A->B friendState 3, fans 1 (got {}/{})", prof.gi("friendState"), prof.gi("fans"));
        b.call(1902, json!({ "friendIDs": [ua], "status": 2 })); sync!();
        a.clear();
        a.call(1608, json!({ "userId": ub }));
        assert_eq!(a.last(1608).unwrap().body.gi("friendState"), 2, "1608 mutual follow -> friendState 2");
        b.clear();
        b.call(1972, json!({ "page": 0, "type": 4 }));
        assert!(b.last(1972).unwrap().body.ga("socialBeings").iter().any(|f| f.gi("friendID") == ua), "1972 B visitors include A");
        b.clear();
        b.call(1608, json!({ "userId": ub }));
        assert!(b.last(1608).unwrap().body.gi("vistors") >= 1, "B's own profile shows visitors");
        a.clear();
        a.call(1972, json!({ "page": 0, "type": 1 }));
        let following = a.last(1972).unwrap().body.clone();
        assert!(following.ga("socialBeings")[0].gi("followStat") == 2 && following.gi("count") == 1, "1972 A following: B mutual");

        // ---- Circle
        a.clear(); b.clear();
        a.call(1931, json!({ "publisherId": ua, "tweet": "Hello Circle!", "tweetType": 0 })); sync!();
        assert_eq!(a.last(1931).unwrap().err, 0, "1931 text post");
        let (name, posted) = any_of_frame(pushes(&a, 1934).next().expect("1934 push").body.g("tweet"));
        assert!(name == "Tweet" && posted.gs("content") == "Hello Circle!", "1934 push carries my Tweet");
        let tweet_id = posted.gt("tweetId");
        b.clear();
        b.call(1933, json!({ "page": 0, "cricleType": 0 }));
        assert!(b.last(1933).unwrap().body.ga("tweets").iter().any(|t| any_of_frame(t).1.gt("tweetId") == tweet_id), "1933 B following feed has A's post");
        b.clear();
        b.call(1932, json!({ "tweetId": tweet_id, "publisherId": ua, "content": "Nice!", "cricleType": 0 })); sync!();
        let r = b.last(1932).unwrap();
        assert!(r.err == 0 && r.body.gt("tweetId") == tweet_id, "1932 comment");
        let upd = pushes(&b, 1935).map(|f| any_of_frame(f.body.g("tweet")).1).find(|t| t.gt("tweetId") == tweet_id).expect("1935 push");
        let reply = upd.ga("replys").first().cloned().unwrap_or(Value::Null);
        assert!(reply.gs("reviewerContent") == "Nice!" && reply.gs("nickName") == name_b, "1935 push shows the comment with B's name");
        b.clear();
        b.call(1939, json!({ "userId": ua, "tweetId": tweet_id, "cricleType": 3 })); sync!();
        assert!(pushes(&b, 1935).any(|f| any_of_frame(f.body.g("tweet")).1.ga("likes").iter().any(|l| int(l) == ub)), "1939 like -> 1935 with B in likes");
        a.clear();
        a.call(1933, json!({ "page": 0, "cricleType": 1 }));
        let off = a.last(1933).unwrap().body.clone();
        assert!(off.gi("count") > 10 && any_of_frame(&off.ga("tweets")[0]).0 == "OfficeTweet", "1933 Official tab: {} OfficeTweets", off.gi("count"));
        a.clear();
        a.call(1933, json!({ "page": 0, "cricleType": 4 }));
        assert_eq!(a.last(1933).unwrap().body.gi("count"), 1, "1933 Mine has my post");
        let career = crate::players::load_player(ua).unwrap();
        assert_eq!(career.g("career").g("counters").gi("41"), 1, "career counter 41 (Circle posts) = 1");

        // ---- card trade across rarities (Gold:Silver:Bronze = 1:3:6): A offers 1x gold card X for 3x silver card Y; B accepts; A collects.
        let now = crate::util::now_sec();
        let heroes = crate::cfg::table("Cfg_Hero_Json");
        let of_rare = |r: i64| -> Vec<i64> { crate::cfg::table("Cfg_Item_Json").as_object().unwrap().values().filter(|i| i.gi("itemType") == 3 && heroes.g(&i.gt("para1")).gi("rare") == r
            && heroes.g(&i.gt("para1")).gi("active") == 1 && i.gi("beginDate") < now).map(|i| i.gi("itemId")).collect() };
        let (x, y) = (of_rare(3)[0], of_rare(2)[0]);
        drop(a); drop(b);
        let (mut a, mut b) = (Client::new(ua, "10.9.4.1"), Client::new(ub, "10.9.4.2"));
        { let mut pa = crate::players::load_player(ua).unwrap(); crate::players::add_item(&mut pa, x, 1); crate::players::save_player(&pa); }
        { let mut pb = crate::players::load_player(ub).unwrap(); crate::players::add_item(&mut pb, y, 3); crate::players::add_item(&mut pb, x, 1); crate::players::save_player(&pb); }
        let have = |u: i64, id: i64| crate::players::load_player(u).unwrap().ga("items").iter().find(|i| i.gi("itemid") == id).map(|i| i.gi("itemnum")).unwrap_or(0);
        let x_before = have(ua, x);
        a.clear(); b.clear();
        a.call(1940, json!({ "swapOutItemId": x, "swapInItemId": y })); a.drain();
        assert_eq!(a.last(1940).unwrap().err, 0, "1940 offer {x} for {y}");
        let swap_id = pushes(&a, 1934).map(|f| any_of_frame(f.body.g("tweet"))).find(|(n, _)| n == "SwapInfo").map(|(_, t)| t.gt("tweetId")).expect("SwapInfo push");
        assert_eq!(have(ua, x), x_before - 1, "the offered gold copy is held");
        a.clear();
        a.call(1940, json!({ "swapOutItemId": x, "swapInItemId": y }));
        assert_ne!(a.last(1940).unwrap().err, 0, "second open offer refused");
        b.clear();
        b.call(1933, json!({ "page": 0, "cricleType": 3 }));
        assert!(b.last(1933).unwrap().body.ga("tweets").iter().any(|t| any_of_frame(t).1.gt("tweetId") == swap_id), "B sees the offer in World");
        a.clear(); b.clear();
        b.call(1941, json!({ "tweetId": swap_id })); a.drain();
        let r = b.last(1941).unwrap();
        assert!(r.err == 0 && r.body.ga("items2")[0].g("originAward").g("bagitem").gi("itemid") == x, "1941 B accepts, receives X");
        a.call(1942, json!({}));
        let got = pushes(&a, 1942).find(|f| f.body.gt("tweetId") == swap_id && f.body.ga("items").first().map(|i| i.g("realAward").g("bagitem").gi("itemid")) == Some(y));
        assert!(got.is_some(), "1942 A collects Y");
        assert!(have(ua, y) >= 3, "A owns the 3 silver Y copies");
        assert_eq!(have(ub, y), 0, "B gave its 3 silver Y copies");

        // ---- friendly match: A invites B (type 3 fair), B accepts, decks, battle, A surrenders -> 1920 to both
        a.clear(); b.clear();
        a.call(1911, json!({ "friendID": ub, "status": 1, "batteType": 3 })); b.drain();
        let inv = pushes(&b, 1913).find(|f| f.body.gi("status") == 1).expect("B gets 1913 invite");
        assert!(inv.body.g("friend").gi("friendID") == ua && inv.body.gi("battleType") == 3, "B gets 1913 invite from A");
        b.call(1912, json!({ "friendID": ua, "status": 1, "batteType": 3 })); a.drain();
        assert!(pushes(&a, 1913).any(|f| f.body.gi("status") == 7) && pushes(&b, 1913).any(|f| f.body.gi("status") == 7), "both get 1913 status 7 (choose deck)");
        a.clear(); b.clear();
        a.call(1914, json!({ "ty": 1, "lupIdx": 0, "friendId": ub, "iType": 3 }));
        b.call(1914, json!({ "ty": 1, "lupIdx": 0, "friendId": ua, "iType": 3 }));
        pump(3000, &mut [&mut a, &mut b]).await;
        assert!(pushes(&a, 1913).any(|f| f.body.gi("status") == 9), "A gets 1913 status 9");
        let (s1, s2) = (a.first(1111).map(|f| f.body.clone()).expect("A 1111"), b.first(1111).map(|f| f.body.clone()).expect("B 1111"));
        assert!(s1.gi("battleType") == 3 && s2.gt("battleId") == s1.gt("battleId"), "battle {} type 3 started for both", s1.gt("battleId"));
        let lv = s1.ga("teams")[0].ga("cells")[0].gi("lv");
        assert_eq!(lv, 10, "fair match levels heroes to 10 (got {lv})");
        a.clear(); b.clear();
        a.call(1605, json!({ "ty": 1 })); b.call(1605, json!({ "ty": 1 }));
        pump(2500, &mut [&mut a, &mut b]).await;
        // both keep their opening hands (DiscardEvent with nothing), so the hands are dealt
        a.event("DiscardEvent", json!({ "cardids": [] })); b.event("DiscardEvent", json!({ "cardids": [] }));
        pump(1500, &mut [&mut a, &mut b]).await;
        // a spectator (C watches A): the client draws the watched player's hand face up, so it gets A's real cards and B's masked (1000)
        let mut c = Client::new(uc, "10.9.4.3");
        c.call(1130, json!({ "requserid": uc, "lookuserid": ua, "ty": 1, "name": "C" }));
        let w = c.first(1111).map(|f| f.body.clone()).expect("spectator 1111");
        let (ta, tb) = (team_of(&w, ua, true).cloned().unwrap(), w.ga("teams").iter().find(|t| t.gt("teamid") == ub.to_string()).cloned().unwrap());
        assert!(w.gi("reconnect") == 3 && !ta.ga("nowskills").is_empty() && ta.ga("nowskills").iter().all(|x| x.gi("cardid") != 1000), "spectator gets the watched player's hand");
        assert!(!tb.ga("nowskills").is_empty() && tb.ga("nowskills").iter().all(|x| x.gi("cardid") == 1000), "spectator gets the other hand masked");
        a.clear(); b.clear();
        a.call(1113, json!({ "op": 1 }));
        pump(3000, &mut [&mut a, &mut b]).await;
        let (ra, rb) = (a.last(1920).map(|f| f.body.clone()).expect("A 1920"), b.last(1920).map(|f| f.body.clone()).expect("B 1920"));
        assert!(ra.gi("battleResult") == 2 && rb.gi("battleResult") == 1 && ra.gi("endType") == 2, "1920 result: A lost (surrender), B won");
        a.clear();
        a.call(1972, json!({ "page": 0, "type": 3 }));
        assert!(a.last(1972).unwrap().body.ga("socialBeings").iter().any(|f| f.gi("friendID") == ub), "1972 A opponents include B");

        // ---- unfollow
        a.clear(); b.clear();
        a.call(1903, json!({ "friendID": ub })); b.drain();
        assert!(pushes(&b, 1910).any(|f| f.body.ga("friends").first().map(|x| x.gi("opt")) == Some(2)), "B gets 1910 opt 2");
        a.clear();
        a.call(1608, json!({ "userId": ub }));
        assert_eq!(a.last(1608).unwrap().body.gi("friendState"), 1, "1903 unfollow -> friendState 1 (they still follow me)");
        crate::battle_flow::abandon_battle(ua); crate::battle_flow::abandon_battle(ub);
    });
}
