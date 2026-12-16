//! Battles: matchmaking (1443) -> battle start push (1111) -> server-authoritative turn loop (1112 events).
//! Protocol: docs/PROTOCOL.md §3. Rules: battle_engine*.rs (config scripts via script.rs).
use crate::battle_engine::*;
use crate::cfg::{global_str, row, rows, table, rows_shared};
use crate::config::config;
use crate::game::*;
use crate::jx::*;
use crate::names::shown_name;
use crate::proto;
use crate::replay::{apply_act, InitState};
use crate::script::V;
use crate::util::*;
use crate::{wgame, winfo, wwarn};
use crate::script::n0;
use serde_json::{json, Value};
use std::cell::RefCell;
use std::collections::{HashMap, HashSet};
use std::rc::Rc;

pub use crate::battle_flow::*;

#[derive(Default, Clone)]
pub struct TeamMeta {
    /// 0 = AI
    pub user_id: i64,
    pub avatar: String,
    pub player_lv: i64,
    pub equip_lv: HashMap<String, i64>,
    /// card back, monument, emotes in use (collects.rs); the opponent sees them
    pub my_collects: Vec<i64>,
    /// item id -> flash card on it (player.flashCards), for BTeam.bagItems
    pub flash_cards: HashMap<i64, i64>,
    /// the team's battle items as Cfg_Item ids (BTeam.items): the result screen draws one card per entry
    pub items: Vec<i64>,
    /// the lineup's item slots (0 = empty slot), always 2+ entries (BTeam.bagItems)
    pub slots: Vec<i64>,
}

pub struct Watcher { pub s: S, pub name: String, pub team: String }

pub struct Battle {
    pub battle_id: String,
    pub battle_type: i64,
    pub engine: Engine,
    /// test only (MT_TEST_FULL_EX): the turn whose energy was already filled
    pub ex_filled_for: Option<String>,
    /// Turn whose clock (response1117) was sent, and when that turn ends (ms).
    pub clock_for: Option<String>,
    pub turn_ends_at: Option<i64>,
    pub turn_began: Option<i64>,
    /// Cards played in this turn, and the players whose last turn ran out without one (turnclock.rs).
    pub turn_cards: i64,
    pub away: HashSet<usize>,
    pub meta: Vec<TeamMeta>,
    /// Human players' connections (AI teams have none). Re-bound on reconnect.
    pub sessions: HashMap<usize, S>,
    /// Humans whose battle scene is loaded (request1605 ty 1).
    pub ready: HashSet<usize>,
    pub started: bool,
    pub finished: bool,
    pub surrendered: bool,
    pub ai_timer: Option<Timer>,
    /// Spectators already counted for the "spectate N battles" task.
    pub spectate_counted: HashSet<i64>,
    /// Spectators (request1130), by userId: they get every frame with both hands masked.
    pub watchers: HashMap<i64, Watcher>,
    /// The trial setup (BattleType.Trial), for the sandbox menu and its reset.
    pub trial: Option<Value>,
    /// Users that sent an emote in this battle (event task: send emotes in N matches).
    pub emoted: HashSet<i64>,
    /// Teams that asked to skip this turn's hero chat (request1123).
    pub skip_chat: HashSet<String>,
    pub timer_for: Option<String>,
    pub last_show: i64,
    /// Mulligan: each human's offered opening hand until its DiscardEvent (or the deadline).
    pub inits: HashMap<usize, Vec<usize>>,
    pub init_deadline: i64,
    /// Humans that answered the mulligan.
    pub init_done: HashSet<usize>,
    pub start_events: Option<Vec<Ev>>,
    pub client_busy_until: i64,
    pub turn_timer: Option<Timer>,
    /// How to rebuild this battle after a server restart (see replay.rs): the BattleRec as JSON.
    pub rec: Value,
    /// A handle to the battle's own cell, for timers.
    pub me: std::rc::Weak<RefCell<Battle>>,
    /// Running on a battle host (cluster.rs): the central server owns the saved record and settles the result, so this copy streams each
    /// action to it instead of saving, and ends with a message instead of settling.
    pub hosted: bool,
}
pub type B = Rc<RefCell<Battle>>;

