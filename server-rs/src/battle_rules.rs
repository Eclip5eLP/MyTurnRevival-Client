//! Engine rules, part 2: states and triggers, the damage / heal pipeline, cards, drawing, the choose-a-card flow and the turn loop.
use crate::battle_engine::*;
use crate::cfg::{global_str, row_rc};
use crate::jx::{Jx, JxMut, JxNum, JxArr, int, text, fmt_f64, jn, js_order};
use crate::jx::{num as jnum, truthy as jtruthy};
use crate::script::*;
use serde_json::{json, Value};
use std::cell::RefCell;
use std::collections::HashSet;
use crate::fxhash::FxMap as HashMap;
use std::rc::Rc;

const SKILLTYPE_ATTACK: f64 = 1.0;
const ACTIVE_TYPES: [f64; 3] = [2.0, 3.0, 4.0];

thread_local! { static BY_EFFECT: RefCell<Option<HashMap<i64, Rc<Vec<EffRow>>>>> = RefCell::new(None); }
/// The Cfg_SkillEffect rows of an effect id, by row id.
pub fn effect_rows(effect_id: i64) -> Rc<Vec<EffRow>> {
    BY_EFFECT.with(|b| {
        let mut b = b.borrow_mut();
        if b.is_none() {
            let mut m: HashMap<i64, Vec<EffRow>> = HashMap::default();
            for r in crate::cfg::rows("Cfg_SkillEffect_Json") {
                m.entry(r.gi("effect_id")).or_default().push(EffRow { id: r.gi("id"), para1: r.gt("para1"), para2: r.gt("para2"), para3: r.gt("para3") });
            }
            let mut out = HashMap::default();
            for (k, mut l) in m { l.sort_by_key(|x| x.id); out.insert(k, Rc::new(l)); }
            *b = Some(out);
        }
        b.as_ref().unwrap().get(&effect_id).cloned().unwrap_or_else(|| Rc::new(vec![]))
    })
}

fn pri(cfg: &Value) -> f64 { cfg.gf("priority") }

impl Engine {
    // ---- states & triggers
    pub fn add_state(&mut self, owner: Obj, cfg_id: i64, stacks: f64, entries: Vec<StateEntry>) -> SResult<Option<usize>> {
        let cfg = row_rc("Cfg_SkillState_Json", cfg_id);
        if cfg.is_null() || matches!(owner, Obj::State(_)) { return Ok(None); }
        // A dead hero takes no state that death clears (dead_clear); heroes still in their getDeadlyHurt saves (dying) can take states.
        if let Obj::Cell(c) = owner { if !self.live(c) && !self.dying.contains(&c) && cfg.gf("dead_clear") != 0.0 { return Ok(None); } }
        if let (Some(b), Obj::Cell(c)) = (&self.opts.boss, owner) { if b.immune.contains(&cfg_id) && self.teams_a[self.cells[c].team].teamid == b.team { return Ok(None); } }
        let limit = cfg.gf("stack_limit");
        let existing = self.states_of(owner).into_iter().find(|s| self.states[*s].cfg_id == cfg_id);
        let installer = match self.ctx.atk_cell { Some(c) => self.cells[c].cellid.clone(), None => self.teams_a[self.ctx.atk_team].teamid.clone() };
        let effet = cfg.gf("stack_effet");
        // A replacing state (stack_effet 3) whose values are all 0 is no state.
        if effet == 3.0 && !entries.is_empty() && entries.iter().all(|e| e.value <= 0.0) { return Ok(existing); }
        // stack_effet 3 (Burn, Shield, Delayed Energy, Counters ...) ADDS the new values to the existing state.
        if let (Some(ex), true) = (existing, effet == 3.0 && !entries.is_empty()) {
            for e in &entries {
                let st = &mut self.states[ex];
                match st.seq.iter_mut().find(|x| x.key == e.key && x.per_stack == e.per_stack) { Some(old) => old.value += e.value, None => st.seq.push(e.clone()) }
            }
            let stages = self.cast_stages();
            { let st = &mut self.states[ex]; st.origin_stages = stages; st.origin_by = installer.clone(); }
            let d = cfg.gf("duration");
            if d > self.states[ex].now_duration { self.states[ex].now_duration = d; }
            if let Some(sh) = entries.iter().find(|e| e.key == "LE18") { self.credit_add(owner, 2, sh.value.max(0.0)); }
            self.emit_state(3, ex);
            return Ok(Some(ex));
        }
        // stack_effet 1 (Entangle): its stacks are the turns left.
        if let (Some(ex), true) = (existing, effet == 1.0) {
            let nd = (self.states[ex].now_duration + stacks * cfg.gf("duration")).min(3.0);
            self.states[ex].now_duration = nd;
            self.emit_state(3, ex);
            return Ok(Some(ex));
        }
        if let (Some(ex), true) = (existing, effet != 3.0) {
            let before = self.states[ex].now_stack;
            let sum = before + stacks;
            let ns = if limit > 0.0 { limit.min(sum) } else { sum };
            self.states[ex].now_stack = ns;
            if ns <= 0.0 && before > 0.0 { // stacks taken away down to none: the state ends
                let rest: Vec<usize> = self.states_of(owner).into_iter().filter(|x| *x != ex).collect();
                self.set_states(owner, rest);
                return Ok(None);
            }
            let d = cfg.gf("duration");
            if d > self.states[ex].now_duration { self.states[ex].now_duration = d; }
            for e in &entries {
                let st = &mut self.states[ex];
                match st.seq.iter_mut().find(|x| x.key == e.key && !x.per_stack) { Some(old) => old.value = e.value, None => st.seq.push(e.clone()) }
            }
            if self.states[ex].now_stack != before || !entries.is_empty() { self.emit_state(3, ex); }
            return Ok(Some(ex));
        }
        if let Some(ex) = existing { let rest: Vec<usize> = self.states_of(owner).into_iter().filter(|s| *s != ex).collect(); *self.states_mut(owner).unwrap() = rest; }
        let uid = self.uid("s");
        let mut st = BState { uid, cfg_id, cfg: cfg.clone(), owner, installer: installer.clone(), now_stack: if limit > 0.0 { limit.min(stacks) } else { stacks }, now_duration: cfg.gf("duration"),
            temps: HashMap::default(), seq: vec![], disable: 0.0, origin_stages: self.cast_stages(), origin_by: installer.clone() };
        st.seq.extend(entries.iter().cloned());
        if let Some(sh) = entries.iter().find(|e| e.key == "LE18") { self.credit_add(owner, 2, sh.value.max(0.0)); }
        st.temps.insert("trigLeft".into(), V::Num(cfg.gf("trig_times")));
        // Thunder Fist's talent "Attack cards ... are no longer affected by Charge" (state 225)
        if cfg_id == STATE_CHARGE && matches!(owner, Obj::Cell(_)) && self.states_of(owner).iter().any(|x| self.states[*x].cfg_id == STATE_CHARGE_OFF) { st.disable = 1.0; }
        let si = self.states.len();
        self.states.push(st);
        let mut list = self.states_of(owner);
        list.push(si);
        list.sort_by(|a, b| pri(&self.states[*a].cfg).partial_cmp(&pri(&self.states[*b].cfg)).unwrap_or(std::cmp::Ordering::Equal));
        *self.states_mut(owner).unwrap() = list;
        // dur_effect registers the state's lasting modifiers (lastingEffect(...)) when it is installed.
        let dur = cfg.gf("dur_effect") as i64;
        if dur != 0 {
            let team = self.team_of(owner);
            let atk_cell = if let Obj::Cell(c) = owner { Some(c) } else { self.ctx.atk_cell };
            self.run_effect(dur, |c| { c.now_state = Some(si); c.atk_team = team; c.atk_cell = atk_cell; }, &[])?;
        }
        if let Some(ex) = existing { self.emit_state(2, ex); }
        self.emit_state(1, si);
        Ok(Some(si))
    }

