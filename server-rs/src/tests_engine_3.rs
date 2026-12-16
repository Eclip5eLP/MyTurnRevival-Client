//! Ports of server/tools/test_curse_frostflask.ts, test_dead_cards.ts, test_delay_heal.ts, test_emblem_choice.ts, test_empty_draw.ts, test_entangle.ts.
use crate::battle::new_card;
use crate::battle_engine::*;
use crate::cfg::{row, table};
use crate::jx::*;
use crate::script::Obj;
use crate::tests_common::*;

fn ent(k: &str, v: f64) -> Vec<StateEntry> { vec![StateEntry { key: k.into(), value: v, per_stack: false }] }

fn setup(id: &str) -> Engine {
    let mut e = duel(id, &[110028, 110001, 110002, 110003], &[110006, 110008, 110014, 110024], 1, true, EngineOpts::default());
    set_hp(&mut e, 300.0);
    e.start().unwrap();
    e
}

// Two live reports (2026-12-12): Curse (104651, "Healing and Shield received -50%") did not halve delayed heals, and the Frost-Fire
// Flask (item 109957) did not deal double damage to an enemy that already had Frost (items run with no hero).
#[test]
fn curse_halves_delayed_heals() {
    let delayed_heal = |curse: bool| {
        let mut e = setup(&format!("dh{curse}"));
        let c = cell_of(&e, 0, 1);
        e.cells[c].hp_now = 100.0;
        e.add_state(Obj::Cell(c), 101031, 1.0, ent("LEX", 21.0)).unwrap();
        if curse { e.add_state(Obj::Cell(c), 104651, 1.0, vec![]).unwrap(); }
        e.start_turn(0).unwrap();
        e.cells[c].hp_now - 100.0
    };
    assert_eq!(delayed_heal(false), 21.0);
    assert_eq!(delayed_heal(true), 10.0, "-50%, rounded down");
}

#[test]
fn frost_fire_flask_doubles_on_frost() {
    let flask = |frozen: bool| {
        let mut e = setup(&format!("ff{frozen}"));
        e.start_turn(0).unwrap();
        e.teams_a[0].mana_now = 10.0;
        let t = cell_of(&e, 1, 0);
        if frozen { e.add_state(Obj::Cell(t), 11, 1.0, vec![]).unwrap(); }
        let hp = e.cells[t].hp_now;
        let card = new_card(&mut e, "flask", 109957, 0, None);
        e.teams_a[0].cards_now.push(card);
        let cid = e.cells[t].cellid.clone();
        e.use_card(0, "flask", &cid).unwrap();
        hp - e.cells[t].hp_now
    };
    let (d0, d1) = (flask(false), flask(true));
    assert!(d0 > 0.0 && d1 == 2.0 * d0, "{d0} damage, {d1} on a hero with Frost");
}

// Dead hero's cards: the hand ones become Tears (script 1010002), the library ones go (engine); revive puts a full set back.
#[test]
fn dead_hero_cards_and_revive() {
    let mut e = duel("dead", &[110001, 110003, 110004, 110006], &[110006, 110010, 110004, 110011], 3, true, EngineOpts::default());
    e.start().unwrap();
    e.start_turn(0).unwrap();
    e.take_events();
    let victim = cell_of(&e, 0, 1);
    let own = |e: &Engine, l: &[usize]| l.iter().filter(|k| e.cards[**k].owner_cell == Some(victim)).count();
    for id in e.hero_skills(victim).into_iter().take(2) { let c = e.create_card(&vcell(victim), id); e.teams_a[0].cards_now.push(c); }
    let in_hand = own(&e, &e.teams_a[0].cards_now);
    let tears_before = e.teams_a[0].cards_now.iter().filter(|k| e.cards[**k].skill_id == 1000).count();
    e.with_ctx(ctx(0, None, None, None), |e| { e.damage(0.0, victim, 99999.0, "all", "all").unwrap(); });
    e.take_events();
    let tears = e.teams_a[0].cards_now.iter().filter(|k| e.cards[**k].skill_id == 1000).count() - tears_before;
    assert_eq!(own(&e, &e.teams_a[0].cards_now), 0, "own cards left in hand");
    assert_eq!(tears, in_hand, "tears");
    e.revive(victim).unwrap();
    let kit = |e: &Engine, ty: i64| e.hero_skills(victim).iter().filter(|id| row("Cfg_SkillDefine_Json", **id).gi("skill_type") == ty).count();
    assert_eq!(own(&e, &e.teams_a[0].cards_lib), kit(&e, 1) * 2 + kit(&e, 2), "cards back in the library");
}

