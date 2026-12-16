//! The endless rotations that need dates in the client's config: task events (Cfg_EventConfig) and Season Pass seasons.
use crate::cfg::base_table;
use crate::jx::*;
use chrono::{Datelike, TimeZone, Utc};
use serde_json::{json, Value};

pub const EPOCH: i64 = 1767571200; // 2026-01-05 00:00 UTC, a Monday
const WEEK: i64 = 7 * 86400;
pub const MAIN_EVENTS: [i64; 14] = [3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 17, 18];
pub fn hero_events() -> Vec<i64> { (0..13).map(|i| 10000001 + i).collect() }
pub const SEASONS: [i64; 12] = [10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21];

/// The running or next window of each id in an endless rotation (insertion order).
fn windows(ids: &[i64], length: &dyn Fn(i64) -> i64, now: i64) -> Vec<(i64, (i64, i64))> {
    let cycle: i64 = ids.iter().map(|id| length(*id)).sum();
    let k = (now - EPOCH).div_euclid(cycle);
    let mut out: Vec<(i64, (i64, i64))> = vec![];
    for base in [k, k + 1] {
        let mut start = EPOCH + base * cycle;
        for id in ids {
            let end = start + length(*id);
            if !out.iter().any(|(i, _)| i == id) && end > now { out.push((*id, (start, end))); }
            start = end;
        }
    }
    out
}

fn month_start(m: i64) -> i64 { Utc.with_ymd_and_hms(m.div_euclid(12) as i32, (m.rem_euclid(12) + 1) as u32, 1, 0, 0, 0).unwrap().timestamp() }

/// Season of a month index (active currentSeason uses the same).
pub fn season_of_month(m: i64) -> i64 { SEASONS[m.rem_euclid(SEASONS.len() as i64) as usize] }

pub struct Schedule { pub events: Obj, pub seasons: Obj, pub key: String, pub latest: i64 }

/// "e:<id>:<start>:<end>" and "s:<id>:<begin>:<end>:<year>:<month>" joined with ";", for loginWeb.
pub fn schedule_text(now: i64) -> String {
    let s = schedule(now);
    let mut parts: Vec<String> = vec![];
    for (id, r) in &s.events { parts.push(format!("e:{}:{}:{}", id, r.gt("startDate"), r.gt("endDate"))); }
    for (id, r) in &s.seasons { parts.push(format!("s:{}:{}:{}:{}:{}", id, r.gt("beginDate"), r.gt("endDate"), r.gt("year"), r.gt("month"))); }
    parts.join(";")
}

pub fn schedule(now: i64) -> Schedule {
    let mut ev_base = Obj::new();
    if let Value::Object(t) = base_table("Cfg_EventConfig_Json") { for r in t.values() { ev_base.insert(r.gt("eventId"), r.clone()); } }
    let main_len = |id: i64| -> i64 {
        let r = ev_base.get(&id.to_string()).cloned().unwrap_or(Value::Null);
        let days = (r.gf("endDate") - r.gf("startDate")) / 86400.0;
        let weeks = (days / 7.0).round().clamp(1.0, 3.0) as i64;
        weeks * WEEK
    };
    let hero_len = |_: i64| 2 * WEEK;
    let mut events = Obj::new();
    let mut starts: Vec<i64> = vec![];
    let hero = hero_events();
    for (ids, len) in [(&MAIN_EVENTS[..], &main_len as &dyn Fn(i64) -> i64), (&hero[..], &hero_len as &dyn Fn(i64) -> i64)] {
        for (id, (s, e)) in windows(ids, len, now) {
            let mut row = ev_base.get(&id.to_string()).cloned().unwrap_or(json!({}));
            row.put("startDate", s); row.put("endDate", e); row.put("bufferDate", e);
            events.insert(id.to_string(), row);
            if s <= now { starts.push(s); }
        }
    }
    let mut se_base = Obj::new();
    if let Value::Object(t) = base_table("Cfg_ActiveSeason_Json") { for r in t.values() { se_base.insert(r.gt("season"), r.clone()); } }
    let d = Utc.timestamp_opt(now, 0).unwrap();
    let cur = d.year() as i64 * 12 + d.month0() as i64;
    let mut seasons = Obj::new();
    for m in cur..cur + SEASONS.len() as i64 {
        let id = season_of_month(m);
        let a = month_start(m);
        let mut row = se_base.get(&id.to_string()).cloned().unwrap_or(json!({}));
        row.put("beginDate", a); row.put("endDate", month_start(m + 1)); row.put("year", m.div_euclid(12)); row.put("month", m.rem_euclid(12) + 1);
        // 16-21: our own banners carry the season's name: no "Season N" caption
        if id >= 16 {
            row.put("bgImg_language", format!("activeSeason_bgImg_{id}"));
            row.put("markVisible_language", "activeSeason_markVisible_1");
        }
        seasons.insert(id.to_string(), row);
    }
    starts.push(month_start(cur));
    let events = js_order(events);
    let seasons = js_order(seasons);
    let key = json!([events.iter().map(|(k, r)| json!([k, r.g("startDate")])).collect::<Vec<_>>(), seasons.iter().map(|(k, r)| json!([k, r.g("beginDate")])).collect::<Vec<_>>()]).to_string();
    let latest = starts.into_iter().max().unwrap_or(0);
    Schedule { events, seasons, key, latest }
}

