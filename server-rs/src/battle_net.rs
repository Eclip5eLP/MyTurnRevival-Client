//! Battle request handlers (1443, 1501, 1130, 1140, 1504-1507, 1605, 1112, 1111, 1113, 1118, 1121-1123).
use crate::arena::{ranked_unlocked, RANKED};
use crate::battle::*;
use crate::cfg::{global_str, row};
use crate::game::*;
use crate::jx::*;
use crate::names::shown_name;
use crate::players::{load_player, save_player};
use crate::pstats::{is_friend_type, is_pwd_type, pstats_of};
use crate::tasks::{task_progress, TaskEvent};
use crate::util::*;
use crate::wgame;
use serde_json::{json, Value};
use std::rc::Rc;

fn opt(h: &Hdr) -> SendOpts { SendOpts::uid(h) }
fn n0i(v: &Value) -> i64 { n0v(v) as i64 }

struct TrialCtx { team: usize, trial: Value, items: Vec<i64>, cells: Vec<(i64, String)> }
/// The running skin trial of this player (type 9, not over), as plain data.
fn trial_of(s: &S) -> Option<TrialCtx> {
    let rc = battle_of(s.user_id.get())?;
    let b = rc.try_borrow().ok()?;
    if b.battle_type != TRIAL || b.engine.over.is_some() { return None; }
    let trial = b.trial.clone().filter(|t| t.is_object())?;
    let team = team_of_user(&b, s.user_id.get())?;
    let cells = b.engine.teams_a[team].cells.iter().map(|c| (b.engine.cells[*c].hero_id, b.engine.cells[*c].roleuid.clone())).collect();
    Some(TrialCtx { team, trial, items: b.meta[team].items.clone(), cells })
}
fn reset_trial(s: &S, trial: Value) {
    abandon_battle(s.user_id.get());
    start_battle(&[s.clone()], TRIAL, Some(trial), StartOpts { in_scene: true, ..Default::default() });
}

