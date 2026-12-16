//! Battle engine: the runtime model the config scripts (script.rs) operate on, plus turn flow and client events.
//! Almost all game rules are config scripts (deck building, mana, state durations, shields, deaths, card effects). The engine provides:
//! objects (team/cell/card/state, kept in arenas and addressed by index), the builtins (battle_builtins.rs), state stacking, trigger
//! dispatch, the damage pipeline (this file) and the turn loop (battle_flow.rs). See docs/BATTLE_ENGINE.md.
use crate::cfg::{global_str, row_rc};
use crate::jx::{Jx, JxMut, JxNum, JxArr, int, text, fmt_f64, jn, js_order};
use crate::jx::{num as jnum, truthy as jtruthy};
use crate::script::*;
use crate::wwarn;
use serde_json::{json, Value};
use std::collections::HashSet;
use crate::fxhash::FxMap as HashMap;
use std::rc::Rc;

// ---- constants
/// Cfg_KeyWord 150007 Frost: cards with it deal Frost damage (doubled while the target has the Frost state's LE113).
const KEYWORD_FROST: f64 = 150007.0;
/// Active skills: Skill cards (skill_type 2, derived 4) and EX skills (3).
const ACTIVE_SKILL_TYPES: [f64; 3] = [2.0, 3.0, 4.0];
pub const STATE_CHARGE: i64 = 56;
pub const STATE_CHARGE_OFF: i64 = 225;
/// States put on an enemy whose trigger scripts are written from the installer's side.
const INSTALLER_SIDE: [i64; 3] = [5, 104152, 104153];
/// Entangle: "stacks up to 3".
const STACKED_TURNS_MAX: f64 = 3.0;
/// The sentinel "team" of a battle that ended without a winner (round cap): every team lost.
pub const NO_WINNER: usize = 2;
pub const ROUND_CAP_DEFAULT: i64 = 50;
pub fn round_cap() -> i64 { std::env::var("MT_ROUND_CAP").ok().and_then(|v| v.parse::<i64>().ok()).filter(|x| *x != 0).unwrap_or(ROUND_CAP_DEFAULT) }

// ---- model
#[derive(Clone, Debug)]
pub struct StateEntry { pub key: String, pub value: f64, pub per_stack: bool }
pub fn entry(key: &str, value: f64, per_stack: bool) -> StateEntry { StateEntry { key: key.to_string(), value, per_stack } }

pub struct BState {
    pub uid: String, pub cfg_id: i64, pub cfg: Rc<Value>, pub owner: Obj, pub installer: String, pub now_stack: f64, pub now_duration: f64,
    pub temps: HashMap<String, V>, pub seq: Vec<StateEntry>, pub disable: f64,
    /// The card-kind stages of the card that installed it ([0, ...kinds], else [0]): a delayed hit or heal it carries is received at
    /// those stages when it lands (delayDamage / delayHeal).
    pub origin_stages: Vec<i32>,
    /// Who installed it last (cell id, or team id for items): a delayed hit or heal it carries counts for them on the result screen.
    /// Unlike `installer` (the first installer) it follows the latest stack.
    pub origin_by: String,
}
pub struct BCard {
    pub uid: String, pub skill_id: i64, pub team: usize, pub owner_cell: Option<usize>, pub states: Vec<usize>, pub temps: HashMap<String, V>, pub level: i64,
    /// A "Choose" option played by the card that offered it: the card's bonus states count for it too (cardSum).
    pub parent: Option<usize>,
}
#[derive(Default, Clone, Copy)]
pub struct Stats { pub dam: f64, pub heal: f64, pub obs: f64 }
pub struct BCell {
    pub team: usize, pub cellid: String, pub pos: i64, pub hero_id: i64, pub lv: i64, pub hp_base: f64, pub hp_now: f64, pub atk_base: f64, pub anger: f64,
    pub anger_max: f64, pub skin: i64, pub roleuid: String, pub init_items: Vec<i64>, pub talent: i64,
    pub states: Vec<usize>, pub temps: HashMap<String, V>, pub used_items: Vec<i64>, pub last_damage: f64, pub hurt: f64,
    /// All damage taken except from its own cards (boss battles' score).
    pub taken: f64, pub stats: Stats, pub equip_lv: i64, pub flash_card: i64,
}
pub struct BTeam {
    pub teamid: String, pub is_npc: bool, pub nickname: String, pub triggerevent: i64,
    pub states: Vec<usize>, pub temps: HashMap<String, V>, pub cells: Vec<usize>, pub cards_lib: Vec<usize>, pub cards_now: Vec<usize>, pub used_cards: Vec<Vec<usize>>,
    pub bigskills: Vec<usize>, pub init_items: Vec<i64>, pub used_items: Vec<i64>, pub item_stats: Stats,
    /// Cards drawn at turn start; None = Cfg_GlobalConfig drawCardNumPerTurn (tutorial levels).
    pub draw_per_turn: Option<i64>,
    /// Cards drawn on the team's first turn instead of the usual amount (tutorial levels).
    pub first_draw: Option<i64>,
    pub mana_base: f64, pub mana_now: f64, pub mana_spent: f64, pub cards_played: i64, pub ex_used: i64, pub create_count: i64,
    pub select_lib1: Vec<usize>, pub select_lib2: Vec<usize>, pub last_cards_got: Vec<usize>,
}
impl BTeam {
    pub fn new(teamid: &str, is_npc: bool, nickname: &str, triggerevent: i64) -> BTeam {
        BTeam { teamid: teamid.to_string(), is_npc, nickname: nickname.to_string(), triggerevent, states: vec![], temps: HashMap::default(), cells: vec![], cards_lib: vec![], cards_now: vec![],
            used_cards: vec![vec![]], bigskills: vec![], init_items: vec![], used_items: vec![], item_stats: Stats::default(), draw_per_turn: None, first_draw: None,
            mana_base: 3.0, mana_now: 3.0, mana_spent: 0.0, cards_played: 0, ex_used: 0, create_count: 0, select_lib1: vec![], select_lib2: vec![], last_cards_got: vec![] }
    }
}

