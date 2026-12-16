//! Regional cluster: players connect to the nearest NODE, and PvP battles run on a battle host near them while CENTRAL stays the one server
//! that owns accounts, saves, the match queue and every result. See docs/CLUSTER.md.
//!
//! ```text
//!   client ──> NODE (frame router + battle host) ══ link ══> CENTRAL (everything else)
//! ```
//! * A node accepts the game connections (TCP and WebSocket, as central does) and forwards each client's frames to central over ONE link
//!   (`K_UP` / `K_DOWN`), so central sees an ordinary session per client (`Session.edge` says which node it is behind).
//! * When central starts a battle (`battle_flow::start_battle`) it plans it (`plan_battle`: the self-contained record) and `try_host` picks
//!   the host, the node (or central itself) with the lowest worst-case round trip to the players. A node host runs `launch_battle` from the
//!   record alone (no player data) and streams every action back (`act`). Players on the host's node talk to it directly; a player
//!   anywhere else is reached through central (`K_RELAY`), so central is the switchboard.
//! * When the battle ends, the host only says so (`end`). Central rebuilds the battle from the streamed record (`rebuild_replayed`) and runs
//!   the normal `finish`, so ranks, rewards, tasks, the log and the result screens are settled in one place, exactly as for a local battle.
//! * If a node dies, central restores the battles it hosted from the record it already has, and the players reconnect to central.
use crate::battle::*;
use crate::battle_flow::*;
use crate::config::config;
use crate::game::*;
use crate::jx::*;
use crate::util::*;
use crate::{wgame, winfo, wwarn};
use serde_json::{json, Value};
use std::cell::{Cell, RefCell};
use std::collections::HashMap;
use std::rc::Rc;
use tokio::io::{AsyncReadExt, AsyncWriteExt};
use tokio::sync::mpsc::{unbounded_channel, UnboundedReceiver, UnboundedSender};

// ------------------------------------------------------------------------------------------------ link framing
/// Link message: `[u32 length of kind + body][kind][body]`.
pub const K_UP: u8 = 1; // node -> central: [u64 connection][client bytes (whole game frames)]
pub const K_DOWN: u8 = 2; // central -> node: [u64 connection][bytes for that client]
pub const K_CTRL: u8 = 3; // JSON, both ways
pub const K_RELAY: u8 = 4; // [i64 user id][bytes]: host -> central: frames for that player; central -> host: that player's request (Lv1Msg, no length)

/// Requests of a player in a hosted battle that the host answers (battle_net::register_in_battle). Everything else goes to central.
pub const HOST_CMDS: [i64; 8] = [1605, 1112, 1111, 1113, 1118, 1121, 1122, 1123];

pub type LinkTx = UnboundedSender<Vec<u8>>;

pub fn pack(kind: u8, body: &[u8]) -> Vec<u8> {
    let mut o = Vec::with_capacity(5 + body.len());
    o.extend_from_slice(&((1 + body.len()) as u32).to_be_bytes());
    o.push(kind);
    o.extend_from_slice(body);
    o
}
fn pack_id(kind: u8, id: u64, bytes: &[u8]) -> Vec<u8> {
    let mut b = Vec::with_capacity(8 + bytes.len());
    b.extend_from_slice(&id.to_be_bytes());
    b.extend_from_slice(bytes);
    pack(kind, &b)
}
fn split_id(body: &[u8]) -> Option<(u64, &[u8])> {
    if body.len() < 8 { return None; }
    Some((u64::from_be_bytes(body[..8].try_into().ok()?), &body[8..]))
}
fn ctrl(tx: &LinkTx, v: &Value) { let _ = tx.send(pack(K_CTRL, v.to_string().as_bytes())); }

/// Cuts the byte stream of a link into messages.
#[derive(Default)]
pub struct Unpacker { buf: Vec<u8> }
impl Unpacker {
    pub fn push(&mut self, chunk: &[u8], max: usize) -> Result<Vec<(u8, Vec<u8>)>, String> {
        self.buf.extend_from_slice(chunk);
        let mut out = vec![];
        let mut off = 0;
        loop {
            if self.buf.len() - off < 4 { break; }
            let len = u32::from_be_bytes(self.buf[off..off + 4].try_into().unwrap()) as usize;
            if len < 1 || len > max { return Err(format!("bad link message length {len}")); }
            if self.buf.len() - off < 4 + len { break; }
            out.push((self.buf[off + 4], self.buf[off + 5..off + 4 + len].to_vec()));
            off += 4 + len;
        }
        self.buf.drain(..off);
        Ok(out)
    }
}

/// Runs a link: calls `on_msg` for every message received and writes what arrives on `out` (an empty vector closes the link).
async fn pump(sock: tokio::net::TcpStream, mut out: UnboundedReceiver<Vec<u8>>, mut on_msg: impl FnMut(u8, Vec<u8>)) {
    let _ = sock.set_nodelay(true);
    let (mut rd, mut wr) = sock.into_split();
    let mut up = Unpacker::default();
    let mut chunk = vec![0u8; 65536];
    let max = config().max_frame * 2 + 64;
    loop {
        tokio::select! {
            n = rd.read(&mut chunk) => match n {
                Ok(n) if n > 0 => match up.push(&chunk[..n], max) {
                    Ok(msgs) => for (k, b) in msgs { guarded("link message", || on_msg(k, b)); },
                    Err(e) => { wwarn!("link: {e}"); break; }
                },
                _ => break,
            },
            m = out.recv() => match m {
                Some(d) if !d.is_empty() => { if wr.write_all(&d).await.is_err() { break; } }
                _ => break,
            },
        }
    }
    let _ = wr.shutdown().await;
}

fn env_s(k: &str) -> String { std::env::var(k).unwrap_or_default() }
fn env_n<T: std::str::FromStr>(k: &str, d: T) -> T { std::env::var(k).ok().and_then(|v| v.trim().parse().ok()).unwrap_or(d) }
fn secret() -> String { env_s("MT_CLUSTER_SECRET") }
fn secret_ok(a: &str, b: &str) -> bool { !b.is_empty() && a.len() == b.len() && a.bytes().zip(b.bytes()).fold(0u8, |x, (p, q)| x | (p ^ q)) == 0 }
fn list_of(v: &Value) -> Vec<String> { v.as_array().map(|a| a.iter().map(|x| text(x).to_uppercase()).filter(|x| !x.is_empty()).collect()).unwrap_or_default() }

