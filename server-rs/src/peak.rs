//! Draft mode: matchmaking, the alternating pick phase, the deck stage and the battle with the drafted decks.
//! Protocol (decoded from the 2.1 client: PeakController, PeakModel, UIPeakMainLayer, UIPeakStage1View/3View, Buy2DialogLayer):
//!   1451 buy a run; 1443 {1, battleType 6/7} match; push 1470 opens the pick screen; push 1473 whose pick it is; 1471 look / pick;
//!   1475 skin; push 1480 deck screen; 1481 ready; 1482 talent (Random Pool); both ready -> the normal battle with the drafted decks;
//!   1452 collect the run's reward; 1453 today's pool.
//! PeakStage.left is always the receiving player. Pool: 12 heroes, 9 gear, 5 items; each side drafts 4 heroes of different colours,
//! 4 gear and 2 items, picking alternately (20 picks).
use crate::arena::{PEAK, RANKED};
use crate::awards::{grant, ig, is_released, ItemGrant};
use crate::battle::*;
use crate::cfg::{global_ints, global_str, row, rows, rows_shared};
use crate::economy::function_switches;
use crate::game::*;
use crate::jx::*;
use crate::names::shown_name;
use crate::peak_state::*;
use crate::players::{add_item, load_player, save_player, ITEM_GOLD};
use crate::util::*;
use crate::{wgame};
use chrono::Datelike;
use crate::script::n0;
use serde_json::{json, Value};
use std::cell::RefCell;
use std::collections::{HashMap, HashSet};
use std::rc::Rc;

const ITEM_CRYSTAL: i64 = 120601;
const ITEM_TICKET: i64 = 120606; // Draft Ticket (ItemModel.GetMyArenaTick)
const ITEM_PLUME: i64 = 120607; // Fantasy Plume
const ITEM_OBSIDIAN_FRAME: i64 = 120638; // Random Obsidian Card Frame

const HEROES: usize = 12;
const EQUIPS: usize = 9; // 9 gear and 5 items, as in the original
const ITEMS: usize = 5;
#[derive(Clone, Copy, PartialEq, Eq)]
enum Kind { Hero, Equip, Item }
fn need(k: Kind) -> usize { match k { Kind::Hero => 4, Kind::Equip => 4, Kind::Item => 2 } }

fn n0i(s: &str) -> i64 { n0(s) as i64 }
fn card_lv() -> i64 { let g = n0i(&global_str("duelModeConstLv")); if g != 0 { g } else { 10 } }
fn pick_secs() -> i64 { let g = n0i(&global_str("duelModeOneTageTime")); if g != 0 { g } else { 15 } }
fn deck_secs() -> i64 { global_ints("duelModeTowTageTime").into_iter().max().unwrap_or(30).max(30) }
fn fast() -> bool { std::env::var("MT_FAST").is_ok() }

// ------------------------------------------------------------------------------------------------ rewards
/// Run rewards by wins (Cfg_PeakAward winCount 0-5): a free run gives gold, a bought run Fantasy Plumes times the chosen multiple;
/// 5 wins add a Random Obsidian Card Frame.
const FREE_GOLD: [i64; 6] = [15, 25, 35, 50, 70, 100];
const PAID_PLUMES: [i64; 6] = [50, 100, 150, 250, 350, 500];
fn run_reward(kind: &str, multiple: i64, w: i64) -> Vec<ItemGrant> {
    let i = w.clamp(0, 5) as usize;
    let mut out = if kind == "free" { vec![ig(ITEM_GOLD, FREE_GOLD[i])] } else { vec![ig(ITEM_PLUME, PAID_PLUMES[i] * multiple)] };
    if w >= 5 { out.push(ig(ITEM_OBSIDIAN_FRAME, 1)); }
    out
}

// ------------------------------------------------------------------------------------------------ pool
/// Seeded RNG (mulberry32): today's pool is the same for everyone all day.
fn rng(seed: u32) -> impl FnMut() -> f64 {
    let mut a = seed;
    move || {
        a = a.wrapping_add(0x6d2b79f5);
        let mut t = a;
        t = (t ^ (t >> 15)).wrapping_mul(t | 1);
        t ^= t.wrapping_add((t ^ (t >> 7)).wrapping_mul(t | 61));
        ((t ^ (t >> 14)) as f64) / 4294967296.0
    }
}
fn hash(s: &str) -> u32 { s.encode_utf16().fold(7u32, |h, c| h.wrapping_mul(31).wrapping_add(c as u32)) }

