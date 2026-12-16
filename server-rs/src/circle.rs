//! The Circle (Moments feed: Following / Official / World / Mine tabs), card trades and Circle duel posts.
//! Posts are google.protobuf.Any of Protocol.Tweet / SwapInfo / OfficeTweet. Stored in <dataDir>/social/circle.json.
use crate::admin::event;
use crate::arena::arena_of;
use crate::awards::{frame_of, grant_keep_gear, ig};
use crate::battle::{active_battle, add_battle_end_hook, is_friendly_type, BattleEndInfo};
use crate::career::career_event;
use crate::cfg::{global_ints, global_str, row, rows, rows_shared};
use crate::friendbattle::match_from_duel;
use crate::game::{on, session_of, sessions, SendOpts};
use crate::jx::*;
use crate::names::shown_name;
use crate::players::{add_item, load_player, save_player};
use crate::proto::any_of;
use crate::pstats::pstats_of;
use crate::social::{fans_of, following_of};
use crate::social_store::{clean_value, save_store, store, too_soon};
use crate::tasks::{task_progress, TaskEvent};
use crate::util::*;
use crate::winfo;
use serde_json::{json, Value};
use std::cell::{Cell, RefCell};
use std::collections::{BTreeSet, HashMap};
use std::rc::Rc;

pub const FRIENDS: i64 = 0;
pub const OFFICIAL: i64 = 1;
pub const WORLD: i64 = 3;
pub const MINE: i64 = 4;
const TEXT: i64 = 0;
const BATTLE: i64 = 1;
const DUEL: i64 = 3; // TweetType.QeiCuo
const SWAP: i64 = 4; // TweetType.SwqpCard
const PAGE: usize = 30;
const BATTLE_DAYS: i64 = 7;
const OFFICIAL_BASE: i64 = 100000000;

fn nz(v: i64, d: i64) -> i64 { if v != 0 { v } else { d } }
fn gnum(key: &str) -> i64 { num(&Value::from(global_str(key))) as i64 }
fn max_text() -> usize { nz(gnum("maxCharFriendGroupMoment"), 240) as usize }
fn max_replies() -> usize { nz(gnum("circleCommentsLimit"), 100) as usize }
fn max_tweets() -> usize { nz(gnum("friendMomentListLimit") * 10, 5000) as usize }
fn daily_posts() -> i64 { nz(gnum("friendMomentDailyMoodRestriction"), 25) }
fn daily_duels() -> i64 { nz(gnum("friendMomentDailyConfrontationRestriction"), 25) }
fn duel_secs() -> i64 { nz(gnum("circleFriendlyMatchTime"), 180) }
fn swap_hours() -> i64 { nz(gnum("friendCardChangeTimeLimit"), 24) }

fn db() -> Rc<RefCell<Value>> {
    store("circle", || json!({ "nextId": 1, "tweets": [], "official": {}, "battles": {}, "daily": {}, "swapCount": {} }))
}
fn save() { save_store("circle"); }

/// Run `f` on a tweet (by id), `None` if there is none.
fn with_tweet<R>(id: &str, f: impl FnOnce(&mut Value) -> R) -> Option<R> {
    let d = db();
    let mut d = d.borrow_mut();
    d.arr_mut("tweets").iter_mut().find(|t| t.gs("id") == id).map(f)
}
fn tweet_by(id: &str) -> Option<Value> { db().borrow().ga("tweets").iter().find(|t| t.gs("id") == id).cloned() }
fn find_tweet(id: &str) -> Option<Value> { db().borrow().ga("tweets").iter().find(|t| t.gs("id") == id && !t.gb("removed")).cloned() }

/// The user's counters for today (reset when the day changes).
fn with_daily<R>(uid: i64, f: impl FnOnce(&mut Value) -> R) -> R {
    let day = today();
    let d = db();
    let mut d = d.borrow_mut();
    let e = d.obj_mut("daily").obj_mut(&uid.to_string());
    if e.gs("day") != day { *e = json!({ "day": day, "posts": 0, "duels": 0, "offers": {}, "accepts": 0 }); }
    f(e)
}
fn daily_of(uid: i64) -> Value { with_daily(uid, |d| d.clone()) }

// ---- messages
fn who(uid: i64) -> Value {
    match load_player(uid) {
        Some(mut p) => { let n = shown_name(p.gi("userId"), &p.gt("nickname"), Some(&p)); json!({ "nickName": n, "avatar": p.g("avatar"), "avatarStars": arena_of(&mut p).gi("stars") }) }
        None => json!({ "nickName": "", "avatar": "", "avatarStars": 0 }),
    }
}
fn reply_msg(r: &Value) -> Value {
    let w = who(r.gi("uid"));
    json!({ "replyId": r.g("id"), "time": r.g("t"), "reviewerId": r.g("uid"), "reviewerContent": r.g("text"), "avatar": w.g("avatar"), "avatarStars": w.g("avatarStars"),
        "nickName": w.g("nickName"), "atId": r.g("atId"), "atNickName": r.g("atName") })
}
fn replys_msg(tw: &Value) -> Vec<Value> { tw.ga("replys").iter().map(reply_msg).collect() }
fn lineup_msg(s: Option<&Value>) -> Value { s.map(|s| s.g("lineup").clone()).filter(|l| l.is_array()).unwrap_or(json!([])) }

fn fight_msg(tw: &Value, f: &Value) -> Value {
    let a = who(f.g("pub").gi("uid"));
    let rev = f.g("rev");
    let b = if !rev.is_null() && rev.gb("name") { json!({ "nickName": rev.g("name"), "avatar": rev.g("avatar"), "avatarStars": 0 }) }
        else if !rev.is_null() { who(rev.gi("uid")) } else { json!({ "nickName": "", "avatar": "", "avatarStars": 0 }) };
    json!({
        "tweetId": tw.g("id"), "time": tw.g("t"), "avatar": a.g("avatar"), "avatarStars": a.g("avatarStars"), "nickName": a.g("nickName"), "publisherId": f.g("pub").g("uid"),
        "reviewerId": rev.gi("uid"), "reviewerAvatar": b.g("avatar"), "reviewerAvatarStars": b.g("avatarStars"), "reviewerNickName": b.g("nickName"),
        "publisherLineup": lineup_msg(Some(f.g("pub"))), "publisherLineupItem": f.g("pub").g("items"), "reviewerLineup": lineup_msg(if rev.is_null() { None } else { Some(rev) }),
        "reviewerLineupItem": if rev.is_null() { json!([]) } else { rev.g("items").clone() }, "status": f.g("status"), "winner": f.g("winner"), "tvid": f.g("tvid"), "content": tw.g("text"),
        "likes": tw.g("likes"), "replys": replys_msg(tw), "battleType": f.g("battleType"), "tweetType": tw.g("type"),
    })
}