/// One server event (google.protobuf.Any payload as a plain object; encoded in battle.rs).
#[derive(Clone, Debug)]
pub struct Ev { pub ty: String, pub body: Value }

#[derive(Clone, Copy, Debug)]
pub struct Ctx { pub atk_team: usize, pub atk_cell: Option<usize>, pub now_skill: Option<usize>, pub now_state: Option<usize>, pub skill_target: Option<usize>, pub eff_row: i64 }

#[derive(Clone, Debug)]
pub struct BossOpts { pub team: String, pub turns: i64, pub immune: Vec<i64>, pub rage_turn: f64, pub rage_step: f64 }
#[derive(Clone, Debug, Default)]
pub struct EngineOpts {
    pub level_id: Option<i64>, pub btl_model: Option<String>, pub is_guide: bool, pub seed: Option<i64>, pub round_time: Option<i64>, pub protect: Option<String>,
    pub ai_ease: Option<f64>, pub boss: Option<BossOpts>,
}

pub struct PendingChoice { pub team: usize, pub num: usize, pub ctx: Ctx, pub after: i64, pub show: Option<Value> }
pub struct InitSwap { pub team: usize, pub removed: Vec<usize>, pub added: Vec<usize> }

pub struct EffRow { pub id: i64, pub para1: String, pub para2: String, pub para3: String }

/// A card's types: skill_type, plus skill_type_extra when set ("also counts as an Attack card").
pub fn card_types(cfg: &Value) -> Vec<f64> {
    let (st, extra) = (cfg.gf("skill_type"), cfg.gf("skill_type_extra"));
    if extra != 0.0 && extra != st { vec![st, extra] } else { vec![st] }
}
/// JS `seq()` on a config value: an array as is, nothing for null, else a one-element list.
pub fn vseq(v: &Value) -> Vec<Value> { match v { Value::Array(a) => a.clone(), Value::Null => vec![], o => vec![o.clone()] } }
pub fn jsround(x: f64) -> f64 { (x + 0.5).floor() }
pub fn n_(x: f64) -> Value { jn(x) }

pub fn flat_packages(evs: Vec<Ev>) -> Vec<Ev> {
    // The client loses track when a show package starts inside another one outside a card: inside such a package no other is announced.
    let mut cards: HashSet<String> = HashSet::new();
    let mut inner: HashSet<String> = HashSet::new();
    let mut single: Option<String> = None;
    let key = |v: &Value| -> String { text(v) };
    evs.into_iter().filter(|ev| {
        match ev.ty.as_str() {
            "SkillStartFragment" => { cards.insert(key(ev.body.g("skuid"))); }
            "SkillEndFragment" => { cards.remove(&key(ev.body.g("skuid"))); }
            "ShowPkgStartFragment" => {
                if single.is_some() { inner.insert(key(ev.body.g("uid"))); return false; }
                if !cards.contains(&key(ev.body.g("skillid"))) { single = Some(key(ev.body.g("uid"))); }
            }
            "ShowPkgEndFragment" => {
                if inner.remove(&key(ev.body.g("uid"))) { return false; }
                if single.as_deref() == Some(key(ev.body.g("uid")).as_str()) { single = None; }
            }
            _ => {}
        }
        true
    }).collect()
}

