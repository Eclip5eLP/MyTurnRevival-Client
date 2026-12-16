//! Ports of server/tools/test_replay.ts and test_boss.ts: battles played through `apply_act` and rebuilt from their action logs.
use crate::battle::make_cell;
use crate::battle_engine::*;
use crate::boss::*;
use crate::cfg::{global_ints, global_str, row, table};
use crate::jx::*;
use crate::replay::{apply_act, digest, InitState};
use serde_json::{json, Value};

fn team(e: &mut Engine, idx: usize, id: &str, npc: bool, heroes: &[i64], equips: &[i64]) {
    e.teams_a[idx] = BTeam::new(id, npc, id, 0);
    let mana = { let m = num(&Value::from(global_str("initMana"))); if m.is_nan() || m == 0.0 { 3.0 } else { m } };
    e.teams_a[idx].mana_base = mana;
    e.teams_a[idx].mana_now = mana;
    for (i, h) in heroes.iter().enumerate() {
        let c = make_cell(e, idx, i as i64 + 1, *h, 1, &format!("{id}_{h}"), 0, equips.get(i).copied().unwrap_or(0));
        e.cells[c].anger = 0.0;
    }
}

// Battle persistence check: play AI-vs-AI battles through apply_act (with a mulligan and the AI's own choices), then rebuild each one
// from its seed + action log and compare the state digest after every action.
fn lineups() -> Vec<(Vec<i64>, Vec<i64>)> {
    vec![
        (global_ints("initTeam"), global_ints("EquipsDefaultValue")),
        (vec![110006, 110010, 110004, 110011], vec![109972, 109909, 109916, 109923]),
        (vec![110002, 110005, 110008, 110012], vec![109913, 109975, 109916, 109909]),
    ]
}
fn replay_setup(seed: i64, la: usize, lb: usize) -> (Engine, InitState) {
    let ls = lineups();
    let mut e = Engine::new("replay", EngineOpts { seed: Some(seed), ..Default::default() });
    team(&mut e, 0, "A", true, &ls[la].0, &ls[la].1);
    team(&mut e, 1, "B", true, &ls[lb].0, &ls[lb].1);
    e.start().unwrap();
    let mut st = InitState::default();
    for t in e.teams.clone() { let h = e.deal_init(t, 5); st.inits.insert(t, h); }
    e.take_events();
    (e, st)
}

#[test]
fn battles_replay_identically_from_their_action_logs() {
    let mut bad = vec![];
    for seed in 1..=12i64 {
        let (la, lb) = ((seed % 3) as usize, ((seed + 1) % 3) as usize);
        let (mut live, mut st) = replay_setup(seed, la, lb);
        let mut acts: Vec<Value> = vec![];
        let mut marks: Vec<String> = vec![];
        let mut act = |e: &mut Engine, st: &InitState, mut a: Value| -> i64 {
            a["rng"] = json!(e.rng_state);
            acts.push(a.clone());
            let err = apply_act(e, st, &a);
            e.take_events();
            marks.push(digest(e));
            err
        };
        // mulligan: A swaps its first two cards, B keeps
        let first_two: Vec<String> = st.inits[&live.teams[0]].iter().take(2).map(|c| live.cards[*c].uid.clone()).collect();
        act(&mut live, &st, json!({ "op": "finishInit", "t": 0, "discard": first_two }));
        act(&mut live, &st, json!({ "op": "finishInit", "t": 1, "discard": [] }));
        st.inits.clear();
        act(&mut live, &st, json!({ "op": "startFight" }));
        for _ in 0..40 {
            if live.over.is_some() { break; }
            let t = live.turn_team;
            let ti = live.teams.iter().position(|x| *x == t).unwrap() as i64;
            for _ in 0..12 {
                if live.over.is_some() { break; }
                if live.pending_choice.as_ref().map(|p| p.team) == Some(t) { act(&mut live, &st, json!({ "op": "choose", "t": ti, "uids": [] })); }
                let Some((card, target)) = live.ai_pick(t) else { break }; // the AI may consume RNG here; replay restores rng per action
                let (uid, tgt) = (live.cards[card].uid.clone(), target.map(|c| live.cells[c].cellid.clone()).unwrap_or_default());
                if act(&mut live, &st, json!({ "op": "useCard", "t": ti, "uid": uid, "target": tgt })) != 0 { break; }
            }
            if live.over.is_none() { act(&mut live, &st, json!({ "op": "endTurn", "t": ti })); }
        }
        // round-trip through JSON like the stored file
        let stored: Vec<Value> = serde_json::from_str(&serde_json::to_string(&acts).unwrap()).unwrap();
        let (mut re, mut rst) = replay_setup(seed, la, lb);
        let mut first: Option<usize> = None;
        for (i, a) in stored.iter().enumerate() {
            if a.gs("op") == "startFight" { rst.inits.clear(); }
            re.rng_state = a.gi("rng") as i32;
            apply_act(&mut re, &rst, a);
            re.take_events();
            if first.is_none() && digest(&re) != marks[i] { first = Some(i); }
        }
        let winner = live.over.map(|o| live.teams_a[o].teamid.clone()).unwrap_or_else(|| "-".into());
        eprintln!("seed {seed}: {} actions, winner {winner}, replay {}", acts.len(), if first.is_none() { "identical".into() } else { format!("DIVERGES at action {}", first.unwrap()) });
        if let Some(i) = first { bad.push(format!("seed {seed} at action {i} ({})", stored[i].gs("op"))); }
    }
    assert!(bad.is_empty(), "battles diverged: {bad:?}");
}

