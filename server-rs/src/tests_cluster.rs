//! End-to-end tests of the regional cluster (cluster.rs): a central server and a node run on two threads of this process (each thread has its
//! own server state, as in two processes) and talk over real localhost sockets; the players are plain TCP clients speaking the game protocol.
use crate::cluster::{self, NodeOpts};
use crate::jx::Jx;
use crate::{game, proto};
use serde_json::{json, Value};
use std::future::Future;
use std::io::{Read, Write};
use std::net::TcpStream;
use std::pin::Pin;
use std::sync::mpsc;
use std::time::{Duration, Instant};

type Job = (Box<dyn FnOnce() -> Value + Send>, mpsc::Sender<Value>);

/// A server thread: runs `boot` on its own runtime, then answers `call`s (closures that run on that thread, to look at its state).
struct Side { jobs: tokio::sync::mpsc::UnboundedSender<Job>, stop: Option<tokio::sync::oneshot::Sender<()>>, th: Option<std::thread::JoinHandle<()>> }
impl Side {
    fn call(&self, f: impl FnOnce() -> Value + Send + 'static) -> Value {
        let (tx, rx) = mpsc::channel();
        self.jobs.send((Box::new(f), tx)).expect("side is gone");
        rx.recv_timeout(Duration::from_secs(10)).expect("side did not answer")
    }
    fn stop(&mut self) {
        if let Some(s) = self.stop.take() { let _ = s.send(()); }
        if let Some(t) = self.th.take() { let _ = t.join(); }
    }
}
impl Drop for Side { fn drop(&mut self) { self.stop(); } }

fn spawn_side(boot: Box<dyn FnOnce() -> Pin<Box<dyn Future<Output = Value>>> + Send>) -> (Side, Value) {
    let (jobs_tx, mut jobs_rx) = tokio::sync::mpsc::unbounded_channel::<Job>();
    let (stop_tx, mut stop_rx) = tokio::sync::oneshot::channel::<()>();
    let (ready_tx, ready_rx) = mpsc::channel::<Value>();
    let th = std::thread::spawn(move || {
        let rt = tokio::runtime::Builder::new_current_thread().enable_all().build().unwrap();
        let local = tokio::task::LocalSet::new();
        local.block_on(&rt, async move {
            let info = boot().await;
            let _ = ready_tx.send(info);
            loop {
                tokio::select! {
                    _ = &mut stop_rx => break,
                    j = jobs_rx.recv() => match j { Some((f, reply)) => { let _ = reply.send(f()); } None => break },
                }
            }
        });
    });
    let info = ready_rx.recv_timeout(Duration::from_secs(20)).expect("side did not start");
    (Side { jobs: jobs_tx, stop: Some(stop_tx), th: Some(th) }, info)
}

fn start_central(tag: &str, users: usize) -> (Side, u16, u16, Vec<(i64, String)>) {
    let tag = tag.to_string();
    let (side, info) = spawn_side(Box::new(move || Box::pin(async move {
        crate::register_all();
        let cport = cluster::start_central("127.0.0.1", 0).await;
        let gport = game::start_game_on(0).await;
        let accts: Vec<Value> = (0..users).map(|i| { let uid = crate::accounts::device_account(&format!("cluster-{tag}-{i}")); json!({ "uid": uid, "token": crate::accounts::new_session(uid) }) }).collect();
        json!({ "cport": cport, "gport": gport, "accts": accts })
    })));
    let accts = info["accts"].as_array().unwrap().iter().map(|a| (a["uid"].as_i64().unwrap(), a["token"].as_str().unwrap().to_string())).collect();
    (side, info["cport"].as_u64().unwrap() as u16, info["gport"].as_u64().unwrap() as u16, accts)
}

fn start_node(id: &str, cport: u16) -> (Side, u16) {
    let id = id.to_string();
    let (side, info) = spawn_side(Box::new(move || Box::pin(async move {
        crate::battle_net::register_in_battle();
        cluster::start_node(NodeOpts { id, central: format!("127.0.0.1:{cport}"), secret: "test-secret".into(), info: json!({ "continents": ["EU"] }) });
        let gport = game::start_game_on(0).await;
        json!({ "gport": gport })
    })));
    let deadline = Instant::now() + Duration::from_secs(10);
    while !side.call(|| json!(cluster::node_link_up())).as_bool().unwrap() { assert!(Instant::now() < deadline, "node did not link to central"); std::thread::sleep(Duration::from_millis(50)); }
    (side, info["gport"].as_u64().unwrap() as u16)
}

