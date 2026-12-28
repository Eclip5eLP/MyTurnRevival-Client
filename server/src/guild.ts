// Guilds (revival feature: the 2.1 client only had a "Guilds aren't available yet" toast). Client: content/lua/Guild.lua (built
// with RevivalUI.lua; no C# changes). Plan and decisions: docs/plans/guilds.html.
//
// Rules: up to 50 members; roles leader (1), officers (any number), members. The first guild a player creates is free, every
// later one costs economy.json guilds.createCost crystals (default 100). Joining: anyone who meets the minimum level, or by
// application (officers / the leader decide; applications expire after 3 days, at most 5 open per player). No waiting time when
// switching guilds: instead each player can claim one weekly and one monthly chest per reset, in whichever guild.
// Activity: guild tasks (3 daily + 3 weekly, the same for everyone in a guild, rolled per guild and period) pay guild cheese,
// which only fills the guild's chests: the weekly chest (resets Monday 00:00 UTC) and the monthly chest (the 1st, 00:00 UTC) fill
// together. Targets grow with the guild: perMember x max(minMembers, members) (160 / 500 x max(10, n)); a chest keeps the
// perMember it started with, and its target is fixed once it is full. A full chest can be claimed by every member who gave at
// least 1 guild cheese to it, until 7 days after its
// period ended. Rewards (economy.json guilds.chests): gold, crystals and keys, plus a cosmetic from the collection shop's random
// pool (Cfg_Shop shopType 2, not owned yet) with chance cosmeticChance (weekly low, monthly high).
// Ranking: this season (= calendar month, like Ranked) by the sum of members' Ranked points, or by wins (Standard / Ranked /
// Draft) earned while in the guild, this season or all time.
// Leader hand-over after 14 days offline: built, off (economy.json guilds.inactiveLeaderDays = 0).
//
// Messages (revival-only, 9120-9139; schemas below and in Guild.lua):
//   9120 {} -> {inGuild, guild, createCost, browse[]}            my guild, or a random selection to join
//   9121 {search} -> {list[]}                                     search by name / ID ('' = a new random selection)
//   9122 {guildId} -> {guild}                                     a guild's public page (members, no chests / tasks)
//   9123 {name, desc, icon, joinMode, minLevel} -> {err, guildId} create          9124 same -> {err}  edit (leader / officers)
//   9125 {guildId} -> {err, result 1 joined / 2 applied}  9126 {} -> {err} leave    9127 {userId, action} -> {err}
//        actions: 1 make officer, 2 make member, 3 remove from the guild, 4 hand leadership over
//   9128 {} -> {list[]} applications                9129 {userId, accept} -> {err}
//   9130 {} -> {tasks[], dayEnd, weekEnd}            9131 {id} -> {err, cheese} claim a finished guild task
//   9132 {type 1 week / 2 month, period} -> {err} claim a chest (items via 1604: the game's "Received Items" popup + bag refresh)
//   9133 {scope 1 season / 2 all time, by 1 points / 2 wins} -> {rows[], myRank, myScore}
//   push 9134 {tasks, chests, requests} red dots: finished tasks, full chests, applications waiting
//   push 9135 {userId, guildId, name, icon} after a profile answer (1608): the profile's guild badge
//   9137 {kind} -> {err}          share to the guild board: 1 my last finished battle (result screen); 2 a replay dialog: my next
//                                 battle share (the game's share window, 1931) goes to the guild board (circle.ts); 3 cancels 2
//                                 (replay dialog, circle.ts 1938); a battle post in the Circle, guild only
//   9139 {on} -> {on}             the Circle's Guild tab: the player's guild view on / off (circle.ts setGuildView)
// Errors are short strings (err), the client words them.
import protobuf from 'protobufjs';
import { on, sessionOf, type Session } from './game.ts';
import { root } from './proto.ts';
import { log } from './log.ts';
import { table } from './cfg.ts';
import { loadPlayer, savePlayer, saveHooks, addItem, type PlayerRecord } from './players.ts';
import { grant, resolveAward, isReleased, type ItemGrant } from './awards.ts';
import { economy, ITEM_CRYSTAL } from './economy.ts';
import { rankOf, STANDARD, RANKED, PEAK } from './arena.ts';
import { battleEndHooks } from './battle.ts';
import { progressHooks, taskMatches, type TaskEvent } from './tasks.ts';
import { event } from './admin.ts';
import { profileHooks } from './lobby.ts';
import { guildPostHooks, redirectBattleShare, setCircleGuildLookup, setGuildView, shareBattleToGuild } from './circle.ts';
import { jsonStore, nowSec, cleanText } from './social_store.ts';
import { cleanName, shownName } from './names.ts';
import { n } from './util.ts';

export const GUILD_PROTO = `syntax = "proto3";
package Protocol;
message GuildBrief { int32 id = 1; string name = 2; string desc = 3; int32 icon = 4; int32 members = 5; int32 max = 6;
  int32 joinMode = 7; int32 minLevel = 8; string leader = 9; int32 canJoin = 10; }
message GuildMember { int32 userId = 1; string name = 2; int32 level = 3; int32 role = 4; string rank = 5; int32 weekCheese = 6;
  int32 online = 7; int32 lastSeen = 8; int32 avatar = 9; string avatarIcon = 10; string frameIcon = 11; string rankIcon = 12; }
message GuildChest { int32 type = 1; string period = 2; int32 cheese = 3; int32 target = 4; int32 endTime = 5; int32 full = 6;
  int32 mine = 7; int32 state = 8; int32 claimUntil = 9; }
message GuildFull { GuildBrief brief = 1; repeated GuildMember members = 2; int32 myRole = 3; repeated GuildChest chests = 4;
  int32 applications = 5; int32 myWeekCheese = 6; int32 myRankWeek = 7; int32 created = 8; int32 seasonWins = 9; }
message GuildTask { int32 id = 1; int32 period = 2; int32 kind = 3; int32 target = 4; int32 step = 5; int32 cheese = 6;
  int32 claimed = 7; int32 para = 8; }
message GuildRankRow { int32 rank = 1; GuildBrief guild = 2; int32 score = 3; }
message request9120 { }
message response9120 { int32 inGuild = 1; GuildFull guild = 2; int32 createCost = 3; repeated GuildBrief browse = 4; int32 maxMembers = 5;
  int32 seasonEnd = 6; }
message request9121 { string search = 1; }
message response9121 { repeated GuildBrief list = 1; }
message request9122 { int32 guildId = 1; }
message response9122 { GuildFull guild = 1; }
message request9123 { string name = 1; string desc = 2; int32 icon = 3; int32 joinMode = 4; int32 minLevel = 5; }
message response9123 { string err = 1; int32 guildId = 2; }
message request9124 { string name = 1; string desc = 2; int32 icon = 3; int32 joinMode = 4; int32 minLevel = 5; }
message response9124 { string err = 1; }
message request9125 { int32 guildId = 1; }
message response9125 { string err = 1; int32 result = 2; }
message request9126 { }
message response9126 { string err = 1; }
message request9127 { int32 userId = 1; int32 action = 2; }
message response9127 { string err = 1; }
message request9128 { }
message response9128 { repeated GuildMember list = 1; }
message request9129 { int32 userId = 1; int32 accept = 2; }
message response9129 { string err = 1; }
message request9130 { }
message response9130 { repeated GuildTask tasks = 1; int32 dayEnd = 2; int32 weekEnd = 3; }
message request9131 { int32 id = 1; }
message response9131 { string err = 1; int32 cheese = 2; }
message request9132 { int32 type = 1; string period = 2; }
message response9132 { string err = 1; }
message request9133 { int32 scope = 1; int32 by = 2; }
message response9133 { repeated GuildRankRow rows = 1; int32 myRank = 2; int32 myScore = 3; }
message response9134 { int32 tasks = 1; int32 chests = 2; int32 requests = 3; }
message response9135 { int32 userId = 1; int32 guildId = 2; string name = 3; int32 icon = 4; }
message request9137 { string text = 1; int32 kind = 2; }
message response9137 { string err = 1; }
message request9139 { int32 on = 1; }
message response9139 { int32 on = 1; }
`;
protobuf.parse(GUILD_PROTO, root, { keepCase: true });
root.resolveAll();

