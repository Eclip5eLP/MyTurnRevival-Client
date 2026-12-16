//! Ports of server/tools/test_evil_sacrifice.ts, test_ex_replace.ts, test_extra_attack.ts, test_fatigue.ts, test_fire_zero.ts,
//! test_flat_packages.ts, test_frost.ts.
use crate::battle::{mask_for, new_card};
use crate::battle_engine::*;
use crate::cfg::{row, table};
use crate::jx::*;
use crate::script::{Obj, V};
use crate::tests_common::*;
use serde_json::{json, Value};

fn ent(k: &str, v: f64) -> Vec<StateEntry> { vec![StateEntry { key: k.into(), value: v, per_stack: false }] }

// Evil Sacrifice (item 109952, script 2995201): "Sacrifice an ally" kills it through a Shield and Block; on-death effects still fire;
// with one ally left it is not sacrificed. Also: Player.cards carries maxStar (the hero details' Switch view art unlock reads it).
fn sacrifice(allies: usize) -> (Engine, usize, usize) {
    let mut e = duel("es", &[110003, 110010, 110004][..allies], &[110006], 1, true, EngineOpts::default());
    set_hp(&mut e, 200.0);
    e.start().unwrap();
    let target = cell_of(&e, 0, 0);
    e.add_state(Obj::Cell(target), 19, 1.0, ent("LE18", 999.0)).unwrap(); // Shield 999
    e.add_state(Obj::Cell(target), 8, 1.0, vec![]).unwrap(); // Block
    if allies > 1 { e.add_state(Obj::Cell(target), 234, 1.0, vec![]).unwrap(); } // Finale: on death, the other allies gain Attack
    let card = new_card(&mut e, "es", 109952, 0, None);
    let eff = row("Cfg_SkillDefine_Json", 109952).gi("inst_effect");
    e.with_ctx(ctx(0, None, Some(card), Some(target)), |e| { e.run_effect(eff, |_| {}, &[("target", vcell(target))]).unwrap(); });
    let foe = cell_of(&e, 1, 0);
    (e, target, foe)
}
#[test]
fn evil_sacrifice_kills_through_shield_and_block() {
    let (e, target, foe) = sacrifice(3);
    assert_eq!(e.cells[target].hp_now, 0.0, "a Shielded, Blocking ally survived");
    assert!(has_state(&e, foe, 104651), "the enemy is not Cursed");
    let (e, target, _) = sacrifice(1);
    assert!(e.cells[target].hp_now > 0.0, "the only surviving ally was sacrificed");
}
#[test]
fn player_cards_carry_max_star() {
    let mut p = json!({ "cards": { "110003": { "star": 512, "standardWinCount": 400, "rankingWinCount": 112 } }, "cardStarFix": 1, "roles": [], "equips": [], "items": [] });
    let m = crate::cards::cards_msg(&mut p);
    assert_eq!(m[0].gi("maxStar"), 512);
    let pr = crate::cards::profile_cards_msg(&mut p);
    assert_eq!(pr[0].gi("maxStar"), 512);
}

// replaceEXskill check: hero 110023 with talent 110023003 plays skill 102331 (pick an enemy hero's card -> copy that hero's EX).
fn ex_of(hero: i64) -> Option<i64> {
    row("Cfg_Hero_Json", hero).gs("skills").split(';').filter_map(|s| s.parse::<i64>().ok()).find(|s| row("Cfg_SkillDefine_Json", *s).gi("skill_type") == 3)
}
#[test]
fn ex_replace_copies_the_picked_heros_ex() {
    let mut e = duel("ex", &[110023, 110001, 110003, 110004], &[110006, 110010, 110004, 110011], 7, true, EngineOpts::default());
    let c0 = e.teams_a[0].cells[0];
    e.cells[c0].talent = 110023003;
    for t in 0..2 {
        for c in e.teams_a[t].cells.clone() {
            let tal = e.cells[c].talent;
            let list = { let s = if tal != 0 { row("Cfg_HeroTalent_Json", tal).gs("skill").to_string() } else { String::new() }; if s.is_empty() { row("Cfg_Hero_Json", e.cells[c].hero_id).gs("skills").to_string() } else { s } };
            if let Some(ex) = list.split(';').filter_map(|s| s.parse::<i64>().ok()).find(|s| row("Cfg_SkillDefine_Json", *s).gi("skill_type") == 3) {
                let uid = format!("skillex{}", e.cells[c].cellid);
                let k = new_card(&mut e, &uid, ex, t, Some(c));
                e.teams_a[t].bigskills.push(k);
            }
        }
    }
    e.start().unwrap();
    e.start_turn(0).unwrap();
    e.take_events();
    let mine = |e: &Engine| e.teams_a[0].bigskills.iter().copied().find(|k| e.cards[*k].owner_cell == Some(c0)).map(|k| e.cards[k].skill_id).unwrap();
    let before = mine(&e);
    let card = e.create_card(&vcell(c0), 102331);
    e.teams_a[0].cards_now.push(card);
    e.teams_a[0].mana_now = 10.0;
    let uid = e.cards[card].uid.clone();
    e.use_card(0, &uid, "").unwrap();
    assert!(e.pending_choice.is_some(), "no pending choice");
    let pick = e.teams_a[0].select_lib1[0];
    let (pick_uid, pick_skill) = (e.cards[pick].uid.clone(), e.cards[pick].skill_id);
    e.choose(0, &[pick_uid.clone()]);
    let after = mine(&e);
    let want = ex_of(row("Cfg_SkillDefine_Json", pick_skill).gi("owner"));
    let all = e.take_events();
    // the other player's client resolves the face-down choice with ShowChooseOneEvent (the picked card), before its effect plays
    let one = all.iter().position(|x| x.ty == "ShowChooseOneEvent");
    let rep = all.iter().position(|x| x.ty == "ReplaceCardEvent");
    let one_ok = one.map(|i| all[i].body.gs("teamid") == "A" && all[i].body.ga("cards").first().map(|c| c.gs("uid")) == Some(pick_uid.as_str()) && Some(i) < rep).unwrap_or(false);
    assert!(one_ok, "ShowChooseOneEvent before the effect, with the picked card");
    assert_eq!(Some(after), want, "EX before {before}, after {after}");
    assert_ne!(after, before);
}