// Boss battle (boss.rs): AI-played decks against the boss, straight through the engine: it can't die, the fight ends after 10 player
// turns or a wipe, the score adds up, Stun doesn't stick, and a battle replays identically.
fn boss_setup(id: &str, npc: &Value, seed: i64) -> Engine {
    let mut e = Engine::new("boss", EngineOpts { seed: Some(seed), ai_ease: Some(0.0), ..Default::default() });
    let mana = 3.0;
    e.teams_a[0] = BTeam::new("A", false, "A", 0);
    for i in 0..4 {
        let h = npc.gi(&format!("heroId{i}"));
        let lv = { let l = npc.gi(&format!("heroLv{i}")); if l != 0 { l } else { 1 } };
        let c = make_cell(&mut e, 0, i + 1, h, lv, &format!("A_{h}"), 0, npc.gi(&format!("equip{i}")));
        e.cells[c].hp_base = e.cells[c].hp_base; // level row or level 1, like the TS helper
    }
    let items: Vec<i64> = ["prop1", "prop2"].iter().map(|k| row("Cfg_Item_Json", npc.g(k).clone().as_i64().unwrap_or(0)).gi("para1")).filter(|x| *x != 0).collect();
    e.teams_a[0].init_items = items;
    let brow = row("Cfg_ArenaNPC_Json", boss_def(id).unwrap().npc);
    e.teams_a[1] = BTeam::new(&brow.gt("id"), true, "boss", 0);
    make_cell(&mut e, 1, 2, brow.gi("heroId1"), 10, &format!("{}_{}", brow.gt("id"), brow.gi("heroId1")), 0, 0);
    for t in 0..2 {
        e.teams_a[t].mana_base = mana; e.teams_a[t].mana_now = mana;
        crate::battle::finish_team(&mut e, t); // EX cards
        e.teams_a[t].mana_base = mana; e.teams_a[t].mana_now = mana;
    }
    boss_teams(&mut e, id).unwrap();
    let (teamid, bo) = boss_opts(&e, None);
    e.opts.protect = Some(teamid);
    e.opts.boss = Some(bo);
    e.start().unwrap();
    e
}

#[test]
fn boss_fights_end_on_time_and_replay_identically() {
    let id = "bloodwitch";
    let runs = 60;
    let npcs: Vec<Value> = table("Cfg_ArenaNPC_Json").as_object().unwrap().values().filter(|r| r.gi("matchNpc") == 1 && r.gi("isPvpAI") == 1).cloned().collect();
    let mut bad: Vec<String> = vec![];
    let (mut survived, mut wiped_n) = (0, 0);
    for k in 0..runs {
        let npc = &npcs[(k * 7919) % npcs.len()];
        let mut e = boss_setup(id, npc, 1000 + k as i64);
        let mut acts: Vec<Value> = vec![];
        let st = InitState::default();
        let mut act = |e: &mut Engine, mut a: Value| -> i64 { a["rng"] = json!(e.rng_state); acts.push(a.clone()); let r = apply_act(e, &st, &a); e.take_events(); r };
        act(&mut e, json!({ "op": "startFight" }));
        let boss = e.teams_a[e.teams[1]].cells[0];
        for _ in 0..60 {
            if e.over.is_some() { break; }
            let t = e.turn_team;
            let ti = e.teams.iter().position(|x| *x == t).unwrap() as i64;
            if e.teams_a[t].is_npc {
                let ex = e.teams_a[t].cells.first().map(|c| e.cells[*c].anger >= e.cells[*c].anger_max).unwrap_or(false);
                let plan = boss_plan(id, e.round_idx + 1, ex, &e, t);
                act(&mut e, json!({ "op": "bossHand", "t": 1, "skills": plan }));
                for c in e.boss_cards.clone() {
                    if e.over.is_some() { break; }
                    let tgt = e.boss_target(c).map(|x| e.cells[x].cellid.clone()).unwrap_or_default();
                    let uid = e.cards[c].uid.clone();
                    act(&mut e, json!({ "op": "useCard", "t": 1, "uid": uid, "target": tgt }));
                }
            } else {
                if k == 0 { e.add_state(crate::script::Obj::Cell(boss), 3, 1.0, vec![]).unwrap(); }
                if crate::tests_common::has_state(&e, boss, 3) { bad.push("the boss is stunned".into()); }
                for _ in 0..25 {
                    if e.over.is_some() { break; }
                    if e.pending_choice.as_ref().map(|p| p.team) == Some(t) { act(&mut e, json!({ "op": "choose", "t": 0, "uids": [] })); continue; }
                    let Some((card, target)) = e.ai_pick(t) else { break };
                    let (uid, tgt) = (e.cards[card].uid.clone(), target.map(|c| e.cells[c].cellid.clone()).unwrap_or_default());
                    if act(&mut e, json!({ "op": "useCard", "t": 0, "uid": uid, "target": tgt })) != 0 { break; }
                }
            }
            if e.over.is_none() { act(&mut e, json!({ "op": "endTurn", "t": ti })); }
            if e.cells[boss].hp_now <= 0.0 { bad.push(format!("run {k}: the boss died")); }
        }
        if e.over.is_none() { bad.push(format!("run {k}: never ended")); }
        let wiped = e.over == Some(e.teams[1]);
        if wiped { wiped_n += 1; } else { survived += 1; }
        if !wiped && e.round_idx + 1 != boss_turns() { bad.push(format!("run {k}: ended in turn {}", e.round_idx + 1)); }
        if k < 10 {
            let mut r = boss_setup(id, npc, 1000 + k as i64);
            for a in &acts { r.rng_state = a.gi("rng") as i32; apply_act(&mut r, &st, a); r.take_events(); }
            if digest(&r) != digest(&e) || crate::battle_flow::boss_score(&r) != crate::battle_flow::boss_score(&e) { bad.push(format!("run {k}: the replay differs")); }
        }
    }
    eprintln!("{runs} runs: survived all turns {survived}, wiped {wiped_n}");
    assert!(bad.is_empty(), "{bad:?}");
}

