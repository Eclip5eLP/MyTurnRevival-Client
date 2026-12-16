//! A small HTTP/1.1 server (one request per connection) for the usercenter and the admin API, plus the WebSocket upgrade.
use crate::{wwarn};
use std::collections::HashMap;
use std::future::Future;
use std::path::PathBuf;
use std::pin::Pin;
use std::rc::Rc;
use tokio::io::{AsyncReadExt, AsyncSeekExt, AsyncWriteExt};
use tokio::net::TcpStream;

pub struct Req {
    pub method: String,
    pub url: String,
    pub headers: HashMap<String, String>,
    pub body: Vec<u8>,
    pub peer: String,
}
impl Req {
    pub fn path(&self) -> &str { self.url.split(['?', '#']).next().unwrap_or("") }
    pub fn query(&self, k: &str) -> Option<String> {
        let q = self.url.split_once('?')?.1;
        parse_form(q).into_iter().find(|(a, _)| a == k).map(|(_, v)| v)
    }
    pub fn header(&self, k: &str) -> &str { self.headers.get(k).map(|s| s.as_str()).unwrap_or("") }
    pub fn body_text(&self) -> String { String::from_utf8_lossy(&self.body).into_owned() }
}

pub enum Body { Bytes(Vec<u8>), File { path: PathBuf, start: u64, end: u64 } }
pub struct Res { pub status: u16, pub headers: Vec<(String, String)>, pub body: Body }
impl Res {
    pub fn new(status: u16) -> Res { Res { status, headers: vec![], body: Body::Bytes(vec![]) } }
    pub fn header(mut self, k: &str, v: &str) -> Res { self.headers.push((k.to_string(), v.to_string())); self }
    pub fn body(mut self, b: impl Into<Vec<u8>>) -> Res { self.body = Body::Bytes(b.into()); self }
    pub fn text(status: u16, text: &str) -> Res { Res::new(status).header("Content-Type", "text/plain; charset=utf-8").body(text.as_bytes().to_vec()) }
    pub fn json(status: u16, v: &serde_json::Value) -> Res {
        Res::new(status).header("Content-Type", "application/json; charset=utf-8").body(v.to_string().into_bytes())
    }
}

fn reason(s: u16) -> &'static str {
    match s { 200 => "OK", 206 => "Partial Content", 301 => "Moved Permanently", 302 => "Found", 304 => "Not Modified", 400 => "Bad Request", 401 => "Unauthorized",
        403 => "Forbidden", 404 => "Not Found", 405 => "Method Not Allowed", 409 => "Conflict", 413 => "Payload Too Large", 416 => "Range Not Satisfiable",
        426 => "Upgrade Required", 429 => "Too Many Requests", 500 => "Internal Server Error", _ => "OK" }
}

pub fn parse_form(s: &str) -> Vec<(String, String)> {
    s.split('&').filter(|p| !p.is_empty()).map(|p| {
        let (k, v) = p.split_once('=').unwrap_or((p, ""));
        (url_decode(k), url_decode(v))
    }).collect()
}
pub fn url_decode(s: &str) -> String {
    let b = s.as_bytes();
    let mut out = Vec::with_capacity(b.len());
    let mut i = 0;
    while i < b.len() {
        match b[i] {
            b'+' => { out.push(b' '); i += 1; }
            b'%' if i + 2 < b.len() + 0 && i + 2 <= b.len() - 1 + 0 => {
                if let Ok(v) = u8::from_str_radix(&s[i + 1..i + 3], 16) { out.push(v); i += 3; } else { out.push(b'%'); i += 1; }
            }
            c => { out.push(c); i += 1; }
        }
    }
    String::from_utf8_lossy(&out).into_owned()
}

/// The part of the head (everything up to and including the blank line) and what was read beyond it.
async fn read_head(sock: &mut TcpStream) -> Option<(Vec<u8>, Vec<u8>)> {
    let mut buf = Vec::new();
    let mut chunk = [0u8; 4096];
    loop {
        if let Some(p) = buf.windows(4).position(|w| w == b"\r\n\r\n") {
            let rest = buf.split_off(p + 4);
            return Some((buf, rest));
        }
        if buf.len() > 64 * 1024 { return None; }
        let n = sock.read(&mut chunk).await.ok()?;
        if n == 0 { return None; }
        buf.extend_from_slice(&chunk[..n]);
    }
}

pub struct Head { pub method: String, pub url: String, pub headers: HashMap<String, String> }
pub fn parse_head(raw: &[u8]) -> Option<Head> {
    let text = String::from_utf8_lossy(raw);
    let mut lines = text.split("\r\n");
    let first = lines.next()?;
    let mut p = first.split(' ');
    let method = p.next()?.to_string();
    let url = p.next()?.to_string();
    let mut headers = HashMap::new();
    for l in lines {
        if let Some((k, v)) = l.split_once(':') { headers.insert(k.trim().to_ascii_lowercase(), v.trim().to_string()); }
    }
    Some(Head { method, url, headers })
}