/// Shield script rows that scale their Shield themselves (they read Deathmatch): every other shield row passes the base value and
/// expects the modifiers on install (Engine::shield_given).
pub fn self_scaled_shield_rows() -> Rc<HashSet<i64>> {
    thread_local! { static SELF_SCALED: std::cell::RefCell<Option<Rc<HashSet<i64>>>> = std::cell::RefCell::new(None); }
    if let Some(s) = SELF_SCALED.with(|s| s.borrow().clone()) { return s; }
    let mut set = HashSet::new();
    for r in crate::cfg::rows("Cfg_SkillEffect_Json") {
        let code = strip_comments_ws(&r.gt("para3"));
        if code.contains("LE18") && code.contains("stateId,EQ,6)") { set.insert(r.gi("id")); }
    }
    let rc = Rc::new(set);
    SELF_SCALED.with(|s| *s.borrow_mut() = Some(rc.clone()));
    rc
}
fn strip_comments_ws(s: &str) -> String {
    s.split('\n').map(|l| match l.find("//") { Some(i) => &l[..i], None => l }).collect::<Vec<_>>().join("").chars().filter(|c| !c.is_whitespace()).collect()
}

pub struct Engine {
    pub battle_id: String,
    pub opts: EngineOpts,
    // arenas
    pub teams_a: Vec<BTeam>, pub cells: Vec<BCell>, pub cards: Vec<BCard>, pub states: Vec<BState>,
    /// The two teams in turn order (arena indices; arena index 2 is the NO_WINNER sentinel).
    pub teams: Vec<usize>,
    pub round_idx: i64,
    pub turn_team: usize,
    /// Winner (NO_WINNER: ended at the round cap, everyone lost).
    pub over: Option<usize>,
    pub events: Vec<Ev>,
    pub uid_seq: i64,
    pub pkg_seq: i64,
    pub ctx: Ctx,
    pub mid_damage: f64,
    /// Heroes whose death is final (after the getDeadlyHurt saves) and not revived since: their states stop triggering.
    pub fallen: HashSet<usize>,
    pub depth: i32,
    pub rng_state: i32,
    pub starting: bool,
    pub shown_shield: HashMap<usize, f64>,
    /// Effect row ids of the open show packages (ShowPkgStart..End), innermost last.
    pub open_pkgs: Vec<i64>,
    pub in_skill_perform: bool,
    pub mp_shown: HashMap<usize, f64>,
    /// Heroes at 0 HP whose getDeadlyHurt triggers are running.
    pub dying: HashSet<usize>,
    pub hit_energy_rest: HashMap<usize, f64>,
    pub pending_choice: Option<PendingChoice>,
    pub init_swaps: Vec<InitSwap>,
    pub skip_draw: HashSet<usize>,
    pub boss_cards: Vec<usize>,
    /// Scratch state of the builtins (see battle_builtins.rs).
    pub scratch: HashMap<String, V>,
    /// An abort raised inside choose() (called outside a script): handed to the script that triggered it.
    pub deferred_abort: Option<ScriptErr>,
    /// Effect ids run so far (tests only: which scripts fired).
    #[cfg(test)]
    pub effect_log: Vec<i64>,
}

impl Engine {
    pub fn new(battle_id: &str, opts: EngineOpts) -> Engine {
        let mut teams_a = vec![BTeam::new("", true, "", 0), BTeam::new("", true, "", 0), BTeam::new("", true, "", 0)];
        teams_a[NO_WINNER] = BTeam::new("", true, "", 0);
        let seed = opts.seed.unwrap_or_else(|| (rand::random::<u32>() & 0x7fff_ffff) as i64);
        Engine {
            battle_id: battle_id.to_string(), opts, teams_a, cells: vec![], cards: vec![], states: vec![], teams: vec![0, 1], round_idx: 0, turn_team: 0, over: None, events: vec![],
            uid_seq: 1, pkg_seq: 1, ctx: Ctx { atk_team: 0, atk_cell: None, now_skill: None, now_state: None, skill_target: None, eff_row: 0 }, mid_damage: 0.0,
            fallen: HashSet::new(), depth: 0, rng_state: seed as i32, starting: false, shown_shield: HashMap::default(), open_pkgs: vec![], in_skill_perform: false,
            mp_shown: HashMap::default(), dying: HashSet::new(), hit_energy_rest: HashMap::default(), pending_choice: None, init_swaps: vec![], skip_draw: HashSet::new(),
            boss_cards: vec![], scratch: HashMap::default(), deferred_abort: None,
            #[cfg(test)] effect_log: vec![],
        }
    }

