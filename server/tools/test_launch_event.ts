// Kylin and Sue released (summons, choice boxes, draft), Sue's launch event: window, tabs, claims, copies for level 3, the skin.
//   npx tsx tools/test_launch_event.ts
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';

process.env.MT_DATA_DIR = fs.mkdtempSync(path.join(os.tmpdir(), 'mt-launch-'));
const { table } = await import('../src/cfg.ts');
const { refreshLive } = await import('../src/live.ts');
const { schedule, scheduleText } = await import('../src/schedule.ts');
const { commonActivities, eventProgress, claimEventTask, openEvents } = await import('../src/events.ts');
const { getOrCreatePlayer } = await import('../src/players.ts');
const { isReleased, resolveAward } = await import('../src/awards.ts');
let failures = 0;
const check = (ok: boolean, what: string) => { console.log(`${ok ? 'ok  ' : 'FAIL'} ${what}`); if (!ok) failures++; };
const SUE = 120250, KYLIN = 120251, EVENT = 22;

// ---- released
check([110050, 110051].every((h) => Number(table('Cfg_Hero_Json')[h].beginDate) === 0) && [SUE, KYLIN, 125196, 125197].every((i) => isReleased(i)), 'Kylin, Sue, Sugar Melody and Endless Winter are released');
check(isReleased(125195) && isReleased(126826), 'Moonlit Hare and its portrait are released (no source yet)');
const pool = (d: number, item: number) => Object.values(table('Cfg_Drop_Json')).find((r) => Number(r.dropId) === d && Number(r.itemId) === item) as { itemNum: number } | undefined;
check([106, 107, 108, 109, 110, 111].every((d) => pool(d, SUE)?.itemNum === pool(d, 120244)?.itemNum), 'Sue is in every Silver pool with the copies of a Silver hero');
check([108, 109, 110, 111].every((d) => pool(d, KYLIN)?.itemNum === pool(d, 120248)?.itemNum), 'Kylin is in every pool of a Gold hero');
// the real Cosmic Summon: ten at a time until both came
const { draw } = await import('../src/shop.ts');
const { addItem } = await import('../src/players.ts');
const s = getOrCreatePlayer(990002, { uuid: 'y', deviceUuid: 'y', nickname: 'y' });
let tens = 0;
const got = (i: number) => s.items.some((x) => x.itemid === i && x.itemnum > 0);
while (!(got(SUE) && got(KYLIN)) && tens < 3000) { addItem(s, 120608, 10); draw(s, 27, 2); tens++; }
check(got(SUE) && got(KYLIN), `both came out of the Cosmic Summon (${tens} x 10 summons)`);
// every released hero is in the Star or the Cosmic Summon
const inSummons = new Set(Object.values(table('Cfg_Drop_Json')).filter((r) => [10021, 10023, 10271, 10273].includes(Number(r.dropId))).map((r) => Number(r.itemId)));
const missing = Object.values(table('Cfg_Item_Json')).filter((i) => Number(i.itemType) === 3 && isReleased(Number(i.itemId)) && [2, 3].includes(Number(table('Cfg_Hero_Json')[Number(i.para1)]?.rare))
  && Number(table('Cfg_Hero_Json')[Number(i.para1)]?.active) === 1 && !inSummons.has(Number(i.itemId))).map((i) => i.itemId);
check(!missing.length, `no released Silver or Gold hero is missing from the summons ${missing}`);
check(pool(125, 125197)?.itemNum === 1, 'Endless Winter is among the random skins of the shop');
const box = (id: number, item: number) => Object.values(table('Cfg_SelectAward_Json')).filter((r) => Number(r.selectId) === id && (Number(r.itemId) === item || Number(r.needOwnItem) === item)).length;
check([101, 103].every((b) => box(b, SUE) === 2 && !box(b, KYLIN)) && [102, 104].every((b) => box(b, KYLIN) === 2 && !box(b, SUE)), 'Silver boxes offer Sue, Gold boxes Kylin (card or Soul Prism)');