fn in_num_of(s: &Value) -> i64 { if s.has("inNum") { s.gi("inNum") } else { s.gi("num") } }
fn swap_msg(tw: &Value) -> Value {
    let s = tw.g("swap");
    let w = who(tw.gi("uid"));
    json!({
        "tweetId": tw.g("id"), "time": tw.g("t"), "avatar": w.g("avatar"), "avatarStars": w.g("avatarStars"), "nickName": w.g("nickName"), "status": s.g("status"),
        "publisherId": tw.g("uid"), "publisherItem": { "itemid": s.g("outItem"), "itemnum": s.g("num"), "flashCard": 0 }, "reviewerId": s.g("reviewerId"),
        "reviewerItem": { "itemid": s.g("inItem"), "itemnum": in_num_of(s), "flashCard": 0 },
        "reviewerNickName": if s.gb("reviewerId") { who(s.gi("reviewerId")).gt("nickName") } else { String::new() },
        "likes": tw.g("likes"), "replys": replys_msg(tw), "tweetType": SWAP,
    })
}

fn tweet_any(tw: &Value) -> Value {
    if tw.gi("type") == SWAP { return any_of("SwapInfo", &swap_msg(tw)); }
    let w = who(tw.gi("uid"));
    let mut body = json!({ "tweetId": tw.g("id"), "time": tw.g("t"), "publisherId": tw.g("uid"), "content": tw.g("text"), "avatar": w.g("avatar"), "avatarStars": w.g("avatarStars"),
        "nickName": w.g("nickName"), "likes": tw.g("likes"), "replys": replys_msg(tw), "tweetType": tw.g("type") });
    if tw.g("fight").is_object() { body.put("battleMsgs", fight_msg(tw, tw.g("fight"))); }
    any_of("Tweet", &body)
}

// ---- official posts
thread_local! { static OFFICIAL_CACHE: RefCell<Option<Vec<Value>>> = RefCell::new(None); }
/// One OfficeTweet per Cfg_OfficialCircle group (publisherId = 100000000 + row id).
fn official_posts() -> Vec<Value> {
    let all = OFFICIAL_CACHE.with(|c| {
        let mut c = c.borrow_mut();
        if c.is_none() {
            let mut groups: Vec<(i64, Value)> = vec![];
            for r in rows_shared("Cfg_OfficialCircle_Json") {
                if r.gi("display") != 1 { continue; }
                let g = r.gi("groupID");
                match groups.iter_mut().find(|(k, _)| *k == g) {
                    Some((_, cur)) => if r.gi("sort") < cur.gi("sort") { *cur = (*r).clone(); },
                    None => groups.push((g, (*r).clone())),
                }
            }
            let mut v: Vec<Value> = groups.into_iter().map(|(_, r)| json!({ "id": format!("o{}", r.gi("groupID")), "groupID": r.gi("groupID"), "rowId": r.gi("id"), "time": r.gi("startTime"), "sort": r.gi("sort") })).collect();
            v.sort_by(|a, b| b.gi("time").cmp(&a.gi("time")).then(b.gi("sort").cmp(&a.gi("sort"))));
            *c = Some(v);
        }
        c.clone().unwrap()
    });
    let t = now_sec();
    all.into_iter().filter(|o| o.gi("time") <= t).collect()
}
fn official_state(id: &str) -> Value {
    let d = db();
    let mut d = d.borrow_mut();
    let e = d.obj_mut("official");
    if !e.g(id).is_object() { e.put(id, json!({ "likes": [], "replys": [], "nextReply": 1 })); }
    e.g(id).clone()
}
fn official_any(o: &Value) -> Value {
    let st = official_state(o.gs("id"));
    any_of("OfficeTweet", &json!({ "tweetId": o.g("id"), "time": o.g("time"), "publisherId": OFFICIAL_BASE + o.gi("rowId"), "content": "", "likes": st.g("likes"), "replys": replys_msg(&st) }))
}

// ---- feed
fn expire() {
    let t = now_sec();
    let d = db();
    let mut d = d.borrow_mut();
    for tw in d.arr_mut("tweets").iter_mut() {
        if tw.gi("type") == DUEL && tw.g("fight").gi("status") == 1 && tw.gi("t") + duel_secs() < t { tw.put("removed", true); }
    }
}
fn visible(tw: &Value) -> bool {
    if tw.gb("removed") { return false; }
    if tw.gi("type") == SWAP {
        let s = tw.g("swap");
        if s.gi("status") != 0 || s.gb("expired") || tw.gi("t") + swap_hours() * 3600 < now_sec() { return false; }
    }
    true
}

thread_local! {
    static GUILD_VIEW: RefCell<HashMap<i64, bool>> = RefCell::new(HashMap::new());
    static GUILD_LOOKUP: Cell<fn(i64) -> i64> = Cell::new(|_| 0);
    static GUILD_POST_HOOKS: RefCell<Vec<fn(&mut Value)>> = RefCell::new(vec![]);
    static REDIRECTS: RefCell<HashMap<i64, (i64, i64)>> = RefCell::new(HashMap::new());
}
pub fn set_circle_guild_lookup(f: fn(i64) -> i64) { GUILD_LOOKUP.with(|c| c.set(f)); }
pub fn set_guild_view(uid: i64, on: bool) { GUILD_VIEW.with(|m| { if on { m.borrow_mut().insert(uid, true); } else { m.borrow_mut().remove(&uid); } }); }
pub fn add_guild_post_hook(h: fn(&mut Value)) { GUILD_POST_HOOKS.with(|x| x.borrow_mut().push(h)); }
fn guild_id_of(uid: i64) -> i64 { GUILD_LOOKUP.with(|c| c.get())(uid) }
fn in_guild_view(uid: i64) -> bool { GUILD_VIEW.with(|m| m.borrow().get(&uid).copied().unwrap_or(false)) && guild_id_of(uid) > 0 }
fn run_guild_post_hooks(p: &mut Value) { let hs: Vec<fn(&mut Value)> = GUILD_POST_HOOKS.with(|x| x.borrow().clone()); for h in hs { h(p); } }

/// A replay dialog's "share to guild": the player's next battle share goes on this guild's board within 2 minutes; gid 0 cancels.
pub fn redirect_battle_share(uid: i64, gid: i64) {
    REDIRECTS.with(|m| { if gid != 0 { m.borrow_mut().insert(uid, (gid, now_ms() + 120_000)); } else { m.borrow_mut().remove(&uid); } });
}