    /// Fire a trigger on the states of the given objects (and, for teams, their cells and hand cards when deep). `by` (skill-use triggers):
    /// the hero whose card is being played; a state worn by a hero reacts only to that hero's own cards.
    pub fn fire(&mut self, trigger: &str, objs: &[Obj], opts: FireOpts) -> SResult<()> {
        let mut found: Vec<usize> = vec![];
        for &o in objs {
            if matches!(o, Obj::State(_)) { continue; }
            found.extend(self.states_of(o));
            if let (true, Obj::Team(t)) = (opts.deep, o) {
                for &c in &self.teams_a[t].cells { found.extend(self.cells[c].states.iter().copied()); }
                for &c in &self.teams_a[t].cards_now { found.extend(self.cards[c].states.iter().copied()); }
            }
        }
        found.sort_by(|a, b| pri(&self.states[*a].cfg).partial_cmp(&pri(&self.states[*b].cfg)).unwrap_or(std::cmp::Ordering::Equal));
        for st in found {
            if self.over.is_some() { return Ok(()); }
            if self.states[st].disable != 0.0 { continue; }
            let owner = self.states[st].owner;
            if !matches!(owner, Obj::State(_)) && !self.states_slice(owner).contains(&st) { continue; } // removed meanwhile
            if let (Some(by), Obj::Cell(c)) = (opts.by, owner) { if Some(c) != by { continue; } }
            // A fallen hero's states stop working, except the few flagged ownerDeadValid.
            if let Obj::Cell(c) = owner { if self.fallen.contains(&c) && self.states[st].cfg.gf("ownerDeadValid") == 0.0 { continue; } }
            let cfg = self.states[st].cfg.clone();
            let trig = cfg.gt("trigger");
            let matched = trig.split(';').any(|t| {
                let mut it = t.split(':');
                let name = it.next().unwrap_or("");
                let param = it.next().unwrap_or("0");
                if name != trigger { return false; }
                if let (Some(sts), true) = (&opts.skill_type, param != "0") {
                    let want: Vec<f64> = param.split('_').map(|x| n0(x)).collect();
                    return sts.iter().any(|x| want.contains(x));
                }
                true
            });
            if !matched { continue; }
            let eff = cfg.gf("trig_effect") as i64;
            if eff == 0 { continue; }
            let team = if INSTALLER_SIDE_IDS.contains(&self.states[st].cfg_id) { self.other(self.team_of(Obj::State(st))) } else { self.team_of(Obj::State(st)) };
            let atk_cell = if let Obj::Cell(c) = owner { Some(c) } else { self.ctx.atk_cell };
            self.emit("TriggerStartFragment", json!({ "trigger": trigger }));
            self.run_effect(eff, |c| { c.now_state = Some(st); c.atk_team = team; c.atk_cell = atk_cell; }, &[])?;
            self.emit("TriggerEndFragment", json!({ "trigger": trigger }));
        }
        Ok(())
    }

    // ---- damage / heal
    /// The modifier stages of a heal: for the played card's own effect (its hero heals) only the general one (_0) and the card's types;
    /// otherwise the stage letters as given.
    pub fn own_stages(&self, flags: &str) -> Vec<i32> {
        if flags.trim() == "NONE" { return vec![]; }
        if let Some(card) = self.own_card() {
            let mut v = vec![0];
            v.extend(card_types(&self.card_cfg(card)).into_iter().filter(|t| *t > 0.0).map(|t| t as i32));
            return v;
        }
        self.stage_set(flags)
    }
    /// The card being played when its own hero acts (ctx.nowSkill.ownerCell === ctx.atkCell), else None.
    pub fn own_card(&self) -> Option<usize> {
        let (atk, sk) = (self.ctx.atk_cell?, self.ctx.now_skill?);
        if self.cards[sk].owner_cell == Some(atk) { Some(sk) } else { None }
    }
    fn card_sum(&self, card: usize, key: &str) -> f64 {
        self.state_sum(Obj::Card(card), key) + self.cards[card].parent.map(|p| self.state_sum(Obj::Card(p), key)).unwrap_or(0.0)
    }
    /// Caster heal factor of one stage: (1 + LE9) x (1 + LE35), the hero's and the playing card's states.
    pub fn heal_factor(&self, atk: usize, n: i32) -> f64 {
        let card = self.own_card_of(atk);
        let mut f = 1.0;
        for key in ["LE9", "LE35"] {
            let k = format!("{key}_{n}");
            f *= (1.0 + self.state_sum(Obj::Cell(atk), &k) + card.map(|c| self.card_sum(c, &k)).unwrap_or(0.0)).max(0.0);
        }
        f
    }
    fn own_card_of(&self, atk: usize) -> Option<usize> { let sk = self.ctx.now_skill?; if self.cards[sk].owner_cell == Some(atk) { Some(sk) } else { None } }
    /// A Shield as it is installed: the scripts pass the base value and expect the modifiers on install. `receiver_only`: rows that apply
    /// Deathmatch to their Shield themselves get only the receiver's part.
    pub fn shield_given(&self, target: usize, value: f64, receiver_only: bool) -> f64 {
        let atk = if receiver_only { None } else { self.ctx.atk_cell };
        let card = atk.and_then(|a| self.own_card_of(a));
        let stages: Vec<i32> = match card { Some(c) => { let mut v = vec![0]; v.extend(card_types(&self.card_cfg(c)).into_iter().filter(|t| *t > 0.0).map(|t| t as i32)); v } None => vec![0] };
        let mut m = 1.0;
        for n in stages {
            if !receiver_only {
                for key in ["LE31", "LE35"] {
                    let k = format!("{key}_{n}");
                    m *= (1.0 + atk.map(|a| self.state_sum(Obj::Cell(a), &k)).unwrap_or(0.0) + card.map(|c| self.card_sum(c, &k)).unwrap_or(0.0)).max(0.0);
                }
            }
            m *= (1.0 + self.state_sum(Obj::Cell(target), &format!("LE32_{n}"))).max(0.0);
        }
        let v = (value * m * 1e6).round() / 1e6; // over the cap the script passes delta / addSum: undo the float error first
        if m < 1.0 { v.floor() } else { v.ceil() }
    }
    pub fn stage_set(&self, flags: &str) -> Vec<i32> {
        let f = flags.trim();
        if f.is_empty() || f == "all" { return (0..=8).collect(); }
        if f == "NONE" { return vec![]; } // the script worked the modifiers out itself (judge*): none here
        f.chars().map(|ch| ch as i32 - 65).filter(|n| (0..=8).contains(n)).collect()
    }