    /// Seeded RNG (mulberry32) so a battle can be rebuilt by replaying its actions (battle replay).
    pub fn random(&mut self) -> f64 {
        self.rng_state = self.rng_state.wrapping_add(0x6d2b79f5u32 as i32);
        let mut t = self.rng_state;
        t = imul(t ^ ((t as u32) >> 15) as i32, t | 1);
        t ^= t.wrapping_add(imul(t ^ ((t as u32) >> 7) as i32, t | 61));
        (((t ^ ((t as u32) >> 14) as i32) as u32) as f64) / 4294967296.0
    }

    pub fn uid(&mut self, prefix: &str) -> String { let s = format!("{prefix}{}", self.uid_seq); self.uid_seq += 1; s }
    pub fn other(&self, t: usize) -> usize { if self.teams[0] == t { self.teams[1] } else { self.teams[0] } }
    pub fn team_of(&self, o: Obj) -> usize {
        match o { Obj::Team(i) => i, Obj::Cell(i) => self.cells[i].team, Obj::Card(i) => self.cards[i].team, Obj::State(i) => self.team_of(self.states[i].owner) }
    }
    pub fn emit(&mut self, ty: &str, body: Value) { self.events.push(Ev { ty: ty.to_string(), body }); }
    pub fn take_events(&mut self) -> Vec<Ev> { let e = std::mem::take(&mut self.events); flat_packages(e) }
    pub fn live(&self, c: usize) -> bool { self.cells[c].hp_now > 0.0 }
    pub fn card_cfg(&self, c: usize) -> Rc<Value> { row_rc("Cfg_SkillDefine_Json", self.cards[c].skill_id) }
    pub fn cell_id(&self, c: Option<usize>) -> String { c.map(|c| self.cells[c].cellid.clone()).unwrap_or_default() }

    // ---- object helpers
    pub fn states_of(&self, o: Obj) -> Vec<usize> {
        match o { Obj::Team(i) => self.teams_a[i].states.clone(), Obj::Cell(i) => self.cells[i].states.clone(), Obj::Card(i) => self.cards[i].states.clone(), Obj::State(_) => vec![] }
    }
    pub fn states_slice(&self, o: Obj) -> &[usize] {
        match o { Obj::Team(i) => &self.teams_a[i].states, Obj::Cell(i) => &self.cells[i].states, Obj::Card(i) => &self.cards[i].states, Obj::State(_) => &[] }
    }
    pub fn states_mut(&mut self, o: Obj) -> Option<&mut Vec<usize>> {
        match o { Obj::Team(i) => Some(&mut self.teams_a[i].states), Obj::Cell(i) => Some(&mut self.cells[i].states), Obj::Card(i) => Some(&mut self.cards[i].states), Obj::State(_) => None }
    }
    pub fn temps_mut(&mut self, o: Obj) -> &mut HashMap<String, V> {
        match o { Obj::Team(i) => &mut self.teams_a[i].temps, Obj::Cell(i) => &mut self.cells[i].temps, Obj::Card(i) => &mut self.cards[i].temps, Obj::State(i) => &mut self.states[i].temps }
    }
    pub fn owner_id(&self, o: Obj) -> String {
        match o { Obj::Team(i) => self.teams_a[i].teamid.clone(), Obj::Cell(i) => self.cells[i].cellid.clone(), Obj::Card(i) => self.cards[i].uid.clone(), Obj::State(i) => self.states[i].uid.clone() }
    }