/// A deck that does not come from the player's saved lineup (Draft mode, peak.rs): heroes in board order with their gear and
/// talent, and the battle items (Cfg_Item ids).
#[derive(Clone, Debug, Default)]
pub struct DeckHero { pub hero_id: i64, pub lv: i64, pub skin: i64, pub equip_id: i64, pub equip_lv: i64, pub talent_id: i64 }
#[derive(Clone, Debug, Default)]
pub struct Deck { pub heroes: Vec<DeckHero>, pub items: Vec<i64> }
impl Deck {
    pub fn to_value(&self) -> Value {
        json!({ "heroes": self.heroes.iter().map(|h| json!({ "heroId": h.hero_id, "lv": h.lv, "skin": h.skin, "equipId": h.equip_id, "equipLv": h.equip_lv, "talentId": h.talent_id })).collect::<Vec<_>>(), "items": self.items })
    }
    pub fn from_value(v: &Value) -> Deck {
        Deck { heroes: v.ga("heroes").iter().map(|h| DeckHero { hero_id: h.gi("heroId"), lv: h.gi("lv"), skin: h.gi("skin"), equip_id: h.gi("equipId"), equip_lv: h.gi("equipLv"), talent_id: h.gi("talentId") }).collect(),
            items: v.ga("items").iter().map(|x| int(x)).collect() }
    }
}

// Live battles are stored here after every action and rebuilt from it at startup (restore_battles).
fn battle_dir() -> std::path::PathBuf { let d = config().data_dir.join("battles"); let _ = std::fs::create_dir_all(&d); d }
fn rec_file(id: &str) -> std::path::PathBuf { battle_dir().join(format!("{id}.json")) }
pub fn save_rec(b: &Battle) {
    if b.hosted { return; }
    if let Err(e) = std::fs::write(rec_file(&b.battle_id), serde_json::to_vec(&b.rec).unwrap_or_default()) { wwarn!("battle {}: could not save ({})", b.battle_id, e); }
}
pub fn delete_rec(id: &str) { let _ = std::fs::remove_file(rec_file(id)); }

/// Every state change of a battle goes through here: recorded (with the RNG state it starts from), applied, saved.
pub fn act(b: &mut Battle, mut a: Value) -> i64 {
    a.put("rng", b.engine.rng_state);
    b.rec.arr_mut("actions").push(a.clone());
    let st = InitState { inits: b.inits.clone() };
    let err = apply_act(&mut b.engine, &st, &a);
    if b.hosted { crate::cluster::host_act(&b.battle_id, &a); } else { save_rec(b); }
    err
}
/// Index of a team in engine order (0 moves first); teams are arena indices 0 and 1.
pub fn ti(_b: &Battle, t: usize) -> usize { t }

thread_local! {
    pub static BATTLES: RefCell<HashMap<i64, B>> = RefCell::new(HashMap::new());
    pub static NEXT_BATTLE: std::cell::Cell<i64> = std::cell::Cell::new(1);
    /// True while rebuild() sets up a battle from before hero levels gave stats (BattleRec.lvStats).
    static OLD_STATS: std::cell::Cell<bool> = std::cell::Cell::new(false);
}
pub fn set_old_stats(v: bool) { OLD_STATS.with(|o| o.set(v)); }
pub fn battle_of(uid: i64) -> Option<B> { BATTLES.with(|m| m.borrow().get(&uid).cloned()) }
/// Every running battle once (a battle is registered under each of its players).
pub fn all_battles() -> Vec<B> {
    let mut out: Vec<B> = vec![];
    BATTLES.with(|m| for b in m.borrow().values() { if !out.iter().any(|x| Rc::ptr_eq(x, b)) { out.push(b.clone()); } });
    out
}

// ------------------------------------------------------------------------------------------------ teams
fn f2(v: &Value) -> f64 { n0v(v) }
/// `Number(x) || 0`
pub fn n0v(v: &Value) -> f64 { let n = num(v); if n.is_nan() { 0.0 } else { n } }

