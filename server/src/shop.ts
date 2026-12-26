// M4 shop: Summon (card pools), the lobby SHOP page (gold exchange, card / collection / rainbow shops) and the draw history.
// No real money anywhere (docs/ARCHITECTURE.md): Cfg_Recharge products are never sold for money. Crystals (120601) are the premium currency and are only earned by playing (see economy.ts).
//
// Requests (ShopController): 1711 Shop (pools), 1713 {shopId, type 1 single / 2 ten} draw, 1716 draw records, 1740 {index} gold
// for crystals (Cfg_GlobalConfig buyGoldNums / goldPrices), 1741 general shops, 1742 {shopId, itemId} buy a general shop slot.
import fs from 'node:fs';
import path from 'node:path';
import { config } from './config.ts';
import { on } from './game.ts';
import { event, purchase } from './admin.ts';
import { glowsparActive } from './glowspar.ts';
import { log } from './log.ts';
import { table, globalStr } from './cfg.ts';
import { loadPlayer, savePlayer, addItem, type PlayerRecord } from './players.ts';
import { resolveAward, grant, selectOption, isReleased } from './awards.ts';
import { sendMail } from './mail.ts';
import { taskProgress } from './tasks.ts';
import { careerEvent } from './career.ts';
import { festiveWindow } from './schedule.ts';
import { n, nowSec, nextMidnight, nextMonday } from './util.ts';

export const ITEM_CRYSTAL = 120601;
const ints = (key: string) => String(globalStr(key) ?? '').split(';').map(Number).filter((x) => !Number.isNaN(x));
const DAY = 86400;

interface Slot {
  shopId: number;
  index: number;
  special: boolean;
  itemId: number;
  num: number;
  priceItem: number;
  price: number;
  buyTimes: number;
  limit: number;
}
interface DrawRecord {
  itemid: number;
  itemnum: number;
  isUp: boolean;
  drawTime: number;
  isNew: boolean;
  poolType: number;
}
export interface ShopRecord {
  /** General shops by Cfg_Shop.shopType, rolled until `until` (unix s). */
  general: Record<string, { until: number; slots: Slot[] }>;
  /** Per Cfg_DrawShop id: draws done (buyLimit). */
  poolDraws: Record<string, number>;
  /** Per cardPoolType: draws since the last gold (pity, Cfg_CardPoolType.ensureGoldDrawNum). */
  pity: Record<string, number>;
  /** Per cardPoolType: the last gold hero of a featured summon was not the featured one, so the next gold hero is. */
  upNext?: Record<string, boolean>;
  /** Per festive pool: the draws of this year's season (`start`: its first second) and the gifts already sent for them. */
  festive?: Record<string, { start: number; draws: number; gifts: number }>;
  records: DrawRecord[];
}

export function shopOf(p: PlayerRecord): ShopRecord {
  const r = p as PlayerRecord & { shop?: ShopRecord };
  r.shop ??= { general: {}, poolDraws: {}, pity: {}, records: [] };
  return r.shop;
}

// ------------------------------------------------------------------------------------------------ card pools (Summon)
/**
 * Pools on offer. The configs carry the original 2021 dates, so the revival runs its own schedule:
 * - the basic pool (Star Keys, no date) is always open; the newbie pool (id 1) is off as in 2.1 (see below);
 * - one standard pool (cardPoolType 3) is always open: the 18 dated standard pools of the original all have the same contents;
 * - the featured hero banners (type 4) and gear banners (type 5) take turns, one of each at a time, a week each, forever
 *   (banners with the same featured items as an earlier one are left out). Counted from ROTATION_EPOCH;
 * - a festive banner (FESTIVE_POOLS) is there as one more, during its season, once a year.
 * Pity (draws since the last gold) is kept per pool type, so it carries over from one featured banner to the next.
 */
const STANDARD_POOL = 27;
/** `gifts`: after that many summons in the season the item comes by mail, each once a season. The rate text names them (tools/content_xmas.py).
 *  By CrauxZahard: Christmas "Winter Carol" with the skins Snowbunny, Reindeer Carol, Dread Evergreen. */
export const FESTIVE_POOLS = [
  { shopId: 61, from: [12, 15], to: [1, 6], name: 'Winter Carol', gifts: [{ at: 30, itemId: 125201 }, { at: 60, itemId: 125202 }, { at: 90, itemId: 125203 }] },
];
const ROTATING_TYPES = new Set([4, 5]);
const ROTATION_SECS = 7 * DAY;
const ROTATION_EPOCH = Date.UTC(2026, 0, 5) / 1000; // a Monday
let drawIdSet: Set<number> | undefined;
const drawIds = () => (drawIdSet ??= new Set(Object.values(table('Cfg_Draw_Json')).map((x) => n(x.drawId))));
export function activePools(p?: PlayerRecord): { row: Record<string, unknown>; endTime: number }[] {
  const rows = Object.values(table('Cfg_DrawShop_Json'));
  const out: { row: Record<string, unknown>; endTime: number }[] = [];
  const draws = p ? shopOf(p).poolDraws : {};
  for (const r of rows) {
    if (n(r.beginDate) === 0 && n(r.duration) === 0) out.push({ row: r, endTime: 0 });
    // The newbie pool (id 1) was switched off in 2.1 (beginDate 2032, no artwork fields: the client shows a blank page), so it
    // is only offered if a config patch gives it a date and its images.
    else if (n(r.id) === 1 && n(r.beginDate) <= nowSec() && (draws['1'] ?? 0) < n(r.buyLimit)) out.push({ row: r, endTime: 0 });
  }
  const std = table('Cfg_DrawShop_Json')[STANDARD_POOL];
  if (std) out.push({ row: std, endTime: 0 });
  for (const f of FESTIVE_POOLS) {
    const row = table('Cfg_DrawShop_Json')[f.shopId];
    const [start, end] = festiveWindow(f, nowSec());
    if (row && start <= nowSec()) out.push({ row, endTime: end });
  }
  const byType = new Map<number, Record<string, unknown>[]>();
  const seen = new Set<string>();
  for (const r of [...rows].sort((a, b) => n(a.id) - n(b.id))) {
    const t = n(r.cardPoolType);
    const key = `${t}:${JSON.stringify(r.upItems)}`;
    if (!ROTATING_TYPES.has(t) || n(r.duration) <= 0 || seen.has(key) || FESTIVE_POOLS.some((f) => f.shopId === n(r.id))) continue;
    // A banner whose draw tables are missing (every featured-gear pool, type 5: Cfg_Draw has no 1150-1154 / 2150-2154 /
    // 3150-3154 in any build) would take the price and pull nothing: not offered.
    if (!drawIds().has(n(r.singDraw))) continue;
    seen.add(key);
    byType.set(t, [...(byType.get(t) ?? []), r]);
  }
  const now = nowSec();
  const week = Math.floor((now - ROTATION_EPOCH) / ROTATION_SECS);
  const ends = ROTATION_EPOCH + (week + 1) * ROTATION_SECS;
  for (const list of byType.values()) out.push({ row: list[week % list.length], endTime: ends });
  return out.sort((a, b) => n(b.row.showPriority) - n(a.row.showPriority));
}

