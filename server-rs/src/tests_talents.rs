//! Port of server/tools/test_talents.ts: what the passive and conditional Cosmic Talents do, one scenario each.
use crate::battle::new_card;
use crate::battle_engine::*;
use crate::cfg::{row, table};
use crate::jx::*;
use crate::script::Obj;
use crate::tests_common::*;
use std::panic::{catch_unwind, AssertUnwindSafe};

fn ent(k: &str, v: f64) -> Vec<StateEntry> { vec![StateEntry { key: k.into(), value: v, per_stack: false }] }
fn atk_of(h: i64) -> f64 { lv1(h).gf("attack") }
fn opt(x: Option<f64>) -> String { x.map(|v| v.to_string()).unwrap_or_else(|| "undefined".into()) }
fn join<T: ToString>(v: impl IntoIterator<Item = T>) -> String { v.into_iter().map(|x| x.to_string()).collect::<Vec<_>>().join(",") }

struct F { e: Engine, me: usize, foe: Vec<usize>, a: Vec<usize>, seq: i64, bad: Vec<String> }
fn fight(talent: i64, items: &[i64], no_turn: bool) -> F {
    let hero = talent / 1000;
    let a: Vec<i64> = [hero, 110001, 110002, 110003].iter().enumerate().map(|(i, h)| if i > 0 && *h == hero { 110011 } else { *h }).collect();
    let b: Vec<i64> = [110006, 110008, 110014, 110024].iter().map(|h| if *h == hero { 110012 } else { *h }).collect();
    let mut e = duel(&format!("t{talent}"), &a, &b, 7, true, EngineOpts::default());
    set_hp(&mut e, 200.0);
    let me = cell_of(&e, 0, 0);
    e.cells[me].talent = talent;
    if !items.is_empty() { e.teams_a[1].init_items = items.to_vec(); }
    e.start().unwrap();
    if !no_turn { e.start_turn(0).unwrap(); e.teams_a[0].mana_now = 10.0; }
    let (foe, a) = (e.teams_a[1].cells.clone(), e.teams_a[0].cells.clone());
    F { e, me, foe, a, seq: 0, bad: vec![] }
}
impl F {
    fn chk(&mut self, what: &str, got: impl ToString, want: impl ToString) {
        let (g, w) = (got.to_string(), want.to_string());
        if g != w { self.bad.push(format!("{what}: {g} (want {w})")); }
    }
    fn st(&self, o: Obj, id: i64) -> Option<usize> { self.e.states_of(o).into_iter().find(|s| self.e.states[*s].cfg_id == id) }
    fn stack(&self, o: Obj, id: i64) -> Option<f64> { self.st(o, id).map(|s| self.e.states[s].now_stack) }
    fn val(&self, o: Obj, id: i64) -> Option<f64> { self.st(o, id).and_then(|s| self.e.states[s].seq.first().map(|q| q.value)) }
    fn hp(&self, c: usize) -> f64 { self.e.cells[c].hp_now }
    fn give(&mut self, id: i64, owner: Option<usize>, t: usize) -> usize {
        self.seq += 1;
        let c = new_card(&mut self.e, &format!("skill_t{}", self.seq), id, t, owner);
        self.e.teams_a[t].cards_now.push(c);
        c
    }
    fn give_me(&mut self, id: i64) -> usize { let me = self.me; self.give(id, Some(me), 0) }
    fn play(&mut self, id: i64, target: usize, owner: usize) -> usize {
        let t = self.e.cells[owner].team;
        let ex = row("Cfg_SkillDefine_Json", id).gi("skill_type") == 3;
        if self.e.teams_a[t].cards_now.len() > 7 { self.e.teams_a[t].cards_now.truncate(4); }
        let c = if ex {
            self.seq += 1;
            let c = new_card(&mut self.e, &format!("skill_t{}", self.seq), id, t, Some(owner));
            self.e.teams_a[t].bigskills = vec![c];
            self.e.cells[owner].anger = 100.0;
            c
        } else { self.give(id, Some(owner), t) };
        self.e.teams_a[t].mana_now = 10.0;
        let (uid, cid) = (self.e.cards[c].uid.clone(), self.e.cells[target].cellid.clone());
        let r = self.e.use_card(t, &uid, &cid).unwrap();
        if r != 0 { eprintln!("     (card {id} refused: {r})"); }
        if self.e.pending_choice.is_some() { let u = self.e.cards[self.e.teams_a[t].select_lib1[0]].uid.clone(); self.e.choose(t, &[u]); }
        c
    }
    fn p(&mut self, id: i64) -> usize { let (t, o) = (self.foe[0], self.me); self.play(id, t, o) }
    fn pt(&mut self, id: i64, target: usize) -> usize { let o = self.me; self.play(id, target, o) }
    fn full(&mut self) { self.e.end_turn(0).unwrap(); self.e.end_turn(1).unwrap(); }
    fn end_a(&mut self) { self.e.end_turn(0).unwrap(); }
    fn has(&self, id: i64) -> usize { self.e.teams_a[0].cards_now.iter().filter(|c| self.e.cards[**c].skill_id == id).count() }
    fn hand_find(&self, id: i64) -> Option<usize> { self.e.teams_a[0].cards_now.iter().copied().find(|c| self.e.cards[*c].skill_id == id) }
    fn foe_hp(&self) -> f64 { self.foe.iter().map(|c| self.hp(*c)).sum() }
    fn mp(&self, c: usize) -> f64 { self.e.card_mp(c) }
    fn use_hand(&mut self, c: usize, target: &str) -> i64 { self.e.teams_a[0].mana_now = 10.0; let u = self.e.cards[c].uid.clone(); self.e.use_card(0, &u, target).unwrap() }
}
fn rec(c: i64) -> impl Fn(&mut F) { move |_f| { let _ = c; } }

