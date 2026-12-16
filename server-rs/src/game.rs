//! TCP game server: framing + Lv1Msg envelope + dispatch (docs/PROTOCOL.md §2).
//! Frame: [int32 BE length incl. these 4 bytes][Lv1Msg protobuf]. Lv1Msg.lv2Msg = Protocol.requestNNNN / responseNNNN.
use crate::config::config;
use crate::jx::*;
use crate::proto;
use crate::util::*;
use crate::{wgame, wwarn};
use serde_json::{json, Value};
use std::cell::{Cell, RefCell};
use std::collections::{HashMap, HashSet};
use std::rc::Rc;
use tokio::io::{AsyncReadExt, AsyncWriteExt};
use tokio::sync::mpsc::{unbounded_channel, UnboundedSender};

pub enum Out { Data(Vec<u8>), Close }

pub struct Session {
    pub id: u64,
    pub user_id: Cell<i64>,
    pub ip: String,
    /// The loginWeb token this session logged in with (revoked when another device takes over).
    pub token: RefCell<Option<String>>,
    /// When this session last opened a screen that can start a crystal purchase (pay.rs requires a recent one).
    pub last_shop_at: Cell<i64>,
    /// Per-session scratch the modules keep (switches.rs last-sent key, ...).
    pub scratch: RefCell<HashMap<String, String>>,
    /// Behind a regional node (cluster.rs): the node's id and its id for this client connection. None = connected to this server directly.
    pub edge: RefCell<Option<(String, u64)>>,
    tx: UnboundedSender<Out>,
    destroyed: Cell<bool>,
}
pub type S = Rc<Session>;

#[derive(Clone, Debug, Default)]
pub struct Hdr { pub uid: Value, pub pyrid: i64, pub errcode: i64, pub secretkey: i64, pub cmdid: i64, pub iszip: bool, pub tm: i64 }

#[derive(Default, Clone)]
pub struct SendOpts { pub uid: Option<Value>, pub errcode: i64 }
impl SendOpts {
    pub fn uid(h: &Hdr) -> SendOpts { SendOpts { uid: Some(h.uid.clone()), errcode: 0 } }
    pub fn err(h: &Hdr, code: i64) -> SendOpts { SendOpts { uid: Some(h.uid.clone()), errcode: code } }
}

impl Session {
    pub fn send(&self, cmdid: i64, body: Value) { self.send_with(cmdid, body, SendOpts::default()); }
    pub fn reply(&self, cmdid: i64, body: Value, h: &Hdr) { self.send_with(cmdid, body, SendOpts::uid(h)); }
    pub fn send_with(&self, cmdid: i64, body: Value, opts: SendOpts) {
        let uid = opts.uid.clone().unwrap_or(Value::from(0));
        let f = match encode_frame(cmdid, &body, &uid, opts.errcode) {
            Ok(f) => f,
            Err(e) => { wwarn!("#{} response{} not encodable: {}", self.id, cmdid, e); return; }
        };
        if config().log_frames {
            let shown = if cmdid == 1112 { format!("({} events)", body.ga("srvevents").len()) } else { body.to_string().chars().take(600).collect() };
            wgame!("#{} -> response{} {}", self.id, cmdid, shown);
        }
        // Refusals are what players see as "unknown error": log them even when frames are not logged (production).
        if opts.errcode != 0 { wgame!("#{} user {} -> response{} errcode {}", self.id, self.user_id.get(), cmdid, opts.errcode); }
        if !self.destroyed.get() { let _ = self.tx.send(Out::Data(f)); }
    }
    /// Bytes that are already whole game frames (a battle host's output relayed by cluster.rs).
    pub fn send_raw(&self, d: Vec<u8>) { if !self.destroyed.get() { let _ = self.tx.send(Out::Data(d)); } }
    /// A session with no socket of its own: what it sends goes to `tx` (a battle host's stand-in for a player on another node / on central).
    pub fn detached(user_id: i64, ip: &str, tx: UnboundedSender<Out>) -> S {
        let id = NEXT_ID.with(|n| { let v = n.get(); n.set(v + 1); v });
        Rc::new(Session { id, user_id: Cell::new(user_id), ip: ip.to_string(), token: RefCell::new(None), last_shop_at: Cell::new(0),
            scratch: RefCell::new(HashMap::new()), edge: RefCell::new(None), tx, destroyed: Cell::new(false) })
    }
    pub fn destroy(&self) {
        if self.destroyed.replace(true) { return; }
        let _ = self.tx.send(Out::Close);
    }
    pub fn is_destroyed(&self) -> bool { self.destroyed.get() }
}