    /// damageCal(kind, target, value, atkFlags, stageFlags). Returns [damage dealt], Shield-absorbed part included (after Block).
    pub fn damage(&mut self, kind: f64, target: usize, value: f64, atk_flags: &str, stage_flags: &str) -> SResult<Vec<f64>> {
        self.damage_by(kind, target, value, atk_flags, stage_flags, None)
    }
    /// `credit_to`: a delayed hit (delayDamage) counts for its installer's result-screen stats, not for the acting hero.
    pub fn damage_by(&mut self, _kind: f64, target: usize, value: f64, atk_flags: &str, stage_flags: &str, credit_to: Option<&str>) -> SResult<Vec<f64>> {
        if !self.live(target) { return Ok(vec![0.0]); }
        let atk = self.ctx.atk_cell;
        let mut v = value;
        // A card's own hit: only the general (_0) and the card type's (_<skill_type>) modifiers count.
        let card = atk.and_then(|a| self.own_card_of(a));
        let ty = card.map(|c| self.card_cfg(c).gf("skill_type")).unwrap_or(-1.0);
        let stages: Vec<i32> = self.stage_set(stage_flags).into_iter().filter(|n| card.is_none() || *n == 0 || *n as f64 == ty).collect();
        // Rounding as the scripts do it: factors apply one after the other, each rounded up when it raises the value and down when it lowers it.
        let scale = |x: f64, m: f64| if m >= 1.0 { (x * m - 1e-9).ceil() } else { (x * m + 1e-9).floor() };
        if let (Some(a), true) = (atk, atk_flags.contains('A')) {
            let mut m = 1.0;
            for n in &stages { let k = format!("LE5_{n}"); m *= (1.0 + self.state_sum(Obj::Cell(a), &k) + card.map(|c| self.card_sum(c, &k)).unwrap_or(0.0)).max(0.0); }
            for n in &stages { let k = format!("LE34_{n}"); m *= (1.0 + self.state_sum(Obj::Cell(a), &k) + card.map(|c| self.card_sum(c, &k)).unwrap_or(0.0)).max(0.0); }
            // LE35: damage, healing and Shield of the card (Crusader Emblem)
            for n in &stages { let k = format!("LE35_{n}"); m *= (1.0 + self.state_sum(Obj::Cell(a), &k) + card.map(|c| self.card_sum(c, &k)).unwrap_or(0.0)).max(0.0); }
            v = scale(v, m);
        }
        let mut m2 = 1.0;
        for n in &stages { m2 *= (1.0 + self.state_sum(Obj::Cell(target), &format!("LE7_{n}"))).max(0.0); }
        v = scale(v, m2).max(0.0);
        // Rush: the first card played this turn deals double (turn-start script marks the Rush cards with LE103).
        if let Some(c) = card { if v > 0.0 && atk_flags.contains('F') { v *= 1.0 + self.state_sum(Obj::Card(c), "LE103").max(0.0); } }
        // Frost: while the target has Frost (LE113), every Frost hit on it is doubled. Items (team-owned, no hero) count too.
        let frost_card = card.or_else(|| { if atk.is_none() { self.ctx.now_skill.filter(|s| self.cards[*s].owner_cell.is_none()) } else { None } });
        let frost = match frost_card {
            Some(fc) => v > 0.0 && atk_flags.contains('F') && vseq(self.card_cfg(fc).g("keyWords")).iter().any(|k| num_json(k) == KEYWORD_FROST_ID)
                && self.cells[target].states.iter().any(|s| { let st = &self.states[*s]; st.disable == 0.0 && st.seq.iter().any(|e| e.key == "LE113" && e.value > 0.0) }),
            None => false,
        };
        if frost { v *= 2.0; }
        self.mid_damage = v;
        // The hit as it lands, before Block and Shield: damageCal returns it and the scripts read it with last(...)
        let dealt = self.mid_damage.ceil().max(0.0);
        if atk_flags.contains('F') { self.fire("immune", &[Obj::Cell(target)], FireOpts::default())?; }
        if self.mid_damage > 0.0 { self.fire("shield", &[Obj::Cell(target)], FireOpts::default())?; }
        let dmg = self.mid_damage.ceil().max(0.0);
        let credited = credit_to.and_then(|id| self.credit_by_id(id));
        if let (Some((is_cell, i)), Some(id)) = (credited, credit_to) {
            // a delayed hit (delayDamage): its installer's, if it hit the other team (items: the team's)
            let by = self.teams.iter().flat_map(|t| self.teams_a[*t].cells.iter().copied()).find(|c| self.cells[*c].cellid == id);
            let hostile = match by { Some(b) => self.cells[b].team != self.cells[target].team, None => id != self.teams_a[self.cells[target].team].teamid };
            if hostile { if is_cell { self.cells[i].stats.dam += dmg; } else { self.teams_a[i].item_stats.dam += dmg; } }
            if let Some(b) = by { self.cells[b].last_damage = dealt; }
        } else if let Some(a) = atk {
            // lastDamage is what the attack scripts total as the hit: the hit before Block and Shield
            self.cells[a].last_damage = dealt;
            if self.cells[a].team != self.cells[target].team { self.cells[a].stats.dam += dmg; }
        } else if self.ctx.atk_team != self.cells[target].team { let at = self.ctx.atk_team; self.teams_a[at].item_stats.dam += dmg; }
        let before = self.cells[target].hp_now;
        let floor = self.floor_hp(target);
        self.cells[target].hp_now = floor.max(before - dmg);
        self.cells[target].hurt += dmg;
        if card.and_then(|c| self.cards[c].owner_cell) != Some(target) { self.cells[target].taken += dmg; }
        let now = self.cells[target].hp_now;
        self.emit_attr(1, Some(target), now, -dmg, &[]);
        self.hit_energy(target, dealt);
        // getDamage is "when attacked": it fires for every direct hit; dealDamage needs damage actually dealt.
        if atk_flags.contains('F') {
            self.fire("getDamage", &[Obj::Cell(target)], FireOpts::default())?;
            if let (Some(a), true) = (atk, dmg > 0.0) { self.fire("dealDamage", &[Obj::Cell(a)], FireOpts::default())?; }
        }
        if before > 0.0 && self.cells[target].hp_now <= 0.0 { self.on_deadly(target)?; }
        Ok(vec![dealt])
    }
    /// Lowest HP a hit can leave: 1 for the protected team (tutorial levels can only be won), else 0.
    fn floor_hp(&self, c: usize) -> f64 {
        match &self.opts.protect { Some(p) if self.teams_a[self.cells[c].team].teamid == *p => 1.0, _ => 0.0 }
    }
    pub fn on_deadly(&mut self, c: usize) -> SResult<()> {
        if self.floor_hp(c) != 0.0 { // any other way to 0 HP (scripts setting hp): back to 1
            self.cells[c].hp_now = 1.0;
            self.emit_attr(1, Some(c), 1.0, 1.0, &[]);
            return Ok(());
        }
        // While its "about to die" triggers run the hero still counts as alive (live*Cells).
        self.dying.insert(c);
        let r = self.fire("getDeadlyHurt", &[Obj::Cell(c)], FireOpts::default());
        self.dying.remove(&c);
        r?;
        if self.cells[c].hp_now > 0.0 { return Ok(()); } // saved (revive/immortal)
        self.fallen.insert(c);
        self.fire("die", &[Obj::Cell(c)], FireOpts::default())?;
        if self.cells[c].hp_now > 0.0 { return Ok(()); }
        // dead_clear states go away with the hero
        let keep: Vec<usize> = self.cells[c].states.iter().copied().filter(|s| self.states[*s].cfg.gf("dead_clear") == 0.0).collect();
        self.set_states(Obj::Cell(c), keep);
        // Energy stays with a fallen hero
        self.drop_dead_cards(c);
        self.check_end();
        Ok(())
    }
    /// Whose result-screen stats a heal or Shield given to `to` counts for.
    fn credit_target(&self, to: Obj) -> (bool, usize) {
        if let (Some(atk), Some(ns)) = (self.ctx.atk_cell, self.ctx.now_state) {
            let inst = &self.states[ns].installer;
            if !inst.is_empty() && *inst != self.cells[atk].cellid && self.cells[atk].team != self.team_of(to) {
                if let Some(by) = self.teams.iter().flat_map(|t| self.teams_a[*t].cells.iter().copied()).find(|c| self.cells[*c].cellid == *inst) {
                    if self.cells[by].team == self.team_of(to) { return (true, by); }
                }
            }
        }
        match self.ctx.atk_cell { Some(a) => (true, a), None => (false, self.ctx.atk_team) }
    }
    /// which: 0 dam, 1 heal, 2 obs
    pub fn credit_add(&mut self, to: Obj, which: u8, amt: f64) {
        let (is_cell, i) = self.credit_target(to);
        let st = if is_cell { &mut self.cells[i].stats } else { &mut self.teams_a[i].item_stats };
        match which { 0 => st.dam += amt, 1 => st.heal += amt, _ => st.obs += amt }
    }
    pub fn heal(&mut self, kind: f64, target: usize, value: f64, flags: &str) -> Vec<f64> {
        if !self.live(target) && kind != 2.0 { return vec![0.0]; }
        let atk = self.ctx.atk_cell;
        let stages = self.own_stages(flags);
        // The caster's factor rounded as the client's card text does it, then the receiver's LE11.
        let mut m = 1.0;
        if let Some(a) = atk { for n in &stages { m *= self.heal_factor(a, *n); } }
        let mut v = if m < 1.0 { (value * m + 1e-9).floor() } else { (value * m - 1e-9).ceil() };
        let mut r = 1.0;
        for n in &stages { r *= (1.0 + self.state_sum(Obj::Cell(target), &format!("LE11_{n}"))).max(0.0); }
        v = if r < 1.0 { (v * r + 1e-9).floor() } else { (v * r - 1e-9).ceil() };
        vec![self.apply_heal(target, v, None)]
    }
    /// HP back (capped at max HP), counted for `credit` (else the acting hero, see credit_target), shown to the client.
    fn apply_heal(&mut self, target: usize, v: f64, credit: Option<(bool, usize)>) -> f64 {
        let max = self.hp_max(target);
        let amount = (max - self.cells[target].hp_now).min(v).max(0.0);
        self.cells[target].hp_now += amount;
        let (is_cell, i) = credit.unwrap_or_else(|| self.credit_target(Obj::Cell(target)));
        if is_cell { self.cells[i].stats.heal += amount; } else { self.teams_a[i].item_stats.heal += amount; }
        let now = self.cells[target].hp_now;
        self.emit_attr(1, Some(target), now, amount, &[]);
        amount
    }
    /// Result-screen stats owner of a cell id or team id (items): (is_cell, index).
    fn credit_by_id(&self, id: &str) -> Option<(bool, usize)> {
        if id.is_empty() { return None; }
        for &t in &self.teams {
            if self.teams_a[t].teamid == id { return Some((false, t)); }
            if let Some(c) = self.teams_a[t].cells.iter().copied().find(|c| self.cells[*c].cellid == id) { return Some((true, c)); }
        }
        None
    }
    /// The card-kind stages of what is being played: [0, ...the card's kinds] (items count as gear, 8), else [0].
    pub fn cast_stages(&self) -> Vec<i32> {
        let Some(card) = self.ctx.now_skill else { return vec![0] };
        if let Some(o) = self.cards[card].owner_cell { if Some(o) != self.ctx.atk_cell { return vec![0]; } }
        let mut out = vec![0];
        for t in card_types(&self.card_cfg(card)) {
            let t = if t == 9.0 { 8 } else { t as i32 };
            if t > 0 && t <= 8 && !out.contains(&t) { out.push(t); }
        }
        out
    }
    /// One side of a hit, heal or Shield, worked out the way damage() / heal() do it, for scripts that need the number before it lands
    /// (judgeDamage / judgeTaken / judgeHealing / judgeReceived; docs/MODIFIER_AUDIT.md). `keys`: the families of that side; `stages`: the
    /// ones the script names. When `o` is the hero playing the current card, that card's own bonuses count at those stages too. Each factor
    /// is at least 0; the product rounds up when it raises the value and, when it lowers it, down ('' as toInt), up ('CEIL') or up to at
    /// least 1 ('MIN1'). `derived`: a value made from a hit just dealt skips the all-in-one bonuses (the hit had them).
    pub fn judge(&self, o: usize, value: f64, keys: &[&str], stages: &[i32], round: &str, derived: bool) -> f64 {
        let card = self.ctx.now_skill.filter(|_| self.ctx.atk_cell == Some(o)).filter(|c| self.cards[*c].owner_cell == Some(o));
        let mut m = 1.0;
        for n in stages {
            for key in keys {
                let k = format!("{key}_{n}");
                let mut s = self.state_sum(Obj::Cell(o), &k) + card.map(|c| self.card_sum(c, &k)).unwrap_or(0.0);
                if derived { s -= self.all_in_one_sum(o, &k); }
                m *= (1.0 + s).max(0.0);
            }
        }
        if m >= 1.0 || round == "CEIL" { return (value * m - 1e-9).ceil(); }
        if round == "MIN1" { return (value * m - 1e-9).ceil().max(1.0); }
        (value * m + 1e-9).floor()
    }
    /// The part of `key` (e.g. LE9_3) on `o` that comes from all-in-one states: ones raising damage, healing and Shield of the same card
    /// kind together (Orb of Destruction, Rune Pupil, ...). Found by what they carry, so new gear is covered.
    fn all_in_one_sum(&self, o: usize, key: &str) -> f64 {
        let Some(k) = key.split('_').nth(1) else { return 0.0 };
        if k == "0" { return 0.0; } // card-kind stages only
        let mut s = 0.0;
        let team = self.cells[o].team;
        for list in [&self.cells[o].states, &self.teams_a[team].states] {
            for &si in list {
                let st = &self.states[si];
                if st.disable != 0.0 { continue; }
                let has = |f: &str| { let want = format!("{f}_{k}"); st.seq.iter().any(|e| e.key == want) };
                if !(has("LE5") && has("LE9") && has("LE31")) { continue; }
                for e in &st.seq { if e.key == key { s += if e.per_stack { e.value * st.now_stack } else { e.value }; } }
            }
        }
        s
    }
    /// Damage a state stored when its card was played, landing now: the caster's side was worked out then (judgeDamage), so only the
    /// receiver's (LE7, at the stages of the card that installed it) applies. Not a direct hit; a Shield takes it. It counts for the hero
    /// who installed it.
    pub fn delay_damage(&mut self, target: usize, value: f64, st: Option<usize>) -> SResult<Vec<f64>> {
        let stages = st.map(|s| self.states[s].origin_stages.clone()).unwrap_or_else(|| vec![0]);
        let by = st.map(|s| self.states[s].origin_by.clone()).filter(|b| !b.is_empty());
        let mut flags: String = stages.iter().map(|n| (65 + *n as u8) as char).collect();
        if flags.is_empty() { flags = "NONE".into(); }
        self.damage_by(0.0, target, value, "C", &flags, by.as_deref())
    }
    /// Healing a state stored when its card was played, landing now: the receiver's LE11 at the stages of the card that installed it,
    /// counted for the healer.
    pub fn delay_heal(&mut self, target: usize, value: f64, st: Option<usize>) -> Vec<f64> {
        if !self.live(target) { return vec![0.0]; }
        let stages = st.map(|s| self.states[s].origin_stages.clone()).unwrap_or_else(|| vec![0]);
        let mut r = 1.0;
        for n in stages { r *= (1.0 + self.state_sum(Obj::Cell(target), &format!("LE11_{n}"))).max(0.0); }
        let v = if r < 1.0 { (value * r + 1e-9).floor() } else { (value * r - 1e-9).ceil() };
        let credit = st.and_then(|s| self.credit_by_id(&self.states[s].origin_by));
        vec![self.apply_heal(target, v, credit)]
    }
    /// A fallen hero's cards leave the library.
    fn drop_dead_cards(&mut self, c: usize) {
        let t = self.cells[c].team;
        let n = self.teams_a[t].cards_lib.len();
        let keep: Vec<usize> = self.teams_a[t].cards_lib.iter().copied().filter(|k| self.cards[*k].owner_cell != Some(c)).collect();
        self.teams_a[t].cards_lib = keep;
        if self.teams_a[t].cards_lib.len() != n { self.emit_lib(t); }
    }
    pub fn revive(&mut self, c: usize) -> SResult<()> {
        if self.live(c) { return Ok(()); }
        self.fallen.remove(&c);
        self.cells[c].hp_now = 1.0;
        let h = self.cells[c].hp_now;
        self.emit_attr(1, Some(c), h, 1.0, &[]);
        self.fire("revive", &[Obj::Cell(c)], FireOpts::default())
    }
    /// Energy for being hit: 50 per max HP of the hit (before Block and Shield), the remainder carried over.
    pub fn hit_energy(&mut self, c: usize, hp_lost: f64) {
        let max = self.hp_max(c);
        if hp_lost <= 0.0 || max <= 0.0 || self.cells[c].hp_now <= 0.0 { return; }
        let total = self.hit_energy_rest.get(&c).copied().unwrap_or(0.0) + hp_lost * 50.0 / max;
        let gain = (total + 1e-9).floor();
        self.hit_energy_rest.insert(c, total - gain);
        if gain > 0.0 { self.add_anger(c, gain, true); }
    }
    /// noFx: the event carries no effect row (skeffcfgid 0).
    pub fn add_anger(&mut self, c: usize, d: f64, no_fx: bool) { self.add_anger_rated(c, d, no_fx, true) }
    /// rated false: delayed energy (delayAnger), whose script applied the rate when the energy was stored.
    pub fn add_anger_rated(&mut self, c: usize, d: f64, no_fx: bool, rated: bool) {
        if !self.live(c) { return; }
        let mut d = d;
        // LE15 is an energy-gain rate: Hollow (state 57) installs -1, i.e. -100%.
        if d > 0.0 && rated { d = jsround(d * (1.0 + self.state_sum(Obj::Cell(c), "LE15")).max(0.0)); }
        if d == 0.0 { return; }
        let v = self.cells[c].anger_max.min(self.cells[c].anger + d).max(0.0);
        let delta = v - self.cells[c].anger;
        self.cells[c].anger = v;
        if no_fx { self.emit_attr(3, Some(c), v, delta, &[("skeffcfgid", json!(0))]); } else { self.emit_attr(3, Some(c), v, delta, &[]); }
    }