// Delayed heals (Restorative Spell 101030, state 101031): the amount stored when the card is played is the full heal, not the HP missing.
#[test]
fn delayed_heal_stores_the_full_heal() {
    let mut e = duel("delayheal", &[110010, 110001, 110003, 110004], &[110006, 110002, 110004, 110011], 3, true, EngineOpts::default());
    e.start().unwrap();
    e.start_turn(0).unwrap();
    let (druid, ally) = (cell_of(&e, 0, 0), cell_of(&e, 0, 1));
    let max = e.cells[ally].hp_now;
    e.cells[ally].hp_now = max - 5.0;
    let card = e.create_card(&vcell(druid), 101030);
    e.teams_a[0].cards_now.push(card);
    e.teams_a[0].mana_now = 10.0;
    let want = (3.0 * e.atk_now(druid)).ceil();
    let (uid, cid) = (e.cards[card].uid.clone(), e.cells[ally].cellid.clone());
    e.use_card(0, &uid, &cid).unwrap();
    let stored = state_seq_sum(&e, ally, 101031);
    e.cells[ally].hp_now = max - 40.0; // hit hard before the heal lands
    e.end_turn(0).unwrap();
    e.start_turn(1).unwrap(); e.end_turn(1).unwrap();
    e.start_turn(0).unwrap();
    let healed = e.cells[ally].hp_now - (max - 40.0);
    assert_eq!(stored, want, "stored heal");
    assert_eq!(healed, want, "healed at the next turn start");
}

// Crusader Emblem (109992): the first Skill card each turn has +50% damage, healing and Shield (state 46 on the card). A "Choose"
// card's picked option takes its card's bonus (live report 2026-12-12).
fn emblem_run(skill: i64, pick: usize, emblem: bool) -> (f64, f64) {
    let mut e = setup(&format!("em{skill}{pick}{emblem}"));
    e.start_turn(0).unwrap();
    e.teams_a[0].mana_now = 10.0;
    for c in e.teams_a[0].cells.clone() { e.cells[c].hp_now = 100.0; }
    let alch = cell_of(&e, 0, 0);
    let card = new_card(&mut e, "skill_choice", skill, 0, Some(alch));
    e.teams_a[0].cards_now.push(card);
    if emblem { e.add_state(Obj::Card(card), 46, 1.0, vec![]).unwrap(); }
    let cid = e.cells[alch].cellid.clone();
    e.use_card(0, "skill_choice", &cid).unwrap();
    let offer = e.teams_a[0].select_lib1.clone();
    let uid = e.cards[offer[pick]].uid.clone();
    e.choose(0, &[uid]);
    let cells = e.teams_a[0].cells.clone();
    let heal = cells.iter().map(|c| e.cells[*c].hp_now - 100.0).sum();
    let shield = cells.iter().map(|c| first_entry(&e, *c, 19, "LE18")).sum();
    (heal, shield)
}
#[test]
fn emblem_bonus_reaches_choose_options() {
    let (h0, _) = emblem_run(102850, 0, false);
    let (h1, _) = emblem_run(102850, 0, true);
    assert!(h0 > 0.0 && h1 == 4.0 * (1.5 * (h0 / 4.0) - 1e-9).ceil(), "Healing Spray heal {h0} -> {h1}");
    let (_, s0) = emblem_run(102840, 1, false);
    let (_, s1) = emblem_run(102840, 1, true);
    assert!(s0 > 0.0 && s1 == 4.0 * (1.5 * (s0 / 4.0) - 1e-9).ceil(), "Ground Elixir Shield {s0} -> {s1}");
}

