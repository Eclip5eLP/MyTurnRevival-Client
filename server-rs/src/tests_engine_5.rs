//! Ports of server/tools/test_frost_rules.ts, test_gear_release.ts, test_hand_rules.ts, test_heal_credit.ts.
use crate::battle::new_card;
use crate::battle_engine::*;
use crate::cfg::row;
use crate::jx::*;
use crate::script::{Obj, V};
use crate::tests_common::*;

fn ent(k: &str, v: f64) -> Vec<StateEntry> { vec![StateEntry { key: k.into(), value: v, per_stack: false }] }
fn set_cell_hp(e: &mut Engine, c: usize, hp: f64) { e.cells[c].hp_base = hp; e.cells[c].hp_now = hp; }
fn effect_of(skill: i64) -> i64 { row("Cfg_SkillDefine_Json", skill).gi("inst_effect") }
/// Plays a card's instant effect from `cell` at `target` (what the TS tests do with withCtx + runEffect).
fn run_card(e: &mut Engine, uid: &str, skill: i64, cell: usize, target: usize) {
    let t = e.cells[cell].team;
    let card = new_card(e, uid, skill, t, Some(cell));
    e.with_ctx(ctx(t, Some(cell), Some(card), Some(target)), |e| { e.run_effect(effect_of(skill), |_| {}, &[("target", vcell(target))]).unwrap(); });
}

// Frost rules (keyword 150007 / states 11, 68): (1) a second Ice Scroll on a frozen target deals double; (2) Frostbite +1 each time
// Frost is newly applied, at 3 stacks it is removed and the target discards its Attack cards; (3) Frostmage's talent doubles on Frost.
#[test]
fn frost_doubles_and_frostbite_discards() {
    let mut e = duel("fr", &[110004], &[110001], 1, true, EngineOpts::default());
    let (mage, foe) = (cell_of(&e, 0, 0), cell_of(&e, 1, 0));
    set_cell_hp(&mut e, foe, 1000.0);
    e.start().unwrap();
    let mut n = 0;
    let mut ice = |e: &mut Engine| {
        let before = e.cells[foe].hp_now;
        n += 1;
        let card = new_card(e, &format!("ice{n}"), 100430, 0, Some(mage));
        e.with_ctx(ctx(0, Some(mage), Some(card), Some(foe)), |e| { e.run_effect(100430, |_| {}, &[("target", vcell(foe))]).unwrap(); });
        before - e.cells[foe].hp_now
    };
    let (d1, d2, d3) = (ice(&mut e), ice(&mut e), ice(&mut e));
    assert!(d2 == 2.0 * d1 && d3 == 2.0 * d1, "Ice Scroll damage: fresh {d1}, on Frost {d2}, again {d3}");
    // the doubling keeps LE113 in the Frost state: the client draws the ice on the attack cards from it
    let frost = state_of(&e, foe, 11).expect("Frost");
    assert!(e.states[frost].seq.iter().any(|q| q.key == "LE113"), "Frost still carries LE113 after the doubled hit");
    // Frostbite: give the foe attack cards, apply Frost three times (Frost wears off in between)
    let hand: Vec<usize> = [("atk1", 100110), ("atk2", 100110), ("sk", 100120)].iter().map(|(u, s)| new_card(&mut e, u, *s, 1, Some(foe))).collect();
    e.teams_a[1].cards_now = hand;
    let stacks = |e: &Engine| state_of(e, foe, 68).map(|s| e.states[s].now_stack).unwrap_or(0.0);
    let rm = |e: &mut Engine, id: i64| { let keep: Vec<usize> = e.cells[foe].states.iter().copied().filter(|s| e.states[*s].cfg.gi("state_id") != id).collect(); e.set_states(Obj::Cell(foe), keep); };
    rm(&mut e, 68); // start from no Frostbite
    for _ in 0..3 {
        rm(&mut e, 11);
        e.with_ctx(ctx(0, Some(mage), None, Some(foe)), |e| { e.run_effect(5047, |c| { c.atk_cell = Some(foe); c.atk_team = 1; }, &[("target", vcell(foe))]).unwrap(); }); // as useEffect(5047, foe)
    }
    let left: Vec<i64> = e.teams_a[1].cards_now.iter().map(|c| e.cards[*c].skill_id).collect();
    assert!(!left.contains(&100110) && left.contains(&100120) && stacks(&e) == 0.0, "after 3 Frosts: Frostbite {}, foe hand {left:?}", stacks(&e));
}