    // ---- cards
    /// `owner`: a cell, a team, or anything else (the current attacking team).
    pub fn create_card(&mut self, owner: &V, skill_id: i64) -> usize {
        let (cell, team) = match owner { V::Obj(Obj::Cell(c)) => (Some(*c), self.cells[*c].team), V::Obj(Obj::Team(t)) => (None, *t), _ => (None, self.ctx.atk_team) };
        let uid = self.uid("skill"); // uid must start with 'skill': the client types state owners by id (skill* = card, *_* = hero, else team)
        let ci = self.cards.len();
        self.cards.push(BCard { uid, skill_id, team, owner_cell: cell, states: vec![], temps: HashMap::default(), level: 1, parent: None });
        ci
    }
    /// The hero's card kit: the talent's `skill` list when a talent is in use, else Cfg_Hero.skills.
    pub fn hero_skills(&self, c: usize) -> Vec<i64> {
        let cell = &self.cells[c];
        let from_talent = if cell.talent != 0 { row_rc("Cfg_HeroTalent_Json", cell.talent).gt("skill") } else { String::new() };
        let list = if !from_talent.is_empty() { from_talent } else { row_rc("Cfg_Hero_Json", cell.hero_id).gt("skills") };
        list.split(';').map(|x| n0(x) as i64).filter(|x| *x != 0).collect()
    }
    /// Draws fill the hand up to the limit and stop there; the rest stays in the library.
    pub fn draw(&mut self, t: usize, n: f64) -> SResult<()> {
        let mut got: Vec<usize> = vec![];
        self.fire("beforeDrawing", &[Obj::Team(t)], FireOpts::default())?;
        let mut i = 0.0;
        while i < n {
            i += 1.0;
            if (self.teams_a[t].cards_now.len() + got.len()) as f64 >= self.hand_limit(t) { break; }
            if self.teams_a[t].cards_lib.is_empty() {
                // The cards drawn so far go into the hand first: the rebuild leaves out gear and battle items that are in the hand
                if !got.is_empty() { let mut l = self.teams_a[t].cards_now.clone(); l.extend(got.drain(..)); self.set_hand(t, l)?; }
                self.refill_lib(t)?;
                if self.teams_a[t].cards_lib.is_empty() { break; }
            }
            got.push(self.teams_a[t].cards_lib.remove(0));
        }
        self.emit_lib(t);
        if !got.is_empty() { let mut l = self.teams_a[t].cards_now.clone(); l.extend(got); self.set_hand(t, l)?; }
        self.fire("afterDrawing", &[Obj::Team(t)], FireOpts::default())
    }
    /// An empty library resets (as for a draw). Also the script builtin refillCardsLib.
    pub fn refill_lib(&mut self, t: usize) -> SResult<()> {
        if !self.teams_a[t].cards_lib.is_empty() { return Ok(()); }
        self.fire("createCardsLib", &[Obj::Team(t)], FireOpts::default())?;
        self.emit_lib(t);
        Ok(())
    }

