//! Script builtins (the function table of the battle script language) and attribute access for the engine objects.
use crate::battle_engine::*;
use crate::cfg::{global_str, row_rc, table};
use crate::jx::{Jx, JxMut, JxNum, JxArr, int, text, fmt_f64, jn};
use crate::jx::truthy as jtruthy;
use crate::script::*;
use crate::{wgame, wwarn};
use serde_json::{json, Value};
use crate::fxhash::FxMap as HashMap;

fn a(args: &[V], i: usize) -> V { args.get(i).cloned().unwrap_or(V::Undef) }
fn jnum(v: &Value) -> f64 { crate::jx::num(v) }
fn objs(l: Vec<usize>, f: fn(usize) -> Obj) -> V { V::List(l.into_iter().map(|i| V::Obj(f(i))).collect()) }
fn vcell(i: usize) -> V { V::Obj(Obj::Cell(i)) }
fn vteam(i: usize) -> V { V::Obj(Obj::Team(i)) }
fn vcard(i: usize) -> V { V::Obj(Obj::Card(i)) }
fn vstate(i: usize) -> V { V::Obj(Obj::State(i)) }
fn is_obj_like(v: &V) -> bool { matches!(v, V::Obj(_) | V::List(_) | V::Sym(_) | V::Null) }
/// JS `a === b`.
fn strict_eq(x: &V, y: &V) -> bool {
    match (x, y) {
        (V::Num(p), V::Num(q)) => p == q,
        (V::Str(p), V::Str(q)) => p == q,
        (V::Bool(p), V::Bool(q)) => p == q,
        (V::Obj(p), V::Obj(q)) => p == q,
        (V::Undef, V::Undef) | (V::Null, V::Null) => true,
        (V::Sym(p), V::Sym(q)) => p == q,
        _ => false,
    }
}
fn cmp(x: &V, op: &str, y: &V) -> bool {
    match op {
        "EQ" => strict_eq(x, y) || (!is_obj_like(x) && num(x) == num(y) && !(x.is_sym() || y.is_sym())),
        "NE" | "NEQ" => !(strict_eq(x, y) || num(x) == num(y)),
        "GT" => num(x) > num(y),
        "GTE" | "GE" => num(x) >= num(y),
        "LT" => num(x) < num(y),
        "LTE" | "LE" => num(x) <= num(y),
        _ => false,
    }
}
fn temp(m: &HashMap<String, V>, k: &str) -> V { m.get(k).cloned().unwrap_or(V::Num(0.0)) }

impl Engine {
    fn cells_of(&self, t: usize, live_only: bool) -> V {
        let mut l = self.teams_a[t].cells.clone();
        l.sort_by_key(|c| self.cells[*c].pos);
        V::List(l.into_iter().filter(|c| !live_only || self.live(*c) || self.dying.contains(c)).map(vcell).collect())
    }

