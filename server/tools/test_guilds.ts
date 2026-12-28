// Guild rules (guild.ts) on a temp data dir.
// Usage (from server/): npx tsx tools/test_guilds.ts
//   create (first free, then createCost crystals; names unique, 3-16), join (auto / application / level / full), roles and
//   member actions, leaving (the leader hands over; the last one out disbands), guild tasks (same 3 per guild and period;
//   progress from tasks.ts events; claiming fills both chests), chests (target grows with the guild and is fixed when full;
//   claim needs >= 1 cheese; one claim per type and period across guilds; 7 days after the period; rewards), ranking (wins),
//   periods (week = Monday UTC).
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import assert from 'node:assert/strict';

process.env.MT_DATA_DIR = fs.mkdtempSync(path.join(os.tmpdir(), 'mt-guild-'));
const { getOrCreatePlayer, savePlayer, loadPlayer } = await import('../src/players.ts');
const G = await import('../src/guild.ts');
const { taskProgress } = await import('../src/tasks.ts');
const { ITEM_CRYSTAL } = await import('../src/economy.ts');

G.registerGuilds(); // hooks (task progress, wins); the message handlers are not used here
let next = 960001;
function player(level = 10, crystals = 500) {
  const p = getOrCreatePlayer(next++, { uuid: 'g', deviceUuid: 'g', nickname: `p${next}` });
  p.playerLv = level;
  p.items = p.items.filter((i) => i.itemid !== ITEM_CRYSTAL);
  p.items.push({ itemid: ITEM_CRYSTAL, itemnum: crystals });
  savePlayer(p);
  return p;
}
const crystals = (p: ReturnType<typeof player>) => p.items.find((i) => i.itemid === ITEM_CRYSTAL)?.itemnum ?? 0;
const settings = (name: string, extra = {}) => ({ name, desc: 'test guild', icon: 3, joinMode: 0, minLevel: 1, ...extra });

// periods
assert.equal(G.weekKey(Date.parse('2026-11-29T12:00:00Z') / 1000), '2026-11-23', 'Sunday belongs to the week of Monday the 23rd');
assert.equal(G.weekKey(Date.parse('2026-11-30T00:00:00Z') / 1000), '2026-11-30');
assert.equal(G.periodEnd('month', '2026-12'), Date.parse('2027-01-01T00:00:00Z') / 1000);

// create
const lead = player();
assert.equal(G.createGuild(lead, settings('ab')).err, 'name_length');
const c1 = G.createGuild(lead, settings('Lanternsworn'));
assert.equal(c1.err, '');
assert.equal(c1.cost, 0, 'first guild is free');
assert.equal(crystals(lead), 500);
const g = c1.guild!;
assert.equal(G.createGuild(lead, settings('Second')).err, 'in_guild');
const other = player();
assert.equal(G.createGuild(other, settings('lanternSWORN')).err, 'name_taken', 'names are unique ignoring case');

// join: auto, level, application
const a = player(), low = player(2);
let b = player();
const fresh = (p: { userId: number }) => loadPlayer(p.userId)!;
assert.deepEqual(G.joinGuild(a, g.id), { err: '', result: 1 });
g.minLevel = 5;
assert.equal(G.joinGuild(low, g.id).err, 'level');
g.joinMode = 1;
assert.deepEqual(G.joinGuild(b, g.id), { err: '', result: 2 }, 'application');
assert.equal(G.decideApp(a, b.userId, true).err, 'not_allowed', 'members cannot accept');
assert.equal(G.memberAction(lead, a.userId, 1).err, '', 'leader makes a an officer');
assert.equal(G.decideApp(a, b.userId, true).err, '', 'officer accepts');
b = fresh(b);
assert.equal(G.guildOf(b)?.id, g.id);
g.joinMode = 0; g.minLevel = 1;