export const MAX_MEMBERS = 50;
const APP_DAYS = 3;
const MAX_APPS = 5;
const CLAIM_DAYS = 7;
/** A guild icon = tint * 100 + emblem: emblems 1..EMBLEMS are the unused 2.1 SglPic_Badge pictures, tints 0..TINTS-1 (Guild.lua
 *  TINTS). */
export const EMBLEMS = 13;
export const TINTS = 8;
export function cleanIcon(v: unknown): number {
  const x = n(v);
  const emblem = x % 100, tint = Math.floor(x / 100);
  return (tint >= 0 && tint < TINTS ? tint : 0) * 100 + (emblem >= 1 && emblem <= EMBLEMS ? emblem : 1);
}
const LEADER = 2;
const OFFICER = 1;
const MEMBER = 0;
const BROWSE_COUNT = 10;

// ------------------------------------------------------------------------------------------------------------ settings
interface ChestCfg { perMember: number; rewards: ItemGrant[]; cosmeticChance: number }
interface GuildCfg { createCost: number; minMembers: number; inactiveLeaderDays: number; week: ChestCfg; month: ChestCfg }
// item ids as literals: guild.ts and admin.ts import each other, so imported constants may not be set yet at load (120601 =
// crystals, 120600 gold, 120637 Star Key, 120608 Cosmic Key)
const DEFAULTS: GuildCfg = {
  createCost: 100,
  minMembers: 10,
  inactiveLeaderDays: 0, // off; 14 to turn the hand-over on
  week: { perMember: 160, rewards: [{ itemId: 120600, num: 1500 }, { itemId: 120601, num: 30 }, { itemId: 120637, num: 5 }, { itemId: 120608, num: 1 }], cosmeticChance: 0.1 },
  month: { perMember: 500, rewards: [{ itemId: 120600, num: 4500 }, { itemId: 120601, num: 80 }, { itemId: 120637, num: 10 }, { itemId: 120608, num: 5 }], cosmeticChance: 0.75 },
};
export function guildCfg(): GuildCfg {
  const g = (economy() as { guilds?: Partial<GuildCfg> }).guilds ?? {};
  return { ...DEFAULTS, ...g, week: { ...DEFAULTS.week, ...(g.week ?? {}) }, month: { ...DEFAULTS.month, ...(g.month ?? {}) } };
}

// ----------------------------------------------------------------------------------------------------------- periods
const DAY = 86400;
export function dayKey(t = nowSec()) { return new Date(t * 1000).toISOString().slice(0, 10); }
/** Monday (UTC) of the week of t, as YYYY-MM-DD. */
export function weekKey(t = nowSec()) {
  const d = new Date(t * 1000);
  const back = (d.getUTCDay() + 6) % 7;
  return new Date(Date.UTC(d.getUTCFullYear(), d.getUTCMonth(), d.getUTCDate() - back)).toISOString().slice(0, 10);
}
export function monthKey(t = nowSec()) { return new Date(t * 1000).toISOString().slice(0, 7); }
const keyStart = (k: string) => Math.floor(Date.parse(k.length === 7 ? `${k}-01T00:00:00Z` : `${k}T00:00:00Z`) / 1000);
export function periodEnd(type: 'week' | 'month', key: string) {
  if (type === 'week') return keyStart(key) + 7 * DAY;
  const d = new Date(keyStart(key) * 1000);
  return Math.floor(Date.UTC(d.getUTCFullYear(), d.getUTCMonth() + 1, 1) / 1000);
}
const currentKey = (type: 'week' | 'month', t = nowSec()) => (type === 'week' ? weekKey(t) : monthKey(t));

// --------------------------------------------------------------------------------------------------------------- data
/** per: guild cheese per member as it was when the chest started (chests from before 2026-12-28 have none: OLD_PER_MEMBER). */
export interface Chest { period: string; cheese: number; target: number; fullAt: number; by: Record<string, number>; per?: number }
const OLD_PER_MEMBER = { week: 60, month: 240 };
interface Member { joined: number; role: number }
export interface Guild {
  id: number; name: string; desc: string; icon: number; joinMode: number; minLevel: number; created: number;
  members: Record<string, Member>;
  apps: Record<string, number>;
  /** current and previous period per type (the previous stays claimable for CLAIM_DAYS after it ended) */
  chests: { week: Chest[]; month: Chest[] };
  wins: { season: string; n: number; all: number };
}
interface Db { next: number; guilds: Record<string, Guild> }
const store = jsonStore<Db>('guilds', () => ({ next: 1, guilds: {} }));
const db = () => store.get();
export const saveGuilds = () => store.save();

