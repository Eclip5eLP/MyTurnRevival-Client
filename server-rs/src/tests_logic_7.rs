//! Port of server/tools/test_guilds.ts: guild rules (guild.rs).
//!   create (first free, then createCost crystals; names unique, 3-16), join (auto / application / level / full), roles and member actions,
//!   leaving (the leader hands over; the last one out disbands), guild tasks (same 3 per guild and period; progress from tasks.rs events;
//!   claiming fills both chests), chests (target grows with the guild and is fixed when full; claim needs >= 1 cheese; one claim per type and
//!   period across guilds; 7 days after the period; rewards), ranking (wins), periods (week = Monday UTC).
use crate::economy::ITEM_CRYSTAL;
use crate::guild as G;
use crate::jx::*;
use crate::players::{get_or_create_player, load_player, save_player};
use crate::tasks::{task_progress, TaskEvent};
use serde_json::{json, Value};
use std::sync::atomic::{AtomicI64, Ordering};

static NEXT: AtomicI64 = AtomicI64::new(960_001);
fn now() -> i64 { crate::util::now_sec() }
fn player(level: i64, crystals: i64) -> Value {
    let id = NEXT.fetch_add(1, Ordering::SeqCst);
    let mut p = get_or_create_player(id, "g", "g", &format!("p{id}"));
    p.put("playerLv", level);
    p.arr_mut("items").retain(|i| i.gi("itemid") != ITEM_CRYSTAL);
    p.arr_mut("items").push(json!({ "itemid": ITEM_CRYSTAL, "itemnum": crystals }));
    save_player(&p);
    p
}
fn crystals(p: &Value) -> i64 { p.ga("items").iter().find(|i| i.gi("itemid") == ITEM_CRYSTAL).map(|i| i.gi("itemnum")).unwrap_or(0) }
fn settings(name: &str) -> Value { json!({ "name": name, "desc": "test guild", "icon": 3, "joinMode": 0, "minLevel": 1 }) }
fn fresh(p: &Value) -> Value { load_player(p.gi("userId")).unwrap() }
fn ts(s: &str) -> i64 { chrono::DateTime::parse_from_rfc3339(s).unwrap().timestamp() }
fn guild(id: i64) -> Value { G::guild_by_id(id).expect("guild") }
fn week(id: i64) -> Value { guild(id).g("chests").ga("week").last().cloned().unwrap() }
fn ev() -> TaskEvent { TaskEvent { battle_type: Some(5), won: Some(true), ..Default::default() } }
fn err(r: Result<impl Sized, String>) -> String { r.err().unwrap_or_default() }