async fn read_body(sock: &mut TcpStream, head: &Head, mut rest: Vec<u8>, limit: usize) -> Option<Vec<u8>> {
    if head.headers.get("transfer-encoding").map(|v| v.to_ascii_lowercase().contains("chunked")).unwrap_or(false) {
        let mut out = Vec::new();
        let mut chunk = [0u8; 4096];
        loop {
            // find a chunk size line
            let Some(pos) = rest.windows(2).position(|w| w == b"\r\n") else {
                let n = sock.read(&mut chunk).await.ok()?;
                if n == 0 { return None; }
                rest.extend_from_slice(&chunk[..n]);
                continue;
            };
            let size = usize::from_str_radix(String::from_utf8_lossy(&rest[..pos]).split(';').next()?.trim(), 16).ok()?;
            if size == 0 { return Some(out); }
            while rest.len() < pos + 2 + size + 2 {
                let n = sock.read(&mut chunk).await.ok()?;
                if n == 0 { return None; }
                rest.extend_from_slice(&chunk[..n]);
            }
            out.extend_from_slice(&rest[pos + 2..pos + 2 + size]);
            if out.len() > limit { return None; }
            rest.drain(..pos + 2 + size + 2);
        }
    }
    let len: usize = head.headers.get("content-length").and_then(|v| v.parse().ok()).unwrap_or(0);
    if len > limit { return None; }
    let mut chunk = [0u8; 8192];
    while rest.len() < len {
        let n = sock.read(&mut chunk).await.ok()?;
        if n == 0 { return None; }
        rest.extend_from_slice(&chunk[..n]);
    }
    rest.truncate(len);
    Some(rest)
}

pub async fn write_res(sock: &mut TcpStream, res: Res, head_only: bool) {
    let (len, file) = match &res.body {
        Body::Bytes(b) => (b.len() as u64, None),
        Body::File { path, start, end } => (end - start + 1, Some((path.clone(), *start))),
    };
    let mut head = format!("HTTP/1.1 {} {}\r\n", res.status, reason(res.status));
    let has_len = res.headers.iter().any(|(k, _)| k.eq_ignore_ascii_case("content-length"));
    for (k, v) in &res.headers { head.push_str(&format!("{k}: {v}\r\n")); }
    if !has_len { head.push_str(&format!("Content-Length: {len}\r\n")); }
    head.push_str("Connection: close\r\n\r\n");
    if sock.write_all(head.as_bytes()).await.is_err() { return; }
    if head_only { return; }
    match (&res.body, file) {
        (Body::Bytes(b), _) => { let _ = sock.write_all(b).await; }
        (_, Some((path, start))) => {
            if let Ok(mut f) = tokio::fs::File::open(&path).await {
                if f.seek(std::io::SeekFrom::Start(start)).await.is_ok() {
                    let mut take = f.take(len);
                    let _ = tokio::io::copy(&mut take, sock).await;
                }
            }
        }
        _ => {}
    }
    let _ = sock.shutdown().await;
}

pub type HttpHandler = Rc<dyn Fn(Req) -> Pin<Box<dyn Future<Output = Res>>>>;

/// Serve HTTP on a port (single request per connection). `upgrade` gets the socket when the request asks for a WebSocket.
pub async fn serve(host: &str, port: u16, name: &str, handler: HttpHandler) {
    let listener = match tokio::net::TcpListener::bind((host, port)).await {
        Ok(l) => l,
        Err(e) => { wwarn!("{name} port {port}: {e}"); return; }
    };
    crate::winfo!("{name} listening on :{port}");
    crate::util::spawn(async move {
        loop {
            let Ok((mut sock, addr)) = listener.accept().await else { continue };
            let handler = handler.clone();
            crate::util::spawn(async move {
                let peer = addr.ip().to_string();
                let fut = async {
                    let (head_raw, rest) = read_head(&mut sock).await?;
                    let head = parse_head(&head_raw)?;
                    let body = match read_body(&mut sock, &head, rest, 4 * 1024 * 1024).await { Some(b) => b, None => return None };
                    Some((head, body))
                };
                let got = tokio::time::timeout(std::time::Duration::from_secs(60), fut).await.ok().flatten();
                let Some((head, body)) = got else { let _ = sock.shutdown().await; return };
                let head_only = head.method == "HEAD";
                let req = Req { method: head.method, url: head.url, headers: head.headers, body, peer };
                let res = handler(req).await;
                write_res(&mut sock, res, head_only).await;
            });
        }
    });
}

/// Client address: behind the Cloudflare tunnel every request comes from cloudflared on this host, so CF-Connecting-IP is used,
/// but only when the peer is local/private (a header sent from the internet is ignored).
pub fn client_ip_of(peer: &str, cf: &str) -> String {
    let peer = peer.trim_start_matches("::ffff:");
    let local = peer.starts_with("127.") || peer.starts_with("10.") || peer.starts_with("192.168.") || peer == "::1"
        || peer.starts_with("fc") || peer.starts_with("fd")
        || (peer.starts_with("172.") && peer.split('.').nth(1).and_then(|s| s.parse::<u8>().ok()).map(|n| (16..=31).contains(&n)).unwrap_or(false));
    if local && !cf.is_empty() { cf.to_string() } else { peer.to_string() }
}
pub fn client_ip(req: &Req) -> String { client_ip_of(&req.peer, req.header("cf-connecting-ip")) }
