//! response1616 (Cfg_FunctionSwitch states): a push, the client never asks. Sent at login, and again as soon as a save changes it
//! (a feature that unlocks during play, e.g. Draft at Chronicles chapter 5).
use crate::economy::function_switches;
use crate::game::{session_of, S};
use crate::jx::*;
use serde_json::{json, Value};

const KEY: &str = "switches.last";

/// Send the switches if this session has not got them like this yet. Saves before the login's own push send nothing.
pub fn push_switches(p: &Value, s: Option<S>, login: bool) {
    let Some(s) = s.or_else(|| session_of(p.gi("userId"))) else { return };
    let had = s.scratch.borrow().contains_key(KEY);
    if !login && !had { return; }
    let unlocks = function_switches(Some(p));
    let key = unlocks.to_string();
    if !login && s.scratch.borrow().get(KEY) == Some(&key) { return; }
    s.scratch.borrow_mut().insert(KEY.to_string(), key);
    s.send(1616, json!({ "unlocks": unlocks }));
}

pub fn register() { crate::players::add_save_hook(|p| push_switches(p, None, false)); }
