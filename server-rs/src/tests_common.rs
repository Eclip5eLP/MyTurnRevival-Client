//! Helpers shared by the engine test ports (server/tools/test_*.ts built their teams by hand the same way).
#![cfg(test)]
use crate::battle::{make_cell, new_card};
use crate::battle_engine::*;
use crate::cfg::{global_str, row};
use crate::jx::*;
use crate::script::{Obj, V};
use serde_json::Value;

/// Cfg_HeroLvUp row of a hero at level 1.
pub fn lv1(hero: i64) -> Value { row("Cfg_HeroLvUp_Json", hero * 100 + 1) }

/// Team `idx` (0 / 1) with the given heroes at level 1: `new BTeam(id, npc, id)` + one `BCell` each, anger 0 / max 100 like the TS tests.
pub fn team(e: &mut Engine, idx: usize, id: &str, npc: bool, heroes: &[i64]) {
    e.teams_a[idx] = BTeam::new(id, npc, id, 0);
    let mana = { let m = crate::jx::num(&Value::from(global_str("initMana"))); if m.is_nan() || m == 0.0 { 3.0 } else { m } };
    e.teams_a[idx].mana_base = mana;
    e.teams_a[idx].mana_now = mana;
    for (i, h) in heroes.iter().enumerate() {
        let c = make_cell(e, idx, i as i64 + 1, *h, 1, &format!("{id}_{h}"), 0, 0);
        e.cells[c].anger = 0.0;
        e.cells[c].anger_max = 100.0;
    }
}

/// Two teams "A" / "B" (both NPC unless `human_a`), engine seeded, not started.
pub fn duel(name: &str, a: &[i64], b: &[i64], seed: i64, human_a: bool, opts: EngineOpts) -> Engine {
    let mut e = Engine::new(name, EngineOpts { seed: Some(seed), ..opts });
    team(&mut e, 0, "A", !human_a, a);
    team(&mut e, 1, "B", true, b);
    e
}

pub fn cell_of(e: &Engine, team: usize, pos: usize) -> usize { e.teams_a[team].cells[pos] }

/// A hand card made from a skill, owned by `owner`.
pub fn give(e: &mut Engine, team: usize, owner: usize, skill: i64, uid: &str) -> usize {
    let c = new_card(e, uid, skill, team, Some(owner));
    e.teams_a[team].cards_now.push(c);
    c
}

pub fn has_state(e: &Engine, cell: usize, cfg_id: i64) -> bool { e.cells[cell].states.iter().any(|s| e.states[*s].cfg_id == cfg_id) }
pub fn state_of(e: &Engine, cell: usize, cfg_id: i64) -> Option<usize> { e.cells[cell].states.iter().copied().find(|s| e.states[*s].cfg_id == cfg_id) }
pub fn state_seq_sum(e: &Engine, cell: usize, cfg_id: i64) -> f64 {
    e.cells[cell].states.iter().map(|s| &e.states[*s]).filter(|s| s.cfg_id == cfg_id).flat_map(|s| s.seq.iter()).map(|x| x.value).sum()
}

/// `e.withCtx({ atkTeam, atkCell, nowSkill, skillTarget, nowState: null, effRow: 0 }, ...)`.
pub fn ctx(atk_team: usize, atk_cell: Option<usize>, now_skill: Option<usize>, target: Option<usize>) -> Ctx {
    Ctx { atk_team, atk_cell, now_skill, now_state: None, skill_target: target, eff_row: 0 }
}
pub fn vcell(c: usize) -> V { V::Obj(Obj::Cell(c)) }

/// `mk` of the tests that fix every hero at `hp` HP (the rest of the BCell the same).
pub fn set_hp(e: &mut Engine, hp: f64) { for c in e.cells.iter_mut() { c.hp_base = hp; c.hp_now = hp; } }
/// Sum of the first matching entry's value for a state key, 0 when absent (`burn` / `shield` helpers of the TS tests).
pub fn first_entry(e: &Engine, cell: usize, cfg_id: i64, key: &str) -> f64 {
    e.cells[cell].states.iter().map(|s| &e.states[*s]).filter(|s| s.cfg_id == cfg_id).map(|s| s.seq.iter().find(|x| x.key == key).map(|x| x.value).unwrap_or(0.0)).next().unwrap_or(0.0)
}