pub fn make_cell(e: &mut Engine, team: usize, pos: i64, hero_id: i64, lv: i64, roleuid: &str, skin: i64, equip_id: i64) -> usize {
    let h = row("Cfg_Hero_Json", hero_id);
    let old = OLD_STATS.with(|o| o.get());
    let lvrow = { let r = row("Cfg_HeroLvUp_Json", hero_id * 100 + if old { 1 } else { lv }); if r.is_null() { row("Cfg_HeroLvUp_Json", hero_id * 100 + 1) } else { r } };
    let hp = { let x = f2(lvrow.g("hpMax")); if x != 0.0 { x } else { 100.0 } };
    let atk = { let x = f2(lvrow.g("attack")); if x != 0.0 { x } else { 10.0 } };
    let mx = { let x = f2(h.g("max_anger")); if x != 0.0 { x } else { 100.0 } };
    let cellid = format!("{}_{}", e.teams_a[team].teamid, pos);
    let c = BCell { team, cellid, pos, hero_id, lv, hp_base: hp, hp_now: hp, atk_base: atk, anger: f2(h.g("init_anger")), anger_max: mx,
        skin: if skin != 0 { skin } else { hero_id * 10 }, roleuid: roleuid.to_string(), init_items: if equip_id != 0 { vec![equip_id] } else { vec![] }, talent: 0,
        states: vec![], temps: Default::default(), used_items: vec![], last_damage: 0.0, hurt: 0.0, taken: 0.0, stats: Stats::default(), equip_lv: 1, flash_card: 0 };
    let i = e.cells.len();
    e.cells.push(c);
    e.teams_a[team].cells.push(i);
    i
}

pub fn new_card(e: &mut Engine, uid: &str, skill_id: i64, team: usize, owner: Option<usize>) -> usize {
    let i = e.cards.len();
    e.cards.push(BCard { uid: uid.to_string(), skill_id, team, owner_cell: owner, states: vec![], temps: Default::default(), level: 1, parent: None });
    i
}

/// Battle items are stored as their card skill (Cfg_Item.para1); the deck script turns team initItems into cards.
fn item_skills(item_ids: &[i64]) -> Vec<i64> {
    item_ids.iter().map(|id| f2(row("Cfg_Item_Json", *id).g("para1")) as i64).filter(|id| *id != 0 && !row("Cfg_SkillDefine_Json", *id).is_null()).collect()
}
pub fn set_items(e: &mut Engine, meta: &mut TeamMeta, t: usize, item_ids: &[i64]) {
    let mut slots: Vec<i64> = item_ids.iter().map(|id| if *id != 0 && !row("Cfg_Item_Json", *id).is_null() { *id } else { 0 }).collect();
    while slots.len() < 2 { slots.push(0); } // a lineup saved without items has itemsid []
    meta.slots = slots;
    let ids: Vec<i64> = item_ids.iter().copied().filter(|id| *id != 0 && !row("Cfg_Item_Json", *id).is_null()).collect();
    meta.items = ids.clone();
    e.teams_a[t].init_items = item_skills(&ids);
}

pub fn finish_team(e: &mut Engine, t: usize) {
    // Dev: MT_START_ANGER=100 starts every hero with that much energy (EX testing).
    if let Ok(v) = std::env::var("MT_START_ANGER") { if !v.is_empty() { for c in e.teams_a[t].cells.clone() { e.cells[c].anger = e.cells[c].anger_max.min(n0(&v)); } } }
    let im = n0(&global_str("initMana"));
    e.teams_a[t].mana_base = if im != 0.0 { im } else { 3.0 };
    e.teams_a[t].mana_now = e.teams_a[t].mana_base;
    // EX skill per hero (skill_type 3), usable when the hero's energy is full. A talent brings its own skill list.
    for c in e.teams_a[t].cells.clone() {
        let tal = e.cells[c].talent;
        let from_talent = if tal != 0 { row("Cfg_HeroTalent_Json", tal).gt("skill") } else { String::new() };
        let list = if !from_talent.is_empty() { from_talent } else { row("Cfg_Hero_Json", e.cells[c].hero_id).gt("skills") };
        let ex = list.split(';').map(|x| n0(x) as i64).find(|id| f2(row("Cfg_SkillDefine_Json", *id).g("skill_type")) == 3.0);
        if let Some(ex) = ex {
            let uid = format!("skillex{}", e.cells[c].cellid.replace('_', "x"));
            let ci = new_card(e, &uid, ex, t, Some(c));
            e.teams_a[t].bigskills.push(ci);
        }
    }
}

fn set_team(e: &mut Engine, idx: usize, teamid: &str, is_npc: bool, nickname: &str, triggerevent: i64) {
    e.teams_a[idx] = BTeam::new(teamid, is_npc, nickname, triggerevent);
}

