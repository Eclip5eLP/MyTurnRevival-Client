// A skin given before its hero (Season Pass skin, hero not owned yet) is attached when the hero comes and at login
// (player report 2026-12-09: Lunar Eclipse Queen 125112 / skin 1100372 of hero 110037 couldn't be equipped).
// Usage: npx tsx tools/test_bag_skins.ts
import { grant, attachBagSkins } from '../src/awards.ts';
import { table } from '../src/cfg.ts';
import type { PlayerRecord } from '../src/players.ts';
const heroItem = Number(Object.values(table('Cfg_Item_Json')).find((i) => Number(i.itemType) === 3 && Number(i.para1) === 110037)?.itemId);
const fresh = () => ({ userId: 1, items: [], roles: [], equips: [] }) as unknown as PlayerRecord;
const skins = (p: PlayerRecord) => p.roles.find((r) => r.rolecfgid === 110037)?.skins ?? [];
const checks: [string, boolean][] = [];
// skin first, then the hero
let p = fresh();
grant(p, [{ itemId: 125112, num: 1 }]);
const before = skins(p).length;
const msgs = grant(p, [{ itemId: heroItem, num: 1 }]);
const sentRole = (msgs[0] as { realAward?: { role?: { skins: number[] } } }).realAward?.role?.skins ?? [];
checks.push([`skin then hero: no role before (${before}), skins after ${JSON.stringify(skins(p))}, sent ${JSON.stringify(sentRole)}`,
  skins(p).includes(1100372) && sentRole.includes(1100372)]);
// an account in the broken state is repaired at login
p = fresh();
p.items.push({ itemid: 125112, itemnum: 1 } as never);
p.roles.push({ roleuid: '1_110037', rolecfgid: 110037, rolelv: 1, skin: 1100370, skins: [1100370] });
const n1 = attachBagSkins(p), n2 = attachBagSkins(p);
checks.push([`login repair: added ${n1}, again ${n2}, skins ${JSON.stringify(skins(p))}`, n1 === 1 && n2 === 0 && skins(p).includes(1100372)]);
for (const [x, ok] of checks) console.log(ok ? 'ok  ' : 'FAIL', x);
process.exit(checks.every((c) => c[1]) ? 0 : 1);
