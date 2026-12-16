//! Profile statistics (Career, Recent and Battle log tabs), stored on the save as `pstats`.
use crate::jx::*;
use serde_json::{json, Value};

pub const RECENT_MAX: usize = 20;
pub const ITEM_GOLD: i64 = 120600;
pub const ITEM_CRYSTAL: i64 = 120601;
pub const ITEM_PLUME: i64 = 120607;

pub fn is_pwd_type(t: i64) -> bool { [12, 13, 14, 17].contains(&t) }
pub fn is_friend_type(t: i64) -> bool { [3, 10, 11, 16].contains(&t) }

fn defaults() -> Value {
    json!({ "minutes": 0, "oneLive": 0, "allLive": 0, "streak": 0, "maxStreak": 0, "kills": 0, "ex": 0, "cards": 0, "mana": 0, "dam": 0, "obs": 0,
        "heal": 0, "gold": 0, "crystals": 0, "plumes": 0, "friendWin": 0, "friendWatch": 0, "pwdWin": 0, "pwdWatch": 0, "tweetWin": 0, "tweetWatch": 0,
        "likesGiven": 0, "recent": [], "log": [] })
}

/// The save's stats, with every missing counter filled in.
pub fn pstats_of(p: &mut Value) -> &mut Value {
    let mut d = defaults();
    if let Some(cur) = p.get("pstats").and_then(|v| v.as_object()) {
        for (k, v) in cur { d.put(k, v.clone()); }
    }
    p.put("pstats", d);
    p.get_mut("pstats").unwrap()
}

/// Count an item gain for "Gold / Crystals / Fantasy Plumes earned" (players addItem).
pub fn note_gain(p: &mut Value, itemid: i64, n: i64) {
    if n <= 0 { return; }
    let st = pstats_of(p);
    match itemid {
        ITEM_GOLD => { st.inc("gold", n as f64); }
        ITEM_CRYSTAL => { st.inc("crystals", n as f64); }
        ITEM_PLUME => { st.inc("plumes", n as f64); }
        _ => {}
    }
}