/** The per-player part (PlayerRecord.guild). */
export interface PlayerGuild {
  id: number;
  created: number;
  /** the period of the chest claimed per type, and in which guild (one claim per type and reset, whichever guild) */
  claims: { week?: string; month?: string; weekGuild?: number; monthGuild?: number };
  /** Every chest claimed, "week:<period>" / "month:<period>" -> the guild it was claimed in. claims (above) only held the latest
   *  one, so last week's chest (claimable 7 days longer) and this week's took turns being "not claimed": claimed over and over
   *  (live 2026-12-14: 2,719 claims by one player). */
  claimed?: Record<string, number>;
  tasks?: { day?: TaskSet; week?: TaskSet };
}
interface TaskSet { key: string; guild: number; list: { id: number; step: number; claimed: boolean }[] }
export function pg(p: PlayerRecord): PlayerGuild {
  const r = p as PlayerRecord & { guild?: PlayerGuild };
  r.guild ??= { id: 0, created: 0, claims: {} };
  r.guild.claims ??= {};
  return r.guild;
}

export const guildById = (id: number): Guild | undefined => db().guilds[String(id)];
export function guildOf(p: PlayerRecord): Guild | undefined {
  const g = pg(p);
  const gu = g.id ? guildById(g.id) : undefined;
  if (g.id && (!gu || !gu.members[String(p.userId)])) g.id = 0; // disbanded or removed while away
  return g.id ? gu : undefined;
}
const memberIds = (g: Guild) => Object.keys(g.members).map(Number);
const roleOf = (g: Guild, uid: number) => g.members[String(uid)]?.role ?? -1;
const leaderOf = (g: Guild) => memberIds(g).find((u) => g.members[String(u)].role === LEADER) ?? 0;
const sameName = (a: string, b: string) => a.trim().toLowerCase() === b.trim().toLowerCase();

// ---------------------------------------------------------------------------------------------------------- chests
function chestTarget(g: Guild, type: 'week' | 'month', c: Chest) {
  return (c.per ?? OLD_PER_MEMBER[type]) * Math.max(guildCfg().minMembers, memberIds(g).length);
}
/** The chest of the current period (rolled over when the period changed; the previous one is kept for claiming). */
function currentChest(g: Guild, type: 'week' | 'month', t = nowSec()): Chest {
  const key = currentKey(type, t);
  const list = (g.chests[type] ??= []);
  let c = list.find((x) => x.period === key);
  if (!c) {
    c = { period: key, cheese: 0, target: 0, fullAt: 0, by: {}, per: guildCfg()[type].perMember };
    list.push(c);
    list.sort((a, b) => keyStart(a.period) - keyStart(b.period));
    while (list.length > 2) list.shift();
  }
  if (!c.fullAt) c.target = chestTarget(g, type, c);
  return c;
}
/** Guild cheese from a member: both chests fill. */
export function addCheese(g: Guild, uid: number, amount: number, t = nowSec()) {
  if (amount <= 0) return;
  for (const type of ['week', 'month'] as const) {
    const c = currentChest(g, type, t);
    c.cheese += amount;
    c.by[String(uid)] = (c.by[String(uid)] ?? 0) + amount;
    if (!c.fullAt && c.cheese >= c.target) { c.fullAt = t; pushDotsTo(g); }
  }
}
/** 0 filling, 1 claimable, 2 claimed, 3 not for you (gave nothing / claimed this period's chest in another guild), 4 expired. */
/** The guild a chest of this type and period was claimed in by the player, or undefined (saves from before `claimed` too). */
function claimedIn(p: PlayerRecord, type: 'week' | 'month', period: string): number | undefined {
  const pgx = pg(p);
  if (pgx.claimed) return pgx.claimed[`${type}:${period}`];
  // a save from before `claimed`: only the latest claim is known, and the exploit took turns between two chests, so every
  // period up to it counts as claimed (a chest skipped back then cannot be claimed late; it expires within 7 days anyway)
  const last = pgx.claims[type];
  return last && keyStart(period) <= keyStart(last) ? pgx.claims[`${type}Guild`] ?? 0 : undefined;
}
function chestState(g: Guild, p: PlayerRecord, type: 'week' | 'month', c: Chest, t = nowSec()): number {
  const where = claimedIn(p, type, c.period);
  const claimed = where !== undefined;
  if (claimed && where === g.id) return 2;
  if (!c.fullAt) return t >= periodEnd(type, c.period) ? 4 : 0;
  if (t >= periodEnd(type, c.period) + CLAIM_DAYS * DAY) return 4;
  if (claimed || !(c.by[String(p.userId)] > 0)) return 3;
  return 1;
}
function chestsMsg(g: Guild, p: PlayerRecord, t = nowSec()) {
  const out: Record<string, unknown>[] = [];
  for (const type of ['week', 'month'] as const) {
    const cur = currentChest(g, type, t);
    for (const c of g.chests[type]) {
      const state = chestState(g, p, type, c, t);
      if (c !== cur && state !== 1) continue; // a past chest is only shown while it can be claimed
      out.push({ type: type === 'week' ? 1 : 2, period: c.period, cheese: c.cheese, target: c.target, endTime: periodEnd(type, c.period),
        full: c.fullAt ? 1 : 0, mine: c.by[String(p.userId)] ?? 0, state, claimUntil: periodEnd(type, c.period) + CLAIM_DAYS * DAY });
    }
  }
  return out;
}

/** A cosmetic the player doesn't own yet from the collection shop's random pool (Cfg_Shop shopType 2), or null. */
export function randomCosmetic(p: PlayerRecord): ItemGrant | null {
  const owned = new Set(p.items.filter((x) => x.itemnum > 0).map((x) => x.itemid));
  const pool: ItemGrant[] = [];
  for (const r of Object.values(table('Cfg_Shop_Json'))) {
    if (n(r.shopType) !== 2 || n(r.needConNum) >= 999999999) continue;
    for (const id of [...((r.commonAwardIds as number[]) ?? []), ...((r.specialAwardIds as number[]) ?? [])]) {
      for (const it of resolveAward(id)) {
        if (it.itemId && isReleased(it.itemId) && !owned.has(it.itemId) && !pool.some((x) => x.itemId === it.itemId)) pool.push({ itemId: it.itemId, num: 1 });
      }
    }
  }
  return pool.length ? pool[Math.floor(Math.random() * pool.length)] : null;
}