/** Protocol.Shop (Player.newShop, response1711). */
export function shopMsg(p: PlayerRecord) {
  const s = shopOf(p);
  return {
    discounts: discountMsgs(p),
    drawCards: activePools(p).map(({ row, endTime }) => ({ shopId: n(row.id), buyCount: s.poolDraws[String(row.id)] ?? 0, endTime })),
    currencyNum: 0,
    drawCardTimes: Object.values(s.poolDraws).reduce((a, b) => a + b, 0),
  };
}

function weighted<T extends Record<string, unknown>>(rows: T[], key: string): T | undefined {
  const total = rows.reduce((sum, r) => sum + n(r[key]), 0);
  let x = Math.random() * total;
  for (const r of rows) {
    x -= n(r[key]);
    if (x < 0) return r;
  }
  return rows[rows.length - 1];
}

/** One pull from a Cfg_Draw group. `minRatio` 1 = at least gold, 2 = up gold. Returns the Cfg_Draw row. */
/** Whether a Cfg_Award can give anything: a fixed item or a drop group that has rows. */
function awardGives(awardId: number): boolean {
  const row = table('Cfg_Award_Json')[awardId];
  if (!row) return false;
  if ([1, 2, 3, 4, 5, 6].some((i) => n(row[`itemId${i}`]))) return true;
  const drops = [1, 2, 3].map((i) => n(row[`dropId${i}`])).filter(Boolean);
  return drops.some((d) => Object.values(table('Cfg_Drop_Json')).some((x) => n(x.dropId) === d));
}

function pull(drawId: number, minRatio = 0) {
  // Every summon table (Cfg_Draw 1001-1027 and the pity tables 2001-2027) has a guarantyRatioType 1 row whose award is empty in
  // the shipped config (10016, 10026, ... 10276: no items, no drop group). Picking it gave a pull with nothing in it (about 1 in
  // 95, and half of the guaranteed-gold pulls): the reveal screen waited on that orb forever. Such rows are never picked.
  const rows = Object.values(table('Cfg_Draw_Json')).filter((r) => n(r.drawId) === drawId && awardGives(n(r.award)));
  const pool = minRatio ? rows.filter((r) => n(r.guarantyRatioType) >= minRatio) : rows;
  return weighted(pool.length ? pool : rows, 'dropWeight');
}

/** Rarity of a pulled item: Cfg_Award.rare of the row's award (2 silver, 3 gold), used for the silver guarantee and pity. */
const goldRow = (r?: Record<string, unknown>) => n(r?.guarantyRatioType) >= 1;
/** The row of a featured summon that always gives the featured gold hero (guarantyRatioType 2). */
const upRow = (drawId: number) => Object.values(table('Cfg_Draw_Json')).find((r) => n(r.drawId) === drawId && n(r.guarantyRatioType) === 2 && awardGives(n(r.award)));

/** Counts the summons of a festive pool and mails the gifts they reach. */
function festiveGifts(p: PlayerRecord, shopId: number, count: number) {
  const f = FESTIVE_POOLS.find((x) => x.shopId === shopId);
  if (!f) return;
  const all = (shopOf(p).festive ??= {});
  const start = festiveWindow(f, nowSec())[0];
  if (all[shopId]?.start !== start) all[shopId] = { start, draws: 0, gifts: 0 };
  const r = all[shopId];
  r.draws += count;
  const name = (id: number) => String(table('Cfg_Language_Json')[String(table('Cfg_Item_Json')[id]?.itemName_language)]?.en ?? 'a skin');
  for (let g = f.gifts[r.gifts]; g && r.draws >= g.at; g = f.gifts[++r.gifts]) {
    const next = f.gifts[r.gifts + 1];
    sendMail(p, `${f.name}: a gift for you`, `Merry Christmas! For ${g.at} summons in ${f.name} you get the skin ${name(g.itemId)}.`
      + (next ? `\nThe next gift is ${name(next.itemId)}, at ${next.at} summons.` : ''), [{ itemId: g.itemId, num: 1 }]);
  }
}

