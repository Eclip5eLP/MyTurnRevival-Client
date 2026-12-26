// Boss mode (src/bossmode.ts): ranking order, best fight only, tries a day, rewards once a week by mail (also after a crash half-way),
// a fight that ends just after the reset. Throwaway data.   npx tsx tools/test_boss_mode.ts
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'mt-boss-'));
fs.cpSync(path.resolve('data'), tmp, { recursive: true, filter: (f) => !f.includes(`${path.sep}backups`) && !f.includes(`${path.sep}battles${path.sep}`) && !f.endsWith('boss.json') });
process.env.MT_DATA_DIR = tmp;
const { handlerForTest } = await import('../src/game.ts');
const { loadPlayer, allPlayers } = await import('../src/players.ts');
const { registerBattle, abandonBattle, battleTypeOf } = await import('../src/battle.ts');
const B = await import('../src/bossmode.ts');
const { EPOCH } = await import('../src/schedule.ts');
registerBattle();
B.registerBossMode();
let ok = true;
const check = (what: string, got: unknown, want: unknown) => { const g = JSON.stringify(got), w = JSON.stringify(want); if (g !== w) ok = false; console.log(g === w ? 'ok  ' : 'FAIL', what, g, g === w ? '' : `(want ${w})`); };
const users = allPlayers().filter((p) => p.lineups?.[0]?.members?.length === 4).slice(0, 12).map((p) => p.userId);
const now = Math.floor(Date.now() / 1000), w = B.weekOf(now);
const boss = B.bossOfWeek(w);
users.forEach((u, i) => B.recordScore(u, boss, 100 * (i + 1), now + i));
check('ranking', B.ranking(w).map((r) => r.userId), [...users].reverse());
check('a worse fight does not count', B.recordScore(users[0], boss, 50, now).best, 100);
const same = B.recordScore(users[0], boss, 100 * users.length, now + 500);
check('same damage later: behind', same.rank, 2);
check('new best', same.record, 1);

const sent: any[] = [];
const sess = { userId: users[3], id: 1, socket: {}, send: (cmd: number, body: any) => sent.push({ cmd, body }) } as any;
const call = (cmd: number) => { sent.length = 0; handlerForTest(cmd)!(sess, {}, { cmdid: cmd, uid: '1', errcode: 0 } as any); return sent.find((x) => x.cmd === cmd)?.body; };
check('tries at first', call(9140).tries, 3);
const errs = [];
for (let i = 0; i < 4; i++) {
  errs.push(call(9141).err);
  if (i === 0) { check('the battle starts', battleTypeOf(users[3]), 15); check('not while in it', call(9141).err, 'busy'); }
  abandonBattle(users[3]);
}
check('3 fights, then no more', errs, ['', '', '', 'tries']);
const st = call(9140);
check('window', [st.boss, st.tries, st.best, st.rank, st.players, st.rows.length], [boss, 0, 400, 1 + B.ranking(w).findIndex((r) => r.userId === users[3]), users.length, users.length]);
console.log('     ', JSON.stringify(st.rows[0]), JSON.stringify(call(9143)));

const mails = (u: number) => ((loadPlayer(u) as any).mails ?? []).filter((m: any) => m.title === 'Weekly Boss rewards');
const end = EPOCH + (w + 1) * 7 * 86400;
B.settle(end + 60);
check('no rewards right after the reset', users.map((u) => mails(u).length), users.map(() => 0));
const order = B.ranking(w).map((r) => r.userId);
B.settle(end + 2 * 3600);
B.settle(end + 3 * 3600);
check('one mail each', users.map((u) => mails(u).length), users.map(() => 1));
check('rewards by rank', [0, 1, 2, 3, 9, 10].map((i) => mails(order[i])[0].attachment.map((a: any) => a.num)), [[60, 3, 2], [45, 3, 1], [45, 3, 1], [30, 2], [30, 2], [15, 1]]);
check('a fight that ends after the rewards counts for nothing', B.recordScore(users[1], boss, 99999, end + 3 * 3600, w).record, 0);
check('next week starts empty, with another boss (or both are festive)', [B.ranking(w + 1).length, B.bossOfWeek(w + 1) !== boss || (B.festiveWeek(w) && B.festiveWeek(w + 1))], [0, true]);
const next = B.bossOfWeek(w + 1), end2 = end + 7 * 86400;
B.recordScore(users[2], next, 700, end2 - 60);
check('a fight that ends just after the reset counts for last week', [B.recordScore(users[1], next, 800, end2 + 600, w + 1).rank, B.ranking(w + 1).length, B.ranking(w + 2).length], [1, 2, 0]);
// Christmas: the festive boss in the weeks of 25 Dec and 1 Jan of every year, the rotation around them; the same boss twice in a row
const day = (y: number, m: number, d: number) => Date.UTC(y, m - 1, d) / 1000;
for (const y of [2027, 2028, 2032]) {
  const [xmas, ny] = [B.weekOf(day(y, 12, 25)), B.weekOf(day(y + 1, 1, 1))];
  check(`Christmas ${y}`, [xmas - 1, xmas, ny, ny + 1].map((k) => B.bossOfWeek(k) === 'evergreen'), [false, true, true, false]);
}
const x = B.weekOf(day(2027, 12, 25)), xEnd = EPOCH + (x + 1) * 7 * 86400;
B.recordScore(users[0], 'evergreen', 300, xEnd - 60, x);
check('the same boss two weeks in a row: a fight counts for the week it began in', [B.recordScore(users[1], 'evergreen', 500, xEnd + 600, x).rank, B.ranking(x).length, B.ranking(x + 1).length], [1, 2, 0]);
check('and one of the new week for the new week', [B.recordScore(users[1], 'evergreen', 200, xEnd + 900, x + 1).best, B.ranking(x + 1).length], [200, 1]);
fs.rmSync(tmp, { recursive: true, force: true });
console.log(ok ? 'OK' : 'FAIL');
process.exit(ok ? 0 : 1);