pub fn feed(uid: i64, circle: i64) -> Vec<Value> {
    expire();
    let gid = guild_id_of(uid);
    let in_view = circle == WORLD && in_guild_view(uid);
    let following: BTreeSet<i64> = if circle == FRIENDS { let mut s: BTreeSet<i64> = following_of(uid).into_iter().collect(); s.insert(uid); s } else { BTreeSet::new() };
    let d = db();
    let d = d.borrow();
    let mut out: Vec<Value> = d.ga("tweets").iter().filter(|t| visible(t)).filter(|t| {
        if in_view { return t.gi("guild") == gid; }
        if t.gb("guild") && !(circle == MINE && t.gi("uid") == uid) { return false; }
        match circle { WORLD => true, MINE => t.gi("uid") == uid, FRIENDS => following.contains(&t.gi("uid")), _ => false }
    }).cloned().collect();
    out.sort_by(|a, b| b.gi("t").cmp(&a.gi("t")));
    out
}

/// A new post: the poster sees it through 1934; followers get a badge.
fn announce(tw: &Value) {
    let uid = tw.gi("uid");
    if tw.gb("guild") {
        if let Some(s) = session_of(uid) { s.send(1934, json!({ "cricleType": MINE, "tweet": tweet_any(tw) })); }
        return;
    }
    let body = json!({ "cricleType": FRIENDS, "tweet": tweet_any(tw) });
    if let Some(s) = session_of(uid) { s.send(1934, body.clone()); }
    for f in fans_of(uid) { if let Some(s) = session_of(f) { s.send(1934, body.clone()); } }
}
/// An updated post: everyone online gets 1935.
fn update_any(any: Value, circle: i64, guild: i64) {
    for s in sessions() {
        let uid = s.user_id.get();
        if uid == 0 || (guild != 0 && guild_id_of(uid) != guild) { continue; }
        let mut seen = vec![];
        for c in [circle, WORLD, FRIENDS, MINE] {
            if seen.contains(&c) { continue; }
            seen.push(c);
            s.send(1935, json!({ "cricleType": c, "tweet": any.clone() }));
        }
    }
}
fn update(tw: &Value, circle: i64) { update_any(tweet_any(tw), circle, tw.gi("guild")); }

fn new_tweet(uid: i64, ty: i64, text: &str, extra: Value) -> Value {
    let d = db();
    let mut d = d.borrow_mut();
    let id = d.gi("nextId");
    d.put("nextId", id + 1);
    let mut tw = json!({ "id": id.to_string(), "type": ty, "uid": uid, "t": now_sec(), "text": text, "likes": [], "replys": [], "nextReply": 1 });
    if let Some(m) = extra.as_object() { for (k, v) in m { tw.put(k, v.clone()); } }
    let list = d.arr_mut("tweets");
    list.push(tw.clone());
    let cap = max_tweets();
    if list.len() > cap { let n = list.len() - cap; list.drain(0..n); }
    tw
}

fn count_post(p: &mut Value) {
    career_event(p, 11, 1);
    career_event(p, 41, 1);
    task_progress(p, 11, 1, &TaskEvent::default());
}

// ---- battles
fn side_of(uid: i64, team: &Value, avatar: &str) -> Value {
    let ai = uid == 0 && team.gb("isNPC");
    let cells: Vec<Value> = team.ga("cells").iter().map(|c| json!({ "rolecfgid": c.g("heroId"), "rolelv": c.g("lv"), "equipId": c.g("initItems").as_array().and_then(|a| a.first()).map(int).unwrap_or(0),
        "equipLv": if c.has("equipLv") { c.gi("equipLv") } else { 1 }, "talentId": c.gi("talent"), "skin": c.g("skin") })).collect();
    let mut s = json!({ "uid": if ai { team.gi("teamid") } else { uid }, "items": [], "lineup": cells });
    if ai {
        let nick = team.gt("nickname");
        let name = { let l = text(row("Cfg_Language_Json", &nick).g("en")); if l.is_empty() { nick } else { l } };
        s.put("name", name);
        s.put("avatar", avatar);
    }
    s
}
fn on_battle_end(info: &BattleEndInfo) {
    let humans: Vec<&crate::battle::EndTeam> = info.teams.iter().filter(|t| t.user_id != 0).collect();
    if humans.is_empty() { return; }
    let t = now_sec();
    let sides: Vec<Value> = info.teams.iter().map(|x| side_of(x.user_id, &x.team, &x.avatar)).collect();
    // the AI won: its NPC id
    let ai_win = if info.winner_id != 0 { None } else { info.teams.iter().position(|x| x.user_id == 0 && x.team.gt("teamid") == info.winner_team) };
    let winner = if info.winner_id != 0 { info.winner_id } else { ai_win.map(|i| sides[i].gi("uid")).unwrap_or(0) };
    {
        let d = db();
        let mut d = d.borrow_mut();
        d.obj_mut("battles").put(&info.battle_id, json!({ "t": t, "type": info.battle_type, "winner": winner, "sides": sides }));
        let old: Vec<String> = d.g("battles").as_object().map(|o| o.iter().filter(|(_, b)| b.gi("t") < t - BATTLE_DAYS * 86400).map(|(k, _)| k.clone()).collect()).unwrap_or_default();
        for k in old { if let Some(m) = d.obj_mut("battles").as_object_mut() { m.shift_remove(&k); } }
    }
    // a Circle challenge that turned into this battle: show the result on the post
    if is_friendly_type(info.battle_type) && humans.len() == 2 {
        let ids: Vec<i64> = humans.iter().map(|h| h.user_id).collect();
        let found = db().borrow().ga("tweets").iter().find(|x| x.gi("type") == DUEL && x.g("fight").is_object() && x.g("fight").gi("status") >= 2 && x.g("fight").gi("status") < 4
            && ids.contains(&x.g("fight").g("pub").gi("uid")) && ids.contains(&x.g("fight").g("rev").gi("uid"))).map(|x| x.gs("id").to_string());
        if let Some(id) = found {
            let team_of = |uid: i64| info.teams.iter().find(|x| x.user_id == uid).map(|x| x.team.clone()).unwrap_or(Value::Null);
            note_circle_win(info.winner_id);
            let updated = with_tweet(&id, |tw| {
                let (pu, ru) = (tw.g("fight").g("pub").gi("uid"), tw.g("fight").g("rev").gi("uid"));
                let f = tw.obj_mut("fight");
                f.put("status", 4);
                f.put("winner", info.winner_id);
                f.put("tvid", info.battle_id.as_str());
                f.put("pub", side_of(pu, &team_of(pu), ""));
                f.put("rev", side_of(ru, &team_of(ru), ""));
                tw.clone()
            });
            if let Some(tw) = updated { update(&tw, WORLD); }
        }
    }
    save();
}