// roles
assert.equal(G.memberAction(a, b.userId, 3).err, '', 'officer removes a member');
b = fresh(b);
assert.equal(G.guildOf(b), undefined);
assert.equal(G.memberAction(a, lead.userId, 3).err, 'not_allowed', 'officer cannot remove the leader');
assert.equal(G.joinGuild(b, g.id).err, '', 'no waiting time to come back');

// tasks: same set for everyone, progress, claim fills both chests
taskProgress(lead, 103, 1); // log in (only counts if rolled; give every kind some progress)
// every kind in GUILD_TASKS: any 3 can be rolled (the board post, 901, was missing: the test failed on days that rolled it)
for (const ct of new Set(G.GUILD_TASKS.map((x) => x.conType))) taskProgress(lead, ct, 99999, { battleType: 5, won: true });
taskProgress(b, 13, 5, { battleType: 5, won: true });
const day1 = (G.pg(lead).tasks!.day!.list).map((x) => x.id);
const day2 = (G.pg(b).tasks!.day!.list).map((x) => x.id);
assert.deepEqual(day1, day2, 'everyone in a guild has the same tasks');
assert.equal(day1.length, 3);
let got = 0;
for (const x of G.pg(lead).tasks!.day!.list) {
  const r = G.claimTask(lead, x.id);
  if (!r.err) got += r.cheese!;
}
assert.ok(got > 0, `daily guild tasks paid ${got} cheese`);
assert.equal(G.claimTask(lead, day1[0]).err, 'claimed');
const week = () => g.chests.week.at(-1)!;
assert.equal(week().cheese, got);
assert.equal(g.chests.month.at(-1)!.cheese, got, 'both chests fill');

// "log in" guild task for someone who joined after logging in (live report 2026-12-06: stuck at 0/1)
const late = player();
assert.equal(G.joinGuild(late, g.id).err, '', 'a late member joins');
taskProgress(late, 999, 1); // any progress event: builds the day's task set
G.pg(late).tasks!.day!.list[0] = { id: 7, step: 0, claimed: false }; // make sure the set has the login task
const lateClaim = G.claimTask(late, 7);
assert.equal(lateClaim.err, '', 'the login task is done for a member who is in the game');