/// Fill a team from a given deck (Draft).
fn deck_team(e: &mut Engine, meta: &mut TeamMeta, t: usize, deck: &Deck) {
    for (i, h) in deck.heroes.iter().take(4).enumerate() {
        let ru = format!("{}_{}", e.teams_a[t].teamid, h.hero_id);
        let c = make_cell(e, t, i as i64 + 1, h.hero_id, h.lv, &ru, h.skin, h.equip_id);
        e.cells[c].equip_lv = if h.equip_lv != 0 { h.equip_lv } else { 1 };
        e.cells[c].talent = h.talent_id;
    }
    set_items(e, meta, t, &deck.items);
    finish_team(e, t);
}

fn used_lineup(p: &Value) -> Value {
    let ls = p.ga("lineups");
    ls.iter().find(|l| l.gi("used") == 1 && l.gi("itype") == 1).or_else(|| ls.first()).cloned().unwrap_or(Value::Null)
}

pub fn player_team(e: &mut Engine, t: usize, p: &Value, deck: Option<&Deck>) -> TeamMeta {
    let uid = p.gi("userId");
    // a snapshot carries the name as shown (badge included), taken where the player data is: a battle host has none to look it up in
    let shown = match p.get("shownName").and_then(|v| v.as_str()) { Some(n) => n.to_string(), None => shown_name(uid, p.gs("nickname"), None) };
    set_team(e, t, &uid.to_string(), false, &shown, 0);
    let mut meta = TeamMeta::default();
    if let Some(d) = deck { deck_team(e, &mut meta, t, d); return meta; }
    let lineup = used_lineup(p);
    for (i, m) in lineup.ga("members").iter().enumerate() {
        let Some(r) = p.ga("roles").iter().find(|x| x.gs("roleuid") == m.gs("roleuid")) else { continue };
        let c = make_cell(e, t, i as i64 + 1, r.gi("rolecfgid"), r.gi("rolelv"), r.gs("roleuid"), r.gi("skin"), m.gi("equipId"));
        e.cells[c].equip_lv = p.ga("equips").iter().find(|x| x.gi("equipId") == m.gi("equipId")).map(|x| x.gi("equipLv")).unwrap_or(1);
        e.cells[c].talent = { let x = m.gi("talentId"); if x != 0 { x } else { r.gi("talentInUse") } };
        e.cells[c].flash_card = r.gi("flashCard");
    }
    let items: Vec<i64> = lineup.ga("itemsid").iter().map(|x| int(x)).collect();
    set_items(e, &mut meta, t, &items);
    finish_team(e, t);
    meta
}

/// Lineup strength for matchmaking ("lineupStar"): 100 per hero level + 30 per gear level of the active lineup.
pub fn lineup_star(p: &Value) -> f64 {
    let lineup = used_lineup(p);
    let mut s = 0.0;
    for m in lineup.ga("members") {
        s += 100.0 * p.ga("roles").iter().find(|r| r.gs("roleuid") == m.gs("roleuid")).map(|r| r.gf("rolelv")).unwrap_or(1.0);
        s += 30.0 * p.ga("equips").iter().find(|x| x.gi("equipId") == m.gi("equipId")).map(|x| x.gf("equipLv")).unwrap_or(0.0);
    }
    s
}

/// AI opponent = a Cfg_ArenaNPC row. Matchable PvP AIs have matchNpc = 1 and isPvpAI = 1; lineupIntensity is their strength.
pub fn pick_npc(strength: f64) -> Value {
    let npcs: Vec<Value> = rows_shared("Cfg_ArenaNPC_Json").into_iter().filter(|r| r.gi("matchNpc") == 1 && r.gi("isPvpAI") == 1).map(|r| (*r).clone()).collect();
    let row_ = rows_shared("Cfg_LineupStarMatch_Json").into_iter().find(|r| f2(r.g("lineupStarLowerInterval")) <= strength && strength <= f2(r.g("lineupStarUpperInterval")));
    let want = row_.map(|r| f2(r.g("aiIntensity"))).unwrap_or(0.0);
    let mut bands: Vec<f64> = vec![];
    for r in &npcs { let x = f2(r.g("lineupIntensity")); if !bands.contains(&x) { bands.push(x); } }
    if bands.is_empty() { return Value::Null; }
    let mut best = bands[0];
    for b in &bands { if (b - want).abs() < (best - want).abs() { best = *b; } }
    let band: Vec<&Value> = npcs.iter().filter(|r| f2(r.g("lineupIntensity")) == best).collect();
    band[(rand::random::<f64>() * band.len() as f64).floor() as usize % band.len()].clone()
}