thread_local! {
    /// 0 = no cluster, 1 = central (accepts nodes), 2 = node.
    static MODE: Cell<u8> = const { Cell::new(0) };
    static NODES: RefCell<HashMap<String, Rc<NodeLink>>> = RefCell::new(HashMap::new());
    static REMOTES: RefCell<HashMap<String, Rc<Remote>>> = RefCell::new(HashMap::new());
    static REMOTE_OF: RefCell<HashMap<i64, String>> = RefCell::new(HashMap::new());
    static NODE: RefCell<NodeState> = RefCell::new(NodeState::default());
}
pub fn is_node() -> bool { MODE.with(|m| m.get()) == 2 }
pub fn is_central() -> bool { MODE.with(|m| m.get()) == 1 }

/// Whether this user's battle runs on a node: central only holds its record, so it has no live events to show a spectator.
pub fn is_hosted_remotely(uid: i64) -> bool { REMOTE_OF.with(|m| m.borrow().contains_key(&uid)) }

/// Where a session is connected: behind a node (its id) or directly on central (None).
pub fn spot_of(s: &S) -> Spot { s.edge.borrow().as_ref().map(|e| e.0.clone()) }
pub fn session_spot(uid: i64) -> Spot { session_of(uid).and_then(|s| spot_of(&s)) }

/// The request id of a game frame (Lv1Msg without its length prefix).
fn peek_cmd(payload: &[u8]) -> Option<i64> {
    let lv1 = crate::proto::lookup("Protocol.Lv1Msg")?;
    let env = crate::proto::decode(&lv1, payload, true).ok()?;
    Some(env.g("fields").gi("cmdid"))
}

/// Called by the feeder for every frame of a session: true = taken here (forwarded), false = handle it as usual.
pub fn intercept(sess: &S, payload: &[u8]) -> bool {
    match MODE.with(|m| m.get()) {
        2 => node_frame(sess, payload),
        1 => central_frame(sess, payload),
        _ => false,
    }
}
/// Called when a session closes.
pub fn session_closed(sess: &S) {
    match MODE.with(|m| m.get()) {
        2 => node_session_closed(sess),
        1 => central_session_closed(sess),
        _ => {}
    }
}

// ================================================================================================ CENTRAL
/// What a node tells central about itself: how clients reach it and which clients it is the nearest for.
#[derive(Clone, Default, Debug)]
pub struct NodeInfo { pub ip: String, pub port: i64, pub ws_url: String, pub continents: Vec<String>, pub countries: Vec<String> }

struct ProxyConn { feeder: Feeder, sess: S }
pub struct NodeLink {
    pub id: String,
    tx: LinkTx,
    pub info: NodeInfo,
    /// Round trip central <-> node (ms), smoothed from the ping every 5 s.
    pub rtt_ms: Cell<f64>,
    last_pong: Cell<i64>,
    conns: RefCell<HashMap<u64, Rc<RefCell<ProxyConn>>>>,
    hosting: Cell<usize>,
    timer: RefCell<Option<Timer>>,
}

/// A battle running on a node host. Central keeps its record (the stub's `rec`, grown by every streamed action).
struct Remote {
    id: String,
    host: Rc<NodeLink>,
    stub: B,
    players: Vec<S>,
    /// the player's current connection (replaced on reconnect)
    sess: RefCell<HashMap<i64, S>>,
    acked: Cell<bool>,
    ack_timer: RefCell<Option<Timer>>,
    opts: StartOpts,
}

pub async fn start_central_from_env() -> u16 {
    if secret().is_empty() { return 0; }
    start_central("0.0.0.0", env_n("MT_CLUSTER_LISTEN_PORT", 10821u16)).await
}

/// Accept battle-host / edge nodes on `port` (0 = any free port); returns the bound port (0: no secret set, or it could not bind).
pub async fn start_central(bind: &str, port: u16) -> u16 {
    if secret().is_empty() { wwarn!("cluster: MT_CLUSTER_SECRET is not set, nodes are not accepted"); return 0; }
    let listener = match tokio::net::TcpListener::bind((bind, port)).await {
        Ok(l) => l,
        Err(e) => { wwarn!("cluster port {port}: {e}"); return 0; }
    };
    let bound = listener.local_addr().map(|a| a.port()).unwrap_or(0);
    MODE.with(|m| m.set(1));
    winfo!("cluster: central accepts nodes on :{bound}");
    spawn(async move {
        loop {
            let Ok((sock, addr)) = listener.accept().await else { continue };
            spawn(central_conn(sock, addr.to_string()));
        }
    });
    bound
}

async fn central_conn(sock: tokio::net::TcpStream, peer: String) {
    let (tx, rx) = unbounded_channel::<Vec<u8>>();
    let link: Rc<RefCell<Option<Rc<NodeLink>>>> = Rc::new(RefCell::new(None));
    // a link that does not say hello within 10 s is dropped
    let hello_timer = { let (l, tx) = (link.clone(), tx.clone()); set_timeout(10_000, move || { if l.borrow().is_none() { let _ = tx.send(vec![]); } }) };
    let (l2, tx2) = (link.clone(), tx.clone());
    pump(sock, rx, move |kind, body| central_msg(&l2, &tx2, &peer, kind, body)).await;
    hello_timer.cancel();
    let node = link.borrow_mut().take();
    if let Some(n) = node { link_down(&n); }
}