    // ---- derived attributes
    /// Sum of a modifier key over an object's enabled states (+ its team's states for cells, as the client does).
    pub fn state_sum(&self, o: Obj, key: &str) -> f64 {
        let mut s = 0.0;
        let mut lists: Vec<&[usize]> = vec![self.states_slice(o)];
        if let Obj::Cell(i) = o { lists.push(&self.teams_a[self.cells[i].team].states); }
        for list in lists {
            for &si in list {
                let st = &self.states[si];
                if st.disable != 0.0 { continue; }
                for e in &st.seq { if e.key == key { s += if e.per_stack { e.value * st.now_stack } else { e.value }; } }
            }
        }
        s
    }
    pub fn state_multi(&self, o: Obj, key: &str) -> f64 {
        let mut m = 1.0;
        for &si in self.states_slice(o) {
            let st = &self.states[si];
            if st.disable != 0.0 { continue; }
            for e in &st.seq { if e.key == key { m *= 1.0 + if e.per_stack { e.value * st.now_stack } else { e.value }; } }
        }
        m
    }
    /// Attack and max HP as the client works them out: floor(base x (1 + percent) + flat), at least 1.
    pub fn atk_now(&self, c: usize) -> f64 {
        let o = Obj::Cell(c);
        (self.cells[c].atk_base * (1.0 + self.state_sum(o, "LE1")) + self.state_sum(o, "LE2")).floor().max(1.0)
    }
    pub fn hp_max(&self, c: usize) -> f64 {
        let o = Obj::Cell(c);
        (self.cells[c].hp_base * (1.0 + self.state_sum(o, "LE3")) + self.state_sum(o, "LE4")).floor().max(1.0)
    }
    pub fn mana_max(&self, t: usize) -> f64 {
        let lim = { let l = n0(&global_str("manaMaxLimit")); if l != 0.0 { l } else { 10.0 } };
        (self.teams_a[t].mana_base + jsround(self.state_sum(Obj::Team(t), "LE30"))).min(lim).max(0.0)
    }
    /// cardsNowMaxNum (10) + LE33; LE33 sits on the team or on a hero (Lunar Essence), so living heroes' states count too.
    pub fn hand_limit(&self, t: usize) -> f64 {
        let mut add = self.state_sum(Obj::Team(t), "LE33");
        for &c in &self.teams_a[t].cells { if self.live(c) { add += self.state_sum(Obj::Cell(c), "LE33") - self.state_sum(Obj::Team(t), "LE33"); } }
        let base = { let b = n0(&global_str("cardsNowMaxNum")); if b != 0.0 { b } else { 10.0 } };
        base + jsround(add)
    }
    /// A card's cost as the client shows it: the base cost plus LE13 / LE14 changes from the card's hero, team and the card itself.
    pub fn card_mp(&self, c: usize) -> f64 {
        let cfg = self.card_cfg(c);
        let st = cfg.gf("skill_type");
        let holders = [Obj::Card(c), self.cards[c].owner_cell.map(Obj::Cell).unwrap_or(Obj::Team(self.cards[c].team))];
        let mut m = 0.0;
        for o in holders {
            for key in ["LE13", "LE14"] {
                m += self.state_sum(o, &format!("{key}_0"));
                if st != 0.0 { m += self.state_sum(o, &format!("{key}_{}", crate::jx::fmt_f64(st))); }
            }
        }
        (cfg.gf("mp") + m).ceil().max(0.0)
    }

    pub fn set_states(&mut self, o: Obj, list: Vec<usize>) {
        if matches!(o, Obj::State(_)) { return; }
        let before: Vec<usize> = self.states_of(o);
        let after: HashSet<usize> = list.iter().copied().collect();
        let before_set: HashSet<usize> = before.iter().copied().collect();
        // the list first, then the events: emitState syncs the hero's Shield from its states
        *self.states_mut(o).unwrap() = list.clone();
        for st in &before { if !after.contains(st) { self.emit_state(2, *st); } }
        for st in &list { if !before_set.contains(st) { self.emit_state(1, *st); } }
    }

