//! Draft mode (client: Peak, BattleType 6) per-player state: the current run, the daily free entry, totals. Holds what goes into
//! Protocol.NewPeak; the draft itself is in peak.rs.
use crate::arena::{ranking_msg, PEAK};
use crate::cfg::global_str;
use crate::jx::*;
use crate::util::month_key;
use chrono::{Datelike, TimeZone, Utc};
use serde_json::{json, Value};

pub const MAX_WINS: i64 = 5;
pub const MAX_LOSSES: i64 = 2;

/// The save's draft record {freeDay?, run?, accWins, month, monthWins, lastWin?}, rolled to the current month.
pub fn peak_of(p: &mut Value) -> &mut Value {
    if !p.g("peak").is_object() { p.put("peak", json!({ "accWins": 0, "month": month_key(), "monthWins": 0 })); }
    let pk = p.get_mut("peak").unwrap();
    if pk.gs("month") != month_key() { pk.put("month", month_key()); pk.put("monthWins", 0); }
    pk
}

/// The free entry refreshes daily at duelModeFreeTicketRefreshTime (hour, UTC; 6).
fn refresh_hour() -> i64 { num(&Value::from(global_str("duelModeFreeTicketRefreshTime"))) as i64 }
pub fn day_key_at(now_ms: i64) -> String { Utc.timestamp_millis_opt(now_ms - refresh_hour() * 3_600_000).unwrap().format("%Y-%m-%d").to_string() }
pub fn day_key() -> String { day_key_at(crate::util::now_ms()) }
/// Next free-entry refresh (unix seconds).
pub fn next_refresh() -> i64 {
    let d = Utc.timestamp_millis_opt(crate::util::now_ms() - refresh_hour() * 3_600_000).unwrap();
    let h = refresh_hour();
    Utc.with_ymd_and_hms(d.year(), d.month(), d.day(), 0, 0, 0).unwrap().timestamp() + 86400 + h * 3600
}

pub fn wins(run: &Value) -> i64 { run.ga("results").iter().filter(|x| int(x) == 1).count() as i64 }
pub fn run_over(run: &Value) -> bool { run.is_object() && (wins(run) >= MAX_WINS || run.ga("results").len() as i64 - wins(run) >= MAX_LOSSES) }
pub fn free_available(p: &mut Value) -> bool { peak_of(p).gs("freeDay") != day_key() }

pub fn curr_state(p: &mut Value) -> i64 {
    let run = peak_of(p).g("run").clone();
    if run.is_object() { return if run_over(&run) { 3 } else { 2 }; }
    if free_available(p) { 0 } else { 1 }
}

/// Protocol.NewPeak.
pub fn new_peak_msg(p: &mut Value) -> Value {
    let r = peak_of(p).clone();
    let run = r.g("run");
    let free = free_available(p);
    let state = curr_state(p);
    let last = r.g("lastWin");
    json!({
        "nextRefreshTime": next_refresh(),
        "freeCount": if free { 1 } else { 0 },
        "currMultiple": if run.is_object() { run.gi("multiple") } else { 1 },
        "currState": state,
        "battleResult": run.g("results").clone(),
        "lastWinRoles": last.g("roles").clone(),
        "lastWinEquips": last.g("equips").clone(),
        "lastWinItems": last.g("items").clone(),
        "activeRewardCount": 0,
        "accWins": r.gi("accWins"),
        "ranking": ranking_msg(p, PEAK),
        "monthTotalWins": r.gi("monthWins"),
        "turnState": 0,
    })
}
