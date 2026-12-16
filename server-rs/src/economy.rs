//! Revival economy settings (economy.json): where crystals come from, and the function switches (response1616).
use crate::admin::event;
use crate::awards::grant;
use crate::cfg::{rows, rows_shared};
use crate::config::config;
use crate::jx::*;
use crate::wwarn;
use rand::Rng;
use serde_json::{json, Value};
use std::cell::RefCell;
use std::rc::Rc;
use std::time::SystemTime;

pub const ITEM_CRYSTAL: i64 = 120601;

thread_local! { static CACHE: RefCell<Option<(SystemTime, Rc<Value>)>> = RefCell::new(None); }

/// The settings, re-read when the file changes (edit and it applies without a restart).
pub fn economy() -> Rc<Value> {
    let file = &config().economy_file;
    let at = std::fs::metadata(file).and_then(|m| m.modified());
    CACHE.with(|c| {
        let mut c = c.borrow_mut();
        match at {
            Ok(at) => {
                if c.as_ref().map(|(t, _)| *t != at).unwrap_or(true) {
                    match std::fs::read_to_string(file).ok().and_then(|t| serde_json::from_str::<Value>(&t).ok()) {
                        Some(v) => *c = Some((at, Rc::new(v))),
                        None => { wwarn!("economy.json unreadable; all crystal sources off"); *c = Some((at, Rc::new(empty()))); }
                    }
                }
            }
            Err(_) => { wwarn!("economy.json unreadable; all crystal sources off"); *c = Some((SystemTime::UNIX_EPOCH, Rc::new(empty()))); }
        }
        c.as_ref().unwrap().1.clone()
    })
}
fn empty() -> Value { json!({ "crystals": { "battleWin": { "chance": 0, "amount": 0 }, "firstWinOfDay": 0 }, "functionSwitches": {} }) }

/// Crystals after a match: the random drop (crystals.matchDrop) plus the old win sources. Returns CAwardMsg entries.
pub fn match_crystals(p: &mut Value, battle_type: i64, won: bool) -> Vec<Value> {
    let eco = economy();
    let c = eco.g("crystals");
    let mut amount: i64 = 0;
    let d = c.g("matchDrop");
    let mut rng = rand::thread_rng();
    if d.is_object() && d.ga("modes").iter().any(|m| int(m) == battle_type) {
        let r = if won { d.g("win") } else { d.g("loss") };
        if r.gi("max") > 0 && rng.gen::<f64>() < r.gf("chance") {
            amount += r.gi("min") + (rng.gen::<f64>() * (r.gi("max") - r.gi("min") + 1) as f64).floor() as i64;
        }
    }
    if won {
        let bw = c.g("battleWin");
        if bw.gi("amount") > 0 && rng.gen::<f64>() < bw.gf("chance") { amount += bw.gi("amount"); }
        let today = crate::util::today();
        if p.gs("lastWinDay") != today {
            p.put("lastWinDay", today);
            amount += c.gi("firstWinOfDay");
        }
    }
    if amount > 0 { event("crystals", p.gi("userId"), json!({ "delta": amount, "source": "match" })); }
    if amount > 0 { grant(p, &[crate::awards::ig(ITEM_CRYSTAL, amount)]) } else { vec![] }
}

/// response1616.unlocks: Cfg_FunctionSwitch states, with economy.json overrides. State 2 for an activation-condition switch
/// once the player meets it (condition 1 = Chronicles chapter >= parameter).
pub fn function_switches(p: Option<&Value>) -> Value {
    let mut out = Obj::new();
    let mut chapter: Option<i64> = None; // the Chronicles chapter, worked out once (it copies the player)
    for r in rows_shared("Cfg_FunctionSwitch_Json") {
        let mut state = r.gi("switchState");
        if state == 1 && r.gi("activationCondition") == 1 {
            if let Some(p) = p { if *chapter.get_or_insert_with(|| crate::career::current_chapter(p)) >= r.gi("parameter") { state = 2; } }
        }
        out.insert(r.gt("id"), Value::from(state));
    }
    if let Some(o) = economy().go("functionSwitches") {
        for (k, v) in o { if !k.starts_with('_') { out.insert(k.clone(), v.clone()); } }
    }
    Value::Object(js_order(out))
}