/// Profile > Career, Circle: likes and replies received on the player's posts, card trades done, likes the player gave.
pub fn circle_stats_of(uid: i64) -> Value {
    let (mut likes, mut replys, mut given) = (0, 0, 0);
    let d = db();
    let d = d.borrow();
    for tw in d.ga("tweets") {
        if tw.gb("removed") { continue; }
        if tw.gi("uid") == uid {
            likes += tw.ga("likes").iter().filter(|x| int(x) != uid).count();
            replys += tw.ga("replys").iter().filter(|x| x.gi("uid") != uid).count();
        }
        if tw.ga("likes").iter().any(|x| int(x) == uid) { given += 1; }
    }
    if let Some(o) = d.go("official") { for v in o.values() { if v.ga("likes").iter().any(|x| int(x) == uid) { given += 1; } } }
    json!({ "likes": likes, "replys": replys, "swaps": d.g("swapCount").gi(&uid.to_string()), "given": given })
}

/// Profile > Career: a Circle challenge was won.
fn note_circle_win(winner_id: i64) {
    if winner_id == 0 { return; }
    let Some(mut p) = load_player(winner_id) else { return };
    pstats_of(&mut p).inc("tweetWin", 1.0);
    save_player(&p);
}

fn battle_fight(battle_id: &str, me: i64) -> Option<Value> {
    let b = db().borrow().g("battles").g(battle_id).clone();
    if b.is_null() { return None; }
    let mine = b.ga("sides").iter().position(|s| s.gi("uid") == me)?;
    let other = b.ga("sides").iter().enumerate().find(|(i, _)| *i != mine).map(|(_, s)| s.clone());
    let mut f = json!({ "pub": b.ga("sides")[mine].clone(), "winner": b.g("winner"), "tvid": battle_id, "status": 4, "battleType": b.g("type") });
    if let Some(o) = other { f.put("rev", o); }
    Some(f)
}

/// "Share to guild": a battle post on the guild board. '' = posted; 'no_battle'; 'already_shared'. The caller saves p.
pub fn share_battle_to_guild(p: &mut Value, gid: i64, battle_id: &str, fight: Option<&Value>, text: &str) -> String {
    let uid = p.gi("userId");
    let f = match fight { Some(f) => Some(f.clone()), None => battle_fight(battle_id, uid) };
    let Some(f) = f else { return "no_battle".into() };
    if gid == 0 { return "no_battle".into(); }
    let dup = db().borrow().ga("tweets").iter().any(|t| !t.gb("removed") && t.gi("guild") == gid && t.gi("uid") == uid && t.g("fight").gs("tvid") == f.gs("tvid"));
    if dup { return "already_shared".into(); }
    let tw = new_tweet(uid, BATTLE, text, json!({ "fight": f, "guild": gid }));
    run_guild_post_hooks(p);
    save();
    announce(&tw);
    String::new()
}

// ---- card trades
const SWAP_KEYS: [&str; 3] = ["friendCopperCardExchangeCount", "friendSilverCardExchangeCount", "friendGoldCardExchangeCount"];
/// Rarity of a card item: 1 bronze, 2 silver, 3 gold; 0 = not tradable.
fn rarity_of(item_id: i64) -> i64 {
    let it = row("Cfg_Item_Json", item_id);
    if it.is_null() { return 0; }
    match it.gi("itemType") {
        3 => { let h = row("Cfg_Hero_Json", it.gi("para1")); if !h.is_null() && h.gi("active") == 1 { h.gi("rare") } else { 0 } }
        5 => row("Cfg_Equip_Json", it.gi("para1")).gi("rare"),
        _ => 0,
    }
}
fn swap_num(rarity: i64) -> i64 {
    let v = global_ints("friendCardChangeNum").get((rarity - 1) as usize).copied().unwrap_or(0);
    if v != 0 { v } else { [6, 3, 1].get((rarity - 1) as usize).copied().unwrap_or(1) }
}
fn have(p: &Value, id: i64) -> i64 { p.ga("items").iter().find(|i| i.gi("itemid") == id).map(|i| i.gi("itemnum")).unwrap_or(0) }
fn open_offers(uid: i64) -> usize {
    let lim = now_sec();
    db().borrow().ga("tweets").iter().filter(|t| t.gi("type") == SWAP && t.gi("uid") == uid && !t.gb("removed") && t.g("swap").gi("status") == 0 && !t.g("swap").gb("expired")
        && t.gi("t") + swap_hours() * 3600 >= lim).count()
}
fn accept_limit() -> i64 { nz(gnum("friendCardChangeReceiveLimit"), 2) }
fn accept_cool(uid: i64) -> Value { json!({ "hour": 0, "what": "Card_Accept_Limit", "count": if daily_of(uid).gi("accepts") >= accept_limit() { 1 } else { 0 }, "nextTime": next_midnight() }) }
const ERR_TRADE_LIMIT: i64 = 160498;

pub fn cools_msg(uid: i64) -> Vec<Value> {
    let d = daily_of(uid);
    let mut v = vec![json!({ "hour": 0, "what": "Card_Swap_Limit", "count": open_offers(uid), "nextTime": next_midnight() })];
    for (i, what) in SWAP_KEYS.iter().enumerate() { v.push(json!({ "hour": 0, "what": what, "count": d.g("offers").gi(&(i + 1).to_string()), "nextTime": next_midnight() })); }
    v.push(accept_cool(uid));
    v
}
/// Player.swaps: my offers for the trade panel.
pub fn swaps_msg(uid: i64) -> Vec<Value> {
    let mine: Vec<Value> = db().borrow().ga("tweets").iter().filter(|t| t.gi("type") == SWAP && t.gi("uid") == uid && !t.gb("removed")).cloned().collect();
    let skip = mine.len().saturating_sub(20);
    mine.iter().skip(skip).map(swap_msg).collect()
}
/// Player.duels: my waiting Circle challenge, if any.
pub fn duels_msg(uid: i64) -> Vec<Value> {
    expire();
    let mine: Vec<Value> = db().borrow().ga("tweets").iter().filter(|t| t.gi("type") == DUEL && t.gi("uid") == uid && !t.gb("removed") && t.g("fight").gi("status") < 4).cloned().collect();
    mine.iter().map(|t| fight_msg(t, t.g("fight"))).collect()
}