/// `myturn-server schedule-write <content dir> <key file> [unix time]`: write the current event / season rotation into
/// <content dir>/cfg_patches (for the cfg.bundle build) and its key into <key file>, so a built cfg.bundle can be matched to the schedule it carries.
pub fn write_patches(args: &[String]) -> Result<(), String> {
    let (Some(dir), Some(key_file)) = (args.first(), args.get(1)) else { return Err("usage: schedule-write <content dir> <key file> [unix time]".into()) };
    let now: i64 = args.get(2).and_then(|t| t.parse().ok()).unwrap_or_else(crate::util::now_sec);
    let s = schedule(now);
    let stamp = chrono::DateTime::from_timestamp(now, 0).ok_or("bad time")?.format("%Y-%m-%d %H:%M").to_string();
    let write = |name: &str, rows: &Obj, what: &str| -> Result<(), String> {
        let mut o = Obj::new();
        o.insert("_comment".into(), json!(format!("Generated by `myturn-server schedule-write` at {stamp} UTC: {what} (server-rs/src/schedule.rs). The live server re-dates these itself when a window rolls over (server-rs/src/live.rs). Do not edit by hand.")));
        for (k, v) in rows { o.insert(k.clone(), v.clone()); }
        let mut buf = Vec::new();
        {
            use serde::Serialize;
            let mut ser = serde_json::Serializer::with_formatter(&mut buf, serde_json::ser::PrettyFormatter::with_indent(b" "));
            Value::Object(o).serialize(&mut ser).map_err(|e| e.to_string())?;
        }
        buf.push(b'\n');
        std::fs::write(std::path::Path::new(dir).join("cfg_patches").join(format!("{name}.json")), buf).map_err(|e| e.to_string())
    };
    write("Cfg_EventConfig_Json", &s.events, "the endless event rotation")?;
    write("Cfg_ActiveSeason_Json", &s.seasons, "the endless Season Pass rotation, one themed season a month")?;
    std::fs::write(key_file, format!("{}\n", s.key)).map_err(|e| e.to_string())?;
    let running: Vec<&String> = s.events.iter().filter(|(_, r)| r.gf("startDate") <= now as f64).map(|(k, _)| k).collect();
    let season = s.seasons.iter().find(|(_, r)| r.gf("beginDate") <= now as f64 && (now as f64) < r.gf("endDate")).map(|(k, _)| k.clone()).unwrap_or_default();
    println!("schedule: events running {}; season {season}", running.iter().map(|s| s.as_str()).collect::<Vec<_>>().join(", "));
    Ok(())
}