/** One summon (request1713). Exported for tools/test_summon.ts. */
export function draw(p: PlayerRecord, shopId: number, type: number) {
  const pool = activePools(p).find((x) => n(x.row.id) === shopId)?.row;
  if (!pool) return { err: 1 };
  event('summon', p.userId, { pool: shopId, count: type === 2 ? 10 : 1 });
  const s = shopOf(p);
  const count = type === 2 ? 10 : 1;
  const done = s.poolDraws[String(shopId)] ?? 0;
  if (done + count > n(pool.buyLimit)) return { err: 2 };
  // Cost: keys (singDrawConsumeId x1 / drawConsumeId x drawConsumeNum); missing keys are bought on the spot with crystals at
  // drawItemPrice each (the client's "Insufficient Star Key: buy for N crystals" dialog sends the draw directly).
  const keyId = type === 2 ? n(pool.drawConsumeId) || n(pool.singDrawConsumeId) : n(pool.singDrawConsumeId);
  const keyNum = type === 2 ? n(pool.drawConsumeNum) || count : n(pool.singDrawConsumeNum) || 1;
  const have = (id: number) => p.items.find((i) => i.itemid === id)?.itemnum ?? 0;
  const keysUsed = keyId ? Math.min(have(keyId), keyNum) : 0;
  const priceId = n(pool.drawItemPriceType) || ITEM_CRYSTAL;
  const priceNum = (keyNum - keysUsed) * n(pool.drawItemPrice);
  if (keysUsed < keyNum && (!n(pool.drawItemPrice) || have(priceId) < priceNum)) return { err: 3 };
  const costs: Record<string, unknown>[] = [];
  const pay = (id: number, num: number) => {
    if (!num) return;
    const left = addItem(p, id, -num);
    costs.push({ originAward: { bagitem: { itemid: id, itemnum: num, flashCard: 0 } }, realAward: { bagitem: { itemid: id, itemnum: left, flashCard: 0 } } });
  };
  pay(keyId, keysUsed);
  pay(priceId, priceNum);
  purchase(p.userId, `summon ${shopId} x${count}`, keyId === priceId ? { [keyId]: keysUsed + priceNum } : { [keyId]: keysUsed, [priceId]: priceNum });

  const poolType = n(pool.cardPoolType);
  const pityMax = n(Object.values(table('Cfg_CardPoolType_Json')).find((r) => n(r.cardPoolType) === poolType)?.ensureGoldDrawNum) || 0;
  const rows: Record<string, unknown>[] = [];
  for (let i = 0; i < count; i++) {
    const pity = (s.pity[String(poolType)] ?? 0) + 1;
    let row: Record<string, unknown> | undefined;
    if (pityMax && pity >= pityMax) row = pull(n(pool.ensureGoldDraw)) ?? pull(n(pool.singDraw), 1);
    else row = pull(n(pool.singDraw));
    s.pity[String(poolType)] = goldRow(row) ? 0 : pity;
    if (row) rows.push(row);
  }
  // Ten-draw: at least one silver-or-better (ensureSilverDraw group), replacing the last pull if none came up.
  if (count === 10 && n(pool.ensureSilverDraw)) {
    const rare = (r: Record<string, unknown>) => n(table('Cfg_Award_Json')[n(r.award)]?.rare);
    if (!rows.some((r) => goldRow(r) || rare(r) >= 3)) {
      const g = pull(n(pool.ensureSilverDraw));
      if (g) rows[rows.length - 1] = g;
    }
  }
  s.poolDraws[String(shopId)] = done + count;
  festiveGifts(p, shopId, count);
  taskProgress(p, 12, count); // pass task "summon N times"
  careerEvent(p, 12, count);

  const owned = new Set(p.roles.map((r) => r.rolecfgid));
  // Featured summons: a gold hero that is not the featured one makes the next gold hero the featured one, also in a later banner.
  const upGold = poolType === 4 ? ((pool.upGoldList as number[] | undefined) ?? []) : [];
  const awards = rows.map((r) => {
    const gold = upGold.length > 0 && goldRow(r);
    if (gold && s.upNext?.[poolType]) r = upRow(n(pool.singDraw)) ?? r;
    const items = resolveAward(n(r.award));
    if (gold) (s.upNext ??= {})[poolType] = !items.some((it) => upGold.includes(it.itemId));
    const msgs = grant(p, items);
    for (const it of items) {
      const heroId = n(table('Cfg_Item_Json')[it.itemId]?.para1);
      s.records.unshift({ itemid: it.itemId, itemnum: it.num, isUp: (pool.upItems as number[] | undefined)?.includes(it.itemId) ?? false,
        drawTime: nowSec(), isNew: !!heroId && !owned.has(heroId), poolType });
    }
    return { awardId: n(r.award), award: msgs[0] ?? {} };
  });
  s.records = s.records.slice(0, 200);
  // Every draw also pays the pool's gift (Fantasy Plume: singDrawGiftAward / drawsGiftAward). It goes in response1713.backAwards,
  // not with the pulls: the reveal screen (UIDrawCardsLayer) makes one entry per award (AwardModel.CreateCardAwardDetailList) and
  // only finishes when every entry was opened, but has one orb per pull, so a ten-pull with the gift as an 11th award could never
  // be finished (stuck on the last orb).
  const gift = grant(p, resolveAward(n(type === 2 ? pool.drawsGiftAward : pool.singDrawGiftAward)));
  // The closing popup (UILobbyDrawCardsLayer.OnDrawCardCompleted -> ResourceAnimController) shows the gift's originAward as "+N":
  // it said +1000 after every ten-summon though duplicate gear had brought more Plumes (player report 2026-12-09). It now shows
  // the summon's whole Plume gain; realAward (the new total) was already right.
  const giftItem = (gift[0] as { originAward?: { bagitem?: { itemid: number; itemnum: number } } } | undefined)?.originAward?.bagitem;
  if (giftItem) {
    for (const a of awards) {
      const to = (a.award as { convertMsg?: { toOriginAward?: { bagitem?: { itemid: number; itemnum: number } } } }).convertMsg?.toOriginAward?.bagitem;
      if (to?.itemid === giftItem.itemid) giftItem.itemnum += to.itemnum;
    }
  }
  return { err: 0, shopData: { shopId, buyCount: done + count, endTime: activePools(p).find((x) => n(x.row.id) === shopId)?.endTime ?? 0 },
    awards, cost: costs, gift };
}

