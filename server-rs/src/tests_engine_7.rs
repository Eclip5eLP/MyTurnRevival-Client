//! Ports of server/tools/test_revive_clear.ts, test_sage_notes.ts, test_shield_event.ts, test_shield_mods.ts, test_spectator_choice.ts,
//! test_start_hp.ts.
use crate::battle::{mask_for, new_card};
use crate::battle_engine::*;
use crate::cfg::{global_str, table};
use crate::jx::*;
use crate::script::Obj;
use crate::tests_common::*;

fn ent(k: &str, v: f64) -> Vec<StateEntry> { vec![StateEntry { key: k.into(), value: v, per_stack: false }] }
fn ids(e: &Engine, c: usize) -> Vec<i64> { e.cells[c].states.iter().map(|s| e.states[*s].cfg_id).collect() }

// A revived hero brings nothing back from before its death (live report 2026-12-05): death clears the dead_clear states, and
// addState refuses dead_clear states on a dead hero (killing skills apply their debuff after the hit).
#[test]
fn revived_hero_brings_nothing_back() {
    let mut e = duel("revive", &[110001, 110003, 110004, 110006], &[110006, 110010, 110004, 110011], 3, true, EngineOpts::default());
    e.start().unwrap();
    e.start_turn(0).unwrap();
    e.take_events();
    let debuffs = [15, 3, 11, 104151]; // Fire, Stun, Frost, Curse of Decay (all dead_clear)
    let all = |e: &mut Engine, c: usize| { for id in debuffs { e.add_state(Obj::Cell(c), id, 1.0, ent("LEX", 10.0)).unwrap(); } };
    let kill = |e: &mut Engine, c: usize| e.with_ctx(ctx(0, None, None, None), |e| { e.damage(0.0, c, 99999.0, "all", "all").unwrap(); });
    // 1. debuffs the hero had before it died
    let v1 = cell_of(&e, 0, 1);
    all(&mut e, v1);
    kill(&mut e, v1);
    e.revive(v1).unwrap();
    assert!(debuffs.iter().all(|d| !ids(&e, v1).contains(d)), "debuffs from before the death are gone after a revive: {:?}", ids(&e, v1));
    // 2. the killing skill applies its debuff after the hit
    let v2 = cell_of(&e, 0, 2);
    kill(&mut e, v2);
    e.take_events();
    all(&mut e, v2);
    let evs: Vec<Ev> = e.take_events().into_iter().filter(|x| x.ty == "StateEvent").collect();
    assert!(debuffs.iter().all(|d| !ids(&e, v2).contains(d)) && evs.is_empty(), "no debuff lands on the corpse ({:?}), StateEvents {}", ids(&e, v2), evs.len());
    e.revive(v2).unwrap();
    let hp = e.cells[v2].hp_now;
    e.end_turn(0).unwrap(); // Fire / Curse of Decay would hit at the owner's turn end
    assert!(debuffs.iter().all(|d| !ids(&e, v2).contains(d)) && e.cells[v2].hp_now >= hp, "revived hero: no debuffs, no delayed damage at turn end");
    // 3. living heroes still take them
    let v3 = cell_of(&e, 0, 3);
    e.add_state(Obj::Cell(v3), 15, 1.0, ent("LEX", 10.0)).unwrap();
    assert!(ids(&e, v3).contains(&15), "a living hero still gets Fire");
}

// Sage Notes (gear 109920): the wearer gets state 109948 (LE13_0 -1 per stack, 2 stacks); card_mp must count the owner hero's cost modifiers.
#[test]
fn sage_notes_lower_the_owners_card_cost() {
    let mut e = duel("sn", &[110004, 110003], &[110001], 1, true, EngineOpts::default());
    e.start().unwrap();
    let (mage, other) = (cell_of(&e, 0, 0), cell_of(&e, 0, 1));
    let ice = new_card(&mut e, "ice", 100430, 0, Some(mage));
    let multi = new_card(&mut e, "multi", 100340, 0, Some(other));
    let before = [e.card_mp(ice), e.card_mp(multi)];
    e.add_state(Obj::Cell(mage), 109948, 2.0, vec![]).unwrap();
    let during = [e.card_mp(ice), e.card_mp(multi)];
    assert!(before[0] == 3.0 && during[0] == 1.0 && during[1] == before[1], "Ice Scroll / Multi-Shot cost: without {before:?}, with {during:?}");
}