type Sc = (&'static str, fn(&mut F));
fn scenarios() -> Vec<(&'static str, i64, Vec<i64>, fn(&mut F))> {
    let _ = rec;
    vec![
    ("110001001 Squire Max HP +30", 110001001, vec![], |f| { let me = f.me; f.chk("max HP", f.e.hp_max(me), 230); f.chk("HP", f.hp(me), 230); }),
    ("110002002 Priest Cleansing Touch Pierce", 110002002, vec![], |f| {
        let (f0, f1) = (f.foe[0], f.foe[1]);
        f.e.add_state(Obj::Cell(f0), 22, 1.0, vec![]).unwrap(); f.e.add_state(Obj::Cell(f1), 22, 1.0, vec![]).unwrap(); f.p(100241);
        let n = [f.st(Obj::Cell(f0), 22), f.st(Obj::Cell(f1), 22)].iter().filter(|x| x.is_some()).count(); f.chk("enemy buffs left", n, 0);
        let (a1, a2) = (f.a[1], f.a[2]);
        f.e.add_state(Obj::Cell(a1), 12, 1.0, vec![]).unwrap(); f.e.add_state(Obj::Cell(a2), 12, 1.0, vec![]).unwrap(); f.pt(100241, a1);
        let n = [f.st(Obj::Cell(a1), 12), f.st(Obj::Cell(a2), 12)].iter().filter(|x| x.is_some()).count(); f.chk("ally debuffs left", n, 0); }),
    ("110003001 Markswoman Frostfire: 4 + Burn 4 at once", 110003001, vec![], |f| { f.p(100331); let f0 = f.foe[0]; f.chk("HP lost", 200.0 - f.hp(f0), 8); f.chk("Burn left", opt(f.val(Obj::Cell(f0), 15)), 4); }),
    ("110004001 Apprentice Blank Scroll", 110004001, vec![], |f| {
        let all: Vec<i64> = f.e.teams_a[0].cards_lib.iter().chain(f.e.teams_a[0].cards_now.iter()).map(|c| f.e.cards[*c].skill_id).collect();
        f.chk("no elemental scrolls", all.iter().filter(|s| [100430, 100440, 100450].contains(s)).count(), 0);
        f.chk("Blank Scrolls (3 + 1)", all.iter().filter(|s| **s == 100460).count(), 4); }),
    ("110004003 Apprentice Skill -> Shield", 110004003, vec![], |f| { f.p(100430); let a0 = f.a[0]; f.chk("front Shield", opt(f.val(Obj::Cell(a0), 19)), 10); }),
    ("110005001 Forestwarden heal + Shield to heal", 110005001, vec![], |f| {
        let me = f.me; f.e.cells[me].hp_now = 100.0; f.e.add_state(Obj::Cell(me), 19, 1.0, ent("LE18", 30.0)).unwrap(); f.full();
        f.chk("HP", f.hp(me), 133); f.chk("Shield", opt(f.stack(Obj::Cell(me), 19)), "undefined"); }),
    ("110005002 Forestwarden Wild Vine hold", 110005002, vec![], |f| { f.e.teams_a[0].cards_now.clear(); f.give_me(100551); f.end_a(); f.chk("vines", f.has(100551), 2); }),
    ("110006001 Samurai 10 Charge next turn", 110006001, vec![], |f| { f.p(100641); f.full(); let me = f.me; f.chk("Charge", opt(f.stack(Obj::Cell(me), 56)), 10); }),
    ("110007002 Adventurer Tactical Research at start", 110007002, vec![], |f| { f.chk("in hand", f.has(100731) >= 1, true); }),
    ("110007003 Adventurer super chant", 110007003, vec![], |f| { f.e.teams_a[0].cards_now.clear(); let c = f.give_me(100751); f.end_a(); f.chk("cost", f.mp(c), 0); }),
    ("110008003 Berserker gear -2", 110008003, vec![], |f| {
        f.e.teams_a[0].cards_now.clear(); let c = f.give_me(109901); let a1 = f.a[1]; let c2 = f.give(109901, Some(a1), 0);
        let mp = f.e.card_cfg(c).gf("mp"); f.chk("cost (own / ally gear)", format!("{}/{}", f.mp(c), f.mp(c2)), format!("{}/{}", (mp - 2.0).max(0.0), mp)); }),
    ("110009003 Winter Guard hammer upgrade", 110009003, vec![], |f| {
        f.e.teams_a[0].cards_now.clear(); f.give_me(100959); f.end_a(); f.chk("Glacial", f.has(100960), 1); f.e.end_turn(1).unwrap(); f.end_a(); f.chk("Wrath", f.has(100970), 1); }),
    ("110010001 Druid second heal", 110010001, vec![], |f| {
        for c in f.a.clone() { f.e.cells[c].hp_now = 100.0; } f.p(101051); f.full(); let me = f.me; let a = f.hp(me); f.full(); let b = f.hp(me); f.full();
        f.chk("HP turn by turn", join([a, b, f.hp(me)]), "112,124,124"); }),
    ("110010002 Druid fruit triggers delayed heals", 110010002, vec![], |f| {
        for c in f.a.clone() { f.e.cells[c].hp_now = 100.0; } f.p(101050); f.p(101041); f.chk("HP", join(f.a.iter().map(|c| f.hp(*c))), "118,118,118,118"); }),
    ("110011001 Craftswoman vulnerable first", 110011001, vec![], |f| { f.p(101131); let f0 = f.foe[0]; f.chk("HP lost", 200.0 - f.hp(f0), 15); }),
    ("110011003 Craftswoman hold", 110011003, vec![], |f| { f.e.teams_a[0].cards_now.clear(); f.give_me(101151); let k = f.e.teams_a[0].cards_lib.len(); f.end_a(); f.chk("library +", f.e.teams_a[0].cards_lib.len() - k, 1); }),
    ("110012001 Shaman overflow", 110012001, vec![], |f| { let f0 = f.foe[0]; f.e.cells[f0].hp_now = 20.0; f.p(101221); f.chk("HP", join(f.foe.iter().take(3).map(|c| f.hp(*c))), "0,170,200"); }),
    ("110013002 Guardian use back", 110013002, vec![], |f| {
        f.e.teams_a[0].cards_now.clear(); let a1 = f.a[1]; let me = f.me; f.play(101341, a1, me);
        let c = f.hand_find(101341).unwrap();
        let used = |f: &F, x: usize| f.stack(Obj::Card(x), 44).unwrap_or(0.0);
        let a = used(f, c); f.end_a(); let c2 = f.hand_find(101341).unwrap();
        f.chk("used before/after hold", format!("{}/{}", a, used(f, c2)), "1/0");
        f.e.end_turn(1).unwrap(); let mut uses = 0;
        for _ in 0..9 {
            let x = f.e.teams_a[0].cards_now.iter().copied().find(|y| f.e.cards[*y].skill_id == 101341 && f.e.cards[*y].owner_cell == Some(me) && (*y == c2 || used(f, *y) > 0.0));
            let Some(x) = x else { break };
            let cid = f.e.cells[a1].cellid.clone();
            if f.use_hand(x, &cid) != 0 { break; }
            uses += 1;
        }
        let want = f.e.card_cfg(c).gf("B"); f.chk("uses after", uses, want); }),
    ("110015003 Gunner mark", 110015003, vec![], |f| {
        let f2 = f.foe[2]; f.pt(101552, f2); let h: Vec<f64> = f.foe.iter().map(|c| f.hp(*c)).collect(); f.p(101530); f.p(101540);
        f.chk("only the marked one hit", join(f.foe.iter().enumerate().map(|(i, c)| if f.hp(*c) < h[i] { 1 } else { 0 })), "0,0,1,0"); }),
    ("110017003 Firemage burn counter", 110017003, vec![], |f| {
        f.end_a(); let me = f.me; f.chk("Burn counter", opt(f.val(Obj::Cell(me), 59)), 2);
        let f0 = f.foe[0]; f.play(100610, me, f0); f.chk("attacker Burn", f.st(Obj::Cell(f0), 15).is_some(), true); }),
    ("110018001 Magic Breaker skills -1, burn 2", 110018001, vec![], |f| {
        f.e.teams_a[0].cards_now.clear(); let c = f.give_me(101840); let me = f.me; let mp = f.e.card_cfg(c).gf("mp");
        f.chk("cost", f.mp(c), mp - 1.0); f.chk("HP after turn start", f.hp(me), 198); f.chk("Burn", opt(f.val(Obj::Cell(me), 15)), 2); }),
    ("110018003 Magic Breaker -30 HP, +50% attack", 110018003, vec![], |f| {
        let me = f.me; f.chk("max", f.e.hp_max(me), 170); f.chk("HP", f.hp(me), 170); f.p(101810); let f0 = f.foe[0]; f.chk("attack", 200.0 - f.hp(f0), 15); }),
    ("110019001 Thunder Fist -30", 110019001, vec![], |f| { let me = f.me; f.chk("max", f.e.hp_max(me), 170); }),
    ("110019002 Thunder Fist charge from attacks", 110019002, vec![], |f| {
        let (f0, me) = (f.foe[0], f.me); f.p(101910); let a = 200.0 - f.hp(f0); f.p(101910); let b = 200.0 - f.hp(f0) - a;
        f.chk("damage", join([a, b]), "10,10"); f.chk("Charge", opt(f.stack(Obj::Cell(me), 56)), 2); }),
    ("110019002 Thunder Fist charge from an ally", 110019002, vec![], |f| {
        let (f0, me) = (f.foe[0], f.me); f.e.add_state(Obj::Cell(me), 56, 2.0, vec![]).unwrap(); f.p(101910);
        f.chk("damage", 200.0 - f.hp(f0), 10); f.chk("Charge", opt(f.stack(Obj::Cell(me), 56)), 3); }),
    ("110019003 Thunder Fist shield", 110019003, vec![], |f| { let me = f.me; f.e.add_state(Obj::Cell(me), 56, 2.0, vec![]).unwrap(); f.end_a(); f.chk("Shield 4 + 2x4", opt(f.val(Obj::Cell(me), 19)), 12); }),
    ("110020001 Stormbringer resolves lightning", 110020001, vec![], |f| {
        let f0 = f.foe[0]; f.p(102050);
        let v = f.e.cells[f0].states.iter().map(|s| &f.e.states[*s]).find(|s| s.seq.iter().any(|q| q.key == "LEX")).map(|s| s.seq[0].value).unwrap_or(0.0);
        let h = f.hp(f0); f.p(102011); f.chk("attack + lightning", h - f.hp(f0), 10.0 + v); }),
    ("110020001 Stormbringer resolves EX lightning", 110020001, vec![], |f| { f.p(102020); f.p(102011); f.p(102040); }),
    ("110020003 Stormbringer 0-cost Overload", 110020003, vec![], |f| {
        f.e.teams_a[0].cards_now.clear(); f.p(102031); let st = f.give_me(102040); let c0 = f.mp(st); f.full();
        let x = f.hand_find(102061).unwrap(); let h = f.foe_hp(); f.use_hand(x, "");
        f.chk("damage 3 x 8", h - f.foe_hp(), 24); f.chk("Storm cost", c0 - f.mp(st), 1); }),
    ("110021002 Chef hand limit, uses", 110021002, vec![], |f| {
        f.chk("limit", f.e.hand_limit(0), 11); f.e.teams_a[0].cards_now.clear(); let a1 = f.a[1]; let me = f.me; f.play(102150, a1, me); f.p(102141);
        let c = f.hand_find(102150).unwrap(); f.chk("used", f.stack(Obj::Card(c), 44).unwrap_or(0.0), 0); }),
    ("110022003 Gladiator max HP", 110022003, vec![], |f| { let me = f.me; f.p(102210); f.chk("attack", f.e.hp_max(me), 210); f.p(102250); f.chk("Chain Dance counts", f.e.hp_max(me), 220); }),
    ("110023003 Detective EX swap", 110023003, vec![], |f| {
        let me = f.me; let k = new_card(&mut f.e, "skill_ex", 102320, 0, Some(me)); f.e.teams_a[0].bigskills = vec![k]; f.p(102331);
        let now = join(f.e.teams_a[0].bigskills.iter().map(|c| f.e.cards[*c].skill_id)); f.chk("EX", now != "102320", true); }),
    ("110024001 Nurse revive cards", 110024001, vec![], |f| {
        let (a2, a3) = (f.a[2], f.a[3]); f.e.cells[a2].hp_now = 0.0; f.e.cells[a3].hp_now = 0.0; f.e.teams_a[0].cards_now.clear(); f.p(102421);
        f.chk("cards", f.e.teams_a[0].cards_now.len(), 2);
        let mut o: Vec<String> = f.e.teams_a[0].cards_now.iter().map(|c| f.e.cards[*c].owner_cell.map(|x| f.e.cells[x].cellid.clone()).unwrap_or_default()).collect(); o.sort();
        f.chk("owners", o.join(","), "A_3,A_4"); }),
    ("110025001 Blackmage fatigue counter", 110025001, vec![], |f| {
        let (a1, f0) = (f.a[1], f.foe[0]); f.pt(102541, a1); f.end_a(); f.e.add_state(Obj::Cell(a1), 2, 1.0, vec![]).unwrap(); f.play(100610, a1, f0);
        f.chk("attacker Fatigue", f.stack(Obj::Cell(f0), 28).unwrap_or(0.0) >= 1.0, true); }),
    ("110026001 Sword Dancer blocks", 110026001, vec![], |f| {
        let (me, f0) = (f.me, f.foe[0]); f.chk("start", opt(f.stack(Obj::Cell(me), 8)), 1); f.end_a(); f.e.cells[me].hp_now = 200.0;
        for _ in 0..5 { f.play(100610, me, f0); } f.chk("after 5 hits", opt(f.stack(Obj::Cell(me), 8)), 1); }),
    ("110027002 Arcane Source Shield per Mana", 110027002, vec![], |f| { f.p(102721); let me = f.me; f.chk("10 mana", opt(f.val(Obj::Cell(me), 19)), 10.0 * atk_of(110027)); }),
    ("110040001 Rune Whisper next rune only", 110040001, vec![], |f| {
        f.e.teams_a[0].cards_now.clear(); let a = f.give_me(104030); let b = f.give_me(104040); f.p(104021);
        f.chk("cost", join([a, b].iter().map(|c| f.mp(*c))), "0,0"); let cid = f.e.cells[f.foe[0]].cellid.clone(); f.use_hand(a, &cid);
        let mp = f.e.card_cfg(b).gf("mp"); f.chk("the other", f.mp(b), mp); }),
    ("110028001 Alchemist", 110028001, vec![], |f| { let me = f.me; f.chk("Fatigue", opt(f.stack(Obj::Cell(me), 28)), 3); f.chk("Extraction", f.has(102830) >= 1, true); }),
    ("110030002 Executioner rush", 110030002, vec![], |f| {
        let me = f.me; let keep: Vec<usize> = f.e.teams_a[0].cards_now.iter().copied().filter(|c| f.e.cards[*c].owner_cell != Some(me)).collect(); f.e.teams_a[0].cards_now = keep;
        let r1 = new_card(&mut f.e, "skill_r1", 103011, 0, Some(me)); let r2 = new_card(&mut f.e, "skill_r2", 103011, 0, Some(me));
        f.e.teams_a[0].cards_lib.insert(0, r2); f.e.teams_a[0].cards_lib.insert(0, r1); f.full();
        let cs: Vec<usize> = f.e.teams_a[0].cards_now.iter().copied().filter(|c| f.e.cards[*c].skill_id == 103011).collect();
        let f0 = f.foe[0]; let cid = f.e.cells[f0].cellid.clone();
        let mut hit = |f: &mut F, c: usize| { let h = f.hp(f0); f.use_hand(c, &cid); h - f.hp(f0) };
        let (h1, h2) = (hit(f, cs[0]), hit(f, cs[1])); f.chk("first, second", join([h1, h2]), "24,12"); }),
    ("110031002 Pirate items", 110031002, vec![109957, 109944], |f| {
        let k = f.e.teams_a[0].cards_lib.len(); f.p(103131); f.chk("library +", f.e.teams_a[0].cards_lib.len() - k, 2);
        f.chk("them", f.e.teams_a[0].cards_lib.iter().filter(|c| [109957, 109944].contains(&f.e.cards[**c].skill_id)).count(), 2); }),
    ("110032001 Sniper lockdown hurts", 110032001, vec![], |f| { let f0 = f.foe[0]; let me = f.me; f.p(103241); f.end_a(); let h = f.hp(f0); f.play(100610, me, f0); f.chk("damage per card", h - f.hp(f0), 9); }),
    ("110032002 Sniper tracking bonus on EX", 110032002, vec![], |f| { f.p(103231); f.p(103231); let h = f.foe_hp(); f.p(103220); f.chk("EX 36 + 2x4", h - f.foe_hp(), 44); }),
    ("110033002 Iron Lion 100 energy", 110033002, vec![], |f| {
        let (me, f0) = (f.me, f.foe[0]); f.e.cells[me].anger = 100.0; f.e.add_state(Obj::Cell(f0), 13, 1.0, vec![]).unwrap(); f.p(103341); f.chk("60 after dispel", 200.0 - f.hp(f0), 60); }),
    ("110033003 Iron Lion hold", 110033003, vec![], |f| {
        f.e.teams_a[0].cards_now.clear(); f.give_me(103331); for c in f.a.clone() { f.e.cells[c].anger = 0.0; } f.end_a();
        f.chk("energy (10 + max mana for the others)", join(f.a.iter().map(|c| f.e.cells[*c].anger)), "10,13,13,13"); }),
    ("110034003 Navigator", 110034003, vec![], |f| {
        let (me, f0) = (f.me, f.foe[0]); let a = atk_of(110034); f.end_a(); f.chk("atk", f.e.atk_now(me), a + 2.0);
        f.e.end_turn(1).unwrap(); f.end_a(); f.chk("atk", f.e.atk_now(me), a + 4.0); f.play(100610, me, f0); f.chk("after a hit", f.e.atk_now(me), a + 2.0); }),
    ("110035001 Tavern Keeper draw 3", 110035001, vec![], |f| { f.p(103521); f.e.teams_a[0].cards_now.clear(); f.full(); f.chk("cards", f.e.teams_a[0].cards_now.len(), 8); }),
    ("110035003 Tavern Keeper pierce at 100", 110035003, vec![], |f| { let me = f.me; f.e.cells[me].anger = 100.0; f.p(103531); f.chk("HP", join(f.foe.iter().map(|c| f.hp(*c))), "180,180,200,200"); }),
    ("110037001 Whitemage at 0", 110037001, vec![], |f| {
        f.e.teams_a[0].cards_now.clear(); let c = f.give_me(103751); f.e.add_state(Obj::Card(c), 23, 2.0, vec![]).unwrap(); f.use_hand(c, "");
        f.chk("ally atk +", join(f.a.iter().map(|x| f.e.atk_now(*x) - atk_of(f.e.cells[*x].hero_id))), "0,1,1,1"); }),
    ("110038002 Warlord own Taunt enemy dies", 110038002, vec![], |f| {
        let f0 = f.foe[0]; f.e.with_ctx(ctx(1, Some(f0), None, None), |e| { e.add_state(Obj::Cell(f0), 2, 1.0, vec![]).unwrap(); });
        f.e.cells[f0].hp_now = 5.0; f.e.teams_a[0].cards_now.clear(); f.p(103810); f.chk("Pinpoint", f.has(103841), 1); }),
    ("110038002 Warlord pinpointed enemy dies", 110038002, vec![], |f| {
        let f0 = f.foe[0]; f.e.teams_a[0].cards_now.clear(); f.p(103841); f.e.cells[f0].hp_now = 5.0; f.p(103810); f.chk("Pinpoint", f.has(103841), 1); }),
    ("110039001 Astral EX detonates meteor", 110039001, vec![], |f| { let f0 = f.foe[0]; f.p(103941); f.p(103921); f.chk("meteor gone", opt(f.stack(Obj::Cell(f0), 103941)), "undefined"); }),
    ("110039002 Astral block", 110039002, vec![], |f| {
        let me = f.me; f.e.teams_a[0].mana_now = 1.0; f.end_a(); f.chk("Block", opt(f.stack(Obj::Cell(me), 8)), 1);
        f.e.end_turn(1).unwrap(); f.e.teams_a[0].mana_now = 0.0; f.end_a(); f.chk("Block (no mana)", opt(f.stack(Obj::Cell(me), 8)), 1); }),
    ("110039003 Astral radiation", 110039003, vec![], |f| {
        f.e.teams_a[0].cards_now.clear(); let c = f.give_me(103931); f.full(); f.full(); f.e.teams_a[0].mana_now = 5.0; let cost = f.mp(c);
        let cid = f.e.cells[f.foe[0]].cellid.clone(); let u = f.e.cards[c].uid.clone(); f.e.use_card(0, &u, &cid).unwrap(); f.chk("mana", f.e.teams_a[0].mana_now, 5.0 - cost + 2.0); }),
    ("110040002 Rune", 110040002, vec![], |f| { let me = f.me; let a = atk_of(110040); f.p(104040); f.chk("atk", f.e.atk_now(me), a + 3.0); f.end_a(); f.chk("later", f.e.atk_now(me), a + 1.0); }),
    ("110041001 Soul Reaper spreads", 110041001, vec![], |f| {
        let (f0, f2) = (f.foe[0], f.foe[2]); f.pt(104151, f0); f.e.cells[f2].hp_now = 250.0; f.full(); f.chk("damage", 200.0 - f.hp(f0), 20);
        let on: Vec<String> = (0..f.e.cells.len()).filter(|c| f.st(Obj::Cell(*c), 104152).is_some()).map(|c| f.e.cells[c].cellid.clone()).collect(); f.chk("on whom", on.join(","), "B_3"); }),
    ("110041001 Soul Reaper spreads on death", 110041001, vec![], |f| {
        let (f0, f2) = (f.foe[0], f.foe[2]); f.pt(104151, f0); f.e.cells[f0].hp_now = 3.0; f.e.cells[f2].hp_now = 250.0; f.p(104110);
        let on: Vec<String> = (0..f.e.cells.len()).filter(|c| f.st(Obj::Cell(*c), 104152).is_some()).map(|c| f.e.cells[c].cellid.clone()).collect(); f.chk("on whom", on.join(","), "B_3"); }),
    ("110041003 Soul Reaper card of the dead", 110041003, vec![], |f| { for c in f.foe.clone() { f.e.cells[c].hp_now = 30.0; } f.e.teams_a[0].cards_now.clear(); f.p(104121); f.chk("card", f.e.teams_a[0].cards_now.len(), 1); }),
    ("110042001 Dawnsaber keeps half", 110042001, vec![], |f| {
        let me = f.me; f.e.add_state(Obj::Cell(me), 19, 1.0, ent("LE18", 30.0)).unwrap(); f.full(); f.chk("Shield", opt(f.val(Obj::Cell(me), 19)), 15); f.full(); f.chk("Shield", opt(f.val(Obj::Cell(me), 19)), 8); }),
    ("110043002 Illusionist attack cards", 110043002, vec![], |f| { let a1 = f.a[1]; f.pt(104331, a1); f.e.teams_a[0].cards_now.clear(); f.full(); f.chk("Squire attacks", f.has(100110) >= 3, true); }),
    ("110043003 Illusionist seal", 110043003, vec![], |f| {
        let f0 = f.foe[0]; f.p(104341); f.end_a(); f.play(100620, f0, f0); f.chk("HP lost", 200.0 - f.hp(f0), (4.5 * atk_of(110043)).ceil()); }),
    ("110044001 Archbishop permanent", 110044001, vec![], |f| {
        let (a1, f0) = (f.a[1], f.foe[0]); f.e.cells[a1].hp_now = 100.0; f.p(104431); f.full(); f.full();
        let there = if f.st(Obj::Cell(f0), 104431).is_some() || f.e.cells[f0].states.iter().any(|s| f.e.states[*s].seq.iter().any(|q| q.value == 4.0)) { 1 } else { 0 };
        f.chk("there", there, 1); f.p(104410); f.chk("heal 4", f.hp(a1), 104); }),
    ("110045001 Blood Witch permanent curse", 110045001, vec![], |f| { let f0 = f.foe[0]; f.p(104531); f.full(); f.full(); f.full(); f.chk("Curse", f.st(Obj::Cell(f0), 104651).is_some(), true); }),
    ("110046001 Revenger counter 33%", 110046001, vec![], |f| { let me = f.me; f.e.add_state(Obj::Cell(me), 52, 1.0, ent("LEX", 30.0)).unwrap(); f.full(); f.chk("Counter", opt(f.val(Obj::Cell(me), 52)), 10); }),
    ("110047002 Succubus steals 3", 110047002, vec![], |f| {
        let (me, f0) = (f.me, f.foe[0]); f.end_a(); f.e.cells[me].anger = 0.0; f.e.cells[f0].anger = 50.0; f.play(100630, me, f0); f.chk("foe energy", f.e.cells[f0].anger, 47); }),
    ("110048002 Fallen Wings Tyrfing reset", 110048002, vec![], |f| {
        let f0 = f.foe[0]; f.e.teams_a[0].cards_now.clear(); f.p(104840); let c = f.hand_find(104840).unwrap(); let a = f.stack(Obj::Card(c), 44); f.p(104811);
        f.chk("used", format!("{}/{}", opt(a), f.stack(Obj::Card(c), 44).unwrap_or(0.0)), "1/0");
        let mut uses = 0; let cid = f.e.cells[f0].cellid.clone();
        for _ in 0..9 { let Some(x) = f.hand_find(104840) else { break }; if f.use_hand(x, &cid) != 0 { break; } uses += 1; } f.chk("uses", uses, 3); }),
    ("110048003 Fallen Wings harvest", 110048003, vec![], |f| { let me = f.me; f.e.cells[me].hp_now = 50.0; f.p(104840); f.p(104840); f.p(104831); }),
    ("110049001 Dark Moon 3 Charge", 110049001, vec![], |f| { f.p(104941); let me = f.me; f.chk("Charge", opt(f.stack(Obj::Cell(me), 56)), 3); }),
    ("110049002 Dark Moon reflection -2", 110049002, vec![], |f| {
        let f0 = f.foe[0]; f.e.teams_a[0].cards_now.clear(); f.give_me(104951); f.end_a(); f.e.teams_a[1].cards_now.clear(); f.play(100640, f0, f0);
        let l = |f: &F| join(f.e.teams_a[0].cards_now.iter().map(|c| format!("{}:{}", f.e.cards[*c].skill_id, f.mp(*c))));
        f.chk("100640 cost", l(f), "100640:2"); f.play(100650, f0, f0); f.play(100640, f0, f0); f.chk("again", l(f), "100640:2"); }),
    ("110049003 Dark Moon charge = attack", 110049003, vec![], |f| { let me = f.me; let a = atk_of(110049); f.p(104940); f.chk("atk", f.e.atk_now(me), a + 3.0); }),
    ]
}

#[test]
fn cosmic_talents() {
    let mut bad: Vec<String> = vec![];
    for (name, talent, items, run) in scenarios() {
        let r = catch_unwind(AssertUnwindSafe(|| { let mut f = fight(talent, &items, false); run(&mut f); f.bad }));
        match r { Ok(b) => bad.extend(b.into_iter().map(|m| format!("{name}: {m}"))), Err(e) => bad.push(format!("{name}: PANIC {:?}", e.downcast_ref::<String>().cloned().or(e.downcast_ref::<&str>().map(|s| s.to_string())))) }
    }
    let _ = table("Cfg_Hero_Json");
    assert!(bad.is_empty(), "{} talent scenario checks failed:\n{}", bad.len(), bad.join("\n"));
}