fn hero_color(id: i64) -> i64 { n0v_(row("Cfg_Hero_Json", id).g("heroType")) as i64 }
fn n0v_(v: &Value) -> f64 { num(v) }
fn kind_of(id: i64) -> Kind {
    if !row("Cfg_Hero_Json", id).is_null() { Kind::Hero } else if !row("Cfg_Equip_Json", id).is_null() { Kind::Equip } else { Kind::Item }
}
/// The Cfg_Item card of a hero (itemType 3) or gear (itemType 5): para1 = the hero / equip id.
fn card_item(item_type: i64, id: i64) -> i64 {
    thread_local! { static IDX: RefCell<Option<HashMap<(i64, i64), i64>>> = RefCell::new(None); }
    IDX.with(|c| {
        let mut c = c.borrow_mut();
        if c.is_none() {
            let mut m: HashMap<(i64, i64), i64> = HashMap::new();
            for i in rows_shared("Cfg_Item_Json") { m.entry((i.gi("itemType"), i.gi("para1"))).or_insert(i.gi("itemId")); } // first row wins, as find() did
            *c = Some(m);
        }
        c.as_ref().unwrap().get(&(item_type, id)).copied().unwrap_or(0)
    })
}
/// Cards that can be drafted: Cfg_Hero / Cfg_Equip / Cfg_Item (battle items, itemType 6) rows with peakRandom > 0, released only.
fn candidates() -> (Vec<i64>, Vec<i64>, Vec<i64>) {
    let heroes: Vec<i64> = rows_shared("Cfg_Hero_Json").into_iter().filter(|h| h.gf("peakRandom") > 0.0 && h.gi("active") == 1 && h.gi("selectable") == 1).map(|h| h.gi("hero_id"))
        .filter(|id| { let it = card_item(3, *id); it == 0 || is_released(it) }).collect();
    let equips: Vec<i64> = rows_shared("Cfg_Equip_Json").into_iter().filter(|e| e.gf("peakRandom") > 0.0 && e.gi("isActive") == 1).map(|e| e.gi("id"))
        .filter(|id| { let it = card_item(5, *id); it == 0 || is_released(it) }).collect();
    let items: Vec<i64> = rows_shared("Cfg_Item_Json").into_iter().filter(|i| i.gi("itemType") == 6 && i.gf("peakRandom") > 0.0 && is_released(i.gi("itemId"))).map(|i| i.gi("itemId")).collect();
    (heroes, equips, items)
}
fn sample(list: &[i64], n: usize, rand: &mut dyn FnMut() -> f64) -> Vec<i64> {
    let mut a = list.to_vec();
    for i in (1..a.len()).rev() { let j = (rand() * (i as f64 + 1.0)).floor() as usize; a.swap(i, j); }
    a.truncate(n);
    a
}
/// A pool: 12 heroes with at least two of every colour, 9 gear and 5 battle items, in client order (heroes, gear, items).
pub fn make_pool(rand: &mut dyn FnMut() -> f64) -> Vec<i64> {
    let (ch, ce, ci) = candidates();
    let mut by_color: Vec<(i64, Vec<i64>)> = vec![];
    for h in &ch {
        let c = hero_color(*h);
        match by_color.iter_mut().find(|x| x.0 == c) { Some(x) => x.1.push(*h), None => by_color.push((c, vec![*h])) }
    }
    let mut heroes: Vec<i64> = vec![];
    for (_, list) in &by_color { heroes.extend(sample(list, 2, rand)); }
    let rest: Vec<i64> = ch.iter().copied().filter(|h| !heroes.contains(h)).collect();
    let more = HEROES.saturating_sub(heroes.len());
    heroes.extend(sample(&rest, more, rand));
    heroes.truncate(HEROES);
    let mut out = sample(&heroes, HEROES, rand);
    out.extend(sample(&ce, EQUIPS, rand));
    out.extend(sample(&ci, ITEMS, rand));
    out
}
/// Today's Pool (weekdays) or a fresh Random Pool per match: the weekday is in duelModeDailyPlay, counted DayOfWeek + 1 (1 Sunday ... 7 Saturday).
/// MT_PEAK_POOL=random|daily forces one (testing).
pub fn is_random_pool() -> bool {
    if let Ok(v) = std::env::var("MT_PEAK_POOL") { if !v.is_empty() { return v == "random"; } }
    let dow = chrono::Utc::now().weekday().num_days_from_sunday() as i64;
    global_ints("duelModeDailyPlay").contains(&(dow + 1))
}
fn today_pool() -> Vec<i64> { let mut r = rng(hash(&format!("peak-{}", day_key()))); make_pool(&mut r) }

// ------------------------------------------------------------------------------------------------ drafts
struct Side {
    /// AI: the Cfg_ArenaNPC id (also its battle team id)
    user_id: i64,
    s: Option<S>,
    npc: Option<Value>,
    nickname: String,
    avatar: String,
    /// in pick order
    picks: Vec<i64>,
    skins: HashMap<i64, i64>,
    talents: HashMap<i64, i64>,
    lineup: Option<(Vec<i64>, Vec<i64>, Vec<i64>)>,
    ready: bool,
}
struct Draft {
    id: String, battle_type: i64, sides: Vec<Side>, pool: Vec<i64>, random: bool,
    /// side index that picks first / whose pick it is
    first: usize, turn: usize, stage: i64, end_time: i64, total_cd: i64, timer: Option<Timer>, done: bool,
}
type D = Rc<RefCell<Draft>>;

thread_local! {
    static DRAFTS: RefCell<HashMap<i64, D>> = RefCell::new(HashMap::new());
    static NEXT_DRAFT: std::cell::Cell<i64> = std::cell::Cell::new(1);
    static FIGHTING: RefCell<HashMap<i64, Deck>> = RefCell::new(HashMap::new());
    static QUEUE: RefCell<Vec<(S, i64, Timer)>> = RefCell::new(vec![]);
}
fn draft_of(uid: i64) -> Option<D> { DRAFTS.with(|d| d.borrow().get(&uid).cloned()) }

