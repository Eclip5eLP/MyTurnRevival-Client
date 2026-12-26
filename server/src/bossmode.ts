// Boss battles: the mode around the fight (boss.ts). One boss per week (Monday 00:00 UTC, an endless rotation that needs no deploy; the
// Dread Evergreen takes over in the weeks of Christmas and New Year),
// BOSS_TRIES fights a day with the player's current deck; the best single fight of the week is ranked. When the week is over its
// rewards go out by mail, SETTLE_DELAY later so that fights still running at the reset count.
//
// Messages (revival-only; schemas below, client: content/lua/Boss.lua and Revival/BossMode.cs):
//   9140 {} -> the boss window: this week's boss, ranking, own best, tries left
//   9141 {} -> {err}            fight (the battle's 1111 follows). err: '' | 'tries' | 'busy' | 'deck'
//   push 9142 {score, best, record, rank, tries}   after a fight, before its result
//   9143 {} -> {nameKey, role, floor, color}       this week's boss for the lobby banner and the mode card
import protobuf from 'protobufjs';
import { on, sessionOf } from './game.ts';
import { root } from './proto.ts';
import { log } from './log.ts';
import { table } from './cfg.ts';
import { loadPlayer, savePlayer } from './players.ts';
import { startBattle, battleEndHooks, battleTypeOf, leaveQueue, ACTIVITY_BATTLE } from './battle.ts';
import { BOSSES, bossOfNpc } from './boss.ts';
import { EPOCH } from './schedule.ts';
import { sendMail } from './mail.ts';
import { ITEM_CRYSTAL } from './economy.ts';
import { avatarIcons } from './guild.ts';
import { shownName } from './names.ts';
import { jsonStore, nowSec } from './social_store.ts';
import type { ItemGrant } from './awards.ts';
import { today } from './util.ts';

protobuf.parse(`syntax = "proto3";
package Protocol;
message BossRow { int32 rank = 1; int32 userId = 2; string name = 3; int32 score = 4; string avatarIcon = 5; string frameIcon = 6; }
message request9140 { }
message response9140 { string boss = 1; string nameKey = 2; string role = 3; string floor = 4; int32 endTime = 5; int32 tries = 6; int32 maxTries = 7;
  int32 best = 8; int32 rank = 9; int32 players = 10; repeated BossRow rows = 11; }
message request9141 { }
message response9141 { string err = 1; }
message response9142 { int32 score = 1; int32 best = 2; int32 record = 3; int32 rank = 4; int32 tries = 5; }
message request9143 { }
message response9143 { string nameKey = 1; string role = 2; string floor = 3; string color = 4; }
`, root, { keepCase: true });
root.resolveAll();

const WEEK = 7 * 86400;
const SETTLE_DELAY = 3600;
const ROWS = 100;
export const BOSS_TRIES = Number(process.env.MT_BOSS_TRIES) || 3;
/** Order of the weekly bosses (boss.ts). */
const ROTATION = process.env.MT_BOSS ? [process.env.MT_BOSS] // (env: local testing)
  : ['bloodwitch', 'warlord', 'soulreaper', 'ironlion', 'fallenwings', 'darkmoon'];
/** The boss of the weeks with one of these days (month, day) in them, in UTC. The rotation goes on behind it. */
const FESTIVE_BOSS = { boss: 'evergreen', days: [[12, 25], [1, 1]] };
const STAR_KEY = 120637, COSMIC_KEY = 120608;
/** Weekly rewards: up to this rank (user's table 2026-12-07; the last one is everybody else who fought). */
export const REWARDS: { upTo: number; crystals: number; star: number; cosmic: number }[] = [
  { upTo: 1, crystals: 60, star: 3, cosmic: 2 },
  { upTo: 3, crystals: 45, star: 3, cosmic: 1 },
  { upTo: 10, crystals: 30, star: 2, cosmic: 0 },
  { upTo: Infinity, crystals: 15, star: 1, cosmic: 0 },
];

interface Week { boss: string; scores: Record<string, { score: number; at: number }>; paid: Record<string, number>; done?: boolean }
const store = jsonStore<{ weeks: Record<string, Week>; tries: Record<string, { day: string; n: number }> }>('boss', () => ({ weeks: {}, tries: {} }));

export const weekOf = (t = nowSec()) => Math.floor((t - EPOCH) / WEEK);
export function festiveWeek(w: number): boolean {
  return Array.from({ length: 7 }, (_, i) => new Date((EPOCH + w * WEEK + i * 86400) * 1000))
    .some((d) => FESTIVE_BOSS.days.some(([m, day]) => d.getUTCMonth() + 1 === m && d.getUTCDate() === day));
}
/** A week that has scores keeps the boss they were made against (an update may change the plan in the middle of a week). */
export const bossOfWeek = (w: number): string => store.get().weeks[w]?.boss
  ?? (festiveWeek(w) && !process.env.MT_BOSS ? FESTIVE_BOSS.boss : ROTATION[((w % ROTATION.length) + ROTATION.length) % ROTATION.length]);
function week(w: number): Week {
  return (store.get().weeks[w] ??= { boss: bossOfWeek(w), scores: {}, paid: {} });
}
/** Best first; the same damage: who dealt it first. */
export function ranking(w: number): { userId: number; score: number }[] {
  return Object.entries(store.get().weeks[w]?.scores ?? {}).map(([u, s]) => ({ userId: Number(u), ...s }))
    .sort((a, b) => b.score - a.score || a.at - b.at);
}

function triesUsed(userId: number): number {
  const t = store.get().tries[userId];
  return t?.day === today() ? t.n : 0;
}
function useTry(userId: number) {
  store.get().tries[userId] = { day: today(), n: triesUsed(userId) + 1 };
  store.save();
}
const triesLeft = (userId: number) => Math.max(0, BOSS_TRIES - triesUsed(userId));