    pub fn get_attr(&mut self, o: &V, attr: &str) -> V {
        match o {
            V::Obj(Obj::Cell(c)) => self.cell_attr(*c, attr),
            V::Obj(Obj::Team(t)) => self.team_attr(*t, attr),
            V::Obj(Obj::Card(c)) => self.card_attr(*c, attr),
            V::Obj(Obj::State(s)) => self.state_attr(*s, attr),
            _ => V::Num(0.0),
        }
    }
    fn cell_attr(&mut self, c: usize, a: &str) -> V {
        let cell = &self.cells[c];
        match a {
            "states" => objs(cell.states.clone(), Obj::State),
            "hpNow" => V::Num(cell.hp_now),
            "hpMax" | "hpmax" => V::Num(self.hp_max(c)),
            "atkNow" => V::Num(self.atk_now(c)),
            "anger" => V::Num(cell.anger),
            "heroId" => V::Num(cell.hero_id as f64),
            "lastDamage" => V::Num(cell.last_damage),
            "hurt" => V::Num(cell.hurt),
            "cellUid" => V::Str(cell.cellid.clone()),
            "talent" => V::Num(cell.talent as f64),
            "talenteffect" => V::Num(jnum(row_rc("Cfg_HeroTalent_Json", cell.talent).g("effectId"))),
            "usedItems" => V::List(cell.used_items.iter().map(|x| V::Num(*x as f64)).collect()),
            "initItems" => V::List(cell.init_items.iter().map(|x| V::Num(*x as f64)).collect()),
            // the hero's kit as cards: the scripts filter it by skillType and read ownerCell/skillId
            "roleSkills" => { let ids = self.hero_skills(c); V::List(ids.into_iter().map(|id| vcard(self.create_card(&vcell(c), id))).collect()) }
            "skin" => V::Num(cell.skin as f64),
            "pos" | "r" => V::Num(cell.pos as f64),
            "selectable" => V::Num(if self.live(c) { 1.0 } else { 0.0 }),
            _ => temp(&cell.temps, a),
        }
    }
    fn team_attr(&mut self, t: usize, a: &str) -> V {
        let team = &self.teams_a[t];
        match a {
            "cardsNow" => objs(team.cards_now.clone(), Obj::Card),
            "cardsLib" => objs(team.cards_lib.clone(), Obj::Card),
            "manaNow" => V::Num(team.mana_now),
            "manaMax" => V::Num(self.mana_max(t)),
            "states" => objs(team.states.clone(), Obj::State),
            "cells" => objs(team.cells.clone(), Obj::Cell),
            "usedCards" => V::List(team.used_cards.iter().map(|x| objs(x.clone(), Obj::Card)).collect()),
            "playerLv" => V::Num(1.0),
            "isNPC" => V::Bool(team.is_npc),
            "lastCardsGot" => objs(team.last_cards_got.clone(), Obj::Card),
            "initItems" => V::List(team.init_items.iter().map(|x| V::Num(*x as f64)).collect()),
            "usedItems" => V::List(team.used_items.iter().map(|x| V::Num(*x as f64)).collect()),
            "createCount" => V::Num(team.create_count as f64),
            "selectLib1" => objs(team.select_lib1.clone(), Obj::Card),
            "selectLib2" => objs(team.select_lib2.clone(), Obj::Card),
            "triggerevent" => V::Num(team.triggerevent as f64),
            _ => temp(&team.temps, a),
        }
    }
    fn card_attr(&mut self, c: usize, a: &str) -> V {
        let card = &self.cards[c];
        match a {
            "ownerCell" => match card.owner_cell { Some(x) => vcell(x), None => vteam(card.team) },
            // Cfg_SkillDefine.owner: the hero the skill belongs to (compared with heroId; effect 3233102)
            "owner" => V::Num(self.card_cfg(c).gf("owner")),
            "skillId" => V::Num(card.skill_id as f64),
            "cardMP" => V::Num(self.card_mp(c)),
            "cardCfgMp" => V::Num(self.card_cfg(c).gf("mp")),
            "states" => objs(card.states.clone(), Obj::State),
            "skillType" => V::Num(self.card_cfg(c).gf("skill_type")),
            _ => temp(&card.temps, a),
        }
    }
    fn state_attr(&mut self, s: usize, a: &str) -> V {
        let st = &self.states[s];
        match a {
            "seqValue" => V::List(st.seq.iter().map(|e| V::Num(if e.per_stack { e.value * st.now_stack } else { e.value })).collect()),
            "seqType" => V::List(st.seq.iter().map(|e| V::Str(e.key.clone())).collect()),
            "disable" => V::Num(st.disable),
            "nowStack" => V::Num(st.now_stack),
            "nowDuration" => V::Num(st.now_duration),
            "stateId" => V::Num(st.cfg_id as f64),
            "mark" | "positive" | "remove" | "durationPoint" => V::Num(st.cfg.gf(a)),
            _ => temp(&st.temps, a),
        }
    }