pub type Handler = Rc<dyn Fn(&S, &Value, &Hdr)>;
thread_local! {
    static HANDLERS: RefCell<HashMap<i64, Handler>> = RefCell::new(HashMap::new());
    static SESSIONS: RefCell<Vec<S>> = RefCell::new(vec![]);
    static NEXT_ID: Cell<u64> = Cell::new(1);
    static PER_IP: RefCell<HashMap<String, i64>> = RefCell::new(HashMap::new());
}

pub fn on<F: Fn(&S, &Value, &Hdr) + 'static>(cmdid: i64, h: F) { HANDLERS.with(|m| m.borrow_mut().insert(cmdid, Rc::new(h))); }
pub fn handler_for_test(cmdid: i64) -> Option<Handler> { HANDLERS.with(|m| m.borrow().get(&cmdid).cloned()) }
/// Open connections (pushes from outside a request, e.g. a crystal payment arriving over HTTP).
pub fn sessions() -> Vec<S> { SESSIONS.with(|s| s.borrow().clone()) }
pub fn session_of(user_id: i64) -> Option<S> { SESSIONS.with(|s| s.borrow().iter().find(|x| x.user_id.get() == user_id).cloned()) }

pub fn encode_frame(cmdid: i64, body: &Value, uid: &Value, errcode: i64) -> Result<Vec<u8>, String> {
    let lv2 = match proto::msg_type("response", cmdid) { Some(t) => proto::encode(&t, body)?, None => vec![] };
    let bytes = lv1_bytes(&lv2, cmdid, uid, errcode)?;
    let mut frame = Vec::with_capacity(4 + bytes.len());
    frame.extend_from_slice(&((4 + bytes.len()) as i32).to_be_bytes());
    frame.extend_from_slice(&bytes);
    Ok(frame)
}
fn put_varint(out: &mut Vec<u8>, mut v: u64) { while v >= 0x80 { out.push((v as u8 & 0x7f) | 0x80); v >>= 7; } out.push(v as u8); }
/// The Lv1Msg envelope written straight from the already-encoded payload (no base64 round trip through a second message object).
fn lv1_bytes(lv2: &[u8], cmdid: i64, uid: &Value, errcode: i64) -> Result<Vec<u8>, String> {
    use prost_reflect::Kind;
    let lv1 = proto::lookup("Protocol.Lv1Msg").ok_or("Lv1Msg missing")?;
    let f_fields = lv1.get_field_by_name("fields").ok_or("Lv1Msg.fields missing")?;
    let f_lv2 = lv1.get_field_by_name("lv2Msg").ok_or("Lv1Msg.lv2Msg missing")?;
    let Kind::Message(fields_desc) = f_fields.kind() else { return Err("Lv1Msg.fields is not a message".into()) };
    let fields = proto::encode(&fields_desc, &json!({ "uid": uid, "pyrid": 0, "errcode": errcode, "secretkey": 0, "cmdid": cmdid, "iszip": false, "tm": now_sec() }))?;
    let mut out = Vec::with_capacity(lv2.len() + fields.len() + 16);
    let mut parts: Vec<(u32, &[u8])> = vec![(f_fields.number(), &fields)];
    if !lv2.is_empty() { parts.push((f_lv2.number(), lv2)); }
    parts.sort_by_key(|p| p.0);
    for (num, data) in parts { put_varint(&mut out, ((num as u64) << 3) | 2); put_varint(&mut out, data.len() as u64); out.extend_from_slice(data); }
    Ok(out)
}
#[cfg(test)]
mod frame_tests {
    use super::*;
    #[test]
    fn envelope_matches_the_message_object_encoding() {
        for (cmd, body) in [(1010, json!({})), (1010, json!({ "time": "1700000000000", "ts": 5 })), (1616, json!({ "unlocks": { "1": 1, "2": 2 } })), (9999, json!({}))] {
            let lv2 = match proto::msg_type("response", cmd) { Some(t) => proto::encode(&t, &body).unwrap(), None => vec![] };
            for (uid, err) in [(json!(0), 0), (json!(1000001), 1), (json!("7"), 0)] {
                let fast = lv1_bytes(&lv2, cmd, &uid, err).unwrap();
                let env = json!({ "fields": { "uid": uid, "pyrid": 0, "errcode": err, "secretkey": 0, "cmdid": cmd, "iszip": false, "tm": now_sec() }, "lv2Msg": base64_of(&lv2) });
                let slow = proto::encode(&proto::lookup("Protocol.Lv1Msg").unwrap(), &env).unwrap();
                // the clock may tick between the two encodes: compare after decoding with tm cleared
                let strip = |b: &[u8]| { let mut v = proto::decode(&proto::lookup("Protocol.Lv1Msg").unwrap(), b, true).unwrap(); v["fields"]["tm"] = json!(0); v };
                assert_eq!(strip(&fast), strip(&slow), "cmd {cmd}");
            }
        }
    }
}
fn base64_of(b: &[u8]) -> String { use base64::Engine; base64::engine::general_purpose::STANDARD.encode(b) }