    // ---- client views
    pub fn b_card(&self, c: usize, ty: i64) -> Value {
        let card = &self.cards[c];
        json!({
            "cardid": card.skill_id,
            // the BASE cost: the client keeps it as Card.ServerPower and adds the card's / hero's / team's cost states itself
            "mp": self.card_cfg(c).g("mp").clone(),
            "uid": card.uid, "ty": ty, "cellid": self.cell_id(card.owner_cell), "level": card.level, "revol": 0,
            "states": card.states.iter().map(|s| self.b_state_msg(*s)).collect::<Vec<_>>(),
        })
    }
    pub fn b_state_msg(&self, si: usize) -> Value {
        let s = &self.states[si];
        json!({
            "uid": s.uid, "installer": s.installer, "owner": self.owner_id(s.owner), "statecfgid": s.cfg_id, "nowstack": n_(s.now_stack), "nowDuration": n_(s.now_duration),
            "disable": n_(s.disable), "seqtype": s.seq.iter().map(|e| e.key.clone()).collect::<Vec<_>>(),
            "seqvalue": s.seq.iter().map(|e| n_(e.value)).collect::<Vec<_>>(), // raw per-stack value: the client multiplies by the stack itself
        })
    }
    /// Current HP never above Max HP: a lowered Max HP takes current HP down with it. During start() no event.
    pub fn clamp_hp(&mut self, o: Obj) {
        let cells: Vec<usize> = match o { Obj::Cell(c) => vec![c], Obj::Team(t) => self.teams_a[t].cells.clone(), _ => vec![] };
        for c in cells {
            if self.cells[c].hp_now <= 0.0 { continue; }
            let max = self.hp_max(c);
            if self.cells[c].hp_now <= max { continue; }
            let d = max - self.cells[c].hp_now;
            self.cells[c].hp_now = max;
            if !self.starting { self.emit_attr(1, Some(c), max, d, &[("skeffcfgid", json!(0))]); }
        }
    }
    pub fn emit_state(&mut self, ty: i64, si: usize) {
        self.emit_state_event(ty, si);
        // every add / stack change / removal of a Max HP modifier comes through here, after the owner's list is final
        if self.states[si].seq.iter().any(|e| e.key == "LE3" || e.key == "LE4") { let o = self.states[si].owner; self.clamp_hp(o); }
    }
    fn emit_state_event(&mut self, ty: i64, si: usize) {
        let c = self.ctx;
        let s = &self.states[si];
        let body = json!({
            "ty": ty, "stateUid": s.uid, "installid": s.installer, "ownerid": self.owner_id(s.owner), "statecfgid": s.cfg_id, "stacknum": n_(s.now_stack),
            "skillid": c.now_skill.map(|k| self.cards[k].uid.clone()).unwrap_or_default(), "skcfgid": c.now_skill.map(|k| self.cards[k].skill_id).unwrap_or(0),
            "duration": n_(s.now_duration), "skeffcfgid": self.pkg_eff_row(), "disable": n_(s.disable),
            "seqtype": s.seq.iter().map(|e| e.key.clone()).collect::<Vec<_>>(), "seqvalue": s.seq.iter().map(|e| n_(e.value)).collect::<Vec<_>>(),
        });
        let owner = s.owner;
        self.emit("StateEvent", body);
        if let Obj::Cell(ci) = owner { self.sync_shield(ci); }
    }
    /// AttributeEvent ty 4 (FrameEvent Shield) when a hero's Shield changes: the client redraws the Shield part of the HP bar only on HP /
    /// Shield events, so a Shield gained without an HP change stayed invisible until the next hit or heal.
    fn sync_shield(&mut self, ci: usize) {
        let mut v = 0.0;
        for &si in &self.cells[ci].states {
            let st = &self.states[si];
            if st.disable != 0.0 { continue; }
            for e in &st.seq { if e.key == "LE18" { v += if e.per_stack { e.value * st.now_stack } else { e.value }; } }
        }
        v = jsround(v).max(0.0);
        let before = self.shown_shield.get(&ci).copied().unwrap_or(0.0);
        if v == before { return; }
        self.shown_shield.insert(ci, v);
        self.emit_attr(4, Some(ci), v, v - before, &[("skeffcfgid", json!(0))]); // no effect row: see add_anger(no_fx)
    }
    /// skeffcfgid for State/Attribute events: the effect row of the innermost open show package, else the current row.
    pub fn pkg_eff_row(&self) -> i64 { self.open_pkgs.last().copied().unwrap_or(self.ctx.eff_row) }
    /// AttributeEvent: ty 0-5 (the client maps it to FrameEvent: 1 HP, 2 MP, 3 Rage, 4 Shield); fvalue = new value, fvalueshow = delta shown.
    pub fn emit_attr(&mut self, ty: i64, def: Option<usize>, fvalue: f64, show: f64, extra: &[(&str, Value)]) {
        let c = self.ctx;
        let mut body = json!({
            "ty": ty, "skillid": c.now_skill.map(|k| self.cards[k].uid.clone()).unwrap_or_default(), "skcfgid": c.now_skill.map(|k| self.cards[k].skill_id).unwrap_or(0),
            "skeffcfgid": self.pkg_eff_row(), "atkcell": self.cell_id(c.atk_cell), "defcell": self.cell_id(def), "crit": 0, "fvalue": n_(fvalue), "fvalueshow": n_(show),
            "showtype": 0, "subsequence": 0, "zhengdong": 0,
            // the number's font (HurtValueNormal.GetStateFontIndex): a state containing "A" = Hurt (red), "B" = Heal (green), none = Shield (white)
            "strshowtype": if ty == 1 && show < 0.0 { "A" } else if ty == 1 && show > 0.0 { "B" } else { "" },
            "showInstaller": "",
        });
        for (k, v) in extra { body.put(k, v.clone()); }
        self.emit("AttributeEvent", body);
    }
    pub fn emit_mp(&mut self, t: usize) {
        let (id, mp) = (self.teams_a[t].teamid.clone(), self.teams_a[t].mana_now);
        self.emit("ResumeMPEvent", json!({ "teamid": id, "mp": n_(mp) }));
        if self.in_skill_perform { self.emit_team_mp(t, None); } else { self.mp_shown.insert(t, mp); }
    }
    /// Mana as a team attribute inside a card's perform (AttributeEvent ty 2 = FrameEvent MP, defcell = team id).
    pub fn emit_team_mp(&mut self, t: usize, change: Option<f64>) {
        let now = self.teams_a[t].mana_now;
        let before = match change { Some(c) => now - c, None => self.mp_shown.get(&t).copied().unwrap_or(now) };
        self.mp_shown.insert(t, now);
        let c = self.ctx;
        let body = json!({ "ty": 2, "skillid": c.now_skill.map(|k| self.cards[k].uid.clone()).unwrap_or_default(), "skcfgid": c.now_skill.map(|k| self.cards[k].skill_id).unwrap_or(0),
            "skeffcfgid": self.pkg_eff_row(), "atkcell": self.cell_id(c.atk_cell), "defcell": self.teams_a[t].teamid, "crit": 0, "fvalue": n_(now), "fvalueshow": n_(now - before),
            "showtype": 0, "subsequence": 0, "zhengdong": 0, "strshowtype": "", "showInstaller": "" });
        self.emit("AttributeEvent", body);
    }
    /// CardLibEvent: the library count and its cards (sorted by card id, so the draw order stays hidden).
    pub fn emit_lib(&mut self, t: usize) {
        let body = json!({ "teamid": self.teams_a[t].teamid, "num": self.teams_a[t].cards_lib.len(), "ty": 0, "cards": self.lib_cards(t) });
        self.emit("CardLibEvent", body);
    }
    pub fn lib_cards(&self, t: usize) -> Vec<Value> {
        let mut l = self.teams_a[t].cards_lib.clone();
        l.sort_by(|a, b| self.cards[*a].skill_id.cmp(&self.cards[*b].skill_id).then(self.cards[*a].uid.cmp(&self.cards[*b].uid)));
        l.iter().map(|c| self.b_card(*c, 8)).collect()
    }
    /// Hand changes: CardGroupEvent with BCard.ty = CardEventType (1 NewCard, 2 RemoveCard, 9 CardOverflow ...).
    pub fn emit_cards(&mut self, t: usize, cards: &[usize], ty: i64) {
        if cards.is_empty() { return; }
        let body = json!({ "teamid": self.teams_a[t].teamid, "skuid": self.ctx.now_skill.map(|k| self.cards[k].uid.clone()).unwrap_or_default(),
            "cards": cards.iter().map(|c| self.b_card(*c, ty)).collect::<Vec<_>>() });
        self.emit("CardGroupEvent", body);
    }
    pub fn set_hand(&mut self, t: usize, list: Vec<usize>) -> SResult<()> {
        // A card id the client does not know NREs in PvpCardModel.ParseCardData: never put such cards in a hand.
        let bad: Vec<usize> = list.iter().copied().filter(|c| row_rc("Cfg_SkillDefine_Json", self.cards[*c].skill_id).is_null()).collect();
        let mut list = list;
        if !bad.is_empty() {
            wwarn!("battle {}: dropping unknown card ids {} (effect row {})", self.battle_id, bad.iter().map(|c| self.cards[*c].skill_id.to_string()).collect::<Vec<_>>().join(","), self.ctx.eff_row);
            list.retain(|c| !bad.contains(c));
        }
        let before: HashSet<usize> = self.teams_a[t].cards_now.iter().copied().collect();
        // Hand limit for every way into the hand, not only draws: cards that scripts create or return to a full hand burn like overflowing draws.
        let kept = self.teams_a[t].cards_now.iter().filter(|c| list.contains(c)).count() as f64;
        let over = list.len() as f64 - self.hand_limit(t).max(kept);
        let mut burned: Vec<usize> = vec![];
        if over > 0.0 {
            let fresh: Vec<usize> = list.iter().copied().filter(|c| !before.contains(c)).collect();
            let skip = fresh.len().saturating_sub(over as usize);
            burned = fresh[skip..].to_vec();
            list.retain(|c| !burned.contains(c));
        }
        let after: HashSet<usize> = list.iter().copied().collect();
        let removed: Vec<usize> = self.teams_a[t].cards_now.iter().copied().filter(|c| !after.contains(c)).collect();
        let added: Vec<usize> = list.iter().copied().filter(|c| !before.contains(c)).collect();
        self.teams_a[t].cards_now = list.clone();
        self.emit_cards(t, &removed, 2);
        self.emit_cards(t, &added, 1);
        self.emit_cards(t, &burned, 9);
        if !added.is_empty() {
            self.teams_a[t].last_cards_got = added;
            self.fire("getCard", &[Obj::Team(t)], FireOpts::default())?;
        }
        Ok(())
    }

