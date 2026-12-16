//! Welcome-back gift (UIBackAwardLayer): a player away for returnLoginDays days gets the returnLoginReward award.
use crate::awards::{grant, resolve_award};
use crate::cfg::global_str;
use crate::game::{on, SendOpts};
use crate::jx::*;
use crate::players::{load_player, save_player};
use crate::util::now_sec;
use serde_json::{json, Value};

fn parse_date_ms(d: &str) -> i64 {
    chrono::NaiveDate::parse_from_str(d, "%Y-%m-%d").ok().and_then(|x| x.and_hms_opt(0, 0, 0)).map(|x| x.and_utc().timestamp_millis()).unwrap_or(0)
}

/// Called at login before lastLoginDate moves on: a long absence opens the offer.
pub fn check_comeback(p: &mut Value, prev_date: &str, today: &str) {
    if prev_date.is_empty() { return; }
    let days = (parse_date_ms(today) - parse_date_ms(prev_date)) as f64 / 86_400_000.0;
    let need = { let v = num(&Value::from(global_str("returnLoginDays"))); if v != 0.0 { v } else { 30.0 } };
    if days >= need {
        let valid = { let v = num(&Value::from(global_str("returnLoginRewardValidDays"))); if v != 0.0 { v } else { 7.0 } };
        p.put("comeback", json!({ "until": now_sec() + (valid * 86400.0) as i64, "claimed": false }));
    }
}

/// Account.comebackAwardTime.
pub fn comeback_time(p: &Value) -> i64 {
    let c = p.g("comeback");
    if c.is_object() && !c.gb("claimed") && c.gi("until") > now_sec() { c.gi("until") } else { 0 }
}

pub fn register() {
    on(2510, |s, _req, hdr| {
        let p = load_player(s.user_id.get());
        let Some(mut p) = p.filter(|p| comeback_time(p) != 0) else { return s.send_with(2510, json!({ "awards": [] }), SendOpts::err(hdr, 1)) };
        p.obj_mut("comeback").put("claimed", true);
        let id = { let v = num(&Value::from(global_str("returnLoginReward"))); if v != 0.0 { v as i64 } else { 200 } };
        let awards = grant(&mut p, &resolve_award(id));
        save_player(&p);
        s.reply(2510, json!({ "awards": awards }), hdr);
    });
}
