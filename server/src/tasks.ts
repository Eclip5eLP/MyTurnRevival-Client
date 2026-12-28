// M4 battle pass tasks (the lobby "task" button; ActiveTaskController 2068 list / 2069 claim).
//   Cfg_PassTask: enabled rows give the task groups per period (passTaskType 0 day / 1 week / 2 month = ActiveType). Each period
//   rolls one Cfg_Task per group (by weight) and refreshes at the next midnight / Monday / month start (UTC).
//   Task message: {id, state, step} with state = ActiveTaskModel.AwardState (-1 running, 0 can claim, 1 claimed).
//   Rewards are Cfg_Award (mostly cheese = battle pass XP).
// Progress (Cfg_Task.conType, from the task texts): 103 log in, 13 win a battle (conPara3 1; Cfg_Task.mods = battle types),
//   1 defeat N heroes, 7 deal N damage, 9 heal N, 8 shield N, 12 summon N times, 30 spend N gold, 31 spend N Fantasy Plume.
//   Social tasks (posts, comments, likes, shares, friendly matches, spectating, card exchange, activities) have no system yet and
//   stay at 0.
import { on } from './game.ts';
import { table } from './cfg.ts';
import { loadPlayer, savePlayer, type PlayerRecord } from './players.ts';
import { resolveAward, grant } from './awards.ts';
import { eventProgress } from './events.ts';
import { n, nextMidnight, nextMonday } from './util.ts';


interface TaskState {
  id: number;
  step: number;
  state: number; // -1 running, 0 can claim, 1 claimed
}
interface Period {
  until: number;
  tasks: TaskState[];
}
type Tasks = Record<string, Period>; // by ActiveType 0/1/2

const nextMonth = () => {
  const d = new Date();
  return Math.floor(Date.UTC(d.getUTCFullYear(), d.getUTCMonth() + 1, 1) / 1000);
};
const untilFor = (type: number) => (type === 0 ? nextMidnight() : type === 1 ? nextMonday() : nextMonth());

function roll(type: number): TaskState[] {
  const groups = Object.values(table('Cfg_PassTask_Json')).filter((r) => n(r.enabled) === 1 && n(r.passTaskType) === type)
    .sort((a, b) => n(a.displaySort) - n(b.displaySort));
  const all = Object.values(table('Cfg_Task_Json'));
  const out: TaskState[] = [];
  for (const g of groups) {
    const rows = all.filter((t) => n(t.group) === n(g.taskGroup));
    const total = rows.reduce((s, r) => s + (n(r.weight) || 1), 0);
    let x = Math.random() * total;
    const pick = rows.find((r) => (x -= n(r.weight) || 1) < 0) ?? rows[0];
    if (pick) out.push({ id: n(pick.id), step: 0, state: -1 });
  }
  return out;
}

function tasksOf(p: PlayerRecord): Tasks {
  const r = p as PlayerRecord & { passTasks?: Tasks };
  r.passTasks ??= {};
  const now = Math.floor(Date.now() / 1000);
  for (const type of [0, 1, 2]) {
    const cur = r.passTasks[type];
    if (!cur || cur.until <= now) r.passTasks[type] = { until: untilFor(type), tasks: roll(type) };
  }
  return r.passTasks;
}

export interface TaskEvent {
  battleType?: number;
  /** Battle end: won, the player's heroes, cards played per skill_type. */
  won?: boolean;
  heroes?: number[];
  skillType?: number;
  /** Item gains (conType 38 "collect N candies"). */
  item?: number;
  /** Summons (conType 12): Cfg_DrawShop.cardPoolType, 2 = Star, 3 to 5 = Cosmic. */
  pool?: number;
  /** Circle posts (conType 11): a status update, not a trade, battle or duel post. */
  status?: boolean;
}

/** Whether a task's extra conditions hold for this progress event (pass tasks and event tasks alike). */
export function taskMatches(cfg: Record<string, unknown>, ev: TaskEvent): boolean {
  const mods = String(cfg.mods ?? '').split(';').map(Number).filter(Boolean);
  if (mods.length && ev.battleType !== undefined && !mods.includes(ev.battleType)) return false;
  const p2 = String(cfg.conPara2 ?? '').split(';').map(Number).filter((x) => !Number.isNaN(x));
  switch (n(cfg.conType)) {
    case 13: return n(cfg.conPara3) !== 1 || !!ev.won; // play (0) or win (1) N battles
    case 14: return !!ev.won && !!ev.heroes?.includes(n(cfg.conPara3)); // win N with hero conPara3
    case 2: return ev.skillType !== undefined && p2.includes(ev.skillType); // play N cards of skill_type conPara2
    case 10: return n(cfg.conPara3) === 1 ? !!ev.won : ev.won === undefined; // spectate N battles (0), or see the watched player win (1)
    case 11: return n(cfg.conPara2) !== 1 || !!ev.status; // N posts, or N status updates (1)
    case 12: { // N summons, of the kinds in conPara2 ("2" Star, "3;4" Cosmic; none = any)
      const pools = p2.filter((x) => x > 0);
      return !pools.length || ev.pool === undefined || pools.includes(ev.pool === 5 ? 4 : ev.pool);
    }
    case 38: return ev.item === n(cfg.conPara2); // collect N of item conPara2
    default: return true;
  }
}

