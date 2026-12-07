// The turn clock (src/battle/turnclock.ts): the rules, then a battle vs the AI in real time (about 1.5 minutes): a turn that runs
// out without a card is followed by a 20 s one, a card brings the full time back and later cards add time; both clocks (1117).
//   npx tsx tools/test_turn_clock.ts [userId]
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'mt-clock-'));
fs.cpSync(path.resolve('data'), tmp, { recursive: true, filter: (f) => !f.includes(`${path.sep}backups`) && !f.includes(`${path.sep}battles${path.sep}`) });
Object.assign(process.env, { MT_DATA_DIR: tmp, MT_HUMAN_FIRST: '1', MT_FAST: '1', MT_NO_MULLIGAN: '1', MT_TURN_SECS: '30' });
const { extendTurn } = await import('../src/battle/turnclock.ts');
const { handlerForTest } = await import('../src/game.ts');
const { registerBattle, startBattle, abandonBattle } = await import('../src/battle.ts');
const { root } = await import('../src/proto.ts');
const checks: [string, boolean][] = [];
const eq = (what: string, got: number, want: number) => checks.push([`${what}: ${got}`, got === want]);

eq('mid-turn: +1.5 s', extendTurn(30_000, 0, 60_000, 60, false), 61_500);
eq('never more than 60 s on the clock', extendTurn(500, 0, 60_000, 60, false), 60_500);
eq('not past 120 s', extendTurn(100_000, 0, 119_000, 60, false), 120_000);
eq('at 120 s nothing', extendTurn(100_000, 0, 120_000, 60, false), 120_000);
eq('too late (the client has locked the hand)', extendTurn(58_000, 0, 60_000, 60, false), 60_000);
eq('back from away: full time', extendTurn(5_000, 0, 20_000, 60, true), 61_500);
let end = 60_000;
for (let i = 1; i <= 15; i++) end = extendTurn(i * 5000, 0, end, 60, false);
eq('15 cards, one every 5 s', end, 82_500);

registerBattle();
const uid = Number(process.argv[2]) || 1000015;
const sent: { at: number; cmd: number; body: any }[] = [];
const sess = { userId: uid, id: uid, send: (cmd: number, body: any) => sent.push({ at: Date.now(), cmd, body }) } as any;
const call = (cmd: number, req: unknown) => handlerForTest(cmd)!(sess, req, { cmdid: cmd, uid: '1', errcode: 0 } as any);
const wait = (ms: number) => new Promise((r) => setTimeout(r, ms));
const ev = (name: string, body: object) => {
  const t = root.lookupType(`Protocol.${name}`);
  call(1112, { clntevents: [{ type_url: `type.googleapis.com/Protocol.${name}`, value: t.encode(t.fromObject(body)).finish() }] });
};
const clocks = () => sent.filter((x) => x.cmd === 1117 && String(x.body.teamid) === String(uid));
const left = (c: { at: number; body: any }) => c.body.endtime - c.at / 1000;
const near = (what: string, got: number, want: number) => checks.push([`${what}: ${got.toFixed(1)} s`, Math.abs(got - want) <= 1.6]);
const b = startBattle([sess], 5) as any;
call(1605, { ty: 1 });
await wait(1500);
near('first turn', left(clocks()[0]), 30);
for (let i = 0; i < 900 && clocks().length < 2; i++) await wait(100);
checks.push(['the idle turn ran out, next own turn came', clocks().length === 2]);
if (clocks()[1]) near('turn after an idle one', left(clocks()[1]), 20);
await wait(5000);
// any playable card: the server refuses the others
call(1111, {});
await wait(50);
const me = sent.filter((x) => x.cmd === 1111).pop()?.body.teams.find((t: any) => String(t.teamid) === String(uid));
const foe = sent.filter((x) => x.cmd === 1111).pop()?.body.teams.find((t: any) => String(t.teamid) !== String(uid));
sent.length = 0;
const target = String(foe?.cells?.find((c: any) => (c.hpnow ?? c.hp ?? 1) > 0)?.cellid ?? '');
let plays = 0;
for (const c of me?.nowskills ?? []) {
  const n = clocks().length;
  ev('UseCardEvent', { cardid: String(c.uid), atkteamid: String(uid), atkcellid: String(c.cellid ?? ''), defcellid: target });
  await wait(1000);
  if (clocks().length > n) plays++;
}
checks.push([`cards that moved the clock: ${plays}`, plays >= 2]);
if (clocks()[0]) near('first card of the short turn: full time', clocks()[0].body.endtime - clocks()[0].at / 1000, 26.5);
const ends = clocks().map((c) => c.body.endtime);
checks.push([`the end only moves later: ${ends.map((x: number) => x - ends[0])}`, ends.every((x: number, i: number) => !i || x >= ends[i - 1])]);
abandonBattle(uid);
for (const [x, ok] of checks) console.log(ok ? 'ok  ' : 'FAIL', x);
fs.rmSync(tmp, { recursive: true, force: true });
process.exit(checks.every((c) => c[1]) ? 0 : 1);