/// Requests allowed before the TCP login (request1002) succeeded: time sync and the login itself.
const PRE_LOGIN: [i64; 3] = [1001, 1002, 1010];
const RATE: f64 = 30.0;
const BURST: f64 = 120.0;

pub struct Feeder { sess: S, buf: Vec<u8>, tokens: f64, last: i64, done: bool, login_timer: Option<Timer> }

/// Start a session on a connection; returns the feeder and the receiver of outgoing data for the transport.
/// None when the address already has too many connections.
pub fn open_session(ip: &str, peer: &str) -> Option<(Feeder, tokio::sync::mpsc::UnboundedReceiver<Out>)> {
    let max: i64 = std::env::var("MT_MAX_CONN_PER_IP").ok().and_then(|v| v.parse().ok()).unwrap_or(8);
    let over = PER_IP.with(|m| *m.borrow().get(ip).unwrap_or(&0) >= max);
    if over { wwarn!("too many connections from {ip}, refused"); return None; }
    let node = crate::cluster::is_node();
    if node && !crate::cluster::node_link_up() { wwarn!("no link to central, connection from {ip} refused"); return None; }
    PER_IP.with(|m| *m.borrow_mut().entry(ip.to_string()).or_insert(0) += 1);
    let (tx, rx) = unbounded_channel();
    let id = NEXT_ID.with(|n| { let v = n.get(); n.set(v + 1); v });
    let sess = Rc::new(Session { id, user_id: Cell::new(0), ip: ip.to_string(), token: RefCell::new(None), last_shop_at: Cell::new(0),
        scratch: RefCell::new(HashMap::new()), edge: RefCell::new(None), tx, destroyed: Cell::new(false) });
    wgame!("#{id} connected from {peer}");
    SESSIONS.with(|s| s.borrow_mut().push(sess.clone()));
    // not logged in after 30 s: drop the connection (a node's clients log in at central, which enforces this itself)
    let login_timer = if node {
        crate::cluster::node_conn_open(&sess);
        None
    } else {
        let s2 = sess.clone();
        Some(set_timeout(30_000, move || { if s2.user_id.get() == 0 { s2.destroy(); } }))
    };
    Some((Feeder { sess, buf: vec![], tokens: BURST, last: now_ms(), done: false, login_timer }, rx))
}

