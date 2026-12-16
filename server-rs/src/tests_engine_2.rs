//! Ports of server/tools/test_block_hollow.ts, test_burn_shield.ts, test_burn_stack.ts, test_coin.ts, test_counter_block.ts.
use crate::battle::new_card;
use crate::battle_engine::*;
use crate::jx::*;
use crate::replay::{apply_act, InitState};
use crate::script::Obj;
use crate::tests_common::*;
use serde_json::json;
use std::collections::HashMap;

fn has_block(e: &Engine, c: usize) -> bool { e.cells[c].states.iter().any(|s| e.states[*s].cfg.gi("state_id") == 8) }

// Block (state 8) stops only direct ("initiative") damage: hits the scripts tag 'AF'. Burn (state 15, script 5045 at turn end)
// and the other delayed damage scripts tag 'AC' and go through Block, which stays. Hollow (state 57: LE15 -1) stops every energy gain.
#[test]
fn block_stops_direct_hits_and_hollow_stops_energy() {
    let mut e = duel("bh", &[110004], &[110001, 110003], 1, true, EngineOpts::default());
    e.start().unwrap();
    let (foe, me, hollow) = (cell_of(&e, 0, 0), cell_of(&e, 1, 0), cell_of(&e, 1, 1));
    let c = ctx(0, Some(foe), None, Some(me));
    // delayed damage ('AC') goes through Block
    e.add_state(Obj::Cell(me), 8, 1.0, vec![]).unwrap();
    let mut hp = e.cells[me].hp_now;
    e.with_ctx(c, |e| { e.damage(0.0, me, 10.0, "AC", "DEF").unwrap(); });
    assert!(e.cells[me].hp_now == hp - 10.0 && has_block(&e, me), "delayed damage ignores Block");
    // Burn at the end of B's turn goes through Block too
    e.add_state(Obj::Cell(me), 15, 1.0, vec![StateEntry { key: "LEX".into(), value: 7.0, per_stack: false }]).unwrap();
    hp = e.cells[me].hp_now;
    e.turn_team = 1;
    e.end_turn(1).unwrap();
    assert!(e.cells[me].hp_now < hp && has_block(&e, me), "Burn ignores Block");
    // a direct hit ('AF') is blocked and uses the Block up
    hp = e.cells[me].hp_now;
    e.with_ctx(c, |e| { e.damage(0.0, me, 10.0, "AF", "ABCDEFGHI").unwrap(); });
    assert!(e.cells[me].hp_now == hp && !has_block(&e, me), "direct hit is blocked");
    // Hollow: no energy from hits or from scripts
    e.add_state(Obj::Cell(hollow), 57, 1.0, vec![]).unwrap();
    let en0 = e.cells[hollow].anger;
    e.with_ctx(ctx(0, Some(foe), None, Some(hollow)), |e| { e.damage(0.0, hollow, 30.0, "AF", "ABCDEFGHI").unwrap(); });
    e.add_anger(hollow, 40.0, false);
    assert_eq!(e.cells[hollow].anger, en0, "Hollow blocks energy");
    let en1 = e.cells[me].anger;
    e.add_anger(me, 40.0, false);
    assert_eq!(e.cells[me].anger, e.cells[me].anger_max.min(en1 + 40.0), "energy without Hollow");
}

// Burn on a shielded hero: Burn "takes the same damage" as the hit dealt, and a hit that lands on a Shield still deals that damage
// (to the Shield). Kanaz Rune (104030) burns a fully shielded hero for the full hit; a blocked hit deals nothing but still burns.
#[test]
fn burn_on_shielded_and_blocked_heroes() {
    let mut e = duel("bsh", &[110040], &[110001, 110003, 110004], 1, true, EngineOpts::default());
    set_hp(&mut e, 500.0);
    e.start().unwrap();
    let (rune, shielded, blocked, open) = (cell_of(&e, 0, 0), cell_of(&e, 1, 0), cell_of(&e, 1, 1), cell_of(&e, 1, 2));
    let play = |e: &mut Engine, target: usize| {
        let card = new_card(e, &format!("kanaz_{}", e.cells[target].cellid), 104030, 0, Some(rune));
        e.with_ctx(ctx(0, Some(rune), Some(card), Some(target)), |e| { e.run_effect(104030, |_| {}, &[("target", vcell(target))]).unwrap(); });
    };
    play(&mut e, open);
    let hit = 500.0 - e.cells[open].hp_now;
    assert!(hit > 0.0 && first_entry(&e, open, 15, "LEX") == hit, "unshielded: hit {hit}, Burn {}", first_entry(&e, open, 15, "LEX"));
    e.add_state(Obj::Cell(shielded), 19, 1.0, vec![StateEntry { key: "LE18".into(), value: 999.0, per_stack: false }]).unwrap();
    let s0 = first_entry(&e, shielded, 19, "LE18");
    play(&mut e, shielded);
    assert!(e.cells[shielded].hp_now == 500.0 && s0 - first_entry(&e, shielded, 19, "LE18") == hit && first_entry(&e, shielded, 15, "LEX") == hit, "fully shielded");
    // a single blocked direct hit, as the card scripts do it: damage1=damageCal(0,t,v,AF,all); addState(t,15,1,LEX,last(damage1))
    e.add_state(Obj::Cell(blocked), 8, 1.0, vec![]).unwrap();
    let (hp0, burn0) = (e.cells[blocked].hp_now, first_entry(&e, blocked, 15, "LEX"));
    let r = e.with_ctx(ctx(0, Some(rune), None, Some(blocked)), |e| e.damage(0.0, blocked, 8.0, "AF", "all").unwrap());
    e.add_state(Obj::Cell(blocked), 15, 1.0, vec![StateEntry { key: "LEX".into(), value: r[0], per_stack: false }]).unwrap();
    assert!(e.cells[blocked].hp_now == hp0 && r[0] == 8.0 && first_entry(&e, blocked, 15, "LEX") == burn0 + 8.0, "blocked");
}