    fn set_attr(&mut self, o: &V, a: &str, v: &V) -> SResult<()> {
        let Some(ob) = o.as_obj() else { return Ok(()) };
        match ob {
            Obj::Cell(c) => {
                match a {
                    "states" => { let l: Vec<usize> = seq(v).iter().filter_map(|x| x.state()).collect(); self.set_states(ob, l); }
                    "hpNow" => {
                        let before = self.cells[c].hp_now;
                        let max = self.hp_max(c);
                        let now = jsround(num(v)).min(max).max(0.0);
                        self.cells[c].hp_now = now;
                        if now != before { self.emit_attr(1, Some(c), now, now - before, &[]); }
                        if before > 0.0 && now <= 0.0 { self.on_deadly_pub(c)?; }
                        if self.cells[c].hp_now > 0.0 { self.fallen.remove(&c); } // set back to life by a script
                    }
                    "usedItems" => self.cells[c].used_items = seq(v).iter().map(|x| num(x) as i64).collect(),
                    "initItems" => self.cells[c].init_items = seq(v).iter().map(|x| num(x) as i64).collect(),
                    "hurt" => self.cells[c].hurt = num(v),
                    _ => { self.cells[c].temps.insert(a.to_string(), v.clone()); }
                }
            }
            Obj::Team(t) => match a {
                "cardsNow" => { let l: Vec<usize> = seq(v).iter().filter_map(|x| x.card()).collect(); self.set_hand(t, l)?; }
                "cardsLib" => self.teams_a[t].cards_lib = seq(v).iter().filter_map(|x| x.card()).collect(),
                "states" => { let l: Vec<usize> = seq(v).iter().filter_map(|x| x.state()).collect(); self.set_states(ob, l); }
                "selectLib1" => self.teams_a[t].select_lib1 = seq(v).iter().filter_map(|x| x.card()).collect(),
                "selectLib2" => self.teams_a[t].select_lib2 = seq(v).iter().filter_map(|x| x.card()).collect(),
                "createCount" => self.teams_a[t].create_count = num(v) as i64,
                "usedItems" => self.teams_a[t].used_items = seq(v).iter().map(|x| num(x) as i64).collect(),
                _ => { self.teams_a[t].temps.insert(a.to_string(), v.clone()); }
            },
            Obj::Card(c) => {
                if a == "states" {
                    // a removal must reach the client: the turn-end duration tick drops a card's cost states this way
                    let next: Vec<usize> = seq(v).iter().filter_map(|x| x.state()).collect();
                    let old = self.cards[c].states.clone();
                    for st in old { if !next.contains(&st) { self.emit_state(2, st); } }
                    self.cards[c].states = next;
                } else { self.cards[c].temps.insert(a.to_string(), v.clone()); }
            }
            Obj::State(s) => {
                match a {
                    "disable" => self.states[s].disable = num(v),
                    "nowDuration" => self.states[s].now_duration = num(v),
                    "nowStack" => {
                        let before = self.states[s].now_stack;
                        self.states[s].now_stack = num(v);
                        let owner = self.states[s].owner;
                        if self.states[s].now_stack <= 0.0 && before > 0.0 && !matches!(owner, Obj::State(_)) { // no stacks left: the state ends
                            let rest: Vec<usize> = self.states_of(owner).into_iter().filter(|x| *x != s).collect();
                            self.set_states(owner, rest);
                            return Ok(());
                        }
                    }
                    "seqValue" => {
                        let vals: Vec<f64> = seq(v).iter().map(num).collect();
                        let old = self.states[s].seq.clone();
                        self.states[s].seq = vals.iter().enumerate().map(|(i, x)| StateEntry { key: old.get(i).map(|e| e.key.clone()).unwrap_or_else(|| format!("V{i}")), value: *x, per_stack: false }).collect();
                    }
                    _ => { self.states[s].temps.insert(a.to_string(), v.clone()); return Ok(()); }
                }
                self.emit_state(3, s);
            }
        }
        Ok(())
    }

    fn filter_list(&mut self, l: &V, attr: &V, op: &V, val: &V, not: bool) -> V {
        let (attr, op) = (sym_name(attr), sym_name(op));
        let mut out = vec![];
        for x in seq(l) {
            let got = self.get_attr(&x, &attr);
            if cmp(&got, &op, val) != not { out.push(x); }
        }
        V::List(out)
    }
    fn sort_by(&mut self, l: &V, attr: &V, dir: &V) -> V {
        let attr = sym_name(attr);
        let d = if sym_name(dir) == "DESC" { -1.0 } else { 1.0 };
        let mut items: Vec<(usize, f64, V)> = vec![];
        for (i, x) in seq(l).into_iter().enumerate() { let k = num(&self.get_attr(&x, &attr)); items.push((i, k, x)); }
        items.sort_by(|p, q| {
            let c = (p.1 - q.1) * d;
            if c < 0.0 { std::cmp::Ordering::Less } else if c > 0.0 { std::cmp::Ordering::Greater } else { p.0.cmp(&q.0) }
        });
        V::List(items.into_iter().map(|x| x.2).collect())
    }
    fn entries_from(args: &[V], from: usize) -> Vec<StateEntry> {
        let mut out = vec![];
        let mut i = from;
        while i + 1 < args.len() { out.push(StateEntry { key: sym_name(&args[i]), value: num(&args[i + 1]), per_stack: false }); i += 2; }
        out
    }

