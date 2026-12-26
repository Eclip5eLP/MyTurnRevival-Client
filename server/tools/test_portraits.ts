// Portraits with heroes and skins: the Squire (110001) gives "Squire Portrait", its skin Falcon Knight (1100011) gives "Falcon Knight
// Portrait"; a summoned hero brings its portrait; every obtainable hero has one.
import { table } from '../src/cfg.ts';
import { portraitOf, missingPortraits } from '../src/portraits.ts';
import { grant } from '../src/awards.ts';
import { sessions } from '../src/game.ts';
import type { PlayerRecord } from '../src/players.ts';
const name = (it: number) => String(table('Cfg_Language_Json')[String(table('Cfg_Item_Json')[it]?.itemName_language)]?.en ?? '');
const p = { userId: 1, roles: [{ roleuid: '1_110001', rolecfgid: 110001, rolelv: 1, skin: 1100010, skins: [1100010, 1100011] }],
  equips: [], items: [], lineups: [] } as unknown as PlayerRecord;
const miss = missingPortraits(p).map(name);
console.log('Squire + Falcon Knight ->', miss.join(', '));
const heroCard = Object.values(table('Cfg_Item_Json')).find((r) => Number(r.itemType) === 3 && Number(r.para1) === 110002)!;
grant(p, [{ itemId: Number(heroCard.itemId), num: 1 }]);
const got = p.items.map((i) => name(i.itemid)).filter((x) => x.endsWith('Portrait'));
console.log('after summoning the Priest:', got.join(', '));
// a new skin's portrait reaches the running game at once: response1609's award, which goes into the bag without a popup
const sent: { id: number; body: any }[] = [];
sessions.add({ userId: 1, send: (id: number, body: unknown) => sent.push({ id, body }) } as never);
grant(p, [{ itemId: 120304, num: 1 }]); // the Priest's skin Falcon Reverend
const told = sent.filter((x) => x.id === 1609).map((x) => x.body.cheese.award.realAward.bagitem);
console.log('told the client:', told.map((b) => `${name(b.itemid)} x${b.itemnum}`).join(', '));
const pushed = told.length === 1 && name(told[0].itemid) === 'Falcon Reverend Portrait' && told[0].itemnum === 1;
const heroes = Object.values(table('Cfg_Hero_Json')).filter((h) => Number(h.active) && Number(h.selectable));
const without = heroes.filter((h) => !portraitOf(Number(h.hero_id) * 10)).map((h) => h.hero_id);
console.log(`playable heroes without a portrait: ${without.length}`, without.slice(0, 10));
const ok = miss.includes('Squire Portrait') && miss.includes('Falcon Knight Portrait') && got.some((x) => x.startsWith('Priest')) && without.length === 0 && pushed;
console.log(ok ? 'OK' : 'FAIL');
process.exit(ok ? 0 : 1);