export function claimChest(p: PlayerRecord, typeNum: number, period: string, t = nowSec()): { err: string; items?: ItemGrant[] } {
  const g = guildOf(p);
  if (!g) return { err: 'not_member' };
  const type = typeNum === 2 ? 'month' : 'week';
  currentChest(g, type, t);
  const c = g.chests[type].find((x) => x.period === period);
  if (!c) return { err: 'not_found' };
  const st = chestState(g, p, type, c, t);
  if (st === 0) return { err: 'not_full' };
  if (st === 2) return { err: 'claimed' };
  if (st === 4) return { err: 'expired' };
  if (st === 3) return { err: claimedIn(p, type, c.period) !== undefined ? 'claimed_elsewhere' : 'no_cheese' };
  const cfg = guildCfg()[type];
  const items = cfg.rewards.map((x) => ({ ...x }));
  if (Math.random() < cfg.cosmeticChance) {
    const cos = randomCosmetic(p);
    if (cos) items.push(cos);
  }
  const pgx = pg(p);
  if (!pgx.claimed) { // first claim since `claimed` exists: write down what the old fields imply, for both types
    const known: Record<string, number> = {};
    for (const ty of ['week', 'month'] as const) {
      for (const x of g.chests[ty]) { const w = claimedIn(p, ty, x.period); if (w !== undefined) known[`${ty}:${x.period}`] = w; }
      const last = pgx.claims[ty];
      if (last) known[`${ty}:${last}`] = pgx.claims[`${ty}Guild`] ?? 0;
    }
    pgx.claimed = known;
  }
  pgx.claims[type] = c.period;
  pgx.claims[`${type}Guild`] = g.id;
  pgx.claimed[`${type}:${c.period}`] = g.id;
  // drop claims older than any chest that can still be claimed (a month and its 7 claim days at most)
  for (const k of Object.keys(pgx.claimed)) if (keyStart(k.slice(k.indexOf(':') + 1)) < t - 70 * DAY) delete pgx.claimed[k];
  return { err: '', items };
}

// ----------------------------------------------------------------------------------------------------------- tasks
/** Guild-only task condition: a post on the guild board. */
export const GUILD_POST = 901;
/** Guild task kinds: Cfg_Task-like condition rows (conType / conPara3 / mods as tasks.ts reads them). */
export interface GuildTaskDef { id: number; period: 'day' | 'week'; conType: number; target: number; para?: number; mods?: string; cheese: number }
/** Battles that count: Standard and Ranked (5), Draft (6, and 7 = the Draft card, which is what players use). */
const MODES = '5;6;7';
export const GUILD_TASKS: GuildTaskDef[] = [
  // daily
  { id: 1, period: 'day', conType: 13, target: 3, para: 0, mods: MODES, cheese: 20 }, // play 3 battles
  { id: 2, period: 'day', conType: 13, target: 2, para: 1, mods: MODES, cheese: 30 }, // win 2 battles
  { id: 3, period: 'day', conType: 7, target: 2000, mods: MODES, cheese: 20 }, // deal 2,000 damage
  { id: 4, period: 'day', conType: 9, target: 800, mods: MODES, cheese: 20 }, // heal 800
  { id: 5, period: 'day', conType: 1, target: 6, mods: MODES, cheese: 20 }, // defeat 6 heroes
  { id: 6, period: 'day', conType: 8, target: 600, mods: MODES, cheese: 20 }, // shield 600
  { id: 7, period: 'day', conType: 103, target: 1, cheese: 10 }, // log in
  { id: 8, period: 'day', conType: GUILD_POST, target: 1, cheese: 10 }, // post on the guild board
  // weekly
  { id: 101, period: 'week', conType: 13, target: 15, para: 1, mods: MODES, cheese: 120 }, // win 15 battles
  { id: 102, period: 'week', conType: 13, target: 25, para: 0, mods: MODES, cheese: 100 }, // play 25 battles
  { id: 103, period: 'week', conType: 7, target: 5000, mods: MODES, cheese: 100 }, // deal 5,000 damage
  { id: 104, period: 'week', conType: 1, target: 50, mods: MODES, cheese: 100 }, // defeat 50 heroes
  { id: 105, period: 'week', conType: 12, target: 10, cheese: 80 }, // summon 10 times
  { id: 106, period: 'week', conType: 9, target: 5000, mods: MODES, cheese: 100 }, // heal 5,000
];
const TASKS_PER_PERIOD = 3;
const taskDef = (id: number) => GUILD_TASKS.find((x) => x.id === id);

/** The guild's tasks of a period: the same 3 for everyone in the guild (seeded by guild and period). */
function rollTasks(guildId: number, period: 'day' | 'week', key: string): number[] {
  const pool = GUILD_TASKS.filter((x) => x.period === period).map((x) => x.id);
  let seed = 0;
  for (const ch of `${guildId}:${key}`) seed = (seed * 31 + ch.charCodeAt(0)) >>> 0;
  const rnd = () => { seed = (seed * 1103515245 + 12345) >>> 0; return seed / 4294967296; };
  const out: number[] = [];
  while (out.length < Math.min(TASKS_PER_PERIOD, pool.length)) {
    const id = pool[Math.floor(rnd() * pool.length)];
    if (!out.includes(id)) out.push(id);
  }
  return out;
}
function taskSet(p: PlayerRecord, g: Guild, period: 'day' | 'week', t = nowSec()): TaskSet {
  const pgx = pg(p);
  pgx.tasks ??= {};
  const key = period === 'day' ? dayKey(t) : weekKey(t);
  let s = pgx.tasks[period];
  if (!s || s.key !== key || s.guild !== g.id) {
    s = { key, guild: g.id, list: rollTasks(g.id, period, key).map((id) => ({ id, step: 0, claimed: false })) };
    pgx.tasks[period] = s;
  }
  // "log in" (conType 103): every caller is a player who is in the game, so being here is the login. It only counted at the
  // TCP login before, so a guild joined later that day, or a day that rolled over while online, left it at 0/1 (live report
  // 2026-12-06).
  for (const x of s.list) {
    const d = taskDef(x.id);
    if (d?.conType === 103 && !x.claimed) x.step = d.target;
  }
  return s;
}
/** tasks.ts progress hook: every running guild task of this condition type. */
export function guildTaskProgress(p: PlayerRecord, conType: number, amount: number, ev: TaskEvent) {
  const g = guildOf(p);
  if (!g || amount <= 0) return;
  for (const period of ['day', 'week'] as const) {
    for (const x of taskSet(p, g, period).list) {
      const d = taskDef(x.id);
      if (!d || x.claimed || d.conType !== conType || x.step >= d.target) continue;
      if (!taskMatches({ conType: d.conType, conPara1: d.target, conPara3: d.para ?? 0, mods: d.mods ?? '' }, ev)) continue;
      x.step = Math.min(d.target, x.step + amount);
    }
  }
}
function tasksMsg(p: PlayerRecord, g: Guild, t = nowSec()) {
  const out: Record<string, unknown>[] = [];
  for (const period of ['day', 'week'] as const) {
    for (const x of taskSet(p, g, period, t).list) {
      const d = taskDef(x.id)!;
      out.push({ id: x.id, period: period === 'day' ? 1 : 2, kind: d.conType, target: d.target, step: Math.min(x.step, d.target), cheese: d.cheese, claimed: x.claimed ? 1 : 0, para: d.para ?? 0 });
    }
  }
  return out;
}
export function claimTask(p: PlayerRecord, id: number, t = nowSec()): { err: string; cheese?: number } {
  const g = guildOf(p);
  if (!g) return { err: 'not_member' };
  const d = taskDef(id);
  if (!d) return { err: 'not_found' };
  const x = taskSet(p, g, d.period, t).list.find((y) => y.id === id);
  if (!x) return { err: 'not_found' };
  if (x.claimed) return { err: 'claimed' };
  if (x.step < d.target) return { err: 'not_done' };
  x.claimed = true;
  addCheese(g, p.userId, d.cheese, t);
  return { err: '', cheese: d.cheese };
}

