//! Ports of server/tools/test_undirect.ts and test_engine_rules.ts (test_unreleased_gear.ts is a soak report, ported as a smoke run).
use crate::battle::new_card;
use crate::battle_engine::*;
use crate::cfg::table;
use crate::jx::*;
use crate::script::Obj;
use crate::tests_common::*;

fn modv(k: &str, v: f64) -> Vec<StateEntry> { vec![StateEntry { key: k.into(), value: v, per_stack: false }] }

// unDirectUse cards (Vault Key 109971, "Hold: turns into a random Gear card") can't be played and the AI never picks them.
#[test]
fn undirect_cards_cannot_be_played() {
    let mut e = duel("undirect", &[110010, 110001, 110003, 110004], &[110006, 110002, 110004, 110011], 3, true, EngineOpts::default());
    e.start().unwrap();
    e.start_turn(0).unwrap();
    let h = cell_of(&e, 0, 0);
    let key = e.create_card(&vcell(h), 109971);
    e.teams_a[0].cards_now = vec![key];
    e.teams_a[0].mana_now = 10.0;
    assert!(e.ai_pick(0).map(|(k, _)| k) != Some(key), "the AI does not pick the Vault Key");
    let uid = e.cards[key].uid.clone();
    assert_ne!(e.use_card(0, &uid, "").unwrap(), 0, "playing it is refused");
    assert!(e.teams_a[0].cards_now.contains(&key) && e.teams_a[0].mana_now == 10.0, "it stays in the hand, mana kept");
}

// The transformed key: the client computes the cost from BCard.mp (its base) plus the card's cost states; that must equal what the
// server charges.
#[test]
fn transformed_vault_key_costs_what_the_client_computes() {
    let (mut agree, mut tried) = (0, 0);
    for seed in 1..=40 {
        let mut e = duel("undirect2", &[110010, 110001, 110003, 110004], &[110006, 110002, 110004, 110011], seed, true, EngineOpts::default());
        e.start().unwrap();
        e.start_turn(0).unwrap();
        let h = cell_of(&e, 0, 0);
        e.teams_a[0].cards_now = vec![];
        let k = e.create_card(&vcell(h), 109971);
        let atk = e.create_card(&vcell(h), 100110);
        e.teams_a[0].cards_now.extend([k, atk]);
        e.teams_a[0].mana_now = 10.0;
        e.take_events();
        let (u, f) = (e.cards[atk].uid.clone(), e.cells[cell_of(&e, 1, 0)].cellid.clone());
        e.use_card(0, &u, &f).unwrap();
        let Some(rep) = e.take_events().into_iter().find(|x| x.ty == "ReplaceCardEvent") else { continue };
        tried += 1;
        let nc = rep.body.g("newcard");
        let md: f64 = nc.ga("states").iter().map(|st| {
            let (types, vals) = (st.ga("seqtype"), st.ga("seqvalue"));
            let stack = { let n = st.gf("nowstack"); if n == 0.0 { 1.0 } else { n } };
            types.iter().enumerate().map(|(i, key)| if matches!(text(key).as_str(), "LE13_0" | "LE13_8") { num(&vals[i]) * stack } else { 0.0 }).sum::<f64>()
        }).sum();
        let kuid = e.cards[k].uid.clone();
        let now = e.teams_a[0].cards_now.iter().copied().find(|c| e.cards[*c].uid == kuid).unwrap();
        let server = e.card_mp(now);
        if (nc.gf("mp") + md).max(0.0) == server { agree += 1; } else { eprintln!("  seed {seed}: card {} mp {} + states {md} != server {server}", nc.gi("cardid"), nc.gf("mp")); }
    }
    assert!(tried > 0 && agree == tried, "transformed Vault Key: client cost = server cost ({agree}/{tried})");
}

// ---- engine rules (audit 2026-11-29) ----------------------------------------------------------------------------------------
struct Rules { e: Engine, a: usize, h30: usize, h1: usize, h3: usize, foe: usize, foe2: usize }
fn rules(opts: EngineOpts) -> Rules {
    let mut e = duel("rules", &[110030, 110001, 110003], &[110004, 110002], 1, true, opts);
    set_hp(&mut e, 500.0);
    e.start().unwrap();
    let (h30, h1, h3, foe, foe2) = (cell_of(&e, 0, 0), cell_of(&e, 0, 1), cell_of(&e, 0, 2), cell_of(&e, 1, 0), cell_of(&e, 1, 1));
    Rules { e, a: 0, h30, h1, h3, foe, foe2 }
}
fn hit(e: &mut Engine, atk: usize, card: Option<usize>, target: usize, v: f64, flags: &str, stages: &str) -> f64 {
    let t = e.cells[atk].team;
    e.with_ctx(ctx(t, Some(atk), card, Some(target)), |e| e.damage(0.0, target, v, flags, stages).unwrap())[0]
}

