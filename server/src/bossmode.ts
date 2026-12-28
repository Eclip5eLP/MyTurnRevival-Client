// Boss battles: the mode around the fight (boss.ts). One boss per week (Monday 00:00 UTC, an endless rotation that needs no deploy),
// BOSS_TRIES fights a day with the player's current deck; the best single fight of the week is ranked. When the week is over its
// rewards go out by mail, SETTLE_DELAY later so that fights still running at the reset count.
// Event bosses: a festive event with a `boss` (schedule.ts FESTIVE) is a run of its own, beside the weekly one: own ranking over the whole event, own
// tries a day, own rewards. Every message names its run by the event's id (0 = the weekly boss).
//
// Messages (revival-only; schemas below, client: content/lua/Boss.lua and Revival/BossMode.cs):
//   9140 {event} -> the boss window: the boss, ranking, own best, tries left, rewards; errcode 1: the event is over
//   9141 {event} -> {err}       fight (the battle's 1111 follows). err: '' | 'tries' | 'busy' | 'deck' | 'over'
//   push 9142 {score, best, record, rank, tries, event}   after a fight, before its result
//   9143 {} -> {nameKey, role, floor, color}       this week's boss for the lobby banner and the mode card
import protobuf from 'protobufjs';
import { on, sessionOf } from './game.ts';
import { root } from './proto.ts';
import { log } from './log.ts';
import { table } from './cfg.ts';
import { loadPlayer, savePlayer } from './players.ts';
import { startBattle, battleEndHooks, battleTypeOf, leaveQueue, ACTIVITY_BATTLE } from './battle.ts';
import { BOSSES, bossOfNpc, cleanses } from './boss.ts';
import { EPOCH, FESTIVE, festiveWindow } from './schedule.ts';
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
message BossReward { int32 upTo = 1; int32 crystals = 2; int32 star = 3; int32 cosmic = 4; }
message request9140 { int32 event = 1; }
message response9140 { string boss = 1; string nameKey = 2; string role = 3; string floor = 4; int32 endTime = 5; int32 tries = 6; int32 maxTries = 7;
  int32 best = 8; int32 rank = 9; int32 players = 10; repeated BossRow rows = 11;
  int32 event = 12; repeated BossReward rewards = 13; int32 cleanse = 14; }
message request9141 { int32 event = 1; }
message response9141 { string err = 1; }
message response9142 { int32 score = 1; int32 best = 2; int32 record = 3; int32 rank = 4; int32 tries = 5; int32 event = 6; }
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
const STAR_KEY = 120637, COSMIC_KEY = 120608;
/** Weekly rewards: up to this rank (user's table 2026-12-07; the last one is everybody else who fought). */
interface Reward { upTo: number; crystals: number; star: number; cosmic: number }
export const REWARDS: Reward[] = [
  { upTo: 1, crystals: 60, star: 3, cosmic: 2 },
  { upTo: 3, crystals: 45, star: 3, cosmic: 1 },
  { upTo: 10, crystals: 30, star: 2, cosmic: 0 },
  { upTo: Infinity, crystals: 15, star: 1, cosmic: 0 },
];

/** An event boss: about twice the weekly rewards, as it runs for three weeks. */
export const EVENT_REWARDS: Reward[] = [
  { upTo: 1, crystals: 120, star: 5, cosmic: 4 },
  { upTo: 3, crystals: 90, star: 5, cosmic: 2 },
  { upTo: 10, crystals: 60, star: 4, cosmic: 1 },
  { upTo: Infinity, crystals: 30, star: 2, cosmic: 0 },
];

/** `event` and `end`: only a run of an event. Its key in `weeks` is e<event>:<start>, a week's is its number. */
interface Week { boss: string; scores: Record<string, { score: number; at: number }>; paid: Record<string, number>; done?: boolean; event?: number; end?: number }
const store = jsonStore<{ weeks: Record<string, Week>; tries: Record<string, { day: string; n: number }> }>('boss', () => ({ weeks: {}, tries: {} }));

