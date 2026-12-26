// The Christmas summon (src/shop.ts FESTIVE_POOLS): offered from 15 Dec to 6 Jan next to the weekly banner, gives only the cards of
// its text (their rates are printed), and mails the skins at 30 / 60 / 90 draws, once a season. Nothing is saved.   npx tsx tools/test_festive_pool.ts
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
process.env.MT_DATA_DIR = fs.mkdtempSync(path.join(os.tmpdir(), 'mt-festive-'));
const { activePools, draw, shopMsg, FESTIVE_POOLS } = await import('../src/shop.ts');
const { table } = await import('../src/cfg.ts');
const { isReleased } = await import('../src/awards.ts');
let ok = true;
const check = (what: string, got: unknown, want: unknown) => { const g = JSON.stringify(got), w = JSON.stringify(want); if (g !== w) ok = false; console.log(g === w ? 'ok  ' : 'FAIL', what, g, g === w ? '' : `(want ${w})`); };
const real = Date.now;
const at = (iso: string) => { const t = Date.parse(iso); Date.now = () => t; };
const pools = () => activePools().map((x) => Number(x.row.id));
const F = FESTIVE_POOLS[0];

const seen: [string, boolean][] = [];
for (const d of ['2026-12-14T23:59:59Z', '2026-12-15T00:00:00Z', '2026-12-31T23:59:59Z', '2027-01-05T23:59:59Z', '2027-01-06T00:00:00Z', '2027-07-01T00:00:00Z', '2027-12-24T00:00:00Z']) { at(d); seen.push([d.slice(0, 10), pools().includes(F.shopId)]); }
check('offered', seen.map((x) => x[1]), [false, true, true, true, false, false, true]);
at('2027-02-01T00:00:00Z');
const rotation = new Set<number>();
for (let i = 0; i < 60; i++) { at(new Date(Date.UTC(2027, 1, 1) + i * 7 * 86400e3).toISOString()); if (new Date(Date.now()).getUTCMonth() > 0 && new Date(Date.now()).getUTCMonth() < 11) for (const id of pools()) rotation.add(id); }
check('never in the weekly rotation', rotation.has(F.shopId), false);
at('2026-12-24T12:00:00Z');
check('first in the list, next to the weekly banner', [pools()[0], activePools().filter((x) => x.row.cardPoolType === 4).length], [F.shopId, 2]);
check('ends with the season', activePools()[0].endTime, Date.UTC(2027, 0, 6) / 1000);

const player = () => ({ userId: 1, nickname: 'x', items: [{ itemid: 120608, itemnum: 1e7 }], roles: [], equips: [], lineups: [] }) as any;
const p = player();
const mails = () => (p.mails ?? []).filter((m: any) => m.title.startsWith(F.name)).map((m: any) => m.attachment[0].itemId).reverse();
const steps: number[] = [];
for (let i = 0; i < 12; i++) { const r = draw(p, F.shopId, 2); if (r.err) throw new Error(`draw: ${r.err}`); steps.push(mails().length); }
check('gifts after each ten-draw', steps, [0, 0, 1, 1, 1, 2, 2, 2, 3, 3, 3, 3]);
check('the three skins', mails(), F.gifts.map((g) => g.itemId));
check('each is a released skin item of a skin that exists', F.gifts.map((g) => { const it = table('Cfg_Item_Json')[g.itemId]; return [it.itemType, isReleased(g.itemId), table('Cfg_HeroSkin_Json')[Number(it.para1)]?.itemId === g.itemId]; }), F.gifts.map(() => [8, true, true]));
const single = player();
for (let i = 0; i < 31; i++) draw(single, F.shopId, 1);
check('single draws count too', single.mails.filter((m: any) => m.title.startsWith(F.name)).length, 1);
at('2027-12-20T00:00:00Z');
p.mails = [];
for (let i = 0; i < 3; i++) draw(p, F.shopId, 2);
check('counted anew next year', mails(), [F.gifts[0].itemId]);
check('draw count in the shop message', shopMsg(p).drawCards.find((x) => x.shopId === F.shopId)?.buyCount, 150);

// rates against the text the player reads
at('2026-12-24T12:00:00Z');
const text = String(table('Cfg_Language_Json').cardPoolProDesc_XMAS.en);
const told = new Map([...text.matchAll(/^ ·(.+?) \((?:Gold|Silver|Bronze)\): ([\d.]+)%/gm)].map((m) => [m[1], Number(m[2])]));
const N = 2500, got = new Map<string, number>();
let q = player();
for (let i = 0; i < N; i++) {
  const r = draw(q, F.shopId, 2) as any;
  for (const a of r.awards) { const id = a.award.originAward?.bagitem?.itemid ?? 0; got.set(String(id), (got.get(String(id)) ?? 0) + 1); }
  if (i % 50 === 0) { const pity = q.shop.pity; q = player(); q.shop = { general: {}, poolDraws: {}, pity, records: [] }; }
}
const named = new Map<string, number>();
for (const [id, k] of got) { const it = table('Cfg_Item_Json')[Number(id)]; const nm = String(table('Cfg_Language_Json')[String(it?.itemName_language)]?.en ?? id); named.set(nm, (named.get(nm) ?? 0) + k * 100 / (N * 10)); }
check('cards the text does not name', [...named.keys()].filter((k) => !told.has(k)), []);
check('named cards that never came', [...told.keys()].filter((k) => !named.has(k)), []);
console.log('     told / drawn %:', ['Dawnsaber', 'Chilling Claw', 'Frostmage', 'Winter Guard', 'Thunder Fist', 'Stormbringer', 'Master Legacy', 'Squire', 'Barbwire'].map((k) => `${k} ${told.get(k)}/${named.get(k)?.toFixed(2)}`).join(', '));
Date.now = real;
fs.rmSync(process.env.MT_DATA_DIR!, { recursive: true, force: true });
console.log(ok ? 'OK' : 'FAIL');
process.exit(ok ? 0 : 1);
