//! Ports of server/tools/test_stun_gear.ts, test_timescape_ai.ts, test_tracking_shot.ts, test_tutorial_draws.ts, test_tutorial_protect.ts.
use crate::battle::new_card;
use crate::battle_engine::*;
use crate::cfg::{global_str, table};
use crate::jx::*;
use crate::script::Obj;
use crate::tests_common::*;

// A stunned hero can't equip Gear (nor play Skills / Attacks), for the AI too; teammates and the same hero without Stun can.
#[test]
fn stunned_hero_cannot_equip_gear() {
    let mut e = duel("st", &[110001, 110004], &[110001, 110004], 1, true, EngineOpts::default());
    for c in e.cells.iter_mut() { c.hp_base = 100.0; c.hp_now = 100.0; c.atk_base = 5.0; }
    e.start().unwrap();
    e.turn_team = 1;
    let gears: Vec<i64> = table("Cfg_SkillDefine_Json").as_object().unwrap().values().filter(|r| r.gi("skill_type") == 8).map(|r| r.gi("skill_id")).collect();
    let (stunned, mate) = (cell_of(&e, 1, 0), cell_of(&e, 1, 1));
    /// How many of all Gear cards the AI plays when each is the only card in hand.
    let picks = |e: &mut Engine, owner: usize| gears.iter().filter(|id| {
        e.teams_a[1].mana_now = 10.0;
        let c = new_card(e, &format!("g{id}"), **id, 1, Some(owner));
        e.teams_a[1].cards_now = vec![c];
        e.ai_pick(1).is_some()
    }).count();
    let before = picks(&mut e, stunned);
    let a0 = cell_of(&e, 0, 0);
    e.with_ctx(ctx(0, Some(a0), None, Some(stunned)), |e| { e.add_state(Obj::Cell(stunned), 3, 1.0, vec![]).unwrap(); });
    let has = has_state(&e, stunned, 3);
    let (during, other) = (picks(&mut e, stunned), picks(&mut e, mate));
    e.set_states(Obj::Cell(stunned), vec![]);
    let after = picks(&mut e, stunned);
    assert!(has && before > 0 && during == 0 && other > 0 && after == before, "{} Gear: AI plays {before}, stunned ({has}) {during}, teammate {other}, after {after}", gears.len());
}

// Timescape Case (109964) in the AI's hand: not played while nothing would be restored, played (and restoring HP) once the team lost
// 30+ HP since the start of its last turn.
#[test]
fn timescape_case_ai() {
    let mut e = duel("tsai", &[110001], &[110001, 110003], 1, true, EngineOpts::default());
    e.teams_a[0].is_npc = false;
    e.teams_a[0].teamid = "H".into();
    e.start().unwrap();
    let (hero, a1, a2) = (cell_of(&e, 0, 0), cell_of(&e, 1, 0), cell_of(&e, 1, 1));
    e.start_turn(0).unwrap(); e.end_turn(0).unwrap(); // -> AI turn 1 (records last-turn HP = full)
    let c = new_card(&mut e, "ts", 109964, 1, None);
    e.teams_a[1].cards_now = vec![c];
    e.teams_a[1].mana_now = 10.0;
    let first = e.ai_pick(1).map(|(k, _)| e.cards[k].skill_id).unwrap_or(0);
    e.end_turn(1).unwrap();
    e.with_ctx(ctx(0, Some(hero), None, Some(a1)), |e| { e.damage(0.0, a1, 40.0, "", "").unwrap(); e.damage(0.0, a2, 15.0, "", "").unwrap(); });
    e.end_turn(0).unwrap(); // -> AI turn 2
    let c2 = new_card(&mut e, "ts2", 109964, 1, None);
    e.teams_a[1].cards_now = vec![c2];
    e.teams_a[1].mana_now = 10.0;
    let hp = [e.cells[a1].hp_now, e.cells[a2].hp_now];
    let pick = e.ai_pick(1);
    let picked = pick.map(|(k, _)| e.cards[k].skill_id);
    if let Some((k, t)) = pick { let (u, tid) = (e.cards[k].uid.clone(), t.map(|t| e.cells[t].cellid.clone()).unwrap_or_default()); e.use_card(1, &u, &tid).unwrap(); }
    assert_eq!(first, 0, "turn 1 (full HP): the AI plays nothing");
    assert_eq!(picked, Some(109964), "turn 2 after 55 damage the AI plays it");
    assert!(e.cells[a1].hp_now > hp[0] && e.cells[a2].hp_now > hp[1], "HP {hp:?} -> {},{}", e.cells[a1].hp_now, e.cells[a2].hp_now);
}

