//! Battle flow: start, mulligan, turn loop, AI, results, reconnects, matchmaking, restore from disk and Battle TV.
use crate::arena::{apply_result, new_arena_msg, ranking_msg, PEAK, RANKED, STANDARD};
use crate::battle::*;
use crate::battle_engine::*;
use crate::boss::*;
use crate::cards::{apply_card_stars, card_star, cards_msg, deck_card_ids, record_card_battle};
use crate::cfg::{global_ints, global_str, row, rows, table};
use crate::config::config;
use crate::economy::{match_crystals, ITEM_CRYSTAL};
use crate::game::*;
use crate::jx::*;
use crate::players::{add_item, load_player, save_player, ITEM_GOLD};
use crate::proto;
use crate::pstats::{is_friend_type, is_pwd_type, pstats_of, RECENT_MAX};
use crate::replay::{apply_act, InitState};
use crate::script::V;
use crate::tasks::{battle_end_progress, battle_task_progress, BattleEnd};
use crate::turnclock::*;
use crate::util::*;
use crate::{wgame, winfo, wwarn};
use crate::script::n0;
use serde_json::{json, Value};
use std::cell::RefCell;
use std::collections::{HashMap, HashSet};
use std::rc::Rc;

// ------------------------------------------------------------------------------------------------ small helpers
pub fn later(b: &Battle, ms: i64, f: impl FnOnce(&mut Battle) + 'static) -> Timer {
    let w = b.me.clone();
    set_timeout(ms.max(0) as u64, move || {
        if let Some(rc) = w.upgrade() {
            if let Ok(mut g) = rc.try_borrow_mut() { f(&mut g); }
        }
    })
}
pub fn set_slot(slot: &mut Option<Timer>, t: Timer) { if let Some(o) = slot.replace(t) { o.cancel(); } }
pub fn clear_slot(slot: &mut Option<Timer>) { if let Some(o) = slot.take() { o.cancel(); } }
fn sid(s: &S, other: &S) -> bool { Rc::ptr_eq(s, other) }
fn is_auto(b: &Battle, t: usize) -> bool { b.engine.teams_a[t].is_npc || config().autoplay }
pub fn team_of_user(b: &Battle, user_id: i64) -> Option<usize> { b.engine.teams.iter().copied().find(|t| b.meta[*t].user_id == user_id) }
fn env_i(name: &str, d: i64) -> i64 { std::env::var(name).ok().and_then(|v| v.parse::<i64>().ok()).unwrap_or(d) }
fn env_on(name: &str) -> bool { std::env::var(name).map(|v| !v.is_empty()).unwrap_or(false) }

/// Shop "Try" (request1501 ty 9 = BattleType.Trial): a practice battle with one hero wearing a skin.
pub const TRIAL: i64 = 9;
/// BattleType.Activity_Battle: an event task's challenge (request2509, events.rs).
pub const ACTIVITY_BATTLE: i64 = 15;
/// Friendly battles: no rewards or rank, and the client expects the result as response1920, not 1444.
pub const FRIENDLY_TYPES: [i64; 8] = [3, 10, 11, 12, 13, 14, 16, 17];
pub fn is_friendly_type(t: i64) -> bool { FRIENDLY_TYPES.contains(&t) }