pub fn npc_team(e: &mut Engine, t: usize, npc: &Value, deck: Option<&Deck>) -> TeamMeta {
    set_team(e, t, &text(npc.g("id")), true, &text(npc.g("name_language")), f2(npc.g("triggerevent")) as i64);
    let mut meta = npc_meta(npc);
    if let Some(d) = deck { deck_team(e, &mut meta, t, d); return meta; }
    for i in 0..4 {
        let hero_id = f2(npc.g(&format!("heroId{i}"))) as i64;
        if hero_id == 0 { continue; }
        let lv = { let x = f2(npc.g(&format!("heroLv{i}"))) as i64; if x != 0 { x } else { 1 } };
        let ru = format!("{}_{}", e.teams_a[t].teamid, hero_id);
        let c = make_cell(e, t, i as i64 + 1, hero_id, lv, &ru, f2(npc.g(&format!("heroSkin{i}"))) as i64, f2(npc.g(&format!("equip{i}"))) as i64);
        e.cells[c].equip_lv = { let x = f2(npc.g(&format!("equipLv{i}"))) as i64; if x != 0 { x } else { 1 } };
    }
    set_items(e, &mut meta, t, &[f2(npc.g("prop1")) as i64, f2(npc.g("prop2")) as i64]);
    finish_team(e, t);
    meta
}
pub fn npc_meta(npc: &Value) -> TeamMeta { TeamMeta { user_id: 0, avatar: text(npc.g("portrait")), player_lv: 1, ..Default::default() } }
/// The player data a team was built from (BattleRec.teams[].human).
pub fn snapshot(p: &Value) -> Value {
    json!({ "userId": p.g("userId"), "nickname": p.g("nickname"), "shownName": shown_name(p.gi("userId"), p.gs("nickname"), Some(p)), "avatar": p.g("avatar"), "playerLv": p.g("playerLv"), "roles": p.g("roles"), "equips": p.g("equips"), "lineups": p.g("lineups") })
}

// ------------------------------------------------------------------------------------------------ messages
// hpmax / atk are the bases: the client adds the cell's and team's LE1-LE4 buffs itself.
pub fn b_cell(e: &Engine, c: usize) -> Value {
    let c = &e.cells[c];
    json!({
        "roleuid": c.roleuid, "pos": c.pos, "cellid": c.cellid, "name": "", "hpmax": jn(c.hp_base), "hpnow": jn(c.hp_now), "anger": jn(c.anger),
        "angermax": jn(c.anger_max), "atk": jn(c.atk_base), "heroid": c.hero_id, "career": f2(row("Cfg_Hero_Json", c.hero_id).g("heroType")) as i64,
        "lastdamage": 0, "lv": c.lv, "states": c.states.iter().map(|s| e.b_state_msg(*s)).collect::<Vec<_>>(),
        "equips": c.init_items.iter().map(|id| json!({ "equipId": id, "equipLv": c.equip_lv })).collect::<Vec<_>>(), "skin": c.skin, "flashCard": c.flash_card, "talentId": c.talent,
    })
}

#[derive(Clone, Copy)]
pub enum Viewer { Team(usize), Watching(usize) }

pub const MASK_CARD: i64 = 1000;
pub fn masking(b: &Battle) -> bool { humans(b).len() > 1 && std::env::var("MT_SHOW_HANDS").is_err() }
pub fn humans(b: &Battle) -> Vec<usize> { b.engine.teams.iter().copied().filter(|t| !b.engine.teams_a[*t].is_npc).collect() }