export const weekOf = (t = nowSec()) => Math.floor((t - EPOCH) / WEEK);
export const bossOfWeek = (w: number) => ROTATION[((w % ROTATION.length) + ROTATION.length) % ROTATION.length];
const EVENTS = FESTIVE.filter((f) => f.boss);
/** What is ranked together: a week of the rotation or one season of an event. */
interface Run { key: string | number; boss: string; event: number; end: number }
/** The run of the weekly boss (event 0) or of an event's boss; null while the event is not on. */
export function runOf(event = 0, now = nowSec()): Run | null {
  if (!event) {
    const w = weekOf(now);
    return { key: w, boss: bossOfWeek(w), event: 0, end: EPOCH + (w + 1) * WEEK };
  }
  const f = EVENTS.find((x) => x.event === event);
  if (!f) return null;
  const [start, end] = festiveWindow(f, now);
  return start <= now ? { key: `e${event}:${start}`, boss: f.boss!, event, end } : null;
}
const scoresOf = (r: Run) => (store.get().weeks[r.key] ??= { boss: r.boss, scores: {}, paid: {}, ...(r.event ? { event: r.event, end: r.end } : {}) }).scores;
/** Best first; the same damage: who dealt it first. */
export function ranking(w: string | number): { userId: number; score: number }[] {
  return Object.entries(store.get().weeks[w]?.scores ?? {}).map(([u, s]) => ({ userId: Number(u), ...s }))
    .sort((a, b) => b.score - a.score || a.at - b.at);
}

const triesKey = (userId: number, event: number) => (event ? `${userId}:${event}` : String(userId));
function triesUsed(userId: number, event: number): number {
  const t = store.get().tries[triesKey(userId, event)];
  return t?.day === today() ? t.n : 0;
}
function useTry(userId: number, event: number) {
  store.get().tries[triesKey(userId, event)] = { day: today(), n: triesUsed(userId, event) + 1 };
  store.save();
}
const triesLeft = (userId: number, event = 0) => Math.max(0, BOSS_TRIES - triesUsed(userId, event));

const look = (id: string) => {
  const b = BOSSES[id];
  return { nameKey: String(table('Cfg_ArenaNPC_Json')[b.npc]?.name_language ?? ''), role: b.role, floor: b.floor };
};

/** A fight is over: keep it if it is the player's best of its run. Returns what the result screen shows. */
export function recordScore(userId: number, boss: string, score: number, now = nowSec()) {
  const event = EVENTS.find((f) => f.boss === boss)?.event ?? 0;
  let run = runOf(event, now);
  // a fight from before the reset: the last run's, as long as its rewards are not out (later it counts for nothing)
  if (run?.boss !== boss) run = runOf(event, now - SETTLE_DELAY);
  if (run?.boss !== boss || store.get().weeks[run.key]?.done) return { score, best: 0, record: 0, rank: 0, tries: triesLeft(userId, event), event };
  const scores = scoresOf(run);
  const best = scores[userId]?.score ?? 0;
  const record = score > best;
  if (record) {
    scores[userId] = { score, at: now };
    store.save();
  }
  return { score, best: Math.max(best, score), record: record ? 1 : 0, rank: ranking(run.key).findIndex((r) => r.userId === userId) + 1, tries: triesLeft(userId, event), event };
}

export const rewardOf = (rank: number, list = REWARDS): ItemGrant[] => {
  const r = list.find((x) => rank <= x.upTo)!;
  return [{ itemId: ITEM_CRYSTAL, num: r.crystals }, { itemId: STAR_KEY, num: r.star }, { itemId: COSMIC_KEY, num: r.cosmic }].filter((x) => x.num > 0);
};

