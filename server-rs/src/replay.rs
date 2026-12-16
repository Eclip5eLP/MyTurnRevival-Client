//! Battle persistence by replay (see replay.ts). Acts are plain JSON objects: {op, t, uid?, target?, discard?, uids?, skills?, rng?}.
use crate::battle_engine::*;
use crate::jx::{Jx, JxMut, JxNum, JxArr, int, text, fmt_f64, jn, js_order};
use crate::jx::{num as jnum, truthy as jtruthy};
use serde_json::{json, Value};
use std::collections::HashMap;

/// What the mulligan phase needs to apply a finishInit: each team's offered opening hand (team arena index -> cards).
#[derive(Default)]
pub struct InitState { pub inits: HashMap<usize, Vec<usize>> }

fn strs(v: &Value) -> Vec<String> { v.arr().iter().map(text).collect() }

/// Apply one action to the engine. Live play and replay both go through here, so they cannot drift apart.
/// Returns useCard's error code (0 = ok).
pub fn apply_act(e: &mut Engine, st: &InitState, a: &Value) -> i64 {
    let team = |e: &Engine, i: i64| e.teams.get(i as usize).copied().unwrap_or(0);
    let t = team(e, a.gi("t"));
    let r: Result<i64, crate::script::ScriptErr> = (|| {
        match a.gs("op") {
            "finishInit" => { if let Some(init) = st.inits.get(&t) { e.finish_init(t, &init.clone(), &strs(a.g("discard"))); } Ok(0) }
            "startFight" => { e.emit_init_swaps(); e.give_coin()?; let first = e.teams[0]; e.start_turn(first)?; Ok(0) }
            "useCard" => e.use_card(t, a.gs("uid"), a.gs("target")),
            "endTurn" => { e.end_turn(t)?; Ok(0) }
            "choose" => { e.choose(t, &strs(a.g("uids"))); if let Some(x) = e.deferred_abort.take() { return Err(x); } Ok(0) }
            "bossHand" => { let skills: Vec<i64> = a.ga("skills").iter().map(|x| jnum(x) as i64).collect(); e.boss_hand(t, &skills)?; Ok(0) }
            "surrender" => { e.over = Some(e.other(t)); Ok(0) }
            _ => Ok(0),
        }
    })();
    match r { Ok(c) => c, Err(err) => { crate::wwarn!("battle {}: act {} failed: {}", e.battle_id, a.gs("op"), err.msg); 0 } }
}

/// A compact digest of the battle state (tests: live vs replayed).
pub fn digest(e: &Engine) -> String {
    let teams: Vec<Value> = e.teams.iter().map(|t| {
        let tm = &e.teams_a[*t];
        json!({
            "mana": jn(tm.mana_now), "lib": tm.cards_lib.iter().map(|c| e.cards[*c].uid.clone()).collect::<Vec<_>>(), "hand": tm.cards_now.iter().map(|c| e.cards[*c].uid.clone()).collect::<Vec<_>>(),
            "cells": tm.cells.iter().map(|c| { let c = &e.cells[*c]; json!([jn(c.hp_now), jn(c.anger), c.states.iter().map(|s| format!("{}x{}", e.states[*s].cfg_id, fmt_f64(e.states[*s].now_stack))).collect::<Vec<_>>()]) }).collect::<Vec<_>>(),
        })
    }).collect();
    json!({ "round": e.round_idx, "turn": e.teams_a[e.turn_team].teamid, "over": e.over.map(|o| e.teams_a[o].teamid.clone()), "rng": e.rng_state, "teams": teams }).to_string()
}