    // ---- flow
    /// Battle start: system states (1029), deck (createCardsLib).
    pub fn start(&mut self) -> SResult<()> {
        // Heroes that are full before the battle-start scripts are full after them.
        let full: Vec<usize> = self.teams.iter().flat_map(|t| self.teams_a[*t].cells.iter().copied()).filter(|c| self.cells[*c].hp_now >= self.hp_max(*c)).collect();
        self.starting = true;
        for t in self.teams.clone() { self.run_effect(1029, |c| { c.atk_team = t; c.atk_cell = None; }, &[])?; }
        for c in &full { if self.cells[*c].hp_now > 0.0 && self.hp_max(*c) > self.cells[*c].hp_now { self.cells[*c].hp_now = self.hp_max(*c); } }
        for t in self.teams.clone() { self.clamp_hp(Obj::Team(t)); } // and lowered Max HP lowers it
        self.starting = false;
        for t in self.teams.clone() {
            self.teams_a[t].mana_now = self.mana_max(t);
            let ctx = Ctx { atk_team: t, atk_cell: None, ..self.ctx };
            self.with_ctx(ctx, |e| e.fire("createCardsLib", &[Obj::Team(t)], FireOpts::default()))?;
            self.emit_lib(t);
        }
        // The second player's coin (state 21 sequenceLast) is handed out after the mulligan (giveCoin).
        Ok(())
    }