// chest target grows with the guild (min 10 members), fills, claim rules
assert.equal(week().target, 160 * 10);
G.addCheese(g, lead.userId, 2000);
assert.ok(week().fullAt > 0);
const frozen = week().target;
for (let i = 0; i < 12; i++) G.joinGuild(player(), g.id);
G.addCheese(g, lead.userId, 1);
assert.equal(week().target, frozen, 'target fixed once full');
const newbie = player();
G.joinGuild(newbie, g.id);
assert.equal(G.claimChest(newbie, 1, week().period).err, 'no_cheese', 'gave nothing: no claim');
const r1 = G.claimChest(lead, 1, week().period);
assert.equal(r1.err, '');
assert.ok(r1.items!.some((x) => x.itemId === ITEM_CRYSTAL), 'crystals in the chest');
assert.equal(G.claimChest(lead, 1, week().period).err, 'claimed');
// one weekly claim per reset: lead moves to a second guild whose chest is full too
assert.equal(G.leaveGuild(lead).err, '');
assert.equal(G.guildById(g.id)!.members[String(a.userId)].role, 2, 'the officer took over as leader');
const g2 = G.createGuild(lead, settings('Second Hall'));
assert.equal(g2.cost, 100, 'second guild costs 100 crystals');
assert.equal(crystals(lead), 400);
G.addCheese(g2.guild!, lead.userId, 999999);
assert.equal(G.claimChest(lead, 1, g2.guild!.chests.week.at(-1)!.period).err, 'claimed_elsewhere', 'one weekly chest per reset');
assert.equal(G.claimChest(lead, 2, g2.guild!.chests.month.at(-1)!.period).err, '', 'the monthly chest is separate');
// expiry: a chest of a period that ended more than 7 days ago
// new goals (160 / 500 since 2026-12-28) and the chests of before, with the numbers of a live guild that day
{
  const t = Date.parse('2026-12-28T15:00:00Z') / 1000;
  const boss = player();
  const x = G.createGuild(boss, settings('Old Chests'), t).guild!;
  const uid = String(boss.userId);
  for (let i = 0; i < 49; i++) x.members[String(800000 + i)] = { joined: t, role: 0 };
  const chestOf = (type: 'week' | 'month', period: string, at = t) => {
    G.addCheese(x, 800001, 1, at);
    return x.chests[type].find((c) => c.period === period)!;
  };
  // completed under the old goals, below the new ones (3,000 of 8,000 and 10,080 of 25,000)
  x.chests = { week: [{ period: '2026-12-28', cheese: 3000, target: 3000, fullAt: t - 9000, by: { [uid]: 110 } }],
    month: [{ period: '2026-12', cheese: 10080, target: 10080, fullAt: t - 9000, by: { [uid]: 430 } }] };
  for (const [type, num, period, target] of [['week', 1, '2026-12-28', 3000], ['month', 2, '2026-12', 10080]] as const) {
    const c = chestOf(type, period);
    assert.ok(c.fullAt && c.target === target, 'a completed chest stays completed with its old goal');
    assert.equal(G.claimChest(boss, num, period, t + 60).err, '', 'and can be claimed');
    assert.equal(G.claimChest(boss, num, period, t + 120).err, 'claimed', 'once');
  }
  // still filling when the goals changed: keeps the old goal and completes at it
  x.chests = { week: [{ period: '2026-12-28', cheese: 2900, target: 3000, fullAt: 0, by: { [uid]: 10 } }], month: [] };
  assert.equal(chestOf('week', '2026-12-28').target, 3000, 'a chest being filled keeps its goal');
  G.addCheese(x, boss.userId, 99, t);
  assert.ok(x.chests.week[0].fullAt, 'and completes at it');
  // the next ones start with the new goals
  assert.equal(chestOf('month', '2027-01', Date.parse('2027-01-01T00:00:00Z') / 1000).target, 500 * 50);
  assert.equal(chestOf('week', '2027-01-04', Date.parse('2027-01-04T00:00:00Z') / 1000).target, 160 * 50);
}
const old = { period: '2026-10-05', cheese: 999, target: 600, fullAt: 1, by: { [String(a.userId)]: 5 } };
G.guildById(g.id)!.chests.week.unshift(old);
assert.equal(G.claimChest(a, 1, '2026-10-05').err, 'expired');

// last week's chest (claimable 7 more days) and this week's: each once, never in turns (live 2026-12-14: 2,719 claims)
{
  const nowT = Math.floor(Date.now() / 1000);
  const thisWeek = G.weekKey(nowT), lastWeek = G.weekKey(nowT - 7 * 86400);
  const mk = () => {
    const owner = player();
    const gx = G.createGuild(owner, settings(`CH${next}`)).guild!;
    G.addCheese(gx, owner.userId, 999999); // fills this week's chest
    gx.chests.week.unshift({ period: lastWeek, cheese: 999, target: 600, fullAt: 1, by: { [String(owner.userId)]: 5 } });
    return { owner, gx };
  };
  const { owner } = mk();
  const errs = [G.claimChest(owner, 1, lastWeek).err, G.claimChest(owner, 1, thisWeek).err, G.claimChest(owner, 1, lastWeek).err,
    G.claimChest(owner, 1, thisWeek).err, G.claimChest(owner, 1, lastWeek).err];
  assert.deepEqual(errs, ['', '', 'claimed', 'claimed', 'claimed'], `two weekly chests, each once: ${errs}`);
  // a save from before the fix (only the latest claim known): every week up to it counts as claimed
  const o2 = mk();
  G.pg(o2.owner).claims = { week: thisWeek, weekGuild: o2.gx.id };
  assert.equal(G.claimChest(o2.owner, 1, lastWeek).err, 'claimed', 'old save at this week: last week counts as claimed');
  const o3 = mk();
  G.pg(o3.owner).claims = { week: lastWeek, weekGuild: o3.gx.id };
  assert.deepEqual([G.claimChest(o3.owner, 1, thisWeek).err, G.claimChest(o3.owner, 1, lastWeek).err, G.claimChest(o3.owner, 1, thisWeek).err],
    ['', 'claimed', 'claimed'], 'old save at last week: this week once, then neither');
  // a reload keeps it (the claim history is in the save)
  savePlayer(owner);
  const back = loadPlayer(owner.userId)!;
  assert.deepEqual([G.claimChest(back, 1, lastWeek).err, G.claimChest(back, 1, thisWeek).err], ['claimed', 'claimed'], 'after a reload');
}

