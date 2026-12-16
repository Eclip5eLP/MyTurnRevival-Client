//! Port of server/tools/test_modifiers.ts. Modifiers in one place (docs/MODIFIER_AUDIT.md): the scripts that multiplied
//! getStateSum(..., LE5_n) & co. themselves call the engine's judge* helpers, and stored hits / heals / energy land through
//! delayDamage / delayHeal / delayAnger.
//! - Delayed damage gets the card's own bonuses: Crusader Emblem +50% on Meteor Shower, credited to the caster.
//! - Direct hits and heals that did half the maths themselves count a hero's card-kind bonus once (it was counted twice).
//! - Delayed energy gets the energy rate once; delayed heals get Curse at landing and count for the healer.
#![cfg(test)]
use crate::battle::new_card;
use crate::battle_engine::*;
use crate::script::Obj;
use crate::tests_common::*;
use std::rc::Rc;

fn setup(id: &str, hero: i64) -> Engine {
    let mut e = duel(id, &[hero, 110001, 110002, 110003], &[110006, 110008, 110014, 110024], 1, true, EngineOpts::default());
    set_hp(&mut e, 300.0);
    e.start().unwrap();
    e.start_turn(0).unwrap();
    e.teams_a[0].mana_now = 10.0;
    e
}
/// A bare carrier of modifier values (no config): the engine only sums them.
fn bonus(e: &mut Engine, c: usize, key: &str, value: f64) {
    let si = e.states.len();
    let uid = format!("t{key}{c}");
    let installer = e.cells[c].cellid.clone();
    e.states.push(BState { uid, cfg_id: 999900, cfg: Rc::new(serde_json::Value::Null), owner: Obj::Cell(c), installer: installer.clone(), now_stack: 1.0, now_duration: 0.0,
        temps: Default::default(), seq: vec![entry(key, value, false)], disable: 0.0, origin_stages: vec![0], origin_by: installer });
    e.cells[c].states.push(si);
}
fn play(e: &mut Engine, skill: i64, target: &str, emblem: bool) {
    let owner = cell_of(e, 0, 0);
    let card = new_card(e, &format!("t{skill}"), skill, 0, Some(owner));
    e.teams_a[0].cards_now.push(card);
    if emblem { e.add_state(Obj::Card(card), 46, 1.0, vec![]).unwrap(); }
    e.use_card(0, &format!("t{skill}"), target).unwrap();
}
fn team_hp(e: &Engine, t: usize) -> f64 { e.teams_a[t].cells.iter().map(|c| e.cells[*c].hp_now).sum() }
fn cid(e: &Engine, t: usize, pos: usize) -> String { e.cells[cell_of(e, t, pos)].cellid.clone() }

// Meteor Shower (Astral Evoker 110039): Delay, damage to all enemies at the end of their turn
#[test]
fn meteor_shower_gets_the_cards_bonuses_and_credits_the_caster() {
    let meteor = |emblem: bool| {
        let mut e = setup(&format!("ms{emblem}"), 110039);
        let hp0 = team_hp(&e, 1);
        let target = cid(&e, 1, 0);
        play(&mut e, 103940, &target, emblem);
        let b0 = cell_of(&e, 1, 0);
        let stored = state_of(&e, b0, 103941).and_then(|s| e.states[s].seq.first().map(|x| x.value)).unwrap_or(0.0);
        e.end_turn(0).unwrap();
        e.start_turn(1).unwrap();
        e.end_turn(1).unwrap();
        let a0 = cell_of(&e, 0, 0);
        (stored, hp0 - team_hp(&e, 1), e.cells[a0].stats.dam)
    };
    let (m0, m1) = (meteor(false), meteor(true));
    assert!(m0.0 > 0.0 && m1.0 == (m0.0 * 1.5 - 1e-9).ceil(), "stores {}, with Crusader Emblem {} (+50%)", m0.0, m1.0);
    assert!(m1.1 == 4.0 * m1.0 && m1.2 == m1.1, "dealt {} at turn end, {} counted for the Evoker", m1.1, m1.2);
}

