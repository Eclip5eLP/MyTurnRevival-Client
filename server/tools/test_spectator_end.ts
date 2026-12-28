// A spectator gets the end of the battle (response1444 without rewards, from the watched side) whichever way it ends; one who left does not
// (live report 2026-12-17: left sitting on the finished board). Battles are played by the server itself (autoplay).
import fs from 'node:fs'; import os from 'node:os'; import path from 'node:path';
const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'mt-spec-'));
fs.cpSync(path.resolve('data'), tmp, { recursive: true, filter: (f) => !f.includes(`${path.sep}backups`) && !f.includes(`${path.sep}battles${path.sep}`) });
process.env.MT_DATA_DIR = tmp; process.env.MT_FAST = '1'; process.env.MT_AUTOPLAY = '1';
const { handlerForTest } = await import('../src/game.ts');
const { registerBattle, startBattle, resumeWatching, isWatching } = await import('../src/battle.ts');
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
const save = fs.readFileSync(path.join(tmp, 'players', `${ids[2]}.json`), 'utf8');
call(L, 1130, { lookuserid: ids[0], ty: 2 });
await ended(ids[0]);
const pb = result(ids[1])[0]?.body, w = result(ids[2]);
check(`played to the end: the players have a result (${result(ids[0])[0]?.body.battleResult} / ${pb?.battleResult})`, pb && result(ids[0])[0].body.battleResult !== pb.battleResult);
check('the spectator gets one result, the watched player\'s', w.length === 1 && w[0].body.battleResult === pb?.battleResult && w[0].body.endType === 1);
check('with statistics, without rewards', w[0]?.body.showlogs.length === pb?.showlogs.length && !w[0]?.body.awards.length && !w[0]?.body.result.winGold && w[0]?.body.result.star.length === 2);
check('one who left gets none', result(ids[3]).length === 0);
check('the spectator\'s save does not change by it', fs.readFileSync(path.join(tmp, 'players', `${ids[2]}.json`), 'utf8') === save);

startBattle([A, B], 5); ready();
await wait(200);
call(W, 1130, { lookuserid: ids[0], ty: 1 }); call(L, 1130, { lookuserid: ids[0], ty: 1 });
call(A, 1113, { op: 1 });
call(L, 1130, { lookuserid: ids[0], ty: 2 }); // leaves after the end, before the result
await ended(ids[2], 2);
check('surrender: the end at once (endType 2), a loss for the watched side', result(ids[2]).length === 2 && result(ids[2])[1].body.endType === 2 && result(ids[2])[1].body.battleResult === 2);
check('leaving between the end and the result: none', result(ids[3]).length === 0);

// the connection drops while watching (live report 2026-12-28: the board stood still for good)
const count = (s: any, cmd: number) => s.got.filter((m: Msg) => m.cmd === cmd).length;
const conn = (userId: number) => { const s: any = { userId, id: userId, socket: { destroyed: false }, got: [] as Msg[] }; s.send = (cmd: number, body: any) => { if (!s.socket.destroyed) s.got.push({ cmd, body }); }; return s; };
const w1 = conn(ids[2]), l1 = conn(ids[3]);
startBattle([A, B], 5); ready(); await wait(200);
call(w1, 1130, { lookuserid: ids[1], ty: 1 }); call(l1, 1130, { lookuserid: ids[0], ty: 1 });
w1.socket.destroyed = l1.socket.destroyed = true;
const w2 = conn(ids[2]), l2 = conn(ids[3]);
resumeWatching(w2, true); resumeWatching(l2, false);
for (let i = 0; i < 40 && !count(w2, 1111); i++) await wait(100);
const back = w2.got.find((m: Msg) => m.cmd === 1111)?.body;
check('back after a lost connection: the battle again, same side', back?.reconnect === 3 && back.teams.length === 2);
check('after a new start of the app: no longer watching', !isWatching(ids[3]) && !count(l2, 1111));
const frames = count(w2, 1112); for (let i = 0; i < 200 && count(w2, 1112) === frames; i++) await wait(100);
check(`the battle goes on (${count(w2, 1112) - frames} frames)`, count(w2, 1112) > frames);
for (let i = 0; i < 600 && !count(w2, 1444); i++) await wait(100);
check('and its result comes once', count(w2, 1444) === 1 && !count(l2, 1444));
// gone when it ends
const w3 = conn(ids[2]);
startBattle([A, B], 5); ready(); await wait(200); call(w3, 1130, { lookuserid: ids[1], ty: 1 }); w3.socket.destroyed = true;
call(A, 1113, { op: 1 }); await wait(1500);
const w4 = conn(ids[2]); resumeWatching(w4, true); await wait(1800);
check('ended meanwhile: the missed result', count(w4, 1444) === 1);
const w5 = conn(ids[2]); resumeWatching(w5, true); await wait(1800); check('  only once', count(w5, 1444) === 0);
// there before the opening hands are chosen
const w6 = conn(ids[2]);
startBattle([A, B], 5); call(w6, 1130, { lookuserid: ids[1], ty: 1 });
const hands = () => w6.got.filter((m: Msg) => m.cmd === 1111).at(-1)?.body.teams.map((t: any) => t.nowskills?.length ?? 0) ?? [];
const early = hands(); ready();
for (let i = 0; i < 600 && count(w6, 1111) < 2; i++) await wait(100);
check(`joined before the start (hands ${early}): the full hands once it begins (${hands()})`, count(w6, 1111) === 2 && hands().every((n: number) => n >= 5));
console.log(ok ? 'OK' : 'FAILED');
fs.rmSync(tmp, { recursive: true, force: true });
process.exit(ok ? 0 : 1);