// Tracking Shot (103230): "All Tracking Shots deal +X damage" counts every Tracking Shot the team played, so a copy the Detective
// plays gets the Sniper's bonus too (player report 2026-12-09).
#[test]
fn tracking_shot_counts_the_whole_team() {
    let mut e = duel("ts", &[110032, 110023], &[110001], 1, true, EngineOpts::default());
    for c in e.cells.iter_mut() { c.atk_base = 10.0; }
    let foe = cell_of(&e, 1, 0);
    e.cells[foe].hp_base = 5000.0; e.cells[foe].hp_now = 5000.0;
    e.start().unwrap();
    let (sniper, detective) = (cell_of(&e, 0, 0), cell_of(&e, 0, 1));
    let mut n = 0;
    let mut shot = |e: &mut Engine, by: usize| {
        let before = e.cells[foe].hp_now;
        n += 1;
        let card = new_card(e, &format!("t{n}"), 103230, 0, Some(by));
        e.with_ctx(ctx(0, Some(by), Some(card), Some(foe)), |e| { e.run_effect(103230, |_| {}, &[("target", vcell(foe))]).unwrap(); });
        before - e.cells[foe].hp_now
    };
    let (s1, s2, d1, s3) = (shot(&mut e, sniper), shot(&mut e, sniper), shot(&mut e, detective), shot(&mut e, sniper));
    // attack 10: base 12, +3 per earlier Tracking Shot of the team
    assert_eq!([s1, s2, d1, s3], [12.0, 15.0, 18.0, 21.0]);
}

// Tutorial level 1 (Cfg_NewerLevel playerHandNumInit 1): the first turn draws 1 card, every later turn the normal amount. Also: a
// played card's cost reaches the opponent's mana display (AttributeEvent ty 2 = MP, defcell = the team id).
#[test]
fn tutorial_level_one_draws() {
    let mut e = duel("tut", &[110001, 110003, 110004, 110002], &[110001, 110003, 110004, 110002], 2, true, EngineOpts::default());
    e.teams_a[0].mana_base = 3.0; e.teams_a[1].mana_base = 3.0;
    e.teams_a[0].first_draw = Some(1); e.teams_a[1].first_draw = Some(1); // what tutorialTeams sets for level 1
    e.start().unwrap();
    e.start_turn(0).unwrap();
    let t1 = e.teams_a[0].cards_now.len();
    e.end_turn(0).unwrap(); e.end_turn(1).unwrap();
    let t2 = e.teams_a[0].cards_now.len() - t1;
    let normal = { let n = num(&serde_json::Value::String(global_str("drawCardNumPerTurn"))); if n == 0.0 { 5.0 } else { n } } as usize;
    // the opponent plays a card: its cost goes out as a team MP attribute inside the perform
    e.end_turn(0).unwrap();
    e.teams_a[1].mana_now = 5.0;
    let b0 = cell_of(&e, 1, 0);
    let c = new_card(&mut e, "bc", 100230, 1, Some(b0));
    e.teams_a[1].cards_now = vec![c];
    e.take_events();
    e.use_card(1, "bc", "B_2").unwrap();
    let mp = e.take_events().into_iter().find(|v| v.ty == "AttributeEvent" && v.body.gi("ty") == 2 && v.body.gs("defcell") == "B");
    assert_eq!((t1, t2), (1, normal), "turn 1 drew {t1}, turn 2 drew {t2}");
    let mp = mp.expect("opponent MP attribute");
    assert!(mp.body.gf("fvalue") == 4.0 && mp.body.gf("fvalueshow") == -1.0, "opponent MP attribute {:?}", mp.body);
}

// Tutorial levels can only be won: the protected team's heroes never drop below 1 HP (Engine opts.protect); the NPC can die.
#[test]
fn tutorial_protects_the_player() {
    let mut e = Engine::new("t", EngineOpts { seed: Some(1), level_id: Some(1), protect: Some("1000015".into()), ..Default::default() });
    team(&mut e, 0, "1000015", false, &[110001]);
    team(&mut e, 1, "9001", true, &[110081]);
    e.start().unwrap();
    e.start_turn(0).unwrap();
    let (p, n) = (cell_of(&e, 0, 0), cell_of(&e, 1, 0));
    e.with_ctx(ctx(0, None, None, None), |e| { e.damage(0.0, p, 99999.0, "all", "all").unwrap(); e.damage(0.0, n, 99999.0, "all", "all").unwrap(); });
    assert!(e.cells[p].hp_now == 1.0 && e.cells[n].hp_now == 0.0 && e.over == Some(0), "player hp {}, npc hp {}, over {:?}", e.cells[p].hp_now, e.cells[n].hp_now, e.over);
}