fn central_msg(link: &Rc<RefCell<Option<Rc<NodeLink>>>>, tx: &LinkTx, peer: &str, kind: u8, body: Vec<u8>) {
    let node = link.borrow().clone();
    match kind {
        K_CTRL => {
            let Ok(m) = serde_json::from_slice::<Value>(&body) else { return };
            let Some(n) = node else {
                let id: String = m.gs("node").chars().take(32).collect();
                if m.gs("t") != "hello" || id.is_empty() || !secret_ok(&m.gs("secret"), &secret()) {
                    wwarn!("cluster: link from {peer} refused (bad hello)");
                    let _ = tx.send(vec![]);
                    return;
                }
                let inf = m.g("info");
                let info = NodeInfo { ip: inf.gt("ip"), port: inf.gi("port"), ws_url: inf.gt("wsUrl"), continents: list_of(inf.g("continents")), countries: list_of(inf.g("countries")) };
                let n = Rc::new(NodeLink { id: id.clone(), tx: tx.clone(), info, rtt_ms: Cell::new(50.0), last_pong: Cell::new(now_ms()), conns: RefCell::new(HashMap::new()), hosting: Cell::new(0), timer: RefCell::new(None) });
                if let Some(old) = NODES.with(|x| x.borrow_mut().insert(id.clone(), n.clone())) { let _ = old.tx.send(vec![]); }
                *link.borrow_mut() = Some(n.clone());
                ctrl(tx, &json!({ "t": "welcome" }));
                let nn = n.clone();
                let mut seq = 0i64;
                *n.timer.borrow_mut() = Some(set_interval(5000, move || {
                    if now_ms() - nn.last_pong.get() > 20_000 { wwarn!("cluster: node {} does not answer, dropped", nn.id); let _ = nn.tx.send(vec![]); return; }
                    seq += 1;
                    ctrl(&nn.tx, &json!({ "t": "ping", "seq": seq, "ms": now_ms() }));
                }));
                winfo!("cluster: node {id} linked from {peer} (client address {}:{})", n.info.ip, n.info.port);
                return;
            };
            central_ctrl(&n, &m);
        }
        K_UP => {
            let Some(n) = node else { return };
            let Some((conn, bytes)) = split_id(&body) else { return };
            let c = n.conns.borrow().get(&conn).cloned();
            if let Some(c) = c { c.borrow_mut().feeder.feed(bytes); }
        }
        K_RELAY => {
            // a host's frames for a player
            let Some((uid, bytes)) = split_id(&body) else { return };
            let uid = uid as i64;
            let s = REMOTE_OF.with(|m| m.borrow().get(&uid).cloned())
                .and_then(|id| REMOTES.with(|r| r.borrow().get(&id).cloned()))
                .and_then(|r| r.sess.borrow().get(&uid).cloned())
                .or_else(|| session_of(uid));
            if let Some(s) = s { s.send_raw(bytes.to_vec()); }
        }
        _ => {}
    }
}

fn central_ctrl(n: &Rc<NodeLink>, m: &Value) {
    match m.gs("t") {
        "open" => {
            let conn = m.g("conn").as_u64().unwrap_or(0);
            let ip = m.gs("ip");
            let Some((feeder, rx)) = open_session(&ip, &format!("{ip} (via node {})", n.id)) else { ctrl(&n.tx, &json!({ "t": "close", "conn": conn })); return };
            *feeder.sess().edge.borrow_mut() = Some((n.id.clone(), conn));
            let sess = feeder.sess().clone();
            n.conns.borrow_mut().insert(conn, Rc::new(RefCell::new(ProxyConn { feeder, sess })));
            let nn = n.clone();
            spawn(async move {
                let mut rx = rx;
                while let Some(o) = rx.recv().await {
                    match o {
                        Out::Data(d) => { let _ = nn.tx.send(pack_id(K_DOWN, conn, &d)); }
                        Out::Close => { if nn.conns.borrow().contains_key(&conn) { ctrl(&nn.tx, &json!({ "t": "close", "conn": conn })); } break; }
                    }
                }
            });
        }
        "close" => {
            let conn = m.g("conn").as_u64().unwrap_or(0);
            let c = n.conns.borrow_mut().remove(&conn);
            if let Some(c) = c { c.borrow_mut().feeder.closed(); }
        }
        "pong" => {
            n.last_pong.set(now_ms());
            let rtt = (now_ms() - m.gi("ms")).max(0) as f64;
            n.rtt_ms.set(n.rtt_ms.get() * 0.7 + rtt * 0.3);
        }
        "ack" => remote_ack(&m.gs("id"), m.gb("ok")),
        "act" => {
            let r = REMOTES.with(|r| r.borrow().get(m.gs("id")).cloned());
            if let Some(r) = r {
                if let Ok(mut b) = r.stub.try_borrow_mut() { b.rec.arr_mut("actions").push(m.g("a").clone()); save_rec(&b); }
            }
        }
        "end" => remote_end(m),
        _ => {}
    }
}

/// The link is gone: its clients are disconnected, and the battles it hosted continue here from their record.
fn link_down(n: &Rc<NodeLink>) {
    NODES.with(|x| { let mut x = x.borrow_mut(); if x.get(&n.id).map(|c| Rc::ptr_eq(c, n)).unwrap_or(false) { x.remove(&n.id); } });
    if let Some(t) = n.timer.borrow_mut().take() { t.cancel(); }
    let conns: Vec<_> = n.conns.borrow_mut().drain().map(|(_, c)| c).collect();
    for c in conns { c.borrow_mut().feeder.closed(); }
    let ids: Vec<String> = REMOTES.with(|r| r.borrow().values().filter(|x| Rc::ptr_eq(&x.host, n)).map(|x| x.id.clone()).collect());
    for id in ids { wwarn!("cluster: node {} lost, battle {} continues on central", n.id, id); failover(&id); }
    winfo!("cluster: node {} unlinked", n.id);
}

// ---- choosing the host
/// Where a player is connected: Some(node id) behind a node, None directly on central.
pub type Spot = Option<String>;

/// The node that should host a battle for players at these spots, if one beats central. Route model: a player reaches a host on another node
/// through central, so the cost of player p for host h is 0 (same node), rtt(p's node) + rtt(h) otherwise, and the cost for central as the
/// host is rtt(p's node). The worst player first, then the sum; a node must win by at least `min_gain_ms` over central.
/// `rtt(node)` = round trip central <-> node (None: unknown / not usable as a host).
pub fn pick_host(spots: &[Spot], rtt: &dyn Fn(&str) -> Option<f64>, usable: &dyn Fn(&str) -> bool, min_gain_ms: f64) -> Option<String> {
    let to_central = |s: &Spot| -> Option<f64> { match s { None => Some(0.0), Some(n) => rtt(n) } };
    let cost = |s: &Spot, host: Option<&str>| -> Option<f64> {
        match host {
            None => to_central(s),
            Some(h) => if s.as_deref() == Some(h) { Some(0.0) } else { Some(to_central(s)? + rtt(h)?) },
        }
    };
    let score = |host: Option<&str>| -> Option<(f64, f64)> {
        let mut worst = 0f64;
        let mut sum = 0f64;
        for s in spots { let c = cost(s, host)?; worst = worst.max(c); sum += c; }
        Some((worst, sum))
    };
    let central = score(None)?;
    let mut cands: Vec<&str> = spots.iter().filter_map(|s| s.as_deref()).collect();
    cands.sort();
    cands.dedup();
    let mut best: Option<(&str, (f64, f64))> = None;
    for h in cands {
        if !usable(h) { continue; }
        let Some(sc) = score(Some(h)) else { continue };
        if best.map(|b| sc.0 < b.1 .0 || (sc.0 == b.1 .0 && sc.1 < b.1 .1)).unwrap_or(true) { best = Some((h, sc)); }
    }
    let (h, sc) = best?;
    // better than central by the margin, and not worse overall
    if sc.0 < central.0 && central.0 - sc.0 >= min_gain_ms { Some(h.to_string()) } else { None }
}

