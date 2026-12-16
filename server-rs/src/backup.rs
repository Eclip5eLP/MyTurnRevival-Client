//! Daily snapshots of the persistent state (<dataDir>/backups/YYYY-MM-DD/: accounts.json, players/, admin/), kept for
//! MT_BACKUP_DAYS days (default 7).
use crate::config::config;
use crate::util::*;
use crate::{winfo, wwarn};
use std::path::Path;

fn copy_dir(src: &Path, dst: &Path) -> std::io::Result<()> {
    std::fs::create_dir_all(dst)?;
    for e in std::fs::read_dir(src)? {
        let e = e?;
        let to = dst.join(e.file_name());
        if e.file_name().to_string_lossy().ends_with(".tmp") { continue; }
        if e.file_type()?.is_dir() { copy_dir(&e.path(), &to)?; } else { std::fs::copy(e.path(), to)?; }
    }
    Ok(())
}

pub fn backup_now() -> String {
    let keep_days: i64 = std::env::var("MT_BACKUP_DAYS").ok().and_then(|v| v.parse().ok()).unwrap_or(7);
    let root = config().data_dir.join("backups");
    let day = today();
    let dst = root.join(&day);
    let _ = std::fs::create_dir_all(&dst);
    for name in ["accounts.json", "players", "admin"] {
        let src = config().data_dir.join(name);
        if !src.exists() { continue; }
        let to = dst.join(name);
        let _ = if src.is_dir() { copy_dir(&src, &to) } else { std::fs::copy(&src, &to).map(|_| ()) };
    }
    if let Ok(rd) = std::fs::read_dir(&root) {
        for e in rd.flatten() {
            let n = e.file_name().to_string_lossy().to_string();
            let ok = n.len() == 10 && n.chars().enumerate().all(|(i, c)| if i == 4 || i == 7 { c == '-' } else { c.is_ascii_digit() });
            if !ok { continue; }
            if let Ok(d) = chrono::NaiveDate::parse_from_str(&n, "%Y-%m-%d") {
                let ms = d.and_hms_opt(0, 0, 0).unwrap().and_utc().timestamp_millis();
                if now_ms() - ms > keep_days * 86_400_000 { let _ = std::fs::remove_dir_all(e.path()); }
            }
        }
    }
    winfo!("backup written to {}", dst.display());
    dst.to_string_lossy().to_string()
}

pub fn start_backups() {
    let run = || { let r = std::panic::catch_unwind(backup_now); if r.is_err() { wwarn!("backup failed"); } };
    std::mem::forget(set_timeout(60_000, run)); // shortly after start, then daily
    std::mem::forget(set_interval(24 * 3600_000, run));
}
