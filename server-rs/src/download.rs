//! APK and Windows downloads: GET /usercenter/download/<name>.apk|.zip streams the file from MT_DOWNLOAD_DIR while the admin
//! switch is on (Range requests answered). Off -> 403 with the admin's message.
use crate::admin::{downloads_state, event};
use crate::http::{Body, Req, Res};
use crate::whttp;
use serde_json::json;
use std::path::PathBuf;

fn dir() -> PathBuf { std::env::var("MT_DOWNLOAD_DIR").map(PathBuf::from).unwrap_or_else(|_| std::env::current_dir().unwrap_or_default().join("download")) }
fn name_ok(n: &str) -> bool {
    let Some((stem, ext)) = n.rsplit_once('.') else { return false };
    !stem.is_empty() && matches!(ext, "apk" | "zip") && n.chars().all(|c| c.is_ascii_alphanumeric() || c == '.' || c == '_' || c == '-')
}
fn plain(status: u16, t: &str) -> Res { Res::text(status, t).header("Cache-Control", "no-store") }

pub fn handle_download(req: &Req, name: &str) -> Res {
    let (on, message) = downloads_state();
    if !on {
        whttp!("download {name} refused: downloads are off");
        return plain(403, if message.is_empty() { "Downloads are paused right now. Please try again later." } else { &message });
    }
    let file = dir().join(name);
    let size = if name_ok(name) { std::fs::metadata(&file).map(|m| m.len()).unwrap_or(0) } else { 0 };
    if !name_ok(name) || !file.is_file() { return plain(404, "Not found."); }
    let ty = if name.ends_with(".zip") { "application/zip" } else { "application/vnd.android.package-archive" };
    let mk = |status: u16| Res::new(status).header("Content-Type", ty).header("Content-Disposition", &format!("attachment; filename=\"{name}\""))
        .header("Accept-Ranges", "bytes").header("Cache-Control", "no-store"); // never from a cache: the switch must apply at once
    let (mut start, mut end) = (0u64, size.saturating_sub(1));
    let range = req.header("range");
    let parsed = range.strip_prefix("bytes=").and_then(|r| r.split_once('-')).filter(|(a, b)| (!a.is_empty() || !b.is_empty()) && a.chars().chain(b.chars()).all(|c| c.is_ascii_digit()));
    let mut res;
    if let Some((a, b)) = parsed {
        if !a.is_empty() { start = a.parse().unwrap_or(0); } else { start = size.saturating_sub(b.parse().unwrap_or(0)); }
        end = if !a.is_empty() && !b.is_empty() { b.parse::<u64>().unwrap_or(0).min(size.saturating_sub(1)) } else { size.saturating_sub(1) };
        if start > end || start >= size { return Res::new(416).header("Content-Range", &format!("bytes */{size}")); }
        res = mk(206).header("Content-Length", &(end - start + 1).to_string()).header("Content-Range", &format!("bytes {start}-{end}/{size}"));
    } else {
        res = mk(200).header("Content-Length", &size.to_string());
        event("download", 0, json!({ "file": name }));
    }
    res.body = Body::File { path: file, start, end };
    res
}
