//! Ports of server/tools/test_heal_stages.ts, test_hit_energy.ts, test_phantom_cost.ts, test_priest_ex.ts, test_reflux_glove.ts.
use crate::battle::new_card;
use crate::battle_engine::*;
use crate::cfg::{row, table};
use crate::jx::*;
use crate::script::Obj;
use crate::tests_common::*;

fn ent(k: &str, v: f64) -> Vec<StateEntry> { vec![StateEntry { key: k.into(), value: v, per_stack: false }] }
fn block_of(e: &Engine, c: usize) -> f64 { e.cells[c].states.iter().map(|s| &e.states[*s]).filter(|s| s.cfg_id == 8).map(|s| s.now_stack).sum() }
/// Gives `cell` a card from `skill`, makes it the whole hand, full mana, plays it at `target`.
fn play_hand(e: &mut Engine, t: usize, cell: usize, skill: i64, target: usize) -> i64 {
    let c = e.create_card(&vcell(cell), skill);
    e.teams_a[t].cards_now = vec![c];
    e.teams_a[t].mana_now = 10.0;
    let (uid, cid) = (e.cards[c].uid.clone(), e.cells[target].cellid.clone());
    e.use_card(t, &uid, &cid).unwrap()
}

// Heal modifiers by stage: Rune Pupil (109915, "Skill card damage, healing and Shield +50%") installs LE9_2 / LE9_4 / LE9_7. A card's
// own heal counts only the general stage and the card's types, so the Nurse's EX (type 3) delayed heal keeps its value (live report
// 2026-12-01: 15 became 51 = 15 x 1.5^3) and a skill card heals +50% (not x3.375).
fn nurse_run(pupil: bool) -> (f64, f64) {
    let mut e = duel("heal", &[110028, 110001, 110003, 110004], &[110006, 110002, 110004, 110011], 3, true, EngineOpts::default());
    e.start().unwrap();
    e.start_turn(0).unwrap();
    let nurse = cell_of(&e, 0, 0);
    let ally = cell_of(&e, 0, 1);
    for gid in if pupil { vec![109996, 109915] } else { vec![109996] } { play_hand(&mut e, 0, nurse, gid, nurse); } // Dryad Seed [+ Rune Pupil]
    for c in e.teams_a[0].cells.clone() { e.cells[c].hp_now = 10.0; }
    let ex = e.create_card(&vcell(nurse), 102820);
    e.teams_a[0].bigskills = vec![ex];
    e.cells[nurse].anger = e.cells[nurse].anger_max;
    e.teams_a[0].mana_now = 10.0;
    let (uid, cid) = (e.cards[ex].uid.clone(), e.cells[ally].cellid.clone());
    assert_eq!(e.use_card(0, &uid, &cid).unwrap(), 0, "EX refused");
    let ex_heal = e.teams_a[0].cells.iter().map(|c| state_seq_sum(&e, *c, 101031)).fold(0.0, f64::max);
    let before = e.cells[ally].hp_now;
    assert_eq!(play_hand(&mut e, 0, nurse, 102860, ally), 0, "skill refused"); // Ether Flask (type 4): heal an ally
    (ex_heal, e.cells[ally].hp_now - before)
}
#[test]
fn rune_pupil_boosts_skill_cards_but_not_ex() {
    let (plain, with) = (nurse_run(false), nurse_run(true));
    assert!(plain.0 > 0.0 && with.0 == plain.0, "Dryad Seed delayed heal: {} without, {} with Rune Pupil", plain.0, with.0);
    assert!(plain.1 > 0.0 && with.1 == (plain.1 * 1.5).ceil(), "skill card heal: {} -> {}", plain.1, with.1);
}