// The client redraws a hero's white Shield bar only on HP / Shield AttributeEvents. A Shield gained or used up sends AttributeEvent ty 4
// with the new total; HP loss is tagged "A", healing "B".
#[test]
fn shield_changes_reach_the_client() {
    let mut e = duel("shieldev", &[110010, 110001, 110003, 110004], &[110006, 110002, 110004, 110011], 3, true, EngineOpts::default());
    e.start().unwrap();
    e.start_turn(0).unwrap();
    e.take_events();
    let c = cell_of(&e, 1, 0);
    let cid = e.cells[c].cellid.clone();
    let attrs = |evs: &[Ev], ty: i64| -> Vec<Ev> { evs.iter().filter(|x| x.ty == "AttributeEvent" && x.body.gi("ty") == ty && x.body.gs("defcell") == cid).cloned().collect() };
    e.add_state(Obj::Cell(c), 19, 1.0, ent("LE18", 20.0)).unwrap();
    let gained = attrs(&e.take_events(), 4);
    e.with_ctx(ctx(0, None, None, None), |e| { e.damage(0.0, c, 8.0, "AF", "all").unwrap(); });
    let hit = e.take_events();
    e.with_ctx(ctx(0, None, None, None), |e| { e.damage(0.0, c, 30.0, "AF", "all").unwrap(); });
    let broke = e.take_events();
    // a Shield that runs out (removed through setStates, as the duration tick does) sends 0
    e.add_state(Obj::Cell(c), 19, 1.0, ent("LE18", 15.0)).unwrap();
    e.take_events();
    let keep: Vec<usize> = e.cells[c].states.iter().copied().filter(|s| e.states[*s].cfg_id != 19).collect();
    e.set_states(Obj::Cell(c), keep);
    let expired = attrs(&e.take_events(), 4);
    assert_eq!(expired.last().map(|x| x.body.gf("fvalue")), Some(0.0), "shield expired");
    assert!(gained.len() == 1 && gained[0].body.gf("fvalue") == 20.0 && gained[0].body.gf("fvalueshow") == 20.0, "shield gained");
    assert_eq!(attrs(&hit, 4).first().map(|x| x.body.gf("fvalue")), Some(12.0), "absorbed hit");
    assert!(attrs(&broke, 4).last().map(|x| x.body.gf("fvalue")) == Some(0.0) && attrs(&broke, 1).iter().any(|x| x.body.gs("strshowtype") == "A"), "shield broken, HP hit tagged A");
}