    pub fn call_builtin(&mut self, name: &str, args: Vec<V>, _s: &Scope) -> SResult<V> {
        let ctx = self.ctx;
        Ok(match name {
            // --- context
            "theAtkTeam" => vteam(ctx.atk_team),
            "theDefTeam" => vteam(self.other(ctx.atk_team)),
            "theAtkCell" => match ctx.atk_cell { Some(c) => vcell(c), None => vteam(ctx.atk_team) },
            "theDefCell" => match ctx.skill_target { Some(c) => vcell(c), None => V::Undef },
            "liveAtkCells" => self.cells_of(ctx.atk_team, true),
            "liveDefCells" => { let o = self.other(ctx.atk_team); self.cells_of(o, true) }
            "allAtkCells" => self.cells_of(ctx.atk_team, false),
            "allDefCells" => { let o = self.other(ctx.atk_team); self.cells_of(o, false) }
            "getNowSkill" => match ctx.now_skill { Some(c) => vcard(c), None => V::Undef },
            "getNowState" => match ctx.now_state { Some(s) => vstate(s), None => V::Undef },
            "skillTarget" => match ctx.skill_target {
                Some(c) => vcell(c),
                None => { let o = self.other(ctx.atk_team); match self.cells_of(o, true) { V::List(l) => l.into_iter().next().unwrap_or(V::Undef), _ => V::Undef } }
            },
            "stateOwner" => match a(&args, 0).state() { Some(s) => V::Obj(self.states[s].owner), None => V::Undef },
            "classOf" => V::Num(match a(&args, 0) { V::Obj(Obj::Team(_)) => 1.0, V::Obj(Obj::Cell(_)) => 2.0, V::Obj(Obj::Card(_)) => 3.0, V::Obj(Obj::State(_)) => 4.0, _ => 0.0 }),
            "getBattleAttr" => match sym_name(&a(&args, 0)).as_str() {
                "roundIdx" => V::Num(self.round_idx as f64),
                "levelId" => V::Num(self.opts.level_id.unwrap_or(0) as f64),
                "btlModel" => V::Str(self.opts.btl_model.clone().unwrap_or_else(|| "Normal".into())),
                // tutorial levels (Leah's Coin 1002001 gives no coin there)
                "isGuide" => V::Bool(self.opts.is_guide),
                // the teams in turn order and the index of the one whose turn it is
                "sequence" => V::List(self.teams.iter().map(|t| vteam(*t)).collect()),
                "seqIndex" => V::Num(self.teams.iter().position(|t| *t == self.turn_team).unwrap_or(0) as f64),
                _ => V::Num(0.0),
            },
            "getGlobalConfig" => V::Num(n0(&global_str(&sym_name(&a(&args, 0))))),
            "getConfigValue" => V::Num(jnum(table(&sym_name(&a(&args, 0))).get(crate::jx::fmt_f64(num(&a(&args, 1))).as_str()).map(|r| r.g(&sym_name(&a(&args, 2))).clone()).as_ref().unwrap_or(&Value::Null))),
            // --- attributes
            "getCellAttr" | "getTeamAttr" => { let at = sym_name(&a(&args, 1)); self.get_attr(&a(&args, 0), &at) }
            "getCardAttr" => if a(&args, 0).card().is_some() { let at = sym_name(&a(&args, 1)); self.get_attr(&a(&args, 0), &at) } else { V::Num(0.0) },
            "getStateAttr" => if a(&args, 0).state().is_some() { let at = sym_name(&a(&args, 1)); self.get_attr(&a(&args, 0), &at) } else { V::Num(0.0) },
            "getEquipAttr" => {
                let card = a(&args, 0).card();
                let lv = card.and_then(|c| self.cards[c].owner_cell).map(|c| self.cells[c].equip_lv).unwrap_or(1);
                let id = card.map(|c| self.cards[c].skill_id).unwrap_or(0) * 100 + lv;
                V::Num(jnum(row_rc("Cfg_EquipLvUp_Json", id).g(&sym_name(&a(&args, 1)))))
            }
            "setCellAttr" | "setTeamAttr" | "setCardAttr" | "setStateAttr" => { self.set_attr(&a(&args, 0), &sym_name(&a(&args, 1)), &a(&args, 2))?; V::Undef }
            // --- states
            "addState" => {
                let o = a(&args, 0);
                let Some(ob) = o.as_obj() else { return Ok(V::Undef) };
                if matches!(ob, Obj::State(_)) { return Ok(V::Undef); }
                let mut entries = Self::entries_from(&args, 3);
                if let Obj::Cell(_) = ob {
                    let selfs = self_scaled_shield_rows().contains(&ctx.eff_row); // Deathmatch already applied by the row: receiver (Curse) only
                    for e in entries.iter_mut() { if e.key == "LE18" && e.value > 0.0 { e.value = self.shield_given(match ob { Obj::Cell(c) => c, _ => 0 }, e.value, selfs); } }
                }
                let id = num(&a(&args, 1)) as i64;
                let n = a(&args, 2);
                // 0 stacks add nothing, negative ones take stacks away. Both used to count as +1.
                if matches!(n, V::Num(x) if x == 0.0) {
                    return Ok(self.states_of(ob).into_iter().find(|s| self.states[*s].cfg_id == id).map(vstate).unwrap_or(V::Undef));
                }
                let nn = { let x = num(&n); if x != 0.0 { x } else { 1.0 } };
                match self.add_state(ob, id, nn, entries)? { Some(s) => vstate(s), None => V::Undef }
            }
            "lastingEffect" => {
                if let Some(s) = a(&args, 0).state() {
                    let k = sym_name(&a(&args, 1));
                    let v = num(&a(&args, 2));
                    let st = &mut self.states[s];
                    match st.seq.iter_mut().find(|x| x.key == k && x.per_stack) { Some(e) => e.value = v, None => st.seq.push(StateEntry { key: k, value: v, per_stack: true }) }
                }
                V::Undef
            }
            "getStateSum" => match a(&args, 0).as_obj() { Some(o) => V::Num(self.state_sum(o, &sym_name(&a(&args, 1)))), None => V::Num(0.0) },
            "getStateMulti" => match a(&args, 0).as_obj() { Some(o) => V::Num(self.state_multi(o, &sym_name(&a(&args, 1)))), None => V::Num(1.0) },
            "stateFilter" | "cardFilter" | "cellFilter" => self.filter_list(&a(&args, 0), &a(&args, 1), &a(&args, 2), &a(&args, 3), false),
            "stateFilterNot" | "cardFilterNot" => self.filter_list(&a(&args, 0), &a(&args, 1), &a(&args, 2), &a(&args, 3), true),
            "cardSort" | "cellSort" => self.sort_by(&a(&args, 0), &a(&args, 1), &a(&args, 2)),
            // --- cards
            "createCard" => vcard(self.create_card(&a(&args, 0), num(&a(&args, 1)) as i64)),
            "createCardsByCellAndSkillType" => match a(&args, 0).cell() {
                None => V::List(vec![]),
                Some(c) => {
                    let ty = num(&a(&args, 1));
                    let ids: Vec<i64> = self.hero_skills(c).into_iter().filter(|id| row_rc("Cfg_SkillDefine_Json", *id).gf("skill_type") == ty).collect();
                    V::List(ids.into_iter().map(|id| vcard(self.create_card(&vcell(c), id))).collect())
                }
            },
            "drawCard" => { if let Some(t) = a(&args, 0).team() { self.draw(t, num(&a(&args, 1)))?; } V::Undef }
            "refillCardsLib" => { if let Some(t) = a(&args, 0).team() { self.refill_lib(t)?; } V::Undef }
            "replaceCard" => {
                if let (Some(t), Some(old), Some(new)) = (a(&args, 0).team(), a(&args, 1).card(), a(&args, 2).card()) {
                    if old != new {
                        if let Some(i) = self.teams_a[t].cards_now.iter().position(|c| *c == old) {
                            self.cards[new].uid = self.cards[old].uid.clone();
                            self.teams_a[t].cards_now[i] = new;
                            let body = json!({ "newcard": self.b_card(new, 3), "teamid": self.teams_a[t].teamid });
                            self.emit("ReplaceCardEvent", body);
                        }
                    }
                }
                V::Undef
            }
            "useCard" => {
                if let (Some(t), Some(c)) = (a(&args, 0).team(), a(&args, 1).card()) {
                    if let Some(by) = ctx.now_skill {
                        if by != c && self.cards[by].owner_cell == self.cards[c].owner_cell && self.card_cfg(c).gf("skill_type") == 7.0 { self.cards[c].parent = Some(by); }
                    }
                    let oc = self.cards[c].owner_cell;
                    let eff = self.card_cfg(c).gf("inst_effect") as i64;
                    let nctx = Ctx { atk_team: t, atk_cell: oc, now_skill: Some(c), ..ctx };
                    self.with_ctx(nctx, |e| e.run_effect(eff, |_| {}, &[]))?;
                }
                V::Undef
            }
            // selectCard(n, kind): offer the team's selectLib1; n picks go to selectLib2 and the skill's afterChooseEffect runs. Every
            // script calls (1,1) "look at 3, take 1" or (1,2) "Choose: A or B": all pick ONE.
            "selectCard" => {
                let n = num(&a(&args, 0));
                self.request_choice(1, if n != 0.0 { n.max(1.0) } else { 1.0 }, num(&a(&args, 1)) as i64);
                if let Some(e) = self.deferred_abort.take() { return Err(e); }
                V::Undef
            }
            "showCardsInLib" => {
                if let Some(t) = a(&args, 1).team() {
                    let cards: Vec<Value> = seq(&a(&args, 2)).iter().filter_map(|c| c.card()).map(|c| self.b_card(c, 8)).collect();
                    let body = json!({ "ty": num(&a(&args, 0)), "teamid": self.teams_a[t].teamid, "cards": cards });
                    self.emit("ShowCardInLibEvent", body);
                }
                V::Undef
            }
            "showCardDeath" => {
                if let Some(t) = a(&args, 0).team() {
                    let cards: Vec<Value> = seq(&a(&args, 1)).iter().filter_map(|c| c.card()).map(|c| self.b_card(c, 6)).collect();
                    let body = json!({ "teamid": self.teams_a[t].teamid, "cards": cards });
                    self.emit("ShowCardDeadEvent", body);
                }
                V::Undef
            }
            // replaceEXskill(cell, skillId): the cell's EX card becomes another skill. Same uid, so the client swaps it in place.
            "replaceEXskill" => {
                let skill = num(&a(&args, 1)) as i64;
                if let Some(c) = a(&args, 0).cell() {
                    if !row_rc("Cfg_SkillDefine_Json", skill).is_null() {
                        let t = self.cells[c].team;
                        let i = self.teams_a[t].bigskills.iter().position(|k| self.cards[*k].owner_cell == Some(c));
                        let uid = match i { Some(i) => self.cards[self.teams_a[t].bigskills[i]].uid.clone(), None => format!("skillex{}", self.cells[c].cellid.replace('_', "x")) };
                        let ci = self.cards.len();
                        self.cards.push(BCard { uid, skill_id: skill, team: t, owner_cell: Some(c), states: vec![], temps: HashMap::default(), level: 1, parent: None });
                        match i { Some(i) => self.teams_a[t].bigskills[i] = ci, None => self.teams_a[t].bigskills.push(ci) }
                        let body = json!({ "newcard": self.b_card(ci, 3), "teamid": self.teams_a[t].teamid });
                        self.emit("ReplaceCardEvent", body);
                    }
                }
                V::Undef
            }
            // --- cells
            "taunt" => {
                let cells: Vec<V> = seq(&a(&args, 0)).into_iter().filter(|c| c.cell().is_some()).collect();
                let t: Vec<V> = cells.iter().filter(|c| self.cells[c.cell().unwrap()].states.iter().any(|s| { let st = &self.states[*s]; st.disable == 0.0 && st.cfg.gf("mark") == 4.0 })).cloned().collect();
                V::List(if t.is_empty() { cells } else { t })
            }
            "damageCal" => match a(&args, 1).cell() {
                Some(t) => V::List(self.damage(num(&a(&args, 0)), t, num(&a(&args, 2)), &sym_name(&a(&args, 3)), &sym_name(&a(&args, 4)))?.into_iter().map(V::Num).collect()),
                None => V::List(vec![V::Num(0.0)]),
            },
            "healCal" => match a(&args, 1).cell() {
                Some(t) => { let f = if a(&args, 3).is_undef() { "all".to_string() } else { sym_name(&a(&args, 3)) }; V::List(self.heal(num(&a(&args, 0)), t, num(&a(&args, 2)), &f).into_iter().map(V::Num).collect()) }
                None => V::List(vec![V::Num(0.0)]),
            },
            // judgeHeal: the amount a delayed heal will heal at the next turn start (healCal then applies the target modifiers).
            "judgeHeal" => {
                if a(&args, 0).cell().is_none() { return Ok(V::List(vec![V::Num(0.0)])); }
                let mut x = num(&a(&args, 1));
                let atk = ctx.atk_cell;
                let stages = if ctx.now_skill.is_some() && atk.is_some() && self.cards[ctx.now_skill.unwrap()].owner_cell == atk { self.own_stages("all") } else { vec![0] };
                let mut m = 1.0;
                if let Some(at) = atk { for n in stages { m *= self.heal_factor(at, n); } }
                x = if m < 1.0 { (x * m + 1e-9).floor() } else { (x * m - 1e-9).ceil() };
                V::List(vec![V::Num(x.max(0.0))])
            }
            // One side of a hit / heal for scripts that need the number first (Engine::judge). Arguments: the hero whose modifiers count, the
            // value, the stage letters, then optional CEIL / MIN1 and DERIVED. The final damageCal / healCal of such a value passes NONE.
            "judgeDamage" | "judgeTaken" | "judgeHealing" | "judgeReceived" => {
                let keys: &[&str] = match name { "judgeDamage" => &["LE5", "LE34", "LE35"], "judgeTaken" => &["LE7"], "judgeHealing" => &["LE9", "LE35"], _ => &["LE11"] };
                let Some(o) = a(&args, 0).cell() else { return Ok(V::Num(num(&a(&args, 1)))) };
                let marks: Vec<String> = args.iter().skip(3).map(sym_name).collect();
                let stg = a(&args, 2);
                let stages = self.stage_set(&if stg.is_undef() { String::new() } else { sym_name(&stg) });
                let round = marks.iter().find(|m| *m == "CEIL" || *m == "MIN1").cloned().unwrap_or_default();
                V::Num(self.judge(o, num(&a(&args, 1)), keys, &stages, &round, marks.iter().any(|m| m == "DERIVED")))
            }
            // A stored hit / heal landing (its state passed along: its card's stages, its installer's stats).
            "delayDamage" => match a(&args, 0).cell() {
                Some(t) => V::List(self.delay_damage(t, num(&a(&args, 1)), a(&args, 2).state().or(ctx.now_state))?.into_iter().map(V::Num).collect()),
                None => V::List(vec![V::Num(0.0)]),
            },
            "delayHeal" => match a(&args, 0).cell() {
                Some(t) => V::List(self.delay_heal(t, num(&a(&args, 1)), a(&args, 2).state().or(ctx.now_state)).into_iter().map(V::Num).collect()),
                None => V::List(vec![V::Num(0.0)]),
            },
            // Stored energy landing: the script applied the energy rate when it stored it.
            "delayAnger" => { if let Some(c) = a(&args, 0).cell() { self.add_anger_rated(c, num(&a(&args, 1)), false, false); } V::Undef }
            "revive" => { if let Some(c) = a(&args, 0).cell() { self.revive(c)?; } V::Undef }
            "addCellAnger" | "changeCurAnger" => { if let Some(c) = a(&args, 0).cell() { self.add_anger(c, num(&a(&args, 1)), false); } V::Undef }
            "changeCurMP" => {
                if let Some(t) = a(&args, 0).team() {
                    let lim = { let g = n0(&global_str("manaNowLimit")); if g != 0.0 { g } else { 10.0 } };
                    self.teams_a[t].mana_now = lim.min(self.teams_a[t].mana_now + jsround(num(&a(&args, 1)))).max(0.0);
                    self.emit_mp(t);
                }
                V::Undef
            }
            "getMidDamage" => V::Num(self.mid_damage),
            "setMidDamage" => { self.mid_damage = num(&a(&args, 0)); V::Undef }
            // useEffect(id, cell): the shared effect runs FOR that cell (its scripts read it as theAtkCell / theAtkTeam)
            "useEffect" => {
                let id = num(&a(&args, 0)) as i64;
                let target = a(&args, 1);
                if let Some(c) = target.cell() {
                    let team = self.cells[c].team;
                    self.run_effect(id, |x| { x.atk_cell = Some(c); x.atk_team = team; }, &[("target", target.clone())])?;
                } else if target.is_undef() { self.run_effect(id, |_| {}, &[])?; } else { self.run_effect(id, |_| {}, &[("target", target.clone())])?; }
                V::Undef
            }
            // --- show
            "showPkgId" => { let x = self.pkg_seq; self.pkg_seq += 1; V::Num(x as f64) }
            "showPkgStart" => {
                let body = json!({ "uid": num(&a(&args, 0)), "skeffcfgid": ctx.eff_row, "skillid": ctx.now_skill.map(|k| self.cards[k].uid.clone()).unwrap_or_default() });
                self.emit("ShowPkgStartFragment", body);
                self.open_pkgs.push(ctx.eff_row);
                V::Undef
            }
            "showPkgEnd" => {
                self.open_pkgs.pop();
                let body = json!({ "uid": num(&a(&args, 0)), "skeffcfgid": ctx.eff_row, "skillid": ctx.now_skill.map(|k| self.cards[k].uid.clone()).unwrap_or_default() });
                self.emit("ShowPkgEndFragment", body);
                V::Undef
            }
            "showHitFx" => {
                // net ty indexes SkillEffectPerform.netAttribTypeToLocalAttribEvent (6 entries): only 0-5 are valid
                for c in seq(&a(&args, 0)).iter().filter_map(|x| x.cell()) { self.emit_attr(0, Some(c), 0.0, 0.0, &[]); }
                V::Undef
            }
            "log" => {
                let v = a(&args, 0);
                let s = match &v { V::Sym(s) => s.clone(), o => self.v_json(o).to_string() };
                wgame!("battle {} script log: {}", self.battle_id, s);
                V::Undef
            }
            // --- sequences
            "emptySeq" => V::List(vec![]),
            "size" => V::Num(seq(&a(&args, 0)).len() as f64),
            "head" => seq(&a(&args, 0)).into_iter().next().unwrap_or(V::Undef),
            "last" => seq(&a(&args, 0)).pop().unwrap_or(V::Undef),
            "take" => { let n = num(&a(&args, 1)).max(0.0) as usize; V::List(seq(&a(&args, 0)).into_iter().take(n).collect()) }
            "takeRight" => {
                let l = seq(&a(&args, 0));
                let n = num(&a(&args, 1));
                if n > 0.0 { let n = (n as usize).min(l.len()); V::List(l[l.len() - n..].to_vec()) } else { V::List(vec![]) }
            }
            "dropRight" => { let l = seq(&a(&args, 0)); let keep = (l.len() as f64 - num(&a(&args, 1))).max(0.0) as usize; V::List(l.into_iter().take(keep).collect()) }
            "rightAppend" => { let mut l = seq(&a(&args, 0)); l.push(a(&args, 1)); V::List(l) }
            "link" | "union" => { let mut l = seq(&a(&args, 0)); l.extend(seq(&a(&args, 1))); V::List(l) }
            "diff" => {
                let rm = seq(&a(&args, 1));
                let mut used = vec![false; rm.len()];
                let mut out = vec![];
                for x in seq(&a(&args, 0)) {
                    let j = rm.iter().enumerate().position(|(k, y)| !used[k] && (strict_eq(y, &x) || (!is_obj_like(&x) && num(&x) == num(y))));
                    match j { Some(j) => used[j] = true, None => out.push(x) }
                }
                V::List(out)
            }
            "flatten" => V::List(seq(&a(&args, 0)).iter().flat_map(seq).collect()),
            "indexOf" => { let i = num(&a(&args, 1)); let l = seq(&a(&args, 0)); if i >= 0.0 && i.fract() == 0.0 { l.get(i as usize).cloned().unwrap_or(V::Undef) } else { V::Undef } }
            "indexWhere" => { let x = a(&args, 1); V::Num(seq(&a(&args, 0)).iter().position(|y| strict_eq(y, &x)).map(|i| i as f64).unwrap_or(-1.0)) }
            "shuffle" => {
                let mut l = seq(&a(&args, 0));
                for i in (1..l.len()).rev() { let j = (self.random() * (i as f64 + 1.0)).floor() as usize; l.swap(i, j); }
                V::List(l)
            }
            // --- math
            "toInt" => V::Num(num(&a(&args, 0)).trunc()),
            "toCeil" => V::Num((num(&a(&args, 0)) - 1e-9).ceil()),
            "max" => V::Num(num(&a(&args, 0)).max(num(&a(&args, 1)))),
            "rand" => { let (lo, hi) = (num(&a(&args, 0)), num(&a(&args, 1))); V::Num(lo + (self.random() * (hi - lo + 1.0)).floor()) }
            "if" => V::Undef,
            _ => { wwarn!("battle {}: unknown script function {}", self.battle_id, name); return Err(ScriptErr::msg(format!("unknown function {name}"))); }
        })
    }

    /// A script value as JSON (for the `log` builtin).
    fn v_json(&self, v: &V) -> Value {
        match v {
            V::Undef | V::Null => Value::Null,
            V::Bool(b) => json!(b),
            V::Num(n) => crate::jx::jn(*n),
            V::Str(s) | V::Sym(s) => json!(s),
            V::List(l) => Value::Array(l.iter().map(|x| self.v_json(x)).collect()),
            V::Obj(o) => json!(self.owner_id(*o)),
        }
    }
    pub fn on_deadly_pub(&mut self, c: usize) -> SResult<()> { self.on_deadly(c) }
}