/// Battle types a host may run: PvP (Standard, Draft, Ranked) and the friendly matches. The tutorial, skin trials, boss fights and event
/// challenges stay on central.
fn host_types() -> Vec<i64> {
    let v = std::env::var("MT_CLUSTER_HOST_BATTLE_TYPES").unwrap_or_else(|_| "5,6,7,3,10,11,12,13,14,16,17".into());
    v.split(',').filter_map(|x| x.trim().parse().ok()).collect()
}

/// Called by `start_battle` before it launches a battle here: when a node should host it, the battle is handed over and true is returned.
pub fn try_host(players: &[S], rec: &Value, trial: &Option<Value>, opts: &StartOpts) -> bool {
    if !is_central() || env_s("MT_CLUSTER_HOST_BATTLES") == "0" { return false; }
    if trial.is_some() || opts.tutorial.is_some() || opts.boss.is_some() || opts.in_scene || opts.hosted { return false; }
    if !host_types().contains(&rec.gi("battleType")) || players.is_empty() { return false; }
    if !players.iter().any(|s| s.edge.borrow().is_some() && !s.is_destroyed()) { return false; } // nobody behind a node: nothing to gain
    let spots: Vec<Spot> = players.iter().map(|s| s.edge.borrow().as_ref().map(|e| e.0.clone())).collect();
    let max_battles: usize = env_n("MT_NODE_MAX_BATTLES", 400);
    let nodes = NODES.with(|n| n.borrow().clone());
    let rtt = |id: &str| nodes.get(id).map(|n| n.rtt_ms.get());
    let usable = |id: &str| nodes.get(id).map(|n| n.hosting.get() < max_battles).unwrap_or(false);
    let Some(host_id) = pick_host(&spots, &rtt, &usable, env_n("MT_CLUSTER_HOST_MIN_GAIN_MS", 5.0)) else { return false };
    let Some(host) = nodes.get(&host_id).cloned() else { return false };
    let Ok(stub) = rebuild(rec.clone()) else { return false };
    let id = rec.gt("battleId");
    let uids: Vec<i64> = players.iter().map(|s| s.user_id.get()).collect();
    for uid in &uids { BATTLES.with(|m| m.borrow_mut().insert(*uid, stub.clone())); REMOTE_OF.with(|m| m.borrow_mut().insert(*uid, id.clone())); }
    let r = Rc::new(Remote { id: id.clone(), host: host.clone(), stub, players: players.to_vec(), sess: RefCell::new(players.iter().map(|s| (s.user_id.get(), s.clone())).collect()),
        acked: Cell::new(false), ack_timer: RefCell::new(None), opts: opts.clone() });
    let rid = id.clone();
    *r.ack_timer.borrow_mut() = Some(set_timeout(env_n("MT_CLUSTER_HOST_ACK_TIMEOUT_MS", 5000u64), move || { wwarn!("cluster: battle {rid} was not acknowledged by its host"); remote_ack(&rid, false); }));
    REMOTES.with(|m| m.borrow_mut().insert(id.clone(), r));
    host.hosting.set(host.hosting.get() + 1);
    ctrl(&host.tx, &json!({ "t": "host_battle", "id": id, "rec": rec,
        "players": players.iter().map(|s| { let e = s.edge.borrow().clone(); json!({ "uid": s.user_id.get(), "node": e.as_ref().map(|x| x.0.clone()).unwrap_or_default(), "conn": e.map(|x| x.1).unwrap_or(0), "ip": s.ip }) }).collect::<Vec<_>>() }));
    wgame!("cluster: battle {id} (type {}) is hosted by node {}", rec.gi("battleType"), host.id);
    true
}

fn take_remote(id: &str) -> Option<Rc<Remote>> {
    let r = REMOTES.with(|m| m.borrow_mut().remove(id))?;
    if let Some(t) = r.ack_timer.borrow_mut().take() { t.cancel(); }
    r.host.hosting.set(r.host.hosting.get().saturating_sub(1));
    REMOTE_OF.with(|m| { let mut m = m.borrow_mut(); m.retain(|_, v| v != id); });
    Some(r)
}

fn remote_ack(id: &str, ok: bool) {
    let Some(r) = REMOTES.with(|m| m.borrow().get(id).cloned()) else { return };
    if ok {
        r.acked.set(true);
        if let Some(t) = r.ack_timer.borrow_mut().take() { t.cancel(); }
        return;
    }
    // the host could not start it: run it here after all
    let Some(r) = take_remote(id) else { return };
    ctrl(&r.host.tx, &json!({ "t": "abort", "id": id }));
    let rec = r.stub.borrow().rec.clone();
    for s in &r.players { BATTLES.with(|m| m.borrow_mut().remove(&s.user_id.get())); }
    delete_rec(id);
    wwarn!("cluster: battle {id} runs on central instead");
    launch_battle(&r.players, rec, None, &r.opts);
}