// Battle TV (request1140): a battle record replays into an opening 1111 plus the event stream, which must encode.
// The TS tool replayed the newest saved record; here a record is played first (AI vs AI through apply_act) and saved like the server does.
#[test]
fn battle_tv_replays_a_saved_record() {
    let hs = [110001, 110002, 110003, 110004];
    let human = |uid: i64| json!({ "human": { "userId": uid, "nickname": "x", "avatar": 0, "playerLv": 1,
        "roles": hs.iter().map(|h| json!({ "roleuid": format!("{uid}_{h}"), "rolecfgid": h, "rolelv": 1, "skin": h * 10, "skins": [h * 10] })).collect::<Vec<_>>(), "equips": [],
        "lineups": [{ "itype": 1, "lineupId": 0, "used": 1, "name": "", "members": hs.iter().map(|h| json!({ "roleuid": format!("{uid}_{h}"), "equipId": 0, "talentId": 0 })).collect::<Vec<_>>(), "itemsid": [] }] } });
    let mut rec = json!({ "battleId": "tvtest_1", "battleType": 5, "seed": 7, "teams": [human(11), human(12)], "mulligan": false, "drawInit": 5, "actions": [], "lvStats": true });
    let b = crate::battle_flow::rebuild(rec.clone()).expect("rebuild");
    let mut acts: Vec<Value> = vec![];
    {
        let mut g = b.borrow_mut();
        let e = &mut g.engine;
        let st = InitState::default();
        let mut act = |e: &mut Engine, mut a: Value| -> i64 { a["rng"] = json!(e.rng_state); acts.push(a.clone()); let r = apply_act(e, &st, &a); e.take_events(); r };
        act(e, json!({ "op": "startFight" }));
        for _ in 0..30 {
            if e.over.is_some() { break; }
            let t = e.turn_team;
            let ti = e.teams.iter().position(|x| *x == t).unwrap() as i64;
            for _ in 0..12 {
                if e.over.is_some() { break; }
                if e.pending_choice.as_ref().map(|p| p.team) == Some(t) { act(e, json!({ "op": "choose", "t": ti, "uids": [] })); }
                let Some((card, target)) = e.ai_pick(t) else { break };
                let (uid, tgt) = (e.cards[card].uid.clone(), target.map(|c| e.cells[c].cellid.clone()).unwrap_or_default());
                if act(e, json!({ "op": "useCard", "t": ti, "uid": uid, "target": tgt })) != 0 { break; }
            }
            if e.over.is_none() { act(e, json!({ "op": "endTurn", "t": ti })); }
        }
    }
    rec["actions"] = Value::Array(acts.clone());
    let dir = crate::config::config().data_dir.join("battles").join("tv");
    std::fs::create_dir_all(&dir).unwrap();
    let file = dir.join("tvtest_1.json");
    std::fs::write(&file, rec.to_string()).unwrap();
    let tv = crate::battle_flow::tv_replay("tvtest_1");
    let _ = std::fs::remove_file(&file);
    let tv = tv.expect("tv replay");
    assert!(!tv.ga("srvevents").is_empty() && tv.g("rsp1111").ga("teams").len() == 2 && !tv.ga("showlogs").is_empty(), "{} actions -> {} events", acts.len(), tv.ga("srvevents").len());
    // the opening state and the event stream must encode as the real messages
    assert!(crate::proto::encode(&crate::proto::msg_type("response", 1111).unwrap(), tv.g("rsp1111")).is_ok(), "response1111 encodes");
    assert!(crate::proto::encode(&crate::proto::msg_type("response", 1112).unwrap(), &json!({ "srvevents": tv.g("srvevents") })).is_ok(), "response1112 encodes");
}
