// Draft (Peak) pools leave out unreleased cards (Cfg_Item.beginDate in the future): Kylin 110051 (card 120251), Bard, Shinobi,
// Onimusha, their gear and three battle items kept peakRandom > 0 and showed up in "Today's card pool". 2000 random pools.
import { table } from '../src/cfg.ts';
import { isReleased } from '../src/awards.ts';
import { makePool } from '../src/peak.ts';
const n = (v: unknown) => Number(v) || 0;
const items = Object.values(table('Cfg_Item_Json'));
// card item -> the hero / equip / battle item id the pool uses
const unreleased = new Set<number>();
for (const i of items) if (!isReleased(n(i.itemId))) unreleased.add([3, 5].includes(n(i.itemType)) ? n(i.para1) : n(i.itemId));
let bad = 0, seen = new Set<number>(), sizes = new Set<number>();
for (let k = 0; k < 2000; k++) {
  const p = makePool(Math.random);
  sizes.add(p.length);
  for (const c of p) { seen.add(c); if (unreleased.has(c)) bad++; }
}
console.log(`Kylin 110051 unreleased: ${unreleased.has(110051)}; pool sizes ${[...sizes]}; ${seen.size} different cards seen, ${bad} unreleased picks`);
const ok = bad === 0 && unreleased.has(110051) && sizes.size === 1 && sizes.has(26);
console.log(ok ? 'OK' : 'FAIL');
process.exit(ok ? 0 : 1);