const look = (id: string) => {
  const b = BOSSES[id];
  return { nameKey: String(table('Cfg_ArenaNPC_Json')[b.npc]?.name_language ?? ''), role: b.role, floor: b.floor };
};

/** The week each running fight began in. Lost in a restart: then the boss tells the week (recordScore). */
const begun = new Map<number, number>();

/** A fight is over: keep it if it is the player's best of the week. Returns what the result screen shows. `from`: the week it began in. */
export function recordScore(userId: number, boss: string, score: number, now = nowSec(), from?: number) {
  let w = from ?? weekOf(now);
  // a fight from before the reset: last week's, as long as its rewards are not out (later it counts for nothing)
  if (from === undefined && bossOfWeek(w) !== boss) w -= 1;
  if (bossOfWeek(w) !== boss || store.get().weeks[w]?.done) return { score, best: 0, record: 0, rank: 0, tries: triesLeft(userId) };
  const scores = week(w).scores;
  const best = scores[userId]?.score ?? 0;
  const record = score > best;
  if (record) {
    scores[userId] = { score, at: now };
    store.save();
  }
  return { score, best: Math.max(best, score), record: record ? 1 : 0, rank: ranking(w).findIndex((r) => r.userId === userId) + 1, tries: triesLeft(userId) };
}

export const rewardOf = (rank: number): ItemGrant[] => {
  const r = REWARDS.find((x) => rank <= x.upTo)!;
  return [{ itemId: ITEM_CRYSTAL, num: r.crystals }, { itemId: STAR_KEY, num: r.star }, { itemId: COSMIC_KEY, num: r.cosmic }].filter((x) => x.num > 0);
};

/** Rewards of every finished week that still owes some. Each player is marked as paid once the mail is in their save. */
export function settle(now = nowSec()) {
  const d = store.get();
  for (const [key, w] of Object.entries(d.weeks)) {
    const k = Number(key);
    if (w.done || now < EPOCH + (k + 1) * WEEK + SETTLE_DELAY) continue;
    const list = ranking(k);
    const name = String(table('Cfg_Language_Json')[look(w.boss).nameKey]?.en ?? 'the boss');
    list.forEach((r, i) => {
      if (w.paid[r.userId]) return;
      const p = loadPlayer(r.userId);
      if (p) {
        sendMail(p, 'Weekly Boss rewards', `The fight against ${name} is over!\nYou came in rank ${i + 1} of ${list.length} with ${r.score} damage. Here is your reward. A new week has started, good luck!`, rewardOf(i + 1));
        savePlayer(p);
      }
      w.paid[r.userId] = i + 1;
      store.save();
    });
    w.done = true;
    for (const old of Object.keys(d.weeks)) if (Number(old) < k - 8) delete d.weeks[old];
    store.save();
    log.info(`boss week ${k} (${w.boss}): rewards sent to ${list.length} player(s)`);
  }
}

export function registerBossMode() {
  on(9140, (s, _req, hdr) => {
    const w = weekOf();
    const id = bossOfWeek(w);
    const list = ranking(w);
    const mine = list.findIndex((r) => r.userId === s.userId);
    const rows = list.slice(0, ROWS).map((r, i) => {
      const p = loadPlayer(r.userId);
      return { rank: i + 1, userId: r.userId, name: p ? shownName(r.userId, p.nickname, p) : '', score: r.score, ...avatarIcons(p) };
    });
    s.send(9140, { boss: id, ...look(id), endTime: EPOCH + (w + 1) * WEEK, tries: triesLeft(s.userId), maxTries: BOSS_TRIES,
      best: list[mine]?.score ?? 0, rank: mine + 1, players: list.length, rows }, { uid: hdr.uid });
  });
  on(9141, (s, _req, hdr) => {
    const p = loadPlayer(s.userId);
    const lineup = p?.lineups.find((l) => l.used === 1 && l.itype === 1) ?? p?.lineups[0];
    const err = !p || (lineup?.members.filter((m) => p.roles.some((r) => r.roleuid === m.roleuid)).length ?? 0) < 4 ? 'deck'
      : battleTypeOf(s.userId) ? 'busy' : triesLeft(s.userId) <= 0 ? 'tries' : '';
    s.send(9141, { err }, { uid: hdr.uid });
    if (err) return;
    leaveQueue(s.userId);
    useTry(s.userId);
    begun.set(s.userId, weekOf());
    startBattle([s], ACTIVITY_BATTLE, undefined, { boss: bossOfWeek(weekOf()) });
  });
  on(9143, (s, _req, hdr) => {
    const id = bossOfWeek(weekOf());
    s.send(9143, { ...look(id), color: BOSSES[id].color }, { uid: hdr.uid });
  });

  battleEndHooks.push((info) => {
    const boss = info.teams.find((t) => !t.userId);
    const id = info.battleType === ACTIVITY_BATTLE && boss ? bossOfNpc(Number(boss.team.teamid)) : '';
    const player = info.teams.find((t) => t.userId);
    if (!id || !player || !boss) return;
    const score = boss.team.cells.reduce((n, c) => n + c.taken, 0);
    const res = recordScore(player.userId, id, score, undefined, begun.get(player.userId));
    begun.delete(player.userId);
    log.game(`boss ${id}: ${player.userId} ${score} damage, best ${res.best}, rank ${res.rank}`);
    sessionOf(player.userId)?.send(9142, res);
  });

  settle();
  setInterval(() => { try { settle(); } catch (err) { log.warn(`boss rewards: ${(err as Error).stack}`); } }, 60_000).unref();
}