/// One game client over TCP.
struct Wire { s: TcpStream, buf: Vec<u8>, log: Vec<(i64, Value, i64)>, uid: i64 }
impl Wire {
    fn connect(port: u16, uid: i64) -> Wire {
        let s = TcpStream::connect(("127.0.0.1", port)).expect("connect");
        s.set_read_timeout(Some(Duration::from_millis(40))).unwrap();
        Wire { s, buf: vec![], log: vec![], uid }
    }
    fn send(&mut self, cmd: i64, body: Value) {
        let lv2 = proto::msg_type("request", cmd).map(|t| proto::encode(&t, &body).unwrap()).unwrap_or_default();
        let lv2 = { use base64::Engine; base64::engine::general_purpose::STANDARD.encode(lv2) };
        let env = json!({ "fields": { "uid": self.uid, "pyrid": 0, "errcode": 0, "secretkey": 0, "cmdid": cmd, "iszip": false, "tm": crate::util::now_sec() }, "lv2Msg": lv2 });
        let b = proto::encode(&proto::lookup("Protocol.Lv1Msg").unwrap(), &env).unwrap();
        let mut f = ((b.len() + 4) as i32).to_be_bytes().to_vec();
        f.extend(b);
        self.s.write_all(&f).expect("send");
    }
    fn poll(&mut self) -> bool {
        let mut tmp = [0u8; 16384];
        let open = match self.s.read(&mut tmp) {
            Ok(0) => false,
            Ok(n) => { self.buf.extend_from_slice(&tmp[..n]); true }
            Err(e) if e.kind() == std::io::ErrorKind::WouldBlock || e.kind() == std::io::ErrorKind::TimedOut => true,
            Err(_) => false,
        };
        while self.buf.len() >= 4 {
            let n = i32::from_be_bytes(self.buf[..4].try_into().unwrap()) as usize;
            if self.buf.len() < n { break; }
            let frame: Vec<u8> = self.buf.drain(..n).collect();
            let env = proto::decode(&proto::lookup("Protocol.Lv1Msg").unwrap(), &frame[4..], true).expect("envelope");
            let f = env.get("fields").cloned().unwrap_or(json!({}));
            let cmd = f["cmdid"].as_i64().unwrap_or(0);
            let lv2 = { use base64::Engine; base64::engine::general_purpose::STANDARD.decode(env["lv2Msg"].as_str().unwrap_or("")).unwrap_or_default() };
            let body = proto::msg_type("response", cmd).and_then(|t| proto::decode(&t, &lv2, true).ok()).unwrap_or(json!({}));
            self.log.push((cmd, body, f["errcode"].as_i64().unwrap_or(0)));
        }
        open
    }
    /// The first frame of `cmd` not taken yet (waits up to `ms`).
    fn expect(&mut self, cmd: i64, ms: u64) -> Option<(Value, i64)> {
        let end = Instant::now() + Duration::from_millis(ms);
        loop {
            if let Some(i) = self.log.iter().position(|f| f.0 == cmd) { let f = self.log.remove(i); return Some((f.1, f.2)); }
            if Instant::now() > end { return None; }
            if !self.poll() && !self.log.iter().any(|f| f.0 == cmd) { return None; }
        }
    }
    /// Frames of `cmd` that arrive within `ms`.
    fn gather(&mut self, cmd: i64, ms: u64) -> Vec<Value> {
        let end = Instant::now() + Duration::from_millis(ms);
        while Instant::now() < end { self.poll(); }
        let mut out = vec![];
        self.log.retain(|f| if f.0 == cmd { out.push(f.1.clone()); false } else { true });
        out
    }
    fn login(&mut self, token: &str) -> Value {
        self.send(1002, json!({ "uuid": format!("u{}", self.uid), "deviceUuid": "d", "nickName": format!("n{}", self.uid), "languageStr": "English", "channel": "", "userid": self.uid, "logintoken": token }));
        let (body, err) = self.expect(1002, 8000).expect("login answer");
        assert_eq!(err, 0, "login refused");
        body
    }
}

struct Env;
impl Env {
    fn set() -> Env {
        for (k, v) in [("MT_CLUSTER_SECRET", "test-secret"), ("MT_CLUSTER_HOST_MIN_GAIN_MS", "0"), ("MT_AI_MATCH_SECS", "60"), ("MT_FAST", "1"), ("MT_NO_MULLIGAN", "1"), ("MT_CLUSTER_MATCH_LOCAL_WAIT_SECS", "1")] { std::env::set_var(k, v); }
        Env
    }
}
impl Drop for Env { fn drop(&mut self) { for k in ["MT_CLUSTER_SECRET", "MT_CLUSTER_HOST_MIN_GAIN_MS", "MT_AI_MATCH_SECS", "MT_FAST", "MT_NO_MULLIGAN", "MT_CLUSTER_MATCH_LOCAL_WAIT_SECS"] { std::env::remove_var(k); } } }

