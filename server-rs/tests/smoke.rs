//! Port of server/test/smoke.test.ts: starts the real binary on spare ports and behaves like the client.
use std::io::{Read, Write};
use std::net::TcpStream;
use std::process::{Child, Command, Stdio};
use std::time::Duration;

struct Server { child: Child }
impl Drop for Server { fn drop(&mut self) { let _ = self.child.kill(); let _ = self.child.wait(); } }

fn start() -> Server {
    let dir = std::env::temp_dir().join(format!("mt-smoke-rs-{}", std::process::id()));
    let _ = std::fs::remove_dir_all(&dir);
    let child = Command::new(env!("CARGO_BIN_EXE_myturn-server"))
        .env("MT_USERCENTER_PORT", "18719").env("MT_GAME_PORT", "18720").env("MT_WS_PORT", "18722").env("MT_ADMIN_PORT", "18723")
        .env("MT_LOG_FRAMES", "0").env("MT_DATA_DIR", &dir).stdout(Stdio::null()).stderr(Stdio::null()).spawn().expect("spawn server");
    let s = Server { child };
    for _ in 0..100 {
        if TcpStream::connect("127.0.0.1:18720").is_ok() && TcpStream::connect("127.0.0.1:18719").is_ok() { return s; }
        std::thread::sleep(Duration::from_millis(100));
    }
    panic!("server did not start");
}

fn post(path: &str, data: &serde_json::Value) -> serde_json::Value {
    let enc: String = data.to_string().bytes().map(|b| if b.is_ascii_alphanumeric() { (b as char).to_string() } else { format!("%{b:02X}") }).collect();
    let body = format!("data={enc}");
    let mut s = TcpStream::connect("127.0.0.1:18719").unwrap();
    write!(s, "POST /usercenter/{path} HTTP/1.1\r\nHost: x\r\nContent-Type: application/x-www-form-urlencoded\r\nContent-Length: {}\r\nConnection: close\r\n\r\n{body}", body.len()).unwrap();
    let mut out = String::new();
    s.read_to_string(&mut out).unwrap();
    assert!(out.starts_with("HTTP/1.1 200"), "{out}");
    serde_json::from_str(out.split("\r\n\r\n").nth(1).unwrap()).unwrap()
}

fn varint(mut v: u64, out: &mut Vec<u8>) { loop { let b = (v & 0x7f) as u8; v >>= 7; if v == 0 { out.push(b); break; } out.push(b | 0x80); } }

#[test]
fn smoke() {
    let _srv = start();
    // getSvrList returns one server
    let j = post("getSvrList", &serde_json::json!({"gameid": 20035, "version": "2.1", "channel": "x", "phoneUuid": "p", "language": "en"}));
    assert_eq!(j["svrlist"].as_array().unwrap().len(), 1);
    assert_eq!(j["svrlist"][0]["status"], 1);

    // loginWeb returns the game endpoint and a stable userId
    let a = post("loginWeb", &serde_json::json!({"uuid": "device-a"}));
    let b = post("loginWeb", &serde_json::json!({"uuid": "device-a"}));
    assert_eq!(a["code"], 1);
    assert_eq!(a["userId"], b["userId"]);
    assert!(a["ip"].is_string() && a["port"].is_number());

    // sessions: every loginWeb issues a token for its own user
    let c = post("loginWeb", &serde_json::json!({"uuid": "device-c"}));
    assert_ne!(a["userId"], c["userId"]);
    assert_ne!(a["loginToken"], c["loginToken"]);

    // TCP frame round-trip: request1010 -> response1010, uid echoed, frame split in two pieces
    let mut add = vec![0x08]; varint(777, &mut add); add.extend([0x28, 0xf2, 0x07]); // uid=777, cmdid=1010
    let req = [0x08, 0x01]; // serverTime = 1
    let mut env = vec![0x0a]; varint(add.len() as u64, &mut env); env.extend(&add);
    env.push(0x12); varint(req.len() as u64, &mut env); env.extend(req);
    let mut frame = ((env.len() + 4) as i32).to_be_bytes().to_vec();
    frame.extend(&env);
    let mut s = TcpStream::connect("127.0.0.1:18720").unwrap();
    s.set_read_timeout(Some(Duration::from_secs(5))).unwrap();
    s.write_all(&frame[..3]).unwrap();
    std::thread::sleep(Duration::from_millis(20));
    s.write_all(&frame[3..]).unwrap();
    let mut buf = Vec::new();
    let mut tmp = [0u8; 4096];
    while buf.len() < 4 || buf.len() < i32::from_be_bytes(buf[..4].try_into().unwrap()) as usize {
        let n = s.read(&mut tmp).expect("reply");
        assert!(n > 0, "closed before a full frame");
        buf.extend(&tmp[..n]);
    }
    assert_eq!(i32::from_be_bytes(buf[..4].try_into().unwrap()) as usize, buf.len());
    // the reply carries uid 777 and cmdid 1010 in its AddField
    let body = &buf[4..];
    assert_eq!(body[0], 0x0a);
    let flen = body[1] as usize;
    let fields = &body[2..2 + flen];
    assert!(fields.windows(3).any(|w| w == [0x08, 0x89, 0x06]), "uid 777 echoed: {fields:?}");
    assert!(fields.windows(3).any(|w| w == [0x28, 0xf2, 0x07]), "cmdid 1010: {fields:?}");
}
