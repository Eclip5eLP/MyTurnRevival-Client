// Limited-time events with task lists (Cfg_EventConfig eventType 0 = CommonActivity in response2506; ActivityModel).
//   Open = startDate <= now < endDate (claims until bufferDate, an absolute time) from the config the client also has, so dates are set through
//   content/cfg_patches (every shipped event ended in 2021). The client shows a task as claimable when finishNum >= conPara1 and
//   state 0, claimed when state 1.
//   Progress: the same Cfg_Task conTypes as the pass tasks (tasks.ts feeds eventProgress), plus
//     18 challenge: request2509 {activityId, taskId} starts a battle (BattleType 15) against Cfg_ArenaNPC c of conPara2 "1;b;c",
//        with the player's own lineup (b 0) or NPC b's team; a win counts. Is c a boss (boss.ts), it is that boss fight and the damage of the
//        best one counts, for all of the event's tasks with this boss (conPara1 = the damage to reach).
//     19 complete the listed tasks: conPara2 = task ids, conPara1 = how many of them.
//   Claim: request2507 {activityId, taskId, selectId} -> {activityId, taskId, awardsResult {awards}} + a fresh 2506.
import { on, sessionOf } from './game.ts';
import { table } from './cfg.ts';
import { loadPlayer, savePlayer, type PlayerRecord } from './players.ts';
import { resolveAward, selectOption, grant } from './awards.ts';
import { bossOfNpc } from './boss.ts';
import { startBattle, battleEndHooks, battleTypeOf, ACTIVITY_BATTLE, type Deck } from './battle.ts';
import type { Session } from './game.ts';
import { taskMatches, type TaskEvent } from './tasks.ts';
import { n, nowSec } from './util.ts';


interface EventState { start: number; best?: number; tasks: Record<string, { finishNum: number; state: number }> }
type Events = PlayerRecord & { events?: Record<string, EventState> };

const taskIds = (ev: Record<string, unknown>) => (Array.isArray(ev.taskID) ? ev.taskID : String(ev.taskID ?? '').split(';')).map(Number).filter(Boolean);

/** Events running now (claimable = until the buffer ends). */
export function openEvents(claimable = false): Record<string, unknown>[] {
  const t = nowSec();
  return Object.values(table('Cfg_EventConfig_Json')).filter((e) => n(e.eventType) === 0 && n(e.isValid) === 1 && n(e.startDate) > 0
    && n(e.startDate) <= t && t < (claimable ? Math.max(n(e.endDate), n(e.bufferDate)) : n(e.endDate)));
}
export const isCommonEvent = (id: number) => openEvents(true).some((e) => n(e.eventId) === id);

function stateOf(p: PlayerRecord, ev: Record<string, unknown>): EventState {
  const r = p as Events;
  r.events ??= {};
  const key = String(ev.eventId);
  if (r.events[key]?.start !== n(ev.startDate)) r.events[key] = { start: n(ev.startDate), tasks: {} }; // a new run starts over
  return r.events[key];
}
const taskOf = (st: EventState, id: number) => (st.tasks[id] ??= { finishNum: 0, state: 0 });

/** finishNum as shown: conType 19 counts the listed tasks that are done. */
function finishNum(st: EventState, id: number): number {
  const cfg = table('Cfg_Task_Json')[id] ?? {};
  if (n(cfg.conType) === 19) {
    const list = String(cfg.conPara2 ?? '').split(';').map(Number).filter(Boolean);
    return list.filter((x) => { const c = table('Cfg_Task_Json')[x]; return c && (st.tasks[x]?.finishNum ?? 0) >= n(c.conPara1); }).length;
  }
  return st.tasks[id]?.finishNum ?? 0;
}

/** response2506 entries: eventId -> CommonActivity body. */
export function commonActivities(p: PlayerRecord): Record<number, Record<string, unknown>> {
  const out: Record<number, Record<string, unknown>> = {};
  for (const ev of openEvents(true)) {
    const st = stateOf(p, ev);
    out[n(ev.eventId)] = { isFinsh: false, tasks: taskIds(ev).map((id) => ({ taskId: id, finishNum: finishNum(st, id), state: st.tasks[id]?.state ?? 0,
      time: 0, taskState: false })) };
  }
  return out;
}

/** Progress for open events (called from tasks.ts taskProgress). */
export function eventProgress(p: PlayerRecord, conType: number, amount: number, ev: TaskEvent = {}) {
  for (const e of openEvents()) {
    const st = stateOf(p, e);
    for (const id of taskIds(e)) {
      const cfg = table('Cfg_Task_Json')[id];
      if (!cfg || n(cfg.conType) !== conType) continue;
      if (!taskMatches(cfg, ev)) continue;
      const t = taskOf(st, id);
      t.finishNum = Math.min(n(cfg.conPara1), t.finishNum + amount);
    }
  }
}