// ------------------------------------------------------------------------------------------------------- messages
function canJoin(g: Guild, p: PlayerRecord | null): number {
  if (memberIds(g).length >= MAX_MEMBERS) return 2;
  if (p && p.playerLv < g.minLevel) return 3;
  return g.joinMode === 1 ? 1 : 0;
}
export function briefMsg(g: Guild, p?: PlayerRecord | null) {
  const leader = loadPlayer(leaderOf(g));
  return { id: g.id, name: g.name, desc: g.desc, icon: g.icon, members: memberIds(g).length, max: MAX_MEMBERS, joinMode: g.joinMode,
    minLevel: g.minLevel, leader: leader ? shownName(leader.userId, leader.nickname, leader) : '', canJoin: canJoin(g, p ?? null) };
}
export function rankRow(p: PlayerRecord) {
  const r = rankOf(p, STANDARD);
  return Object.values(table('Cfg_Rank_Json')).find((x) => n(x.mods) === STANDARD && n(x.rank) === r.rank);
}
/** a Cfg_Language key: the client words it (Guild.lua) */
const rankName = (p: PlayerRecord) => String(rankRow(p)?.rankName_language ?? '');
/** Sprite paths of a player's portrait and frame (Base.avatar = "<portrait item>_<frame item>"; Cfg_Item.icon, "path|index"). */
export function avatarIcons(p: PlayerRecord | null) {
  const [portrait, frame] = String(p?.avatar ?? '').split('_').map(Number);
  const icon = (id: number) => String(table('Cfg_Item_Json')[id]?.avatarIcon || table('Cfg_Item_Json')[id]?.icon || '');
  return { avatarIcon: icon(portrait), frameIcon: icon(frame) };
}
function memberMsg(g: Guild, uid: number, wk: Chest | undefined) {
  const p = loadPlayer(uid);
  const s = sessionOf(uid);
  return { userId: uid, name: p ? shownName(uid, p.nickname, p) : '', level: p?.playerLv ?? 0, role: roleOf(g, uid), rank: p ? rankName(p) : '',
    weekCheese: wk?.by[String(uid)] ?? 0, online: s ? 1 : 0, lastSeen: seenOf(p), avatar: 0,
    ...avatarIcons(p), rankIcon: p ? String(rankRow(p)?.rankIcon ?? '') : '' };
}
export function fullMsg(g: Guild, p: PlayerRecord, own: boolean) {
  const wk = currentChest(g, 'week');
  const members = memberIds(g).map((u) => memberMsg(g, u, wk))
    .sort((a, b) => b.role - a.role || b.weekCheese - a.weekCheese || a.name.localeCompare(b.name));
  const mine = wk.by[String(p.userId)] ?? 0;
  return {
    brief: briefMsg(g, p), members, myRole: own ? roleOf(g, p.userId) : -1, chests: own ? chestsMsg(g, p) : [],
    applications: own && roleOf(g, p.userId) >= OFFICER ? Object.keys(g.apps).length : 0, myWeekCheese: own ? mine : 0,
    myRankWeek: own ? members.filter((m) => m.weekCheese > mine).length + 1 : 0, created: g.created,
    seasonWins: g.wins.season === monthKey() ? g.wins.n : 0,
  };
}
function browse(p: PlayerRecord, search = ''): Record<string, unknown>[] {
  const all = Object.values(db().guilds);
  const q = search.trim().toLowerCase();
  if (q) {
    return all.filter((g) => String(g.id) === q || g.name.toLowerCase().includes(q)).slice(0, 30).map((g) => briefMsg(g, p));
  }
  // a random selection, open guilds first
  const open = all.filter((g) => canJoin(g, p) !== 2).sort(() => Math.random() - 0.5);
  const full = all.filter((g) => canJoin(g, p) === 2).sort(() => Math.random() - 0.5);
  return [...open, ...full].slice(0, BROWSE_COUNT).map((g) => briefMsg(g, p));
}

// ----------------------------------------------------------------------------------------------------------- actions
function checkSettings(r: { name?: string; desc?: string; icon?: number; joinMode?: number; minLevel?: number }, self?: Guild) {
  const name = cleanName(cleanText(r.name, 32));
  if ([...name].length < 3 || [...name].length > 16) return { err: 'name_length' };
  if (Object.values(db().guilds).some((g) => g !== self && sameName(g.name, name))) return { err: 'name_taken' };
  const desc = cleanName(cleanText(r.desc, 240)).slice(0, 120);
  const icon = cleanIcon(r.icon);
  const minLevel = Math.min(200, Math.max(1, n(r.minLevel) || 1));
  return { err: '', name, desc, icon, joinMode: n(r.joinMode) === 1 ? 1 : 0, minLevel };
}
export function createCost(p: PlayerRecord) { return pg(p).created > 0 ? guildCfg().createCost : 0; }

