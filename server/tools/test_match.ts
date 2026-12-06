// Matchmaking (live report 2026-12-05: phone 331 stars + PC 0 stars queued Standard together, no match; the 5 % / 50-star window
// only widened after 30 s while the AI takes over after 8 s). Two waiting humans in the same queue now always meet;
// ranked stays apart from casual.
//   npx tsx tools/test_match.ts
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'mt-match-'));
fs.cpSync(path.resolve('data'), tmp, { recursive: true, filter: (f) => !f.includes(`${path.sep}backups`) && !f.includes(`${path.sep}battles${path.sep}`) });
process.env.MT_DATA_DIR = tmp;
process.env.MT_AI_MATCH_SECS = '60';
const { handlerForTest, sessions } = await import('../src/game.ts');
const { loadPlayer, savePlayer } = await import('../src/players.ts');
const { registerBattle, activeBattle } = await import('../src/battle.ts');
const { arenaOf } = await import('../src/arena.ts');
registerBattle();

const set = (uid: number, stars: number, ranked = false) => {
  const p = loadPlayer(uid)!;
  arenaOf(p).stars = stars;
  (p as any).rankedMode = ranked;
  savePlayer(p);
};
const mk = (uid: number) => ({ userId: uid, id: uid, socket: { destroyed: false, destroy() {} }, send() {} }) as any;
const queue = (s: any, type = 5) => handlerForTest(1443)!(s, { itype: 1, battleType: type }, { cmdid: 1443, uid: '1', errcode: 0 } as any);
const cancel = (s: any) => handlerForTest(1443)!(s, { itype: 2, battleType: 5 }, { cmdid: 1443, uid: '1', errcode: 0 } as any);
const wait = (ms: number) => new Promise((r) => setTimeout(r, ms));
const checks: [string, boolean][] = [];

// 1. 331 vs 0 stars, both casual: matched
const A = 1000006, B = 1000007, C = 1000008;
set(A, 331); set(B, 0);
const a = mk(A), b = mk(B);
sessions.add(a); sessions.add(b);
queue(a); queue(b);
await wait(1500);
const bA = activeBattle(A), bB = activeBattle(B);
checks.push([`casual 331 vs 0 stars matched`, bA && bB]);

// 2. ranked does not meet casual
set(C, 10, true);
const c = mk(C), d = mk(1000009);
set(1000009, 10);
sessions.add(c); sessions.add(d);
queue(c); queue(d);
await wait(1500);
checks.push([`ranked vs casual not matched`, !activeBattle(C) && !activeBattle(1000009)]);
cancel(c); cancel(d);

// 3. ranked 10 vs 310 stars: matched (ranked)
set(1000010, 310, true);
const e = mk(1000010);
sessions.add(e);
queue(c); queue(e);
await wait(1500);
checks.push([`ranked 10 vs 310 stars matched`, activeBattle(C) && activeBattle(1000010)]);

for (const [x, ok] of checks) console.log(ok ? 'ok  ' : 'FAIL', x);
fs.rmSync(tmp, { recursive: true, force: true });
process.exit(checks.every((c) => c[1]) ? 0 : 1);