impl Feeder {
    pub fn sess(&self) -> &S { &self.sess }
    pub fn feed(&mut self, chunk: &[u8]) {
        if self.done { return; }
        self.buf.extend_from_slice(chunk);
        let max = config().max_frame;
        if self.buf.len() > max + 4 {
            wwarn!("#{} receive buffer over {} B, closing", self.sess.id, max);
            self.sess.destroy();
            return;
        }
        while self.buf.len() >= 4 {
            let len = i32::from_be_bytes([self.buf[0], self.buf[1], self.buf[2], self.buf[3]]);
            if len < 4 || len as usize > max {
                wwarn!("#{} bad frame length {}, closing", self.sess.id, len);
                self.sess.destroy();
                return;
            }
            let len = len as usize;
            if self.buf.len() < len { break; }
            let payload: Vec<u8> = self.buf[4..len].to_vec();
            self.buf.drain(..len);
            let now = now_ms();
            self.tokens = BURST.min(self.tokens + ((now - self.last) as f64 / 1000.0) * RATE);
            self.last = now;
            self.tokens -= 1.0;
            if self.tokens < -BURST {
                wwarn!("#{} (user {}) flooding, closing", self.sess.id, self.sess.user_id.get());
                self.sess.destroy();
                return;
            }
            if self.tokens < 0.0 { continue; } // over the rate: drop the frame
            // a cluster (cluster.rs) may take the frame: a node forwards it to central or to the battle it hosts, central to a host
            if !crate::cluster::intercept(&self.sess, &payload) { handle_frame(&self.sess, &payload); }
        }
    }
    pub fn closed(&mut self) {
        if self.done { return; }
        self.done = true;
        if let Some(t) = self.login_timer.take() { t.cancel(); }
        let ip = self.sess.ip.clone();
        PER_IP.with(|m| { let mut m = m.borrow_mut(); let n = m.get(&ip).copied().unwrap_or(1) - 1; if n <= 0 { m.remove(&ip); } else { m.insert(ip, n); } });
        let id = self.sess.id;
        SESSIONS.with(|s| s.borrow_mut().retain(|x| x.id != id));
        self.sess.destroyed.set(true);
        crate::cluster::session_closed(&self.sess);
        wgame!("#{} closed", id);
    }
}

/// Plain TCP game server (local development; production clients come through ws.rs).
pub async fn start_game() { start_game_on(config().game_port).await; }

/// The game server on `port` (0 = any free port); returns the port it listens on (0 when it could not bind).
pub async fn start_game_on(port: u16) -> u16 {
    let listener = match tokio::net::TcpListener::bind(("0.0.0.0", port)).await {
        Ok(l) => l,
        Err(e) => { wwarn!("game port {}: {}", port, e); return 0; }
    };
    let bound = listener.local_addr().map(|a| a.port()).unwrap_or(0);
    crate::winfo!("game server listening on :{}", bound);
    spawn(async move {
        loop {
            let Ok((sock, addr)) = listener.accept().await else { continue };
            let ip = addr.ip().to_string().trim_start_matches("::ffff:").to_string();
            let Some((mut feeder, mut rx)) = open_session(&ip, &addr.to_string()) else { continue };
            let _ = sock.set_nodelay(true);
            let (mut rd, mut wr) = sock.into_split();
            spawn(async move {
                let mut chunk = vec![0u8; 16384];
                loop {
                    tokio::select! {
                        n = tokio::time::timeout(std::time::Duration::from_secs(300), rd.read(&mut chunk)) => {
                            match n {
                                Ok(Ok(n)) if n > 0 => guarded("feed", || feeder.feed(&chunk[..n])),
                                Ok(Err(e)) => { wwarn!("game socket {ip}: {e}"); break; }
                                _ => break,
                            }
                        }
                        out = rx.recv() => {
                            match out {
                                Some(Out::Data(d)) => { if wr.write_all(&d).await.is_err() { break; } }
                                Some(Out::Close) | None => { let _ = wr.shutdown().await; break; }
                            }
                        }
                    }
                }
                feeder.closed();
            });
        }
    });
    bound
}