fn queue(w: &mut Wire) { w.send(1443, json!({ "itype": 1, "battleType": 5 })); assert!(w.expect(1443, 5000).is_some(), "queue answer"); }
fn counts(side: &Side) -> Value {
    side.call(|| json!({ "remote": cluster::remote_count(), "hosted": cluster::hosted_count(), "battles": crate::battle::all_battles().len() }))
}
fn wins(uid: i64) -> Vec<bool> {
    let mut p = crate::players::load_player(uid).expect("player");
    crate::pstats::pstats_of(&mut p).ga("recent").iter().map(|r| r.gb("isWin")).collect()
}

/// Both players are behind one node: the battle runs on that node, the host streams it to central, and central settles it.
#[test]
fn battle_of_two_players_on_one_node_runs_on_the_node_and_is_settled_by_central() {
    let _g = crate::tests_session::LOCK.lock().unwrap_or_else(|e| e.into_inner());
    let _env = Env::set();
    let (central, cport, _cg, users) = start_central("one", 2);
    let (node, ngame) = start_node("eu", cport);
    let (mut a, mut b) = (Wire::connect(ngame, users[0].0), Wire::connect(ngame, users[1].0));
    a.login(&users[0].1);
    b.login(&users[1].1);
    queue(&mut a);
    queue(&mut b);
    // the battle starts on the node: both get the battle (1111) from it
    let (ba, _) = a.expect(1111, 8000).expect("A gets the battle");
    let (bb, _) = b.expect(1111, 8000).expect("B gets the battle");
    assert_eq!(ba["battleId"], bb["battleId"]);
    assert_eq!(counts(&central)["remote"], 1, "central knows it as a hosted battle");
    assert_eq!(counts(&node)["hosted"], 1, "the node runs it");
    assert_eq!(counts(&node)["battles"], 1);
    // scene loaded -> the fight starts (answered by the host)
    a.send(1605, json!({ "ty": 100 }));
    b.send(1605, json!({ "ty": 100 }));
    assert!(a.expect(1605, 3000).is_some() && b.expect(1605, 3000).is_some(), "1605 answered by the host");
    assert!(!a.gather(1112, 1500).is_empty() || !b.gather(1112, 100).is_empty(), "the host sends the opening events");
    // A surrenders: the host answers, ends the battle, and central settles it
    a.send(1113, json!({ "op": 1 }));
    assert!(a.expect(1113, 3000).is_some(), "1113 answered");
    let (ra, _) = a.expect(1444, 8000).expect("A's result");
    let (rb, _) = b.expect(1444, 8000).expect("B's result");
    assert_eq!(ra["battleResult"], 2, "A lost");
    assert_eq!(rb["battleResult"], 1, "B won");
    assert_eq!(wins(users[1].0).last(), Some(&true), "central recorded B's win");
    assert_eq!(wins(users[0].0).last(), Some(&false), "central recorded A's loss");
    std::thread::sleep(Duration::from_millis(300));
    assert_eq!(counts(&central)["remote"], 0);
    assert_eq!(counts(&central)["battles"], 0, "nothing left running on central");
    assert_eq!(counts(&node)["battles"], 0, "nothing left running on the node");
    assert_eq!(counts(&node)["hosted"], 0);
}

/// A player whose connection drops comes back through the node and is handed the running battle again.
#[test]
fn a_player_reconnecting_to_a_hosted_battle_gets_it_back() {
    let _g = crate::tests_session::LOCK.lock().unwrap_or_else(|e| e.into_inner());
    let _env = Env::set();
    let (central, cport, _cg, users) = start_central("re", 2);
    let (node, ngame) = start_node("eu", cport);
    let (mut a, mut b) = (Wire::connect(ngame, users[0].0), Wire::connect(ngame, users[1].0));
    a.login(&users[0].1);
    b.login(&users[1].1);
    queue(&mut a);
    queue(&mut b);
    a.expect(1111, 8000).expect("A gets the battle");
    b.expect(1111, 8000).expect("B gets the battle");
    a.send(1605, json!({ "ty": 100 }));
    b.send(1605, json!({ "ty": 100 }));
    assert!(!a.gather(1112, 1500).is_empty() || !b.gather(1112, 100).is_empty(), "the fight started");
    // A's connection drops and A logs in again
    drop(a);
    std::thread::sleep(Duration::from_millis(300));
    let mut a = Wire::connect(ngame, users[0].0);
    let body = a.login(&users[0].1);
    assert_eq!(body["waitbattle"], 1, "central says a battle is waiting");
    let (re, _) = a.expect(1111, 6000).expect("the host sends the battle again");
    assert_eq!(re["reconnect"], 2);
    // the battle goes on from the new connection: A surrenders
    a.send(1113, json!({ "op": 1 }));
    assert!(a.expect(1113, 3000).is_some(), "the new connection reaches the host");
    let (ra, _) = a.expect(1444, 8000).expect("A's result");
    let (rb, _) = b.expect(1444, 8000).expect("B's result");
    assert_eq!((ra["battleResult"].as_i64(), rb["battleResult"].as_i64()), (Some(2), Some(1)));
    assert_eq!(counts(&central)["remote"], 0);
}