// ---- the event's window: starts with this server, keeps its start
refreshLive();
const ev = table('Cfg_EventConfig_Json')[EVENT];
const start = Number(ev.startDate), end = Number(ev.endDate), now = Date.now() / 1000;
check(Math.abs(start - now) < 60 && end % 86400 === 0 && end - start >= 14 * 86400 && end - start < 15 * 86400, `runs from now for two weeks (${((end - start) / 86400).toFixed(1)} days)`);
check(JSON.parse(fs.readFileSync(path.join(process.env.MT_DATA_DIR, 'launches.json'), 'utf8'))[EVENT] === start && scheduleText().includes(`e:22:${start}:${end}`), 'the start is kept and sent at login');
check(Number(schedule(end + 5).events[EVENT].startDate) === start, 'it does not come back afterwards');

// ---- tasks
const p = getOrCreatePlayer(990001, { uuid: 'x', deviceUuid: 'x', nickname: 'x' });
const id = (i: number) => 82000000 + i;
const step = (i: number) => (commonActivities(p)[EVENT].tasks as { taskId: number; finishNum: number }[]).find((t) => t.taskId === id(i))!.finishNum;
const copies = () => p.items.find((i) => i.itemid === SUE)?.itemnum ?? 0;
const sue = () => p.roles.find((r) => r.rolecfgid === 110050);
const fight = (n: number, won: boolean, heroes: number[] = [], battleType = 5) => { for (const type of [13, 14]) eventProgress(p, type, n, { battleType, won, heroes }); };
check([1, 4, 5, 8].every((i) => claimEventTask(p, EVENT, id(i)) === null), 'nothing to claim at first');
const goal = (i: number) => Number(table('Cfg_Task_Json')[id(i)].conPara1);
fight(goal(1) - goal(3), false);
eventProgress(p, 2, goal(2), { battleType: 5, skillType: 2 });
fight(goal(3), true, [], 3);
check(step(3) === 0 && step(2) === goal(2), 'friendly battles do not count as wins');
fight(goal(3) - 1, true);
check(claimEventTask(p, EVENT, id(4)) === null && !sue(), 'Sue waits for the last win');
fight(1, true);
check(step(1) === goal(1), 'matches played and won add up');
const gold = p.items.find((i) => i.itemid === 120600)?.itemnum ?? 0;
check([1, 2, 3].every((i) => !!claimEventTask(p, EVENT, id(i))) && p.items.find((i) => i.itemid === 120600)!.itemnum === gold + 300, 'the three tasks give 100 Gold each');
check(step(4) === 3 && !!claimEventTask(p, EVENT, id(4)) && !!sue(), 'all three: Sue joins');
const need = [1, 2].reduce((s, lv) => s + Number(table('Cfg_HeroLvUp_Json')[`110050${String(lv).padStart(2, '0')}`].consumeNum1), 0);
check(copies() === need && need === 6, `${copies()} copies: exactly what level 3 costs`);
check(step(5) === goal(2) && step(7) === 0, 'tab 2 counts from the start, wins only with her');
fight(goal(7), true, [110050]);
eventProgress(p, 2, goal(5), { battleType: 5, skillType: 4 });
check(step(7) === goal(7) && step(8) === 2 && claimEventTask(p, EVENT, id(8)) === null, 'the skin waits for the last of the three');
eventProgress(p, 9, goal(6), { battleType: 5 });
check(!!claimEventTask(p, EVENT, id(8)) && !!sue()?.skins.includes(1100501), 'all three done: her skin, also before the goodies are claimed');
check(claimEventTask(p, EVENT, id(8))?.length === 0, 'only once');
check(openEvents().some((e) => Number(e.eventId) === 21), 'the Christmas event runs beside it');
fs.rmSync(process.env.MT_DATA_DIR, { recursive: true, force: true });
console.log(failures ? `${failures} FAILED` : 'all launch checks passed');
process.exit(failures ? 1 : 0);
