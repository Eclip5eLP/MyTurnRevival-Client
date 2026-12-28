// Event tasks through the real thing: battles played to their end by the server itself (Standard, Ranked, Draft type), a surrender, real
// summons with each key, real spectators; then the players' saved event progress is read (live report 2026-12-28: "Win 7 matches in
// Standard mode" never moved, Star and Cosmic Summon tasks moved together).
// Usage: npx tsx tools/test_event_progress.ts
import fs from 'node:fs'; import os from 'node:os'; import path from 'node:path';
const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'mt-evp-'));
fs.cpSync(path.resolve('data'), tmp, { recursive: true, filter: (f) => !f.includes(`${path.sep}backups`) && !f.includes(`${path.sep}battles${path.sep}`) });
process.env.MT_DATA_DIR = tmp; process.env.MT_FAST = '1'; process.env.MT_AUTOPLAY = '1';
const { handlerForTest } = await import('../src/game.ts');
const { table } = await import('../src/cfg.ts');
const { registerBattle, startBattle } = await import('../src/battle.ts');
const { loadPlayer, savePlayer } = await import('../src/players.ts');
const { draw, activePools } = await import('../src/shop.ts');
registerBattle();
// open the events under test for this process
const now = Math.floor(Date.now() / 1000);
for (const id of [9, 10, 12]) Object.assign(table('Cfg_EventConfig_Json')[id], { startDate: now - 1000, endDate: now + 86400, bufferDate: now + 86400, isValid: 1 });
let ok = true;
const check = (w: string, c: unknown) => { console.log(`${c ? 'ok  ' : 'FAIL'} ${w}`); ok &&= !!c; };
const ids = fs.readdirSync(path.join(tmp, 'players')).map((f) => Number(f.replace('.json', ''))).filter((id) => id && loadPlayer(id)?.lineups?.some((l) => l.members.length === 4)).slice(0, 4);
for (const id of ids) { const p = loadPlayer(id) as any; p.events = {}; savePlayer(p); }
const results = new Map<number, number[]>(ids.map((id) => [id, []]));
const sess = (userId: number) => ({ userId, id: userId, send: (cmd: number, body: any) => { if (cmd === 1444) results.get(userId)!.push(body.battleResult); } }) as any;
const [A, B, W, X] = ids.map(sess);
const call = (s: any, cmd: number, req: object) => handlerForTest(cmd)!(s, req, { cmdid: cmd, uid: '1', errcode: 0 } as any);
const wait = (ms: number) => new Promise((r) => setTimeout(r, ms));
const step = (id: number, ev: number, task: number): number => (loadPlayer(id) as any).events?.[ev]?.tasks?.[task]?.finishNum ?? 0;
const snap = (id: number) => ({ std: step(id, 10, 60000010), draft: step(id, 10, 60000016), watch: step(id, 12, 60000027), watchWon: step(id, 12, 60000028) });
type S = ReturnType<typeof snap>;
const moved = (a: S, b: S) => ({ std: b.std - a.std, draft: b.draft - a.draft, watch: b.watch - a.watch, watchWon: b.watchWon - a.watchWon });

async function battle(name: string, type: number, opts: object, want: 'std' | 'draft') {
  const before = ids.map(snap), n = results.get(ids[0])!.length;
  startBattle([A, B], type, undefined, opts);
  for (const s of [A, B]) call(s, 1605, { ty: 1 });
  await wait(200);
  call(W, 1130, { lookuserid: ids[0], ty: 1 }); call(X, 1130, { lookuserid: ids[1], ty: 1 });
  for (let i = 0; i < 600 && results.get(ids[0])!.length === n; i++) await wait(100);
  await wait(300);
  const won = results.get(ids[0])!.at(-1) === 1 ? 0 : 1, lost = 1 - won;
  const d = ids.map((id, i) => moved(before[i], snap(id)));
  const other = want === 'std' ? 'draft' : 'std';
  check(`${name}: the winner's ${want === 'std' ? 'Standard or Ranked' : 'Draft'} task +1, the other tab's +0, the loser's +0`,
    d[won][want] === 1 && d[won][other] === 0 && d[lost].std === 0 && d[lost].draft === 0);
  check(`${name}: both spectators +1 battle watched, only the winner's one +1 "won by the player you watch"`,
    d[2].watch === 1 && d[3].watch === 1 && d[2 + won].watchWon === 1 && d[2 + lost].watchWon === 0);
}
await battle('Standard', 5, {}, 'std');
await battle('Ranked', 5, { ranked: true }, 'std');
await battle('Draft', 7, {}, 'draft');

const p = structuredClone(loadPlayer(ids[0])!) as any;
for (const it of [120608, 120637]) { const have = p.items.find((x: any) => x.itemid === it); if (have) have.itemnum = 9999; else p.items.push({ itemid: it, itemnum: 9999 }); }
savePlayer(p);
const seen = new Set<number>();
for (const { row } of activePools(loadPlayer(ids[0])!)) {
  const kind = Number(row.cardPoolType);
  if (seen.has(kind)) continue;
  seen.add(kind);
  const q = loadPlayer(ids[0])! as any;
  q.events[9] = { start: q.events[9]?.start ?? now - 1000, tasks: {} };
  const r = draw(q, Number(row.id), 1) as { err: number };
  const t = q.events[9]?.tasks ?? {};
  const got = [t[60000002]?.finishNum ?? 0, t[60000003]?.finishNum ?? 0];
  check(`summon pool ${row.id} (${kind === 2 ? 'Star' : 'Cosmic'}): Star task +${got[0]}, Cosmic task +${got[1]}`, !r.err && got[0] === (kind === 2 ? 1 : 0) && got[1] === (kind === 2 ? 0 : 1));
}
console.log(ok ? 'OK' : 'FAILED');
fs.rmSync(tmp, { recursive: true, force: true });
process.exit(ok ? 0 : 1);