#[test]
fn frostmage_talent_doubles_on_frost() {
    let mut e = duel("fr2", &[110016], &[110001], 1, true, EngineOpts::default());
    let (icey, dummy) = (cell_of(&e, 0, 0), cell_of(&e, 1, 0));
    e.cells[icey].talent = 110016001;
    set_cell_hp(&mut e, dummy, 1000.0);
    e.start().unwrap();
    let mut k = 0;
    let mut play = |e: &mut Engine, id: i64| {
        let before = e.cells[dummy].hp_now;
        k += 1;
        run_card(e, &format!("c{k}"), id, icey, dummy);
        before - e.cells[dummy].hp_now
    };
    assert!(row("Cfg_HeroTalent_Json", 110016001).gs("skill").contains("101611"));
    let hits: Vec<f64> = [101611, 101640, 101611, 101611, 101640, 101640, 101611].iter().map(|id| play(&mut e, *id)).collect();
    let keep: Vec<usize> = e.cells[dummy].states.iter().copied().filter(|s| e.states[*s].cfg.gi("state_id") != 11).collect();
    e.set_states(Obj::Cell(dummy), keep);
    let after = play(&mut e, 101611);
    let (n, bolt) = (hits[0], hits[1]);
    assert_eq!(hits, vec![n, bolt, 2.0 * n, 2.0 * n, 2.0 * bolt, 2.0 * bolt, 2.0 * n], "talent: hits {hits:?}");
    assert_eq!(after, n, "Frost gone");
}

// The gear released 2026-12-09, one check per piece (Maiming Mace, Barbwire, Goddess Tear, Blizzard Heart).
struct Gr { e: Engine, wearer: usize, mate: usize, foe: usize, foe2: usize }
fn gr_setup(gear_a: &[i64], gear_a2: &[i64]) -> Gr {
    let mut e = duel("gr", &[110003, 110010], &[110006, 110004], 1, true, EngineOpts::default());
    set_hp(&mut e, 200.0);
    e.start().unwrap();
    let (wearer, mate, foe, foe2) = (cell_of(&e, 0, 0), cell_of(&e, 0, 1), cell_of(&e, 1, 0), cell_of(&e, 1, 1));
    let mut n = 0;
    // gear is a card: playing it installs its state on the wearer
    for (cell, list) in [(wearer, gear_a), (mate, gear_a2)] {
        for g in list { n += 1; run_card(&mut e, &format!("g{n}"), *g, cell, cell); }
    }
    Gr { e, wearer, mate, foe, foe2 }
}
fn active(e: &Engine, c: usize, id: i64) -> Vec<usize> { e.cells[c].states.iter().copied().filter(|s| e.states[*s].cfg.gi("state_id") == id && e.states[*s].disable == 0.0).collect() }
impl Gr { fn attack(&mut self, target: usize) { let w = self.wearer; run_card(&mut self.e, "atk", 100310, w, target); } }

#[test]
fn maiming_mace_curses() {
    let mut s = gr_setup(&[109981], &[]);
    let foe = s.foe; s.attack(foe);
    assert!(active(&s.e, s.foe, 104651).len() == 1 && active(&s.e, s.foe2, 104651).is_empty(), "the hit enemy is Cursed");
    let mut p = gr_setup(&[], &[]);
    let foe = p.foe; p.attack(foe);
    assert!(active(&p.e, p.foe, 104651).is_empty(), "no gear: no Curse");
}

#[test]
fn barbwire_locks_down_the_hit_enemy() {
    let mut s = gr_setup(&[109986], &[]);
    let foe = s.foe; s.attack(foe);
    let lock = active(&s.e, s.foe, 103241).first().copied();
    let value = lock.map(|l| s.e.states[l].seq.iter().find(|q| q.key == "LEX").map(|q| q.value).unwrap_or_else(|| s.e.states[l].seq[0].value)).unwrap_or(0.0);
    let std = row("Cfg_EquipLvUp_Json", 109986 * 100 + 1).gf("equipStdAtk");
    assert!(lock.is_some() && active(&s.e, s.foe2, 103241).is_empty() && value == (0.6 * std).ceil(), "Lockdown value {value} (0.6 x {std})");
    // the foe's team plays one of the foe's cards: Lockdown fires (trigAfterSkillType, by = the card's owner)
    let before = s.e.cells[s.foe].hp_now;
    s.e.fire("trigAfterSkillType", &[Obj::Team(1)], FireOpts { deep: true, skill_type: Some(vec![2.0]), by: Some(Some(s.foe)) }).unwrap();
    assert_eq!(before - s.e.cells[s.foe].hp_now, value, "the foe takes the value when it plays a card");
    let before2 = s.e.cells[s.foe2].hp_now;
    s.e.fire("trigAfterSkillType", &[Obj::Team(1)], FireOpts { deep: true, skill_type: Some(vec![2.0]), by: Some(Some(s.foe2)) }).unwrap();
    assert_eq!(s.e.cells[s.foe2].hp_now, before2, "a card of the other enemy hurts nobody");
}