// ------------------------------------------------------------------------------------------------ general shops (SHOP page)
/**
 * Cfg_Shop rows = slots of the shop pages: shopType 1 card shop (daily), 2 collection shop (daily), 3 rainbow shop (Fantasy Plume,
 * weekly). A slot's item is rolled from its award (specialAwardIds / commonAwardIds by weight) and costs the matching
 * special/commonBuyNums of buyNeedItemId for the whole bundle. Rows behind an unreachable condition (needConNum 999999999) are
 * left out; gold-pass rows are in (every player owns the Gold Pass).
 */
/** The items a Cfg_Award always gives (itemId1..6; random drops are left out). */
function resolveFixed(awardId: number): number[] {
  const row = table('Cfg_Award_Json')[awardId];
  return row ? [1, 2, 3, 4, 5, 6].map((i) => n(row[`itemId${i}`])).filter(Boolean) : [];
}

function rollShop(p: PlayerRecord, shopType: number): Slot[] {
  const rows = Object.values(table('Cfg_Shop_Json')).filter((r) => n(r.shopType) === shopType && n(r.needConNum) < 999999999) // goldPassExclusive rows included: everyone has the Gold Pass
    .sort((a, b) => n(a.position) - n(b.position));
  const taken = new Set<number>(mapsInSeason().map((m) => m.map)); // on offer as limited-time cosmetics
  const slots: Slot[] = [];
  for (const r of rows) {
    const special = ((r.specialAwardIds as number[]) ?? []).length > 0;
    const ids = (special ? r.specialAwardIds : r.commonAwardIds) as number[];
    const weights = (special ? r.specialWeights : r.commonWeights) as number[];
    const prices = (special ? r.specialBuyNums : r.commonBuyNums) as number[];
    let pick = 0;
    let item = { itemId: 0, num: 0 };
    // entries naming an unreleased item (Cfg_Item.beginDate in the future, e.g. Shinobi 120266, dated 2031, no card art) are out
    const open = ids.map((_, i) => ({ i, w: weights[i] ?? 1 })).filter((x) => {
      const fixed = resolveFixed(ids[x.i]);
      return fixed.length === 0 || fixed.every(isReleased);
    });
    if (!open.length) continue;
    for (let tries = 0; tries < 8; tries++) {
      pick = weighted(open, 'w')?.i ?? open[0].i;
      item = resolveAward(ids[pick])[0] ?? item;
      if (!isReleased(item.itemId)) { item = { itemId: 0, num: 0 }; continue; }
      const owned = shopType === 2 && p.items.some((x) => x.itemid === item.itemId && x.itemnum > 0);
      if (!n(r.avoidDuplication) || (!taken.has(item.itemId) && !owned)) break;
    }
    if (!item.itemId) continue;
    taken.add(item.itemId);
    // index = which entry of the award list was rolled: the client looks up its price (special/commonBuyNums[index]) itself.
    slots.push({ shopId: n(r.id), index: pick, special, itemId: item.itemId, num: item.num, priceItem: n(r.buyNeedItemId),
      price: n(prices[pick]), buyTimes: 0, limit: n(r.buyTimesLimit) || 1 });
  }
  return slots;
}

function generalShop(p: PlayerRecord, shopType: number) {
  const s = shopOf(p);
  const key = String(shopType);
  // a shop rolled before unreleased items were left out: roll it again unless something in it was bought
  const stale = s.general[key]?.slots.some((x) => !isReleased(x.itemId)) && s.general[key]!.slots.every((x) => !x.buyTimes);
  if (!s.general[key] || s.general[key].until <= nowSec() || stale) {
    s.general[key] = { until: shopType === 3 ? nextMonday() : nextMidnight(), slots: rollShop(p, shopType) };
  }
  return s.general[key];
}
const slotMsg = (x: Slot) => ({ shopId: x.shopId, index: x.index, special: x.special, bagItem: { itemid: x.itemId, itemnum: x.num },
  isBuy: x.buyTimes >= x.limit, buyTimes: x.buyTimes });

/**
 * Repair (once per player): before 2026-11-28 a Chosen Summon purchase gave the box item instead of the picked card, and a box
 * cannot be opened afterwards (which card was picked is not known). Each box is taken back, its price refunded by mail, and the
 * purchase given back to this period's limit.
 */
/** response1716: one page of the draw history (50 records, the client's UIDrawCardRecordsLayer.MaxItemsPerPage; it shows them 10
 *  per screen page and asks for the next 50 when it reaches the end of what it has). */
export function historyPage(p: PlayerRecord | null | undefined, cardPoolType: number, pageIndex: number) {
  const all = p ? shopOf(p).records.filter((x) => !cardPoolType || x.poolType === cardPoolType) : [];
  const page = Math.max(0, pageIndex);
  return { cardPoolType, pageIndex: page, count: all.length,
    drawCardRecords: all.slice(page * 50, page * 50 + 50).map((x) => ({ cardItem: { itemid: x.itemid, itemnum: x.itemnum }, isUp: x.isUp,
      drawTime: x.drawTime, isNew: x.isNew })) };
}