// Skills that "also count as an Attack card" (skill_type_extra 1, e.g. Divine Verdict 104240) fire the attack triggers: Crystal
// Pickaxe (109988) puts card 1008 into the hand. Every card whose text says it counts as an Attack card has the flag.
#[test]
fn extra_attack_cards_trigger_attack_gear() {
    for (skill, label) in [(104240, "Divine Verdict"), (100110, "Attack")] {
        let mut e = duel("xatk", &[110042, 110001, 110003, 110004], &[110006, 110002, 110004, 110011], 2, false, EngineOpts::default());
        e.start().unwrap();
        e.start_turn(0).unwrap();
        let hero = cell_of(&e, 0, 0);
        let gear = e.create_card(&vcell(hero), 109988); // equip the pickaxe on the card's hero
        e.teams_a[0].cards_now.push(gear);
        e.teams_a[0].mana_now = 10.0;
        let (guid, hid) = (e.cards[gear].uid.clone(), e.cells[hero].cellid.clone());
        e.use_card(0, &guid, &hid).unwrap();
        let c = e.create_card(&vcell(hero), skill);
        e.teams_a[0].cards_now = vec![c];
        let (cuid, fid) = (e.cards[c].uid.clone(), e.cells[cell_of(&e, 1, 0)].cellid.clone());
        e.use_card(0, &cuid, &fid).unwrap();
        assert!(e.teams_a[0].cards_now.iter().any(|k| e.cards[*k].skill_id == 1008), "{label} triggers Crystal Pickaxe");
    }
}
#[test]
fn texts_that_say_attack_card_are_flagged() {
    let tags = regex::Regex::new(r"<[^>]+>").unwrap();
    let says = regex::Regex::new(r"(?i)as an? attack card").unwrap();
    let txt = |k: &Value| tags.replace_all(&text(row("Cfg_Language_Json", text(k)).g("en")), "").to_string();
    let bad: Vec<String> = table("Cfg_SkillDefine_Json").as_object().unwrap().iter()
        .filter(|(id, r)| says.is_match(&format!("{} {}", txt(r.g("skillDesc_language")), txt(r.g("skillDesc_extra_language")))) && r.gi("skill_type_extra") != 1 && id.as_str() != "104641")
        .map(|(id, _)| id.clone()).collect();
    assert!(bad.is_empty(), "texts \"counts as an Attack card\" not flagged: {bad:?}");
}

// Fatigue (state 28, LE14_0, put on a HERO by the scripts: "Skill and Gear cards cost +1") must cost what the card shows.
#[test]
fn fatigue_costs_what_the_card_shows() {
    let mut e = duel("fatigue", &[110010, 110001, 110003, 110004], &[110006, 110002, 110004, 110011], 4, false, EngineOpts::default());
    e.start().unwrap();
    e.start_turn(0).unwrap();
    let (hero, ally) = (cell_of(&e, 0, 0), cell_of(&e, 0, 1));
    let skill = e.create_card(&vcell(hero), 101030); // a skill card (Restorative Spell, 2)
    let attack = e.create_card(&vcell(hero), 100110);
    let other = e.create_card(&vcell(ally), 100210); // another hero's card: unaffected
    let base = [e.card_mp(skill), e.card_mp(attack), e.card_mp(other)];
    e.add_state(Obj::Cell(hero), 28, 1.0, vec![]).unwrap(); // Fatigue on the hero, as the scripts install it
    let now = [e.card_mp(skill), e.card_mp(attack), e.card_mp(other)];
    e.teams_a[0].cards_now = vec![skill];
    e.teams_a[0].mana_now = 10.0;
    let (uid, cid) = (e.cards[skill].uid.clone(), e.cells[ally].cellid.clone());
    e.use_card(0, &uid, &cid).unwrap();
    assert_eq!(now[0], base[0] + 1.0, "skill card cost with Fatigue");
    assert_eq!(now[1], base[1], "attack card unchanged (Fatigue: Skill and Gear only)");
    assert_eq!(now[2], base[2], "another hero's card unchanged");
    assert_eq!(e.teams_a[0].mana_now, 10.0 - now[0], "playing it charges the Fatigue cost");
}