#[test]
fn guild_rules() {
    crate::guild::register();
    // periods
    assert_eq!(G::week_key(ts("2026-11-29T12:00:00Z")), "2026-11-23", "Sunday belongs to the week of Monday the 23rd");
    assert_eq!(G::week_key(ts("2026-11-30T00:00:00Z")), "2026-11-30");
    assert_eq!(G::period_end("month", "2026-12"), ts("2027-01-01T00:00:00Z"));

    // create
    let mut lead = player(10, 500);
    assert_eq!(err(G::create_guild(&mut lead, &settings("ab"), now())), "name_length");
    let (gid, cost) = G::create_guild(&mut lead, &settings("Lanternsworn"), now()).unwrap();
    assert_eq!(cost, 0, "first guild is free");
    assert_eq!(crystals(&lead), 500);
    save_player(&lead);
    assert_eq!(err(G::create_guild(&mut lead, &settings("Second"), now())), "in_guild");
    let mut other = player(10, 500);
    assert_eq!(err(G::create_guild(&mut other, &settings("lanternSWORN"), now())), "name_taken", "names are unique ignoring case");

    // join: auto, level, application
    let mut a = player(10, 500);
    let mut low = player(2, 500);
    let mut b = player(10, 500);
    assert_eq!(G::join_guild(&mut a, gid, now()).unwrap(), 1);
    save_player(&a);
    let set_guild = |f: &dyn Fn(&mut Value)| { let mut g = guild(gid); f(&mut g); crate::guild::put_guild_for_test(&g); };
    set_guild(&|g| g.put("minLevel", 5));
    assert_eq!(err(G::join_guild(&mut low, gid, now())), "level");
    set_guild(&|g| g.put("joinMode", 1));
    assert_eq!(G::join_guild(&mut b, gid, now()).unwrap(), 2, "application");
    assert_eq!(err(G::decide_app(&mut a, b.gi("userId"), true, now())), "not_allowed", "members cannot accept");
    assert_eq!(err(G::member_action(&mut lead, a.gi("userId"), 1)), "", "leader makes a an officer");
    assert_eq!(err(G::decide_app(&mut a, b.gi("userId"), true, now())), "", "officer accepts");
    b = fresh(&b);
    assert_eq!(G::guild_of(&mut b).map(|g| g.gi("id")), Some(gid));
    set_guild(&|g| { g.put("joinMode", 0); g.put("minLevel", 1); });

    // roles
    assert_eq!(err(G::member_action(&mut a, b.gi("userId"), 3)), "", "officer removes a member");
    b = fresh(&b);
    assert!(G::guild_of(&mut b).is_none());
    assert_eq!(err(G::member_action(&mut a, lead.gi("userId"), 3)), "not_allowed", "officer cannot remove the leader");
    assert_eq!(err(G::join_guild(&mut b, gid, now())), "", "no waiting time to come back");
    save_player(&b);

    // tasks: same set for everyone, progress, claim fills both chests
    task_progress(&mut lead, 103, 1, &TaskEvent::default());
    // every kind in GUILD_TASKS: any 3 can be rolled
    let mut kinds: Vec<i64> = G::GUILD_TASKS.iter().map(|x| x.con_type).collect();
    kinds.sort(); kinds.dedup();
    for ct in kinds { task_progress(&mut lead, ct, 99999, &ev()); }
    task_progress(&mut b, 13, 5, &ev());
    let ids = |p: &mut Value| -> Vec<i64> { G::pg(p).g("tasks").g("day").ga("list").iter().map(|x| x.gi("id")).collect() };
    let day1 = ids(&mut lead);
    let day2 = ids(&mut b);
    assert_eq!(day1, day2, "everyone in a guild has the same tasks");
    assert_eq!(day1.len(), 3);
    let mut got = 0;
    for id in &day1 { if let Ok(c) = G::claim_task(&mut lead, *id, now()) { got += c; } }
    assert!(got > 0, "daily guild tasks paid {got} cheese");
    assert_eq!(err(G::claim_task(&mut lead, day1[0], now())), "claimed");
    assert_eq!(week(gid).gi("cheese"), got);
    assert_eq!(guild(gid).g("chests").ga("month").last().unwrap().gi("cheese"), got, "both chests fill");

    // "log in" guild task for someone who joined after logging in
    let mut late = player(10, 500);
    assert_eq!(err(G::join_guild(&mut late, gid, now())), "", "a late member joins");
    task_progress(&mut late, 999, 1, &TaskEvent::default());
    G::pg(&mut late).obj_mut("tasks").obj_mut("day").arr_mut("list")[0] = json!({ "id": 7, "step": 0, "claimed": false });
    assert_eq!(err(G::claim_task(&mut late, 7, now())), "", "the login task is done for a member who is in the game");

    // chest target grows with the guild (min 10 members), fills, claim rules
    assert_eq!(week(gid).gi("target"), 60 * 10);
    let mut gg = guild(gid);
    G::add_cheese(&mut gg, lead.gi("userId"), 2000, now());
    crate::guild::put_guild_for_test(&gg);
    assert!(week(gid).gi("fullAt") > 0);
    let frozen = week(gid).gi("target");
    for _ in 0..12 { let mut m = player(10, 500); let _ = G::join_guild(&mut m, gid, now()); save_player(&m); }
    let mut gg = guild(gid);
    G::add_cheese(&mut gg, lead.gi("userId"), 1, now());
    crate::guild::put_guild_for_test(&gg);
    assert_eq!(week(gid).gi("target"), frozen, "target fixed once full");
    let mut newbie = player(10, 500);
    let _ = G::join_guild(&mut newbie, gid, now());
    let per = week(gid).gt("period");
    assert_eq!(err(G::claim_chest(&mut newbie, 1, &per, now())), "no_cheese", "gave nothing: no claim");
    let r1 = G::claim_chest(&mut lead, 1, &per, now()).unwrap();
    assert!(r1.iter().any(|x| x.item_id == ITEM_CRYSTAL), "crystals in the chest");
    assert_eq!(err(G::claim_chest(&mut lead, 1, &per, now())), "claimed");
    // one weekly claim per reset: lead moves to a second guild whose chest is full too
    assert_eq!(err(G::leave_guild(&mut lead)), "");
    assert_eq!(guild(gid).g("members").g(&a.gi("userId").to_string()).gi("role"), 2, "the officer took over as leader");
    let (g2id, g2cost) = G::create_guild(&mut lead, &settings("Second Hall"), now()).unwrap();
    assert_eq!(g2cost, 100, "second guild costs 100 crystals");
    assert_eq!(crystals(&lead), 400);
    let mut g2 = guild(g2id);
    G::add_cheese(&mut g2, lead.gi("userId"), 999_999, now());
    crate::guild::put_guild_for_test(&g2);
    let g2week = week(g2id).gt("period");
    assert_eq!(err(G::claim_chest(&mut lead, 1, &g2week, now())), "claimed_elsewhere", "one weekly chest per reset");
    let g2month = guild(g2id).g("chests").ga("month").last().unwrap().gt("period");
    assert_eq!(err(G::claim_chest(&mut lead, 2, &g2month, now())), "", "the monthly chest is separate");
    // expiry: a chest of a period that ended more than 7 days ago
    let old = json!({ "period": "2026-10-05", "cheese": 999, "target": 600, "fullAt": 1, "by": { a.gi("userId").to_string(): 5 } });
    set_guild(&|g| g.obj_mut("chests").arr_mut("week").insert(0, old.clone()));
    assert_eq!(err(G::claim_chest(&mut a, 1, "2026-10-05", now())), "expired");

    // cosmetics: a chest with chance 1 adds one the player doesn't own
    let cos = G::random_cosmetic(&a);
    assert!(cos.map(|c| !a.ga("items").iter().any(|x| x.gi("itemid") == c.item_id && x.gi("itemnum") > 0)).unwrap_or(true), "cosmetic not owned yet");

    // wins ranking
    save_player(&a); // note_win loads the winner from disk
    G::note_win(a.gi("userId"), 5, now());
    G::note_win(a.gi("userId"), 6, now());
    G::note_win(a.gi("userId"), 9, now()); // a tutorial / other type does not count
    assert_eq!(guild(gid).g("wins").gi("n"), 2);
    let rows = G::ranking(1, 2, now());
    assert_eq!(rows[0].0.gi("id"), gid);

    // inactive leader hand-over: an active leader keeps the guild, one 15 days away hands it to an officer (or the most senior member)
    {
        let mut l = player(10, 500);
        let mut o = player(10, 500);
        let (cgid, _) = G::create_guild(&mut l, &settings("Sleepy Den"), now()).unwrap();
        save_player(&l);
        assert_eq!(err(G::join_guild(&mut o, cgid, now())), "");
        save_player(&o);
        let day = |t: i64| chrono::DateTime::from_timestamp(t, 0).unwrap().format("%Y-%m-%d").to_string();
        let t0 = ts("2026-11-29T12:00:00Z");
        let role = |u: &Value| guild(cgid).g("members").g(&u.gi("userId").to_string()).gi("role");
        l.put("lastLoginDate", day(t0 - 3 * 86400)); l.put("lastSeen", 0); save_player(&l);
        let mut cg = guild(cgid);
        G::check_leader_days(&mut cg, t0, 14);
        assert_eq!(role(&l), 2, "a leader seen 3 days ago stays leader (the join date does not count)");
        l.put("lastLoginDate", day(t0 - 15 * 86400)); save_player(&l);
        let mut cg = guild(cgid);
        G::check_leader_days(&mut cg, t0, 14);
        assert_eq!(role(&o), 2, "after 15 days away the next in line leads");
        assert_eq!(role(&l), 1, "the old leader becomes an officer");
        let mut cg = guild(cgid);
        G::check_leader_days(&mut cg, t0, 0);
    }

    // board = Circle guild posts: only the guild sees them, in the guild view (the Circle's Guild tab); never in World
    use crate::circle as C;
    save_player(&a);
    assert_eq!(err(G::share_to_guild(&mut a, 1)), "no_battle", "no finished battle to share yet");
    let fight = json!({ "pub": { "uid": a.gi("userId"), "lineup": [], "items": [] }, "winner": a.gi("userId"), "tvid": "tv1", "status": 0, "battleType": 5 });
    assert_eq!(C::share_battle_to_guild(&mut a, gid, "", Some(&fight), ""), "", "a replay shared to the guild");
    assert_eq!(C::share_battle_to_guild(&mut a, gid, "", Some(&fight), ""), "already_shared", "the same battle only once per guild board");
    let auid = a.gi("userId");
    C::set_guild_view(auid, true);
    assert!(C::feed(auid, C::WORLD).iter().any(|t| t.gi("guild") == gid), "in the guild view: the guild post");
    C::set_guild_view(auid, false);
    assert!(!C::feed(auid, C::WORLD).iter().any(|t| t.gi("guild") != 0), "World never shows guild posts");
    let outsider = player(10, 500);
    C::set_guild_view(outsider.gi("userId"), true);
    assert!(!C::feed(outsider.gi("userId"), C::WORLD).iter().any(|t| t.gi("guild") != 0), "no guild, no guild view");
    assert!(G::GUILD_TASKS.iter().any(|x| x.con_type == G::GUILD_POST));
    // the post task counts on the poster's own record; Draft (battle type 7) counts
    {
        let day = G::day_key(now());
        let wk = G::week_key(now());
        G::pg(&mut a).put("tasks", json!({ "day": { "key": day, "guild": gid, "list": [{ "id": 8, "step": 0, "claimed": false }, { "id": 2, "step": 0, "claimed": false }] },
            "week": { "key": wk, "guild": gid, "list": [] } }));
        let fight2 = { let mut f = fight.clone(); f.put("tvid", "tv2"); f };
        assert_eq!(C::share_battle_to_guild(&mut a, gid, "", Some(&fight2), ""), "");
        assert_eq!(G::pg(&mut a).g("tasks").g("day").ga("list")[0].gi("step"), 1, "a guild board post counts");
        for bt in [4, 5, 7] { G::guild_task_progress(&mut a, 13, 1, &TaskEvent { battle_type: Some(bt), won: Some(bt != 5), ..Default::default() }); }
        assert_eq!(G::pg(&mut a).g("tasks").g("day").ga("list")[1].gi("step"), 1, "a Draft win counts, a tutorial win or a lost battle does not");
    }

    // the last one out disbands
    let mut solo = player(10, 500);
    let (sgid, _) = G::create_guild(&mut solo, &settings("Solo Den"), now()).unwrap();
    let _ = G::leave_guild(&mut solo);
    assert!(G::guild_by_id(sgid).is_none(), "empty guild is gone");
}