export function refundChoiceBoxes(p: PlayerRecord) {
  const r = p as PlayerRecord & { choiceBoxRefund?: number };
  if (r.choiceBoxRefund) return;
  r.choiceBoxRefund = 1;
  const rows = Object.values(table('Cfg_Shop_Json'));
  const refund = new Map<number, number>();
  for (const it of p.items) {
    if (it.itemnum <= 0 || !choiceOf(it.itemid)) continue;
    const row = rows.find((x) => ((x.commonAwardIds as number[]) ?? []).some((a) => resolveAward(a).some((g) => g.itemId === it.itemid)));
    if (!row) continue;
    const priceItem = n(row.buyNeedItemId);
    refund.set(priceItem, (refund.get(priceItem) ?? 0) + it.itemnum * n((row.commonBuyNums as number[])?.[0]));
    const slot = shopOf(p).general[String(n(row.shopType))]?.slots.find((x) => x.shopId === n(row.id));
    if (slot) slot.buyTimes = Math.max(0, slot.buyTimes - it.itemnum);
    log.info(`user ${p.userId}: refunding ${it.itemnum} x item ${it.itemid} (Chosen Summon box, no card was given)`);
    it.itemnum = 0;
  }
  p.items = p.items.filter((it) => it.itemnum > 0);
  if (refund.size) {
    sendMail(p, 'Chosen Summon refund',
      'Sorry! Your Chosen Summon purchase did not give you the card you picked. The price is refunded here, and the purchase no '
      + 'longer counts against the limit. Please pick your card again in the shop.',
      [...refund].map(([itemId, num]) => ({ itemId, num })));
  }
}

/**
 * One-time repair (2026-12-01): Season Pass levels 31/41/51 ("choose a Silver hero") gave the choice box 120630 itself, which can't
 * be opened ("Items received: Name / Description"). Each box still in the bag is taken back and its Chosen Summon price (the shop
 * sells the same box) is mailed, so the player can pick the hero in the shop. The pass now asks for the pick (awards.ts shapeDust).
 */
export function refundPassChoiceBoxes(p: PlayerRecord) {
  const r = p as PlayerRecord & { passBoxRefund?: number };
  if (r.passBoxRefund) return;
  r.passBoxRefund = 1;
  const rows = Object.values(table('Cfg_Shop_Json'));
  const refund = new Map<number, number>();
  for (const it of p.items) {
    if (it.itemnum <= 0 || !choiceOf(it.itemid)) continue;
    const row = rows.find((x) => ((x.commonAwardIds as number[]) ?? []).some((a) => resolveAward(a).some((g) => g.itemId === it.itemid)));
    if (!row) continue;
    const priceItem = n(row.buyNeedItemId);
    refund.set(priceItem, (refund.get(priceItem) ?? 0) + it.itemnum * n((row.commonBuyNums as number[])?.[0]));
    log.info(`user ${p.userId}: ${it.itemnum} x choice box ${it.itemid} from the pass replaced by its shop price`);
    it.itemnum = 0;
  }
  p.items = p.items.filter((it) => it.itemnum > 0);
  if (refund.size) {
    sendMail(p, 'Season Pass hero choice',
      'Sorry! A Season Pass reward gave you a "choose a hero" box that could not be opened. It was replaced by its price: pick your '
      + 'hero with Chosen Summon in the shop. From now on the pass asks you to pick the hero when you claim the reward.',
      [...refund].map(([itemId, num]) => ({ itemId, num })));
  }
}

export function generalShopsMsg(p: PlayerRecord) {
  const [card, coll, rainbow] = [1, 2, 3].map((t) => generalShop(p, t));
  return {
    nextFreshTime: card.until, firstChargeIds: [], cardShops: card.slots.map(slotMsg), collectionShops: coll.slots.map(slotMsg),
    collectionNextFreshTime: coll.until, discounts: discountMsgs(p), rainbowShops: rainbow.slots.map(slotMsg), rainbowNextFreshTime: rainbow.until,
    limitTimeShop: limitedShop(p).map(({ row, endTime }) => ({ shopId: n(row.id), buyCount: limitedBought(p, n(row.id)), endTime })),
    limitTimeNextFreshTime: nextMonday(),
  };
}

/** "Chosen Summon" / "Star Pick" boxes (itemType 24, para1 = Cfg_SelectAward selectId): the shop slot sells the choice itself,
 *  the client sends the picked card as request1742.itemId and the card is what the player gets (not the box). */
const CHOICE_BOX = 24;
const choiceOf = (itemId: number) => (n(table('Cfg_Item_Json')[itemId]?.itemType) === CHOICE_BOX ? n(table('Cfg_Item_Json')[itemId]?.para1) : 0);

export function buyGeneral(p: PlayerRecord, shopId: number, pickId = 0) {
  const type = n(table('Cfg_Shop_Json')[shopId]?.shopType);
  if (!type) return null;
  const slot = generalShop(p, type).slots.find((x) => x.shopId === shopId);
  if (!slot || slot.buyTimes >= slot.limit) return null;
  const selectId = choiceOf(slot.itemId);
  const picked = selectId ? selectOption(selectId, pickId, p) : null;
  if (selectId && !picked) return null; // no valid pick: nothing is charged
  // Glowspar: Madust (itemType 20) at distillerMagicDustDiscount % (UIShopCardItem.GetItemPrice shows the same).
  const madust = n(table('Cfg_Item_Json')[slot.itemId]?.itemType) === 20 && glowsparActive(p);
  const price = madust ? Math.ceil((n(globalStr('distillerMagicDustDiscount')) || 100) * slot.price / 100) : slot.price;
  const have = p.items.find((i) => i.itemid === slot.priceItem)?.itemnum ?? 0;
  if (have < price) return null;
  const left = addItem(p, slot.priceItem, -price);
  slot.buyTimes++;
  if (n(table('Cfg_Shop_Json')[shopId]?.shopType) === 1) careerEvent(p, 34); // career "buy in the card shop"
  const got = picked ? [{ itemId: picked.itemId, num: picked.num * slot.num }] : [{ itemId: slot.itemId, num: slot.num }];
  const awards = grant(p, got);
  purchase(p.userId, `shop ${shopId}`, { [slot.priceItem]: price }, got);
  return { slot, awards, itemId: picked?.itemId ?? slot.itemId, cost: { originAward: { bagitem: { itemid: slot.priceItem, itemnum: price, flashCard: 0 } },
    realAward: { bagitem: { itemid: slot.priceItem, itemnum: left, flashCard: 0 } } } };
}