/// The host's battle is over: central settles it from the streamed record, as for a battle it ran itself.
fn remote_end(m: &Value) {
    let id = m.gs("id");
    let Some(r) = take_remote(&id) else { return };
    let rec = r.stub.borrow().rec.clone();
    let rc = match rebuild_replayed(&rec) { Ok(rc) => rc, Err(e) => { wwarn!("cluster: battle {id} cannot be settled: {e}"); for s in &r.players { BATTLES.with(|b| b.borrow_mut().remove(&s.user_id.get())); } return; } };
    let mut b = rc.borrow_mut();
    if b.engine.over.is_none() { // the record does not reach the end: keep playing it here
        drop(b);
        wwarn!("cluster: battle {id}: the streamed record is not finished, continuing on central");
        adopt(&r, rc);
        return;
    }
    b.surrendered = m.gb("surrendered");
    b.emoted = m.ga("emoted").iter().map(int).collect();
    b.client_busy_until = now_ms() + m.gi("busy_ms");
    for t in b.engine.teams.clone() {
        let uid = b.meta[t].user_id;
        if uid == 0 { continue; }
        BATTLES.with(|x| x.borrow_mut().insert(uid, rc.clone()));
        let s = r.sess.borrow().get(&uid).cloned().filter(|s| !s.is_destroyed()).or_else(|| session_of(uid));
        if let Some(s) = s { b.sessions.insert(t, s); }
    }
    wgame!("cluster: battle {id} settled on central ({} actions)", rec.ga("actions").len());
    finish(&mut b);
}

/// A battle that was on a host continues on central: from its record, with the players that are connected re-sent the battle.
fn adopt(r: &Rc<Remote>, rc: B) {
    let uids: Vec<i64> = { let b = rc.borrow(); b.engine.teams.iter().map(|t| b.meta[*t].user_id).filter(|u| *u != 0).collect() };
    for uid in &uids { BATTLES.with(|m| m.borrow_mut().insert(*uid, rc.clone())); }
    for uid in uids {
        let s = r.sess.borrow().get(&uid).cloned().filter(|s| !s.is_destroyed()).or_else(|| session_of(uid));
        if let Some(s) = s { resume_battle(&s); }
    }
}

fn failover(id: &str) {
    let Some(r) = take_remote(id) else { return };
    let rec = r.stub.borrow().rec.clone();
    match rebuild_replayed(&rec) {
        Ok(rc) => {
            if rc.borrow().engine.over.is_some() {
                // it had ended: settle it
                let msg = json!({ "id": id, "surrendered": false, "emoted": [], "busy_ms": 0 });
                REMOTES.with(|m| m.borrow_mut().insert(id.to_string(), r.clone()));
                r.host.hosting.set(r.host.hosting.get() + 1);
                REMOTE_OF.with(|m| { let mut m = m.borrow_mut(); for s in &r.players { m.insert(s.user_id.get(), id.to_string()); } });
                remote_end(&msg);
            } else { adopt(&r, rc); }
        }
        Err(e) => { wwarn!("cluster: battle {id} cannot continue: {e}"); for s in &r.players { BATTLES.with(|b| b.borrow_mut().remove(&s.user_id.get())); } }
    }
}

/// A player reconnected (login) while their battle runs on a host: the host sends them the battle again.
pub fn resume_remote(s: &S) -> bool {
    if !is_central() { return false; }
    let uid = s.user_id.get();
    let Some(r) = REMOTE_OF.with(|m| m.borrow().get(&uid).cloned()).and_then(|id| REMOTES.with(|x| x.borrow().get(&id).cloned())) else { return false };
    r.sess.borrow_mut().insert(uid, s.clone());
    let e = s.edge.borrow().clone();
    ctrl(&r.host.tx, &json!({ "t": "attach", "id": r.id, "uid": uid, "node": e.as_ref().map(|x| x.0.clone()).unwrap_or_default(), "conn": e.map(|x| x.1).unwrap_or(0), "ip": s.ip }));
    true
}

/// A player's request while their battle runs on a host: sent on to it.
fn central_frame(sess: &S, payload: &[u8]) -> bool {
    let uid = sess.user_id.get();
    if uid == 0 { return false; }
    let Some(id) = REMOTE_OF.with(|m| m.borrow().get(&uid).cloned()) else { return false };
    let Some(cmd) = peek_cmd(payload) else { return false };
    if !HOST_CMDS.contains(&cmd) { return false; }
    let Some(r) = REMOTES.with(|m| m.borrow().get(&id).cloned()) else { return false };
    // only the current connection plays: an older one that was replaced is closing
    if r.sess.borrow().get(&uid).map(|s| Rc::ptr_eq(s, sess)).unwrap_or(false) { let _ = r.host.tx.send(pack_id(K_RELAY, uid as u64, payload)); }
    true
}

fn central_session_closed(sess: &S) {
    let rs: Vec<Rc<Remote>> = REMOTES.with(|m| m.borrow().values().cloned().collect());
    for r in rs {
        let gone: Vec<i64> = r.sess.borrow().iter().filter(|(_, s)| Rc::ptr_eq(s, sess)).map(|(u, _)| *u).collect();
        for uid in gone {
            r.sess.borrow_mut().remove(&uid);
            ctrl(&r.host.tx, &json!({ "t": "detach", "id": r.id, "uid": uid }));
        }
    }
}

// ---- which node a client should use
/// What the usercenter knows about where a client is (Cloudflare adds the country and continent; `region` lets a client or a test choose).
#[derive(Default, Clone, Debug)]
pub struct RegionHint { pub explicit: String, pub country: String, pub continent: String }
pub struct Placement { pub node: String, pub ip: String, pub port: i64, pub ws_url: String }

/// The node a client should connect to: the one it asked for, else a node serving its country, else its continent (the nearest by round
/// trip to central when several do). None = connect to central as before (no node for that client, or none connected).
pub fn place_login(h: &RegionHint) -> Option<Placement> {
    if !is_central() { return None; }
    let nodes: Vec<Rc<NodeLink>> = NODES.with(|n| n.borrow().values().cloned().collect());
    let best = |f: &dyn Fn(&NodeLink) -> bool| nodes.iter().filter(|n| f(n)).min_by(|a, b| a.rtt_ms.get().partial_cmp(&b.rtt_ms.get()).unwrap_or(std::cmp::Ordering::Equal)).cloned();
    let (country, continent, explicit) = (h.country.to_uppercase(), h.continent.to_uppercase(), h.explicit.to_lowercase());
    let n = if !explicit.is_empty() { best(&|n| n.id.to_lowercase() == explicit) } else { None }
        .or_else(|| if country.is_empty() { None } else { best(&|n| n.info.countries.contains(&country)) })
        .or_else(|| if continent.is_empty() { None } else { best(&|n| n.info.continents.contains(&continent)) })?;
    Some(Placement { node: n.id.clone(), ip: if n.info.ip.is_empty() { config().public_game_host.clone() } else { n.info.ip.clone() },
        port: if n.info.port == 0 { config().public_game_port } else { n.info.port }, ws_url: n.info.ws_url.clone() })
}