fn bag_msg(p: &Value, item_id: i64, n: i64, total: i64) -> Value {
    json!({ "originAward": { "bagitem": { "itemid": item_id, "itemnum": n, "flashCard": 0 } }, "realAward": { "bagitem": { "itemid": item_id, "itemnum": total, "flashCard": frame_of(p, item_id) } } })
}

// ---- moderation (admin.rs)
pub fn list_tweets(user_id: i64) -> Vec<Value> {
    let mut mine: Vec<Value> = db().borrow().ga("tweets").iter().filter(|t| !t.gb("removed") && (user_id == 0 || t.gi("uid") == user_id)).cloned().collect();
    let skip = mine.len().saturating_sub(300);
    mine.drain(0..skip);
    mine.reverse();
    mine.iter().map(|t| json!({ "id": t.g("id"), "type": t.g("type"), "userId": t.g("uid"), "nickname": who(t.gi("uid")).g("nickName"), "time": t.g("t"), "text": t.g("text"), "likes": t.ga("likes").len(),
        "replys": t.ga("replys").iter().map(|r| json!({ "id": r.g("id"), "userId": r.g("uid"), "nickname": who(r.gi("uid")).g("nickName"), "time": r.g("t"), "text": r.g("text") })).collect::<Vec<_>>() })).collect()
}
pub fn remove_tweet(id: &str) -> bool {
    let Some(tw) = find_tweet(id) else { return false };
    if tw.gi("type") == SWAP && tw.g("swap").gi("status") == 0 { refund_offer(&tw); }
    with_tweet(id, |t| t.put("removed", true));
    save();
    for s in sessions() { if s.user_id.get() != 0 { for c in [FRIENDS, WORLD, MINE] { s.send(1936, json!({ "cricleType": c, "tweetId": id })); } } }
    true
}
pub fn remove_reply(tweet_id: &str, reply_id: &str) -> bool {
    let removed = {
        let d = db();
        let mut d = d.borrow_mut();
        let list: Option<&mut Value> = if d.ga("tweets").iter().any(|t| t.gs("id") == tweet_id && !t.gb("removed")) {
            d.arr_mut("tweets").iter_mut().find(|t| t.gs("id") == tweet_id)
        } else if tweet_id.starts_with('o') { d.obj_mut("official").get_mut(tweet_id) } else { None };
        match list {
            Some(st) => { let rs = st.arr_mut("replys"); match rs.iter().position(|r| r.gs("id") == reply_id) { Some(i) => { rs.remove(i); true } None => false } }
            None => false,
        }
    };
    if !removed { return false; }
    save();
    for s in sessions() { if s.user_id.get() != 0 { for c in [FRIENDS, WORLD, MINE, OFFICIAL] { s.send(1937, json!({ "tweetId": tweet_id, "replyId": reply_id, "cricleType": c })); } } }
    true
}

fn refund_offer(tw: &Value) -> Vec<Value> {
    let s = tw.g("swap").clone();
    with_tweet(tw.gs("id"), |t| { let sw = t.obj_mut("swap"); sw.put("status", 2); sw.put("expired", true); });
    let Some(mut p) = load_player(tw.gi("uid")) else { return vec![] };
    let msgs = grant_keep_gear(&mut p, &[ig(s.gi("outItem"), s.gi("num"))]);
    save_player(&p);
    msgs
}

/// Pays the publisher for completed offers and refunds expired ones (what 1942 "collect" did). Saves the player and the Circle.
fn settle_swaps(p: &mut Value) -> Value {
    let uid = p.gi("userId");
    let mut ids: Vec<String> = vec![];
    let mut items: Vec<Value> = vec![];
    let mut refunds: Vec<Value> = vec![];
    let mine: Vec<Value> = db().borrow().ga("tweets").iter().filter(|t| t.gi("type") == SWAP && t.gi("uid") == uid && !t.gb("removed")).cloned().collect();
    for tw in mine {
        let sw = tw.g("swap");
        if sw.gi("status") == 1 {
            items.extend(grant_keep_gear(p, &[ig(sw.gi("inItem"), in_num_of(sw))]));
            with_tweet(tw.gs("id"), |t| t.obj_mut("swap").put("status", 2));
            db().borrow_mut().obj_mut("swapCount").inc(&uid.to_string(), 1.0);
            ids.push(tw.gs("id").to_string());
        } else if sw.gi("status") == 0 && !sw.gb("expired") && tw.gi("t") + swap_hours() * 3600 < now_sec() {
            refunds.extend(grant_keep_gear(p, &[ig(sw.gi("outItem"), sw.gi("num"))]));
            with_tweet(tw.gs("id"), |t| { let s = t.obj_mut("swap"); s.put("status", 2); s.put("expired", true); });
            ids.push(tw.gs("id").to_string());
        }
    }
    if !ids.is_empty() {
        save_player(p);
        save();
        event("trade-settled", uid, json!({ "tweetIds": ids }));
    }
    json!({ "items": items, "tweetId": ids.join(";"), "cardSwapCount": db().borrow().g("swapCount").gi(&uid.to_string()), "notChangedItems": refunds })
}
/// Settles an online player's trades and pushes the result unless they are in a battle.
fn settle_and_push(uid: i64) {
    let Some(s) = session_of(uid) else { return };
    if active_battle(uid) { return; }
    let Some(mut p) = load_player(uid) else { return };
    let body = settle_swaps(&mut p);
    if !body.gs("tweetId").is_empty() { s.send(1942, body); }
}
/// Login: settled into the save before the Player message is built.
pub fn settle_swaps_at_login(p: &mut Value) { settle_swaps(p); }

/// Today's offer counts from the posts themselves (cancel fixes of 2026-12-06).
pub fn recount_today_offers() -> i64 {
    let day = today();
    let mut fixed = 0;
    let d = db();
    let mut d = d.borrow_mut();
    let tweets: Vec<Value> = d.ga("tweets").to_vec();
    let uids: Vec<String> = d.g("daily").as_object().map(|o| o.keys().cloned().collect()).unwrap_or_default();
    for uid in uids {
        let rec = d.g("daily").g(&uid).clone();
        if rec.gs("day") != day { continue; }
        let mut counts: HashMap<String, i64> = HashMap::new();
        for tw in &tweets {
            if tw.gi("type") != SWAP || tw.gt("uid") != uid || iso_of_ms(tw.gi("t") * 1000)[..10] != day { continue; }
            if tw.gb("removed") && tw.g("swap").gi("status") == 2 { continue; }
            *counts.entry(tw.g("swap").gt("rarity")).or_insert(0) += 1;
        }
        let keys: Vec<String> = rec.g("offers").as_object().map(|o| o.keys().cloned().collect()).unwrap_or_default();
        for r in keys {
            let have = rec.g("offers").gi(&r);
            let want = counts.get(&r).copied().unwrap_or(0);
            if have > want { d.obj_mut("daily").obj_mut(&uid).obj_mut("offers").put(&r, want); fixed += 1; }
        }
    }
    drop(d);
    if fixed != 0 { save(); }
    fixed
}

