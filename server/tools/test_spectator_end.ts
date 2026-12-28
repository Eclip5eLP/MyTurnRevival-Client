// A spectator gets the end of the battle (response1444 without rewards, from the watched side) whichever way it ends; one who left does not
// (live report 2026-12-17: left sitting on the finished board). Battles are played by the server itself (autoplay).
import fs from 'node:fs'; import os from 'node:os'; import path from 'node:path';
const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'mt-spec-'));
fs.cpSync(path.resolve('data'), tmp, { recursive: true, filter: (f) => !f.includes(`${path.sep}backups`) && !f.includes(`${path.sep}battles${path.sep}`) });
process.env.MT_DATA_DIR = tmp; process.env.MT_FAST = '1'; process.env.MT_AUTOPLAY = '1';
const { handlerForTest } = await import('../src/game.ts');
const { registerBattle, startBattle } = await import('../src/battle.ts');
const { loadPlayer } = await import('../src/players.ts');
const { root } = await import('../src/proto.ts');
registerBattle();
let ok = true;
const check = (w: string, c: unknown) => { console.log(`${c ? 'ok  ' : 'FAIL'} ${w}`); ok &&= !!c; };
const ids = fs.readdirSync(path.join(tmp, 'players')).map((f) => Number(f.replace('.json', ''))).filter((id) => id && loadPlayer(id)?.lineups?.some((l) => l.members.length === 4)).slice(0, 4);
type Msg = { cmd: number; body: any };
const got = new Map<number, Msg[]>(ids.map((id) => [id, []]));
const sess = (userId: number) => ({ userId, id: userId, send: (cmd: number, body: any) => {
  if (cmd === 1444) { const t = root.lookupType('Protocol.response1444'); t.encode(t.fromObject(body)).finish(); } got.get(userId)!.push({ cmd, body }); } }) as any;
const [A, B, W, L] = ids.map(sess);
const call = (s: any, cmd: number, req: object) => handlerForTest(cmd)!(s, req, { cmdid: cmd, uid: '1', errcode: 0 } as any);
const wait = (ms: number) => new Promise((r) => setTimeout(r, ms));
const result = (id: number) => got.get(id)!.filter((m) => m.cmd === 1444);
const ended = async (id: number, n = 1) => { for (let i = 0; i < 600 && result(id).length < n; i++) await wait(100); await wait(300); return result(id).length; };
const ready = () => { for (const s of [A, B]) call(s, 1605, { ty: 1 }); };

startBattle([A, B], 5); ready();
await wait(200);
call(W, 1130, { lookuserid: ids[1], ty: 1 }); call(L, 1130, { lookuserid: ids[0], ty: 1 });
check('both get the battle', [2, 3].every((i) => got.get(ids[i])!.some((m) => m.cmd === 1111 && m.body.reconnect === 3)));
const rewards = () => { const p = loadPlayer(ids[2]) as any; return JSON.stringify([p.items, p.arena, p.cards, p.mails]); }; // only spectating tasks may move
const save = rewards();
call(L, 1130, { lookuserid: ids[0], ty: 2 });
await ended(ids[0]);
const pb = result(ids[1])[0]?.body, w = result(ids[2]);
check(`played to the end: the players have a result (${result(ids[0])[0]?.body.battleResult} / ${pb?.battleResult})`, pb && result(ids[0])[0].body.battleResult !== pb.battleResult);
check('the spectator gets one result, the watched player\'s', w.length === 1 && w[0].body.battleResult === pb?.battleResult && w[0].body.endType === 1);
check('with statistics, without rewards', w[0]?.body.showlogs.length === pb?.showlogs.length && !w[0]?.body.awards.length && !w[0]?.body.result.winGold && w[0]?.body.result.star.length === 2);
check('one who left gets none', result(ids[3]).length === 0);
check('the spectator wins nothing by it', rewards() === save);

startBattle([A, B], 5); ready();
await wait(200);
call(W, 1130, { lookuserid: ids[0], ty: 1 }); call(L, 1130, { lookuserid: ids[0], ty: 1 });
call(A, 1113, { op: 1 });
call(L, 1130, { lookuserid: ids[0], ty: 2 }); // leaves after the end, before the result
await ended(ids[2], 2);
check('surrender: the end at once (endType 2), a loss for the watched side', result(ids[2]).length === 2 && result(ids[2])[1].body.endType === 2 && result(ids[2])[1].body.battleResult === 2);
check('leaving between the end and the result: none', result(ids[3]).length === 0);
console.log(ok ? 'OK' : 'FAILED');
fs.rmSync(tmp, { recursive: true, force: true });
process.exit(ok ? 0 : 1);