/// Connected nodes as (id, rtt ms, battles hosted), for the admin page and logs.
pub fn node_status() -> Vec<(String, f64, usize, usize)> {
    NODES.with(|n| n.borrow().values().map(|n| (n.id.clone(), n.rtt_ms.get(), n.hosting.get(), n.conns.borrow().len())).collect())
}

#[cfg(test)]
pub fn set_rtt_for_test(node: &str, ms: f64) { NODES.with(|n| if let Some(n) = n.borrow().get(node) { n.rtt_ms.set(ms); }); }
#[cfg(test)]
pub fn remote_count() -> usize { REMOTES.with(|r| r.borrow().len()) }
#[cfg(test)]
pub fn hosted_count() -> usize { NODE.with(|n| n.borrow().hosted.len()) }
#[cfg(test)]
pub fn node_linked(node: &str) -> bool { NODES.with(|n| n.borrow().contains_key(node)) }

// ================================================================================================ NODE
#[derive(Default)]
struct NodeState {
    id: String,
    tx: Option<LinkTx>,
    up: bool,
    /// client connections by the id central knows them by (the session id)
    conns: HashMap<u64, S>,
    /// connections whose player is in a battle hosted here: connection -> battle id
    bound: HashMap<u64, String>,
    /// where the host sends each hosted player's frames: their connection here, or a stand-in that relays through central
    routes: HashMap<i64, S>,
    hosted: HashMap<String, Vec<i64>>,
}

pub struct NodeOpts { pub id: String, pub central: String, pub secret: String, pub info: Value }

/// Becomes a node when MT_CLUSTER_ROLE=node: MT_NODE_ID, MT_NODE_CENTRAL_ADDR (host:port of central's cluster port), MT_CLUSTER_SECRET; and for the clients'
/// address MT_NODE_PUBLIC_HOST / MT_NODE_PUBLIC_GAME_PORT / MT_NODE_PUBLIC_WS_URL, and the clients it is nearest to: MT_NODE_REGION_CONTINENTS / MT_NODE_REGION_COUNTRIES.
pub fn start_node_from_env() -> bool {
    let (id, central, secret) = (env_s("MT_NODE_ID"), env_s("MT_NODE_CENTRAL_ADDR"), secret());
    if id.is_empty() || central.is_empty() || secret.is_empty() { wwarn!("cluster: a node needs MT_NODE_ID, MT_NODE_CENTRAL_ADDR and MT_CLUSTER_SECRET"); return false; }
    let csv = |k: &str| -> Value { json!(env_s(k).split(',').map(|x| x.trim().to_string()).filter(|x| !x.is_empty()).collect::<Vec<_>>()) };
    let info = json!({ "ip": env_s("MT_NODE_PUBLIC_HOST"), "port": env_n("MT_NODE_PUBLIC_GAME_PORT", 0i64), "wsUrl": env_s("MT_NODE_PUBLIC_WS_URL"),
        "continents": csv("MT_NODE_REGION_CONTINENTS"), "countries": csv("MT_NODE_REGION_COUNTRIES") });
    start_node(NodeOpts { id, central, secret, info });
    true
}

pub fn start_node(o: NodeOpts) {
    MODE.with(|m| m.set(2));
    NODE.with(|n| n.borrow_mut().id = o.id.clone());
    spawn(node_loop(o));
}

pub fn node_link_up() -> bool { NODE.with(|n| n.borrow().up) }

async fn node_loop(o: NodeOpts) {
    let mut wait = 500u64;
    loop {
        match tokio::net::TcpStream::connect(&o.central).await {
            Ok(sock) => {
                wait = 500;
                let (tx, rx) = unbounded_channel::<Vec<u8>>();
                NODE.with(|n| n.borrow_mut().tx = Some(tx.clone()));
                ctrl(&tx, &json!({ "t": "hello", "node": o.id, "secret": o.secret, "info": o.info, "v": 1 }));
                pump(sock, rx, node_msg).await;
                node_link_lost();
                wwarn!("cluster: link to central lost");
            }
            Err(e) => wwarn!("cluster: central {} not reachable: {e}", o.central),
        }
        tokio::time::sleep(std::time::Duration::from_millis(wait)).await;
        wait = (wait * 2).min(5000);
    }
}

fn node_send(msg: Vec<u8>) { NODE.with(|n| if let Some(tx) = &n.borrow().tx { let _ = tx.send(msg); }); }
fn node_ctrl(v: &Value) { node_send(pack(K_CTRL, v.to_string().as_bytes())); }

/// The link ended: central has taken over the battles from its record, so the clients and the hosted battles here are dropped.
fn node_link_lost() {
    let (conns, hosted) = NODE.with(|n| {
        let mut n = n.borrow_mut();
        n.up = false;
        n.tx = None;
        n.bound.clear();
        n.routes.clear();
        (n.conns.drain().map(|(_, s)| s).collect::<Vec<_>>(), n.hosted.drain().map(|(id, _)| id).collect::<Vec<_>>())
    });
    for id in hosted { drop_hosted(&id); }
    for s in conns { s.destroy(); }
}

/// A new client connection on this node: central opens its session.
pub fn node_conn_open(sess: &S) {
    NODE.with(|n| { n.borrow_mut().conns.insert(sess.id, sess.clone()); });
    node_ctrl(&json!({ "t": "open", "conn": sess.id, "ip": sess.ip }));
}

fn node_frame(sess: &S, payload: &[u8]) -> bool {
    let hosted = NODE.with(|n| n.borrow().bound.contains_key(&sess.id));
    if hosted && peek_cmd(payload).map(|c| HOST_CMDS.contains(&c)).unwrap_or(false) {
        handle_frame(sess, payload);
        return true;
    }
    let mut f = Vec::with_capacity(payload.len() + 4);
    f.extend_from_slice(&((payload.len() + 4) as i32).to_be_bytes());
    f.extend_from_slice(payload);
    node_send(pack_id(K_UP, sess.id, &f));
    true
}