export function createGuild(p: PlayerRecord, r: Parameters<typeof checkSettings>[0], t = nowSec()): { err: string; guild?: Guild; cost?: number } {
  if (guildOf(p)) return { err: 'in_guild' };
  const s = checkSettings(r);
  if (s.err) return { err: s.err };
  const cost = createCost(p);
  const have = p.items.find((i) => i.itemid === ITEM_CRYSTAL)?.itemnum ?? 0;
  if (have < cost) return { err: 'no_crystals' };
  const d = db();
  const id = d.next++;
  const g: Guild = { id, name: s.name!, desc: s.desc!, icon: s.icon!, joinMode: s.joinMode!, minLevel: s.minLevel!, created: t,
    members: { [String(p.userId)]: { joined: t, role: LEADER } }, apps: {}, chests: { week: [], month: [] }, wins: { season: monthKey(t), n: 0, all: 0 } };
  d.guilds[String(id)] = g;
  if (cost) addItem(p, ITEM_CRYSTAL, -cost);
  const x = pg(p);
  x.id = id;
  x.created += 1;
  dropApps(p.userId);
  return { err: '', guild: g, cost };
}
export function editGuild(p: PlayerRecord, r: Parameters<typeof checkSettings>[0]): { err: string } {
  const g = guildOf(p);
  if (!g) return { err: 'not_member' };
  if (roleOf(g, p.userId) < OFFICER) return { err: 'not_allowed' };
  const s = checkSettings({ ...r, name: roleOf(g, p.userId) === LEADER && r.name ? r.name : g.name }, g);
  if (s.err) return { err: s.err };
  Object.assign(g, { name: s.name, desc: s.desc, icon: s.icon, joinMode: s.joinMode, minLevel: s.minLevel });
  return { err: '' };
}
/** Remove a player's open applications everywhere (they joined or created a guild). */
function dropApps(uid: number) {
  for (const g of Object.values(db().guilds)) if (g.apps[String(uid)]) { delete g.apps[String(uid)]; pushDotsTo(g); }
}
function addMember(g: Guild, p: PlayerRecord, t = nowSec()) {
  g.members[String(p.userId)] = { joined: t, role: MEMBER };
  pg(p).id = g.id;
  dropApps(p.userId);
}
export function joinGuild(p: PlayerRecord, gid: number, t = nowSec()): { err: string; result?: number } {
  if (guildOf(p)) return { err: 'in_guild' };
  const g = guildById(gid);
  if (!g) return { err: 'not_found' };
  const c = canJoin(g, p);
  if (c === 2) return { err: 'full' };
  if (c === 3) return { err: 'level' };
  if (c === 0) { addMember(g, p, t); return { err: '', result: 1 }; }
  expireApps(t);
  const mine = Object.values(db().guilds).filter((x) => x.apps[String(p.userId)]).length;
  if (!g.apps[String(p.userId)] && mine >= MAX_APPS) return { err: 'too_many_apps' };
  g.apps[String(p.userId)] = t;
  pushDotsTo(g);
  return { err: '', result: 2 };
}
function expireApps(t = nowSec()) {
  for (const g of Object.values(db().guilds)) for (const [u, at] of Object.entries(g.apps)) if (at + APP_DAYS * DAY < t) delete g.apps[u];
}
/** Leave (the leader hands over to the most senior officer, else the most senior member; the last one out disbands). */
export function leaveGuild(p: PlayerRecord): { err: string } {
  const g = guildOf(p);
  if (!g) return { err: 'not_member' };
  removeMember(g, p.userId);
  pg(p).id = 0;
  return { err: '' };
}
function removeMember(g: Guild, uid: number) {
  const wasLeader = roleOf(g, uid) === LEADER;
  delete g.members[String(uid)];
  const rest = memberIds(g);
  if (!rest.length) { delete db().guilds[String(g.id)]; log.game(`guild ${g.id} (${g.name}) disbanded`); return; }
  if (wasLeader) promoteSuccessor(g);
}
function promoteSuccessor(g: Guild, exclude = 0) {
  const pick = memberIds(g).filter((u) => u !== exclude)
    .sort((a, b) => roleOf(g, b) - roleOf(g, a) || g.members[String(a)].joined - g.members[String(b)].joined)[0];
  if (pick) g.members[String(pick)].role = LEADER;
  return pick;
}
export function memberAction(p: PlayerRecord, target: number, action: number): { err: string } {
  const g = guildOf(p);
  if (!g) return { err: 'not_member' };
  const me = roleOf(g, p.userId);
  const them = roleOf(g, target);
  if (them < 0) return { err: 'not_found' };
  if (target === p.userId) return { err: 'not_allowed' };
  switch (action) {
    case 1: // make officer
      if (me !== LEADER || them !== MEMBER) return { err: 'not_allowed' };
      g.members[String(target)].role = OFFICER;
      return { err: '' };
    case 2: // back to member
      if (me !== LEADER || them !== OFFICER) return { err: 'not_allowed' };
      g.members[String(target)].role = MEMBER;
      return { err: '' };
    case 3: { // remove: the leader anyone, officers only members
      if (!(me === LEADER || (me === OFFICER && them === MEMBER))) return { err: 'not_allowed' };
      removeMember(g, target);
      const tp = loadPlayer(target);
      if (tp) { pg(tp).id = 0; savePlayer(tp); }
      return { err: '' };
    }
    case 4: // hand leadership over
      if (me !== LEADER) return { err: 'not_allowed' };
      g.members[String(target)].role = LEADER;
      g.members[String(p.userId)].role = OFFICER;
      return { err: '' };
  }
  return { err: 'not_allowed' };
}
export function decideApp(p: PlayerRecord, uid: number, accept: boolean, t = nowSec()): { err: string } {
  const g = guildOf(p);
  if (!g) return { err: 'not_member' };
  if (roleOf(g, p.userId) < OFFICER) return { err: 'not_allowed' };
  expireApps(t);
  if (!g.apps[String(uid)]) return { err: 'not_found' };
  if (!accept) { delete g.apps[String(uid)]; pushDotsTo(g); return { err: '' }; }
  const ap = loadPlayer(uid);
  if (!ap) { delete g.apps[String(uid)]; return { err: 'not_found' }; }
  if (guildOf(ap)) { delete g.apps[String(uid)]; return { err: 'in_guild' }; }
  if (memberIds(g).length >= MAX_MEMBERS) return { err: 'full' };
  addMember(g, ap, t);
  savePlayer(ap);
  return { err: '' };
}
function appsMsg(p: PlayerRecord) {
  const g = guildOf(p);
  if (!g || roleOf(g, p.userId) < OFFICER) return [];
  expireApps();
  return Object.keys(g.apps).map(Number).map((u) => ({ ...memberMsg(g, u, undefined), role: -1, lastSeen: g.apps[String(u)] }));
}

/** When a player was last here: their last login day (players.ts sets lastLoginDate at every login; nothing kept a lastSeen
 * time, so the hand-over below fell back to the join date and would have demoted active leaders). 0 = unknown. */
