// The first monthly key-pack reset (2026-12-10) cleared every chain at once; undone: in December 2026 each player's chain steps
// go back once to what they were before (the 2026-12-09 backup + December chain purchases from the crystal log), kept in
// data/keypacks-2026-12.json. Only meaningful while it is December 2026.
// Usage: npx tsx tools/test_key_packs_dec.ts
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';

const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'kp-'));
fs.mkdirSync(path.join(dir, 'events'));
fs.mkdirSync(path.join(dir, 'backups', '2026-12-09', 'players'), { recursive: true });
const ev = (u: number, id: number) => JSON.stringify({ t: 0, type: 'crystals', u, delta: -30, reason: `gift pack ${id}` });
// player 5: step 1 bought in November (backup), steps 2-3 in December after the backup (log only)
fs.writeFileSync(path.join(dir, 'backups', '2026-12-09', 'players', '5.json'), JSON.stringify({ userId: 5, discountsBought: { 1: 1, 411: 1 } }));
// player 8: whole Cosmic chain to step 4 in November, nothing since
fs.writeFileSync(path.join(dir, 'backups', '2026-12-09', 'players', '8.json'), JSON.stringify({ userId: 8, discountsBought: { 421: 1, 422: 1, 423: 1, 424: 1 } }));
fs.writeFileSync(path.join(dir, 'events', '2026-12-10.jsonl'), [ev(5, 412), ev(5, 413), ev(8, 1), ev(7, 421)].join('\n') + '\n');
process.env.MT_DATA_DIR = dir;
const { discountOffered, discountsBought } = await import('../src/shop.ts');

let ok = true;
const check = (what: string, cond: boolean) => { console.log(`${cond ? 'ok  ' : 'FAIL'} ${what}`); ok &&= cond; };
if (new Date().toISOString().slice(0, 7) !== '2026-12') {
  console.log('not December 2026: the repair is a no-op, nothing to check');
} else {
  // the reset had cleared them (stamp set, steps gone; player 5 even had the first try's flag)
  const p5 = { userId: 5, discountsBought: { 1: 1 }, keyPacksMonth: '2026-12', keyPacksDec: 1 } as never;
  check('Nov step 1 + Dec steps 2-3: offered Star step 4, Cosmic step 1', discountOffered(p5, 414) && discountOffered(p5, 421) && !discountOffered(p5, 411));
  check('Mystery Gift count kept', discountsBought(p5)[1] === 1);
  const p8 = { userId: 8, discountsBought: {}, keyPacksMonth: '2026-12' } as never;
  check('November-only buyer keeps the chain position (Cosmic step 5)', discountOffered(p8, 425) && discountOffered(p8, 411));
  const p7 = { userId: 7 } as never; // a new player since the backup
  check('player newer than the backup: Cosmic step 1 from the log', discountOffered(p7, 422));
  discountsBought(p5)[414] = 1;
  check('runs once (a later purchase is kept)', discountOffered(p5, 415));
  check('state kept in data/keypacks-2026-12.json', fs.existsSync(path.join(dir, 'keypacks-2026-12.json')));
}
console.log(ok ? 'OK' : 'FAIL');