// Python Scale (109917, "On death, give other allies N Block"): a hero wearing it falls -> the others get Block (state 8).
#[test]
fn python_scale_blocks_the_others() {
    let mut e = duel("scale", &[110001, 110002, 110003, 110004], &[110006, 110002, 110004, 110011], 3, true, EngineOpts::default());
    e.start().unwrap();
    e.start_turn(0).unwrap();
    let w = cell_of(&e, 0, 0);
    play_hand(&mut e, 0, w, 109917, w);
    let others: Vec<usize> = e.teams_a[0].cells[1..].to_vec();
    let before: Vec<f64> = others.iter().map(|c| block_of(&e, *c)).collect();
    e.end_turn(0).unwrap(); e.start_turn(1).unwrap();
    e.with_ctx(ctx(1, None, None, None), |e| { e.damage(0.0, w, 10000.0, "AF", "all").unwrap(); });
    let after: Vec<f64> = others.iter().map(|c| block_of(&e, *c)).collect();
    assert!(e.cells[w].hp_now <= 0.0 && after.iter().zip(&before).all(|(a, b)| a > b), "wearer fell ({} HP), allies' Block {before:?} -> {after:?}", e.cells[w].hp_now);
}
// with one ally left (live report 2026-12-02): the dying hero still counts in liveAtkCells() while its getDeadlyHurt triggers run
#[test]
fn python_scale_with_one_ally_left() {
    let mut e = duel("scale2", &[110001, 110002, 110003, 110004], &[110006, 110002, 110004, 110011], 3, true, EngineOpts::default());
    e.start().unwrap();
    e.start_turn(0).unwrap();
    let w = cell_of(&e, 0, 0);
    play_hand(&mut e, 0, w, 109917, w);
    e.end_turn(0).unwrap(); e.start_turn(1).unwrap();
    for i in [1, 2] { let c = cell_of(&e, 0, i); e.with_ctx(ctx(1, None, None, None), |e| { e.damage(0.0, c, 10000.0, "AF", "all").unwrap(); }); }
    let last = cell_of(&e, 0, 3);
    let before = block_of(&e, last);
    e.with_ctx(ctx(1, None, None, None), |e| { e.damage(0.0, w, 10000.0, "AF", "all").unwrap(); });
    assert!(e.cells[w].hp_now <= 0.0 && block_of(&e, last) > before, "wearer {} HP, last ally's Block {before} -> {}", e.cells[w].hp_now, block_of(&e, last));
}

// Energy for taking damage: 1 per 2% of max HP of the hit, fractions carried between hits. A hit on a Shield gives it too.
#[test]
fn hit_energy_per_two_percent() {
    let mut e = duel("he", &[110001], &[110003], 1, true, EngineOpts::default());
    set_hp(&mut e, 200.0);
    for c in e.cells.iter_mut() { c.atk_base = 10.0; }
    e.start().unwrap();
    let (me, foe) = (cell_of(&e, 0, 0), cell_of(&e, 1, 0));
    let max = e.hp_max(me);
    let hit = |e: &mut Engine, v: f64| { e.with_ctx(ctx(1, Some(foe), None, Some(me)), |e| { e.damage(0.0, me, v, "", "").unwrap(); }); };
    e.cells[me].anger = 0.0;
    hit(&mut e, (max * 0.1).round()); // 10% -> 5
    let a1 = e.cells[me].anger;
    hit(&mut e, (max * 0.03).round()); hit(&mut e, (max * 0.01).round()); // 3% + 1% -> 2
    let a2 = e.cells[me].anger;
    e.add_state(Obj::Cell(me), 19, 1.0, ent("LE18", 1000.0)).unwrap();
    hit(&mut e, (max * 0.1).round()); // fully shielded -> still 5
    let a3 = e.cells[me].anger;
    assert_eq!((a1, a2, a3), (5.0, 7.0, 12.0), "max HP {max}");
}

// Phantom (keyword 150030, e.g. Stormbringer 102050): "costs 1 less for each other card you play this turn" is card state 24 (LE13_0).
// Its removal at turn end must reach the client as a StateEvent ty 2.
#[test]
fn phantom_cost_returns_and_the_client_is_told() {
    let mut e = duel("phantom", &[110020, 110001, 110003, 110004], &[110006, 110010, 110004, 110011], 3, false, EngineOpts::default());
    e.start().unwrap();
    e.start_turn(0).unwrap();
    e.take_events();
    let (h0, h1, foe) = (cell_of(&e, 0, 0), cell_of(&e, 0, 1), cell_of(&e, 1, 0));
    let ph = e.create_card(&vcell(h0), 102050);
    let others = [e.create_card(&vcell(h1), 100110), e.create_card(&vcell(h1), 100110)];
    e.teams_a[0].cards_now.push(ph);
    e.teams_a[0].cards_now.extend(others);
    e.teams_a[0].mana_now = 10.0;
    let base = e.card_mp(ph);
    for c in others { let (u, f) = (e.cards[c].uid.clone(), e.cells[foe].cellid.clone()); e.use_card(0, &u, &f).unwrap(); }
    let lowered = e.card_mp(ph);
    e.take_events();
    e.end_turn(0).unwrap();
    let puid = e.cards[ph].uid.clone();
    let removed = e.take_events().iter().any(|x| x.ty == "StateEvent" && x.body.gi("ty") == 2 && x.body.gs("ownerid") == puid && x.body.gi("statecfgid") == 24);
    assert_eq!(lowered, base - 2.0, "two cards played lower the cost");
    assert_eq!(e.card_mp(ph), base, "back after the turn");
    assert!(removed, "the client is told (StateEvent ty 2 for state 24 on the card)");
}