// ------------------------------------------------------------------------------------------------ hooks
pub struct EndTeam { pub user_id: i64, /** {teamid, nickname, isNPC, cells:[{heroId, lv, initItems, equipLv, talent, skin}]} */ pub team: Value, pub avatar: String }
/// winner_id: the winning player (0 = the AI won, or nobody: the round cap); winner_team: the winning team's teamid ('' = nobody).
pub struct BattleEndInfo { pub battle_id: String, pub battle_type: i64, pub winner_id: i64, pub winner_team: String, pub teams: Vec<EndTeam> }
pub type EndHook = Rc<dyn Fn(&BattleEndInfo)>;
pub type MatchHook = Rc<dyn Fn(&S, i64, &Hdr)>;
pub type ResultHook = Rc<dyn Fn(&mut Value, bool, &Engine, usize) -> Value>;
pub type ResultSender = Rc<dyn Fn(&S, i64, bool, i64)>;
thread_local! {
    static END_HOOKS: RefCell<Vec<EndHook>> = RefCell::new(vec![]);
    static MATCH_HOOKS: RefCell<HashMap<i64, MatchHook>> = RefCell::new(HashMap::new());
    static RESULT_HOOKS: RefCell<HashMap<i64, ResultHook>> = RefCell::new(HashMap::new());
    static RESULT_SENDERS: RefCell<HashMap<i64, ResultSender>> = RefCell::new(HashMap::new());
}
pub fn add_battle_end_hook(h: impl Fn(&BattleEndInfo) + 'static) { END_HOOKS.with(|x| x.borrow_mut().push(Rc::new(h))); }
pub fn match_hook(battle_type: i64) -> Option<MatchHook> { MATCH_HOOKS.with(|x| x.borrow().get(&battle_type).cloned()) }
pub fn register_match_hook(battle_type: i64, h: impl Fn(&S, i64, &Hdr) + 'static) { MATCH_HOOKS.with(|x| x.borrow_mut().insert(battle_type, Rc::new(h))); }
pub fn register_result_hook(battle_type: i64, h: impl Fn(&mut Value, bool, &Engine, usize) -> Value + 'static) { RESULT_HOOKS.with(|x| x.borrow_mut().insert(battle_type, Rc::new(h))); }
/// A mode with its own result message instead of response1444 (the tutorial's 2202, tutorial.rs).
pub fn register_result_sender(battle_type: i64, f: impl Fn(&S, i64, bool, i64) + 'static) { RESULT_SENDERS.with(|x| x.borrow_mut().insert(battle_type, Rc::new(f))); }

/// The type of the battle a user is in (presence status), or 0.
pub fn battle_type_of(user_id: i64) -> i64 {
    match battle_of(user_id) {
        Some(b) => match b.try_borrow() { Ok(b) => if b.engine.over.is_none() { b.battle_type } else { 0 }, Err(_) => 0 },
        None => 0,
    }
}
/// A battle in progress for this user (used by login to offer the battle reconnect).
pub fn active_battle(user_id: i64) -> bool {
    match battle_of(user_id) { Some(b) => b.try_borrow().map(|b| b.engine.over.is_none()).unwrap_or(false), None => false }
}
/// Battles in progress, one entry per battle (admin overview). players: userIds in move order, 0 = AI.
pub fn list_battles() -> Vec<Value> {
    let all: Vec<B> = BATTLES.with(|m| m.borrow().values().cloned().collect());
    let mut seen: HashSet<String> = HashSet::new();
    let mut out: Vec<Value> = vec![];
    for b in all {
        let Ok(b) = b.try_borrow() else { continue };
        if b.engine.over.is_some() || b.finished || !seen.insert(b.battle_id.clone()) { continue; }
        let started = b.battle_id.trim_start_matches('b').split('_').next().and_then(|x| x.parse::<i64>().ok()).unwrap_or(0);
        out.push(json!({ "battleId": b.battle_id, "battleType": b.battle_type, "ranked": truthy(b.rec.g("ranked")), "started": started, "round": b.engine.round_idx,
            "players": b.engine.teams.iter().map(|t| b.meta[*t].user_id).collect::<Vec<_>>(), "watchers": b.watchers.len() }));
    }
    out.sort_by_key(|v| v.gi("started"));
    out
}

// ------------------------------------------------------------------------------------------------ trial
#[derive(Clone, Copy)]
struct TrialLineup { own: i64, foe: i64 }
/// Skin trials are played with training dummies (H099): GlobalConfig trialLineup = "7001;7002", two Cfg_ArenaNPC lineups of four
/// dummies at level 10. The first is the player's side, the second the opponent.
fn trial_lineup() -> TrialLineup {
    let ids: Vec<i64> = global_ints("trialLineup").into_iter().filter(|id| !row("Cfg_ArenaNPC_Json", *id).is_null()).collect();
    let own = ids.first().copied().unwrap_or(0);
    TrialLineup { own, foe: ids.get(1).copied().unwrap_or(own) }
}
pub fn trial_foe() -> i64 { trial_lineup().foe }

/// The player's record as the trial sees it: the tried hero wears the skin; a hero not owned replaces the first lineup slot at level 1.
fn trial_record(p: &Value, t: &Value) -> Value {
    let mut q = p.clone();
    let cfgid = t.gi("cfgid");
    let skin_id = t.gi("skinId");
    let li = { let ls = q.ga("lineups"); ls.iter().position(|l| l.gi("used") == 1 && l.gi("itype") == 1).or(if ls.is_empty() { None } else { Some(0) }) };
    let ri = q.ga("roles").iter().position(|r| r.gi("rolecfgid") == cfgid);
    let ri = match ri {
        Some(i) => i,
        None => {
            let role = json!({ "roleuid": format!("trial_{cfgid}"), "rolecfgid": cfgid, "rolelv": 1, "skin": skin_id, "skins": if skin_id != 0 { json!([skin_id]) } else { json!([]) } });
            q.arr_mut("roles").push(role);
            q.ga("roles").len() - 1
        }
    };
    if skin_id != 0 { q.arr_mut("roles")[ri].put("skin", skin_id); } // 0 = the hero card's "Trial" button: the hero's own skin
    let roleuid = q.ga("roles")[ri].gt("roleuid");
    if let Some(li) = li {
        let has = q.ga("lineups")[li].ga("members").iter().any(|m| m.gs("roleuid") == roleuid);
        if !has {
            let l = &mut q.arr_mut("lineups")[li];
            let ms = l.arr_mut("members");
            if !ms.is_empty() { ms[0].put("roleuid", roleuid.clone()); ms[0].put("talentId", 0); } else { ms.push(json!({ "roleuid": roleuid, "equipId": 0, "talentId": 0 })); }
        }
    }
    // the allies are training dummies (the trialLineup player row): the tried hero keeps its own slot, the other three get a dummy each
    let own = row("Cfg_ArenaNPC_Json", trial_lineup().own);
    if let (Some(li), false) = (li, own.is_null()) {
        let members = q.ga("lineups")[li].ga("members").to_vec();
        let at = members.iter().position(|m| m.gs("roleuid") == roleuid).unwrap_or(0);
        let keep = members.get(at).cloned().unwrap_or(Value::Null);
        let mut out: Vec<Value> = vec![];
        for i in 0..4usize {
            if i == at { if !keep.is_null() { out.push(keep.clone()); } continue; }
            let hero = own.gi(&format!("heroId{i}"));
            if hero == 0 { continue; }
            let ru = format!("trial_dummy_{}", i + 1);
            let lv = { let x = own.gi(&format!("heroLv{i}")); if x != 0 { x } else { 1 } };
            q.arr_mut("roles").push(json!({ "roleuid": ru, "rolecfgid": hero, "rolelv": lv, "skin": own.gi(&format!("heroSkin{i}")), "skins": [] }));
            out.push(json!({ "roleuid": ru, "equipId": 0, "talentId": 0 }));
        }
        q.arr_mut("lineups")[li].put("members", Value::Array(out));
        // The tried hero always has gear: the trialLineup row's slot gear when its slot had none.
        let gear = own.gi("equip0");
        let tried = q.ga("lineups")[li].ga("members").iter().position(|m| m.gs("roleuid") == roleuid);
        if let Some(ti_) = tried {
            if q.ga("lineups")[li].ga("members")[ti_].gi("equipId") == 0 && gear != 0 {
                q.arr_mut("lineups")[li].arr_mut("members")[ti_].put("equipId", gear);
                if !q.ga("equips").iter().any(|e| e.gi("equipId") == gear) {
                    let lv = { let a = own.gi("equipLv0"); if a != 0 { a } else { let g = n0v(&Value::from(global_str("trialEquipLv"))) as i64; if g != 0 { g } else { 10 } } };
                    q.arr_mut("equips").push(json!({ "equipId": gear, "equipLv": lv }));
                }
            }
        }
    }
    if let Some(li) = li {
        let trial_equip_lv = { let g = n0v(&Value::from(global_str("trialEquipLv"))) as i64; if g != 0 { g } else { 10 } };
        let n = q.ga("lineups")[li].ga("members").len();
        for mi in 0..n {
            let ru = q.ga("lineups")[li].ga("members")[mi].gt("roleuid");
            let hero = q.ga("roles").iter().find(|r| r.gs("roleuid") == ru).map(|r| r.gi("rolecfgid")).unwrap_or(0);
            let hk = hero.to_string();
            let eq = t.g("equips").gi(&hk);
            if eq != 0 {
                q.arr_mut("lineups")[li].arr_mut("members")[mi].put("equipId", eq);
                if !q.ga("equips").iter().any(|e| e.gi("equipId") == eq) { q.arr_mut("equips").push(json!({ "equipId": eq, "equipLv": trial_equip_lv })); }
            }
            if t.g("talents").has(&hk) || t.g("talents").get(&hk).map(|v| !v.is_null()).unwrap_or(false) {
                q.arr_mut("lineups")[li].arr_mut("members")[mi].put("talentId", t.g("talents").gi(&hk));
            }
        }
        let order: Vec<String> = t.ga("order").iter().map(text).collect();
        if !order.is_empty() {
            let l = &mut q.arr_mut("lineups")[li];
            let ms = l.arr_mut("members");
            ms.sort_by_key(|m| order.iter().position(|o| o == m.gs("roleuid")).map(|x| x as i64).unwrap_or(-1));
        }
        if let Some(items) = t.get("items").and_then(|x| x.as_array()) { q.arr_mut("lineups")[li].put("itemsid", Value::Array(items.clone())); }
        // and two battle items: empty item slots get the defaults a new deck gets (ItemIdsDefaultValue)
        let cur: Vec<i64> = q.ga("lineups")[li].ga("itemsid").iter().map(int).collect();
        let mut defaults: Vec<i64> = global_ints("ItemIdsDefaultValue").into_iter().filter(|id| !cur.contains(id)).collect();
        let mut items: Vec<i64> = vec![];
        for i in 0..2 {
            let it = cur.get(i).copied().unwrap_or(0);
            let v = if it != 0 { it } else if !defaults.is_empty() { defaults.remove(0) } else { 0 };
            if v != 0 { items.push(v); }
        }
        q.arr_mut("lineups")[li].put("itemsid", json!(items));
    }
    q
}

/// Tutorial level teams (Cfg_NewerLevel): the opening hand is playerHandNumInit / aiHandNumInit cards, every later turn draws the normal amount.
fn tutorial_teams(e: &mut Engine, level: i64) {
    let r = row("Cfg_NewerLevel_Json", level);
    if r.is_null() { return; }
    for t in e.teams.clone() {
        let n = if e.teams_a[t].is_npc { r.gi("aiHandNumInit") } else { r.gi("playerHandNumInit") };
        e.teams_a[t].first_draw = if n != 0 { Some(n) } else { None };
    }
}
/// A trial with gear or items picked from its menu opens with the whole deck (8 cards) in hand.
fn trial_teams(e: &mut Engine, trial: &Value) {
    if trial.get("items").map(|v| !v.is_null()).unwrap_or(false) == false && trial.go("equips").map(|m| m.is_empty()).unwrap_or(true) { return; }
    for t in e.teams.clone() { if !e.teams_a[t].is_npc { e.teams_a[t].first_draw = Some(8); } }
}

/// The engine and team metas of a battle as its record describes it (started, no actions applied yet). `live`: the players' current
/// records in team order, for what the snapshot lacks (collects, flash cards).
pub fn assemble(rec: &Value, live: Option<&[Option<Value>]>) -> Result<(Engine, Vec<TeamMeta>), String> {
    let tutorial = rec.gi("tutorial");
    let battle_type = rec.gi("battleType");
    let mut opts = EngineOpts { seed: Some(rec.gi("seed")), btl_model: Some(if battle_type == TRIAL { "Trial".into() } else { "Normal".into() }), ..Default::default() };
    if tutorial != 0 {
        opts.level_id = Some(tutorial);
        opts.is_guide = true;
        let rt = n0v(&Value::from(global_str("newerLevelRoundTimeLimit"))) as i64;
        opts.round_time = Some(if rt != 0 { rt } else { 600 });
    } else { opts.ai_ease = Some(0.0); }
    let mut e = Engine::new(rec.gs("battleId"), opts);
    set_old_stats(!truthy(rec.g("lvStats")));
    let mut metas: Vec<TeamMeta> = vec![];
    let built: Result<(), String> = (|| {
        for (i, spec) in rec.ga("teams").iter().enumerate() {
            let deck = if spec.g("deck").is_object() { Some(Deck::from_value(spec.g("deck"))) } else { None };
            if spec.g("human").is_object() {
                let p = spec.g("human");
                let mut m = player_team(&mut e, i, p, deck.as_ref());
                m.user_id = p.gi("userId");
                m.avatar = p.gt("avatar");
                m.player_lv = p.gi("playerLv");
                // the live record of this human: given (a battle being started), else the copy the record carries (plan_battle)
                if let Some(lp) = live.and_then(|l| l.get(i)).and_then(|x| x.as_ref()).or_else(|| rec.ga("live").get(i).filter(|v| v.is_object())) {
                    m.my_collects = lp.ga("myCollects").iter().map(int).collect();
                    m.flash_cards = lp.go("flashCards").map(|o| o.iter().map(|(k, v)| (k.parse::<i64>().unwrap_or(0), int(v))).collect()).unwrap_or_default();
                }
                metas.push(m);
            } else {
                let npc = row("Cfg_ArenaNPC_Json", spec.gi("npc"));
                if npc.is_null() { return Err(format!("unknown NPC {}", spec.gi("npc"))); }
                let mut m = npc_team(&mut e, i, &npc, deck.as_ref());
                let nm = npc_meta(&npc);
                m.user_id = nm.user_id; m.avatar = nm.avatar; m.player_lv = nm.player_lv;
                metas.push(m);
            }
        }
        if tutorial != 0 { tutorial_teams(&mut e, tutorial); }
        if rec.g("trial").is_object() { trial_teams(&mut e, rec.g("trial")); }
        if rec.has("boss") { boss_teams(&mut e, rec.gs("boss"))?; }
        Ok(())
    })();
    set_old_stats(false);
    built?;
    if rec.has("boss") {
        let immune: Vec<i64> = if rec.has("bossImmune") { rec.ga("bossImmune").iter().map(int).collect() } else { vec![3, 11] };
        let (teamid, bo) = boss_opts(&e, Some(immune));
        e.opts.protect = Some(teamid);
        e.opts.boss = Some(bo);
    }
    Ok((e, metas))
}

fn new_battle(rec: Value, engine: Engine, meta: Vec<TeamMeta>, trial: Option<Value>) -> B {
    let battle_id = rec.gt("battleId");
    let battle_type = rec.gi("battleType");
    let b = Rc::new(RefCell::new(Battle {
        battle_id, battle_type, engine, ex_filled_for: None, clock_for: None, turn_ends_at: None, turn_began: None, turn_cards: 0, away: HashSet::new(), meta,
        sessions: HashMap::new(), ready: HashSet::new(), started: false, finished: false, surrendered: false, ai_timer: None, spectate_counted: HashSet::new(),
        watchers: HashMap::new(), trial, emoted: HashSet::new(), skip_chat: HashSet::new(), timer_for: None, last_show: 0, inits: HashMap::new(), init_deadline: 0,
        init_done: HashSet::new(), start_events: None, client_busy_until: 0, turn_timer: None, rec, me: std::rc::Weak::new(), hosted: false,
    }));
    b.borrow_mut().me = Rc::downgrade(&b);
    b
}

/// Battle-start scripts (decks); their events go out after StartFight. Deals the opening hands when the battle has a mulligan.
fn boot(b: &mut Battle) {
    if let Err(e) = b.engine.start() { wwarn!("battle {}: start failed: {}", b.battle_id, e.msg); }
    b.start_events = Some(b.engine.take_events());
}

/// Create a battle: 2 players (PvP) or 1 player vs a Cfg_ArenaNPC AI. Sends each human its 1111.
#[derive(Default, Clone)]
pub struct StartOpts {
    /// adjusts a player's record for this battle only (friendly matches: chosen deck, fair levels)
    pub prep: Option<Rc<dyn Fn(&Value) -> Value>>,
    /// drafted decks (Draft mode, peak.rs): each human's deck, and the AI opponent when there is one human
    pub draft_decks: Option<Vec<(i64, Deck)>>,
    pub draft_ai: Option<(Value, Deck)>,
    pub ranked: bool,
    pub tutorial: Option<i64>,
    pub npc: Option<i64>,
    pub in_scene: bool,
    pub boss: Option<String>,
    /// Run as a battle host (cluster.rs): see Battle.hosted
    pub hosted: bool,
}

/// Create a battle for these connected players: plan it (central: reads the players' records), then launch it (runs it).
pub fn start_battle(players: &[S], battle_type: i64, trial: Option<Value>, opts: StartOpts) {
    let ids: Vec<i64> = players.iter().map(|s| s.user_id.get()).collect();
    let Some(rec) = plan_battle(&ids, battle_type, trial.as_ref(), &opts) else { return };
    // with a cluster (cluster.rs) the battle may run on a regional battle host near the players: central keeps the record and settles it
    if crate::cluster::try_host(players, &rec, &trial, &opts) { return; }
    launch_battle(players, rec, trial, &opts);
}

/// Everything decided before a battle exists, as the battle record (the one save_rec writes and rebuild reads): teams (a snapshot of each
/// human's heroes / gear / lineups, or an AI's NPC row, plus any drafted deck), who moves first, the seed, the mulligan setting, and each
/// human's collects / flash cards. It is self-contained: running the battle needs no player data, only this record. This is the only part of
/// starting a battle that reads player records (the seam for running a battle on another server); `launch_battle` is the other part.
/// None when a player has no record or no AI opponent fits.
pub fn plan_battle(user_ids: &[i64], battle_type: i64, trial: Option<&Value>, opts: &StartOpts) -> Option<Value> {
    let trial = trial.cloned();
    let mut npc_id = opts.npc;
    let mut recs: Vec<Value> = vec![];
    for uid in user_ids {
        let p = load_player(*uid)?;
        let p = match &trial { Some(t) => trial_record(&p, t), None => p };
        let p = match &opts.prep { Some(f) => f(&p), None => p };
        recs.push(p);
    }
    let deck_of = |uid: i64, opts: &StartOpts| -> Option<Deck> { opts.draft_decks.as_ref().and_then(|d| d.iter().find(|x| x.0 == uid).map(|x| x.1.clone())) };
    let level = opts.tutorial.map(|l| row("Cfg_NewerLevel_Json", l)).filter(|r| !r.is_null());
    if let Some(bs) = &opts.boss { npc_id = boss_def(bs).map(|d| d.npc); }
    if trial.is_some() && npc_id.is_none() { npc_id = Some(trial_foe()); }
    let human_spec = |p: &Value, deck: Option<Deck>| -> Value { let mut s = json!({ "human": snapshot(p) }); if let Some(d) = deck { s.put("deck", d.to_value()); } s };
    // teams in engine order (index 0 moves first), with the live record of each human
    let mut specs: Vec<Value> = vec![];
    let mut live: Vec<Option<Value>> = vec![];
    if recs.len() == 1 {
        let h = human_spec(&recs[0], deck_of(recs[0].gi("userId"), opts));
        let tnpc = match &level { Some(l) => Some(row("Cfg_ArenaNPC_Json", l.gi("npcId"))), None => npc_id.map(|n| row("Cfg_ArenaNPC_Json", n)) }.filter(|r| !r.is_null());
        let (npc, ai_deck) = if let Some((n, d)) = &opts.draft_ai { (n.clone(), Some(d.clone())) } else if let Some(t) = tnpc { (t, None) } else { (pick_npc(lineup_star(&recs[0])), None) };
        if npc.is_null() { wwarn!("battle: no AI opponent found"); return None; }
        let mut a = json!({ "npc": npc.gi("id") });
        if let Some(d) = ai_deck { a.put("deck", d.to_value()); }
        // who goes first (the tutorial's scripted levels and skin trials: the player)
        let ai_first = level.is_none() && trial.is_none() && opts.boss.is_none() && (env_on("MT_AI_FIRST") || (!env_on("MT_HUMAN_FIRST") && rand::random::<f64>() < 0.5));
        if ai_first { specs = vec![a, h]; live = vec![None, Some(recs[0].clone())]; } else { specs = vec![h, a]; live = vec![Some(recs[0].clone()), None]; }
    } else {
        let mut order: Vec<usize> = (0..recs.len()).collect();
        if rand::random::<f64>() < 0.5 { order.reverse(); } // who goes first
        for i in order { specs.push(human_spec(&recs[i], deck_of(recs[i].gi("userId"), opts))); live.push(Some(recs[i].clone())); }
    }
    let battle_id = format!("b{}_{}", now_ms(), NEXT_BATTLE.with(|n| { let v = n.get(); n.set(v + 1); v }));
    let mulligan = !env_on("MT_NO_MULLIGAN") && opts.tutorial.is_none() && trial.is_none();
    let draw_init = { let g = n0v(&Value::from(global_str("drawCardNumPerTurn"))) as i64; if g != 0 { g } else { 5 } };
    let mut rec = json!({ "battleId": battle_id, "battleType": battle_type, "seed": (rand::random::<u32>() & 0x7fff_ffff) as i64, "teams": specs, "mulligan": mulligan,
        "drawInit": draw_init, "actions": [], "lvStats": true });
    if opts.ranked { rec.put("ranked", true); }
    if let Some(t) = opts.tutorial { rec.put("tutorial", t); }
    if let Some(t) = &trial { rec.put("trial", t.clone()); }
    if let Some(bs) = &opts.boss { rec.put("boss", bs.clone()); rec.put("bossImmune", json!(BOSS_IMMUNE)); }
    // what assemble reads from a human's live record besides the snapshot: it travels with the battle, so no player data is needed to run it
    rec.put("live", Value::Array(live.iter().map(|l| match l { Some(p) => json!({ "myCollects": p.g("myCollects"), "flashCards": p.g("flashCards") }), None => Value::Null }).collect()));
    Some(rec)
}

/// Run a planned battle (plan_battle's record) for these connected players: build the engine, register the battle under each player, deal the
/// opening hands and send each player its 1111. Needs no player data (a battle host runs exactly this).
pub fn launch_battle(players: &[S], rec: Value, trial: Option<Value>, opts: &StartOpts) {
    let battle_id = rec.gt("battleId");
    let battle_type = rec.gi("battleType");
    let mulligan = truthy(rec.g("mulligan"));
    let draw_init = rec.gi("drawInit");
    let (engine, meta) = match assemble(&rec, None) { Ok(x) => x, Err(e) => { wwarn!("battle {battle_id}: cannot be set up: {e}"); return; } };
    let b = new_battle(rec, engine, meta, trial.clone());
    b.borrow_mut().hosted = opts.hosted;
    {
        let mut g = b.borrow_mut();
        for s in players { if let Some(t) = team_of_user(&g, s.user_id.get()) { g.sessions.insert(t, s.clone()); } }
    }
    for s in players { BATTLES.with(|m| m.borrow_mut().insert(s.user_id.get(), b.clone())); }
    let mut g = b.borrow_mut();
    boot(&mut g);
    if mulligan {
        // Opening hands for the exchange dialog, for both teams: the dialog only opens when both the player's and the opponent's offered cards are there.
        for t in g.engine.teams.clone() { let h = g.engine.deal_init(t, draw_init as usize); g.inits.insert(t, h); }
        g.init_done = g.engine.teams.iter().copied().filter(|t| g.engine.teams_a[*t].is_npc).collect();
        for t in g.engine.teams.clone() { if g.engine.teams_a[t].is_npc { act(&mut g, json!({ "op": "finishInit", "t": t, "discard": [] })); } }
    }
    save_rec(&g);
    wgame!("battle {} type {}{}: {}", battle_id, battle_type, if opts.ranked { " ranked" } else { "" },
        g.engine.teams.iter().map(|t| format!("{}({})", g.engine.teams_a[*t].teamid, g.engine.teams_a[*t].cells.iter().map(|c| g.engine.cells[*c].hero_id.to_string()).collect::<Vec<_>>().join("/"))).collect::<Vec<_>>().join(" vs "));
    if opts.in_scene {
        // The client is on the battle board already (a trial's reset): it ignores a new battle there, so start at once and send the started
        // battle as a reconnect, which rebuilds the board.
        g.started = true;
        act(&mut g, json!({ "op": "startFight" }));
        g.engine.take_events();
        g.start_events = Some(vec![]);
        for s in players { send_reconnect(&mut g, s, Value::from(0)); }
        return;
    }
    for s in players {
        let viewer = team_of_user(&g, s.user_id.get());
        s.send(1111, json!({
            "pid": 1111, "teams": g.engine.teams.iter().map(|t| b_team(&g, *t, false, viewer.map(Viewer::Team))).collect::<Vec<_>>(), "battleId": battle_id, "reconnect": 1,
            "roundIdx": 0, "teamid": s.user_id.get().to_string(), // the receiving player's own team
            "roundEndTime": 0, "battleType": battle_type, "levelId": opts.tutorial.unwrap_or(0), "lookusers": [], "lookusernames": [],
        }));
    }
    // Each client loads the scene and reports request1605 (its battle state, SCENE_LOADED); start when all did, or after 12 s.
    let t = later(&g, 12000, |b| begin(b));
    set_slot(&mut g.turn_timer, t);
}

/// request1605 ty values that mean "my battle scene is up": 1 StandardModeBattle, 2 PVE, 3 Friend, 12 Arena, 25 Rank, and 100, which
/// our client (Revival/RankedMode.cs) sends when the battle screen opens.
pub const SCENE_LOADED: [i64; 6] = [1, 2, 3, 12, 25, 100];

/// A client's battle scene is up: start (opening hand / mulligan) once every human's is.
pub fn scene_loaded(b: &mut Battle, user_id: i64) {
    let Some(me) = team_of_user(b, user_id) else { return };
    if !b.ready.insert(me) { return; }
    if humans(b).iter().all(|t| b.ready.contains(t)) {
        // short: until the starting hand arrives, a tap on a hero opens its info popup over the board
        let t = later(b, env_i("MT_BEGIN_DELAY", 300), |b| begin(b));
        set_slot(&mut b.turn_timer, t);
    }
}

const MULLIGAN_SECS: i64 = 30; // from the reconnect-1111: dialog fly-in + choosing
const MULLIGAN_SLACK: i64 = 15;
/// response1111.pid for a state before the first turn: the port keeps the hand locked until the TurnEvent.
const BEFORE_FIRST_TURN: i64 = 1;

/// Scenes loaded: offer the mulligan (if any), else start the fight.
pub fn begin(b: &mut Battle) {
    if b.started { return; }
    b.started = true;
    clear_slot(&mut b.turn_timer);
    if b.inits.is_empty() { return start_fight(b, None); }
    b.init_deadline = now_ms() / 1000 + MULLIGAN_SECS;
    let sessions: Vec<(usize, S)> = b.sessions.iter().map(|(t, s)| (*t, s.clone())).collect();
    for (t, s) in sessions {
        // teamid = the team that goes first: the client takes "is it my turn" from it, and the dialog's "Going first" marker reads that.
        s.send(1111, json!({
            "pid": 1111, "teams": b.engine.teams.iter().map(|x| b_team(b, *x, true, Some(Viewer::Team(t)))).collect::<Vec<_>>(), "battleId": b.battle_id, "reconnect": 2, "roundIdx": 0,
            "teamid": b.engine.teams_a[b.engine.teams[0]].teamid, "roundEndTime": b.init_deadline, "battleType": b.battle_type, "levelId": b.rec.gi("tutorial"), "lookusers": [], "lookusernames": [],
        }));
    }
    wgame!("battle {}: mulligan offered ({} s)", b.battle_id, MULLIGAN_SECS);
    // Only a fallback for a client that never answers: at the deadline the client sends the DiscardEvent itself.
    let ms = if config().autoplay { 4000 } else { (MULLIGAN_SECS + MULLIGAN_SLACK) * 1000 };
    let t = later(b, ms, |b| finish_mulligan(b));
    set_slot(&mut b.turn_timer, t);
}

/// A human answered the exchange dialog (DiscardEvent).
pub fn mulligan_answer(b: &mut Battle, t: usize, discard: Vec<String>) {
    if !b.inits.contains_key(&t) || b.init_done.contains(&t) { return; }
    act(b, json!({ "op": "finishInit", "t": t, "discard": discard }));
    b.init_done.insert(t);
    wgame!("battle {}: {} exchanges {} card(s)", b.battle_id, b.engine.teams_a[t].teamid, discard_len(b, t));
    if humans(b).iter().all(|h| b.init_done.contains(h)) { finish_mulligan(b); }
}
fn discard_len(b: &Battle, t: usize) -> usize { b.rec.ga("actions").last().map(|a| a.ga("discard").len()).unwrap_or(0).min(b.inits.get(&t).map(|x| x.len()).unwrap_or(0)) }

/// Deadline or everyone answered: keep the offered hand for those who did not answer, then fight.
pub fn finish_mulligan(b: &mut Battle) {
    if b.inits.is_empty() { return; }
    clear_slot(&mut b.turn_timer);
    let pending: Vec<usize> = b.inits.keys().copied().filter(|t| !b.init_done.contains(t)).collect();
    for t in pending { act(b, json!({ "op": "finishInit", "t": t, "discard": [] })); }
    let offered = std::mem::take(&mut b.inits);
    b.init_done.clear();
    b.engine.take_events(); // the hands go out with StartFightEvent
    for t in b.engine.teams.clone() {
        let tm = &b.engine.teams_a[t];
        wgame!("battle {}: {} starts with {}", b.battle_id, tm.teamid, tm.cards_now.iter().map(|c| format!("{}/{}", b.engine.cards[*c].skill_id, b.engine.cards[*c].uid)).collect::<Vec<_>>().join(" "));
    }
    start_fight(b, Some(offered));
}

/// `offered`: the opening hands the mulligan offered (before the exchange), when there was one.
fn start_fight(b: &mut Battle, offered: Option<HashMap<usize, Vec<usize>>>) {
    // The battle state once more (response1111 reconnect 2, no offer), as a reconnect gets it: the mulligan dialog is opened on the client's
    // reconnect path, which clears the fight and skips InitTurnRound; this runs it. The hands in it are the OFFERED ones: the mulligan swaps
    // (RemoveCard / NewCard) still follow and play the exchange animation.
    if let Some(off) = &offered {
        if !b.sessions.is_empty() {
            let ends_at = (now_ms() + turn_secs(&b.engine) * 1000) / 1000;
            let sessions: Vec<(usize, S)> = b.sessions.iter().map(|(t, s)| (*t, s.clone())).collect();
            for (me, s) in sessions {
                let teams: Vec<Value> = b.engine.teams.iter().map(|t| {
                    let mut x = b_team(b, *t, false, Some(Viewer::Team(me)));
                    if let Some(hand) = off.get(t) {
                        let hide = *t != me && masking(b);
                        let cards: Vec<Value> = hand.iter().map(|c| {
                            if hide { let mut v = b.engine.b_card(*c, 4); v.put("cardid", MASK_CARD); v.put("states", json!([])); v } else { b.engine.b_card(*c, if *t == me { 0 } else { 4 }) }
                        }).collect();
                        x.put("nowskills", Value::Array(cards));
                    }
                    x
                }).collect();
                s.send(1111, json!({ "pid": BEFORE_FIRST_TURN, "teams": teams, "battleId": b.battle_id, "reconnect": 2, "roundIdx": 0, "teamid": b.engine.teams_a[b.engine.teams[0]].teamid,
                    "roundEndTime": ends_at, "battleType": b.battle_type, "levelId": b.rec.gi("tutorial"), "lookusers": [], "lookusernames": [] }));
            }
        }
    }
    // StartFightEvent goes out per player (own view of the hands); the rest of the stream is masked in flush().
    let sessions: Vec<(usize, S)> = b.sessions.iter().map(|(t, s)| (*t, s.clone())).collect();
    for (me, s) in sessions {
        let teams: Vec<Value> = b.engine.teams.iter().map(|t| b_team(b, *t, false, Some(Viewer::Team(me)))).collect();
        s.send(1112, json!({ "srvevents": pack_events(&[Ev { ty: "StartFightEvent".into(), body: json!({ "teams": teams }) }]) }));
    }
    let start = b.start_events.take().unwrap_or_default();
    for (i, ev) in start.into_iter().enumerate() { b.engine.events.insert(i, ev); }
    act(b, json!({ "op": "startFight" })); // init swaps + first turn
    flush(b, None);
    after_action(b);
}

/// After any action: finish the battle, let the AI play if it is its turn, or (re)arm the human's turn timer.
pub fn after_action(b: &mut Battle) {
    if b.engine.over.is_some() { return finish(b); }
    let t = b.engine.turn_team;
    let key = format!("{}:{}", b.engine.round_idx, b.engine.teams_a[t].teamid);
    // Local testing only (never set in production): keep Taunt (state 2) on the AI's second hero.
    if std::env::var("MT_TEST_TAUNT").as_deref() == Ok("1") && !is_auto(b, t) {
        let ai = b.engine.teams.iter().copied().find(|x| is_auto(b, *x));
        if let Some(ai) = ai {
            if let Some(&cell) = b.engine.teams_a[ai].cells.get(1) {
                if b.engine.cells[cell].hp_now > 0.0 && !b.engine.cells[cell].states.iter().any(|st| b.engine.states[*st].cfg_id == 2) {
                    let _ = b.engine.add_state(crate::script::Obj::Cell(cell), 2, 1.0, vec![]);
                    flush(b, None);
                }
            }
        }
    }
    // Local testing only: full energy for the human's heroes at the start of each of their turns (EX skill tests).
    if std::env::var("MT_TEST_FULL_EX").as_deref() == Ok("1") && !is_auto(b, t) && b.ex_filled_for.as_deref() != Some(&key) {
        b.ex_filled_for = Some(key.clone());
        for c in b.engine.teams_a[t].cells.clone() {
            if b.engine.cells[c].hp_now > 0.0 && b.engine.cells[c].anger < b.engine.cells[c].anger_max { let d = b.engine.cells[c].anger_max - b.engine.cells[c].anger; b.engine.add_anger(c, d, false); }
        }
        flush(b, None);
    }
    // Turn clock (response1117) at every turn start, for both sides. The client's own countdown sets IsRoundTimeOut when it runs out and only
    // a 1117 for the player's own team clears it again; while it is set every EX tap is ignored.
    if b.clock_for.as_deref() != Some(&key) {
        b.clock_for = Some(key.clone());
        let began = now_ms();
        b.turn_began = Some(began);
        let secs = if b.engine.opts.round_time.is_none() && b.away.contains(&t) { AWAY_SECS.min(turn_secs(&b.engine)) } else { turn_secs(&b.engine) };
        b.turn_ends_at = Some(began + secs * 1000);
        b.turn_cards = 0;
        b.skip_chat.clear();
        for s in b.sessions.values() { send_clock(s, b); }
    }
    if is_auto(b, t) {
        let tm = later(b, aiwait(b, AI_TURN_START_MAX), |b| ai_step(b, 0));
        set_slot(&mut b.ai_timer, tm);
        return;
    }
    // Human turn: end it automatically when the round time runs out.
    if b.timer_for.as_deref() != Some(&key) {
        b.timer_for = Some(key);
        arm_turn_timer(b, t);
    }
}

fn arm_turn_timer(b: &mut Battle, t: usize) {
    let ends = b.turn_ends_at.unwrap_or_else(|| now_ms() + turn_secs(&b.engine) * 1000);
    let ms = (ends - now_ms()).max(0) + 3000;
    let tm = later(b, ms, move |b| {
        if b.engine.over.is_some() || b.engine.turn_team != t { return; }
        wgame!("battle {}: turn timeout for {} ({} cards)", b.battle_id, b.engine.teams_a[t].teamid, b.turn_cards);
        if b.turn_cards == 0 { b.away.insert(t); }
        act(b, json!({ "op": "endTurn", "t": t }));
        flush(b, None);
        after_action(b);
    });
    set_slot(&mut b.turn_timer, tm);
}

/// A human played a card: some time back (turnclock.rs), for both players' clocks.
pub fn card_played(b: &mut Battle, t: usize) {
    if b.engine.turn_team == t { b.turn_cards += 1; } // (a card can end the turn)
    let was_away = b.away.remove(&t);
    let key = format!("{}:{}", b.engine.round_idx, b.engine.teams_a[t].teamid);
    let Some(ends) = b.turn_ends_at else { return };
    if b.engine.over.is_some() || b.engine.turn_team != t || b.engine.opts.round_time.is_some() || b.timer_for.as_deref() != Some(&key) { return; }
    let end = extend_turn(now_ms(), b.turn_began.unwrap_or_else(now_ms), ends, turn_secs(&b.engine), was_away);
    if end == ends { return; }
    b.turn_ends_at = Some(end);
    arm_turn_timer(b, t);
    for s in b.sessions.values() { send_clock(s, b); }
}

pub fn turn_secs(e: &Engine) -> i64 {
    if let Ok(v) = std::env::var("MT_TURN_SECS") { return n0(&v) as i64; } // local testing only
    if let Some(r) = e.opts.round_time { return r; }
    let base = { let g = n0(&global_str("pvpRoundTimeLimit")) as i64; if g != 0 { g } else { 45 } };
    base + if e.round_idx == 0 { n0(&global_str("roundOneExtraTime")) as i64 } else { 0 }
}

/// response1117: whose turn it is and when it ends (Unix seconds; the client counts down against its server clock).
pub fn send_clock(s: &S, b: &Battle) {
    let ends = b.turn_ends_at.unwrap_or_else(|| now_ms() + turn_secs(&b.engine) * 1000);
    s.send(1117, json!({ "teamid": b.engine.teams_a[b.engine.turn_team].teamid, "endtime": ends / 1000 }));
}

// How long the AI waits before its next move: until the client should be done animating, but never longer than `max`.
const AI_TURN_START_MAX: i64 = 2500;
const AI_STEP_MAX: i64 = 1800;
/// When the result screen goes out after the last blow: the remaining animation estimate, capped, plus a moment for the death animation.
/// After a surrender / "Quit trial" the result ends the board at once (endType 2): no need to wait for running animations.
fn result_delay(b: &Battle) -> i64 { if std::env::var("MT_FAST").is_ok() { 50 } else if b.surrendered { 300 } else { until_client_idle(b, 0).min(2000) + 900 } }
fn aiwait(b: &Battle, max: i64) -> i64 { if std::env::var("MT_FAST").is_ok() { 50 } else { until_client_idle(b, 250).min(max) } }

pub fn ai_step(b: &mut Battle, n: i64) {
    let t = b.engine.turn_team;
    if b.engine.over.is_some() || !is_auto(b, t) { return; }
    if b.rec.has("boss") && b.engine.teams_a[t].is_npc { return boss_step(b, n); }
    if matches!(&b.engine.pending_choice, Some(p) if p.team == t) {
        act(b, json!({ "op": "choose", "t": t, "uids": [] }));
        flush(b, None);
    }
    let pick = if n < 10 { b.engine.ai_pick(t) } else { None };
    if let Some((card, target)) = pick {
        let uid = b.engine.cards[card].uid.clone();
        let tgt = target.map(|c| b.engine.cells[c].cellid.clone()).unwrap_or_default();
        act(b, json!({ "op": "useCard", "t": t, "uid": uid, "target": tgt }));
        flush(b, None);
        if b.engine.over.is_some() { return finish(b); }
        let tm = later(b, aiwait(b, AI_STEP_MAX), move |b| ai_step(b, n + 1));
        set_slot(&mut b.ai_timer, tm);
        return;
    }
    act(b, json!({ "op": "endTurn", "t": t }));
    flush(b, None);
    after_action(b);
}

/// The boss's turn (boss.rs): its planned cards one after the other, then the turn ends.
pub fn boss_step(b: &mut Battle, n: i64) {
    let t = b.engine.turn_team;
    let id = b.rec.gt("boss");
    if n == 0 {
        let ex = b.engine.teams_a[t].cells.first().map(|c| b.engine.cells[*c].anger >= b.engine.cells[*c].anger_max).unwrap_or(false);
        let plan = boss_plan(&id, b.engine.round_idx + 1, ex, &b.engine, t);
        act(b, json!({ "op": "bossHand", "t": t, "skills": plan }));
    }
    if let Some(&card) = b.engine.boss_cards.get(n as usize) {
        let target = b.engine.boss_target(card);
        let uid = b.engine.cards[card].uid.clone();
        let tgt = target.map(|c| b.engine.cells[c].cellid.clone()).unwrap_or_default();
        let err = act(b, json!({ "op": "useCard", "t": t, "uid": uid, "target": tgt }));
        if err != 0 && err != 8 { wwarn!("battle {}: boss card {} rejected ({})", b.battle_id, b.engine.cards[card].skill_id, err); } // 8: Frost locks its Attack cards
        flush(b, None);
        if b.engine.over.is_some() { return finish(b); }
        let ms = if err != 0 { 0 } else { aiwait(b, AI_STEP_MAX) };
        let tm = later(b, ms, move |b| boss_step(b, n + 1));
        set_slot(&mut b.ai_timer, tm);
        return;
    }
    act(b, json!({ "op": "endTurn", "t": t }));
    flush(b, None);
    after_action(b);
}

/// The damage the boss took (BCell.taken of its cells): the score of a boss fight.
pub fn boss_score(e: &Engine) -> f64 {
    e.teams.iter().filter(|t| e.teams_a[**t].is_npc).flat_map(|t| e.teams_a[*t].cells.iter()).map(|c| e.cells[*c].taken).sum()
}

// ------------------------------------------------------------------------------------------------ flush
fn summarize(evs: &[Ev]) -> String {
    let mut out: Vec<String> = vec![];
    for e in evs {
        if e.ty.ends_with("Fragment") { continue; }
        if e.ty == "AttributeEvent" && e.body.gi("ty") != 0 {
            out.push(format!("Attr{}({}={}/{})", e.body.gi("ty"), e.body.gt("defcell"), e.body.gt("fvalue"), e.body.gt("fvalueshow")));
            continue;
        }
        if e.ty == "CardGroupEvent" {
            out.push(format!("Cards({}:{})", e.body.gt("teamid"), e.body.ga("cards").iter().map(|c| format!("{}/{}", c.gt("cardid"), c.gt("ty"))).collect::<Vec<_>>().join(" ")));
            continue;
        }
        if matches!(e.ty.as_str(), "CardLibEvent" | "TurnEvent" | "ResumeMPEvent") {
            let j = e.body.to_string();
            out.push(format!("{}({})", e.ty.replace("Event", ""), j[1..j.len() - 1].replace('"', "")));
            continue;
        }
        let s = e.ty.replace("Event", "");
        if out.last().map(|l| l.starts_with(&s)).unwrap_or(false) {
            let last = out.last().unwrap().clone();
            let n = last.rsplit_once('x').and_then(|(_, n)| n.parse::<i64>().ok());
            *out.last_mut().unwrap() = format!("{s} x{}", n.map(|n| n + 1).unwrap_or(2));
        } else { out.push(s); }
    }
    out.join(", ")
}

/// Decode request1112.clntevents (google.protobuf.Any) into (type, body).
pub fn unpack_events(list: &Value) -> Vec<(String, Value)> {
    use base64::Engine as _;
    let mut out = vec![];
    for a in list.arr() {
        let url = a.gt("type_url");
        let name = url.rsplit('/').next().unwrap_or("").to_string();
        let bytes = match a.g("value") { Value::String(s) => base64::engine::general_purpose::STANDARD.decode(s).unwrap_or_default(), _ => vec![] };
        match proto::lookup(&name) {
            Some(d) => match proto::decode(&d, &bytes, true) {
                Ok(body) => out.push((name.trim_start_matches("Protocol.").to_string(), body)),
                Err(e) => wwarn!("battle: cannot decode client event {name}: {e}"),
            },
            None => wwarn!("battle: cannot decode client event {name}: unknown type"),
        }
    }
    out
}

/// Send the pending engine events to every human in the battle (response1112 push), except `except`; returns `except`'s copy.
pub fn flush(b: &mut Battle, except: Option<&S>) -> Vec<Value> {
    let evs = b.engine.take_events();
    queue_show(b, &evs);
    if evs.is_empty() { return vec![]; }
    wgame!("battle {}: {} events [{}] => {}", b.battle_id, evs.len(), summarize(&evs), teams_line(&b.engine));
    let mut mine = vec![];
    let masked = masking(b);
    let sessions: Vec<(usize, S)> = b.sessions.iter().map(|(t, s)| (*t, s.clone())).collect();
    for (t, s) in sessions {
        let tid = b.engine.teams_a[t].teamid.clone();
        let list = if masked { mask_for(&evs, &tid, false) } else { not_my_choice(&evs, &tid) };
        let packed = pack_events(&list);
        if except.map(|x| sid(x, &s)).unwrap_or(false) { mine = packed; } else { s.send(1112, json!({ "srvevents": packed })); }
    }
    if !b.watchers.is_empty() {
        let mut by_team: HashMap<String, Vec<Value>> = HashMap::new();
        for w in b.watchers.values() {
            let packed = by_team.entry(w.team.clone()).or_insert_with(|| pack_events(&mask_for(&evs, &w.team, true))).clone();
            w.s.send(1112, json!({ "srvevents": packed }));
        }
    }
    mine
}

// ------------------------------------------------------------------------------------------------ finish
fn team_summary(e: &Engine, t: usize) -> Value {
    let tm = &e.teams_a[t];
    json!({ "teamid": tm.teamid, "nickname": tm.nickname, "isNPC": tm.is_npc,
        "cells": tm.cells.iter().map(|c| { let c = &e.cells[*c]; json!({ "heroId": c.hero_id, "lv": c.lv, "initItems": c.init_items, "equipLv": c.equip_lv, "talent": c.talent, "skin": c.skin, "taken": jn(c.taken) }) }).collect::<Vec<_>>() })
}

/// A hosted battle is over: it leaves this host and central settles it (cluster::host_end): central replays the streamed actions and runs finish().
fn host_finish(b: &mut Battle) {
    for t in b.engine.teams.clone() {
        let uid = b.meta[t].user_id;
        if uid != 0 {
            let same = BATTLES.with(|m| m.borrow().get(&uid).map(|x| Rc::as_ptr(x) as usize == b.me.as_ptr() as usize).unwrap_or(false));
            if same { BATTLES.with(|m| m.borrow_mut().remove(&uid)); }
        }
    }
    crate::cluster::host_end(b);
}

/// Drop a hosted battle without a result (the link to central is gone, or central ended it).
pub fn drop_hosted(battle_id: &str) {
    let found: Vec<B> = all_battles().into_iter().filter(|rc| rc.try_borrow().map(|b| b.battle_id == battle_id && b.hosted).unwrap_or(false)).collect();
    for rc in found {
        let Ok(mut b) = rc.try_borrow_mut() else { continue };
        b.finished = true;
        clear_slot(&mut b.ai_timer);
        clear_slot(&mut b.turn_timer);
        for t in b.engine.teams.clone() { let uid = b.meta[t].user_id; if uid != 0 { BATTLES.with(|m| m.borrow_mut().remove(&uid)); } }
        wgame!("battle {}: dropped by its host", b.battle_id);
    }
}

pub fn finish(b: &mut Battle) {
    if b.finished { return; }
    b.finished = true;
    clear_slot(&mut b.ai_timer);
    clear_slot(&mut b.turn_timer);
    let over = b.engine.over.unwrap();
    wgame!("battle {} over: {}", b.battle_id, if over == NO_WINNER { format!("round cap ({}), nobody wins", round_cap()) } else { format!("{} wins", b.engine.teams_a[over].teamid) });
    if b.hosted { host_finish(b); return; }
    let humans_ = humans(b);
    if b.rec.has("boss") {
        wgame!("battle {}: boss {}, {} dealt {} damage in {} turn(s)", b.battle_id, b.rec.gs("boss"), humans_.first().map(|t| b.meta[*t].user_id).unwrap_or(0), fmt_f64(boss_score(&b.engine)), b.engine.round_idx + 1);
        if humans_.first() == Some(&over) { b.surrendered = true; } // nobody falls on the board: leave it at once (result_for's endType)
    }
    save_rec(b);
    keep_for_tv(b);
    let winner_id = if over == NO_WINNER { 0 } else { b.meta[over].user_id };
    let info = BattleEndInfo { battle_id: b.battle_id.clone(), battle_type: b.battle_type, winner_id, winner_team: if over == NO_WINNER { String::new() } else { b.engine.teams_a[over].teamid.clone() },
        teams: b.engine.teams.iter().map(|t| EndTeam { user_id: b.meta[*t].user_id, team: team_summary(&b.engine, *t), avatar: b.meta[*t].avatar.clone() }).collect() };
    // The battle stays borrowed while the hooks run: they must not call back into this battle (battle_type_of / active_battle see it as over).
    let hooks: Vec<EndHook> = END_HOOKS.with(|h| h.borrow().clone());
    for h in hooks { crate::util::guarded("battle end hook", || h(&info)); }
    // Task progress from the battle itself (pass tasks and event tasks; Cfg_Task.mods picks the battle types). Not for the tutorial or a trial.
    if b.battle_type != 4 && b.battle_type != TRIAL {
        for t in b.engine.teams.clone() {
            let uid = b.meta[t].user_id;
            if uid == 0 { continue; }
            let Some(mut p) = load_player(uid) else { continue };
            let mut counts: Vec<(i64, i64)> = vec![];
            for list in &b.engine.teams_a[t].used_cards {
                for c in list {
                    for ty in card_types(&b.engine.card_cfg(*c)) {
                        let ty = ty as i64;
                        match counts.iter_mut().find(|x| x.0 == ty) { Some(x) => x.1 += 1, None => counts.push((ty, 1)) } // "also an Attack card" counts as one
                    }
                }
            }
            // the battle type as played: a Ranked match is battle type 5 (Standard mode tasks), not 7
            battle_end_progress(&mut p, &BattleEnd { battle_type: b.battle_type, won: over == t, heroes: b.engine.teams_a[t].cells.iter().map(|c| b.engine.cells[*c].hero_id).collect(),
                skill_types: counts, mana: b.engine.teams_a[t].mana_spent as i64, turns: b.engine.round_idx, emoted: b.emoted.contains(&uid) });
            record_profile_battle(b, t, &mut p);
            save_player(&p);
        }
    }
    // Every player, not only those with a session: after a server restart a player who had not come back before the battle ended kept it as
    // their running battle and no match ever formed for them.
    for t in b.engine.teams.clone() {
        let uid = b.meta[t].user_id;
        if uid != 0 {
            let same = BATTLES.with(|m| m.borrow().get(&uid).map(|x| Rc::as_ptr(x) as usize == b.me.as_ptr() as usize).unwrap_or(false));
            if same { BATTLES.with(|m| m.borrow_mut().remove(&uid)); }
        }
    }
    let sessions: Vec<(usize, S)> = b.sessions.iter().map(|(t, s)| (*t, s.clone())).collect();
    for (t, s) in sessions {
        let sender = RESULT_SENDERS.with(|m| m.borrow().get(&b.battle_type).cloned());
        let delay = result_delay(b);
        if let Some(sender) = sender {
            let (uid, won, lv) = (b.meta[t].user_id, over == t, b.rec.gi("tutorial"));
            set_timeout(delay as u64, move || sender(&s, uid, won, lv));
            continue;
        }
        if is_friendly_type(b.battle_type) {
            // FriendController.OnRsp1920: battleResult 1 = win; endType 2 = forced end (surrender) shows the result at once.
            let body = result_for(b, t);
            let won = over == t;
            s.send(9104, json!({ "ranked": 0, "battleId": b.battle_id })); // not Ranked (see below)
            let (surr, bt) = (b.surrendered, b.battle_type);
            let showlogs = body.g("showlogs").clone();
            set_timeout(delay as u64, move || s.send(1920, json!({ "endType": if surr { 2 } else { 1 }, "battleResult": if won { 1 } else { 2 }, "showlogs": showlogs, "winStars": 0, "failStars": 0, "battleType": bt })));
            continue;
        }
        let body = result_for(b, t);
        // Every battle says whether it was played as Ranked (9104), so a Draft result after a Ranked game is not titled "Ranked"
        // ... and how many crystals it gave: the victory screen only shows gold, RankedMode.cs adds a crystal entry
        let crystals: i64 = body.ga("awards").iter().filter(|a| a.g("originAward").g("bagitem").gi("itemid") == ITEM_CRYSTAL).map(|a| a.g("originAward").g("bagitem").gi("itemnum")).sum();
        let (ranked, bid) = (truthy(b.rec.g("ranked")), b.battle_id.clone());
        set_timeout(delay as u64, move || {
            s.send(9104, json!({ "ranked": if ranked { 1 } else { 0 }, "battleId": bid, "crystals": crystals }));
            s.send(1444, body);
        });
    }
}

/// Profile > Career / Recent / Battle log (pstats.rs): this battle from team t's side.
fn record_profile_battle(b: &Battle, t: usize, p: &mut Value) {
    let e = &b.engine;
    let over = e.over.unwrap();
    let won = over == t;
    let foe = e.other(t);
    let tm = &e.teams_a[t];
    let sum = |k: u8| -> f64 {
        tm.cells.iter().map(|c| match k { 0 => e.cells[*c].stats.dam, 1 => e.cells[*c].stats.heal, _ => e.cells[*c].stats.obs }).sum::<f64>()
            + match k { 0 => tm.item_stats.dam, 1 => tm.item_stats.heal, _ => tm.item_stats.obs }
    };
    let alive = tm.cells.iter().filter(|c| e.cells[**c].hp_now > 0.0).count();
    let st = pstats_of(p);
    if won && alive == 1 { st.inc("oneLive", 1.0); }
    if won && alive == tm.cells.len() { st.inc("allLive", 1.0); }
    let streak = if won { st.gi("streak") + 1 } else { 0 };
    st.put("streak", streak);
    let mx = st.gi("maxStreak").max(streak);
    st.put("maxStreak", mx);
    st.inc("kills", e.teams_a[foe].cells.iter().filter(|c| e.cells[**c].hp_now <= 0.0).count() as f64);
    st.inc("ex", tm.ex_used as f64);
    st.inc("cards", tm.cards_played as f64);
    st.inc("mana", tm.mana_spent);
    st.inc("dam", sum(0));
    st.inc("obs", sum(2));
    st.inc("heal", sum(1));
    if is_friend_type(b.battle_type) && won { st.inc("friendWin", 1.0); }
    if is_pwd_type(b.battle_type) && won { st.inc("pwdWin", 1.0); }
    // the log shows the type with UI_BattleType_Info: Draft is 6 and a Ranked match is stored as 7
    let ty = if truthy(b.rec.g("ranked")) { RANKED } else { b.battle_type };
    let mut recent: Vec<Value> = st.ga("recent").to_vec();
    recent.push(json!({ "battleType": ty, "isWin": won, "damage": jn(sum(0)), "shield": jn(sum(2)), "heal": jn(sum(1)) }));
    let n = recent.len().saturating_sub(RECENT_MAX);
    st.put("recent", Value::Array(recent.split_off(n)));
    let lineup = |x: usize| -> Value {
        let m = &b.meta[x];
        let xt = &e.teams_a[x];
        // an AI team's nickname is a language key (npcName_308): the log shows it as written, so store the English name
        let name = if m.user_id != 0 { xt.nickname.clone() } else { let l = row("Cfg_Language_Json", &xt.nickname); let en = text(l.g("en")); if en.is_empty() { xt.nickname.clone() } else { en } };
        let talents: Vec<Value> = xt.cells.iter().filter(|c| e.cells[**c].talent != 0).map(|c| json!({ "heroId": e.cells[*c].hero_id, "talentId": e.cells[*c].talent })).collect();
        let mut skins: Vec<Value> = xt.cells.iter().map(|c| json!(e.cells[*c].skin)).collect();
        skins.extend(xt.cells.iter().map(|c| json!(e.cells[*c].flash_card)));
        skins.extend(m.items.iter().map(|id| json!(m.flash_cards.get(id).copied().unwrap_or(0))));
        json!({ "userId": if m.user_id != 0 { m.user_id } else { n0v(&Value::from(xt.teamid.clone())) as i64 }, "nickName": name, "roleIds": xt.cells.iter().map(|c| e.cells[*c].hero_id).collect::<Vec<_>>(),
            "equipIds": xt.cells.iter().map(|c| e.cells[*c].init_items.first().copied().unwrap_or(0)).collect::<Vec<_>>(), "itemIds": m.items, "avatar": m.avatar, "heroTalents": talents, "skins": skins })
    };
    let winner = if over == NO_WINNER { 0 } else if b.meta[over].user_id != 0 { b.meta[over].user_id } else { n0v(&Value::from(e.teams_a[over].teamid.clone())) as i64 };
    let mut log: Vec<Value> = st.ga("log").to_vec();
    log.push(json!({ "ty": ty, "tvid": b.battle_id, "time": now_sec(), "winnerId": winner, "lineups": [lineup(t), lineup(foe)] }));
    let n = log.len().saturating_sub(RECENT_MAX);
    st.put("log", Value::Array(log.split_off(n)));
}

/// response1444 for one player: it ends the battle on the client (NewArenaController.OnRsp1444 -> result layers).
fn result_for(b: &Battle, me: usize) -> Value {
    let e = &b.engine;
    let over = e.over.unwrap();
    let won = over == me;
    let lose = if over == NO_WINNER { e.other(me) } else { e.other(over) };
    let mut player = load_player(b.meta[me].user_id);
    let lineup = player.as_ref().and_then(|p| p.ga("lineups").iter().find(|l| l.gi("used") == 1 && l.gi("itype") == 1).cloned());
    // Rewards: a win pays Cfg_GlobalConfig battleWinGold; stars, card stars, pass XP and crystals below. A skin trial and an event challenge
    // are practice: no gold, stars, cards, pass XP or task progress.
    let practice = b.battle_type == TRIAL || b.battle_type == ACTIVITY_BATTLE || is_friendly_type(b.battle_type);
    // A drafted deck (Draft mode) pays duelModebattleWinGold per win; its cards are borrowed, so they collect no card stars.
    let drafted = b.rec.ga("teams").iter().any(|t| t.g("deck").is_object());
    let mut awards: Vec<Value> = vec![];
    let mut win_gold = 0;
    let mut star_delta = 0;
    let mut card_star_change: Option<(Obj, Obj)> = None;
    let mut extra = Value::Object(Obj::new());
    let mut cheese: Option<Value> = None;
    let ranked = truthy(b.rec.g("ranked"));
    if !practice {
        if let Some(p) = player.as_mut() {
            win_gold = if won { n0v(&Value::from(global_str(if drafted { "duelModebattleWinGold" } else { "battleWinGold" }))) as i64 } else { 0 };
            star_delta = apply_result(p, b.battle_type, won, ranked);
            if !drafted { card_star_change = Some(apply_card_stars(p, b.battle_type, won, star_delta)); }
            // Profile "Card stats": Standard / Ranked / Draft battles, with the heroes, gear and battle items that took part
            if b.battle_type == STANDARD || b.battle_type == RANKED || b.battle_type == PEAK {
                let mode = if b.battle_type == PEAK || drafted { 2 } else if b.battle_type == RANKED || ranked { 1 } else { 0 };
                let ids: Vec<i64> = if drafted { e.teams_a[me].cells.iter().map(|c| e.cells[*c].hero_id).collect() } else { deck_card_ids(p) };
                record_card_battle(p, mode, won, &ids, crate::active::current_season());
            }
            if let Some(h) = RESULT_HOOKS.with(|m| m.borrow().get(&b.battle_type).cloned()) { extra = h(p, won, e, me); }
            if win_gold != 0 {
                let total = add_item(p, ITEM_GOLD, win_gold);
                // originAward = what was won, realAward = the bag item afterwards (the client stores realAward.itemnum as the new count).
                awards.push(json!({ "originAward": { "bagitem": { "itemid": ITEM_GOLD, "itemnum": win_gold, "flashCard": 0 } }, "realAward": { "bagitem": { "itemid": ITEM_GOLD, "itemnum": total, "flashCard": 0 } } }));
            }
            awards.extend(match_crystals(p, if ranked { RANKED } else { b.battle_type }, won)); // random crystal drop
            if won { cheese = crate::active::battle_cheese(p); } // battle pass XP
            let tm = &e.teams_a[me];
            let sum = |k: u8| -> i64 { (tm.cells.iter().map(|c| match k { 0 => e.cells[*c].stats.dam, 1 => e.cells[*c].stats.heal, _ => e.cells[*c].stats.obs }).sum::<f64>() + match k { 0 => tm.item_stats.dam, 1 => tm.item_stats.heal, _ => tm.item_stats.obs }) as i64 };
            crate::admin::event("battle", p.gi("userId"), json!({ "mode": b.battle_type, "won": won, "heroes": tm.cells.iter().map(|c| e.cells[*c].hero_id).collect::<Vec<_>>() }));
            let kills = e.teams_a[e.other(me)].cells.iter().filter(|c| e.cells[**c].hp_now <= 0.0).count() as i64;
            battle_task_progress(p, b.battle_type, won, kills, sum(0), sum(1), sum(2));
            save_player(p);
        }
    }
    let mut over_body = Obj::new();
    if let Some(p) = player.as_mut() {
        over_body.insert("newArena".into(), new_arena_msg(p));
        over_body.insert("standard".into(), ranking_msg(p, STANDARD));
        over_body.insert("ranking".into(), ranking_msg(p, if b.battle_type == STANDARD { STANDARD } else { RANKED }));
    }
    let team_logs: Vec<Value> = e.teams.iter().flat_map(|t| {
        let tm = &e.teams_a[*t];
        let mut v: Vec<Value> = tm.cells.iter().map(|c| { let c = &e.cells[*c]; json!({ "teamid": tm.teamid, "cellid": c.cellid, "dam": jn(c.stats.dam), "heal": jn(c.stats.heal), "obs": jn(c.stats.obs), "lv": c.lv, "equipLv": c.equip_lv }) }).collect();
        v.push(json!({ "teamid": tm.teamid, "cellid": "", "dam": jn(tm.item_stats.dam), "heal": jn(tm.item_stats.heal), "obs": jn(tm.item_stats.obs), "lv": 0, "equipLv": 0 }));
        v
    }).collect();
    let star: Vec<Value> = e.teams.iter().map(|t| {
        let tm = &e.teams_a[*t];
        let teamid = n0v(&Value::from(tm.teamid.clone())) as i64;
        // Card stars (cards.rs): our deck's old values and gains; other teams show their current stars with no gain (AI: 0).
        if *t == me {
            if let Some((before, after)) = &card_star_change { return json!({ "teamid": teamid, "stars": star_delta, "tfStars": 0, "cardStars": after, "cardOriginalStars": before }); }
        }
        let other = if b.meta[*t].user_id != 0 { load_player(b.meta[*t].user_id) } else { None };
        let mut stars = Obj::new();
        let mut none = Obj::new();
        for c in &tm.cells {
            let h = e.cells[*c].hero_id;
            stars.insert(h.to_string(), Value::from(other.clone().map(|mut o| card_star(&mut o, h)).unwrap_or(0)));
            none.insert(h.to_string(), Value::from(0));
        }
        json!({ "teamid": teamid, "stars": 0, "tfStars": 0, "cardStars": none, "cardOriginalStars": stars })
    }).collect();
    let mut over_obj = json!({
        "battleResult": if won { 1 } else { 2 }, // BattleStatus
        // endType 2 = forced end: PvpControlUILayer.OnRspFightEnd only leaves the board at once when it is set.
        "endType": if b.surrendered { 2 } else { 1 },
        // UxBattleResultLayer.OnExit: for 9 (Trial) it just closes. A trial reports itself as 8 (PracticeTraining), which takes the stats-screen path.
        "battleType": if b.battle_type == TRIAL { 8 } else { b.battle_type },
        // Per team: one entry per hero, then one for the battle items (cellid '').
        "showlogs": team_logs,
        "result": { "exCAs": {}, "inCAs": {}, "killRoles": e.teams_a[lose].cells.iter().filter(|c| e.cells[**c].hp_now <= 0.0).count(), "winGold": win_gold, "fsGold": 0, "star": star,
            "firstWinGold": 0, "goldenPassGold": 0, "difficultUpGold": 0, "battleBonusGold": 0 },
        "awards": awards, "cards": player.as_mut().map(|p| cards_msg(p)).unwrap_or_default(), "lables": [], "difficultUpStars": {},
    });
    for (k, v) in over_body { over_obj.put(&k, v); }
    if let Some(l) = &lineup { over_obj.put("lineup", l.clone()); }
    if let Value::Object(x) = &extra { for (k, v) in x { over_obj.put(k, v.clone()); } }
    let mut body = proto::with_defaults("Protocol.response1444", over_obj, 4);
    if let Some(m) = body.as_object_mut() {
        m.shift_remove("active"); // ActiveTaskModel.ParseActive: only when there is task data
        match cheese { Some(c) => { m.insert("cheese".into(), c); } None => { m.shift_remove("cheese"); } } // a default CheeseAward carries an empty award
        if lineup.is_none() { m.shift_remove("lineup"); }
    }
    body
}

/// Drop a player's running battle without a result (the tutorial restarts its level on reconnect: request2201).
pub fn abandon_battle(user_id: i64) {
    let Some(rc) = battle_of(user_id) else { return };
    let Ok(mut b) = rc.try_borrow_mut() else { return };
    b.finished = true;
    clear_slot(&mut b.ai_timer);
    clear_slot(&mut b.turn_timer);
    for t in b.engine.teams.clone() { let uid = b.meta[t].user_id; if uid != 0 { BATTLES.with(|m| m.borrow_mut().remove(&uid)); } }
    delete_rec(&b.battle_id);
    wgame!("battle {}: abandoned by {}", b.battle_id, user_id);
}

/// After a login with waitbattle = 1 the client waits for the battle push (1111 reconnect = 2).
pub fn resume_battle(s: &S) {
    if crate::cluster::resume_remote(s) { return; } // the battle runs on a host: it sends the reconnect itself
    let Some(rc) = battle_of(s.user_id.get()) else { return };
    if rc.try_borrow().map(|b| b.engine.over.is_some()).unwrap_or(true) { return; }
    let s2 = s.clone();
    set_timeout(1500, move || {
        if let Some(rc) = battle_of(s2.user_id.get()) { if let Ok(mut b) = rc.try_borrow_mut() { send_reconnect(&mut b, &s2, Value::from(0)); } }
    });
}

/// Battle state for a reconnecting client: response1111 with reconnect = 2 (BattleReconnectController.DoBattleReconnect).
pub fn send_reconnect(b: &mut Battle, s: &S, uid: Value) {
    let Some(me) = team_of_user(b, s.user_id.get()) else { return };
    b.sessions.insert(me, s.clone());
    b.client_busy_until = now_ms();
    let opt = |u: &Value| SendOpts { uid: Some(u.clone()), errcode: 0 };
    // Back during the opening-hand exchange: offer the dialog again as begin() does and leave the mulligan timer running.
    if b.started && !b.inits.is_empty() {
        let offer = !b.init_done.contains(&me);
        s.send_with(1111, json!({
            "pid": BEFORE_FIRST_TURN, "teams": b.engine.teams.iter().map(|x| b_team(b, *x, offer, Some(Viewer::Team(me)))).collect::<Vec<_>>(), "battleId": b.battle_id, "reconnect": 2, "roundIdx": 0,
            "teamid": b.engine.teams_a[b.engine.teams[0]].teamid, "roundEndTime": b.init_deadline, "battleType": b.battle_type, "levelId": b.rec.gi("tutorial"), "lookusers": [], "lookusernames": [],
        }), opt(&uid));
        wgame!("#{} battle {}: reconnect of {} during the mulligan{}", s.id, b.battle_id, b.engine.teams_a[me].teamid, if offer { ", offered again" } else { "" });
        return;
    }
    let ends_at = b.turn_ends_at.unwrap_or_else(|| now_ms() + turn_secs(&b.engine) * 1000);
    s.send_with(1111, json!({
        "pid": 1111, "teams": b.engine.teams.iter().map(|t| b_team(b, *t, false, Some(Viewer::Team(me)))).collect::<Vec<_>>(), "battleId": b.battle_id, "reconnect": 2, "roundIdx": b.engine.round_idx,
        "teamid": b.engine.teams_a[b.engine.turn_team].teamid, "roundEndTime": ends_at / 1000, "battleType": b.battle_type, "levelId": b.rec.gi("tutorial"), "lookusers": [], "lookusernames": [],
    }), opt(&uid));
    if b.started && b.turn_ends_at.is_some() { send_clock(s, b); } // else after_action below starts the clock
    wgame!("#{} battle {}: reconnect of {} (turn of {})", s.id, b.battle_id, b.engine.teams_a[me].teamid, b.engine.teams_a[b.engine.turn_team].teamid);
    if !b.started { begin(b); } else { after_action(b); }
    // their own card choice was open: the reconnected client has no window for it
    let show = match &b.engine.pending_choice { Some(p) if p.team == me => p.show.clone(), _ => None };
    if b.started { if let Some(show) = show { s.send(1112, json!({ "srvevents": pack_events(&[Ev { ty: "ShowChooseCardEvent".into(), body: show }]) })); } }
}

// ------------------------------------------------------------------------------------------------ matchmaking
struct Waiting { s: S, timer: Timer, recheck: Timer, since: i64 }
thread_local! { static QUEUE: RefCell<HashMap<i64, Vec<Waiting>>> = RefCell::new(HashMap::new()); }
fn ai_match_ms() -> u64 { (std::env::var("MT_AI_MATCH_SECS").ok().and_then(|v| v.parse::<f64>().ok()).unwrap_or(8.0) * 1000.0) as u64 }
/// With a cluster, a player first looks for an opponent behind the same node (their battle can run next to both of them); after this long
/// they take anyone: any human is better than the AI.
fn match_local_ms() -> i64 { (std::env::var("MT_CLUSTER_MATCH_LOCAL_WAIT_SECS").ok().and_then(|v| v.parse::<f64>().ok()).unwrap_or(4.0) * 1000.0) as i64 }

pub fn leave_queue(user_id: i64) {
    QUEUE.with(|q| {
        let mut q = q.borrow_mut();
        for list in q.values_mut() {
            if let Some(i) = list.iter().position(|w| w.s.user_id.get() == user_id) { list[i].timer.cancel(); list[i].recheck.cancel(); list.remove(i); }
        }
        q.retain(|_, l| !l.is_empty());
    });
}

/// Who waits in queue `key` for `uid`: someone at the same spot (behind the same node / direct), else, once `accept_any` (the newcomer waited
/// long enough) or the other waited long enough, anyone.
fn find_partner(key: i64, uid: i64, accept_any: bool) -> Option<S> {
    let spot = crate::cluster::session_spot(uid);
    let now = now_ms();
    let local = match_local_ms();
    QUEUE.with(|q| q.borrow().get(&key).and_then(|l| {
        let ok = |w: &&Waiting| w.s.user_id.get() != uid && !w.s.is_destroyed();
        l.iter().filter(ok).find(|w| crate::cluster::spot_of(&w.s) == spot)
            .or_else(|| l.iter().filter(ok).find(|w| accept_any || now - w.since >= local))
            .map(|w| w.s.clone())
    }))
}

fn pair(a: S, b: S, battle_type: i64, ranked: bool) {
    leave_queue(a.user_id.get());
    leave_queue(b.user_id.get());
    wgame!("match: {} vs {} (type {}{})", a.user_id.get(), b.user_id.get(), battle_type, if ranked { ", ranked" } else { "" });
    set_timeout(1000, move || start_battle(&[a, b], battle_type, None, StartOpts { ranked, ..Default::default() }));
}

/// No star window: in each queue (casual / ranked stay apart) a new player meets whoever is waiting there: any human is better than the AI.
pub fn join_queue(s: &S, battle_type: i64) {
    let uid = s.user_id.get();
    leave_queue(uid);
    if battle_of(uid).is_some() { return; }
    let me = load_player(uid);
    // Ranked Standard players have their own queue: ranked meets ranked, casual meets casual.
    let ranked = battle_type == STANDARD && crate::rankedmode::is_ranked_mode(me.as_ref());
    let key = if ranked { crate::rankedmode::RANKED_QUEUE } else { battle_type };
    if let Some(o) = find_partner(key, uid, false) { pair(o, s.clone(), battle_type, ranked); return; }
    let s2 = s.clone();
    let timer = set_timeout(ai_match_ms(), move || {
        leave_queue(s2.user_id.get());
        if !s2.is_destroyed() { start_battle(&[s2.clone()], battle_type, None, StartOpts { ranked, ..Default::default() }); }
    });
    // waited long enough for a neighbour: take anyone who is waiting now
    let s3 = s.clone();
    let recheck = set_timeout(match_local_ms().max(0) as u64 + 20, move || {
        if s3.is_destroyed() { return; }
        if let Some(o) = find_partner(key, s3.user_id.get(), true) { pair(o, s3.clone(), battle_type, ranked); }
    });
    QUEUE.with(|q| q.borrow_mut().entry(key).or_default().push(Waiting { s: s.clone(), timer, recheck, since: now_ms() }));
}

// ------------------------------------------------------------------------------------------------ restore / Battle TV
/// A battle as it was set up, from its record (started, opening hands dealt; no actions applied yet).
pub fn rebuild(rec: Value) -> Result<B, String> {
    let (engine, meta) = assemble(&rec, None)?;
    let trial = if rec.g("trial").is_object() { Some(rec.g("trial").clone()) } else { None };
    let mulligan = truthy(rec.g("mulligan"));
    let draw_init = rec.gi("drawInit") as usize;
    let b = new_battle(rec, engine, meta, trial);
    {
        let mut g = b.borrow_mut();
        boot(&mut g);
        if mulligan {
            for t in g.engine.teams.clone() { let h = g.engine.deal_init(t, draw_init); g.inits.insert(t, h); }
            g.init_done.clear();
        }
    }
    Ok(b)
}

fn tv_dir() -> std::path::PathBuf { let d = battle_dir_pub().join("tv"); let _ = std::fs::create_dir_all(&d); d }
const TV_DAYS: i64 = 7;
/// Finished battles are kept for Battle TV (request1140: Circle battle shares) as long as circle.rs keeps shares (7 days).
fn keep_for_tv(b: &Battle) {
    let from = battle_dir_pub().join(format!("{}.json", b.battle_id));
    if b.battle_type == 4 || b.battle_type == TRIAL { let _ = std::fs::remove_file(from); return; }
    let to = tv_dir().join(format!("{}.json", b.battle_id));
    if let Err(e) = std::fs::rename(&from, &to) { wwarn!("battle {}: not kept for TV ({})", b.battle_id, e); return; }
    // Old replays go at most once an hour: the folder holds a week of battles, and listing and checking all of them at every battle end
    // grew with the number of battles.
    thread_local! { static LAST_SWEEP: std::cell::Cell<Option<std::time::Instant>> = const { std::cell::Cell::new(None) }; }
    if LAST_SWEEP.with(|t| t.get()).map(|t| t.elapsed().as_secs() < 3600).unwrap_or(false) { return; }
    LAST_SWEEP.with(|t| t.set(Some(std::time::Instant::now())));
    let old = std::time::SystemTime::now() - std::time::Duration::from_secs((TV_DAYS * 86400) as u64);
    if let Ok(rd) = std::fs::read_dir(tv_dir()) {
        for f in rd.flatten() { if f.metadata().and_then(|m| m.modified()).map(|m| m < old).unwrap_or(false) { let _ = std::fs::remove_file(f.path()); } }
    }
}
fn safe_id(id: &str) -> String { id.rsplit(['/', '\\']).next().unwrap_or("").to_string() }

/// The talents and card frames of a kept battle's teams, for battle log entries stored without them: userId -> {talents, frames}.
pub fn tv_looks(battle_id: &str) -> Value {
    let mut out = Obj::new();
    let file = tv_dir().join(format!("{}.json", safe_id(battle_id)));
    let Ok(txt) = std::fs::read_to_string(&file) else { return Value::Object(out) };
    let Ok(rec) = serde_json::from_str::<Value>(&txt) else { wwarn!("battle {battle_id}: no talents / frames for the log (bad record)"); return Value::Object(out) };
    let mut e = Engine::new("tv", EngineOpts::default());
    for (i, spec) in rec.ga("teams").iter().enumerate() {
        if !spec.g("human").is_object() || i > 1 { continue; }
        let deck = if spec.g("deck").is_object() { Some(Deck::from_value(spec.g("deck"))) } else { None };
        player_team(&mut e, i, spec.g("human"), deck.as_ref());
        let tm = &e.teams_a[i];
        out.insert(spec.g("human").gt("userId"), json!({
            "talents": tm.cells.iter().filter(|c| e.cells[**c].talent != 0).map(|c| json!({ "heroId": e.cells[*c].hero_id, "talentId": e.cells[*c].talent })).collect::<Vec<_>>(),
            "frames": tm.cells.iter().map(|c| e.cells[*c].flash_card).collect::<Vec<_>>() }));
    }
    Value::Object(out)
}
pub fn battle_dir_pub() -> std::path::PathBuf { let d = config().data_dir.join("battles"); let _ = std::fs::create_dir_all(&d); d }

/// Battle TV: replay a finished battle's record into its opening response1111 and the whole (unmasked) event stream.
pub fn tv_replay(battle_id: &str) -> Option<Value> {
    if battle_id.is_empty() || !battle_id.chars().all(|c| c.is_alphanumeric() || c == '_' || c == '-') { return None; }
    let file = tv_dir().join(format!("{}.json", safe_id(battle_id)));
    let rec: Value = serde_json::from_str(&std::fs::read_to_string(&file).ok()?).ok()?;
    let rc = rebuild(rec.clone()).ok()?;
    let mut b = rc.borrow_mut();
    let first = b.engine.teams[0];
    // An AI team's nickname is a language key the replay header shows as written: send the English name.
    let named = |b: &Battle, mut x: Value, t: usize| -> Value {
        if b.meta[t].user_id == 0 { let nick = &b.engine.teams_a[t].nickname; let en = text(row("Cfg_Language_Json", nick).g("en")); x.put("nickname", if en.is_empty() { nick.clone() } else { en }); }
        x
    };
    let rsp1111 = json!({ "pid": 1111, "teams": b.engine.teams.iter().map(|t| named(&b, b_team(&b, *t, false, None), *t)).collect::<Vec<_>>(), "battleId": rec.gs("battleId"), "reconnect": 1, "roundIdx": 0,
        "teamid": b.engine.teams_a[first].teamid, "roundEndTime": 0, "battleType": rec.gi("battleType"), "levelId": 0, "lookusers": [], "lookusernames": [] });
    // The client plays the mulligan of a replay from card events: each team's offered hand as CardEventType 4 InitCardBegin, and its kept hand as 5
    // InitCardFinish, which closes it.
    let mut evs: Vec<Ev> = vec![];
    for t in b.engine.teams.clone() {
        if let Some(h) = b.inits.get(&t) {
            evs.push(Ev { ty: "CardGroupEvent".into(), body: json!({ "teamid": b.engine.teams_a[t].teamid, "skuid": "", "cards": h.iter().map(|c| b.engine.b_card(*c, 4)).collect::<Vec<_>>() }) });
        }
    }
    for a in rec.ga("actions") {
        if a.has("rng") { b.engine.rng_state = a.gi("rng") as i32; }
        let st = InitState { inits: b.inits.clone() };
        if a.gs("op") == "finishInit" {
            apply_act(&mut b.engine, &st, a);
            b.engine.take_events();
            let t = b.engine.teams.get(a.gi("t") as usize).copied().unwrap_or(0);
            evs.push(Ev { ty: "CardGroupEvent".into(), body: json!({ "teamid": b.engine.teams_a[t].teamid, "skuid": "", "cards": b.engine.teams_a[t].cards_now.iter().map(|c| b.engine.b_card(*c, 5)).collect::<Vec<_>>() }) });
            continue;
        }
        if a.gs("op") == "startFight" {
            b.engine.take_events(); // the mulligan's own events: the hands go out with StartFightEvent
            let teams: Vec<Value> = b.engine.teams.iter().map(|t| named(&b, b_team(&b, *t, false, None), *t)).collect();
            evs.push(Ev { ty: "StartFightEvent".into(), body: json!({ "teams": teams }) });
            evs.extend(b.start_events.clone().unwrap_or_default());
            b.inits.clear();
        }
        apply_act(&mut b.engine, &st, a);
        evs.extend(b.engine.take_events());
    }
    let e = &b.engine;
    let showlogs: Vec<Value> = e.teams.iter().flat_map(|t| {
        let tm = &e.teams_a[*t];
        let mut v: Vec<Value> = tm.cells.iter().map(|c| { let c = &e.cells[*c]; json!({ "teamid": tm.teamid, "cellid": c.cellid, "dam": jn(c.stats.dam), "heal": jn(c.stats.heal), "obs": jn(c.stats.obs), "lv": c.lv, "equipLv": c.equip_lv }) }).collect();
        v.push(json!({ "teamid": tm.teamid, "cellid": "", "dam": jn(tm.item_stats.dam), "heal": jn(tm.item_stats.heal), "obs": jn(tm.item_stats.obs), "lv": 0, "equipLv": 0 }));
        v
    }).collect();
    let win = match e.over { Some(o) if o != NO_WINNER => n0v(&Value::from(e.teams_a[o].teamid.clone())) as i64, _ => 0 };
    let mut watched = evs;
    for ev in watched.iter_mut() { if ev.ty == "ShowChooseCardEvent" && ev.body.gi("kind") == 2 { ev.body.put("ty", 2); } }
    let packed = pack_events(&watched);
    Some(json!({ "rsp1111": rsp1111, "srvevents": packed, "showlogs": showlogs, "winTeamid": win, "winStars": 0, "failStars": 0 }))
}

/// A battle rebuilt from its record and brought to where it was: same teams, same seed, same start, then every recorded action with its RNG
/// state. Registers nothing and sends nothing (the clients saw these events already).
pub fn rebuild_replayed(rec: &Value) -> Result<B, String> {
    let rc = rebuild(rec.clone())?;
    {
        let mut b = rc.borrow_mut();
        b.start_events = None;
        for a in rec.ga("actions") {
            if a.has("rng") { b.engine.rng_state = a.gi("rng") as i32; }
            if a.gs("op") == "startFight" { b.inits.clear(); b.init_done.clear(); b.started = true; }
            let st = InitState { inits: b.inits.clone() };
            apply_act(&mut b.engine, &st, a);
            if a.gs("op") == "finishInit" { let t = b.engine.teams.get(a.gi("t") as usize).copied().unwrap_or(0); b.init_done.insert(t); }
        }
        b.engine.take_events();
    }
    Ok(rc)
}

/// Rebuild the battles that were running when the server stopped (data/battles/*.json): same teams, same seed, same start, then every
/// recorded action with its RNG state. Players get them back through the normal login reconnect (waitbattle + 1111).
pub fn restore_battles() {
    let Ok(rd) = std::fs::read_dir(battle_dir_pub()) else { return };
    for f in rd.flatten() {
        let path = f.path();
        if path.extension().and_then(|x| x.to_str()) != Some("json") { continue; }
        let name = path.file_name().map(|n| n.to_string_lossy().to_string()).unwrap_or_default();
        let res: Result<(), String> = (|| {
            let rec: Value = serde_json::from_str(&std::fs::read_to_string(&path).map_err(|e| e.to_string())?).map_err(|e| e.to_string())?;
            let rc = rebuild_replayed(&rec)?;
            let b = rc.borrow_mut();
            if b.engine.over.is_some() { let _ = std::fs::remove_file(&path); return Ok(()); }
            for t in b.engine.teams.clone() { let uid = b.meta[t].user_id; if uid != 0 { BATTLES.with(|m| m.borrow_mut().insert(uid, rc.clone())); } }
            wgame!("battle {} restored after {} action(s): round {}, turn of {}", rec.gs("battleId"), rec.ga("actions").len(), b.engine.round_idx, b.engine.teams_a[b.engine.turn_team].teamid);
            Ok(())
        })();
        if let Err(e) = res { wwarn!("battle file {}: not restored ({})", name, e); }
    }
}