/// One player behind the node, one directly on central: the battle stays on central (a node would be no nearer to both), and the node's
/// player plays through the node's link.
#[test]
fn a_player_behind_a_node_can_play_one_directly_on_central() {
    let _g = crate::tests_session::LOCK.lock().unwrap_or_else(|e| e.into_inner());
    let _env = Env::set();
    let (central, cport, cgame, users) = start_central("mix", 2);
    let (_node, ngame) = start_node("eu", cport);
    let (mut a, mut b) = (Wire::connect(ngame, users[0].0), Wire::connect(cgame, users[1].0));
    a.login(&users[0].1);
    b.login(&users[1].1);
    queue(&mut a);
    queue(&mut b);
    // different places: they pair once the first has waited MT_CLUSTER_MATCH_LOCAL_WAIT_SECS (1 s here)
    a.expect(1111, 8000).expect("A (behind the node) gets the battle");
    b.expect(1111, 8000).expect("B (direct) gets the battle");
    assert_eq!(counts(&central)["remote"], 0, "not hosted on the node");
    assert_eq!(counts(&central)["battles"], 1, "it runs on central");
    a.send(1605, json!({ "ty": 100 }));
    b.send(1605, json!({ "ty": 100 }));
    assert!(a.expect(1605, 3000).is_some() && b.expect(1605, 3000).is_some());
    b.send(1113, json!({ "op": 1 }));
    let (ra, _) = a.expect(1444, 8000).expect("A's result through the node");
    let (rb, _) = b.expect(1444, 8000).expect("B's result");
    assert_eq!((ra["battleResult"].as_i64(), rb["battleResult"].as_i64()), (Some(1), Some(2)));
}

/// The node goes away in the middle of a battle: central continues it from the record it streamed, and the players reconnect to central.
#[test]
fn central_continues_a_battle_when_its_host_node_is_lost() {
    let _g = crate::tests_session::LOCK.lock().unwrap_or_else(|e| e.into_inner());
    let _env = Env::set();
    let (central, cport, cgame, users) = start_central("loss", 2);
    let (mut node, ngame) = start_node("eu", cport);
    let (mut a, mut b) = (Wire::connect(ngame, users[0].0), Wire::connect(ngame, users[1].0));
    a.login(&users[0].1);
    b.login(&users[1].1);
    queue(&mut a);
    queue(&mut b);
    a.expect(1111, 8000).expect("A gets the battle");
    b.expect(1111, 8000).expect("B gets the battle");
    a.send(1605, json!({ "ty": 100 }));
    b.send(1605, json!({ "ty": 100 }));
    assert!(!a.gather(1112, 1500).is_empty() || !b.gather(1112, 100).is_empty(), "the fight started");
    assert_eq!(counts(&central)["remote"], 1);
    node.stop();
    std::thread::sleep(Duration::from_millis(800));
    assert_eq!(counts(&central)["remote"], 0, "no longer hosted");
    assert_eq!(counts(&central)["battles"], 1, "central runs it now");
    // the players come back, straight to central
    let (mut a, mut b) = (Wire::connect(cgame, users[0].0), Wire::connect(cgame, users[1].0));
    assert_eq!(a.login(&users[0].1)["waitbattle"], 1);
    assert_eq!(b.login(&users[1].1)["waitbattle"], 1);
    assert_eq!(a.expect(1111, 6000).expect("the battle again").0["reconnect"], 2);
    assert_eq!(b.expect(1111, 6000).expect("the battle again").0["reconnect"], 2);
    a.send(1113, json!({ "op": 1 }));
    let (ra, _) = a.expect(1444, 8000).expect("A's result");
    let (rb, _) = b.expect(1444, 8000).expect("B's result");
    assert_eq!((ra["battleResult"].as_i64(), rb["battleResult"].as_i64()), (Some(2), Some(1)));
}