#[test]
fn rush_doubles_the_first_card() {
    let mut s = rules(EngineOpts::default());
    let rush = new_card(&mut s.e, "rush1", 103030, s.a, Some(s.h30));
    assert_eq!(hit(&mut s.e, s.h30, Some(rush), s.foe, 10.0, "AF", "all"), 10.0, "Rush card without its mark");
    s.e.add_state(Obj::Card(rush), 17, 1.0, vec![]).unwrap();
    assert_eq!(hit(&mut s.e, s.h30, Some(rush), s.foe, 10.0, "AF", "all"), 20.0, "Rush card with its mark (first card)");
}
#[test]
fn modifiers_follow_the_cards_type() {
    let mut s = rules(EngineOpts::default());
    s.e.add_state(Obj::Cell(s.h1), 40, 1.0, modv("LE5_1", 1.0)).unwrap(); // +100% for attack cards on the hero
    let atk = new_card(&mut s.e, "atk1", 100110, s.a, Some(s.h1));
    let skill = new_card(&mut s.e, "sk1", 100130, s.a, Some(s.h1));
    assert_eq!(hit(&mut s.e, s.h1, Some(atk), s.foe, 10.0, "AF", "all"), 20.0, "attack bonus on an attack card");
    assert_eq!(hit(&mut s.e, s.h1, Some(skill), s.foe, 10.0, "AF", "all"), 10.0, "attack bonus not on a skill card");
    let treated = new_card(&mut s.e, "ta1", 100340, s.a, Some(s.h3)); // a skill card that counts as an attack card
    s.e.add_state(Obj::Card(treated), 40, 1.0, modv("LE5_2", 1.0)).unwrap(); // the compensation 1018008 puts on it
    assert_eq!(hit(&mut s.e, s.h3, Some(treated), s.foe, 10.0, "AF", "all"), 20.0, "card-borne bonus counts");
}
#[test]
fn reduced_damage_rounds_down() {
    let mut s = rules(EngineOpts::default());
    s.e.add_state(Obj::Cell(s.foe), 40, 1.0, modv("LE7_0", -0.5)).unwrap();
    let c = new_card(&mut s.e, "r1", 100110, s.a, Some(s.h1));
    assert_eq!(hit(&mut s.e, s.h1, Some(c), s.foe, 25.0, "AF", "all"), 12.0, "halved 25 rounds down");
}
#[test]
fn fatigue_raises_skill_and_gear_costs_only() {
    let mut s = rules(EngineOpts::default());
    let atk = new_card(&mut s.e, "f1", 100110, s.a, Some(s.h1));
    let skill = new_card(&mut s.e, "f2", 100130, s.a, Some(s.h1));
    let before = [s.e.card_mp(atk), s.e.card_mp(skill)];
    s.e.add_state(Obj::Team(s.a), 28, 1.0, vec![]).unwrap();
    let after = [s.e.card_mp(atk), s.e.card_mp(skill)];
    assert!(after[0] == before[0] && after[1] == before[1] + 1.0, "Fatigue: attack {before:?} -> {after:?}");
}
#[test]
fn a_fallen_heros_states_stop_triggering_until_revive() {
    let mut s = rules(EngineOpts::default());
    s.e.add_state(Obj::Cell(s.h1), 209, 1.0, vec![]).unwrap(); // a talent state (turnEnd -> 209), kept through death, not flagged ownerDeadValid
    s.e.effect_log.clear();
    hit(&mut s.e, s.foe, None, s.h1, 9999.0, "A", "E");
    assert!(s.e.cells[s.h1].hp_now <= 0.0 && s.e.fallen.contains(&s.h1), "hero fell");
    assert!(s.e.effect_log.contains(&1010), "death script 1010 ran (flagged)");
    s.e.effect_log.clear();
    let a = s.a;
    s.e.with_ctx(ctx(a, None, None, None), |e| { e.fire("turnEnd", &[Obj::Cell(s.h1)], FireOpts::default()).unwrap(); });
    assert!(!s.e.effect_log.contains(&209), "fallen hero's talent did not trigger");
    s.e.revive(s.h1).unwrap();
    s.e.with_ctx(ctx(a, None, None, None), |e| { e.fire("turnEnd", &[Obj::Cell(s.h1)], FireOpts::default()).unwrap(); });
    assert!(s.e.effect_log.contains(&209), "after revive it triggers again");
}
#[test]
fn trial_battles_start_with_full_mana() {
    let mut s = rules(EngineOpts { btl_model: Some("Trial".into()), ..Default::default() });
    s.e.start_turn(0).unwrap();
    assert!(s.e.mana_max(0) == 10.0 && s.e.teams_a[0].mana_now == 10.0, "Trial start: mana {}/{}", s.e.teams_a[0].mana_now, s.e.mana_max(0));
    let mut n = rules(EngineOpts::default());
    n.e.start_turn(0).unwrap();
    assert!(n.e.mana_max(0) < 10.0, "Normal start: mana max {}", n.e.mana_max(0));
}
#[test]
fn frosts_doubling_is_the_cards_own_hit_only() {
    let mut s = rules(EngineOpts::default());
    let frost = new_card(&mut s.e, "fr1", 100330, s.a, Some(s.h3));
    s.e.add_state(Obj::Cell(s.foe), 11, 1.0, vec![]).unwrap();
    hit(&mut s.e, s.h3, Some(frost), s.foe, 10.0, "AF", "all");
    s.e.add_state(Obj::Cell(s.foe), 11, 1.0, vec![]).unwrap();
    let counter = hit(&mut s.e, s.foe2, Some(frost), s.foe, 10.0, "AF", "all"); // a hit by another hero while the Frost card is the current skill
    assert_eq!(counter, 10.0, "another hero's hit during the Frost card is not doubled");
}
#[test]
fn counters_answer_active_hits_once() {
    let mut s = rules(EngineOpts::default());
    s.e.add_state(Obj::Cell(s.h1), 52, 1.0, modv("LEX", 7.0)).unwrap();
    s.e.add_state(Obj::Cell(s.foe), 52, 1.0, modv("LEX", 7.0)).unwrap();
    let card = new_card(&mut s.e, "c1", 100110, 1, Some(s.foe));
    let hp = [s.e.cells[s.h1].hp_now, s.e.cells[s.foe].hp_now];
    hit(&mut s.e, s.foe, Some(card), s.h1, 10.0, "AF", "all");
    assert!(hp[0] - s.e.cells[s.h1].hp_now == 10.0 && hp[1] - s.e.cells[s.foe].hp_now == 7.0, "one counter, no chain");
    let hp2 = s.e.cells[s.foe].hp_now;
    hit(&mut s.e, s.h1, None, s.foe, 5.0, "AC", "DEF"); // delayed damage on a hero with Counter: no counter
    assert!(hp2 - s.e.cells[s.foe].hp_now == 5.0 && s.e.cells[s.h1].hp_now == hp[0] - 10.0, "delayed damage is not countered");
}
#[test]
fn dragon_cleaver_delay_is_one_and_a_half_times_the_hit() {
    let mut s = rules(EngineOpts::default());
    s.e.add_state(Obj::Cell(s.h1), 109993, 1.0, vec![]).unwrap();
    s.e.add_state(Obj::Cell(s.foe), 19, 1.0, modv("LE18", 999.0)).unwrap();
    s.e.add_state(Obj::Cell(s.foe2), 19, 1.0, modv("LE18", 999.0)).unwrap();
    let card = new_card(&mut s.e, "dc1", 100110, s.a, Some(s.h1));
    let (a, h1, foe) = (s.a, s.h1, s.foe);
    s.e.with_ctx(ctx(a, Some(h1), Some(card), Some(foe)), |e| { e.run_effect(100010, |_| {}, &[]).unwrap(); });
    let hit_by = |e: &Engine, c: usize| first_entry(e, c, 109944, "LEX");
    let target = [s.foe, s.foe2].into_iter().find(|c| hit_by(&s.e, *c) > 0.0);
    let ld = s.e.cells[s.h1].last_damage;
    assert!(target.is_some() && ld > 0.0 && hit_by(&s.e, target.unwrap()) == ld * 1.5, "Dragon Cleaver on a full Shield: Delay {:?} for a hit of {ld}", target.map(|t| hit_by(&s.e, t)));
}