fn node_session_closed(sess: &S) {
    let up = NODE.with(|n| {
        let mut n = n.borrow_mut();
        let known = n.conns.remove(&sess.id).is_some();
        n.bound.remove(&sess.id);
        n.routes.retain(|_, s| !Rc::ptr_eq(s, sess));
        known && n.up
    });
    if up { node_ctrl(&json!({ "t": "close", "conn": sess.id })); }
}

fn node_msg(kind: u8, body: Vec<u8>) {
    match kind {
        K_DOWN => {
            let Some((conn, bytes)) = split_id(&body) else { return };
            let s = NODE.with(|n| n.borrow().conns.get(&conn).cloned());
            if let Some(s) = s { s.send_raw(bytes.to_vec()); }
        }
        K_RELAY => {
            // a request from a player who is not on this node
            let Some((uid, bytes)) = split_id(&body) else { return };
            let s = NODE.with(|n| n.borrow().routes.get(&(uid as i64)).cloned());
            if let Some(s) = s { handle_frame(&s, bytes); }
        }
        K_CTRL => {
            let Ok(m) = serde_json::from_slice::<Value>(&body) else { return };
            match m.gs("t") {
                "welcome" => { NODE.with(|n| n.borrow_mut().up = true); winfo!("cluster: linked to central"); }
                "ping" => node_ctrl(&json!({ "t": "pong", "ms": m.g("ms").clone() })),
                "close" => { let s = NODE.with(|n| n.borrow().conns.get(&m.g("conn").as_u64().unwrap_or(0)).cloned()); if let Some(s) = s { s.destroy(); } }
                "host_battle" => node_host_battle(&m),
                "attach" => node_attach(&m),
                "detach" => node_detach(&m),
                "abort" => { let id = m.gs("id"); NODE.with(|n| unhost(&mut n.borrow_mut(), &id)); drop_hosted(&id); }
                _ => {}
            }
        }
        _ => {}
    }
}

/// A stand-in session for a player who is not on this node: what the battle sends it goes to central, which sends it on.
fn virtual_route(uid: i64, ip: &str) -> S {
    let (tx, mut rx) = unbounded_channel::<Out>();
    let s = Session::detached(uid, ip, tx);
    spawn(async move {
        while let Some(o) = rx.recv().await {
            match o { Out::Data(d) => node_send(pack_id(K_RELAY, uid as u64, &d)), Out::Close => break }
        }
    });
    s
}

fn unhost(n: &mut NodeState, id: &str) {
    if let Some(uids) = n.hosted.remove(id) { for uid in uids { n.routes.remove(&uid); } }
    n.bound.retain(|_, b| b != id);
}

fn node_host_battle(m: &Value) {
    let id = m.gt("id");
    let my = NODE.with(|n| n.borrow().id.clone());
    let mut sessions: Vec<S> = vec![];
    let mut uids: Vec<i64> = vec![];
    let mut bound: Vec<u64> = vec![];
    let mut ok = true;
    for p in m.ga("players") {
        let uid = p.gi("uid");
        let local = !p.gs("node").is_empty() && p.gs("node") == my;
        let conn = p.g("conn").as_u64().unwrap_or(0);
        let s = if local { NODE.with(|n| n.borrow().conns.get(&conn).cloned()).filter(|s| !s.is_destroyed()) } else { Some(virtual_route(uid, &p.gs("ip"))) };
        let Some(s) = s else { ok = false; break }; // the player's connection is gone already
        s.user_id.set(uid);
        if local { bound.push(conn); }
        uids.push(uid);
        sessions.push(s);
    }
    if ok {
        NODE.with(|n| {
            let mut n = n.borrow_mut();
            for (uid, s) in uids.iter().zip(&sessions) { n.routes.insert(*uid, s.clone()); }
            for c in &bound { n.bound.insert(*c, id.clone()); }
            n.hosted.insert(id.clone(), uids.clone());
        });
        launch_battle(&sessions, m.g("rec").clone(), None, &StartOpts { hosted: true, ..Default::default() });
        ok = uids.first().and_then(|u| battle_of(*u)).map(|rc| rc.try_borrow().map(|b| b.battle_id == id).unwrap_or(true)).unwrap_or(false);
        if !ok { NODE.with(|n| unhost(&mut n.borrow_mut(), &id)); }
    }
    node_ctrl(&json!({ "t": "ack", "id": id, "ok": ok }));
}

/// A hosted player reconnected: their new connection (here, or through central) gets the battle again.
fn node_attach(m: &Value) {
    let (id, uid) = (m.gt("id"), m.gi("uid"));
    let my = NODE.with(|n| n.borrow().id.clone());
    let local = !m.gs("node").is_empty() && m.gs("node") == my;
    let conn = m.g("conn").as_u64().unwrap_or(0);
    let s = if local { NODE.with(|n| n.borrow().conns.get(&conn).cloned()).filter(|s| !s.is_destroyed()) } else { Some(virtual_route(uid, &m.gs("ip"))) };
    let Some(s) = s else { return };
    s.user_id.set(uid);
    let old = NODE.with(|n| {
        let mut n = n.borrow_mut();
        if local { n.bound.insert(conn, id.clone()); }
        n.routes.insert(uid, s.clone())
    });
    if let Some(o) = old { if !Rc::ptr_eq(&o, &s) && NODE.with(|n| !n.borrow().conns.contains_key(&o.id)) { o.destroy(); } } // a stand-in of the old connection
    let s2 = s.clone();
    set_timeout(1500, move || { // as resume_battle: the client waits for the push after its login
        if let Some(rc) = battle_of(uid) { if let Ok(mut b) = rc.try_borrow_mut() { if b.engine.over.is_none() { send_reconnect(&mut b, &s2, Value::from(0)); } } }
    });
}

fn node_detach(m: &Value) {
    let uid = m.gi("uid");
    let old = NODE.with(|n| { let mut n = n.borrow_mut(); if n.conns.values().any(|c| n.routes.get(&uid).map(|r| Rc::ptr_eq(r, c)).unwrap_or(false)) { None } else { n.routes.remove(&uid) } });
    if let Some(o) = old { o.destroy(); }
}

// ---- called by the battle code on a host
/// A hosted battle applied an action: central keeps the record.
pub fn host_act(battle_id: &str, a: &Value) { node_ctrl(&json!({ "t": "act", "id": battle_id, "a": a })); }