impl Side {
    fn of(&self, k: Kind) -> Vec<i64> { self.picks.iter().copied().filter(|id| kind_of(*id) == k).collect() }
    fn skin_of(&self, hero: i64) -> i64 { self.skins.get(&hero).copied().filter(|x| *x != 0).unwrap_or(row("Cfg_Hero_Json", hero).gi("hero_id") * 10) }
    fn live(&self) -> bool { self.s.as_ref().map(|s| !s.is_destroyed()).unwrap_or(false) }
}
impl Draft {
    fn taken(&self) -> HashSet<i64> { self.sides.iter().flat_map(|x| x.picks.iter().copied()).collect() }
    fn other(&self, i: usize) -> usize { 1 - i }
}

/// Protocol.Role for a drafted hero (PeakModel.ChangeTeamLineupData reads roleuid, rolecfgid, rolelv, skin, talents[0]).
fn role_msg(side: &Side, hero: i64) -> Value {
    let skills: Vec<Value> = row("Cfg_Hero_Json", hero).gt("skills").split(';').map(n0i).filter(|x| *x != 0).map(|id| json!({ "skillid": id, "skilllv": 1, "skillrevol": 0, "mpreduce": 0 })).collect();
    let talent = side.talents.get(&hero).copied().unwrap_or(0);
    json!({ "roleuid": format!("peak_{hero}"), "rolecfgid": hero, "rolelv": card_lv(), "skin": side.skin_of(hero), "skins": [side.skin_of(hero)], "skills": skills,
        "talents": if talent != 0 { json!([{ "talentId": talent, "state": 2, "forget": 0 }]) } else { json!([]) } })
}
fn peak_msg(side: &Side) -> Value {
    let (heroes, equips, items) = match &side.lineup { Some(l) => l.clone(), None => (side.of(Kind::Hero), side.of(Kind::Equip), side.of(Kind::Item)) };
    json!({ "userId": side.user_id, "nickName": side.nickname, "avatar": side.avatar, "roles": heroes.iter().map(|h| role_msg(side, *h)).collect::<Vec<_>>(),
        "equips": equips.iter().map(|e| json!({ "equipId": e, "equipLv": card_lv() })).collect::<Vec<_>>(), "items": items })
}
fn stage_msg(d: &Draft, viewer: usize) -> Value {
    json!({ "stage": d.stage, "endTime": d.end_time, "left": peak_msg(&d.sides[viewer]), "right": peak_msg(&d.sides[d.other(viewer)]), "firstUserId": d.sides[d.first].user_id,
        "totalCd": d.total_cd, "currOpUserId": if d.stage == 1 { d.sides[d.turn].user_id } else { 0 } })
}
fn send_all(d: &Draft, cmd: i64, body: impl Fn(usize) -> Value, except: Option<usize>) {
    for (i, x) in d.sides.iter().enumerate() { if Some(i) != except && x.live() { x.s.as_ref().unwrap().send(cmd, body(i)); } }
}

/// Can `side` take `card` now? Category not full; a hero must not repeat a colour unless no other hero is left for it.
fn legal(d: &Draft, si: usize, card: i64, strict: bool) -> bool {
    let side = &d.sides[si];
    if !d.pool.contains(&card) || d.taken().contains(&card) { return false; }
    let k = kind_of(card);
    if side.of(k).len() >= need(k) { return false; }
    if k == Kind::Hero && strict {
        let colors: HashSet<i64> = side.of(Kind::Hero).into_iter().map(hero_color).collect();
        if colors.contains(&hero_color(card)) {
            let taken = d.taken();
            let free = d.pool.iter().filter(|c| kind_of(**c) == Kind::Hero && !taken.contains(c) && !colors.contains(&hero_color(**c))).count();
            return free == 0;
        }
    }
    true
}
/// AI / timeout pick: the category with the most still missing, a random legal card of it.
fn auto_pick(d: &Draft, si: usize) -> i64 {
    let side = &d.sides[si];
    let left: Vec<i64> = d.pool.iter().copied().filter(|c| legal(d, si, *c, true)).collect();
    let miss = |k: Kind| (need(k) as f64 - side.of(k).len() as f64) / need(k) as f64;
    let mut order = [Kind::Hero, Kind::Equip, Kind::Item];
    order.sort_by(|a, b| miss(*b).partial_cmp(&miss(*a)).unwrap_or(std::cmp::Ordering::Equal));
    for k in order {
        let list: Vec<i64> = left.iter().copied().filter(|c| kind_of(*c) == k).collect();
        if !list.is_empty() { return list[(rand::random::<f64>() * list.len() as f64).floor() as usize % list.len()]; }
    }
    d.pool.iter().copied().find(|c| legal(d, si, *c, false)).unwrap_or(0)
}

