//! Lobby requests the home scene sends right after login: talents (1620-1622), decks (1201/1202), profile card (1608), user info (1617).
use crate::arena::{arena_of, profile_arena_records, PEAK, RANKED, STANDARD};
use crate::battle::tv_looks;
use crate::cards::{cards_of, profile_cards_msg};
use crate::career::achievement_msg;
use crate::cfg::{global_ints, row, rows, rows_shared};
use crate::circle::circle_stats_of;
use crate::comments::comment_stats_of;
use crate::game::{on, SendOpts, Session};
use crate::jx::*;
use crate::names::shown_name;
use crate::players::{add_item, equips_of, favourite_card_of, load_player, roles_of, save_player, talents_of};
use crate::proto::with_defaults;
use crate::pstats::pstats_of;
use crate::social::{follows, profile_social, record_visit};
use crate::util::*;
use serde_json::{json, Value};
use std::cell::RefCell;

thread_local! { static PROFILE_HOOKS: RefCell<Vec<fn(i64, i64)>> = RefCell::new(vec![]); }
/// Called after a profile answer (1608): viewer, profile owner (guild badge).
pub fn add_profile_hook(h: fn(i64, i64)) { PROFILE_HOOKS.with(|x| x.borrow_mut().push(h)); }

/// Battle log entries from before 2026-12-08 have no talents and card frames: from the replay.
fn with_talents(mut r: Value) -> Value {
    let missing = r.ga("lineups").iter().any(|l| !l.has("heroTalents"));
    if missing {
        let found = tv_looks(&r.gt("tvid"));
        if let Some(ls) = r.get_mut("lineups").and_then(|l| l.as_array_mut()) {
            for l in ls.iter_mut() {
                if l.has("heroTalents") { continue; }
                let k = l.gt("userId");
                l.put("heroTalents", found.g(&k).g("talents").clone());
                let n = l.ga("roleIds").len();
                let mut skins: Vec<Value> = l.ga("skins").iter().take(n).cloned().collect();
                skins.extend(found.g(&k).ga("frames").iter().cloned());
                l.put("skins", skins);
            }
        }
    }
    r
}

fn talent_msg(role: &Value, id: i64) -> Value {
    talents_of(role).into_iter().find(|t| t.gi("talentId") == id).unwrap_or(json!({ "talentId": id, "state": 0, "forget": 0 }))
}
fn find_role(p: &Value, rolecfgid: i64) -> Option<usize> { p.ga("roles").iter().position(|r| r.gi("rolecfgid") == rolecfgid) }

/// Profile > Career (UIProfileCareerDataView).
fn career_data(p: &mut Value) -> Value {
    let item_type = |id: i64| row("Cfg_Item_Json", id).gi("itemType");
    let of_type = |p: &Value, t: i64| p.ga("items").iter().filter(|i| i.gi("itemnum") > 0 && item_type(i.gi("itemid")) == t).count();
    let a_streak = arena_of(p).g("modes").g("5").gi("streak");
    let st = pstats_of(p).clone();
    let uid = p.gi("userId");
    let circle = circle_stats_of(uid);
    let (c_recv, c_given) = comment_stats_of(uid);
    let summons = p.g("career").g("counters").gi("12");
    let talents: usize = p.ga("roles").iter().map(|r| r.ga("talents").len()).sum();
    json!({
        "battleData": st.g("recent"),
        "battleStats": { "onlineTime": st.g("minutes"), "oneLiveWinCount": st.g("oneLive"), "allLiveWinCount": st.g("allLive"), "winningStreak": st.g("streak"),
            "maxWinningStreak": st.gi("maxStreak").max(a_streak), "killRoles": st.g("kills"), "useAces": st.g("ex"), "useCards": st.g("cards"), "magic": st.g("mana"),
            "damage": st.g("dam"), "shield": st.g("obs"), "heal": st.g("heal") },
        "collectionStats": { "gold": st.g("gold"), "diamond": st.g("crystals"), "rainbow": st.g("plumes"), "callCount": summons, "itemTypeVal": [
            p.ga("roles").len(), p.ga("equips").len(), of_type(p, 6), of_type(p, 8), of_type(p, 17), of_type(p, 18), of_type(p, 14), of_type(p, 16), of_type(p, 10), of_type(p, 15), talents ] },
        "socialStats": { "friendBattleWinCount": st.g("friendWin"), "friendBattleLockCount": st.g("friendWatch"), "pwdBattleWinCount": st.g("pwdWin"),
            "pwdBattleLockCount": st.g("pwdWatch"), "tweetBattleWinCount": st.g("tweetWin"), "tweetBattleLockCount": st.g("tweetWatch"),
            "tweetLikes": circle.g("likes"), "tweetReplys": circle.g("replys"), "cardSwapCount": circle.g("swaps"), "cardReplyLikes": c_recv,
            "giveLikes": st.gi("likesGiven") + circle.gi("given") + c_given },
    })
}