// cosmetics: a chest with chance 1 adds one the player doesn't own
const cos = G.randomCosmetic(a);
assert.ok(cos === null || !a.items.some((x) => x.itemid === cos.itemId && x.itemnum > 0), 'cosmetic not owned yet');

// wins ranking
savePlayer(a); // noteWin loads the winner from disk
G.noteWin(a.userId, 5);
G.noteWin(a.userId, 6);
G.noteWin(a.userId, 9); // a tutorial / other type does not count
assert.equal(G.guildById(g.id)!.wins.n, 2);
const rows = G.ranking(1, 2);
assert.equal(rows[0].g.id, g.id);

// inactive leader hand-over (off by default; on with 14 days here): an active leader keeps the guild, one 15 days away hands it
// to an officer (or the most senior member) and becomes an officer
{
  const L = player(); const O = player(); savePlayer(L); savePlayer(O);
  const cg = G.createGuild(L, settings('Sleepy Den')).guild!;
  assert.equal(G.joinGuild(O, cg.id).err, '');
  const day = (t: number) => new Date(t * 1000).toISOString().slice(0, 10);
  const now = Date.parse('2026-11-29T12:00:00Z') / 1000;
  L.lastLoginDate = day(now - 3 * 86400); savePlayer(L);
  G._test.checkLeader(cg, now, 14);
  assert.equal(cg.members[String(L.userId)].role, 2, 'a leader seen 3 days ago stays leader (the join date does not count)');
  L.lastLoginDate = day(now - 15 * 86400); savePlayer(L);
  G._test.checkLeader(cg, now, 14);
  assert.equal(cg.members[String(O.userId)].role, 2, 'after 15 days away the next in line leads');
  assert.equal(cg.members[String(L.userId)].role, 1, 'the old leader becomes an officer');
  G._test.checkLeader(cg, now, 0);
}

// board = Circle guild posts: only the guild sees them, in the guild view (the Circle's Guild tab); never in World
savePlayer(a); // the Circle looks guild membership up from disk
const C = await import('../src/circle.ts');
assert.equal(G.shareToGuild(a, 1).err, 'no_battle', 'no finished battle to share yet');
const fight = { pub: { uid: a.userId, lineup: [], items: [] }, winner: a.userId, tvid: 'tv1', status: 0, battleType: 5 };
assert.equal(C.shareBattleToGuild(a, g.id, '', fight as never), '', 'a replay shared to the guild');
assert.equal(C.shareBattleToGuild(a, g.id, '', fight as never), 'already_shared', 'the same battle only once per guild board');
C.setGuildView(a.userId, true);
assert.ok(C.feed(a.userId, C.WORLD).some((t) => t.guild === g.id), 'in the guild view: the guild post');
C.setGuildView(a.userId, false);
assert.ok(!C.feed(a.userId, C.WORLD).some((t) => t.guild), 'World never shows guild posts');
const outsider = player();
savePlayer(outsider);
C.setGuildView(outsider.userId, true);
assert.ok(!C.feed(outsider.userId, C.WORLD).some((t) => t.guild), 'no guild, no guild view');
assert.equal(G.GUILD_TASKS.some((x) => x.conType === G.GUILD_POST), true);
// the post task counts on the poster's own record (a hook that saved a copy of its own was overwritten); Draft (battle type 7) counts
G.registerGuilds();
{
  const ga = (a as any).guild;
  ga.tasks = { day: { key: G.dayKey(), guild: g.id, list: [{ id: 8, step: 0, claimed: false }, { id: 2, step: 0, claimed: false }] }, week: { key: G.weekKey(), guild: g.id, list: [] } };
  assert.equal(C.shareBattleToGuild(a, g.id, '', { ...fight, tvid: 'tv2' } as never), '');
  assert.equal(ga.tasks.day.list[0].step, 1, 'a guild board post counts');
  for (const battleType of [4, 5, 7]) G.guildTaskProgress(a, 13, 1, { battleType, won: battleType !== 5 });
  assert.equal(ga.tasks.day.list[1].step, 1, 'a Draft win counts, a tutorial win or a lost battle does not');
}