fn tid(req: &Value) -> String { req.gt("tweetId") }

pub fn register() {
    add_battle_end_hook(on_battle_end);
    let fixed = recount_today_offers();
    if fixed != 0 { winfo!("circle: {fixed} daily trade-offer count(s) given back (offers cancelled before the 1943 fix)"); }

    on(1933, |s, req, hdr| {
        if req.gi("page") == 0 { settle_and_push(s.user_id.get()); } // the Circle opens
        let page = req.gi("page").max(0) as usize;
        let circle = req.gi("cricleType");
        if circle == OFFICIAL {
            let all = official_posts();
            let tweets: Vec<Value> = all.iter().skip(page * PAGE).take(PAGE).map(official_any).collect();
            return s.reply(1933, json!({ "page": page, "count": all.len(), "cricleType": circle, "tweets": tweets }), hdr);
        }
        let list = feed(s.user_id.get(), circle);
        let tweets: Vec<Value> = list.iter().skip(page * PAGE).take(PAGE).map(tweet_any).collect();
        s.reply(1933, json!({ "page": page, "count": list.len(), "cricleType": circle, "tweets": tweets }), hdr);
    });

    on(1931, |s, req, hdr| {
        let uid = s.user_id.get();
        let ty = req.gi("tweetType");
        let text = clean_value(req.g("tweet"), max_text());
        let p = load_player(uid);
        let fail = |code: i64| s.send_with(1931, json!({}), SendOpts::err(hdr, code));
        let Some(mut p) = p.filter(|_| (ty == TEXT || ty == BATTLE) && !(ty == TEXT && text.is_empty())) else { return fail(1) };
        let rd = REDIRECTS.with(|m| m.borrow_mut().remove(&uid));
        if let Some((gid, until)) = rd {
            if ty == BATTLE && until >= now_ms() { // to the guild board
                let err = share_battle_to_guild(&mut p, gid, &req.gt("battleId"), None, &text);
                if !err.is_empty() { s.send(9137, json!({ "err": err })); return; }
                save_player(&p);
                return s.reply(1931, json!({}), hdr);
            }
        }
        if daily_of(uid).gi("posts") >= daily_posts() || too_soon(uid, "post", 10_000) { return fail(2); }
        let mut fight = None;
        if ty == BATTLE { fight = battle_fight(&req.gt("battleId"), uid); if fight.is_none() { return fail(3); } }
        with_daily(uid, |d| { d.inc("posts", 1.0); });
        let gid = if in_guild_view(uid) { guild_id_of(uid) } else { 0 };
        let mut extra = json!({});
        if let Some(f) = fight { extra.put("fight", f); }
        if gid != 0 { extra.put("guild", gid); }
        let tw = new_tweet(uid, ty, &text, extra);
        if gid != 0 { run_guild_post_hooks(&mut p); }
        count_post(&mut p);
        if ty == BATTLE { task_progress(&mut p, 25, 1, &TaskEvent::default()); } // share N battle replays
        save_player(&p);
        save();
        event("circle-post", uid, json!({ "tweetId": tw.g("id"), "type": ty, "text": text }));
        s.reply(1931, json!({}), hdr);
        announce(&tw);
    });

    on(1932, |s, req, hdr| {
        let uid = s.user_id.get();
        let id = tid(req);
        let text = clean_value(req.g("content"), max_text());
        let official = official_posts().into_iter().find(|o| o.gs("id") == id);
        let circle = req.gi("cricleType");
        let exists = official.is_some() || find_tweet(&id).is_some();
        if !exists || text.is_empty() || too_soon(uid, "reply", 3000) { return s.send_with(1932, json!({ "tweetId": id, "circleType": circle }), SendOpts::err(hdr, 1)); }
        let at_id = req.gi("atId");
        let at_name = if at_id != 0 { shown_name(at_id, &load_player(at_id).map(|p| p.gt("nickname")).unwrap_or_default(), None) } else { String::new() };
        let apply = |st: &mut Value| {
            if st.ga("replys").len() >= max_replies() { st.arr_mut("replys").remove(0); }
            let rid = st.gi("nextReply").max(1);
            st.put("nextReply", rid + 1);
            let reply = json!({ "id": rid.to_string(), "t": now_sec(), "uid": uid, "text": text, "atId": at_id, "atName": at_name });
            st.arr_mut("replys").push(reply.clone());
            reply
        };
        let reply = {
            let d = db();
            let mut d = d.borrow_mut();
            if official.is_some() { official_state(&id); apply(d.obj_mut("official").obj_mut(&id)) }
            else { apply(d.arr_mut("tweets").iter_mut().find(|t| t.gs("id") == id).unwrap()) }
        };
        save();
        event("circle-comment", uid, json!({ "tweetId": id, "replyId": reply.g("id"), "text": text }));
        // response first: OnRsp1932 redraws the post from the loaded data; the 1935 after it brings the new comment
        s.reply(1932, json!({ "tweetId": id, "circleType": circle }), hdr);
        match official { Some(o) => update_any(official_any(&o), circle, 0), None => if let Some(tw) = find_tweet(&id) { update(&tw, circle); } }
    });

    on(1939, |s, req, hdr| {
        let uid = s.user_id.get();
        let id = tid(req);
        let official = official_posts().into_iter().find(|o| o.gs("id") == id);
        let circle = req.gi("cricleType");
        let reply_body = json!({ "userId": req.gi("userId"), "tweetId": id, "cricleType": circle });
        let exists = official.is_some() || find_tweet(&id).is_some();
        if !exists { return s.send_with(1939, reply_body, SendOpts::err(hdr, 1)); }
        let fresh = {
            let d = db();
            let mut d = d.borrow_mut();
            let st: &mut Value = if official.is_some() { official_state(&id); d.obj_mut("official").obj_mut(&id) } else { d.arr_mut("tweets").iter_mut().find(|t| t.gs("id") == id).unwrap() };
            if st.ga("likes").iter().any(|x| int(x) == uid) { false } else { st.arr_mut("likes").push(json!(uid)); true }
        };
        if fresh {
            save();
            // "Give N likes" (conType 24): every like counts, on any post
            if let Some(mut me) = load_player(uid) { task_progress(&mut me, 24, 1, &TaskEvent::default()); save_player(&me); }
        }
        s.reply(1939, reply_body, hdr);
        if fresh { match official { Some(o) => update_any(official_any(&o), circle, 0), None => if let Some(tw) = find_tweet(&id) { update(&tw, circle); } } }
    });

    on(1936, |s, req, hdr| {
        let id = tid(req);
        let circle = req.gi("cricleType");
        let Some(tw) = find_tweet(&id).filter(|t| t.gi("uid") == s.user_id.get()) else {
            return s.send_with(1936, json!({ "cricleType": circle, "tweetId": id }), SendOpts::err(hdr, 1));
        };
        if tw.gi("type") == SWAP && tw.g("swap").gi("status") == 0 { refund_offer(&tw); }
        with_tweet(&id, |t| t.put("removed", true));
        save();
        s.reply(1936, json!({ "cricleType": circle, "tweetId": id }), hdr);
    });

    on(1937, |s, req, hdr| {
        let uid = s.user_id.get();
        let id = tid(req);
        let rid = req.gt("replyId");
        let circle = req.gi("cricleType");
        let body = json!({ "tweetId": id, "replyId": rid, "cricleType": circle });
        let tw = find_tweet(&id);
        let is_official = tw.is_none() && official_posts().iter().any(|o| o.gs("id") == id);
        let done = {
            let d = db();
            let mut d = d.borrow_mut();
            let st: Option<&mut Value> = if tw.is_some() { d.arr_mut("tweets").iter_mut().find(|t| t.gs("id") == id) } else if is_official { official_state(&id); Some(d.obj_mut("official").obj_mut(&id)) } else { None };
            match st {
                Some(st) => {
                    let owner = if tw.is_some() { st.gi("uid") } else { 0 };
                    let rs = st.arr_mut("replys");
                    match rs.iter().position(|x| x.gs("id") == rid) {
                        Some(i) if rs[i].gi("uid") == uid || owner == uid => { rs.remove(i); true }
                        _ => false,
                    }
                }
                None => false,
            }
        };
        if !done { return s.send_with(1937, body, SendOpts::err(hdr, 1)); }
        save();
        s.reply(1937, body, hdr);
    });

    on(1938, |s, req, hdr| {
        let tvid = req.gt("battleId");
        let tw = db().borrow().ga("tweets").iter().find(|t| t.g("fight").gs("tvid") == tvid && !t.gb("removed")).cloned();
        let f = tw.as_ref().map(|t| t.g("fight").clone()).or_else(|| battle_fight(&tvid, req.gi("userId")));
        let Some(f) = f else { return s.send_with(1938, json!({}), SendOpts::err(hdr, 1)) };
        let tw = tw.unwrap_or_else(|| json!({ "id": "", "t": db().borrow().g("battles").g(&tvid).gi("t"), "uid": f.g("pub").g("uid"), "text": "", "likes": [], "replys": [], "type": BATTLE }));
        s.reply(1938, json!({ "fightInfo": fight_msg(&tw, &f) }), hdr);
    });

    // ---- trades
    on(1940, |s, req, hdr| {
        let uid = s.user_id.get();
        let (out, inn) = (req.gi("swapOutItemId"), req.gi("swapInItemId"));
        let p = load_player(uid);
        let rarity = rarity_of(out);
        let fail = |code: i64| s.send_with(1940, json!({ "items": [] }), SendOpts::err(hdr, code));
        let Some(mut p) = p.filter(|_| rarity != 0 && out != inn && rarity_of(inn) != 0) else { return fail(1) };
        let n = swap_num(rarity);
        let in_n = swap_num(rarity_of(inn));
        let d = daily_of(uid);
        let limit = nz(gnum(SWAP_KEYS[(rarity - 1) as usize]), 1);
        if open_offers(uid) as i64 >= nz(gnum("friendCardChangeSendLimit"), 1) || d.g("offers").gi(&rarity.to_string()) >= limit { return fail(ERR_TRADE_LIMIT); }
        if have(&p, out) < n { return fail(3); }
        let left = add_item(&mut p, out, -n);
        save_player(&p);
        with_daily(uid, |d| { d.obj_mut("offers").inc(&rarity.to_string(), 1.0); });
        let tw = new_tweet(uid, SWAP, "", json!({ "swap": { "outItem": out, "inItem": inn, "num": n, "inNum": in_n, "rarity": rarity, "status": 0, "reviewerId": 0 } }));
        save();
        event("trade-offer", uid, json!({ "tweetId": tw.g("id"), "out": out, "in": inn, "num": n, "inNum": in_n }));
        s.reply(1940, json!({ "items": [bag_msg(&p, out, n, left)], "info": swap_msg(&tw) }), hdr);
        announce(&tw);
        let cools = cools_msg(uid);
        s.send(1944, json!({ "swapCool": cools[0] }));
        for c in cools.iter().skip(1) { s.send(1944, json!({ "swapCool": c })); }
    });

    on(1941, |s, req, hdr| {
        let uid = s.user_id.get();
        let id = tid(req);
        let tw = find_tweet(&id);
        let p = load_player(uid);
        let count = || db().borrow().g("swapCount").gi(&uid.to_string());
        let fail = |code: i64| s.send_with(1941, json!({ "items1": [], "items2": [], "cardSwapCount": count(), "tweetId": id }), SendOpts::err(hdr, code));
        let (Some(mut p), Some(tw)) = (p, tw) else { return fail(1) };
        if tw.gi("type") != SWAP || !visible(&tw) || tw.gi("uid") == uid { return fail(1); }
        let sw = tw.g("swap").clone();
        if daily_of(uid).gi("accepts") >= accept_limit() { return fail(ERR_TRADE_LIMIT); }
        if have(&p, sw.gi("inItem")) < in_num_of(&sw) { return fail(3); }
        // only cards the player has unlocked can be received
        if !p.ga("items").iter().any(|i| i.gi("itemid") == sw.gi("outItem")) { return fail(4); }
        let left = add_item(&mut p, sw.gi("inItem"), -in_num_of(&sw));
        let got = grant_keep_gear(&mut p, &[ig(sw.gi("outItem"), sw.gi("num"))]);
        task_progress(&mut p, 16, 1, &TaskEvent::default()); // trade cards in the Circle N times: the accepter ...
        if let Some(mut poster) = load_player(tw.gi("uid")) { task_progress(&mut poster, 16, 1, &TaskEvent::default()); save_player(&poster); } // ... and the poster
        save_player(&p);
        with_daily(uid, |d| { d.inc("accepts", 1.0); });
        with_tweet(&id, |t| { let s2 = t.obj_mut("swap"); s2.put("status", 1); s2.put("reviewerId", uid); });
        db().borrow_mut().obj_mut("swapCount").inc(&uid.to_string(), 1.0);
        save();
        event("trade", uid, json!({ "tweetId": id, "from": tw.g("uid"), "gave": sw.g("inItem"), "got": sw.g("outItem"), "num": sw.g("num"), "inNum": in_num_of(&sw) }));
        let mut items1 = vec![bag_msg(&p, sw.gi("inItem"), in_num_of(&sw), left)];
        items1.extend(got.clone());
        s.reply(1941, json!({ "items1": items1, "items2": got, "cardSwapCount": count(), "tweetId": id }), hdr);
        s.send(1944, json!({ "swapCool": accept_cool(uid) }));
        let fresh = tweet_by(&id).unwrap_or(tw.clone());
        if let Some(ps) = session_of(tw.gi("uid")) { ps.send(1935, json!({ "cricleType": MINE, "tweet": tweet_any(&fresh) })); }
        for x in sessions() { if x.user_id.get() != 0 && x.user_id.get() != tw.gi("uid") { x.send(1936, json!({ "cricleType": WORLD, "tweetId": id })); } }
        settle_and_push(tw.gi("uid")); // the publisher is paid now
    });

    on(1942, |s, _req, hdr| {
        let Some(mut p) = load_player(s.user_id.get()) else { return s.send_with(1942, json!({}), SendOpts::err(hdr, 1)) };
        let body = settle_swaps(&mut p);
        s.reply(1942, body, hdr);
    });

    on(1943, |s, req, hdr| {
        let uid = s.user_id.get();
        let id = tid(req);
        let Some(tw) = find_tweet(&id).filter(|t| t.gi("type") == SWAP && t.gi("uid") == uid && t.g("swap").gi("status") == 0) else {
            return s.send_with(1943, json!({ "tweetId": id, "items": [] }), SendOpts::err(hdr, 1));
        };
        let items = refund_offer(&tw);
        with_tweet(&id, |t| t.put("removed", true));
        // A cancelled offer gives back today's slot for its rarity
        let rarity = tw.g("swap").gt("rarity");
        let posted_today = iso_of_ms(tw.gi("t") * 1000)[..10] == today();
        with_daily(uid, |d| { if posted_today && d.g("offers").gi(&rarity) > 0 { d.obj_mut("offers").inc(&rarity, -1.0); } });
        save();
        s.reply(1943, json!({ "tweetId": id, "items": items }), hdr);
        for c in cools_msg(uid) { s.send(1944, json!({ "swapCool": c })); }
    });

    // ---- Circle challenges (friendly-match posts)
    on(1950, |s, req, hdr| {
        let uid = s.user_id.get();
        let p = load_player(uid);
        let fail = || s.send_with(1950, json!({ "status": req.gi("status"), "time": 0, "tweetId": "" }), SendOpts::err(hdr, 1));
        let Some(p) = p else { return fail() };
        if req.gi("status") == 2 {
            {
                let d = db();
                let mut d = d.borrow_mut();
                for tw in d.arr_mut("tweets").iter_mut() { if tw.gi("type") == DUEL && tw.gi("uid") == uid && !tw.gb("removed") && tw.g("fight").gi("status") == 1 { tw.put("removed", true); } }
            }
            save();
            return s.reply(1950, json!({ "status": 2, "time": 0, "tweetId": tid(req) }), hdr);
        }
        let bt = nz(req.gi("batteType"), 3);
        expire();
        if !is_friendly_type(bt) || !duels_msg(uid).is_empty() || daily_of(uid).gi("duels") >= daily_duels() || too_soon(uid, "duel", 5000) { return fail(); }
        with_daily(uid, |d| { d.inc("duels", 1.0); });
        let lineups = p.ga("lineups");
        let lineup = lineups.iter().find(|l| l.gi("used") == 1 && l.gi("itype") == 1).or(lineups.first()).cloned().unwrap_or(Value::Null);
        let members: Vec<Value> = lineup.ga("members").iter().map(|m| {
            let role = p.ga("roles").iter().find(|x| x.gs("roleuid") == m.gs("roleuid"));
            let equip_lv = p.ga("equips").iter().find(|e| e.gi("equipId") == m.gi("equipId")).map(|e| e.gi("equipLv")).unwrap_or(1);
            json!({ "rolecfgid": role.map(|r| r.gi("rolecfgid")).unwrap_or(0), "rolelv": role.map(|r| r.gi("rolelv")).unwrap_or(1), "equipId": m.g("equipId"), "equipLv": equip_lv,
                "talentId": m.g("talentId"), "skin": role.map(|r| r.gi("skin")).unwrap_or(0) })
        }).collect();
        let side = json!({ "uid": uid, "items": lineup.g("itemsid"), "lineup": members });
        let tw = new_tweet(uid, DUEL, &clean_value(req.g("content"), max_text()), json!({ "fight": { "pub": side, "winner": 0, "tvid": "", "status": 1, "battleType": bt } }));
        save();
        s.reply(1950, json!({ "status": 1, "time": tw.gi("t") + duel_secs(), "tweetId": tw.g("id") }), hdr);
        announce(&tw);
    });

    on(1951, |s, req, hdr| {
        let uid = s.user_id.get();
        let id = tid(req);
        expire();
        let tw = find_tweet(&id);
        let ok = tw.as_ref().map(|tw| tw.gi("type") == DUEL && tw.g("fight").is_object() && tw.g("fight").gi("status") == 1 && tw.gi("uid") != uid && session_of(tw.gi("uid")).is_some()).unwrap_or(false);
        if !ok { return s.send_with(1951, json!({ "tweetId": id }), SendOpts::err(hdr, 1)); }
        let tw = tw.unwrap();
        if !match_from_duel(tw.gi("uid"), uid, tw.g("fight").gi("battleType")) { return s.send_with(1951, json!({ "tweetId": id }), SendOpts::err(hdr, 2)); }
        let updated = with_tweet(&id, |t| { let f = t.obj_mut("fight"); f.put("status", 2); f.put("rev", json!({ "uid": uid, "lineup": [], "items": [] })); t.clone() });
        save();
        s.reply(1951, json!({ "tweetId": id }), hdr);
        if let Some(t) = updated { update(&t, WORLD); }
    });

    on(1955, |s, req, hdr| {
        let id = tid(req);
        if let Some(tw) = find_tweet(&id) {
            if tw.gi("type") == DUEL && tw.gi("uid") == s.user_id.get() && tw.g("fight").gi("status") == 1 {
                with_tweet(&id, |t| t.put("removed", true));
                save();
            }
        }
        s.reply(1955, json!({ "tweetId": id }), hdr);
    });
}