    pub fn request_choice(&mut self, ty: i64, n: f64, kind: i64) {
        let t = self.ctx.atk_team;
        let after = self.ctx.now_skill.map(|s| self.card_cfg(s).gf("afterChooseEffect") as i64).unwrap_or(0);
        let offer: Vec<usize> = self.teams_a[t].select_lib1.iter().copied().filter(|c| !row_rc("Cfg_SkillDefine_Json", self.cards[*c].skill_id).is_null()).collect();
        if offer.is_empty() { return; }
        let num_ = n.min(offer.len() as f64).max(0.0) as usize;
        let pending = PendingChoice { team: t, num: num_, ctx: self.ctx, after, show: None };
        if self.teams_a[t].is_npc {
            self.pending_choice = Some(pending);
            self.choose(t, &[]); // AI: random pick
            return;
        }
        let show = json!({ "teamid": self.teams_a[t].teamid, "ty": ty, "kind": kind, "num": num_, "cards": offer.iter().map(|c| self.b_card(*c, 0)).collect::<Vec<_>>() });
        // `show`: sent again to the chooser after a reconnect
        self.pending_choice = Some(PendingChoice { show: Some(show.clone()), ..pending });
        self.emit("ShowChooseCardEvent", show);
    }

    /// ChooseCardEvent (or a timeout/AI with no uids = random pick).
    pub fn choose(&mut self, t: usize, uids: &[String]) {
        let ok = matches!(&self.pending_choice, Some(p) if p.team == t);
        if !ok { return; }
        let p = self.pending_choice.take().unwrap();
        let lib1 = self.teams_a[t].select_lib1.clone();
        let mut picked: Vec<usize> = lib1.iter().copied().filter(|c| uids.contains(&self.cards[*c].uid)).take(p.num).collect();
        if picked.len() < p.num {
            let mut rest: Vec<usize> = lib1.iter().copied().filter(|c| !picked.contains(c)).collect();
            for i in (1..rest.len()).rev() { let j = (self.random() * (i as f64 + 1.0)).floor() as usize; rest.swap(i, j); }
            let need = p.num - picked.len();
            picked.extend(rest.into_iter().take(need));
        }
        self.teams_a[t].select_lib2 = picked.clone();
        // Which card(s) the team took: the other player's client shows the choice face down and only resolves it on this.
        if !self.teams_a[t].is_npc {
            let mut body = json!({ "teamid": self.teams_a[t].teamid, "cards": picked.iter().map(|c| self.b_card(*c, 0)).collect::<Vec<_>>() });
            if uids.is_empty() { body.put("toChooser", true); }
            self.emit("ShowChooseOneEvent", body);
        }
        if p.after != 0 {
            let r = self.with_ctx(p.ctx, |e| e.run_effect(p.after, |_| {}, &[]));
            if let Err(err) = r { self.deferred_abort = Some(err); }
        }
        self.check_end();
    }