pub fn register() {
    restore_battles();
    // request1443 {itype: 1 BeginMatch / 2 CancelMatch, battleType}.
    on(1443, |s, req, hdr| {
        let itype = if req.has("itype") { req.gi("itype") } else { 1 };
        let battle_type = if req.has("battleType") { req.gi("battleType") } else { 5 };
        if let Some(h) = match_hook(battle_type) {
            if itype == 1 { leave_queue(s.user_id.get()); }
            return h(s, itype, hdr);
        }
        if let Ok(id) = std::env::var("MT_BOSS_TEST") { // local testing only: every match is the boss
            if itype == 1 && !id.is_empty() {
                s.send_with(1443, json!({ "itype": itype, "matchTime": 0, "battleType": battle_type, "haveBattle": false }), opt(hdr));
                let s2 = s.clone();
                set_timeout(1500, move || start_battle(&[s2.clone()], ACTIVITY_BATTLE, None, StartOpts { boss: Some(id), ..Default::default() }));
                return;
            }
        }
        let mut p = load_player(s.user_id.get());
        if itype == 1 && battle_type == RANKED { if let Some(p) = p.as_mut() { if !ranked_unlocked(p) {
            return s.send_with(1443, json!({ "itype": itype, "matchTime": 0, "battleType": battle_type, "haveBattle": false }), SendOpts::err(hdr, 1));
        } } }
        s.send_with(1443, json!({ "itype": itype, "matchTime": 0, "battleType": battle_type, "haveBattle": false }), opt(hdr));
        if itype == 1 { join_queue(s, battle_type); } else { leave_queue(s.user_id.get()); }
    });

    // request1501 {ty, cfgid, skinId}: start a level. Only ty 9 (Trial, the shop's "Try" on a skin) is used by the 2.1 client.
    on(1501, |s, req, hdr| {
        let (cfgid, skin_id) = (n0i(req.g("cfgid")), n0i(req.g("skinId")));
        let ok = req.gi("ty") == TRIAL && !row("Cfg_Hero_Json", cfgid).is_null() && (skin_id == 0 || !row("Cfg_HeroSkin_Json", skin_id).is_null()) && battle_of(s.user_id.get()).is_none();
        s.send_with(1501, json!({}), SendOpts { uid: Some(hdr.uid.clone()), errcode: if ok { 0 } else { 1 } });
        if !ok { return; }
        leave_queue(s.user_id.get());
        start_battle(&[s.clone()], TRIAL, Some(json!({ "cfgid": cfgid, "skinId": skin_id })), StartOpts::default());
    });

    // request1130 {requserid, lookuserid, ty, name}: spectate a friend's battle (ty 1) or leave it (ty 2). The answer is an echo; the same
    // message goes to the players and other spectators. Joining sends the battle as response1111 reconnect 3 (Watch); from then on the
    // spectator gets the battle's 1112 frames with the watched player's hand (the other one masked). Leaving must always be answered.
    on(1130, |s, req, hdr| {
        let (look, ty) = (n0i(req.g("lookuserid")), n0i(req.g("ty")));
        let uid = s.user_id.get();
        let me = load_player(uid);
        let name = match &me { Some(m) => shown_name(m.gi("userId"), m.gs("nickname"), Some(m)), None => req.gt("name") };
        let body = json!({ "requserid": uid, "lookuserid": look, "ty": ty, "name": name });
        let others = |x: &Battle| -> Vec<S> { x.sessions.values().cloned().chain(x.watchers.values().map(|w| w.s.clone())).filter(|o| !Rc::ptr_eq(o, s)).collect() };
        if ty == 2 {
            for rc in all_battles() {
                let Ok(mut x) = rc.try_borrow_mut() else { continue };
                if x.watchers.remove(&uid).is_some() { for o in others(&x) { o.send(1130, body.clone()); } }
            }
            return s.send_with(1130, body, opt(hdr));
        }
        let rc = battle_of(look);
        let ok = rc.as_ref().map(|rc| rc.try_borrow().map(|b| b.engine.over.is_none() && b.battle_type != 4).unwrap_or(false)).unwrap_or(false) && battle_of(uid).is_none() && look != uid;
        // a battle on a regional node is not here to watch (cluster.rs)
        if ty != 1 || !ok || crate::cluster::is_hosted_remotely(look) { return s.send_with(1130, body, SendOpts::err(hdr, 1)); }
        let rc = rc.unwrap();
        let mut b = rc.borrow_mut();
        let watching = team_of_user(&b, look).unwrap_or(b.engine.teams[0]);
        let wteam = b.engine.teams_a[watching].teamid.clone();
        b.watchers.insert(uid, Watcher { s: s.clone(), name: name.clone(), team: wteam });
        let mut me = me;
        if let Some(m) = me.as_mut() { // Profile > Career: friendly / password matches spectated
            let st = pstats_of(m);
            if is_pwd_type(b.battle_type) { st.inc("pwdWatch", 1.0); } else if is_friend_type(b.battle_type) { st.inc("friendWatch", 1.0); }
            save_player(m);
        }
        s.send_with(1130, body.clone(), opt(hdr));
        for o in others(&b) { o.send(1130, body.clone()); }
        let ws: Vec<(i64, String)> = b.watchers.iter().map(|(k, w)| (*k, w.name.clone())).collect();
        let e = &b.engine;
        s.send(1111, json!({
            "pid": 1111, "teams": e.teams.iter().map(|t| b_team(&b, *t, false, Some(Viewer::Watching(watching)))).collect::<Vec<_>>(), "battleId": b.battle_id, "reconnect": 3, "roundIdx": e.round_idx,
            "teamid": e.teams_a[e.turn_team].teamid, "roundEndTime": b.turn_ends_at.unwrap_or_else(now_ms) / 1000, "battleType": b.battle_type, "levelId": 0,
            "lookusers": ws.iter().map(|w| w.0).collect::<Vec<_>>(), "lookusernames": ws.iter().map(|w| w.1.clone()).collect::<Vec<_>>(),
        }));
        // "spectate N battles": once per battle (the client sends 1130 again after a reconnect or a switch of the watched side)
        if let Some(mut m) = me {
            if b.spectate_counted.insert(m.gi("userId")) {
                task_progress(&mut m, 10, 1, &TaskEvent::default());
                save_player(&m);
            }
        }
    });

    // request1140 {battleId}: Battle TV of a Circle battle share. The id is "<ServerID>_<post time>_<battle id>" (the battle id has a '_' itself).
    on(1140, |s, req, hdr| {
        let id = req.gt("battleId").split('_').skip(2).collect::<Vec<_>>().join("_");
        let tv = if id.is_empty() { None } else { tv_replay(&id) };
        match tv { Some(t) => s.send_with(1140, t, opt(hdr)), None => s.send_with(1140, json!({}), SendOpts::err(hdr, 1)) }
    });

    // Trial sandbox menu (UIBattleTrialModeView, in every type 9 battle). The changes are kept in the battle's trial. A new order applies to
    // the running battle; gear, items and talents are set up by the battle-start scripts, so picking one restarts the trial with it.
    on(1504, |s, _req, _hdr| { if let Some(x) = trial_of(s) { reset_trial(s, x.trial); } });
    // request1505 {itemId}: gear (Cfg_Item type 5 / an equip id) for the tried hero, or a battle item for the team.
    on(1505, |s, req, hdr| {
        let x = trial_of(s);
        let item_id = n0i(req.g("itemId"));
        let it = row("Cfg_Item_Json", item_id);
        let equip_id = if it.gi("itemType") == 5 { it.gi("para1") } else if !row("Cfg_Equip_Json", item_id).is_null() { item_id } else { 0 };
        let none = json!({ "roleuid": "", "equipId": 0, "equipLv": 0 });
        let (Some(mut x), true) = (x, item_id != 0) else { return s.send_with(1505, none, SendOpts::err(hdr, 1)) };
        if equip_id != 0 {
            let cfgid = x.trial.gi("cfgid");
            let (hero, roleuid) = x.cells.iter().find(|c| c.0 == cfgid).or_else(|| x.cells.first()).cloned().unwrap_or((0, String::new()));
            let lv = { let g = n0i(&Value::from(global_str("trialEquipLv"))); if g != 0 { g } else { 10 } };
            x.trial.obj_mut("equips").put(&hero.to_string(), equip_id);
            s.send_with(1505, json!({ "roleuid": roleuid, "equipId": equip_id, "equipLv": lv }), opt(hdr));
            return reset_trial(s, x.trial);
        }
        if it.is_null() { return s.send_with(1505, none, SendOpts::err(hdr, 1)); }
        let base: Vec<i64> = match x.trial.get("items").and_then(|v| v.as_array()) { Some(a) => a.iter().map(int).collect(), None => x.items.clone() };
        let mut items = vec![item_id];
        items.extend(base.into_iter().filter(|i| *i != 0 && *i != item_id)); // the trial's items (defaults included)
        items.truncate(2);
        x.trial.put("items", json!(items));
        s.send_with(1505, none, opt(hdr));
        reset_trial(s, x.trial);
    });
    // request1506 {roleuids}: the player's heroes in their new order.
    on(1506, |s, req, hdr| {
        let x = trial_of(s);
        let order: Vec<String> = req.ga("roleuids").iter().map(text).collect();
        let cur: Vec<String> = x.as_ref().map(|x| x.cells.iter().map(|c| c.1.clone()).collect()).unwrap_or_default();
        let Some(x) = x else { return s.send_with(1506, json!({ "roleuids": cur }), SendOpts::err(hdr, 1)) };
        if order.len() != cur.len() || !cur.iter().all(|u| order.contains(u)) { return s.send_with(1506, json!({ "roleuids": cur }), SendOpts::err(hdr, 1)); }
        if let Some(rc) = battle_of(s.user_id.get()) {
            let mut b = rc.borrow_mut();
            let mut cells = b.engine.teams_a[x.team].cells.clone();
            cells.sort_by_key(|c| order.iter().position(|o| *o == b.engine.cells[*c].roleuid).unwrap_or(0));
            for (i, c) in cells.iter().enumerate() { b.engine.cells[*c].pos = i as i64 + 1; }
            b.engine.teams_a[x.team].cells = cells;
            let mut trial = x.trial.clone();
            trial.put("order", json!(order));
            b.trial = Some(trial.clone());
            b.rec.put("trial", trial);
            save_rec(&b);
        }
        s.send_with(1506, json!({ "roleuids": order }), opt(hdr));
    });
    // request1507 {rolecfgid, talentId}: try a talent on a hero of the team (owned or not: it is a trial).
    on(1507, |s, req, hdr| {
        let x = trial_of(s);
        let (hero, talent_id) = (n0i(req.g("rolecfgid")), n0i(req.g("talentId")));
        let ok = x.as_ref().map(|x| x.cells.iter().any(|c| c.0 == hero)).unwrap_or(false) && (talent_id == 0 || row("Cfg_HeroTalent_Json", talent_id).gi("heroId") == hero);
        if !ok { return s.send_with(1507, json!({ "rolecfgid": hero, "talentId": 0 }), SendOpts::err(hdr, 1)); }
        let mut x = x.unwrap();
        x.trial.obj_mut("talents").put(&hero.to_string(), talent_id);
        s.send_with(1507, json!({ "rolecfgid": hero, "talentId": talent_id }), opt(hdr));
        reset_trial(s, x.trial);
    });

    register_in_battle();
}