fn start_draft(sessions: &[S], battle_type: i64) {
    let mut recs = vec![];
    for s in sessions { match load_player(s.user_id.get()) { Some(p) => recs.push(p), None => return } }
    let mut sides: Vec<Side> = sessions.iter().zip(recs.iter()).map(|(s, p)| Side { user_id: p.gi("userId"), s: Some(s.clone()), npc: None,
        nickname: shown_name(p.gi("userId"), p.gs("nickname"), Some(p)), avatar: p.gt("avatar"), picks: vec![], skins: HashMap::new(), talents: HashMap::new(), lineup: None, ready: false }).collect();
    if sides.len() == 1 {
        let npc = pick_npc(0.0);
        let key = npc.gt("name_language");
        let en = text(row("Cfg_Language_Json", &key).g("en"));
        sides.push(Side { user_id: npc.gi("id"), s: None, nickname: if en.is_empty() { key } else { en }, avatar: npc.gt("portrait"), npc: Some(npc), picks: vec![], skins: HashMap::new(), talents: HashMap::new(), lineup: None, ready: false });
    }
    let random = is_random_pool();
    let first = if rand::random::<f64>() < 0.5 { 0 } else { 1 };
    let pool = if random { make_pool(&mut || rand::random::<f64>()) } else { today_pool() };
    let id = format!("d{}_{}", now_ms(), NEXT_DRAFT.with(|n| { let v = n.get(); n.set(v + 1); v }));
    let d = Rc::new(RefCell::new(Draft { id: id.clone(), battle_type, sides, pool: pool.clone(), random, first, turn: first, stage: 1, end_time: 0, total_cd: pick_secs(), timer: None, done: false }));
    {
        let g = d.borrow();
        for x in &g.sides { if x.s.is_some() { DRAFTS.with(|m| m.borrow_mut().insert(x.user_id, d.clone())); } }
        wgame!("draft {}: {} ({} pool) {}", id, g.sides.iter().map(|x| x.user_id.to_string()).collect::<Vec<_>>().join(" vs "), if random { "random" } else { "today's" }, pool.iter().map(|x| x.to_string()).collect::<Vec<_>>().join(","));
    }
    // The pick screen deals the cards first: the first turn gets a few extra seconds.
    {
        let mut g = d.borrow_mut();
        g.end_time = now_sec() + g.total_cd + 4;
        send_all(&g, 1470, |v| json!({ "stage": stage_msg(&g, v), "cards": g.pool, "cardLv": card_lv(), "userId": g.sides[v].user_id, "heroTalents": [] }), None);
    }
    send_turn(&d, 4000);
}

fn send_turn(d: &D, extra_ms: i64) {
    let mut g = d.borrow_mut();
    if let Some(t) = g.timer.take() { t.cancel(); }
    let turn = g.turn;
    if extra_ms == 0 { g.end_time = now_sec() + g.total_cd; }
    let (uid, end, cd) = (g.sides[turn].user_id, g.end_time, g.total_cd);
    send_all(&g, 1473, |_| json!({ "userId": uid, "endTime": end, "totalCd": cd }), None);
    let ms = if !g.sides[turn].live() {
        let lo = { let x = n0(&global_str("duelModeAiSelectTimeMini")); if x != 0.0 { x } else { 2.0 } };
        let hi = { let x = n0(&global_str("duelModeAiSelectTimeMax")); if x != 0.0 { x } else { 3.0 } };
        if fast() { 50 } else { extra_ms + ((lo + rand::random::<f64>() * (hi - lo)) * 1000.0) as i64 }
    } else { extra_ms + (g.total_cd + 2) * 1000 };
    let d2 = d.clone();
    g.timer = Some(set_timeout(ms.max(0) as u64, move || {
        let (card, human) = {
            let g = d2.borrow();
            if g.done || g.stage != 1 || g.turn != turn { return; }
            (auto_pick(&g, turn), g.sides[turn].s.is_some())
        };
        if human { wgame!("draft {}: {} ran out of time, picks {}", d2.borrow().id, uid, card); }
        if card != 0 { pick(&d2, turn, card, None); }
    }));
}

fn pick(d: &D, si: usize, card: i64, uid: Option<&Value>) {
    let all_done;
    {
        let mut g = d.borrow_mut();
        g.sides[si].picks.push(card);
        wgame!("draft {}: {} picks {} [{}/10]", g.id, g.sides[si].user_id, card, g.sides[si].picks.len());
        let hero = kind_of(card) == Kind::Hero;
        for (i, x) in g.sides.iter().enumerate() {
            if !x.live() { continue; }
            let body = json!({ "sCardId": card, "sUserId": g.sides[si].user_id, "stage": stage_msg(&g, i), "sSkinId": if hero { g.sides[si].skin_of(card) } else { 0 }, "twId": "" });
            let opts = if i == si && uid.is_some() { SendOpts { uid: uid.cloned(), errcode: 0 } } else { SendOpts::default() };
            x.s.as_ref().unwrap().send_with(1471, body, opts);
        }
        all_done = g.sides.iter().all(|x| x.picks.len() >= 10);
        if !all_done {
            g.turn = 1 - g.turn;
            if g.sides[g.turn].picks.len() >= 10 { g.turn = 1 - g.turn; }
        }
    }
    if all_done { deck_stage(d); } else { send_turn(d, 0); }
}