// ------------------------------------------------------------------------------------------------ gift packs (Cfg_Discount)
/**
 * Gift packs offered: the next step of the two evergreen key-pack chains. The free daily "Mystery Gift" (id 1) is not: the original
 * left it unfinished (its award is placeholder content: a skin and minus 1 gold), removed 2026-12-21.
 * (Silver 411-415, Gold 421-425: each step needs the previous one bought, needBoughtDiscountId). The paid steps were real money
 * (buyType 1 = Cfg_Recharge id); the revival sells them for crystals through the patched SDK (pay.ts). buyType 2/3 rows are
 * crystals / gold (price buyParam) and go through request1712.
 * The key-pack chains start over on the 1st of every month (00:00 UTC): each step can be bought once a month (user decision
 * 2026-12-10; they were once ever, as in the original, but the shop showed a weekly "Refreshes in" timer that never came true).
 * Their timer counts down to that reset.
 */
const CHAINS = [[411, 412, 413, 414, 415], [421, 422, 423, 424, 425]];
type Bought = Record<string, number>;
const thisMonth = () => new Date().toISOString().slice(0, 7);
/** 1st of next month, 00:00 UTC: when the key-pack chains start over. */
const nextMonthStart = () => {
  const d = new Date();
  return Math.floor(Date.UTC(d.getUTCFullYear(), d.getUTCMonth() + 1, 1) / 1000);
};
// TODO(2027-01-01): remove this one-time fix (preResetPacks, the keyPacksUndo block below, tools/test_key_packs_dec.ts) and
// data/keypacks-2026-12.json on the server: docs/NEXT_STEPS.md "Dated cleanups".
/** Each player's key-pack steps as they were before the first monthly reset (2026-12-10 10:40 UTC), which cleared every chain at
 *  once instead of from January: the 2026-12-09 backup (players/<id>.json, discountsBought) plus every chain purchase logged in
 *  December (data/events, crystals "gift pack <id>"; nobody bought after the reset). Built once and kept in
 *  data/keypacks-2026-12.json, because backups are deleted after 7 days. */
let restoreMap: Record<string, Bought> | null = null;
function preResetPacks(userId: number): Bought {
  if (!restoreMap) {
    const file = path.join(config.dataDir, 'keypacks-2026-12.json');
    try {
      restoreMap = JSON.parse(fs.readFileSync(file, 'utf8')) as Record<string, Bought>;
    } catch {
      const map: Record<string, Bought> = {};
      const chain = new Set(CHAINS.flat());
      const add = (u: number, id: number) => { (map[u] ??= {})[id] = 1; };
      try {
        const dir = path.join(config.dataDir, 'backups', '2026-12-09', 'players');
        for (const f of fs.readdirSync(dir).filter((x) => /^\d+\.json$/.test(x))) {
          const old = JSON.parse(fs.readFileSync(path.join(dir, f), 'utf8')) as { userId?: number; discountsBought?: Bought };
          for (const [id, cnt] of Object.entries(old.discountsBought ?? {})) if (chain.has(Number(id)) && cnt > 0) add(Number(f.slice(0, -5)), Number(id));
        }
        const ev = path.join(config.dataDir, 'events');
        for (const f of fs.readdirSync(ev).filter((x) => x.startsWith('2026-12-') && x.endsWith('.jsonl'))) {
          for (const line of fs.readFileSync(path.join(ev, f), 'utf8').split('\n')) {
            if (!line.includes('gift pack')) continue;
            const e = JSON.parse(line) as { type?: string; u?: number; reason?: string };
            const id = Number(/^gift pack (\d+)$/.exec(e.reason ?? '')?.[1]);
            if (e.type === 'crystals' && e.u && chain.has(id)) add(e.u, id);
          }
        }
        fs.writeFileSync(file, JSON.stringify(map));
        log.info(`key packs: pre-reset state of ${Object.keys(map).length} players kept in ${file}`);
      } catch (err) {
        log.warn(`key packs: pre-reset state not built (${err})`);
      }
      restoreMap = map;
    }
  }
  return restoreMap[userId] ?? {};
}
export const discountsBought = (p: PlayerRecord): Bought => {
  const r = p as PlayerRecord & { discountsBought?: Bought; keyPacksMonth?: string; keyPacksUndo?: number };
  const bought = (r.discountsBought ??= {});
  // The first version (deployed 2026-12-10 10:40 UTC) cleared every player's chains at once instead of from January. Undone
  // (user decision): in December 2026 each player's chain steps are set once back to what they had before (preResetPacks).
  if (!r.keyPacksUndo) {
    if (thisMonth() === '2026-12') {
      for (const id of CHAINS.flat()) delete bought[id];
      Object.assign(bought, preResetPacks(p.userId));
      r.keyPacksMonth = '2026-12';
    }
    r.keyPacksUndo = 1; // keyPacksDec: the first try (December purchases only), replaced
  }
  if (r.keyPacksMonth !== thisMonth()) {
    for (const id of CHAINS.flat()) delete bought[id];
    r.keyPacksMonth = thisMonth();
  }
  return bought;
};
function discountOffers(p: PlayerRecord): Record<string, unknown>[] {
  const bought = discountsBought(p);
  const rows = table('Cfg_Discount_Json');
  const out: Record<string, unknown>[] = [];
  for (const chain of CHAINS) {
    const next = chain.find((id) => !bought[id]);
    if (next && rows[next]) out.push(rows[next]);
  }
  return out;
}
function discountMsgs(p: PlayerRecord) {
  return discountOffers(p).map((r) => ({ shopId: n(r.id), buyCount: discountsBought(p)[String(r.id)] ?? 0, endTime: nextMonthStart() }));
}
/** May this gift pack be bought now (offered, not sold out)? Used by pay.ts for the crystal-priced former money packs. */
export function discountOffered(p: PlayerRecord, id: number): boolean {
  return discountOffers(p).some((r) => n(r.id) === id);
}