    pub fn emit_init_swaps(&mut self) {
        for sw in std::mem::take(&mut self.init_swaps) {
            self.emit_cards(sw.team, &sw.removed, 2);
            self.emit_cards(sw.team, &sw.added, 1);
        }
        // The library after the opening hands.
        for t in self.teams.clone() { self.emit_lib(t); }
    }
    /// Mulligan: take the opening hand off the library (shown in the exchange dialog).
    pub fn deal_init(&mut self, t: usize, n: usize) -> Vec<usize> {
        let k = n.min(self.teams_a[t].cards_lib.len());
        self.teams_a[t].cards_lib.drain(0..k).collect()
    }
    /// Mulligan result: discarded cards go back into the library (shuffled), replacements are drawn; the hand is set without NewCard events.
    pub fn finish_init(&mut self, t: usize, init: &[usize], discard_uids: &[String]) -> Vec<usize> {
        let keep: Vec<usize> = init.iter().copied().filter(|c| !discard_uids.contains(&self.cards[*c].uid)).collect();
        let back: Vec<usize> = init.iter().copied().filter(|c| discard_uids.contains(&self.cards[*c].uid)).collect();
        let k = back.len().min(self.teams_a[t].cards_lib.len());
        let repl: Vec<usize> = self.teams_a[t].cards_lib.drain(0..k).collect();
        self.teams_a[t].cards_lib.extend(back.iter().copied());
        for i in (1..self.teams_a[t].cards_lib.len()).rev() { let j = (self.random() * (i as f64 + 1.0)).floor() as usize; self.teams_a[t].cards_lib.swap(i, j); }
        let mut hand = keep;
        hand.extend(repl.iter().copied());
        self.teams_a[t].cards_now = hand.clone();
        self.skip_draw.insert(t);
        self.init_swaps.push(InitSwap { team: t, removed: back, added: repl });
        hand
    }
    /// Leah's Coin (state 21 sequenceLast) for the second player: handed out right after the mulligan.
    pub fn give_coin(&mut self) -> SResult<()> {
        let t = self.teams[1];
        if matches!(self.teams_a[t].temps.get("coinGiven"), Some(v) if truthy(v)) { return Ok(()); }
        self.teams_a[t].temps.insert("coinGiven".into(), V::Num(1.0));
        let ctx = Ctx { atk_team: t, atk_cell: None, now_skill: None, ..self.ctx };
        self.with_ctx(ctx, |e| e.fire("sequenceLast", &[Obj::Team(t)], FireOpts::default()))
    }
    /// Boss battle: the cards of the boss's turn, dealt to its hand.
    pub fn boss_hand(&mut self, t: usize, skills: &[i64]) -> SResult<()> {
        let cell = self.teams_a[t].cells[0];
        let mut cards = vec![];
        for id in skills {
            let found = self.teams_a[t].bigskills.iter().copied().find(|c| self.cards[*c].skill_id == *id);
            cards.push(match found { Some(c) => c, None => self.create_card(&V::Obj(Obj::Cell(cell)), *id) });
        }
        self.boss_cards = cards.clone();
        self.set_hand(t, vec![])?; // what is left of its last turn
        let hand: Vec<usize> = cards.into_iter().filter(|c| !self.teams_a[t].bigskills.contains(c)).collect();
        self.set_hand(t, hand)
    }

    pub fn start_turn(&mut self, t: usize) -> SResult<()> {
        self.turn_team = t;
        if let Some(boss) = self.opts.boss.clone() {
            if self.teams_a[t].teamid == boss.team {
                let rage = ((self.round_idx + 2) as f64 - boss.rage_turn).max(0.0) * boss.rage_step;
                for c in self.teams_a[t].cells.clone() {
                    let base = match self.cells[c].temps.get("bossAtk") { Some(V::Num(n)) => *n, _ => self.cells[c].atk_base };
                    self.cells[c].temps.insert("bossAtk".into(), V::Num(base));
                    self.cells[c].atk_base = jsround(base * (1.0 + rage));
                }
            }
        }
        self.teams_a[t].used_cards.push(vec![]);
        let ctx = Ctx { atk_team: t, atk_cell: None, now_skill: None, ..self.ctx };
        self.with_ctx(ctx, |e| -> SResult<()> {
            e.emit("NormalStartFragment", json!({}));
            // "Delay: ... at the start of your next turn" states last 1 turn and expire at turn start: their turnStart trigger must run
            // before the duration tick (script 1037) removes them.
            e.fire("turnStart", &[Obj::Team(t)], FireOpts { deep: true, ..Default::default() })?;
            e.fire("turnStartStateDuration", &[Obj::Team(t)], FireOpts::default())?;
            e.teams_a[t].mana_now = e.mana_max(t);
            e.emit_mp(t);
            if e.skip_draw.remove(&t) {} else {
                let first = e.teams_a[t].first_draw.take();
                let per = { let g = n0(&global_str("drawCardNumPerTurn")); if g != 0.0 { g } else { 5.0 } };
                let n = first.map(|x| x as f64).or(e.teams_a[t].draw_per_turn.map(|x| x as f64)).unwrap_or(per);
                e.draw(t, n)?;
            }
            e.emit("NormalEndFragment", json!({}));
            Ok(())
        })?;
        let round_time = self.opts.round_time.map(|x| x as f64).unwrap_or_else(|| { let g = n0(&global_str("pvpRoundTimeLimit")); if g != 0.0 { g } else { 45.0 } });
        // cardnum = library size (client Team.CardNum, the deck counter)
        let (id, mp, lib) = (self.teams_a[t].teamid.clone(), self.teams_a[t].mana_now, self.teams_a[t].cards_lib.len());
        self.emit("TurnEvent", json!({ "teamid": id, "mp": n_(mp), "cardnum": lib, "roundtime": n_(round_time) }));
        Ok(())
    }

    pub fn end_turn(&mut self, t: usize) -> SResult<()> {
        if self.turn_team != t || self.over.is_some() { return Ok(()); }
        if matches!(&self.pending_choice, Some(p) if p.team == t) { self.choose(t, &[]); }
        let ctx = Ctx { atk_team: t, atk_cell: None, now_skill: None, ..self.ctx };
        let other = self.other(t);
        self.with_ctx(ctx, |e| -> SResult<()> {
            e.emit("NormalStartFragment", json!({}));
            e.fire("beforeTurnEnd", &[Obj::Team(t)], FireOpts { deep: true, ..Default::default() })?;
            e.fire("turnEnd", &[Obj::Team(t)], FireOpts { deep: true, ..Default::default() })?;
            e.fire("turnEndStateDuration", &[Obj::Team(t)], FireOpts::default())?;
            e.emit("NormalEndFragment", json!({}));
            Ok(())
        })?;
        let id = self.teams_a[t].teamid.clone();
        self.emit("EndRoundEvent", json!({ "teamid": id }));
        if self.over.is_some() { return Ok(()); }
        if let Some(b) = &self.opts.boss {
            if self.teams_a[t].teamid != b.team && self.round_idx + 1 >= b.turns { self.over = Some(t); return Ok(()); } // the boss's fight is over: its score counts
        }
        let next = self.other(t);
        if next == self.teams[0] { self.round_idx += 1; }
        if self.round_idx >= round_cap() { self.over = Some(NO_WINNER); return Ok(()); }
        self.start_turn(next)
    }

    /// Whether the owner may use this card now. Returns a FightErrorCode or 0.
    pub fn can_use(&self, card: usize, is_ex: bool) -> i64 {
        let cfg = self.card_cfg(card);
        // unDirectUse cards only change while held; playing one would just throw it away
        if !is_ex && cfg.gf("unDirectUse") != 0.0 { return 9; }
        let Some(cell) = self.cards[card].owner_cell else { return 0 };
        if self.cells[cell].hp_now <= 0.0 { return 7; }
        let st = cfg.gf("skill_type");
        let o = Obj::Cell(cell);
        if is_ex { return if self.state_sum(o, "LE25") > 0.0 { 8 } else { 0 }; }
        if card_types(&cfg).contains(&SKILLTYPE_ATTACK) && self.state_sum(o, "LE23") > 0.0 { return 8; }
        if (st == 2.0 || st == 4.0) && self.state_sum(o, "LE24") > 0.0 { return 8; }
        0
    }
    /// A stunned hero's (LE24) hand cards other than plain Attacks are locked, Gear included (the client's own rule).
    pub fn stun_locked(&self, card: usize) -> bool {
        match self.cards[card].owner_cell { Some(c) => self.card_cfg(card).gf("skill_type") != SKILLTYPE_ATTACK && self.state_sum(Obj::Cell(c), "LE24") > 0.0, None => false }
    }