/// The requests a player sends while in a battle (cluster::HOST_CMDS): central registers them, and so does a battle host (a node), which
/// answers them for the battles it runs. They only touch the battle, never player data.
pub fn register_in_battle() {
    // request1605 {ty: Constant.EnumGameModelType}: the client's screen state; SCENE_LOADED values start a waiting battle.
    on(1605, |s, req, hdr| {
        s.send_with(1605, json!({}), opt(hdr));
        let Some(rc) = battle_of(s.user_id.get()) else { return };
        let Ok(mut b) = rc.try_borrow_mut() else { return };
        let ty = n0i(req.g("ty"));
        if !b.started { wgame!("battle {}: {} reports state {}", b.battle_id, s.user_id.get(), ty); }
        if b.started || !SCENE_LOADED.contains(&ty) { return; }
        scene_loaded(&mut b, s.user_id.get());
    });

    // request1112 {clntevents: Any[]}: UseCardEvent / EndRoundEvent / ChooseCardEvent / DiscardEvent.
    on(1112, |s, req, hdr| {
        let empty = |s: &S| s.send_with(1112, json!({ "srvevents": [] }), opt(hdr));
        let uid = s.user_id.get();
        let Some(rc) = battle_of(uid) else { return empty(s) };
        let Ok(mut b) = rc.try_borrow_mut() else { return empty(s) };
        let Some(me) = team_of_user(&b, uid) else { return empty(s) };
        let mut played = false;
        for (ty, body) in unpack_events(req.g("clntevents")) {
            wgame!("#{} battle {} <- {} {}", s.id, b.battle_id, ty, body);
            // Before the first turn only the exchange is answered: a card played or a turn ended here would run in the engine and replace the mulligan's timer.
            if (!b.started || !b.inits.is_empty()) && ty != "DiscardEvent" { return empty(s); }
            let ids = |k: &str| -> Vec<String> { body.ga(k).iter().map(text).collect() };
            match ty.as_str() {
                "UseCardEvent" => {
                    let cardid = body.gt("cardid");
                    let held = b.engine.teams_a[me].cards_now.iter().copied().find(|c| b.engine.cards[*c].uid == cardid);
                    let err = if held.map(|h| b.engine.stun_locked(h)).unwrap_or(false) { 8 } else { act(&mut b, json!({ "op": "useCard", "t": me, "uid": cardid, "target": body.gt("defcellid") })) };
                    // The client unlocks card play only for ErrEvent ty 6: any other code leaves the hand locked for the rest of the turn. Every rejection
                    // here is "can't play this card now", so it is always sent as 6; the engine's reason goes to the log.
                    if err == 0 { played = true; } else {
                        wgame!("battle {}: {} card {} rejected ({})", b.battle_id, b.engine.teams_a[me].teamid, cardid, err);
                        b.engine.emit("ErrEvent", json!({ "ty": 6 }));
                        // The client hid the card when it was dropped and ErrEvent only unlocks the hand: taking it out and dealing it back makes the client show it again.
                        if let Some(card) = b.engine.teams_a[me].cards_now.iter().copied().find(|c| b.engine.cards[*c].uid == cardid) {
                            b.engine.emit_cards(me, &[card], 2);
                            b.engine.emit_cards(me, &[card], 1);
                            b.engine.emit_lib(me);
                        }
                    }
                }
                "EndRoundEvent" => { act(&mut b, json!({ "op": "endTurn", "t": me })); }
                "ChooseCardEvent" => { act(&mut b, json!({ "op": "choose", "t": me, "uids": ids("cardids") })); }
                "DiscardEvent" if !b.inits.is_empty() => {
                    empty(s);
                    return mulligan_answer(&mut b, me, ids("cardids"));
                }
                _ => {}
            }
        }
        // The requester gets the events as the 1112 answer, the opponent as a push.
        let packed = flush(&mut b, Some(s));
        s.send_with(1112, json!({ "srvevents": packed }), opt(hdr));
        after_action(&mut b);
        if played { card_played(&mut b, me); }
    });

    // request1111: the client asks for the battle state (after a reconnect / login with a battle in progress).
    on(1111, |s, _req, hdr| {
        let Some(rc) = battle_of(s.user_id.get()) else { return s.send_with(1111, json!({ "pid": 1111, "reconnect": 0 }), opt(hdr)) };
        let Ok(mut b) = rc.try_borrow_mut() else { return };
        if b.engine.over.is_some() { return s.send_with(1111, json!({ "pid": 1111, "reconnect": 0 }), opt(hdr)); }
        send_reconnect(&mut b, s, hdr.uid.clone());
    });

    // request1113 {op}: in-battle options; op 1 = surrender.
    on(1113, |s, req, hdr| {
        wgame!("#{} request1113 op={}", s.id, req.gi("op"));
        s.send_with(1113, json!({ "pid": 1113, "userId": s.user_id.get() }), opt(hdr));
        let Some(rc) = battle_of(s.user_id.get()) else { return };
        let Ok(mut b) = rc.try_borrow_mut() else { return };
        let Some(me) = team_of_user(&b, s.user_id.get()) else { return };
        if b.engine.over.is_none() && req.gi("op") == 1 {
            act(&mut b, json!({ "op": "surrender", "t": me }));
            b.surrendered = true;
            flush(&mut b, None);
            finish(&mut b);
        }
    });
    // request1122 {op, teamid, cellid}: hero highlight / target hint; echo to the sender, show to the opponent.
    on(1122, |s, req, hdr| {
        let body = json!({ "op": req.gi("op"), "teamid": req.gt("teamid"), "cellid": req.gt("cellid") });
        s.send_with(1122, body.clone(), opt(hdr));
        if let Some(rc) = battle_of(s.user_id.get()) { if let Ok(b) = rc.try_borrow() { for o in b.sessions.values() { if !Rc::ptr_eq(o, s) { o.send(1122, body.clone()); } } } }
    });
    // request1123 {teamid}: skip the hero banter (Cfg_BattleChat). op 1 = one side skipped (the other sees a hint), op 2 = stop it.
    // Against the AI (one human) it stops at once; in PvP once both humans skipped. The set is cleared at each turn start.
    on(1123, |s, req, hdr| {
        let teamid = req.gt("teamid");
        let Some(rc) = battle_of(s.user_id.get()) else { return s.send_with(1123, json!({ "op": 2, "teamid": teamid }), opt(hdr)) };
        let Ok(mut b) = rc.try_borrow_mut() else { return };
        b.skip_chat.insert(teamid.clone());
        let humans_: Vec<String> = b.sessions.keys().map(|t| b.engine.teams_a[*t].teamid.clone()).collect();
        let op = if humans_.iter().all(|id| b.skip_chat.contains(id)) { 2 } else { 1 };
        let mut all: Vec<S> = vec![s.clone()];
        for o in b.sessions.values() { if !all.iter().any(|x| Rc::ptr_eq(x, o)) { all.push(o.clone()); } }
        for o in all { if Rc::ptr_eq(&o, s) { o.send_with(1123, json!({ "op": op, "teamid": teamid }), opt(hdr)); } else { o.send(1123, json!({ "op": op, "teamid": teamid })); } }
    });
    // request1121 {teamid, cellid, emoji}: battle emote; show to both players.
    on(1121, |s, req, hdr| {
        let body = json!({ "teamid": req.gt("teamid"), "cellid": req.gt("cellid"), "emoji": req.gi("emoji") });
        s.send_with(1121, body.clone(), opt(hdr));
        if let Some(rc) = battle_of(s.user_id.get()) {
            if let Ok(mut b) = rc.try_borrow_mut() {
                b.emoted.insert(s.user_id.get());
                for o in b.sessions.values() { if !Rc::ptr_eq(o, s) { o.send(1121, body.clone()); } }
            }
        }
    });
    // request1118 {carduid, ty}: hand sorting; echo.
    on(1118, |s, req, hdr| s.send_with(1118, json!({ "carduid": req.gt("carduid"), "ty": req.gi("ty") }), opt(hdr)));
}