// request1712 {shopId}: a gift pack priced in crystals / gold (buyType 2 / 3) or free (price 0).
function buyDiscount(p: PlayerRecord, id: number) {
  const row = table('Cfg_Discount_Json')[id];
  if (!row || n(row.buyType) === 1 || !discountOffered(p, id)) return null;
  const priceItem = n(row.buyType) === 2 ? ITEM_CRYSTAL : 120600;
  const price = n(row.buyParam);
  if ((p.items.find((i) => i.itemid === priceItem)?.itemnum ?? 0) < price) return null;
  const cost = price ? [{ originAward: { bagitem: { itemid: priceItem, itemnum: price, flashCard: 0 } },
    realAward: { bagitem: { itemid: priceItem, itemnum: addItem(p, priceItem, -price), flashCard: 0 } } }] : [];
  if (price && priceItem === ITEM_CRYSTAL) event('crystals', p.userId, { delta: -price, reason: `gift pack ${id}` });
  const bought = discountsBought(p);
  bought[id] = (bought[id] ?? 0) + 1;
  const items = String(row.award ?? '').split(';').map(Number).filter(Boolean).flatMap((a) => resolveAward(a));
  purchase(p.userId, `gift pack ${id}`, { [priceItem]: price }, items);
  return { shopData: { shopId: id, buyCount: bought[id], endTime: 0 }, awards: grant(p, items).map((award) => ({ awardId: 0, award })), cost };
}

// ------------------------------------------------------------------------------------------------ limited-time appearances
/**
 * The "Appearance" offers of the SHOP page = Cfg_Discount discountType 3: skins / card backs / frames, price = buyParam of item
 * 120600 + buyType (0 Gold, 1 Crystals, 7 Fantasy Plumes: the patched ShopModel.ParseCollectingItem shows the same; the original
 * client read 2 as Crystals and anything else as Gold), bought with request1715 {shopId}.
 * The originals came in batches (same beginDate, positions 5-8). The revival shows one batch per week, in turn (batches dated in
 * 2031 were never released and are left out).
 */
function limitedBatches(): Record<string, unknown>[][] {
  const rows = Object.values(table('Cfg_Discount_Json')).filter((r) => n(r.discountType) === 3 && n(r.beginDate) > 0 && n(r.beginDate) < 1900000000);
  const byDate = new Map<number, Record<string, unknown>[]>();
  for (const r of rows) byDate.set(n(r.beginDate), [...(byDate.get(n(r.beginDate)) ?? []), r]);
  return [...byDate.entries()].sort((a, b) => a[0] - b[0]).map(([, list]) => list.sort((a, b) => n(a.position) - n(b.position)));
}
/**
 * Battle maps (tools/content_maps.py): they come up in the daily cosmetics like skins (Cfg_Shop 14, drop of the maps for sale), and one with a
 * season of its own is a limited-time offer (Cfg_Discount) during it instead, next to the weekly batch, until the player has it.
 * from / to (exclusive): month, day in UTC, every year.
 */
const MAP_SEASONS = [
  { offer: 9001, map: 128003, from: [6, 1], to: [9, 1] }, // Summer Beach: June to August
  { offer: 9002, map: 128004, from: [12, 15], to: [1, 6] }, // Christmas (2026): with the Christmas event (schedule.ts FESTIVE)
];
const mapsInSeason = () => MAP_SEASONS.filter((m) => festiveWindow(m, nowSec())[0] <= nowSec());
function limitedShop(p: PlayerRecord): { row: Record<string, unknown>; endTime: number }[] {
  const batches = limitedBatches();
  const week = Math.floor((nowSec() - ROTATION_EPOCH) / (7 * DAY));
  const maps = mapsInSeason().filter((m) => !p.items.some((i) => i.itemid === m.map && i.itemnum > 0)).map((m) => table('Cfg_Discount_Json')[m.offer]).filter(Boolean);
  return [...(batches.length ? batches[week % batches.length] : []), ...maps].map((row) => ({ row, endTime: nextMonday() }));
}
const limitedBought = (p: PlayerRecord, id: number) => (shopOf(p) as ShopRecord & { limited?: Record<string, number> }).limited?.[id] ?? 0;

function buyLimited(p: PlayerRecord, id: number) {
  const offer = limitedShop(p).find((x) => n(x.row.id) === id);
  if (!offer) return null;
  const row = offer.row;
  const s = shopOf(p) as ShopRecord & { limited?: Record<string, number> };
  s.limited ??= {};
  if ((s.limited[id] ?? 0) >= (n(row.buyLimit) || 1)) return null;
  const priceItem = 120600 + n(row.buyType);
  const price = n(row.buyParam);
  if ((p.items.find((i) => i.itemid === priceItem)?.itemnum ?? 0) < price) return null;
  const left = addItem(p, priceItem, -price);
  s.limited[id] = (s.limited[id] ?? 0) + 1;
  const items = String(row.award ?? '').split(';').map(Number).filter(Boolean).flatMap((a) => resolveAward(a));
  const awards = grant(p, items).map((award) => ({ awardId: 0, award }));
  purchase(p.userId, `limited offer ${id}`, { [priceItem]: price }, items);
  return { shopData: { shopId: id, buyCount: s.limited[id], endTime: offer.endTime }, awards,
    cost: [{ originAward: { bagitem: { itemid: priceItem, itemnum: price, flashCard: 0 } }, realAward: { bagitem: { itemid: priceItem, itemnum: left, flashCard: 0 } } }] };
}