pub fn b_team(b: &Battle, t: usize, with_init: bool, viewer: Option<Viewer>) -> Value {
    // A spectator's client treats the watched player as its own team and draws that hand face up, so it gets that hand and not the other one.
    let hide = match viewer { Some(Viewer::Watching(w)) => w != t, Some(Viewer::Team(v)) => v != t && masking(b), None => false };
    let e = &b.engine;
    let tm = &e.teams_a[t];
    let m = &b.meta[t];
    let card = |c: usize, ty: i64| -> Value { let mut v = e.b_card(c, ty); if hide { v.put("cardid", MASK_CARD); v.put("states", json!([])); } v };
    let offer = if with_init { b.inits.get(&t) } else { None };
    json!({
        // manamax = the base without the max-mana states: the client keeps it as Team.baseManaMax and adds its own sum of LE30
        "mananow": jn(tm.mana_now), "manamax": jn(tm.mana_base), "teamid": tm.teamid, "cardnum": tm.cards_lib.len(), "nickname": tm.nickname,
        "states": tm.states.iter().map(|s| e.b_state_msg(*s)).collect::<Vec<_>>(), "cells": tm.cells.iter().map(|c| b_cell(e, *c)).collect::<Vec<_>>(),
        "bigskills": tm.bigskills.iter().map(|c| e.b_card(*c, 0)).collect::<Vec<_>>(),
        // during the mulligan the hand is the offer (initskills)
        "nowskills": if with_init { vec![] } else { tm.cards_now.iter().map(|c| card(*c, 0)).collect::<Vec<_>>() },
        "initskills": offer.map(|l| l.iter().map(|c| card(*c, 4)).collect::<Vec<_>>()).unwrap_or_default(),
        "initendtime": if offer.is_some() { b.init_deadline } else { 0 }, "playerLv": m.player_lv, "initItems": tm.init_items,
        "avatar": m.avatar, "matchScore": 0, "signature": "", "isAI": tm.is_npc,
        // only real items: the result screen draws one card per entry
        "items": m.items, "rank": 0,
        // the lineup's item slots with their flash cards (empty slot = item 0)
        "bagItems": m.slots.iter().map(|id| json!({ "itemid": id, "itemnum": if *id != 0 { 1 } else { 0 }, "flashCard": if *id != 0 { m.flash_cards.get(id).copied().unwrap_or(0) } else { 0 } })).collect::<Vec<_>>(),
        "myCollects": m.my_collects,
        // the own draw pile (sorted); the other side's stays hidden
        "isDifficultUp": false, "difficultUpIds": [], "cardsLib": if hide { vec![] } else { e.lib_cards(t) },
    })
}

/// Engine events -> google.protobuf.Any list for response1112.srvevents.
pub fn pack_events(evs: &[Ev]) -> Vec<Value> {
    evs.iter().map(|ev| proto::any_of(&ev.ty, &ev.body)).collect()
}

pub fn teams_line(e: &Engine) -> String {
    e.teams.iter().map(|t| {
        let tm = &e.teams_a[*t];
        format!("{}: hp {} mana {}/{} hand {} lib {}", tm.teamid, tm.cells.iter().map(|c| fmt_f64(e.cells[*c].hp_now)).collect::<Vec<_>>().join("/"), fmt_f64(tm.mana_now), fmt_f64(e.mana_max(*t)), tm.cards_now.len(), tm.cards_lib.len())
    }).collect::<Vec<_>>().join(" | ")
}

/// How long the client needs to animate a batch of events. The client never reports when it is done, so the server paces AI actions by this estimate.
pub fn show_time(evs: &[Ev]) -> i64 {
    let mut ms = 0;
    for e in evs {
        match e.ty.as_str() {
            "SkillStartFragment" => ms += 1100, // card fly + cast animation
            "ShowPkgStartFragment" => ms += 80,
            "AttributeEvent" if matches!(e.body.gi("ty"), 0 | 1) => ms += 150, // hp / damage numbers (overlap)
            "CardGroupEvent" => ms += 80 * { let n = e.body.ga("cards").len() as i64; if n != 0 { n } else { 1 } },
            "TurnEvent" => ms += 1200, // "your turn" banner + draws
            _ => {}
        }
    }
    ms.min(15000)
}

/// The client plays events as a queue: track when it will be done with everything sent so far.
pub fn queue_show(b: &mut Battle, evs: &[Ev]) {
    b.last_show = show_time(evs);
    b.client_busy_until = now_ms().max(b.client_busy_until) + b.last_show;
}
/// Wait until the client should be done animating, at most 20 s. MT_FAST=1: no waiting (headless tests).
pub fn until_client_idle(b: &Battle, extra: i64) -> i64 {
    if std::env::var("MT_FAST").is_ok() { return 50; }
    (b.client_busy_until - now_ms()).max(0).min(20000) + extra
}