// Shield and heal modifiers (live report 2026-12-02): Deathmatch (state 6) reduces heals and Shields; Crusader Emblem (state 46 on a
// skill card) +50%; Rune Pupil and Curse touch Shields; a reduced heal rounds down like the card text.
#[derive(Default, Clone, Copy)]
struct Setup { deathmatch: usize, crest: bool, pupil: bool, curse: bool, pre_shield: f64 }
struct Played { dmg: f64, heal: f64, shield: f64, total: f64, cap: f64 }
fn shield_of(e: &Engine, c: usize) -> f64 { e.cells[c].states.iter().map(|s| &e.states[*s]).filter(|s| s.cfg_id == 19).flat_map(|s| s.seq.iter()).filter(|x| x.key == "LE18").map(|x| x.value).sum() }
fn play(card_id: i64, who: usize, s: Setup) -> Played {
    let mut e = duel("shieldmods", &[110002, 110001, 110003, 110004], &[110006, 110002, 110004, 110011], 3, true, EngineOpts::default());
    e.start().unwrap();
    e.start_turn(0).unwrap();
    for c in 0..e.cells.len() { for _ in 0..s.deathmatch { e.add_state(Obj::Cell(c), 6, 1.0, vec![]).unwrap(); } }
    let (hero, squire) = (cell_of(&e, 0, who), cell_of(&e, 0, 1));
    if s.pupil { let g = e.create_card(&vcell(hero), 109915); e.teams_a[0].cards_now = vec![g]; e.teams_a[0].mana_now = 10.0; let (u, h) = (e.cards[g].uid.clone(), e.cells[hero].cellid.clone()); e.use_card(0, &u, &h).unwrap(); }
    if s.curse { e.add_state(Obj::Cell(squire), 104651, 1.0, vec![]).unwrap(); }
    if s.pre_shield != 0.0 { e.add_state(Obj::Cell(squire), 19, 1.0, ent("LE18", s.pre_shield)).unwrap(); }
    for c in e.teams_a[0].cells.clone() { e.cells[c].hp_now = 10.0; }
    let card = e.create_card(&vcell(hero), card_id);
    if s.crest { e.add_state(Obj::Card(card), 46, 1.0, vec![]).unwrap(); }
    let foes = e.teams_a[1].cells.clone();
    let before: Vec<f64> = foes.iter().map(|c| e.cells[*c].hp_now).collect();
    let shield0 = shield_of(&e, squire);
    e.teams_a[0].cards_now = vec![card];
    e.teams_a[0].mana_now = 10.0;
    let tgt = if card_id == 100330 { e.cells[foes[0]].cellid.clone() } else { e.cells[squire].cellid.clone() };
    let uid = e.cards[card].uid.clone();
    e.use_card(0, &uid, &tgt).unwrap();
    let limit = num(&serde_json::Value::String(global_str("shieldLimit")));
    Played { dmg: foes.iter().zip(&before).map(|(c, b)| b - e.cells[*c].hp_now).sum(), heal: e.cells[squire].hp_now - 10.0, shield: shield_of(&e, squire) - shield0,
        total: shield_of(&e, squire), cap: (limit * e.hp_max(squire)).floor() }
}
const SHIELD: i64 = 100140; const HEAL: i64 = 100230; const BOLT: i64 = 100330; // Shield Block (Squire), Healing Spell (Priest), Apprentice damage skill
#[test]
fn shield_and_heal_modifiers() {
    let d = Setup::default();
    let eq = |what: &str, got: f64, want: f64| assert_eq!(got, want, "{what}");
    eq("Shield Block, no Deathmatch", play(SHIELD, 1, d).shield, 25.0);
    eq("Shield Block, Deathmatch 1", play(SHIELD, 1, Setup { deathmatch: 1, ..d }).shield, 12.0);
    eq("Shield Block, Deathmatch 2", play(SHIELD, 1, Setup { deathmatch: 2, ..d }).shield, 0.0);
    eq("Healing Spell, Deathmatch 1 (rounded down like the card text)", play(HEAL, 0, Setup { deathmatch: 1, ..d }).heal, 12.0);
    eq("Healing Spell, Deathmatch 2", play(HEAL, 0, Setup { deathmatch: 2, ..d }).heal, 0.0);
    eq("Crusader Emblem: Shield Block", play(SHIELD, 1, Setup { crest: true, ..d }).shield, 38.0);
    eq("Crusader Emblem: Healing Spell", play(HEAL, 0, Setup { crest: true, ..d }).heal, 38.0);
    eq("Crusader Emblem: damage skill", play(BOLT, 2, Setup { crest: true, ..d }).dmg, (play(BOLT, 2, d).dmg * 1.5).ceil());
    eq("Rune Pupil: Shield Block (skill card +50%)", play(SHIELD, 1, Setup { pupil: true, ..d }).shield, 38.0);
    eq("Curse on the receiver: Shield Block", play(SHIELD, 1, Setup { curse: true, ..d }).shield, 12.0);
    // Shield item 109944 (20 to every ally; its row applies Deathmatch itself): the receiver's Curse still halves it
    const ITEM: i64 = 109944;
    eq("Shield item, no modifiers", play(ITEM, 1, d).shield, 20.0);
    eq("Shield item, Curse on the receiver", play(ITEM, 1, Setup { curse: true, ..d }).shield, 10.0);
    eq("Shield item, Deathmatch 1 (applied by the row)", play(ITEM, 1, Setup { deathmatch: 1, ..d }).shield, 10.0);
    eq("Shield item, Deathmatch 1 + Curse", play(ITEM, 1, Setup { deathmatch: 1, curse: true, ..d }).shield, 5.0);
    // Over the cap the script installs delta / addSum; with the modifiers applied on install that fills exactly to the cap.
    let capped = play(SHIELD, 1, Setup { pupil: true, pre_shield: 96.0, ..d });
    assert_eq!(capped.total, capped.cap, "Shield cap with Rune Pupil (96 + 37.5 over a cap of {})", capped.cap);
}