function seenOf(p: PlayerRecord | null): number {
  const d = p?.lastLoginDate ? Date.parse(`${p.lastLoginDate}T00:00:00Z`) / 1000 : 0;
  return Math.max(n((p as { lastSeen?: number } | null)?.lastSeen), Number.isFinite(d) ? d : 0);
}

/** Leader hand-over after guilds.inactiveLeaderDays offline (0 = off). Called when a member opens the guild. */
function checkLeader(g: Guild, t = nowSec(), days = guildCfg().inactiveLeaderDays) {
  if (!days) return;
  const lid = leaderOf(g);
  const lp = loadPlayer(lid);
  // a login day counts as the whole day (the last login is only known to the day)
  const seen = seenOf(lp) ? seenOf(lp) + DAY : g.members[String(lid)]?.joined || 0;
  if (!lid || sessionOf(lid) || seen + days * DAY > t) return;
  const next = promoteSuccessor(g, lid);
  if (next) { g.members[String(lid)].role = OFFICER; log.game(`guild ${g.id}: leader ${lid} inactive ${days}+ days, ${next} leads now`); }
}

// -------------------------------------------------------------------------------------------------------------- board
// The guild board lives in the Circle (circle.ts guild posts, the Guild tab): likes, comments and replay watching as in the Circle.
/** The last finished battle per player (the result screen's share). */
const lastBattle = new Map<number, string>();

/** kind 1: the result screen (my last battle). kind 2: a replay dialog (Battle log, a Circle post): the dialog only tells the
 * server which battle through its own Circle share (1931 with the battle id), so this arms a redirect and the client then
 * presses that button; circle.ts posts the battle on the guild board instead of the Circle. */
export function shareToGuild(p: PlayerRecord, kind: number): { err: string } {
  const g = guildOf(p);
  if (!g) return { err: 'no_guild' };
  if (kind === 2) { redirectBattleShare(p.userId, g.id); return { err: '' }; }
  if (kind === 3) { redirectBattleShare(p.userId, 0); return { err: '' }; } // the share window closed
  return { err: shareBattleToGuild(p, g.id, lastBattle.get(p.userId) ?? '') };
}

// ------------------------------------------------------------------------------------------------------------ ranking
let rankCache: { at: number; key: string; rows: { g: Guild; score: number }[] } | null = null;
export function ranking(scope: number, by: number, t = nowSec()) {
  const key = `${scope}:${by}:${monthKey(t)}`;
  if (rankCache && rankCache.key === key && rankCache.at > Date.now() - 60_000) return rankCache.rows;
  const season = monthKey(t);
  const rows = Object.values(db().guilds).map((g) => {
    let score = 0;
    if (by === 2) score = scope === 2 ? g.wins.all : g.wins.season === season ? g.wins.n : 0;
    else for (const u of memberIds(g)) { const p = loadPlayer(u); if (p) score += rankOf(p, STANDARD).score; }
    return { g, score };
  }).sort((a, b) => b.score - a.score || a.g.id - b.g.id);
  rankCache = { at: Date.now(), key, rows };
  return rows;
}
function rankingMsg(p: PlayerRecord, scope: number, by: number) {
  const rows = ranking(scope, by);
  const mine = guildOf(p);
  const i = mine ? rows.findIndex((r) => r.g.id === mine.id) : -1;
  return { rows: rows.slice(0, 200).map((r, k) => ({ rank: k + 1, guild: briefMsg(r.g, p), score: r.score })),
    myRank: i + 1, myScore: i >= 0 ? rows[i].score : 0 };
}
/** A finished Standard / Ranked / Draft battle: the winner's guild counts the win. */
export function noteWin(winnerId: number, battleType: number, t = nowSec()) {
  if (battleType !== STANDARD && battleType !== RANKED && battleType !== PEAK) return; // 7 = the Draft card
  const p = loadPlayer(winnerId);
  const g = p && guildOf(p);
  if (!g) return;
  const season = monthKey(t);
  if (g.wins.season !== season) g.wins = { season, n: 0, all: g.wins.all };
  g.wins.n += 1;
  g.wins.all += 1;
  saveGuilds();
}

// ----------------------------------------------------------------------------------------------------------- red dots
/** What waits for the player in the guild window: finished tasks and full chests to claim, applications (officers, the leader). */
export function guildDots(p: PlayerRecord, t = nowSec()) {
  const g = guildOf(p);
  if (!g) return { tasks: 0, chests: 0, requests: 0 };
  return { tasks: tasksMsg(p, g, t).filter((x) => !x.claimed && Number(x.step) >= Number(x.target)).length,
    chests: chestsMsg(g, p, t).filter((x) => x.state === 1).length,
    requests: roleOf(g, p.userId) >= OFFICER ? Object.keys(g.apps).length : 0 };
}
const lastDots = new WeakMap<Session, string>();
/** response9134: the red dots on the lobby's Guild button and the window's tabs. Sent at login and with 9120, then when a save or
 *  another member (pushDotsTo) changes them; saves before the login's own push send nothing. */
export function pushGuildDots(p: PlayerRecord, always = false, s = sessionOf(p.userId)) {
  if (!s || (!always && !lastDots.has(s))) return;
  const dots = guildDots(p);
  const key = JSON.stringify(dots);
  if (!always && lastDots.get(s) === key) return;
  lastDots.set(s, key);
  s.send(9134, dots);
}
/** To the guild's members who are online: a chest is full, an application came or went. */
function pushDotsTo(g: Guild) {
  for (const uid of memberIds(g)) {
    const p = sessionOf(uid) && loadPlayer(uid);
    if (p) pushGuildDots(p);
  }
}