/// Stage 2 (UIPeakStage3View): arrange the deck, pick talents (Random Pool), Ready.
fn deck_stage(d: &D) {
    let mut g = d.borrow_mut();
    if let Some(t) = g.timer.take() { t.cancel(); }
    g.stage = 2;
    g.total_cd = deck_secs();
    g.end_time = now_sec() + g.total_cd;
    wgame!("draft {}: picks done, deck stage ({} s)", g.id, g.total_cd);
    send_all(&g, 1480, |v| json!({ "stage": stage_msg(&g, v), "userIds": [], "endTime": g.end_time, "totalCd": g.total_cd }), None);
    if let Some(ai) = g.sides.iter().position(|x| x.s.is_none()) {
        if g.random {
            for h in g.sides[ai].of(Kind::Hero) {
                let ts: Vec<Value> = rows_shared("Cfg_HeroTalent_Json").into_iter().filter(|t| t.gi("heroId") == h && t.gi("visible") != 0).map(|t| (*t).clone()).collect();
                if !ts.is_empty() { let t = ts[(rand::random::<f64>() * ts.len() as f64).floor() as usize % ts.len()].gi("id"); g.sides[ai].talents.insert(h, t); }
            }
        }
        let d2 = d.clone();
        let ms = if fast() { 50 } else { (2500.0 + rand::random::<f64>() * 3000.0) as u64 };
        set_timeout(ms, move || set_ready(&d2, ai, None));
    }
    let d2 = d.clone();
    let ms = if fast() { 3000 } else { ((g.total_cd + 2) * 1000) as u64 };
    g.timer = Some(set_timeout(ms, move || {
        let n = d2.borrow().sides.len();
        for i in 0..n { set_ready(&d2, i, None); }
    }));
}

fn set_ready(d: &D, si: usize, uid: Option<&Value>) {
    let mut g = d.borrow_mut();
    if g.done || g.sides[si].ready { return; }
    g.sides[si].ready = true;
    let who = g.sides[si].user_id;
    for (i, x) in g.sides.iter().enumerate() {
        if !x.live() { continue; }
        let opts = if i == si && uid.is_some() { SendOpts { uid: uid.cloned(), errcode: 0 } } else { SendOpts::default() };
        x.s.as_ref().unwrap().send_with(1481, json!({ "userId": who }), opts);
    }
    if g.sides.iter().all(|x| x.ready) {
        if let Some(t) = g.timer.take() { t.cancel(); }
        let d2 = d.clone();
        g.timer = Some(set_timeout(if fast() { 50 } else { 1500 }, move || fight(&d2)));
    }
}

fn deck_of(d: &Draft, si: usize) -> Deck {
    let side = &d.sides[si];
    let (heroes, equips, items) = match &side.lineup { Some(l) => l.clone(), None => (side.of(Kind::Hero), side.of(Kind::Equip), side.of(Kind::Item)) };
    Deck { heroes: heroes.iter().enumerate().map(|(i, h)| DeckHero { hero_id: *h, lv: card_lv(), skin: side.skin_of(*h), equip_id: equips.get(i).copied().unwrap_or(0), equip_lv: card_lv(),
        talent_id: if d.random { side.talents.get(h).copied().unwrap_or(0) } else { 0 } }).collect(), items }
}

fn fight(d: &D) {
    let (sessions, decks, ai, battle_type) = {
        let mut g = d.borrow_mut();
        if g.done { return; }
        g.done = true;
        if let Some(t) = g.timer.take() { t.cancel(); }
        for x in &g.sides { if x.s.is_some() { DRAFTS.with(|m| m.borrow_mut().remove(&x.user_id)); } }
        let live = g.sides.iter().any(|x| x.live());
        if !live { wgame!("draft {}: nobody left, no battle", g.id); return; }
        let mut decks: Vec<(i64, Deck)> = vec![];
        for (i, x) in g.sides.iter().enumerate() { if x.s.is_some() { decks.push((x.user_id, deck_of(&g, i))); } }
        for (u, deck) in &decks { FIGHTING.with(|f| f.borrow_mut().insert(*u, deck.clone())); }
        let ai = g.sides.iter().position(|x| x.s.is_none()).map(|i| (g.sides[i].npc.clone().unwrap_or(Value::Null), deck_of(&g, i)));
        wgame!("draft {}: battle {}", g.id, g.sides.iter().enumerate().map(|(i, x)| format!("{}[{}]", x.user_id, deck_of(&g, i).heroes.iter().map(|h| h.hero_id.to_string()).collect::<Vec<_>>().join("/"))).collect::<Vec<_>>().join(" vs "));
        // A human who left during the draft is played by the AI rules of the battle (turn timeouts); one who stays alone vs AI.
        let sessions: Vec<S> = g.sides.iter().filter_map(|x| x.s.clone()).collect();
        (sessions, decks, ai, g.battle_type)
    };
    start_battle(&sessions, battle_type, None, StartOpts { draft_decks: Some(decks), draft_ai: ai, ..Default::default() });
}