// Spectators and Battle TV replays see a "Choose: A or B" (kind 2, e.g. Apprentice's Blank Scroll) as a played pick (ty 2); the
// chooser keeps ty 1 (its dialog), the opponent gets ty 2.
#[test]
fn spectators_see_choose_as_played() {
    let mut e = duel("spec", &[110004, 110001, 110002, 110003], &[110006, 110008, 110014, 110024], 7, true, EngineOpts::default());
    e.teams_a[1].is_npc = false;
    for c in e.cells.iter_mut() { c.hp_base = 200.0; c.hp_now = 200.0; }
    let c0 = cell_of(&e, 0, 0);
    e.cells[c0].talent = 110004001;
    e.start().unwrap();
    e.start_turn(0).unwrap();
    e.teams_a[0].mana_now = 10.0;
    let scroll = new_card(&mut e, "skill_blank", 100460, 0, Some(c0));
    e.teams_a[0].cards_now.push(scroll);
    e.take_events();
    let f = e.cells[cell_of(&e, 1, 0)].cellid.clone();
    e.use_card(0, "skill_blank", &f).unwrap();
    let first = e.teams_a[0].select_lib1[0];
    let uid = e.cards[first].uid.clone();
    e.choose(0, &[uid]);
    let evs = e.take_events();
    let ty_of = |l: &[Ev]| -> Vec<i64> { l.iter().filter(|x| x.ty == "ShowChooseCardEvent").map(|x| x.body.gi("ty")).collect() };
    let one_for = |l: &[Ev], team: &str| l.iter().any(|x| x.ty == "ShowChooseOneEvent" && x.body.gs("teamid") == team);
    assert!(evs.iter().any(|x| x.ty == "ShowChooseCardEvent" && x.body.gi("kind") == 2), "the engine offers the Blank Scroll choice as kind 2");
    let a = mask_for(&evs, "A", false);
    assert!(ty_of(&a) == [1] && !one_for(&a, "A"), "chooser: dialog ty 1, no ShowChooseOne (got {:?})", ty_of(&a));
    assert_eq!(ty_of(&mask_for(&evs, "B", false)), [2], "opponent: ty 2");
    for team in ["A", "B"] {
        let w = mask_for(&evs, team, true);
        assert!(ty_of(&w) == [2] && one_for(&w, "A"), "spectator watching {team}: ty 2 and the ShowChooseOne that closes it (got {:?})", ty_of(&w));
    }
}

