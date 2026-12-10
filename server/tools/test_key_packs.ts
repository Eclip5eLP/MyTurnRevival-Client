// Key-pack chains (Cfg_Discount 411-415 Star Keys, 421-425 Cosmic Keys) start over on the 1st of every month (UTC), and their
// timer counts down to it. The summon bonus is 75 Fantasy Plumes per key (single 75, ten-summon 750) in every pool, while
// duplicate Silver / Gold gear still turn into 100 / 1000 (awards 68 / 69). 2026-12-10.
// Usage: npx tsx tools/test_key_packs.ts
import { table } from '../src/cfg.ts';
import { resolveAward } from '../src/awards.ts';
import { discountOffered, discountsBought, shopMsg } from '../src/shop.ts';
import type { PlayerRecord } from '../src/players.ts';

let ok = true;
const check = (what: string, cond: boolean) => { console.log(`${cond ? 'ok  ' : 'FAIL'} ${what}`); ok &&= cond; };
const PLUME = 120607;
const plumes = (award: number) => resolveAward(award).filter((g) => g.itemId === PLUME).reduce((a, g) => a + g.num, 0);

{
  const p = {} as PlayerRecord & { keyPacksMonth?: string };
  check('a new player is offered the first step of both chains', discountOffered(p, 411) && discountOffered(p, 421));
  const b = discountsBought(p);
  for (const id of [411, 412, 413, 414, 415, 421, 422]) b[id] = 1;
  b[1] = 1; // the daily Mystery Gift's count is not touched
  check('this month: Star chain done, Cosmic chain at step 3', !discountOffered(p, 411) && !discountOffered(p, 415) && discountOffered(p, 423));
  p.keyPacksMonth = '2000-01'; // a month later
  check('next month: both chains start over at step 1', discountOffered(p, 411) && discountOffered(p, 421) && !discountOffered(p, 423));
  check('the Mystery Gift count is kept', discountsBought(p)[1] === 1);
  const now = new Date();
  const first = Math.floor(Date.UTC(now.getUTCFullYear(), now.getUTCMonth() + 1, 1) / 1000);
  const offers = (shopMsg(p) as { discountShop?: { shopId: number; endTime: number }[] });
  const all = JSON.stringify(offers);
  check(`key-pack timer ends on the 1st of next month (${new Date(first * 1000).toISOString()})`, all.includes(`"shopId":411`) &&
    new RegExp(`"shopId":411,"buyCount":0,"endTime":${first}`).test(all));
}
{
  const pools = Object.values(table('Cfg_DrawShop_Json'));
  const single = new Set(pools.map((r) => plumes(Number(r.singDrawGiftAward))));
  const ten = new Set(pools.map((r) => plumes(Number(r.drawsGiftAward))));
  check(`summon bonus in all ${pools.length} pools: single ${[...single]}, ten ${[...ten]}`, single.size === 1 && single.has(75) && ten.size === 1 && ten.has(750));
  check(`duplicate gear still converts to ${plumes(67)} / ${plumes(68)} / ${plumes(69)}`, plumes(67) === 25 && plumes(68) === 100 && plumes(69) === 1000);
}
console.log(ok ? 'OK' : 'FAIL');