// Lightning Storm (Thunder God 110020): its script did stages A and C, then damageCal(..., BCDEFG) applied C again
#[test]
fn lightning_storm_counts_skill_damage_once() {
    let storm = |b: f64| {
        let mut e = setup(&format!("ls{b}"), 110020);
        if b != 0.0 { let a = cell_of(&e, 0, 0); bonus(&mut e, a, "LE5_2", b); }
        let hp0 = team_hp(&e, 1);
        let target = cid(&e, 1, 0);
        play(&mut e, 102040, &target, false);
        hp0 - team_hp(&e, 1)
    };
    let (s0, s1) = (storm(0.0), storm(1.0));
    assert!(s0 > 0.0 && s1 == 2.0 * s0, "{s0}, with +100% Skill damage {s1} (x2, was x4)");
}

// Life Siphon (110045): heal from damage dealt; its script did LE9 / LE11, then healCal applied them again
#[test]
fn life_siphon_counts_healing_modifiers_once() {
    let siphon = |key: &str, v: f64| {
        let mut e = setup(&format!("si{key}{v}"), 110045);
        for c in e.teams_a[0].cells.clone() { e.cells[c].hp_now = 50.0; }
        if !key.is_empty() { let a = cell_of(&e, 0, 0); bonus(&mut e, a, key, v); }
        let target = cid(&e, 1, 0);
        play(&mut e, 104550, &target, false);
        e.teams_a[0].cells.iter().map(|c| e.cells[*c].hp_now - 50.0).sum::<f64>()
    };
    let (h0, h1, h2) = (siphon("", 0.0), siphon("LE9_2", 1.0), siphon("LE11_0", -0.5));
    assert!(h0 > 0.0 && h1 == 2.0 * h0, "heals {h0}, with +100% Skill healing {h1} (x2, was x4)");
    assert_eq!(h2, (h0 / 2.0 + 1e-9).floor(), "on a Cursed hero (-50% healing received) heals {h2} (half, was a quarter)");
}

// Delayed heal (state 101031, Restorative Spell & co.): lands at the bearer's turn start, Curse halves it, the healer gets it
#[test]
fn delayed_heal_lands_with_curse_and_counts_for_the_healer() {
    let delayed = |curse: bool| {
        let mut e = setup(&format!("dh{curse}"), 110001);
        let (healer, c) = (cell_of(&e, 0, 0), cell_of(&e, 0, 1));
        e.cells[c].hp_now = 100.0;
        let cell = e.cells[c].cellid.clone();
        play(&mut e, 101030, &cell, false);
        e.end_turn(0).unwrap();
        e.start_turn(1).unwrap();
        if curse { e.add_state(Obj::Cell(c), 104651, 1.0, vec![]).unwrap(); } // Cursed during the enemy's turn, when the heal lands (at its end)
        e.end_turn(1).unwrap();
        e.start_turn(0).unwrap();
        (e.cells[c].hp_now - 100.0, e.cells[healer].stats.heal, e.cells[c].stats.heal)
    };
    let (d0, d1) = (delayed(false), delayed(true));
    assert!(d0.0 > 0.0 && d1.0 == (d0.0 / 2.0 + 1e-9).floor(), "heals {} next turn, {} with Curse (half)", d0.0, d1.0);
    assert!(d0.1 == d0.0 && d0.2 == 0.0, "counts for the healer ({}), not the healed hero ({})", d0.1, d0.2);
}

// Delayed energy (state 53, Mind Palace 102321): the energy rate (LE15) applies once
#[test]
fn delayed_energy_gets_the_rate_once() {
    let energy = |rate: f64, stored: bool| {
        let mut e = setup(&format!("de{rate}{stored}"), 110001);
        let c = cell_of(&e, 0, 0);
        if rate != 0.0 { bonus(&mut e, c, "LE15", rate); }
        if stored { e.add_state(Obj::Cell(c), 53, 1.0, vec![entry("LEX", 20.0 * (1.0 + rate), false)]).unwrap(); } // as the storing scripts: x (1 + LE15)
        e.cells[c].anger = 0.0;
        e.end_turn(0).unwrap();
        e.start_turn(1).unwrap();
        e.end_turn(1).unwrap();
        e.start_turn(0).unwrap();
        e.cells[c].anger
    };
    let (en0, en1) = (energy(0.0, true) - energy(0.0, false), energy(1.0, true) - energy(1.0, false));
    assert!(en0 == 20.0 && en1 == 40.0, "delayed energy 20 lands as {en0}, with +100% energy rate {en1} (once, was x4)");
}