#[test]
fn goddess_tear_cleanses_the_wearer() {
    let mut s = gr_setup(&[109999], &[]);
    s.e.add_state(Obj::Cell(s.wearer), 15, 1.0, ent("LEX", 3.0)).unwrap(); // Burn (permanent)
    s.e.add_state(Obj::Cell(s.mate), 15, 1.0, ent("LEX", 3.0)).unwrap();
    s.e.end_turn(0).unwrap(); // B's turn
    s.e.end_turn(1).unwrap(); // A's turn starts: the wearer is cleansed
    assert!(active(&s.e, s.wearer, 15).is_empty() && !active(&s.e, s.mate, 15).is_empty(), "the wearer's Burn is removed, the teammate's is not");
}

#[test]
fn blizzard_heart_one_frost_counter_each() {
    let mut s = gr_setup(&[109989], &[109989]);
    s.e.end_turn(0).unwrap();
    let (c1, c2) = (active(&s.e, s.wearer, 58), active(&s.e, s.mate, 58));
    assert!(c1.len() == 1 && c2.len() == 1, "Frost Counter on each wearer once ({}, {})", c1.len(), c2.len());
    assert!(c1.iter().all(|c| s.e.states[*c].now_stack <= 1.0) && c2.iter().all(|c| s.e.states[*c].now_stack <= 1.0), "one stack each, not one per wearer");
}

// Hand and deck rules: (1) a turn's draw fills the hand up to the limit and stops; (2) Lunar Essence (gear 109938) raises the limit to
// 12 while its hero wears it; (3) gear a hero has equipped does not come back when the library is rebuilt.
const LUNAR: i64 = 109938;
fn hand_setup(gear: &[i64]) -> Engine {
    let mut e = duel("hand", &[110001, 110003, 110004, 110002], &[110001, 110003, 110004, 110002], 3, false, EngineOpts::default());
    e.cells[0].init_items = gear.to_vec();
    e.start().unwrap();
    e.take_events();
    e
}
fn burned_in(evs: &[Ev]) -> usize { evs.iter().filter(|v| v.ty == "CardGroupEvent").map(|v| v.body.ga("cards").iter().filter(|c| c.gi("ty") == 9).count()).sum() }

#[test]
fn a_turns_draw_fills_up_to_the_limit() {
    for (have, want) in [(8usize, 10usize), (10, 10), (3, 8), (0, 5)] {
        let mut e = hand_setup(&[]);
        let hand: Vec<usize> = e.teams_a[0].cards_lib.drain(0..have).collect();
        e.teams_a[0].cards_now = hand;
        e.start_turn(0).unwrap();
        let evs = e.take_events();
        assert!(e.teams_a[0].cards_now.len() == want && burned_in(&evs) == 0, "hand {have} -> {} (want {want}), burned {}", e.teams_a[0].cards_now.len(), burned_in(&evs));
    }
}

#[test]
fn lunar_essence_raises_the_hand_limit() {
    let mut e = hand_setup(&[LUNAR]);
    let base = e.hand_limit(0);
    let hero = cell_of(&e, 0, 0);
    let card = new_card(&mut e, "lunar", LUNAR, 0, Some(hero));
    e.teams_a[0].cards_now = vec![card];
    e.teams_a[0].mana_now = 10.0;
    let cid = e.cells[hero].cellid.clone();
    let r = e.use_card(0, "lunar", &cid).unwrap();
    assert!(r == 0 && e.hand_limit(0) == base + 2.0, "Lunar Essence played (result {r}), limit {base} -> {}", e.hand_limit(0));
    let nine: Vec<usize> = e.teams_a[0].cards_lib.drain(0..9).collect();
    e.teams_a[0].cards_now = nine;
    e.end_turn(0).unwrap();
    e.end_turn(1).unwrap();
    assert_eq!(e.teams_a[0].cards_now.len(), 12, "with Lunar Essence a turn fills to 12");
    // (3) the equipped gear is not rebuilt into the library
    assert!(e.cells[hero].used_items.contains(&LUNAR), "usedItems on its hero");
    e.teams_a[0].cards_lib = vec![];
    e.teams_a[0].cards_now = vec![];
    e.draw(0, 1.0).unwrap(); // empty library -> createCardsLib
    let all: Vec<i64> = e.teams_a[0].cards_lib.iter().chain(e.teams_a[0].cards_now.iter()).map(|c| e.cards[*c].skill_id).collect();
    assert!(!all.contains(&LUNAR), "rebuilt library has no Lunar Essence ({} cards)", all.len());
}

