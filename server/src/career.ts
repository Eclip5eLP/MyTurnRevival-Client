// M4 career ("News" button, UILobbyAchieve; AchieveTaskController 2701 chapter / 2702 claim; Player.achievementTask at login).
//   Cfg_CareerTask: chapters of 5 Cfg_Task ids; taskID1 is the chapter's final task (conType 33: claim the listed tasks).
//   Task {id, state, step}: state = AwardState (-1 running, 0 can claim, 1 claimed). The shown chapter is the first one that is
//   not fully claimed.
// Conditions (Cfg_Task.conType, from the task texts): 28 N heroes at hero level >= conPara2, 27 hero conPara2 at level >= N,
//   35 N talents unlocked, 36 best rank tier >= N (mods 5 Standard / 7 Ranked), 12 N summons, 34 N card-shop buys,
//   33 the tasks in conPara2 claimed. 32 N cards with >= X stars, 26 card X stars (cards.ts). 11/41 Circle posts (circle.ts).
//   Counted from the pass-task events (tasks.ts taskProgress, same Cfg_Task.mods / conPara3 rules), per task: 13 play / win N
//   battles ("Play 1 Peak battle" = mods 6;7, the Draft modes), 25 share N battles in the Circle, 20 post N card comments.
import { on, sessionOf } from './game.ts';
import { table } from './cfg.ts';
import { loadPlayer, savePlayer, saveHooks, type PlayerRecord } from './players.ts';
import { resolveAward, grant } from './awards.ts';
import { rankOf, RANKED, STANDARD } from './arena.ts';
import { cardsOf, cardStar } from './cards.ts';
import { progressHooks, taskMatches, type TaskEvent } from './tasks.ts';

const n = (v: unknown) => Number(v) || 0;

interface CareerState {
  claimed: number[];
  counters: Record<string, number>; // event counts by conType
}
function stateOf(p: PlayerRecord): CareerState {
  const r = p as PlayerRecord & { career?: CareerState };
  r.career ??= { claimed: [], counters: {} };
  return r.career;
}

/** Count an event for career tasks (12 summons, 34 card-shop buys). */
export function careerEvent(p: PlayerRecord, conType: number, amount = 1) {
  const st = stateOf(p);
  st.counters[conType] = (st.counters[conType] ?? 0) + amount;
  pushIfChanged(p);
}

/** Condition types counted per task from the pass-task events (counters key `t<taskId>`). */
const EVENT_TYPES = new Set([13, 20, 25]);

/** A pass-task event: advance the unclaimed Chronicles tasks of that condition it matches (mods, win only, ...). */
function careerTaskEvent(p: PlayerRecord, conType: number, amount: number, ev: TaskEvent) {
  if (!EVENT_TYPES.has(conType)) return;
  const st = stateOf(p);
  for (const ch of chapters()) for (const id of chapterTasks(ch)) {
    const cfg = table('Cfg_Task_Json')[id];
    if (!cfg || n(cfg.conType) !== conType || st.claimed.includes(id) || !taskMatches(cfg, ev)) continue;
    st.counters[`t${id}`] = Math.min(n(cfg.conPara1), (st.counters[`t${id}`] ?? 0) + amount);
  }
}

/** What each online client last received as its current Chronicles chapter (JSON of achievementMsg). */
const lastSent = new Map<number, string>();
/** The Chronicles page shows what the client last received (login, or paging with 2701). Most task conditions are computed from
 *  the save (hero levels, talents, rank tier, card stars, Circle posts, ...), so after every save the current chapter is
 *  recomputed and pushed (unasked 2701) when it changed: a finished task shows at once instead of after the next login. */
function pushIfChanged(p: PlayerRecord) {
  const s = sessionOf(p.userId);
  if (!s) return void lastSent.delete(p.userId);
  const msg = achievementMsg(p);
  const key = JSON.stringify(msg);
  if (lastSent.get(p.userId) === key) return;
  lastSent.set(p.userId, key);
  s.send(2701, { achievementTask: msg });
}

const chapters = () => Object.values(table('Cfg_CareerTask_Json')).sort((a, b) => n(a.sort) - n(b.sort));
const chapterTasks = (ch: Record<string, unknown>) => [1, 2, 3, 4, 5].map((i) => n(ch[`taskID${i}`])).filter(Boolean);