// ------------------------------------------------------------------------------------------------------------ handlers
export function registerGuilds() {
  progressHooks.push((p, conType, amount, ev) => guildTaskProgress(p, conType, amount, ev));
  saveHooks.push((p) => pushGuildDots(p));
  battleEndHooks.push((info) => {
    if (info.winnerId) noteWin(info.winnerId, info.battleType);
    for (const side of info.teams) if (side.userId) lastBattle.set(side.userId, info.battleId);
  });
  profileHooks.push((viewer, owner) => profileGuildPush(viewer, owner));
  setCircleGuildLookup((uid) => { const p = loadPlayer(uid); return p ? guildOf(p)?.id ?? 0 : 0; });
  guildPostHooks.push((p) => guildTaskProgress(p, GUILD_POST, 1, {})); // whoever posts saves p

  const withPlayer = (id: number, f: (p: PlayerRecord, req: Record<string, unknown>) => Record<string, unknown>, save = true) =>
    on(id, (s, req, hdr) => {
      const p = loadPlayer(s.userId);
      if (!p) return s.send(id, { err: 'not_found' }, { uid: hdr.uid });
      const body = f(p, (req ?? {}) as Record<string, unknown>);
      if (save) { savePlayer(p); saveGuilds(); }
      s.send(id, body, { uid: hdr.uid });
    });

  withPlayer(9120, (p) => {
    const g = guildOf(p);
    if (g) checkLeader(g);
    pushGuildDots(p, true);
    return { inGuild: g ? 1 : 0, guild: g ? fullMsg(g, p, true) : undefined, createCost: createCost(p), browse: g ? [] : browse(p), maxMembers: MAX_MEMBERS,
      seasonEnd: periodEnd('month', monthKey()) };
  });
  withPlayer(9121, (p, r) => ({ list: browse(p, String(r.search ?? '')) }), false);
  withPlayer(9122, (p, r) => {
    const g = guildById(n(r.guildId));
    return g ? { guild: fullMsg(g, p, guildOf(p)?.id === g.id) } : {};
  }, false);
  on(9123, (s, req, hdr) => {
    const p = loadPlayer(s.userId);
    if (!p) return s.send(9123, { err: 'not_found' }, { uid: hdr.uid });
    const r = createGuild(p, req as Record<string, never>);
    if (!r.err) {
      savePlayer(p);
      saveGuilds();
      event('guild', p.userId, { create: r.guild!.id, name: r.guild!.name, cost: r.cost });
      if (r.cost) {
        const left = p.items.find((i) => i.itemid === ITEM_CRYSTAL)?.itemnum ?? 0;
        s.send(1604, { awards: [{ originAward: { bagitem: { itemid: ITEM_CRYSTAL, itemnum: r.cost, flashCard: 0 } },
          realAward: { bagitem: { itemid: ITEM_CRYSTAL, itemnum: left, flashCard: 0 } } }], isAlert: 1 }); // silent bag refresh
      }
    }
    s.send(9123, { err: r.err, guildId: r.guild?.id ?? 0 }, { uid: hdr.uid });
  });
  withPlayer(9124, (p, r) => editGuild(p, r as never));
  withPlayer(9125, (p, r) => joinGuild(p, n(r.guildId)));
  withPlayer(9126, (p) => leaveGuild(p));
  withPlayer(9127, (p, r) => memberAction(p, n(r.userId), n(r.action)));
  withPlayer(9128, (p) => ({ list: appsMsg(p) }));
  withPlayer(9129, (p, r) => decideApp(p, n(r.userId), n(r.accept) === 1));
  withPlayer(9130, (p) => {
    const g = guildOf(p);
    const t = nowSec();
    return g ? { tasks: tasksMsg(p, g, t), dayEnd: keyStart(dayKey(t)) + DAY, weekEnd: periodEnd('week', weekKey(t)) } : { tasks: [] };
  });
  withPlayer(9131, (p, r) => claimTask(p, n(r.id)));
  on(9132, (s, req, hdr) => {
    const p = loadPlayer(s.userId);
    if (!p) return s.send(9132, { err: 'not_found' }, { uid: hdr.uid });
    const r = req as { type?: number; period?: string };
    const res = claimChest(p, n(r.type), String(r.period ?? ''));
    if (!res.err) {
      const awards = grant(p, res.items!);
      savePlayer(p);
      saveGuilds();
      event('guild', p.userId, { chest: r.type, period: r.period, items: res.items });
      s.send(1604, { awards, isAlert: 0 }); // the game's "Received Items" popup + bag refresh
    }
    s.send(9132, { err: res.err }, { uid: hdr.uid });
  });
  withPlayer(9133, (p, r) => rankingMsg(p, n(r.scope) || 1, n(r.by) || 1), false);
  withPlayer(9137, (p, r) => shareToGuild(p, n(r.kind)));
  on(9139, (s, req, hdr) => {
    const p = loadPlayer(s.userId);
    const on1 = n((req as { on?: number }).on) === 1 && !!p && !!guildOf(p);
    setGuildView(s.userId, on1);
    s.send(9139, { on: on1 ? 1 : 0 }, { uid: hdr.uid });
  });
}

// ------------------------------------------------------------------------------------------------------------- admin
/** Admin page (admin.ts): list, edit name / description (moderation), disband, grant guild cheese (compensation, tests). */
export function adminList() {
  return Object.values(db().guilds).map((g) => ({ id: g.id, name: g.name, desc: g.desc, icon: g.icon, members: memberIds(g).length,
    leader: loadPlayer(leaderOf(g))?.nickname ?? '', created: g.created, 
    week: g.chests.week.at(-1)?.cheese ?? 0, month: g.chests.month.at(-1)?.cheese ?? 0 }));
}
export function adminEdit(id: number, name?: string, desc?: string): { error?: string; ok?: boolean } {
  const g = guildById(id);
  if (!g) return { error: 'not found' };
  if (name !== undefined) {
    const nm = cleanName(cleanText(name, 32));
    if ([...nm].length < 3 || [...nm].length > 16) return { error: 'name needs 3-16 characters' };
    if (Object.values(db().guilds).some((x) => x !== g && sameName(x.name, nm))) return { error: 'name taken' };
    g.name = nm;
  }
  if (desc !== undefined) g.desc = cleanName(cleanText(desc, 240)).slice(0, 120);
  saveGuilds();
  return { ok: true };
}
export function adminDisband(id: number): { error?: string; ok?: boolean } {
  const g = guildById(id);
  if (!g) return { error: 'not found' };
  for (const u of memberIds(g)) { const p = loadPlayer(u); if (p && pg(p).id === id) { pg(p).id = 0; savePlayer(p); } }
  delete db().guilds[String(id)];
  saveGuilds();
  return { ok: true };
}
export function adminCheese(id: number, amount: number, uid = 0): { error?: string; ok?: boolean } {
  const g = guildById(id);
  if (!g) return { error: 'not found' };
  addCheese(g, uid || leaderOf(g), Math.max(0, Math.min(1_000_000, amount)));
  saveGuilds();
  return { ok: true };
}

/** The guild badge for a profile (9135), sent after the game's own profile answer. */
export function profileGuildPush(viewer: number, userId: number) {
  const s = sessionOf(viewer);
  const p = loadPlayer(userId);
  if (!s || !p) return;
  const g = guildOf(p);
  s.send(9135, { userId, guildId: g?.id ?? 0, name: g?.name ?? '', icon: g?.icon ?? 0 });
}

export const _test = { db, store, checkLeader };