// The gear released 2026-12-10 in real AI-vs-AI battles (soak): team A wears each piece on all four heroes; battles must end normally.
#[test]
fn released_gear_plays_out_in_ai_battles() {
    const GEAR: [i64; 6] = [109981, 109986, 109989, 109992, 109995, 109999];
    for gear in GEAR {
        for seed in 1..=3 {
            let mut e = duel(&format!("g{gear}_{seed}"), &[110003, 110010, 110021, 110005], &[110006, 110010, 110004, 110011], seed, false, EngineOpts::default());
            for c in e.teams_a[0].cells.clone() { e.cells[c].init_items = vec![gear]; }
            for c in e.teams_a[1].cells.clone() { e.cells[c].init_items = vec![109909]; }
            e.start().unwrap();
            e.start_turn(0).unwrap();
            let mut turns = 0;
            while e.over.is_none() && turns < 400 {
                let t = e.turn_team;
                for _ in 0..12 {
                    if e.over.is_some() { break; }
                    let Some((c, tg)) = e.ai_pick(t) else { break };
                    let (u, tid) = (e.cards[c].uid.clone(), tg.map(|x| e.cells[x].cellid.clone()).unwrap_or_default());
                    if e.use_card(t, &u, &tid).unwrap() != 0 { break; }
                }
                e.end_turn(t).unwrap();
                turns += 1;
            }
            assert!(e.over.is_some(), "gear {gear} seed {seed}: the battle did not end in 400 turns");
        }
    }
    let _ = table("Cfg_Hero_Json");
}
