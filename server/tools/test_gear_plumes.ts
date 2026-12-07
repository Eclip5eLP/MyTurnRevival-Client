// Duplicate gear turns into Fantasy Plumes (25 / 100 / 1000 by rarity); trades keep the copies; spare copies are paid once.
// Sign-in: week 1 and 2 once, then the Daily Check-in (section 3, day 1 = 20 Crystals) over and over.
import { getOrCreatePlayer } from '../src/players.ts';
import { grant, convertSpareGear } from '../src/awards.ts';
import { claim, signDataMsg } from '../src/signin.ts';
import { table } from '../src/cfg.ts';
const PLUME = 120607, CRYSTAL = 120601;
let ok = true;
const check = (name: string, cond: boolean) => { console.log(`${cond ? 'ok  ' : 'FAIL'} ${name}`); ok &&= cond; };
const p: any = getOrCreatePlayer(970001 + Math.floor(Math.random() * 9000), { uuid: 't', deviceUuid: 't', nickname: 'gear' });
const have = (id: number) => p.items.find((i: any) => i.itemid === id)?.itemnum ?? 0;
const gear = (rare: number) => Object.values(table('Cfg_Item_Json')).map((i: any) => i)
  .find((i) => Number(i.itemType) === 5 && Number(table('Cfg_Equip_Json')[i.para1]?.rare) === rare && !have(i.itemId))!.itemId as number;
for (const [rare, pay] of [[1, 25], [2, 100], [3, 1000]]) {
  const g = gear(rare), before = have(PLUME);
  const first: any = grant(p, [{ itemId: g, num: 1 }]);
  check(`rarity ${rare}: a new gear is kept`, have(g) === 1 && have(PLUME) === before && !first[0].convertMsg);
  const dup: any = grant(p, [{ itemId: g, num: 2 }]);
  check(`rarity ${rare}: 2 duplicates give ${2 * pay} Plumes`, have(g) === 1 && have(PLUME) === before + 2 * pay && dup.length === 1
    && dup[0].convertMsg.toRealAward.bagitem.itemnum === have(PLUME) && dup[0].convertMsg.toOriginAward.bagitem.itemid === PLUME);
  grant(p, [{ itemId: g, num: 1 }], 0, true);
  check(`rarity ${rare}: a traded copy stays`, have(g) === 2 && have(PLUME) === before + 2 * pay);
}
const hero = Object.values(table('Cfg_Item_Json')).find((i: any) => Number(i.itemType) === 3)!.itemId as number, h = have(hero);
grant(p, [{ itemId: hero, num: 2 }]);
check('hero copies stay', have(hero) === h + 2);
const total = p.items.reduce((a: number, i: any) => a + (Number(table('Cfg_Item_Json')[i.itemid]?.itemType) === 5 ? i.itemnum - 1 : 0), 0);
check(`spare copies (${total}) paid`, convertSpareGear(p) === 1125 && total === 3);
check('only once', convertSpareGear(p) === 0);

const yesterday = new Date(Date.now() - 86400_000).toISOString().slice(0, 10);
p.signIn = { section: 2, day: 7, last: yesterday };
const seen: string[] = [];
const c0 = have(CRYSTAL);
for (let d = 0; d < 15; d++) {
  claim(p, 0, 0);
  const m: any = signDataMsg(p);
  seen.push(`${m.section}:${m.signId}`);
  p.signIn.last = yesterday;
}
check(`after week 2 section 3 repeats: ${seen.join(' ')}`, seen.join() === [...Array(15)].map((_, i) => `3:${15 + (i % 7)}`).join());
check('day 1 gives 20 Crystals each round', have(CRYSTAL) === c0 + 60);
p.signIn = { section: 1, day: 7, last: yesterday };
check('week 1 goes on to week 2', (signDataMsg(p) as any).signId === 8);
process.exit(ok ? 0 : 1);
