//! WebSocket transport for the game socket (production). The client's native shim carries the game's TCP byte stream as binary
//! WebSocket messages; every binary/continuation payload is fed to the same frame handler as the TCP port. Plain RFC 6455.
use crate::config::config;
use crate::game::{open_session, Out};
use crate::http::{client_ip_of, parse_head};
use crate::{wwarn, winfo};
use base64::Engine;
use sha1::{Digest, Sha1};
use tokio::io::{AsyncReadExt, AsyncWriteExt};

const GUID: &str = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";
const IDLE_SECS: u64 = 300;

/// One WebSocket frame header + payload (server frames are never masked).
pub fn ws_frame(opcode: u8, payload: &[u8]) -> Vec<u8> {
    let n = payload.len();
    let mut out = vec![0x80 | opcode];
    if n < 126 { out.push(n as u8); }
    else if n < 65536 { out.push(126); out.extend_from_slice(&(n as u16).to_be_bytes()); }
    else { out.push(127); out.extend_from_slice(&(n as u64).to_be_bytes()); }
    out.extend_from_slice(payload);
    out
}

pub async fn start_ws() {
    let c = config();
    let listener = match tokio::net::TcpListener::bind((c.ws_host.as_str(), c.ws_port)).await {
        Ok(l) => l,
        Err(e) => { wwarn!("ws port {}: {}", c.ws_port, e); return; }
    };
    winfo!("game WebSocket listening on {}:{}{}", c.ws_host, c.ws_port, c.ws_path);
    crate::util::spawn(async move {
        loop {
            let Ok((sock, addr)) = listener.accept().await else { continue };
            crate::util::spawn(handle_conn(sock, addr.ip().to_string()));
        }
    });
}

async fn reject(mut sock: tokio::net::TcpStream, status: &str) {
    let _ = sock.write_all(format!("HTTP/1.1 {status}\r\nConnection: close\r\nContent-Length: 0\r\n\r\n").as_bytes()).await;
    let _ = sock.shutdown().await;
}

async fn handle_conn(mut sock: tokio::net::TcpStream, peer: String) {
    // read the HTTP upgrade request
    let mut buf: Vec<u8> = Vec::new();
    let mut tmp = [0u8; 4096];
    let (head_raw, rest) = loop {
        if let Some(p) = buf.windows(4).position(|w| w == b"\r\n\r\n") { let rest = buf.split_off(p + 4); break (buf, rest); }
        if buf.len() > 16384 { return reject(sock, "400 Bad Request").await; }
        match tokio::time::timeout(std::time::Duration::from_secs(10), sock.read(&mut tmp)).await {
            Ok(Ok(n)) if n > 0 => buf.extend_from_slice(&tmp[..n]),
            _ => return,
        }
    };
    let Some(head) = parse_head(&head_raw) else { return reject(sock, "400 Bad Request").await };
    let url = head.url.split('?').next().unwrap_or("");
    let key = head.headers.get("sec-websocket-key").cloned().unwrap_or_default();
    let key_ok = base64::engine::general_purpose::STANDARD.decode(&key).map(|b| b.len() == 16).unwrap_or(false);
    if url != config().ws_path || !head.headers.get("upgrade").map(|v| v.eq_ignore_ascii_case("websocket")).unwrap_or(false) || !key_ok
        || head.headers.get("sec-websocket-version").map(|v| v.as_str()) != Some("13") {
        let is_plain = !head.headers.contains_key("upgrade");
        return reject(sock, if is_plain && url != config().ws_path { "400 Bad Request" } else { "400 Bad Request" }).await;
    }
    let mut h = Sha1::new();
    h.update(format!("{key}{GUID}").as_bytes());
    let accept = base64::engine::general_purpose::STANDARD.encode(h.finalize());
    if sock.write_all(format!("HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: {accept}\r\n\r\n").as_bytes()).await.is_err() { return; }

    let ip = client_ip_of(&peer, head.headers.get("cf-connecting-ip").map(|s| s.as_str()).unwrap_or(""));
    let Some((mut feeder, mut rx)) = open_session(&ip, &format!("{ip} (ws via {})", peer.trim_start_matches("::ffff:"))) else { return };
    let _ = sock.set_nodelay(true);
    let (mut rd, mut wr) = sock.into_split();
    let limit = config().max_frame + 16;
    let mut inbuf = rest;
    let mut closed_sent = false;
    let mut chunk = vec![0u8; 16384];
    'outer: loop {
        // parse what we have
        loop {
            if inbuf.len() < 2 { break; }
            let op = inbuf[0] & 0x0f;
            let masked = inbuf[1] & 0x80 != 0;
            let mut len = (inbuf[1] & 0x7f) as usize;
            let mut off = 2;
            if len == 126 { if inbuf.len() < 4 { break; } len = u16::from_be_bytes([inbuf[2], inbuf[3]]) as usize; off = 4; }
            else if len == 127 {
                if inbuf.len() < 10 { break; }
                let big = u64::from_be_bytes(inbuf[2..10].try_into().unwrap());
                if big > limit as u64 { wwarn!("ws {ip}: message of {big} B, closing"); break 'outer; }
                len = big as usize; off = 10;
            }
            if len > limit { wwarn!("ws {ip}: message of {len} B, closing"); break 'outer; }
            if !masked { wwarn!("ws {ip}: unmasked client frame, closing"); break 'outer; }
            if inbuf.len() < off + 4 + len { break; }
            let mask = [inbuf[off], inbuf[off + 1], inbuf[off + 2], inbuf[off + 3]];
            let mut payload: Vec<u8> = inbuf[off + 4..off + 4 + len].to_vec();
            for (i, b) in payload.iter_mut().enumerate() { *b ^= mask[i & 3]; }
            inbuf.drain(..off + 4 + len);
            match op {
                0 | 2 => crate::util::guarded("feed", || feeder.feed(&payload)),
                8 => { closed_sent = true; let _ = wr.write_all(&ws_frame(8, &payload[..payload.len().min(2)])).await; break 'outer; }
                9 => { let _ = wr.write_all(&ws_frame(10, &payload)).await; }
                10 => {}
                _ => { wwarn!("ws {ip}: opcode {op} not supported, closing"); break 'outer; }
            }
        }
        tokio::select! {
            n = tokio::time::timeout(std::time::Duration::from_secs(IDLE_SECS), rd.read(&mut chunk)) => {
                match n { Ok(Ok(n)) if n > 0 => inbuf.extend_from_slice(&chunk[..n]), _ => break }
            }
            out = rx.recv() => {
                match out {
                    Some(Out::Data(d)) => { if wr.write_all(&ws_frame(2, &d)).await.is_err() { break; } }
                    Some(Out::Close) | None => break,
                }
            }
        }
    }
    if !closed_sent { let _ = wr.write_all(&ws_frame(8, &[0x03, 0xe8])).await; }
    let _ = wr.shutdown().await;
    feeder.closed();
}
