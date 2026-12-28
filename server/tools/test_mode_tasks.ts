// "Win 7 matches in Standard or Ranked mode" (60000010, Starry Night Rendezvous) counted battle type 1, which nobody plays: no player ever
// got any progress (live report 2026-12-28). Every running or repeating event's battle tasks must move with a battle players can start.
// Usage: npx tsx tools/test_mode_tasks.ts
import { table } from '../src/cfg.ts';
import { taskMatches } from '../src/tasks.ts';
let ok = true;
const check = (what: string, cond: boolean) => { if (!cond || !what.startsWith('event ')) console.log(`${cond ? 'ok  ' : 'FAIL'} ${what}`); ok &&= cond; };
const T = table('Cfg_Task_Json');
const won = (id: number, battleType: number, w = true) => taskMatches(T[id], { battleType, won: w });
check('60000010 counts a win of type 5 (Standard and Ranked)', won(60000010, 5));
check('60000010 does not count a loss', !won(60000010, 5, false));
check('60000010 does not count Draft', !won(60000010, 7) && !won(60000010, 6));
// the event's second tab wants Draft wins only
for (const id of [60000013, 60000014, 60000015, 60000016]) check(`${id} counts Draft wins only`, won(id, 7) && !won(id, 5) && !won(id, 3) && !won(id, 7, false));
let n = 0;
for (const ev of Object.values(table('Cfg_EventConfig_Json'))) {
  for (const id of ([] as unknown[]).concat(ev.taskID as unknown[] ?? []).map(Number)) {
    if (Number(T[id]?.conType) !== 13) continue;
    n++;
    check(`event ${ev.eventId} task ${id} can be done in Standard, Draft or a friendly match`, [3, 5, 6, 7].some((t) => won(id, t)));
  }
}
// every other kind: what the text asks for, and what must not count (live 2026-12-28: Star and Cosmic Summon tasks had the same progress)
const m = (id: number, ev: Record<string, unknown>) => taskMatches(T[id], ev);
const only = (what: string, id: number, yes: Record<string, unknown>[], no: Record<string, unknown>[]) =>
  check(`${id} ${what}`, yes.every((e) => m(id, e)) && no.every((e) => !m(id, e)));
const star = [{ pool: 2 }], cosmic = [{ pool: 3 }, { pool: 4 }, { pool: 5 }];
for (const id of [60000002, 3021003, 60000053, 60000055, 70000004]) only('counts Star Summons only', id, star, cosmic);
for (const id of [60000003, 3021004, 60000054, 60000056]) only('counts Cosmic Summons only', id, cosmic, star);
only('counts every summon', 220009, [...star, ...cosmic], []);
for (const id of [60000028, 3008061, 301106]) only('counts watched wins only', id, [{ won: true }], [{}]);
for (const id of [60000025, 60000026, 60000027, 60000073, 220006]) only('counts each spectated battle once', id, [{}], [{ won: true }]);
for (const id of [60000045, 3021006]) only('counts status updates only', id, [{ status: true }], [{ status: false }]);
only('counts every Circle post', 220001, [{ status: true }, { status: false }], []);
console.log(`${n} event tasks checked`, ok ? 'OK' : 'FAIL');
process.exit(ok ? 0 : 1);