pub fn register() {
    // request1618 {stepId}: UI funnel step, analytics only. Empty ack.
    on(1618, |s, _req, hdr| s.reply(1618, json!({}), hdr));
    // request1617 {userId[]}: online/activity state of players. One response1617 per user.
    on(1617, |s, req, hdr| {
        for id in req.ga("userId") {
            let id = int(id);
            let p = load_player(id);
            let nick = p.as_ref().map(|p| shown_name(p.gi("userId"), &p.gt("nickname"), Some(p))).unwrap_or_default();
            s.reply(1617, json!({ "userId": id, "nickname": nick, "attention": follows(s.user_id.get(), id), "activeState": if p.is_some() { 1 } else { 0 } }), hdr);
        }
    });

    // Talents: 1620 unlock, 1621 use, 1622 forget.
    fn talent_req(s: &Session, req: &Value) -> (Option<Value>, Option<usize>, Value, bool, i64, i64) {
        let rolecfgid = req.gi("rolecfgid");
        let talent_id = req.gi("talentId");
        let p = load_player(s.user_id.get());
        let role = p.as_ref().and_then(|p| find_role(p, rolecfgid));
        let cfg = row("Cfg_HeroTalent_Json", talent_id);
        let ok = p.is_some() && role.is_some() && !cfg.is_null() && cfg.gi("heroId") == rolecfgid;
        (p, role, cfg, ok, talent_id, rolecfgid)
    }
    on(1620, |s, req, hdr| {
        let (p, role, _cfg, ok, talent_id, rolecfgid) = talent_req(s, req);
        let fail = |code: i64, t: Value| s.send_with(1620, json!({ "rolecfgid": rolecfgid, "talent": t }), SendOpts::err(hdr, code));
        let (Some(mut p), Some(ri)) = (p, role) else { return fail(1, json!({ "talentId": talent_id, "state": 0, "forget": 0 })) };
        if !ok || p.ga("roles")[ri].ga("talents").iter().any(|x| int(x) == talent_id) { return fail(1, json!({ "talentId": talent_id, "state": 0, "forget": 0 })); }
        let hero = row("Cfg_Hero_Json", rolecfgid);
        let stone = hero.gi("talentStoneConsume");
        let n = p.ga("roles")[ri].ga("talents").len() as i64 + 1;
        let consume = rows_shared("Cfg_HeroTalentConsume_Json");
        let crow = consume.iter().find(|x| x.gi("count") == n).or(consume.iter().last()).map(|x| (**x).clone()).unwrap_or(Value::Null);
        let rare = { let r = hero.gi("rare"); if r != 0 { r } else { 1 } };
        let cost = crow.gi(if rare >= 3 { "goldCardConsume" } else if rare == 2 { "silverCardConsume" } else { "bronzeCardConsume" });
        let have = p.ga("items").iter().find(|x| x.gi("itemid") == stone).map(|x| x.gi("itemnum")).unwrap_or(0);
        if have < cost { return fail(2, talent_msg(&p.ga("roles")[ri], talent_id)); }
        let left = add_item(&mut p, stone, -cost);
        p.arr_mut("roles")[ri].arr_mut("talents").push(json!(talent_id));
        save_player(&p);
        s.reply(1620, json!({ "rolecfgid": rolecfgid, "talent": talent_msg(&p.ga("roles")[ri], talent_id),
            "cost": { "originAward": { "bagitem": { "itemid": stone, "itemnum": cost, "flashCard": 0 } }, "realAward": { "bagitem": { "itemid": stone, "itemnum": left, "flashCard": 0 } } } }), hdr);
    });
    on(1621, |s, req, hdr| {
        let (p, role, _cfg, ok, talent_id, rolecfgid) = talent_req(s, req);
        let fail = || s.send_with(1621, json!({ "rolecfgid": rolecfgid, "talent": { "talentId": talent_id, "state": 0, "forget": 0 } }), SendOpts::err(hdr, 1));
        let (Some(mut p), Some(ri)) = (p, role) else { return fail() };
        if !ok || !p.ga("roles")[ri].ga("talents").iter().any(|x| int(x) == talent_id) { return fail(); }
        let r = &mut p.arr_mut("roles")[ri];
        // using the active one again takes it off
        if r.has("talentInUse") && r.gi("talentInUse") == talent_id { if let Some(m) = r.as_object_mut() { m.shift_remove("talentInUse"); } } else { r.put("talentInUse", talent_id); }
        save_player(&p);
        s.reply(1621, json!({ "rolecfgid": rolecfgid, "talent": talent_msg(&p.ga("roles")[ri], talent_id) }), hdr);
    });
    on(1622, |s, req, hdr| {
        let (p, role, cfg, ok, talent_id, rolecfgid) = talent_req(s, req);
        let now = now_sec() as f64;
        let in_window = ok && now >= cfg.gf("talentForgetStart") && now <= cfg.gf("talentForgetEnd");
        let (Some(mut p), Some(ri)) = (p, role) else {
            return s.send_with(1622, json!({ "rolecfgid": rolecfgid, "talent": { "talentId": talent_id, "state": 0, "forget": 0 } }), SendOpts::err(hdr, 1));
        };
        if !ok || !in_window || !p.ga("roles")[ri].ga("talents").iter().any(|x| int(x) == talent_id) {
            return s.send_with(1622, json!({ "rolecfgid": rolecfgid, "talent": if ok { talent_msg(&p.ga("roles")[ri], talent_id) } else { json!({ "talentId": talent_id, "state": 0, "forget": 0 }) } }), SendOpts::err(hdr, 1));
        }
        let r = &mut p.arr_mut("roles")[ri];
        r.arr_mut("talents").retain(|x| int(x) != talent_id);
        if r.has("talentInUse") && r.gi("talentInUse") == talent_id { if let Some(m) = r.as_object_mut() { m.shift_remove("talentInUse"); } }
        save_player(&p);
        s.reply(1622, json!({ "rolecfgid": rolecfgid, "talent": talent_msg(&p.ga("roles")[ri], talent_id) }), hdr);
    });

    // request1202 {cardUid, talentId}: a talent was forgotten (1622); take it out of every saved lineup (no response).
    on(1202, |s, req, _hdr| {
        let Some(mut p) = load_player(s.user_id.get()) else { return };
        let talent = req.gi("talentId");
        let uid = req.gt("cardUid");
        for l in p.arr_mut("lineups").iter_mut() {
            for m in l.arr_mut("members").iter_mut() { if m.gs("roleuid") == uid && m.gi("talentId") == talent { m.put("talentId", 0); } }
        }
        save_player(&p);
    });

    // request1201 {linedata}: save a lineup.
    on(1201, |s, req, hdr| {
        let l = req.g("linedata").clone();
        let fail = || s.send_with(1201, json!({ "linedata": l }), SendOpts::err(hdr, 1));
        let Some(mut p) = load_player(s.user_id.get()) else { return fail() };
        let members: Vec<Value> = l.ga("members").iter().map(|m| json!({ "roleuid": m.gt("roleuid"), "equipId": m.gi("equipId"), "talentId": m.gi("talentId") })).collect();
        // limits: 4 heroes, 2 battle items (owned or starting ones), a short name, at most 20 saved decks
        let items: Vec<i64> = l.ga("itemsid").iter().map(int).collect();
        let start = global_ints("initBattleItem");
        if members.len() > 4 || items.len() > 2 || l.gt("name").encode_utf16().count() > 40 { return fail(); }
        if items.iter().any(|id| *id != 0 && !start.contains(id) && !p.ga("items").iter().any(|i| i.gi("itemid") == *id && i.gi("itemnum") > 0)) { return fail(); }
        if p.ga("lineups").len() >= 20 && !p.ga("lineups").iter().any(|x| x.gi("itype") == l.gi("itype") && x.gi("lineupId") == l.gi("lineupId")) { return fail(); }
        for m in &members {
            let Some(role) = p.ga("roles").iter().find(|r| r.gs("roleuid") == m.gs("roleuid")) else { return fail() };
            if m.gi("equipId") != 0 && !p.ga("equips").iter().any(|e| e.gi("equipId") == m.gi("equipId")) { return fail(); }
            if m.gi("talentId") != 0 && !role.ga("talents").iter().any(|x| int(x) == m.gi("talentId")) { return fail(); }
        }
        let rec = json!({ "itype": l.gi("itype"), "lineupId": l.gi("lineupId"), "used": l.gi("used"), "name": l.gt("name"), "members": members, "itemsid": items });
        let lineups = p.arr_mut("lineups");
        match lineups.iter().position(|x| x.gi("itype") == rec.gi("itype") && x.gi("lineupId") == rec.gi("lineupId")) {
            Some(i) => lineups[i] = rec.clone(),
            None => lineups.push(rec.clone()),
        }
        if rec.gi("used") != 0 {
            for x in lineups.iter_mut() { if x.gi("itype") == rec.gi("itype") && !(x.gi("lineupId") == rec.gi("lineupId")) { x.put("used", 0); } }
        }
        if rec.gi("used") != 0 && rec.gi("itype") == 1 {
            for m in rec.ga("members") {
                if let Some(role) = p.arr_mut("roles").iter_mut().find(|r| r.gs("roleuid") == m.gs("roleuid")) {
                    if m.gi("talentId") != 0 { role.put("talentInUse", m.gi("talentId")); } else if let Some(o) = role.as_object_mut() { o.shift_remove("talentInUse"); }
                }
            }
        }
        save_player(&p);
        s.reply(1201, json!({ "linedata": rec }), hdr);
    });

    // request1608 {userId}: profile card of any player.
    on(1608, |s, req, hdr| {
        let id = { let u = req.gi("userId"); if u != 0 { u } else { s.user_id.get() } };
        let Some(mut p) = load_player(id) else { return s.send_with(1608, json!({}), SendOpts::err(hdr, 1)) };
        let item_type = |i: &Value| row("Cfg_Item_Json", i.gi("itemid")).gi("itemType");
        let wins = arena_of(&mut p).gi("winBattleCount");
        let stars = arena_of(&mut p).gi("stars");
        let emoji = p.ga("items").iter().filter(|i| item_type(i) == 10).count();
        let collection = p.ga("items").iter().filter(|i| [8, 10, 14, 15, 16, 17].contains(&item_type(i))).count();
        let chapter = achievement_msg(&mut p).gi("chapter");
        let card_total_lv: i64 = p.ga("roles").iter().map(|r| r.gi("rolelv")).sum::<i64>() + p.ga("equips").iter().map(|e| if e.has("equipLv") { e.gi("equipLv") } else { 1 }).sum::<i64>();
        let mut card_wins = Obj::new();
        if let Some(cs) = cards_of(&mut p).as_object() { for (k, c) in cs { card_wins.insert(k.clone(), json!(c.gi("standardWinCount") + c.gi("rankingWinCount"))); } }
        let career = career_data(&mut p);
        let records: Vec<Value> = pstats_of(&mut p).ga("log").iter().rev().cloned().map(with_talents).map(|mut r| {
            if let Some(ls) = r.get_mut("lineups").and_then(|l| l.as_array_mut()) {
                for l in ls.iter_mut() {
                    let nick = l.gt("nickName");
                    if nick.starts_with("npcName_") {
                        let en = text(row("Cfg_Language_Json", &nick).g("en"));
                        l.put("nickName", if en.is_empty() { nick } else { en });
                    }
                }
            }
            r
        }).collect();
        let name = shown_name(p.gi("userId"), &p.gt("nickname"), Some(&p));
        let mut body = json!({
            "userId": p.g("userId"), "nickname": name, "sign": p.g("signature"), "avatar": p.g("avatar"), "logindays": p.g("loginDays"),
            "roleCollect": p.ga("roles").len(), "equipCollect": p.ga("equips").len(), "emojiCollect": emoji,
            // Career "Wins" reads winCount; the Overview reads totalWins. Same number.
            "totalWins": wins, "winCount": wins, "accWins": wins, "collection": collection, "chapter": chapter, "cardTotalLv": card_total_lv, "cardWins": Value::Object(card_wins),
            "stars": stars, "roles": roles_of(&p), "equips": equips_of(&p), "cards": profile_cards_msg(&mut p),
            // InitPVPInfo reads entry 0 of these unchecked
            "standardRecords": profile_arena_records(&mut p, STANDARD), "rankRecords": profile_arena_records(&mut p, RANKED), "peakRecords": profile_arena_records(&mut p, PEAK),
            "favouriteCardId": favourite_card_of(&p), "careerData": career, "records": records, "likes": p.gi("likes"),
            "isLike": p.g("likedBy").gs(&s.user_id.get().to_string()) == today(),
        });
        for (k, v) in profile_social(s.user_id.get(), p.gi("userId")).as_object().cloned().unwrap_or_default() { body.put(&k, v); }
        s.reply(1608, with_defaults("Protocol.response1608", body, 4), hdr);
        record_visit(s.user_id.get(), p.gi("userId"));
        let hooks: Vec<fn(i64, i64)> = PROFILE_HOOKS.with(|x| x.borrow().clone());
        for h in hooks { h(s.user_id.get(), p.gi("userId")); }
    });
}