// Priest EX "Holy Redemption" (100220) on a fallen ally: the ally keeps its energy through death and gains none while dead; the EX
// revives it (1 HP), heals atk x 3, and it comes back with that energy.
#[test]
fn priest_ex_revives_with_energy() {
    let mut e = duel("px", &[110002, 110001], &[110001], 1, true, EngineOpts::default());
    e.start().unwrap();
    e.take_events();
    let (priest, ally, foe) = (cell_of(&e, 0, 0), cell_of(&e, 0, 1), cell_of(&e, 1, 0));
    e.cells[ally].anger = 30.0;
    e.with_ctx(ctx(1, Some(foe), None, Some(ally)), |e| { e.damage(1.0, ally, 9999.0, "AF", "ABCDEFGHI").unwrap(); });
    let (dead, kept) = (e.cells[ally].hp_now <= 0.0, e.cells[ally].anger);
    e.add_anger(ally, 20.0, false); // no energy while dead
    let while_dead = e.cells[ally].anger;
    let card = new_card(&mut e, "skillex1", 100220, 0, Some(priest));
    e.with_ctx(ctx(0, Some(priest), Some(card), Some(ally)), |e| { e.run_effect(100220, |_| {}, &[("target", vcell(ally))]).unwrap(); });
    let heal = (lv1(110002).gf("attack") * 3.0).ceil();
    assert!(dead && kept == 30.0 && while_dead == 30.0, "fell: {dead}, energy kept {kept}, after +20 while dead {while_dead}");
    assert!(e.cells[ally].hp_now == 1.0 + heal && e.cells[ally].anger == 30.0, "after the EX: hp {} (1 + {heal}), energy {}", e.cells[ally].hp_now, e.cells[ally].anger);
}

// Reflux Glove (gear 109916, trigger trigAfterSkillType:3): its wearer gains 40 energy when *the wearer* uses an EX, not an ally.
#[test]
fn reflux_glove_only_for_own_ex() {
    let mut e = duel("rg", &[110001, 110003], &[110001], 1, false, EngineOpts::default());
    e.start().unwrap();
    let (h1, h2, foe) = (cell_of(&e, 0, 0), cell_of(&e, 0, 1), cell_of(&e, 1, 0));
    // an EX card (skill_type 3) for each hero
    let ex = table("Cfg_SkillDefine_Json").as_object().unwrap().values().find(|r| r.gi("skill_type") == 3 && r.gi("inst_effect") != 0).map(|r| r.gi("skill_id")).unwrap();
    let k1 = new_card(&mut e, "ex1", ex, 0, Some(h1));
    let k2 = new_card(&mut e, "ex2", ex, 0, Some(h2));
    e.teams_a[0].bigskills = vec![k1, k2];
    e.turn_team = 0;
    e.add_state(Obj::Cell(h2), 109916, 1.0, vec![]).unwrap();
    e.cells[h2].anger = 0.0;
    let mut use_ex = |e: &mut Engine, c: usize, k: usize| { e.cells[c].anger = e.cells[c].anger_max; let (u, f) = (e.cards[k].uid.clone(), e.cells[foe].cellid.clone()); e.use_card(0, &u, &f).unwrap() };
    let r1 = use_ex(&mut e, h1, k1);
    let after_ally = e.cells[h2].anger;
    let r2 = use_ex(&mut e, h2, k2);
    let after_own = e.cells[h2].anger;
    assert!(r1 == 0 && r2 == 0 && after_ally == 0.0 && after_own == 40.0, "ally EX ({r1}): wearer {after_ally}; own EX ({r2}): wearer {after_own}");
    let _ = row("Cfg_Hero_Json", 110001);
}
