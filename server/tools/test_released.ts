// Random drops skip unreleased items (Cfg_Item.beginDate in the future, e.g. Shinobi 120266): roll every drop group 300 times.
import { table } from '../src/cfg.ts';
import { resolveAward, isReleased } from '../src/awards.ts';
const n = (v: unknown) => Number(v) || 0;
const unreleased = Object.values(table('Cfg_Item_Json')).filter((r) => !isReleased(n(r.itemId))).map((r) => n(r.itemId));
const awards = Object.values(table('Cfg_Award_Json')).filter((r) => n(r.dropId1) || n(r.dropId2) || n(r.dropId3)).map((r) => n(r.id ?? r.awardId));
let bad = 0, rolls = 0;
for (const a of awards) for (let i = 0; i < 300; i++) for (const g of resolveAward(a)) { rolls++; if (unreleased.includes(g.itemId)) bad++; }
console.log(`${unreleased.length} unreleased items (Shinobi 120266: ${unreleased.includes(120266)}); ${awards.length} drop awards, ${rolls} items rolled, ${bad} unreleased`);
console.log(bad === 0 && unreleased.includes(120266) ? 'OK' : 'FAIL');
process.exit(bad === 0 ? 0 : 1);
