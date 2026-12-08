// Event tasks: an event re-dated to now shows as CommonActivity, battle wins count (conType 13), conType 19 counts finished
// listed tasks, claims pay once.
import { table } from '../src/cfg.ts';
import { commonActivities, eventProgress, claimEventTask } from '../src/events.ts';
import { activitiesMsg } from '../src/signin.ts';
import type { PlayerRecord } from '../src/players.ts';
const ev = table('Cfg_EventConfig_Json')[17];
const now = Math.floor(Date.now() / 1000);
Object.assign(ev, { startDate: now - 100, endDate: now + 86400 });
const p = { userId: 1, roles: [], equips: [], items: [], lineups: [] } as unknown as PlayerRecord;
const ids = (ev.taskID as number[]).map(Number);
const t13 = ids.find((id) => Number(table('Cfg_Task_Json')[id]?.conType) === 13)!;
const need = Number(table('Cfg_Task_Json')[t13].conPara1);
const checks: [string, boolean][] = [];
checks.push(['event 17 listed', !!commonActivities(p)[17]]);
checks.push(['claim before done refused', claimEventTask(p, 17, t13) === null]);
const mods = String(table('Cfg_Task_Json')[t13].mods ?? '').split(';').map(Number).filter(Boolean);
eventProgress(p, 13, need, { battleType: mods[0] ?? 5, won: true });
const task = (commonActivities(p)[17].tasks as { taskId: number; finishNum: number; state: number }[]).find((x) => x.taskId === t13)!;
checks.push([`win task ${t13} at ${need}`, task.finishNum === need]);
const a = claimEventTask(p, 17, t13);
checks.push(['claimed', !!a && a.length > 0]);
checks.push(['claim twice pays nothing', claimEventTask(p, 17, t13)?.length === 0]);
const t19 = ids.find((id) => Number(table('Cfg_Task_Json')[id]?.conType) === 19);
if (t19) checks.push([`conType 19 task ${t19} counts`, ((commonActivities(p)[17].tasks as { taskId: number; finishNum: number }[]).find((x) => x.taskId === t19)!.finishNum) >= 1 || !String(table('Cfg_Task_Json')[t19].conPara2).split(';').map(Number).includes(t13)]);
checks.push(['2506 encodes', Object.keys((activitiesMsg(p) as { activitys: Record<string, unknown> }).activitys).includes('17')]);
for (const [x, ok] of checks) console.log(ok ? 'ok  ' : 'FAIL', x);
process.exit(checks.every((c) => c[1]) ? 0 : 1);