// red dots (push 9134): finished tasks, a full chest and applications reach the players online at once, each change once
{
  const { sessions } = await import('../src/game.ts');
  const boss = player(), mate = player(), guest = player();
  const dg = G.createGuild(boss, settings('Dot Den', { joinMode: 0 })).guild!;
  savePlayer(boss);
  G.joinGuild(mate, dg.id);
  savePlayer(mate);
  const sent: { uid: number; tasks: number; chests: number; requests: number }[] = [];
  for (const p of [boss, mate]) sessions.add({ userId: p.userId, socket: { destroyed: false }, send: (id: number, b: any) => { if (id === 9134) sent.push({ uid: p.userId, ...b }); } } as any);
  const last = (p: { userId: number }) => sent.filter((x) => x.uid === p.userId).at(-1);
  savePlayer(boss);
  assert.equal(sent.length, 0, 'nothing before the login push');
  const tasks = (p: any, step: number) => { p.guild.tasks = { day: { key: G.dayKey(), guild: dg.id, list: [{ id: 2, step, claimed: false }] }, week: { key: G.weekKey(), guild: dg.id, list: [] } }; };
  tasks(boss, 0); tasks(mate, 0);
  savePlayer(boss); savePlayer(mate);
  G.pushGuildDots(boss, true); G.pushGuildDots(mate, true);
  assert.deepEqual(last(boss), { uid: boss.userId, tasks: 0, chests: 0, requests: 0 });
  tasks(boss, 99); savePlayer(boss); savePlayer(boss);
  assert.equal(last(boss)!.tasks, 1, 'a finished task');
  assert.equal(sent.length, 3, 'an unchanged state is not sent again');
  assert.equal(G.claimTask(boss, 2).err, ''); savePlayer(boss);
  assert.equal(last(boss)!.tasks, 0, 'claimed');
  dg.joinMode = 1;
  assert.equal(G.joinGuild(guest, dg.id).result, 2);
  assert.equal(last(boss)!.requests, 1, 'the leader sees the application');
  assert.equal(last(mate)!.requests, 0, 'a member does not');
  assert.equal(G.decideApp(boss, guest.userId, true).err, '');
  assert.equal(last(boss)!.requests, 0, 'decided');
  G.addCheese(dg, boss.userId, 1);
  G.addCheese(dg, mate.userId, 1_000_000);
  assert.equal(last(boss)!.chests, 2, 'a chest filled by another member');
  assert.equal(last(mate)!.chests, 2);
  sessions.clear();
}

// the last one out disbands
const solo = player();
const sg = G.createGuild(solo, settings('Solo Den')).guild!;
G.leaveGuild(solo);
assert.equal(G.guildById(sg.id), undefined, 'empty guild is gone');

console.log('guilds: create, join, roles, tasks, chests, claims, ranking, disband: all checks passed');
process.exit(0);