// Burn (state 15) and Shield (19) are stack_effet 3: a second application adds its value to the first.
#[test]
fn burn_and_shield_add_up() {
    let mut e = duel("bs", &[110004], &[110001], 1, true, EngineOpts::default());
    set_hp(&mut e, 500.0);
    e.start().unwrap();
    let foe = cell_of(&e, 1, 0);
    let ent = |k: &str, v: f64| vec![StateEntry { key: k.into(), value: v, per_stack: false }];
    e.add_state(Obj::Cell(foe), 15, 1.0, ent("LEX", 6.0)).unwrap();
    e.add_state(Obj::Cell(foe), 15, 1.0, ent("LEX", 4.0)).unwrap();
    e.add_state(Obj::Cell(foe), 19, 1.0, ent("LE18", 10.0)).unwrap();
    e.add_state(Obj::Cell(foe), 19, 1.0, ent("LE18", 5.0)).unwrap();
    assert_eq!(first_entry(&e, foe, 15, "LEX"), 10.0);
    assert_eq!(first_entry(&e, foe, 19, "LE18"), 15.0);
    assert_eq!(e.cells[foe].states.iter().filter(|s| e.states[**s].cfg_id == 15).count(), 1, "one Burn state");
}

// Leah's Coin (card 1002) goes to the second player right after the mulligan (startFight action), before the first TurnEvent.
#[test]
fn coin_comes_right_after_the_mulligan() {
    let mut e = duel("coin", &[110001, 110003, 110004, 110002], &[110001, 110003, 110004, 110002], 5, false, EngineOpts::default());
    e.start().unwrap();
    let mut inits: HashMap<usize, Vec<usize>> = HashMap::new();
    for t in e.teams.clone() { let h = e.deal_init(t, 5); inits.insert(t, h); }
    let st = InitState { inits };
    e.take_events();
    apply_act(&mut e, &st, &json!({ "op": "finishInit", "t": 0, "discard": [] }));
    apply_act(&mut e, &st, &json!({ "op": "finishInit", "t": 1, "discard": [] }));
    e.take_events();
    apply_act(&mut e, &st, &json!({ "op": "startFight" }));
    let evs = e.take_events();
    let coin_at = evs.iter().position(|v| v.ty == "CardGroupEvent" && v.body.ga("cards").iter().any(|c| c.gi("cardid") == 1002));
    let turn_at = evs.iter().position(|v| v.ty == "TurnEvent");
    let b = e.teams[1];
    assert!(e.teams_a[b].cards_now.iter().any(|c| e.cards[*c].skill_id == 1002), "B has the coin");
    assert!(coin_at.is_some() && coin_at < turn_at, "coin event {coin_at:?}, first TurnEvent {turn_at:?}");
}

// Counter answers every direct hit, also one that Block stopped or a Shield took whole.
#[test]
fn counter_answers_blocked_and_shielded_hits() {
    for guard in ["none", "Block", "Shield"] {
        let mut e = duel("counter", &[110001, 110002, 110003, 110004], &[110006, 110002, 110004, 110011], 5, false, EngineOpts::default());
        e.start().unwrap();
        e.start_turn(0).unwrap();
        let target = cell_of(&e, 1, 0);
        e.add_state(Obj::Cell(target), 52, 1.0, vec![StateEntry { key: "LEX".into(), value: 6.0, per_stack: false }]).unwrap(); // Counter 6
        if guard == "Block" { e.add_state(Obj::Cell(target), 8, 1.0, vec![]).unwrap(); }
        if guard == "Shield" { e.add_state(Obj::Cell(target), 19, 1.0, vec![StateEntry { key: "LE18".into(), value: 50.0, per_stack: false }]).unwrap(); }
        let atk = cell_of(&e, 0, 0);
        let (hp0, thp0) = (e.cells[atk].hp_now, e.cells[target].hp_now);
        let c = e.create_card(&vcell(atk), 100110); // Attack
        e.teams_a[0].cards_now = vec![c];
        e.teams_a[0].mana_now = 10.0;
        let (uid, cid) = (e.cards[c].uid.clone(), e.cells[target].cellid.clone());
        e.use_card(0, &uid, &cid).unwrap();
        assert!(e.cells[atk].hp_now < hp0 && (guard == "none" || e.cells[target].hp_now == thp0), "{guard}: target HP {thp0} -> {}, attacker {hp0} -> {}", e.cells[target].hp_now, e.cells[atk].hp_now);
    }
}