thread_local! { static PROF: RefCell<(HashMap<i64, (u64, u64, u64)>, i64)> = RefCell::new((HashMap::new(), 0)); }
/// MT_PROF=1: every 10 s log, per request id, the calls and the average microseconds spent decoding (before the handler) and in the handler (reply encoding included).
fn prof_record(cmd: i64, pre_us: u64, handler_us: u64) {
    PROF.with(|p| {
        let mut p = p.borrow_mut();
        let e = p.0.entry(cmd).or_insert((0, 0, 0));
        e.0 += 1; e.1 += pre_us; e.2 += handler_us;
        let now = now_ms();
        if p.1 == 0 { p.1 = now; }
        if now - p.1 >= 10_000 {
            let mut rows: Vec<_> = p.0.iter().map(|(k, v)| (*k, v.0, v.1 / v.0.max(1), v.2 / v.0.max(1), v.0 * (v.1 + v.2) / v.0.max(1))).collect();
            rows.sort_by_key(|r| std::cmp::Reverse(r.4));
            for r in rows.iter().take(8) { wgame!("prof request{}: {} calls, decode {} us, handler {} us, total {} ms", r.0, r.1, r.2, r.3, r.4 / 1000); }
            let st = crate::players::STORE_US.with(|c| c.replace([0; 6]));
            wgame!("prof store: load {} calls {} us avg, save {} calls {} us avg, save hooks {} calls {} us avg", st[3], st[0] / st[3].max(1), st[4], st[1] / st[4].max(1), st[5], st[2] / st[5].max(1));
            p.0.clear(); p.1 = now;
        }
    });
}

pub(crate) fn handle_frame(sess: &S, payload: &[u8]) {
    let t_start = std::time::Instant::now();
    let Some(lv1) = proto::lookup("Protocol.Lv1Msg") else { return };
    let env = match proto::decode(&lv1, payload, true) {
        Ok(e) => e,
        Err(_) => {
            wwarn!("#{} undecodable envelope ({} B): {}", sess.id, payload.len(), payload.iter().take(32).map(|b| format!("{b:02x}")).collect::<String>());
            return;
        }
    };
    let f = env.g("fields");
    let hdr = Hdr { uid: f.g("uid").clone(), pyrid: f.gi("pyrid"), errcode: f.gi("errcode"), secretkey: f.gi("secretkey"), cmdid: f.gi("cmdid"), iszip: f.gb("iszip"), tm: f.gi("tm") };
    let lv2 = { use base64::Engine; base64::engine::general_purpose::STANDARD.decode(env.gs("lv2Msg")).unwrap_or_default() };
    let mut req = json!({});
    if let Some(t) = proto::msg_type("request", hdr.cmdid) {
        if !lv2.is_empty() {
            match proto::decode(&t, &lv2, false) { Ok(r) => req = r, Err(_) => wwarn!("#{} request{}: body does not decode", sess.id, hdr.cmdid) }
        }
    }
    if config().log_frames { wgame!("#{} <- request{} uid={} {}", sess.id, hdr.cmdid, text(&hdr.uid), req); }
    if sess.user_id.get() == 0 && !PRE_LOGIN.contains(&hdr.cmdid) {
        wwarn!("#{} request{} before login, ignored", sess.id, hdr.cmdid);
        return;
    }
    // screens from which the patched SDK pay call can start: shop pages (1605 ty 15, 1711, 1741, 1712), the Set (2061),
    // and the purchase confirm click (1618 stepId 202)
    if [1711, 1741, 1712, 2061].contains(&hdr.cmdid) || (hdr.cmdid == 1605 && req.gi("ty") == 15) || (hdr.cmdid == 1618 && req.gi("stepId") == 202) {
        sess.last_shop_at.set(now_ms());
    }
    let h = HANDLERS.with(|m| m.borrow().get(&hdr.cmdid).cloned());
    let Some(h) = h else { wwarn!("#{} no handler for request{}", sess.id, hdr.cmdid); return };
    let pre_us = t_start.elapsed().as_micros() as u64;
    let t_h = std::time::Instant::now();
    let res = std::panic::catch_unwind(std::panic::AssertUnwindSafe(|| h(sess, &req, &hdr)));
    if std::env::var_os("MT_PROF").is_some() { prof_record(hdr.cmdid, pre_us, t_h.elapsed().as_micros() as u64); }
    if let Err(e) = res {
        let msg = e.downcast_ref::<String>().cloned().or_else(|| e.downcast_ref::<&str>().map(|s| s.to_string())).unwrap_or_default();
        wwarn!("#{} handler {} threw: {}", sess.id, hdr.cmdid, msg);
    }
}

#[allow(dead_code)]
pub fn unused(_: HashSet<i64>) {}