// Max HP raised at battle start (Squire talent 110001001 "A Growing Boy": Max HP +30) raises current HP too: heroes start full. And the
// own library goes out with its cards (the draw pile view), sorted, not in draw order.
#[test]
fn start_hp_follows_max_hp_changes() {
    let mut e = duel("starthp", &[110001, 110002, 110003, 110004], &[110006, 110002, 110004, 110011], 1, true, EngineOpts::default());
    let sq = cell_of(&e, 0, 0);
    e.cells[sq].talent = 110001001;
    e.cells[sq].init_items = vec![109913]; // the reporter's Squire: talent + gear 109913
    e.start().unwrap();
    let evs = e.take_events();
    let lib = evs.iter().filter(|x| x.ty == "CardLibEvent" && x.body.gs("teamid") == "A").last().unwrap();
    let ids: Vec<i64> = lib.body.ga("cards").iter().map(|c| c.gi("cardid")).collect();
    assert!(e.hp_max(sq) > e.cells[sq].hp_base + 30.0 - 1.0 && e.cells[sq].hp_now == e.hp_max(sq), "Squire starts at {}/{} (base {})", e.cells[sq].hp_now, e.hp_max(sq), e.cells[sq].hp_base);
    // What the client shows: BCell.hpmax (the base) through its own GetMaxHpValueAdd, floor(base x (1 + LE3) + LE4).
    let client = (e.cells[sq].hp_base * (1.0 + e.state_sum(Obj::Cell(sq), "LE3")) + e.state_sum(Obj::Cell(sq), "LE4")).floor();
    assert_eq!(client, e.hp_max(sq), "client shows max {client}");
    assert!(ids.len() == e.teams_a[0].cards_lib.len() && !ids.is_empty() && ids.windows(2).all(|w| w[0] <= w[1]), "library event: {} cards for {} in the library, sorted", ids.len(), e.teams_a[0].cards_lib.len());
    // Mulligan: opening hand dealt, one card exchanged, fight starts. The last library event must be the library after the hands.
    let init = e.deal_init(0, 4);
    let discard = e.cards[init[0]].uid.clone();
    e.finish_init(0, &init, &[discard]);
    e.take_events(); // the mulligan's own events are dropped (battle.ts finishMulligan)
    e.emit_init_swaps();
    let evs2 = e.take_events();
    let lib2 = evs2.iter().filter(|x| x.ty == "CardLibEvent" && x.body.gs("teamid") == "A").last().unwrap();
    let uids2: std::collections::HashSet<String> = lib2.body.ga("cards").iter().map(|c| c.gs("uid").to_string()).collect();
    assert!(uids2.len() == e.teams_a[0].cards_lib.len() && e.teams_a[0].cards_now.iter().all(|c| !uids2.contains(&e.cards[*c].uid)), "after the mulligan: library event {} cards for {}, none of the hand", uids2.len(), e.teams_a[0].cards_lib.len());
}

// Max HP lowered at start (Thunder Fist 110019, talent 110019001 "All In": Max HP -30) lowers current HP: 106/76 (live 2026-12-06)
#[test]
fn start_hp_lowered_by_a_talent_and_mid_battle() {
    let mut e2 = duel("starthp2", &[110019, 110002, 110003, 110004], &[110006, 110002, 110004, 110011], 2, true, EngineOpts::default());
    let c = cell_of(&e2, 0, 0);
    e2.cells[c].talent = 110019001;
    e2.start().unwrap();
    assert!(e2.hp_max(c) == e2.cells[c].hp_base - 30.0 && e2.cells[c].hp_now == e2.hp_max(c), "Thunder Fist with \"All In\" starts at {}/{}", e2.cells[c].hp_now, e2.hp_max(c));
    // mid-battle: a Max HP -20 state on a full hero takes current HP down and tells the client
    e2.take_events();
    let d = cell_of(&e2, 0, 1);
    let before = e2.cells[d].hp_now;
    let sid = table("Cfg_SkillState_Json").as_object().unwrap().iter().find(|(_, r)| r.gi("dur_effect") == 0 && r.gs("trigger").is_empty() && r.gi("dead_clear") == 0 && r.gi("stack_effet") != 3).map(|(k, _)| k.parse::<i64>().unwrap()).unwrap();
    let st = e2.add_state(Obj::Cell(d), sid, 1.0, ent("LE4", -20.0)).unwrap();
    let ev = e2.take_events().into_iter().find(|x| x.ty == "AttributeEvent");
    assert!(st.is_some() && e2.cells[d].hp_now == e2.hp_max(d) && e2.cells[d].hp_now == before - 20.0 && ev.is_some(), "Max HP -20 mid-battle: {before} -> {}/{}", e2.cells[d].hp_now, e2.hp_max(d));
}
