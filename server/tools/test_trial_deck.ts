// Skin trial deck and start (live report 2026-12-06: "stuck ... doesn't require card swapping. The deck contains only five
// cards: two attack cards and three skill cards, with no gear or items"). A player whose deck has no gear and no battle items
// tries a hero: the tried hero gets the trialLineup gear (109909), the deck the two default items, and the
// battle starts without the opening-hand exchange (the dummies have no cards; the client's exchange dialog waited for them).
//   npx tsx tools/test_trial_deck.ts
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'mt-trialdeck-'));
fs.cpSync(path.resolve('data'), tmp, { recursive: true, filter: (f) => !f.includes(`${path.sep}backups`) && !f.includes(`${path.sep}battles${path.sep}`) });
process.env.MT_DATA_DIR = tmp;
const { handlerForTest } = await import('../src/game.ts');
const { registerBattle, abandonBattle } = await import('../src/battle.ts');
const { loadPlayer, savePlayer } = await import('../src/players.ts');
const { log } = await import('../src/log.ts');
registerBattle();
const lines: string[] = [];
const orig = log.game;
log.game = (m: string) => { lines.push(m); };

const uid = 1000015;
const p = loadPlayer(uid)!;
for (const l of p.lineups) { l.itemsid = []; for (const m of l.members) m.equipId = 0; }
savePlayer(p);
const sent: { cmd: number; body: any }[] = [];
const sess = { userId: uid, id: uid, send: (cmd: number, body: any) => sent.push({ cmd, body }) } as any;
const hdr = (cmd: number) => ({ cmdid: cmd, uid: '1', errcode: 0 }) as any;
const tried = 110024;
const owned = p.roles.some((r) => r.rolecfgid === tried);
handlerForTest(1501)!(sess, { ty: 9, cfgid: tried, skinId: 0 }, hdr(1501));
handlerForTest(1605)!(sess, { ty: 33 }, hdr(1605));
await new Promise((r) => setTimeout(r, 13000));
log.game = orig;

const checks: [string, boolean][] = [];
const lib = lines.map((l) => /CardLib\(teamid:1000015,num:(\d+),ty:0,cards:\[(.*?)\]\)/.exec(l)).find(Boolean);
const ids = lib ? [...lib[2].matchAll(/cardid:(\d+)/g)].map((m) => Number(m[1])) : [];
checks.push([`deck has 8 cards (${ids.join(' ')})`, ids.length === 8]);
checks.push([`deck has the trial gear 109909`, ids.includes(109909)]);
checks.push([`deck has two battle items`, ids.filter((id) => id >= 109940 && id < 109999 && id !== 109909).length === 2]);
checks.push([`no exchange offered`, !lines.some((l) => l.includes('mulligan offered'))]);
checks.push([`the fight started (a turn for the player)`, lines.some((l) => /Turn\(teamid:1000015/.test(l))]);
abandonBattle(uid);

for (const [x, ok] of checks) console.log(ok ? 'ok  ' : 'FAIL', x);
fs.rmSync(tmp, { recursive: true, force: true });
process.exit(checks.every((c) => c[1]) ? 0 : 1);
