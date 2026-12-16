//! Live re-dating: keeps the server's own event and Season Pass tables on the rotation (schedule.rs) while it runs.
//! MT_LIVE_OFFSET (seconds, tests only) shifts the schedule's clock.
use crate::cfg::set_override;
use crate::schedule::schedule;
use crate::util::*;

pub fn live_now() -> i64 { now_sec() + std::env::var("MT_LIVE_OFFSET").ok().and_then(|v| v.parse::<i64>().ok()).unwrap_or(0) }

/// Bring the server tables up to date with the schedule.
pub fn refresh_live() {
    let s = schedule(live_now());
    set_override("Cfg_EventConfig_Json", s.events);
    set_override("Cfg_ActiveSeason_Json", s.seasons);
}

/// Check at startup and then every 10 minutes.
pub fn start_live() {
    refresh_live();
    std::mem::forget(set_interval(10 * 60_000, refresh_live));
}