    // ---- scripts
    pub fn with_ctx<T>(&mut self, ctx: Ctx, f: impl FnOnce(&mut Engine) -> T) -> T {
        let saved = self.ctx;
        self.ctx = ctx;
        let r = f(self);
        self.ctx = saved;
        r
    }
    /// Run all Cfg_SkillEffect rows of an effect id in one shared scope. `patch` edits a copy of the current context.
    pub fn run_effect(&mut self, effect_id: i64, patch: impl FnOnce(&mut Ctx), vars: &[(&str, V)]) -> SResult<Option<Scope>> {
        if effect_id == 0 { return Ok(None); }
        #[cfg(test)] self.effect_log.push(effect_id);
        let rows = crate::battle_rules::effect_rows(effect_id);
        if rows.is_empty() { return Ok(None); }
        if self.depth > 40 { return Err(ScriptErr::abort(&format!("effect nesting too deep at {effect_id}"))); }
        let scope = new_scope(None);
        for (k, v) in vars { scope_set(&scope, k, v.clone()); }
        self.depth += 1;
        let saved = self.ctx;
        patch(&mut self.ctx);
        let mut result: SResult<()> = Ok(());
        for r in rows.iter() {
            self.ctx.eff_row = r.id;
            // para1 (target), para2 (values), para3 (body), in that order
            let step = (|| -> SResult<()> { exec(self, &r.para1, &scope)?; exec(self, &r.para2, &scope)?; exec(self, &r.para3, &scope)?; Ok(()) })();
            if let Err(e) = step {
                if e.abort { result = Err(e); break; }
                wwarn!("battle {}: effect row {}: {}", self.battle_id, r.id, e.msg);
            }
            if self.over.is_some() { break; }
        }
        self.ctx = saved;
        self.depth -= 1;
        result.map(|_| Some(scope))
    }