// ------------------------------------------------------------------------------------------------ handlers
export function registerShop() {
  on(1711, (s, _req, hdr) => {
    const p = loadPlayer(s.userId);
    if (!p) return s.send(1711, {}, { uid: hdr.uid, errcode: 1 });
    s.send(1711, { shop: shopMsg(p) }, { uid: hdr.uid });
  });

  // request1713 {shopId, type}: Summon single (1) or ten (2) draw.
  on(1713, (s, req, hdr) => {
    const r = req as { shopId?: number; type?: number };
    const p = loadPlayer(s.userId);
    const res = p ? draw(p, n(r.shopId), n(r.type) === 2 ? 2 : 1) : { err: 1 };
    if (!p || res.err) {
      log.game(`#${s.id} draw ${r.shopId}/${r.type} refused (${res.err})`);
      return s.send(1713, { shopResult: { shopData: { shopId: n(r.shopId), buyCount: 0, endTime: 0 }, awards: [], cost: [] }, backAwards: [] },
        { uid: hdr.uid, errcode: res.err || 1 });
    }
    savePlayer(p);
    s.send(1713, { shopResult: { shopData: res.shopData, awards: res.awards, cost: res.cost }, backAwards: (res as { gift?: unknown[] }).gift ?? [] }, { uid: hdr.uid });
  });

  // request1716 {cardPoolType, pageIndex}: draw history, 50 per page (the client's
  // UIDrawCardRecordsLayer.MaxItemsPerPage: it shows them 10 per screen page and asks for the next 50 when it runs out).
  on(1716, (s, req, hdr) => {
    const r = req as { cardPoolType?: number; pageIndex?: number };
    const p = loadPlayer(s.userId);
    s.send(1716, historyPage(p, n(r.cardPoolType), n(r.pageIndex)), { uid: hdr.uid });
  });

  // request1740 {index}: buy gold with crystals (buyGoldNums[index] for goldPrices[index]).
  on(1740, (s, req, hdr) => {
    const i = n((req as { index?: number }).index);
    const gold = ints('buyGoldNums')[i];
    const price = ints('goldPrices')[i];
    const p = loadPlayer(s.userId);
    const have = p?.items.find((x) => x.itemid === ITEM_CRYSTAL)?.itemnum ?? 0;
    if (!p || !gold || !price || have < price) return s.send(1740, {}, { uid: hdr.uid, errcode: 1 });
    const left = addItem(p, ITEM_CRYSTAL, -price);
    const [award] = grant(p, [{ itemId: 120600, num: gold }]);
    purchase(p.userId, 'gold', { [ITEM_CRYSTAL]: price }, [{ itemId: 120600, num: gold }]);
    savePlayer(p);
    s.send(1740, { cost: { originAward: { bagitem: { itemid: ITEM_CRYSTAL, itemnum: price, flashCard: 0 } },
      realAward: { bagitem: { itemid: ITEM_CRYSTAL, itemnum: left, flashCard: 0 } } }, award }, { uid: hdr.uid });
  });

  on(1741, (s, _req, hdr) => {
    const p = loadPlayer(s.userId);
    if (!p) return s.send(1741, {}, { uid: hdr.uid, errcode: 1 });
    const body = generalShopsMsg(p);
    savePlayer(p);
    s.send(1741, body, { uid: hdr.uid });
  });

  // request1742 {shopId, itemId, animType}: buy a general shop slot.
  on(1742, (s, req, hdr) => {
    const r = req as { shopId?: number; itemId?: number; animType?: number };
    const p = loadPlayer(s.userId);
    const res = p ? buyGeneral(p, n(r.shopId), n(r.itemId)) : null;
    if (!p || !res) return s.send(1742, { shopId: n(r.shopId), cards: [], animType: n(r.animType), itemId: n(r.itemId), buyTimes: 0 },
      { uid: hdr.uid, errcode: 1 });
    savePlayer(p);
    s.send(1742, { shopId: n(r.shopId), cost: res.cost, cards: res.awards.map((award) => ({ awardId: 0, award })), animType: n(r.animType),
      itemId: res.itemId, buyTimes: res.slot.buyTimes }, { uid: hdr.uid });
  });

  // Real-money products: refused (no payments in the revival).
  // request1715 {shopId}: buy a limited-time appearance (crystals or gold).
  on(1715, (s, req, hdr) => {
    const id = n((req as { shopId?: number }).shopId);
    const p = loadPlayer(s.userId);
    const res = p ? buyLimited(p, id) : null;
    if (!p || !res) return s.send(1715, { shopResult: { shopData: { shopId: id, buyCount: 0, endTime: 0 }, awards: [], cost: [] } }, { uid: hdr.uid, errcode: 1 });
    savePlayer(p);
    s.send(1715, { shopResult: res }, { uid: hdr.uid });
  });
  // request1712 {shopId}: gift pack for crystals / gold / free (former money packs go through pay.ts).
  on(1712, (s, req, hdr) => {
    const id = n((req as { shopId?: number }).shopId);
    const p = loadPlayer(s.userId);
    const res = p ? buyDiscount(p, id) : null;
    if (!p || !res) return s.send(1712, { shopResult: { shopData: { shopId: id, buyCount: 0, endTime: 0 }, awards: [], cost: [] } }, { uid: hdr.uid, errcode: 1 });
    savePlayer(p);
    s.send(1712, { shopResult: res }, { uid: hdr.uid });
    // a bought gift pack unlocks the next step of its chain: refresh the offers (as after the former SDK purchases)
    if (n(table('Cfg_Discount_Json')[id]?.discountType) === 2) {
      s.send(1711, { shop: shopMsg(p) });
      s.send(1741, generalShopsMsg(p));
    }
  });
}