// Anti-cheat: a player never receives the opponent's hand. In that player's copy of the stream, the opponent's NewCard / InitCard /
// ReplaceCard / CardLib cards carry MASK_CARD (a valid card id). Played cards still reveal themselves. Only in PvP; MT_SHOW_HANDS=1 turns it off.
const MASK_TYS: [i64; 5] = [1, 3, 4, 5, 8];
/// The other player's copy of a "Choose: A or B" (kind 2): the pick is played, not taken into the hand.
fn choice_for(ev: &Ev, my_team: &str) -> Ev {
    if ev.ty == "ShowChooseCardEvent" && text(ev.body.g("teamid")) != my_team && ev.body.gi("kind") == 2 {
        let mut b = ev.body.clone(); b.put("ty", 2); return Ev { ty: ev.ty.clone(), body: b };
    }
    ev.clone()
}
pub fn not_my_choice(evs: &[Ev], my_team: &str) -> Vec<Ev> {
    evs.iter().map(|ev| choice_for(ev, my_team)).filter(|ev| !(ev.ty == "ShowChooseOneEvent" && text(ev.body.g("teamid")) == my_team && !truthy(ev.body.g("toChooser")))).collect()
}
/// Spectators and Battle TV replays never make the choice, so every "Choose: A or B" (kind 2) is a played pick for them.
fn watched_choices(evs: &[Ev]) -> Vec<Ev> {
    evs.iter().map(|ev| if ev.ty == "ShowChooseCardEvent" && ev.body.gi("kind") == 2 { let mut b = ev.body.clone(); b.put("ty", 2); Ev { ty: ev.ty.clone(), body: b } } else { ev.clone() }).collect()
}
fn masked_card(c: &Value) -> Value { let mut c = c.clone(); c.put("cardid", MASK_CARD); c.put("states", json!([])); c }
pub fn mask_for(evs: &[Ev], my_team: &str, watcher: bool) -> Vec<Ev> {
    let evs = if watcher { watched_choices(evs) } else { not_my_choice(evs, my_team) };
    let mut out = vec![];
    for ev in evs {
        let tid = ev.body.g("teamid");
        if tid.is_null() || text(tid) == my_team { out.push(ev); continue; }
        match ev.ty.as_str() {
            "ShowChooseCardEvent" => out.push(choice_for(&ev, my_team)),
            "CardGroupEvent" => {
                let all = ev.body.ga("cards").to_vec();
                let cards: Vec<Value> = all.iter().map(|c| if MASK_TYS.contains(&c.gi("ty")) { masked_card(c) } else { c.clone() }).collect();
                // A card leaving the other hand is revealed first (ReplaceCard ty 3 swaps the face-down object for the real card in place).
                // One event per card: the client goes on after a ReplaceCard only when it was the last card of its event.
                for c in all.iter().filter(|c| c.gi("ty") == 2) {
                    let mut b = ev.body.clone(); let mut c2 = c.clone(); c2.put("ty", 3); b.put("cards", json!([c2]));
                    out.push(Ev { ty: ev.ty.clone(), body: b });
                }
                let mut body = ev.body.clone(); body.put("cards", Value::Array(cards));
                out.push(Ev { ty: ev.ty.clone(), body });
            }
            "ReplaceCardEvent" => {
                if ev.body.g("newcard").gs("uid").starts_with("skillex") { out.push(ev); continue; } // EX cards are public
                let mut body = ev.body.clone(); body.put("newcard", masked_card(ev.body.g("newcard")));
                out.push(Ev { ty: ev.ty.clone(), body });
            }
            "CardLibEvent" => { let mut body = ev.body.clone(); body.put("cards", json!([])); out.push(Ev { ty: ev.ty.clone(), body }); } // the client only reads num for the other team
            // revealed library cards: face down but the same count
            "ShowCardInLibEvent" => {
                let mut body = ev.body.clone();
                body.put("cards", Value::Array(ev.body.ga("cards").iter().map(masked_card).collect()));
                out.push(Ev { ty: ev.ty.clone(), body });
            }
            _ => out.push(ev),
        }
    }
    out
}