// ------------------------------------------------------------------------------------------------ queue
fn ai_match_ms() -> u64 { (std::env::var("MT_AI_MATCH_SECS").ok().and_then(|v| v.parse::<f64>().ok()).unwrap_or(8.0) * 1000.0) as u64 }
fn leave(uid: i64) {
    QUEUE.with(|q| { let mut q = q.borrow_mut(); if let Some(i) = q.iter().position(|w| w.0.user_id.get() == uid) { q[i].2.cancel(); q.remove(i); } });
}
fn join(s: &S, ty: i64) {
    let uid = s.user_id.get();
    leave(uid);
    let other = QUEUE.with(|q| q.borrow().iter().find(|w| w.1 == ty && w.0.user_id.get() != uid && !w.0.is_destroyed()).map(|w| w.0.clone()));
    if let Some(o) = other {
        leave(o.user_id.get());
        wgame!("draft match (type {}): {} vs {}", ty, o.user_id.get(), uid);
        let s2 = s.clone();
        set_timeout(1000, move || start_draft(&[o, s2], ty));
        return;
    }
    let s2 = s.clone();
    let timer = set_timeout(ai_match_ms(), move || {
        leave(s2.user_id.get());
        if !s2.is_destroyed() && draft_of(s2.user_id.get()).is_none() && !active_battle(s2.user_id.get()) { start_draft(&[s2.clone()], ty); }
    });
    QUEUE.with(|q| q.borrow_mut().push((s.clone(), ty, timer)));
}
/// A client that asks to match while its draft is running gets the draft screen again (reconnect).
fn rejoin(s: &S) -> bool {
    let Some(d) = draft_of(s.user_id.get()) else { return false };
    let mut g = d.borrow_mut();
    let Some(me) = g.sides.iter().position(|x| x.user_id == s.user_id.get()) else { return false };
    g.sides[me].s = Some(s.clone());
    resend(&g, me);
    true
}
/// A client that reconnected mid-draft: show it the pick / deck screen again.
fn resend(d: &Draft, me: usize) {
    let s = d.sides[me].s.clone().unwrap();
    s.send(1470, json!({ "stage": stage_msg(d, me), "cards": d.pool, "cardLv": card_lv(), "userId": d.sides[me].user_id, "heroTalents": [] }));
    if d.stage == 1 { s.send(1473, json!({ "userId": d.sides[d.turn].user_id, "endTime": d.end_time, "totalCd": d.total_cd })); }
    else { s.send(1480, json!({ "stage": stage_msg(d, me), "userIds": d.sides.iter().filter(|x| x.ready).map(|x| x.user_id).collect::<Vec<_>>(), "endTime": d.end_time, "totalCd": d.total_cd })); }
}

// ------------------------------------------------------------------------------------------------ handlers
fn spend(p: &mut Value, item_id: i64, n: i64) -> Option<Value> {
    let have = p.ga("items").iter().find(|i| i.gi("itemid") == item_id).map(|i| i.gi("itemnum")).unwrap_or(0);
    if have < n { return None; }
    let total = add_item(p, item_id, -n);
    Some(json!({ "originAward": { "bagitem": { "itemid": item_id, "itemnum": -n, "flashCard": 0 } }, "realAward": { "bagitem": { "itemid": item_id, "itemnum": total, "flashCard": 0 } } }))
}

