// Skin trials (request1501 ty 9): the opponent is a training-dummy lineup (GlobalConfig trialLineup = Cfg_ArenaNPC 7001 / 7002,
// four H099 dummies), the player's allies are dummies too (all but the tried hero) and the player always goes first (live
// reports 2026-12-04: random AI teams, "Going second", the player's own lineup as allies).
// In-process against a throwaway copy of the local data; with MT_AUTOPLAY the AI plays both sides for a while.
//   npx tsx tools/test_trial_dummy.ts [userId]
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'mt-trial-'));
fs.cpSync(path.resolve('data'), tmp, { recursive: true, filter: (f) => !f.includes(`${path.sep}backups`) && !f.includes(`${path.sep}battles${path.sep}`) });
process.env.MT_DATA_DIR = tmp;
process.env.MT_AUTOPLAY = '1';
const { handlerForTest } = await import('../src/game.ts');
const { registerBattle, abandonBattle } = await import('../src/battle.ts');
registerBattle();
const uid = Number(process.argv[2]) || 1000015;
const sent: { cmd: number; body: any }[] = [];
const sess = { userId: uid, id: uid, send: (cmd: number, body: any) => sent.push({ cmd, body }) } as any;
const checks: [string, boolean][] = [];
let firstOk = 0, dummyOk = 0, alliesOk = 0;
const N = 20;
for (let i = 0; i < N; i++) {
  sent.length = 0;
  handlerForTest(1501)!(sess, { ty: 9, cfgid: 110037, skinId: 1100372 }, { cmdid: 1501, uid: '1', errcode: 0 } as any);
  const start = sent.find((x) => x.cmd === 1111)?.body;
  const [first, second] = start?.teams ?? [];
  if (String(first?.teamid) === String(uid)) firstOk++;
  if (second?.cells?.every((c: any) => c.heroid === 110099) && second.cells.length === 4) dummyOk++;
  const mine = (first?.cells ?? []).map((c: any) => c.heroid);
  if (mine.length === 4 && mine.filter((h: number) => h === 110037).length === 1 && mine.filter((h: number) => h === 110099).length === 3) alliesOk++;
  if (i < N - 1) abandonBattle(uid);
}
checks.push([`player goes first in ${firstOk}/${N} trials`, firstOk === N]);
checks.push([`opponent is four training dummies (110099) in ${dummyOk}/${N} trials`, dummyOk === N]);
checks.push([`own side is the tried hero (110037) + three dummies in ${alliesOk}/${N} trials`, alliesOk === N]);
// let the last one play (autoplay: mulligan after 4 s, then AI turns on both sides): the dummies (one gear card at most) take
// their turn and hand it back, so the battle goes on
const turnLog: string[] = [];
const write = process.stdout.write.bind(process.stdout);
(process.stdout as any).write = (chunk: any, ...rest: any[]) => {
  for (const m of String(chunk).matchAll(/Turn\(teamid:(\d+)/g)) turnLog.push(m[1]);
  return write(chunk, ...rest);
};
const until = Date.now() + 120000;
while (Date.now() < until) {
  const i = turnLog.indexOf('7001') >= 0 ? turnLog.indexOf('7001') : turnLog.indexOf('7002');
  if (i >= 0 && turnLog.slice(i + 1).includes(String(uid))) break;
  await new Promise((r) => setTimeout(r, 500));
}
process.stdout.write = write;
const dummyTurn = turnLog.some((t) => t === '7001' || t === '7002');
checks.push([`autoplay turns: ${turnLog.join(' -> ')}`, turnLog[0] === String(uid) && dummyTurn && turnLog.lastIndexOf(String(uid)) > turnLog.findIndex((t) => t !== String(uid))]);
abandonBattle(uid);
for (const [x, ok] of checks) console.log(ok ? 'ok  ' : 'FAIL', x);
fs.rmSync(tmp, { recursive: true, force: true });
process.exit(checks.every((c) => c[1]) ? 0 : 1);
