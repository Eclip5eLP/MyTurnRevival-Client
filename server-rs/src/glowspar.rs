//! Glowspar Extraction: earned via Season Pass reward, never bought; while active gives a daily claim and a Madust discount.
use crate::awards::{grant, resolve_award};
use crate::economy::economy;
use crate::jx::*;
use crate::util::*;
use serde_json::{json, Value};

pub const GLOWSPAR_EVENT: i64 = 2;
/// Cfg_Item 129901: Glowspar Extraction as a reward; awards grant() turns it into days.
pub const GLOWSPAR_ITEM: i64 = 129901;
pub const GLOWSPAR_TASK: i64 = 306002;
const DAY: i64 = 86_400_000;

fn state_of(p: &mut Value) -> &mut Value {
    if !p.get("glowspar").map(|v| v.is_object()).unwrap_or(false) {
        p.put("glowspar", json!({ "expires": 0, "granted": [], "lastClaim": "" }));
    }
    p.get_mut("glowspar").unwrap()
}
fn peek(p: &Value) -> (i64, String) { (p.g("glowspar").gi("expires"), p.g("glowspar").gt("lastClaim")) }

pub fn glowspar_active(p: &Value) -> bool { peek(p).0 > now_ms() }
/// Account.subExpires (ms).
pub fn glowspar_expires(p: &Value) -> i64 { peek(p).0 }

/// One Glowspar Extraction: `days` more days, up to maxDays.
pub fn grant_glowspar(p: &mut Value) {
    let eco = economy();
    let cfg = eco.g("glowspar");
    if cfg.gi("days") == 0 { return; }
    let st = state_of(p);
    st.arr_mut("granted").push(Value::from(month_key()));
    let now = now_ms();
    let max_days = if cfg.gi("maxDays") != 0 { cfg.gi("maxDays") } else { 180 };
    let exp = st.gi("expires");
    let nv = (now.max(exp) + cfg.gi("days") * DAY).min(now + max_days * DAY);
    st.put("expires", nv);
}

/// Protocol.MagicLimbec for response2506.
pub fn magic_limbec_msg(p: &mut Value) -> Value {
    state_of(p);
    let (exp, last) = peek(p);
    let active = exp > now_ms();
    let claimed = last == today();
    json!({
        "isTrial": false, "isSubscribe": active, "subExpires": exp.to_string(), "autoResume": "0",
        "tasks": [{ "taskId": GLOWSPAR_TASK, "finishNum": if active { 1 } else { 0 }, "state": if claimed { 1 } else if active { 0 } else { -1 },
            "time": next_midnight(), "taskState": active }],
    })
}

/// The daily claim; None when not active, Some(empty) when already claimed today.
pub fn claim_glowspar(p: &mut Value) -> Option<Vec<Value>> {
    state_of(p);
    if !glowspar_active(p) { return None; }
    if peek(p).1 == today() { return Some(vec![]); }
    state_of(p).put("lastClaim", today());
    Some(grant(p, &resolve_award(7)))
}