pub fn register() {
    register_match_hook(PEAK, |s, itype, hdr| {
        let uid = s.user_id.get();
        let reply = |err: i64| s.send_with(1443, json!({ "itype": itype, "matchTime": 0, "battleType": PEAK, "haveBattle": false }), SendOpts { uid: Some(hdr.uid.clone()), errcode: err });
        if itype != 1 { leave(uid); return reply(0); }
        let Some(mut p) = load_player(uid) else { return reply(1) };
        if active_battle(uid) { return reply(1); }
        if draft_of(uid).is_some() { reply(0); rejoin(s); return; }
        let r = peak_of(&mut p);
        // The Buy2DialogLayer "Free" button sends 1443 directly: that takes today's free run.
        let has_run = r.g("run").is_object();
        if !has_run && free_available(&mut p) {
            let r = peak_of(&mut p);
            r.put("run", json!({ "kind": "free", "multiple": 1, "results": [], "startedAt": now_ms() }));
            r.put("freeDay", day_key());
            save_player(&p);
        }
        if curr_state(&mut p) != 2 { return reply(1); }
        reply(0);
        join(s, PEAK);
    });

    // The Draft mode card (lobby type 2): request1443 {1, battleType 7}. Open once the mode is unlocked for the player.
    register_match_hook(RANKED, |s, itype, hdr| {
        let uid = s.user_id.get();
        let reply = |err: i64| s.send_with(1443, json!({ "itype": itype, "matchTime": 0, "battleType": RANKED, "haveBattle": false }), SendOpts { uid: Some(hdr.uid.clone()), errcode: err });
        if itype != 1 { leave(uid); return reply(0); }
        let p = load_player(uid);
        if p.is_none() || active_battle(uid) || function_switches(p.as_ref()).gi("peakModSwitch") != 2 { return reply(1); }
        reply(0);
        if !rejoin(s) { join(s, RANKED); }
    });

    register_result_hook(PEAK, |p, won, _e, _t| {
        let uid = p.gi("userId");
        let r = peak_of(p);
        if r.g("run").is_object() && !run_over(r.g("run")) { r.gm("run").arr_mut("results").push(json!(if won { 1 } else { 2 })); }
        if won {
            r.inc("accWins", 1.0);
            r.inc("monthWins", 1.0);
            if let Some(deck) = FIGHTING.with(|f| f.borrow().get(&uid).cloned()) {
                r.put("lastWin", json!({ "roles": deck.heroes.iter().map(|h| h.hero_id).collect::<Vec<_>>(), "equips": deck.heroes.iter().map(|h| h.equip_id).collect::<Vec<_>>(), "items": deck.items }));
            }
        }
        FIGHTING.with(|f| f.borrow_mut().remove(&uid));
        let line = { let r = peak_of(p); format!("{} ({} wins)", r.g("run").ga("results").iter().map(text).collect::<Vec<_>>().join(","), wins(r.g("run"))) };
        wgame!("draft run of {}: {}", uid, line);
        json!({ "newPeak": new_peak_msg(p) })
    });

    // request1451 {type 0 gold / 1 crystals / 2 ticket, multiple}: buy a run. Gold only where duelModeMultiplyGoldAllow allows the multiple (only x1);
    // crystals duelModeDiamondTicketPrice per multiple; a ticket is one Draft Ticket for an x1 run.
    on(1451, |s, req, hdr| {
        let mut p = load_player(s.user_id.get());
        let ty = req.gi("type");
        let multiple = req.gi("multiple").clamp(1, 5).max(1);
        let fail = |p: &mut Option<Value>| s.send_with(1451, json!({ "newPeak": p.as_mut().map(|p| new_peak_msg(p)).unwrap_or(json!({})), "awards": [] }), SendOpts::err(hdr, 1));
        let Some(pl) = p.as_mut() else { return fail(&mut p) };
        if peak_of(pl).g("run").is_object() { return fail(&mut p); }
        let (paid, kind);
        if ty == 0 {
            if global_ints("duelModeMultiplyGoldAllow").get((multiple - 1) as usize).copied().unwrap_or(0) == 0 { return fail(&mut p); }
            let price = { let x = n0i(&global_str("duelModeGoldTicketPrice")); if x != 0 { x } else { 50 } };
            paid = spend(pl, ITEM_GOLD, price * multiple); kind = "gold";
        } else if ty == 1 {
            let price = { let x = n0i(&global_str("duelModeDiamondTicketPrice")); if x != 0 { x } else { 4 } };
            paid = spend(pl, ITEM_CRYSTAL, price * multiple); kind = "crystal";
        } else { paid = spend(pl, ITEM_TICKET, 1); kind = "ticket"; }
        let Some(paid) = paid else { return fail(&mut p) };
        peak_of(pl).put("run", json!({ "kind": kind, "multiple": if kind == "ticket" { 1 } else { multiple }, "results": [], "startedAt": now_ms() }));
        save_player(pl);
        wgame!("#{} draft run bought by {}: {} x{}", s.id, pl.gi("userId"), kind, multiple);
        let np = new_peak_msg(pl);
        s.send_with(1451, json!({ "newPeak": np, "awards": [paid] }), SendOpts::uid(hdr));
    });

    // request1452 {itemId}: collect the finished run's reward.
    on(1452, |s, _req, hdr| {
        let mut p = load_player(s.user_id.get());
        let run = p.as_mut().map(|p| peak_of(p).g("run").clone()).unwrap_or(Value::Null);
        let Some(pl) = p.as_mut().filter(|_| run.is_object() && run_over(&run)) else {
            let np = p.as_mut().map(|p| new_peak_msg(p)).unwrap_or(json!({}));
            return s.send_with(1452, json!({ "newPeak": np, "awards": [], "extAwards": [], "itemId": 0 }), SendOpts::err(hdr, 1));
        };
        let awards = grant(pl, &run_reward(run.gs("kind"), run.gi("multiple"), wins(&run)));
        wgame!("#{} draft run of {} collected: {} wins, {} x{}", s.id, pl.gi("userId"), wins(&run), run.gs("kind"), run.gi("multiple"));
        peak_of(pl).put("run", Value::Null);
        save_player(pl);
        let np = new_peak_msg(pl);
        s.send_with(1452, json!({ "newPeak": np, "awards": awards, "extAwards": [], "itemId": 0 }), SendOpts::uid(hdr));
    });

    // request1453: today's pool (lobby card-pool dialog, weekdays only: the client toasts instead on Random Pool days).
    on(1453, |s, _req, hdr| s.send_with(1453, json!({ "cards": today_pool(), "cardLv": card_lv(), "refreshTime": next_refresh(), "heroTalents": [] }), SendOpts::uid(hdr)));

    // request1471 {carId, state 1 look / 2 pick}
    on(1471, |s, req, hdr| {
        let uid = s.user_id.get();
        let card = req.gi("carId");
        let Some(d) = draft_of(uid) else { return s.send_with(1471, json!({}), SendOpts::err(hdr, 1)) };
        let (me, ok_stage) = { let g = d.borrow(); (g.sides.iter().position(|x| x.user_id == uid), g.stage == 1) };
        let Some(me) = me.filter(|_| ok_stage) else { return s.send_with(1471, json!({}), SendOpts::err(hdr, 1)) };
        if req.gi("state") != 2 {
            let g = d.borrow();
            let o = &g.sides[g.other(me)];
            if o.live() && g.pool.contains(&card) { o.s.as_ref().unwrap().send(1472, json!({ "sCardId": card, "sUserId": uid })); }
            return;
        }
        let legal_ = { let g = d.borrow(); g.turn == me && legal(&g, me, card, true) };
        if !legal_ { wgame!("#{} draft {}: pick {} refused", s.id, d.borrow().id, card); return s.send_with(1471, json!({}), SendOpts::err(hdr, 1)); }
        pick(&d, me, card, Some(&hdr.uid));
    });

    // request1475 {carId, skin}: show a hero in one of the player's own skins.
    on(1475, |s, req, hdr| {
        let uid = s.user_id.get();
        let hero = req.gi("carId");
        // 0 = the hero's base skin (the 2.1 client sent 0 after the last skin; refusing it left the picture unchanged)
        let skin = { let x = req.gi("skin"); if x != 0 { x } else { hero * 10 } };
        let p = load_player(uid);
        let d = draft_of(uid);
        let me = d.as_ref().and_then(|d| d.borrow().sides.iter().position(|x| x.user_id == uid));
        let owned = (skin == hero * 10 && !row("Cfg_Hero_Json", hero).is_null()) || p.as_ref().map(|p| p.ga("roles").iter().any(|r| r.gi("rolecfgid") == hero && r.ga("skins").iter().any(|x| int(x) == skin))).unwrap_or(false);
        let (Some(d), Some(me), true) = (d, me, owned) else {
            let cur = match (draft_of(uid), me) { (Some(d), Some(m)) => d.borrow().sides[m].skin_of(hero), _ => row("Cfg_Hero_Json", hero).gi("hero_id") * 10 };
            return s.send_with(1475, json!({ "sUserId": uid, "carId": hero, "skin": cur }), SendOpts::uid(hdr));
        };
        let mut g = d.borrow_mut();
        g.sides[me].skins.insert(hero, skin);
        s.send_with(1475, json!({ "sUserId": g.sides[me].user_id, "carId": hero, "skin": skin }), SendOpts::uid(hdr));
        let o = &g.sides[g.other(me)];
        if o.live() { o.s.as_ref().unwrap().send(1475, json!({ "sUserId": g.sides[me].user_id, "carId": hero, "skin": skin })); }
    });

    // request1481 {linedata, state 1 edit / 2 ready}: the deck order (hero i fights with gear i) and the items.
    on(1481, |s, req, hdr| {
        let uid = s.user_id.get();
        let d = draft_of(uid);
        let me = d.as_ref().and_then(|d| d.borrow().sides.iter().position(|x| x.user_id == uid));
        let (Some(d), Some(me)) = (d, me) else { return if req.gi("state") == 2 { s.send_with(1481, json!({ "userId": uid }), SendOpts::err(hdr, 1)) } };
        if d.borrow().stage != 2 { return if req.gi("state") == 2 { s.send_with(1481, json!({ "userId": uid }), SendOpts::err(hdr, 1)) } }
        let ld = req.g("linedata");
        let members = ld.ga("members");
        let heroes: Vec<i64> = members.iter().map(|m| n0(&m.gt("roleuid").replace("peak_", ""))).map(|x| x as i64).collect();
        let equips: Vec<i64> = members.iter().map(|m| m.gi("equipId")).collect();
        let items: Vec<i64> = ld.ga("itemsid").iter().map(int).collect();
        let same = |a: &[i64], b: &[i64]| { let mut x = a.to_vec(); let mut y = b.to_vec(); x.sort(); y.sort(); x == y };
        {
            let mut g = d.borrow_mut();
            let side = &g.sides[me];
            let eq_nz: Vec<i64> = equips.iter().copied().filter(|x| *x != 0).collect();
            let it_nz: Vec<i64> = items.iter().copied().filter(|x| *x != 0).collect();
            if same(&heroes, &side.of(Kind::Hero)) && same(&eq_nz, &side.of(Kind::Equip)) && same(&it_nz, &side.of(Kind::Item)) { g.sides[me].lineup = Some((heroes, equips, items)); }
            else { wgame!("#{} draft {}: lineup does not match the picks, ignored", s.id, g.id); }
        }
        if req.gi("state") == 2 { set_ready(&d, me, Some(&hdr.uid)); }
    });

    // request1482 {userId, carId, telentId}: talent for a drafted hero (Random Pool: any of the hero's talents, locked ones too; Today's Pool fights without talents).
    on(1482, |s, req, hdr| {
        let uid = s.user_id.get();
        let (hero, talent) = (req.gi("carId"), req.gi("telentId"));
        let d = draft_of(uid);
        let me = d.as_ref().and_then(|d| d.borrow().sides.iter().position(|x| x.user_id == uid));
        let ok = match (&d, me) { (Some(d), Some(m)) => { let g = d.borrow(); g.random && g.sides[m].of(Kind::Hero).contains(&hero) && (talent == 0 || row("Cfg_HeroTalent_Json", talent).gi("heroId") == hero) } _ => false };
        if !ok {
            let cur = match (&d, me) { (Some(d), Some(m)) => d.borrow().sides[m].talents.get(&hero).copied().unwrap_or(0), _ => 0 };
            return s.send_with(1482, json!({ "userId": uid, "carId": hero, "telentId": cur }), SendOpts::err(hdr, 1));
        }
        let (d, me) = (d.unwrap(), me.unwrap());
        { let mut g = d.borrow_mut(); if talent != 0 { g.sides[me].talents.insert(hero, talent); } else { g.sides[me].talents.remove(&hero); } }
        s.send_with(1482, json!({ "userId": uid, "carId": hero, "telentId": talent }), SendOpts::uid(hdr));
    });
}
