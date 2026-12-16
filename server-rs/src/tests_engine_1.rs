//! Ports of server/tools/test_ai_ease.ts, test_aoe_block.ts, test_block_burn.ts.
use crate::battle::new_card;
use crate::battle_engine::*;
use crate::cfg::table;
use crate::jx::*;
use crate::script::{num as vnum, Obj};
use crate::tests_common::*;

// AI ease: the 2.1 weights of most attacking cards drop to 0 once the opposing team's average HP is below 25-75%, so the AI never
// finished anyone. Off (aiEase 0) in every battle but the tutorial: no card may lose its weight however low the enemy is.
fn ease_weight(ai_ease: Option<f64>, hp_rate: f64, card_id: i64) -> f64 {
    let mut e = duel("ease", &[110015, 110001, 110002, 110003], &[110001, 110002, 110003, 110004], 1, false, EngineOpts { ai_ease, ..Default::default() });
    e.start().unwrap();
    for c in e.teams_a[1].cells.clone() { e.cells[c].hp_now = (e.hp_max(c) * hp_rate).floor(); }
    let owner = e.teams_a[0].cells[0];
    let card = new_card(&mut e, "silver", card_id, 0, Some(owner)); // Silver Holy Bullet: "skill card, attack, difficulty lowered" (< 50%)
    let mut hand = vec![card];
    for i in 0..6 { hand.push(new_card(&mut e, &format!("pad{i}"), 101530, 0, Some(owner))); } // above aiCardNumLeft
    e.teams_a[0].cards_now = hand;
    let src = e.card_cfg(card).gs("AIWeight").to_string();
    let w = vnum(&e.eval_for(&src, card));
    if w.is_nan() { 0.0 } else { w }
}

#[test]
fn ai_ease_only_in_the_tutorial() {
    let std40 = ease_weight(None, 0.4, 101550);
    let off40 = ease_weight(Some(0.0), 0.4, 101550);
    let off5 = ease_weight(Some(0.0), 0.05, 101550);
    assert_eq!(std40, 0.0, "as shipped (tutorial), enemy at 40%: weight {std40} (eases off, want 0)");
    assert!(off40 > 0.0, "ease off, enemy at 40%: weight {off40}");
    assert!(off5 > 0.0, "ease off, enemy at 5%: weight {off5}");
    // every card whose script has the rule: with the ease off, its weight against an almost dead team is what it is against a healthy one
    let re = regex::Regex::new(r"totalHpRate\s*<").unwrap();
    let eased: Vec<i64> = table("Cfg_SkillDefine_Json").as_object().unwrap().iter().filter(|(_, r)| re.is_match(&r.gs("AIWeight"))).map(|(k, _)| k.parse().unwrap()).collect();
    let lost: Vec<i64> = eased.iter().copied().filter(|id| ease_weight(Some(0.0), 1.0, *id) > 0.0 && ease_weight(Some(0.0), 0.05, *id) <= 0.0).collect();
    assert!(eased.len() > 300, "{} cards with the rule", eased.len());
    assert!(lost.is_empty(), "{} cards still lose their weight on a weak enemy: {:?}", lost.len(), &lost[..lost.len().min(8)]);
}

// Area damage (Lightning Scroll 100450, damageCal kind 1) hits Block and Shield like single-target damage: a target with Block
// (state 8) takes no damage and loses the Block; a target with a Shield loses Shield first.
#[test]
fn area_damage_respects_block() {
    let mut e = duel("aoe", &[110004], &[110001, 110003], 1, true, EngineOpts::default());
    e.start().unwrap();
    let (mage, blocked, open) = (cell_of(&e, 0, 0), cell_of(&e, 1, 0), cell_of(&e, 1, 1));
    e.add_state(Obj::Cell(blocked), 8, 1.0, vec![]).unwrap();
    let hp = [e.cells[blocked].hp_now, e.cells[open].hp_now];
    let card = new_card(&mut e, "lightning", 100450, 0, Some(mage));
    e.with_ctx(ctx(0, Some(mage), Some(card), None), |e| { e.run_effect(100450, |_| {}, &[]).unwrap(); });
    let has_block = e.cells[blocked].states.iter().any(|s| e.states[*s].cfg.gi("state_id") == 8);
    assert_eq!(e.cells[blocked].hp_now, hp[0], "blocked target took damage");
    assert!(!has_block, "Block was not used up");
    assert!(e.cells[open].hp_now < hp[1], "the open target took no damage");
}

// A blocked hit still burns and still gives the target hit energy (Volcanic Hammer 101130 on a hero with Block: HP stays, Burn is
// applied, energy 26 -> 32 = 10 x 50 / max HP).
#[test]
fn blocked_hit_still_burns_and_gives_energy() {
    for guard in ["Block", "Shield", "none"] {
        let mut e = duel("blockburn", &[110011, 110002, 110003, 110004], &[110001, 110002, 110004, 110006], 3, false, EngineOpts::default()); // 110011 has Volcanic Hammer
        e.start().unwrap();
        e.start_turn(0).unwrap();
        let front = cell_of(&e, 1, 0);
        if guard == "Block" { e.add_state(Obj::Cell(front), 8, 1.0, vec![]).unwrap(); }
        if guard == "Shield" { e.add_state(Obj::Cell(front), 19, 1.0, vec![entry("LE18", 50.0, false)]).unwrap(); }
        e.cells[front].anger = 0.0;
        let hp0 = e.cells[front].hp_now;
        let owner = cell_of(&e, 0, 0);
        let card = e.create_card(&vcell(owner), 101130);
        e.teams_a[0].cards_now = vec![card];
        e.teams_a[0].mana_now = 10.0;
        let uid = e.cards[card].uid.clone();
        let cid = e.cells[front].cellid.clone();
        e.use_card(0, &uid, &cid).unwrap();
        let burn = state_seq_sum(&e, front, 15);
        let want_energy = (10.0 * 50.0 / e.hp_max(front)).floor();
        let hp_want = if guard == "none" { hp0 - 10.0 } else { hp0 };
        assert_eq!(e.cells[front].hp_now, hp_want, "{guard}: HP");
        assert_eq!(burn, 10.0, "{guard}: Burn");
        assert_eq!(e.cells[front].anger, want_energy, "{guard}: energy");
    }
}