/// A hosted battle is over: central settles it.
pub fn host_end(b: &Battle) {
    let busy = (b.client_busy_until - now_ms()).max(0).min(20_000);
    node_ctrl(&json!({ "t": "end", "id": b.battle_id, "surrendered": b.surrendered, "emoted": b.emoted.iter().copied().collect::<Vec<_>>(), "busy_ms": busy }));
    let id = b.battle_id.clone();
    NODE.with(|n| unhost(&mut n.borrow_mut(), &id));
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn link_messages_survive_any_split() {
        let mut stream = vec![];
        stream.extend(pack(K_CTRL, br#"{"t":"ping"}"#));
        stream.extend(pack_id(K_UP, 7, &[1, 2, 3, 4, 5]));
        stream.extend(pack_id(K_RELAY, (-5i64) as u64, b"x"));
        for cut in 1..stream.len() {
            let mut u = Unpacker::default();
            let mut got = u.push(&stream[..cut], 1000).unwrap();
            got.extend(u.push(&stream[cut..], 1000).unwrap());
            assert_eq!(got.len(), 3, "cut at {cut}");
            assert_eq!(got[0], (K_CTRL, br#"{"t":"ping"}"#.to_vec()));
            assert_eq!(split_id(&got[1].1), Some((7, &[1u8, 2, 3, 4, 5][..])));
            assert_eq!(split_id(&got[2].1).map(|(i, b)| (i as i64, b.to_vec())), Some((-5, b"x".to_vec())));
        }
        assert!(Unpacker::default().push(&[0, 0, 0, 0], 1000).is_err(), "zero length refused");
        assert!(Unpacker::default().push(&[0xff, 0, 0, 0], 1000).is_err(), "over the limit refused");
    }

    fn pick(spots: &[Spot], rtts: &[(&str, f64)], gain: f64) -> Option<String> {
        let rtt = |n: &str| rtts.iter().find(|r| r.0 == n).map(|r| r.1);
        pick_host(spots, &rtt, &|_| true, gain)
    }
    fn at(n: &str) -> Spot { Some(n.to_string()) }

    #[test]
    fn host_is_the_node_near_the_players() {
        let rtts = [("eu", 20.0), ("us", 90.0), ("as", 180.0)];
        // both on one node: that node (zero vs central 20)
        assert_eq!(pick(&[at("eu"), at("eu")], &rtts, 5.0), Some("eu".into()));
        // one human against the AI, behind a node
        assert_eq!(pick(&[at("us")], &rtts, 5.0), Some("us".into()));
        // nobody gains by moving off central when everyone is direct
        assert_eq!(pick(&[None, None], &rtts, 5.0), None);
        // a node that is nearly as far as central is not worth it (gain under the margin)
        assert_eq!(pick(&[at("eu")], &[("eu", 3.0)], 5.0), None);
        // eu + direct: central costs eu 20 (worst 20); the eu node costs the direct player 20 (worst 20): no gain, stay on central
        assert_eq!(pick(&[at("eu"), None], &rtts, 5.0), None);
        // eu + us: central worst 90; host eu: us pays 90 + 20 = 110; host us: eu pays 110. Central wins
        assert_eq!(pick(&[at("eu"), at("us")], &rtts, 5.0), None);
        // eu + as: central worst 180; hosting on either costs 200: central wins
        assert_eq!(pick(&[at("eu"), at("as")], &rtts, 5.0), None);
    }

    #[test]
    fn host_choice_needs_known_usable_nodes() {
        // unknown round trip: cannot judge, stays on central
        assert_eq!(pick(&[at("eu")], &[], 5.0), None);
        // not usable (full): central
        let rtt = |n: &str| if n == "eu" { Some(20.0) } else { None };
        assert_eq!(pick_host(&[at("eu")], &rtt, &|_| false, 5.0), None);
        // prefer the better of two usable nodes: players on eu and eu2, eu2 much closer to central
        let rtts = [("eu", 60.0), ("eu2", 10.0)];
        let spots = [at("eu"), at("eu2")];
        // central worst 60; host eu: eu2 player pays 10 + 60 = 70; host eu2: eu player pays 70: neither beats central
        assert_eq!(pick(&spots, &rtts, 0.0), None);
    }

    #[test]
    fn login_goes_to_the_node_of_the_clients_region() {
        // a node registered by hand (no sockets): central picks by explicit choice, then country, then continent
        MODE.with(|m| m.set(1));
        let (tx, _rx) = unbounded_channel::<Vec<u8>>();
        let mk = |id: &str, rtt: f64, conts: &[&str], countries: &[&str]| Rc::new(NodeLink { id: id.into(), tx: tx.clone(),
            info: NodeInfo { ip: format!("{id}.example"), port: 10820, ws_url: format!("wss://{id}.example/ws"), continents: conts.iter().map(|s| s.to_string()).collect(), countries: countries.iter().map(|s| s.to_string()).collect() },
            rtt_ms: Cell::new(rtt), last_pong: Cell::new(0), conns: RefCell::new(HashMap::new()), hosting: Cell::new(0), timer: RefCell::new(None) });
        NODES.with(|n| { let mut n = n.borrow_mut(); n.clear(); for x in [mk("eu", 20.0, &["EU"], &["DE", "FR"]), mk("eu2", 5.0, &["EU"], &[]), mk("us", 80.0, &["NA"], &["US", "CA"])] { n.insert(x.id.clone(), x); } });
        let h = |e: &str, c: &str, k: &str| RegionHint { explicit: e.into(), country: c.into(), continent: k.into() };
        assert_eq!(place_login(&h("us", "DE", "EU")).unwrap().node, "us", "explicit choice wins");
        assert_eq!(place_login(&h("", "de", "EU")).unwrap().node, "eu", "country first");
        assert_eq!(place_login(&h("", "ES", "EU")).unwrap().node, "eu2", "continent: the nearest of the nodes serving it");
        assert_eq!(place_login(&h("", "CA", "")).unwrap().ws_url, "wss://us.example/ws");
        assert!(place_login(&h("", "JP", "AS")).is_none(), "no node for that region: central");
        assert!(place_login(&h("nowhere", "", "")).is_none());
        NODES.with(|n| n.borrow_mut().clear());
        MODE.with(|m| m.set(0));
    }
}