// Fire (state 15) with value 0 (a fully shielded hit) adds no state and keeps an existing Fire; stacks taken to 0 end a state.
#[test]
fn fire_with_zero_value() {
    let mut e = duel("f", &[110001, 110001], &[110001], 1, true, EngineOpts::default());
    let (c, c2) = (cell_of(&e, 0, 0), cell_of(&e, 0, 1));
    let fire = |e: &Engine, c: usize| -> Vec<f64> { e.cells[c].states.iter().map(|s| &e.states[*s]).filter(|s| s.cfg_id == 15).map(|s| s.seq.first().map(|x| x.value).unwrap_or(0.0)).collect() };
    e.add_state(Obj::Cell(c), 15, 1.0, ent("LEX", 7.0)).unwrap();
    let a = fire(&e, c);
    e.add_state(Obj::Cell(c), 15, 1.0, ent("LEX", 0.0)).unwrap();
    let z = fire(&e, c);
    e.add_state(Obj::Cell(c), 11, 2.0, vec![]).unwrap();
    e.add_state(Obj::Cell(c), 11, -2.0, vec![]).unwrap();
    assert_eq!(a, vec![7.0]);
    assert_eq!(z, vec![7.0], "a 0 hit keeps the Fire");
    assert!(!has_state(&e, c, 11), "state 11 after -2");
    e.add_state(Obj::Cell(c2), 15, 1.0, ent("LEX", 0.0)).unwrap(); // a fresh hero hit for 0 gets no Fire at all
    assert!(!has_state(&e, c2, 15));
}

// The client freezes when a show package starts inside another one that is not part of a card being played; battles never send that.
fn ev(ty: &str, body: Value) -> Ev { Ev { ty: ty.into(), body } }
fn s(uid: i64, skill: &str) -> Ev { ev("ShowPkgStartFragment", json!({ "uid": uid, "skillid": skill })) }
fn en(uid: i64, skill: &str) -> Ev { ev("ShowPkgEndFragment", json!({ "uid": uid, "skillid": skill })) }
fn ids(l: &[Ev]) -> String {
    let re = regex::Regex::new(r"ShowPkg|Fragment|Event").unwrap();
    l.iter().map(|x| format!("{}{}", re.replace_all(&x.ty, ""), x.body.g("uid").as_i64().map(|u| u.to_string()).unwrap_or_default())).collect::<Vec<_>>().join(" ")
}
#[test]
fn flat_packages_flattens_nested_show_packages() {
    let a = flat_packages(vec![s(1, "a"), ev("AttributeEvent", json!({})), s(2, "a"), ev("AttributeEvent", json!({})), en(2, "a"), s(3, "b"), en(3, "b"), en(1, "a"), s(4, "a"), en(4, "a")]);
    assert_eq!(ids(&a), "Start1 Attribute Attribute End1 Start4 End4");
    let b = flat_packages(vec![ev("SkillStartFragment", json!({ "skuid": "a" })), s(1, "a"), s(2, "a"), en(2, "a"), en(1, "a"), ev("SkillEndFragment", json!({ "skuid": "a" })), s(3, "a"), s(5, "a"), en(5, "a"), en(3, "a")]);
    assert_eq!(ids(&b), "SkillStart Start1 Start2 End2 End1 SkillEnd Start3 End3");
}
#[test]
fn choose_events_are_masked_for_the_other_player() {
    let show = |kind: i64| ev("ShowChooseCardEvent", json!({ "teamid": "1", "ty": 1, "kind": kind, "cards": [] }));
    let ty = |kind: i64, team: &str, watcher: bool| mask_for(&[show(kind)], team, watcher)[0].body.gi("ty");
    // the other player sees kind 2 as played, the chooser keeps ty 1
    assert_eq!([ty(2, "2", false), ty(1, "2", false), ty(2, "1", false), ty(2, "2", true)], [2, 1, 1, 2]);
}

// Frost goes on the target: a single-Frost card effect (100330) from A's hero at B's hero puts Frost (11) on B, nothing on A.
#[test]
fn frost_goes_on_the_target() {
    let mut e = duel("frost", &[110001], &[110001], 1, true, EngineOpts::default());
    let (ca, cb) = (cell_of(&e, 0, 0), cell_of(&e, 1, 0));
    e.with_ctx(ctx(0, Some(ca), None, Some(cb)), |e| { e.run_effect(100330, |_| {}, &[("target", V::Obj(Obj::Cell(cb)))]).unwrap(); });
    assert!(has_state(&e, cb, 11) && !has_state(&e, ca, 11));
}