    /// Validate and play a card. Returns a rejection reason (logged; the client always gets ErrEvent ty 6) or 0.
    pub fn use_card(&mut self, t: usize, card_uid: &str, target_cell_id: &str) -> SResult<i64> {
        if self.over.is_some() { return Ok(1); }
        if self.turn_team != t { return Ok(2); }
        if self.pending_choice.is_some() { return Ok(6); }
        let mut card = self.teams_a[t].cards_now.iter().copied().find(|c| self.cards[*c].uid == card_uid);
        let mut is_ex = false;
        if card.is_none() { card = self.teams_a[t].bigskills.iter().copied().find(|c| self.cards[*c].uid == card_uid); is_ex = card.is_some(); }
        let Some(card) = card else { return Ok(3) };
        let cost = if is_ex { 0.0 } else { self.card_mp(card) };
        if cost > self.teams_a[t].mana_now { return Ok(4); }
        let owner = self.cards[card].owner_cell;
        if is_ex && owner.map(|c| self.cells[c].anger < self.cells[c].anger_max).unwrap_or(true) { return Ok(5); }
        let blocked = self.can_use(card, is_ex);
        if blocked != 0 { return Ok(blocked); }
        let target = self.teams.iter().flat_map(|x| self.teams_a[*x].cells.iter().copied()).find(|c| self.cells[*c].cellid == target_cell_id);
        let ctx = Ctx { atk_team: t, atk_cell: owner, now_skill: Some(card), skill_target: target, now_state: None, eff_row: 0 };
        let r = self.with_ctx(ctx, |e| -> SResult<()> {
            if cost != 0.0 { e.teams_a[t].mana_now -= cost; e.teams_a[t].mana_spent += cost; e.emit_mp(t); }
            if is_ex { e.teams_a[t].ex_used += 1; } else { e.teams_a[t].cards_played += 1; }
            if is_ex {
                let cell = owner.unwrap();
                e.cells[cell].anger = 0.0;
                let max = e.cells[cell].anger_max;
                e.emit_attr(3, Some(cell), 0.0, -max, &[]);
            } else { let hand: Vec<usize> = e.teams_a[t].cards_now.iter().copied().filter(|c| *c != card).collect(); e.set_hand(t, hand)?; }
            let cfg = e.card_cfg(card);
            let types = card_types(&cfg);
            // a skill that "also counts as an Attack card" fires the attack triggers too
            e.fire("trigUseSkillType", &[Obj::Team(t)], FireOpts { deep: true, skill_type: Some(types.clone()), by: Some(owner) })?;
            e.emit("NormalStartFragment", json!({}));
            let (sid, uid, cid) = (e.cards[card].skill_id, e.cards[card].uid.clone(), e.cell_id(owner));
            e.emit("SkillStartFragment", json!({ "skcfgid": sid, "skuid": uid, "atkcell": cid }));
            e.in_skill_perform = true;
            let r = (|| -> SResult<()> {
                if cost != 0.0 { e.emit_team_mp(t, Some(-cost)); } // the cost, for the opponent's mana display
                let tv = match target { Some(c) => V::Obj(Obj::Cell(c)), None => V::Undef };
                e.run_effect(cfg.gf("inst_effect") as i64, |c| c.eff_row = 0, &[("target", tv)])?;
                Ok(())
            })();
            e.in_skill_perform = false;
            r?;
            e.emit("SkillEndFragment", json!({ "skcfgid": sid, "skuid": uid, "atkcell": cid }));
            e.emit("NormalEndFragment", json!({}));
            if let Some(last) = e.teams_a[t].used_cards.last_mut() { last.push(card); }
            if e.over.is_none() { e.fire("trigAfterSkillType", &[Obj::Team(t)], FireOpts { deep: true, skill_type: Some(types), by: Some(owner) })?; }
            Ok(())
        });
        r?;
        self.check_end();
        Ok(0)
    }

    pub fn check_end(&mut self) {
        if self.over.is_some() { return; }
        for t in self.teams.clone() {
            if self.teams_a[t].cells.iter().all(|c| !self.live(*c)) {
                self.over = Some(self.other(t)); // no BattleResultEvent: the client's queue rejects it; 1444 ends the battle
                return;
            }
        }
    }

    // ---- AI
    /// Where the boss aims a card: as the card's AI script has it (respects Taunt).
    pub fn boss_target(&mut self, card: usize) -> Option<usize> {
        let cfg = self.card_cfg(card);
        let mut v = self.eval_for(&cfg.gt("AITarget"), card);
        let is_cellish = |v: &V| v.cell().is_some() || matches!(v, V::List(l) if l.first().and_then(|x| x.cell()).is_some());
        if !is_cellish(&v) && cfg.gf("skillTarget") == 1.0 { v = self.eval_for("result=head(taunt(shuffle(liveDefCells())));", card); }
        v_cell(&v)
    }
    /// One AI decision: the playable card with the highest AIWeight (>0) and its AITarget, or None = end turn.
    pub fn ai_pick(&mut self, t: usize) -> Option<(usize, Option<usize>)> {
        let mut best: Option<(usize, Option<usize>, f64)> = None;
        let mut candidates: Vec<usize> = self.teams_a[t].cards_now.clone();
        for &c in &self.teams_a[t].bigskills {
            if let Some(oc) = self.cards[c].owner_cell { if self.live(oc) && self.cells[oc].anger >= self.cells[oc].anger_max { candidates.push(c); } }
        }
        for card in candidates {
            if let Some(oc) = self.cards[card].owner_cell { if !self.live(oc) { continue; } }
            let is_ex = self.teams_a[t].bigskills.contains(&card);
            if !is_ex && self.card_mp(card) > self.teams_a[t].mana_now { continue; }
            if self.can_use(card, is_ex) != 0 || (!is_ex && self.stun_locked(card)) { continue; }
            let cfg = self.card_cfg(card);
            let w = num(&self.eval_for(&cfg.gt("AIWeight"), card));
            if w <= 0.0 { continue; }
            if best.as_ref().map(|b| w > b.2).unwrap_or(true) {
                let tv = self.eval_for(&cfg.gt("AITarget"), card);
                best = Some((card, v_cell(&tv), w));
            }
        }
        best.map(|b| (b.0, b.1))
    }
}

fn v_cell(v: &V) -> Option<usize> {
    match v { V::Obj(Obj::Cell(c)) => Some(*c), V::List(l) => l.first().and_then(|x| x.cell()), _ => None }
}
fn num_json(v: &Value) -> f64 { num(&match v { Value::Number(n) => V::Num(n.as_f64().unwrap_or(0.0)), Value::String(s) => V::Str(s.clone()), Value::Bool(b) => V::Bool(*b), _ => V::Undef }) }
const KEYWORD_FROST_ID: f64 = 150007.0;
const INSTALLER_SIDE_IDS: [i64; 3] = [5, 104152, 104153];

#[allow(dead_code)]
fn _unused(_: HashSet<i64>) {}