/** Claim a finished task's award; null when not allowed. */
export function claimEventTask(p: PlayerRecord, eventId: number, taskId: number, pick = 0) {
  const ev = openEvents(true).find((e) => n(e.eventId) === eventId);
  const cfg = table('Cfg_Task_Json')[taskId];
  if (!ev || !cfg || !taskIds(ev).includes(taskId)) return null;
  const st = stateOf(p, ev);
  if ((st.tasks[taskId]?.state ?? 0) === 1) return []; // claimed: a second tap on a slow connection (see claimGlowspar)
  if (finishNum(st, taskId) < n(cfg.conPara1)) return null;
  const items = resolveAward(n(cfg.awardID));
  const opt = pick ? selectOption(n(cfg.awardID), pick) : null;
  if (opt) items.push(opt);
  taskOf(st, taskId).state = 1;
  if (n(cfg.conType) === 19) taskOf(st, taskId).finishNum = finishNum(st, taskId);
  return grant(p, items);
}

/** A Cfg_ArenaNPC row's team as a deck the player fights with (conType 18 with b != 0). */
function npcDeck(npc: Record<string, unknown>): Deck {
  const heroes = [0, 1, 2, 3].filter((i) => n(npc[`heroId${i}`])).map((i) => ({ heroId: n(npc[`heroId${i}`]), lv: n(npc[`heroLv${i}`]) || 1,
    skin: n(npc[`heroSkin${i}`]), equipId: n(npc[`equip${i}`]), equipLv: n(npc[`equipLv${i}`]) || 1, talentId: n(npc[`HeroTalent${i + 1}`]) }));
  return { heroes, items: [n(npc.prop1), n(npc.prop2)].filter(Boolean) };
}

const challenges = new Map<number, { eventId: number; taskId: number }>(); // by userId, while the battle runs

export function registerEvents() {
  // request2509 {activityId, taskId}: start a conType 18 task's challenge battle (no response; the battle's 1111 follows).
  on(2509, (s: Session, req) => {
    const r = req as { activityId?: number; taskId?: number };
    const p = loadPlayer(s.userId);
    const ev = openEvents().find((e) => n(e.eventId) === n(r.activityId));
    const cfg = table('Cfg_Task_Json')[n(r.taskId)];
    if (!p || !ev || !cfg || n(cfg.conType) !== 18 || !taskIds(ev).includes(n(r.taskId)) || battleTypeOf(s.userId)) return;
    const st = stateOf(p, ev);
    if ((st.tasks[n(r.taskId)]?.state ?? 0) === 1 || finishNum(st, n(r.taskId)) >= n(cfg.conPara1)) return;
    const [, b, c] = String(cfg.conPara2 ?? '').split(';').map(Number);
    if (!c || !table('Cfg_ArenaNPC_Json')[c]) return;
    const mine = b && table('Cfg_ArenaNPC_Json')[b] ? npcDeck(table('Cfg_ArenaNPC_Json')[b]) : undefined;
    challenges.set(s.userId, { eventId: n(r.activityId), taskId: n(r.taskId) });
    const boss = bossOfNpc(c);
    if (boss) return void startBattle([s], ACTIVITY_BATTLE, undefined, { boss });
    startBattle([s], ACTIVITY_BATTLE, undefined, { npc: c, ...(mine ? { draft: { decks: new Map([[s.userId, mine]]) } } : {}) });
  });

  // request2508 {activityId, taskId}: choice-reward preview, no caller in 2.1. Refused: its response handler reads items[0]
  // unchecked, an error code skips it.
  on(2508, (s, _req, hdr) => s.send(2508, {}, { uid: hdr.uid, errcode: 1 }));

  battleEndHooks.push((info) => {
    if (info.battleType !== ACTIVITY_BATTLE) return;
    for (const { userId } of info.teams) {
      const ch = challenges.get(userId);
      if (!ch) continue;
      challenges.delete(userId);
      const foe = info.teams.find((t) => !t.userId)?.team;
      const boss = foe ? bossOfNpc(n(foe.teamid)) : '';
      if (!boss && info.winnerId !== userId) continue;
      const p = loadPlayer(userId);
      const ev = p ? openEvents().find((e) => n(e.eventId) === ch.eventId) : undefined;
      if (!p || !ev) continue;
      if (boss) {
        const st = stateOf(p, ev), score = foe!.cells.reduce((sum, c) => sum + c.taken, 0);
        const best = Math.max(score, (st.best ?? 0));
        st.best = best;
        for (const id of taskIds(ev)) {
          const cfg = table('Cfg_Task_Json')[id];
          if (!cfg || n(cfg.conType) !== 18 || bossOfNpc(n(String(cfg.conPara2).split(';')[2])) !== boss) continue;
          taskOf(st, id).finishNum = Math.min(n(cfg.conPara1), best);
        }
        savePlayer(p);
        sessionOf(userId)?.send(9142, { score, best, record: 0, rank: 0, tries: 0 }); // the result screen's damage (bossmode.ts)
        continue;
      }
      const t = taskOf(stateOf(p, ev), ch.taskId);
      t.finishNum = Math.min(n(table('Cfg_Task_Json')[ch.taskId]?.conPara1) || 1, t.finishNum + 1);
      savePlayer(p);
    }
  });
}