/**
 * A finished battle (any type but tutorial / trial; Cfg_Task.mods picks the battle types): play / win (13), win with a hero (14),
 * cards played by type (2), mana spent (5), turns (6), emotes sent (15, once per battle).
 */
export function battleEndProgress(p: PlayerRecord, s: { battleType: number; won: boolean; heroes: number[]; skillTypes: Map<number, number>;
  mana: number; turns: number; emoted: boolean }) {
  const ev: TaskEvent = { battleType: s.battleType, won: s.won, heroes: s.heroes };
  taskProgress(p, 13, 1, ev);
  taskProgress(p, 14, 1, ev);
  for (const [skillType, count] of s.skillTypes) taskProgress(p, 2, count, { ...ev, skillType });
  taskProgress(p, 5, s.mana, ev);
  taskProgress(p, 6, s.turns, ev);
  if (s.emoted) taskProgress(p, 15, 1, ev);
}

/** Other task systems fed by the same progress events (guild.ts guild tasks, career.ts Chronicles). */
export const progressHooks: ((p: PlayerRecord, conType: number, amount: number, ev: TaskEvent) => void)[] = [];

/** Advance every running task of a condition type by `amount` (the caller saves the player). */
export function taskProgress(p: PlayerRecord, conType: number, amount: number, ev: TaskEvent = {}) {
  if (amount <= 0) return;
  eventProgress(p, conType, amount, ev);
  for (const h of progressHooks) h(p, conType, amount, ev);
  for (const period of Object.values(tasksOf(p))) {
    for (const t of period.tasks) {
      if (t.state !== -1) continue;
      const cfg = table('Cfg_Task_Json')[t.id];
      if (!cfg || n(cfg.conType) !== conType) continue;
      if (!taskMatches(cfg, ev)) continue;
      t.step = Math.min(n(cfg.conPara1), t.step + amount);
      if (t.step >= n(cfg.conPara1)) t.state = 0;
    }
  }
}

/** After a battle: wins, defeated heroes, damage / heal / shield of the player's team. */
export function battleTaskProgress(p: PlayerRecord, battleType: number, won: boolean, s: { kills: number; dam: number; heal: number; obs: number }) {
  const ev = { battleType };
  taskProgress(p, 1, s.kills, ev);
  taskProgress(p, 7, s.dam, ev);
  taskProgress(p, 9, s.heal, ev);
  taskProgress(p, 8, s.obs, ev);
}

// Claimed tasks are left out: the client drops a task from the list when it is claimed and has no "claimed" look for one (ActiveTaskItem
// shows it as claimable again, and a tap then does nothing), so a reopened panel must not bring them back.
const periodMsg = (pd: Period) => ({ tasks: pd.tasks.filter((t) => t.state !== 1).map((t) => ({ id: t.id, state: t.state, step: t.step })),
  nextRefreshTime: pd.until });
export function activeTasksMsg(p: PlayerRecord) {
  const t = tasksOf(p);
  return { dayTasks: [periodMsg(t[0])], weekTasks: [periodMsg(t[1])], monthTasks: [periodMsg(t[2])] };
}

export function registerTasks() {
  on(2068, (s, _req, hdr) => {
    const p = loadPlayer(s.userId);
    if (!p) return s.send(2068, {}, { uid: hdr.uid, errcode: 1 });
    taskProgress(p, 103, 1); // "log in" (the panel is opened while logged in)
    const activeTasks = activeTasksMsg(p);
    savePlayer(p);
    s.send(2068, { activeTasks }, { uid: hdr.uid });
  });
  // request2102 {redPos}: the client reports an item it has looked at (RedPointController.OnSyncRedPos(s)State, e.g. type 17 = a
  // skin). OnRsp2102 feeds the answer to RedPointModel.ParseRedPos as the server's red dots, so echoing the report put a "!" on
  // every skin the player tapped. The revival keeps no server-side red dots (login sends none): answer with none.
  on(2102, (s, _req, hdr) => s.send(2102, { redPos: {} }, { uid: hdr.uid }));
  // request2069 {activeType, taskId}: claim a finished task.
  on(2069, (s, req, hdr) => {
    const r = req as { activeType?: number; taskId?: number };
    const p = loadPlayer(s.userId);
    const t = p ? tasksOf(p)[n(r.activeType)]?.tasks.find((x) => x.id === n(r.taskId)) : undefined;
    if (!p || !t || t.state !== 0) return s.send(2069, { activeType: n(r.activeType), taskId: n(r.taskId), awards: [] }, { uid: hdr.uid, errcode: 1 });
    t.state = 1;
    const awards = grant(p, resolveAward(n(table('Cfg_Task_Json')[t.id]?.awardID)));
    savePlayer(p);
    s.send(2069, { activeType: n(r.activeType), taskId: t.id, awards }, { uid: hdr.uid });
  });
}