// Last week's chest (claimable 7 more days) and this week's: each once, never in turns (live 2026-12-14: 2,719 claims by one player).
#[test]
fn weekly_chests_are_claimed_once_each() {
    crate::guild::register();
    static CH: AtomicI64 = AtomicI64::new(0);
    let t = now();
    let (this_week, last_week) = (G::week_key(t), G::week_key(t - 7 * 86400));
    let mk = || {
        let mut owner = player(10, 500);
        let (gid, _) = G::create_guild(&mut owner, &settings(&format!("CH{}", CH.fetch_add(1, Ordering::SeqCst))), t).unwrap();
        let mut g = guild(gid);
        G::add_cheese(&mut g, owner.gi("userId"), 999_999, t); // fills this week's chest
        g.obj_mut("chests").arr_mut("week").insert(0, json!({ "period": last_week, "cheese": 999, "target": 600, "fullAt": 1, "by": { owner.gi("userId").to_string(): 5 } }));
        crate::guild::put_guild_for_test(&g);
        (owner, gid)
    };
    let (mut owner, _) = mk();
    let errs: Vec<String> = [&last_week, &this_week, &last_week, &this_week, &last_week].iter().map(|p| err(G::claim_chest(&mut owner, 1, p, t))).collect();
    assert_eq!(errs, ["", "", "claimed", "claimed", "claimed"], "two weekly chests, each once: {errs:?}");
    // a save from before the fix (only the latest claim known): every week up to it counts as claimed
    let (mut o2, g2) = mk();
    G::pg(&mut o2)["claims"] = json!({ "week": this_week, "weekGuild": g2 });
    assert_eq!(err(G::claim_chest(&mut o2, 1, &last_week, t)), "claimed", "old save at this week: last week counts as claimed");
    let (mut o3, g3) = mk();
    G::pg(&mut o3)["claims"] = json!({ "week": last_week, "weekGuild": g3 });
    let got = [err(G::claim_chest(&mut o3, 1, &this_week, t)), err(G::claim_chest(&mut o3, 1, &last_week, t)), err(G::claim_chest(&mut o3, 1, &this_week, t))];
    assert_eq!(got, ["", "claimed", "claimed"], "old save at last week: this week once, then neither");
    // a reload keeps it (the claim history is in the save)
    save_player(&owner);
    let mut back = load_player(owner.gi("userId")).unwrap();
    assert_eq!([err(G::claim_chest(&mut back, 1, &last_week, t)), err(G::claim_chest(&mut back, 1, &this_week, t))], ["claimed", "claimed"], "after a reload");
}