/** Rewards of every finished run that still owes some. Each player is marked as paid once the mail is in their save. */
export function settle(now = nowSec()) {
  const d = store.get();
  for (const [key, w] of Object.entries(d.weeks)) {
    if (w.done || now < (w.end ?? EPOCH + (Number(key) + 1) * WEEK) + SETTLE_DELAY) continue;
    const list = ranking(key);
    const name = String(table('Cfg_Language_Json')[look(w.boss).nameKey]?.en ?? 'the boss');
    list.forEach((r, i) => {
      if (w.paid[r.userId]) return;
      const p = loadPlayer(r.userId);
      if (p) {
        if (w.event) sendMail(p, `${name} rewards`, `You came in rank ${i + 1} of ${list.length} with ${r.score} damage. Here is your reward.`, rewardOf(i + 1, EVENT_REWARDS));
        else sendMail(p, 'Weekly Boss rewards', `The fight against ${name} is over!\nYou came in rank ${i + 1} of ${list.length} with ${r.score} damage. Here is your reward. A new week has started, good luck!`, rewardOf(i + 1));
        savePlayer(p);
      }
      w.paid[r.userId] = i + 1;
      store.save();
    });
    w.done = true;
    for (const [old, o] of Object.entries(d.weeks)) if (o.done && now > (o.end ?? EPOCH + (Number(old) + 1) * WEEK) + 8 * WEEK) delete d.weeks[old];
    store.save();
    log.info(`boss run ${key} (${w.boss}): rewards sent to ${list.length} player(s)`);
  }
}

export function registerBossMode() {
  on(9140, (s, req, hdr) => {
    const run = runOf(Number((req as { event?: number }).event) || 0);
    if (!run) return s.send(9140, {}, { uid: hdr.uid, errcode: 1 });
    const list = ranking(run.key);
    const mine = list.findIndex((r) => r.userId === s.userId);
    const rows = list.slice(0, ROWS).map((r, i) => {
      const p = loadPlayer(r.userId);
      return { rank: i + 1, userId: r.userId, name: p ? shownName(r.userId, p.nickname, p) : '', score: r.score, ...avatarIcons(p) };
    });
    s.send(9140, { boss: run.boss, ...look(run.boss), endTime: run.end, tries: triesLeft(s.userId, run.event), maxTries: BOSS_TRIES,
      best: list[mine]?.score ?? 0, rank: mine + 1, players: list.length, rows, event: run.event, cleanse: cleanses(run.boss) ? 1 : 0,
      rewards: (run.event ? EVENT_REWARDS : REWARDS).map((r) => ({ ...r, upTo: Number.isFinite(r.upTo) ? r.upTo : 0 })) }, { uid: hdr.uid });
  });
  on(9141, (s, req, hdr) => {
    const run = runOf(Number((req as { event?: number }).event) || 0);
    const p = loadPlayer(s.userId);
    const lineup = p?.lineups.find((l) => l.used === 1 && l.itype === 1) ?? p?.lineups[0];
    const err = !run ? 'over' : !p || (lineup?.members.filter((m) => p.roles.some((r) => r.roleuid === m.roleuid)).length ?? 0) < 4 ? 'deck'
      : battleTypeOf(s.userId) ? 'busy' : triesLeft(s.userId, run.event) <= 0 ? 'tries' : '';
    s.send(9141, { err }, { uid: hdr.uid });
    if (err || !run) return;
    leaveQueue(s.userId);
    useTry(s.userId, run.event);
    startBattle([s], ACTIVITY_BATTLE, undefined, { boss: run.boss });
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
    const res = recordScore(player.userId, id, score);
    log.game(`boss ${id}: ${player.userId} ${score} damage, best ${res.best}, rank ${res.rank}`);
    sessionOf(player.userId)?.send(9142, res);
  });

  settle();
  setInterval(() => { try { settle(); } catch (err) { log.warn(`boss rewards: ${(err as Error).stack}`); } }, 60_000).unref();
}