    /// Evaluate a standalone script (AI weight/target) for a card.
    pub fn eval_for(&mut self, src: &str, card: usize) -> V {
        // The 2.1 AI eases off against a weakened opponent: a card's weight drops to 0 once the opposing team's average HP is below a
        // threshold. opts.ai_ease scales every threshold (1 = as shipped; 0 = never eases off).
        let mut src = src.to_string();
        if let Some(ease) = self.opts.ai_ease { if ease != 1.0 { src = scale_ease(&src, ease); } }
        let scope = new_scope(None);
        let owner = self.cards[card].owner_cell;
        let team = self.cards[card].team;
        let ctx = Ctx { atk_team: team, atk_cell: owner, now_skill: Some(card), now_state: None, eff_row: 0, ..self.ctx };
        self.with_ctx(ctx, |e| {
            if let Err(err) = exec(e, &src, &scope) { wwarn!("battle {}: AI script for {}: {}", e.battle_id, e.cards[card].skill_id, err.msg); }
            scope_get(&scope, "result")
        })
    }
}

fn scale_ease(src: &str, ease: f64) -> String {
    // totalHpRate(\s*)<(\s*)(\d+)  ->  totalHpRate$1<$2floor(v*ease)
    let re = regex::Regex::new(r"totalHpRate(\s*)<(\s*)(\d+)").unwrap();
    re.replace_all(src, |c: &regex::Captures| {
        let v: f64 = c[3].parse().unwrap_or(0.0);
        format!("totalHpRate{}<{}{}", &c[1], &c[2], (v * ease).floor())
    }).into_owned()
}

fn imul(a: i32, b: i32) -> i32 { a.wrapping_mul(b) }

#[derive(Default, Clone)]
pub struct FireOpts { pub deep: bool, pub skill_type: Option<Vec<f64>>, pub by: Option<Option<usize>> }