#[test]
fn unplayed_gear_is_in_the_starting_library() {
    let e = hand_setup(&[LUNAR]);
    assert!(e.teams_a[0].cards_lib.iter().any(|c| e.cards[*c].skill_id == LUNAR));
}

// gear drawn as the old library's last card is in the hand when the library is rebuilt mid-draw (live battle: two Holy Codex)
#[test]
fn gear_drawn_while_the_library_is_rebuilt() {
    let mut e = hand_setup(&[LUNAR]);
    let card = e.teams_a[0].cards_lib.iter().copied().find(|c| e.cards[*c].skill_id == LUNAR).unwrap();
    e.teams_a[0].cards_lib = vec![card];
    e.teams_a[0].cards_now = vec![];
    e.draw(0, 3.0).unwrap();
    let in_hand = e.teams_a[0].cards_now.iter().filter(|c| e.cards[**c].skill_id == LUNAR).count();
    let in_lib = e.teams_a[0].cards_lib.iter().filter(|c| e.cards[**c].skill_id == LUNAR).count();
    assert!(in_hand == 1 && in_lib == 0 && e.teams_a[0].cards_now.len() == 3, "Lunar Essence in hand {in_hand}, new library {in_lib}, hand {}", e.teams_a[0].cards_now.len());
}

// Result-screen stats: Guiding Light (Archbishop 104430 -> state 104431 on an enemy) heals the Archbishop's most injured ally whenever
// the marked enemy is hit; that healing counts for the Archbishop, not for the marked enemy. A hero's own heal still counts for itself.
#[test]
fn guiding_light_heal_is_credited_to_the_archbishop() {
    let mut e = duel("heal", &[110001, 110002, 110003, 110004], &[110044, 110006, 110008, 110014], 3, true, EngineOpts::default());
    e.teams_a[1].is_npc = false;
    set_hp(&mut e, 200.0);
    e.start().unwrap();
    e.start_turn(1).unwrap();
    e.teams_a[1].mana_now = 10.0;
    let (arch, marked, ally, own) = (cell_of(&e, 1, 0), cell_of(&e, 0, 0), cell_of(&e, 1, 1), cell_of(&e, 1, 2));
    e.cells[ally].hp_now = 100.0; // an injured ally to heal
    let mut n = 0;
    let mut play = |e: &mut Engine, id: i64, owner: usize, target: usize| {
        n += 1;
        let t = e.cells[owner].team;
        let c = new_card(e, &format!("skill_{id}_{n}"), id, t, Some(owner));
        e.teams_a[t].cards_now.push(c);
        e.teams_a[t].mana_now = 10.0;
        let (uid, cid) = (e.cards[c].uid.clone(), e.cells[target].cellid.clone());
        let r = e.use_card(t, &uid, &cid).unwrap();
        assert_eq!(r, 0, "card {id} refused: {r}");
    };
    play(&mut e, 104430, arch, marked); // Guiding Light on the enemy
    let before = e.cells[ally].hp_now;
    play(&mut e, 100610, ally, marked); // an ally's Attack hits the marked enemy
    assert!(e.cells[ally].hp_now > before, "the Archbishop's ally was healed");
    assert!(e.cells[arch].stats.heal == e.cells[ally].hp_now - before && e.cells[marked].stats.heal == 0.0, "healing counts for the Archbishop ({}), not the marked enemy ({})", e.cells[arch].stats.heal, e.cells[marked].stats.heal);
    e.cells[own].hp_now = 150.0;
    let h0 = e.cells[arch].stats.heal;
    play(&mut e, 104420, arch, own); // Holy Grail: the Archbishop's own heal
    assert!(e.cells[arch].stats.heal > h0, "own heal still counts for the healer");
}