function progress(p: PlayerRecord, id: number): { step: number; goal: number } {
  const cfg = table('Cfg_Task_Json')[id] ?? {};
  const goal = n(cfg.conPara1);
  const para2 = String(cfg.conPara2 ?? '');
  const st = stateOf(p);
  switch (n(cfg.conType)) {
    case 28: return { step: p.roles.filter((r) => r.rolelv >= n(para2)).length, goal };
    case 27: return { step: p.roles.find((r) => r.rolecfgid === n(para2))?.rolelv ?? 0, goal };
    case 35: return { step: p.roles.reduce((s, r) => s + (r.talents?.length ?? 0), 0), goal };
    case 36: {
      const mode = String(cfg.mods ?? '').split(';').map(Number).includes(RANKED) ? RANKED : STANDARD;
      const rec = rankOf(p, mode);
      const rows = Object.values(table('Cfg_Rank_Json')).filter((r) => n(r.mods) === mode);
      const best = rows.filter((r) => n(r.totalPoint) <= rec.maxScore).reduce((m, r) => Math.max(m, n(r.rank)), 1);
      return { step: best, goal };
    }
    case 32: return { step: Object.values(cardsOf(p)).filter((c) => c.star >= n(para2)).length, goal }; // N cards with >= X stars
    case 26: return { step: cardStar(p, n(para2)), goal }; // a given card's stars
    case 33: return { step: para2.split(';').map(Number).filter((t) => st.claimed.includes(t)).length, goal };
    case 12: case 34: case 11: case 41: return { step: st.counters[n(cfg.conType)] ?? 0, goal };
    case 13: case 20: case 25: return { step: st.counters[`t${id}`] ?? 0, goal };
    default: return { step: 0, goal: goal || 1 };
  }
}

function chapterMsg(p: PlayerRecord, index: number) {
  const ch = chapters()[index];
  const st = stateOf(p);
  const tasks = (ch ? chapterTasks(ch) : []).map((id) => {
    const { step, goal } = progress(p, id);
    const state = st.claimed.includes(id) ? 1 : step >= goal ? 0 : -1;
    return { id, state, step: Math.min(step, goal) };
  });
  return { chapter: n(ch?.id) || index + 1, tasks };
}

/** Current Chronicles chapter, 1-based (the first chapter with an unclaimed task; past the last one when all are done). */
export function currentChapter(p: PlayerRecord): number {
  const st = stateOf(p);
  const list = chapters();
  const i = list.findIndex((ch) => chapterTasks(ch).some((t) => !st.claimed.includes(t)));
  return i < 0 ? list.length + 1 : i + 1;
}

/** Player.achievementTask: the first chapter that still has an unclaimed task. */
export function achievementMsg(p: PlayerRecord) {
  const st = stateOf(p);
  const list = chapters();
  const i = list.findIndex((ch) => chapterTasks(ch).some((t) => !st.claimed.includes(t)));
  return chapterMsg(p, i < 0 ? list.length - 1 : i);
}

/** Account level = the Chronicles chapter the player is on (the profile's "Chronicles chapter"; 1 for a new account). It is
 *  stored as PlayerRecord.playerLv so every message that carries a level agrees. Battle scripts do NOT use it: the engine's
 *  getTeamAttr(playerLv) stays 1, so no card or item grows stronger with level (Cfg_SkillDefine A+B*playerLv has B empty in 2.1
 *  anyway). playerExp stays 0 (2.1 has no XP source). */
export function syncLevel(p: PlayerRecord): number {
  const lv = Math.max(1, Number(achievementMsg(p).chapter) || 1);
  p.playerLv = lv;
  return lv;
}

export function registerCareer() {
  saveHooks.push(pushIfChanged);
  progressHooks.push(careerTaskEvent);
  // request2701 {chapter}: a chapter's tasks (paging in the career book).
  on(2701, (s, req, hdr) => {
    const p = loadPlayer(s.userId);
    if (!p) return s.send(2701, {}, { uid: hdr.uid, errcode: 1 });
    const i = chapters().findIndex((c) => n(c.id) === n((req as { chapter?: number }).chapter));
    s.send(2701, { achievementTask: i < 0 ? achievementMsg(p) : chapterMsg(p, i) }, { uid: hdr.uid });
  });
  // request2702 {chapter, taskId}: claim a finished task.
  on(2702, (s, req, hdr) => {
    const r = req as { chapter?: number; taskId?: number };
    const p = loadPlayer(s.userId);
    const id = n(r.taskId);
    const ch = chapters().find((c) => n(c.id) === n(r.chapter));
    if (!p || !ch || !chapterTasks(ch).includes(id) || stateOf(p).claimed.includes(id)) {
      return s.send(2702, { chapter: n(r.chapter), taskId: id, awards: [] }, { uid: hdr.uid, errcode: 1 });
    }
    const { step, goal } = progress(p, id);
    if (step < goal) return s.send(2702, { chapter: n(r.chapter), taskId: id, awards: [] }, { uid: hdr.uid, errcode: 2 });
    stateOf(p).claimed.push(id);
    const awards = grant(p, resolveAward(n(table('Cfg_Task_Json')[id]?.awardID)));
    syncLevel(p); // a finished chapter moves the account level on
    s.send(2702, { chapter: n(r.chapter), taskId: id, awards }, { uid: hdr.uid }); // before the save's 2701 push
    savePlayer(p);
  });
}
