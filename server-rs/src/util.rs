//! Small helpers shared by the game modules, plus timers for the single-threaded runtime.
use chrono::{Datelike, Duration, TimeZone, Timelike, Utc};
use std::future::Future;
use std::time::Duration as StdDuration;

pub fn now_ms() -> i64 { Utc::now().timestamp_millis() }
pub fn now_sec() -> i64 { Utc::now().timestamp() }
/// Next 00:00 UTC, unix seconds.
pub fn next_midnight() -> i64 {
    let d = Utc::now();
    let m = Utc.with_ymd_and_hms(d.year(), d.month(), d.day(), 0, 0, 0).unwrap() + Duration::days(1);
    m.timestamp()
}
/// Monday 00:00 UTC of next week, unix seconds.
pub fn next_monday() -> i64 {
    let d = Utc::now();
    let start = Utc.with_ymd_and_hms(d.year(), d.month(), d.day(), 0, 0, 0).unwrap();
    let dow = d.weekday().num_days_from_sunday() as i64; // JS getUTCDay
    let add = { let x = (8 - dow) % 7; if x == 0 { 7 } else { x } };
    (start + Duration::days(add)).timestamp()
}
/// Today's UTC date, "YYYY-MM-DD".
pub fn today() -> String { Utc::now().format("%Y-%m-%d").to_string() }
/// UTC month, "YYYYMM".
pub fn month_key() -> String { let d = Utc::now(); format!("{}{:02}", d.year(), d.month()) }
pub fn iso_now() -> String { Utc::now().format("%Y-%m-%dT%H:%M:%S%.3fZ").to_string() }
pub fn iso_of_ms(ms: i64) -> String {
    Utc.timestamp_millis_opt(ms).single().unwrap_or_else(Utc::now).format("%Y-%m-%dT%H:%M:%S%.3fZ").to_string()
}
pub fn hour_utc() -> u32 { Utc::now().hour() }

/// Handle of a timer started with `set_timeout` / `set_interval`.
pub struct Timer(tokio::task::JoinHandle<()>);
impl Timer { pub fn cancel(&self) { self.0.abort(); } }

pub fn spawn<F: Future<Output = ()> + 'static>(f: F) { tokio::task::spawn_local(f); }
pub fn set_timeout<F: FnOnce() + 'static>(ms: u64, f: F) -> Timer {
    Timer(tokio::task::spawn_local(async move {
        tokio::time::sleep(StdDuration::from_millis(ms)).await;
        guarded("timer", f);
    }))
}
pub fn set_interval<F: FnMut() + 'static>(ms: u64, mut f: F) -> Timer {
    Timer(tokio::task::spawn_local(async move {
        let mut iv = tokio::time::interval(StdDuration::from_millis(ms.max(1)));
        iv.tick().await;
        loop {
            iv.tick().await;
            guarded("interval", &mut f);
        }
    }))
}
/// Run a callback; a panic is logged instead of taking the server down (the TS server's uncaughtException handler).
pub fn guarded<F: FnOnce()>(what: &str, f: F) {
    if let Err(e) = std::panic::catch_unwind(std::panic::AssertUnwindSafe(f)) {
        let msg = e.downcast_ref::<String>().cloned().or_else(|| e.downcast_ref::<&str>().map(|s| s.to_string())).unwrap_or_default();
        crate::log::warn(&format!("uncaught in {what}: {msg}"));
    }
}