// Cards that take from the draw pile themselves reset an empty one first, like a normal draw (player report 2026-12-09).
#[test]
fn empty_draw_pile_resets_first() {
    for (name, hero, skill) in [("Craftsmanship", 110011, 101150), ("Tactical Research", 110007, 100730)] {
        for empty in [false, true] {
            let mut e = duel("ed", &[hero, 110001], &[110001], 3, true, EngineOpts::default());
            e.start().unwrap();
            e.teams_a[0].cards_now = vec![];
            if empty { e.teams_a[0].cards_lib = vec![]; }
            let owner = cell_of(&e, 0, 0);
            let card = new_card(&mut e, "c1", skill, 0, Some(owner));
            let eff = row("Cfg_SkillDefine_Json", skill).gi("inst_effect");
            e.with_ctx(ctx(0, Some(owner), Some(card), None), |e| { e.run_effect(eff, |_| {}, &[]).unwrap(); });
            let offered = if e.pending_choice.is_some() { e.teams_a[0].select_lib1.len() } else { 0 };
            let (got, want) = if skill == 101150 { (e.teams_a[0].cards_now.len(), 2) } else { (offered, 3) };
            assert_eq!(got, want, "{name}, draw pile {}", if empty { "empty" } else { "full" });
        }
    }
}

// Entangle (state 7): stacks are turns left, up to 3, one gone at the end of each of the hero's turns; its gear is off meanwhile.
fn entangle_run(item: i64, plays: &[usize], want: &[f64]) {
    let mut e = duel("en", &[110011], &[110001], 1, true, EngineOpts::default());
    e.start().unwrap();
    let foe = cell_of(&e, 1, 0);
    let gear_id = table("Cfg_SkillState_Json").as_object().unwrap().values().find(|r| r.gi("mark") == 5 && r.gi("duration") == -1).map(|r| r.gi("state_id")).unwrap();
    e.add_state(Obj::Cell(foe), gear_id, 1.0, vec![]).unwrap();
    let gear_off = |e: &Engine| state_of(e, foe, gear_id).map(|s| e.states[s].disable != 0.0).unwrap_or(false);
    let turns = |e: &Engine| state_of(e, foe, 7).map(|s| e.states[s].now_duration).unwrap_or(0.0);
    e.start_turn(0).unwrap();
    let hero = cell_of(&e, 0, 0);
    for (i, n) in plays.iter().enumerate() {
        for _ in 0..*n {
            e.with_ctx(ctx(0, Some(hero), None, Some(foe)), |e| { e.run_effect(item, |_| {}, &[]).unwrap(); });
        }
        assert_eq!(turns(&e), want[i], "effect {item}, after play round {}: Entangle", i + 1);
        if *n > 0 { assert!(gear_off(&e), "gear off"); }
    }
    let mut left = turns(&e);
    while left > 0.0 {
        e.end_turn(0).unwrap();
        assert_eq!(turns(&e), left, "during the hero's turn");
        e.take_events();
        e.end_turn(1).unwrap();
        let evs: Vec<Ev> = e.take_events().into_iter().filter(|x| x.ty == "StateEvent" && x.body.gi("statecfgid") == 7).collect();
        left -= 1.0;
        assert_eq!(turns(&e), left, "after the hero's turn");
        assert!(evs.iter().any(|x| if left > 0.0 { x.body.gi("ty") == 3 && x.body.gf("duration") == left } else { x.body.gi("ty") == 2 }), "the client is told");
        assert_eq!(gear_off(&e), left > 0.0, "gear off");
    }
}
#[test]
fn entangle_stacks_to_three_and_expires() {
    entangle_run(100540, &[1, 1, 1, 1], &[1.0, 2.0, 3.0, 3.0]);
    entangle_run(109947, &[1, 1], &[2.0, 3.0]);
}
