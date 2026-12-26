// Award system: Cfg_Award / Cfg_Drop / Cfg_SelectAward -> items, granted to a player and reported as Protocol.CAwardMsg.
//   Cfg_Award row: up to 6 fixed items (itemIdN/itemNumN) + up to 3 drops (dropIdN chosen with dropRateN / 10000; the drop group is
//   a weighted pick among Cfg_Drop rows with that dropId).
//   Cfg_SelectAward: the player picks one row of a selectId (Star Road choice rewards, "choose a hero" items).
// Granting by Cfg_Item.itemType: 3 hero card (para1 = heroId: the hero is added if new, the card copies are counted as the item),
//   5 gear (para1 = equip id, likewise), 8 skin (para1 = skin id, added to the hero), 23 random pack (para1 = award id, opened now);
//   everything else (currencies, stones, emotes, cosmetics) is a bag item.
import { grantGlowspar, GLOWSPAR_ITEM } from './glowspar.ts';
import { table, globalStr } from './cfg.ts';
import { addItem, rolesOf, equipsOf, type PlayerRecord } from './players.ts';
import { missingPortraits } from './portraits.ts';
import { sessionOf } from './game.ts';
import { log } from './log.ts';
import { n } from './util.ts';

export interface ItemGrant {
  itemId: number;
  num: number;
}


function weighted<T extends Record<string, unknown>>(rows: T[], key: string): T | undefined {
  const total = rows.reduce((s, r) => s + n(r[key]), 0);
  let x = Math.random() * total;
  for (const r of rows) {
    x -= n(r[key]);
    if (x < 0) return r;
  }
  return rows[rows.length - 1];
}

/** Items of a Cfg_Award id (drops rolled). */
/** Items dated in the future (Cfg_Item.beginDate, e.g. Kylin 120251 in 2031) were never released: random drops (shop slots,
 *  summons, chests) skip them. Fixed awards still give what they name. */
export function isReleased(itemId: number): boolean {
  return n(table('Cfg_Item_Json')[itemId]?.beginDate) <= Math.floor(Date.now() / 1000);
}

export function resolveAward(awardId: number): ItemGrant[] {
  const row = table('Cfg_Award_Json')[awardId];
  if (!row) return [];
  const out: ItemGrant[] = [];
  for (let i = 1; i <= 6; i++) {
    const id = n(row[`itemId${i}`]);
    if (id) out.push({ itemId: id, num: n(row[`itemNum${i}`]) || 1 });
  }
  // The drop slots are alternatives: one roll, walked through their rates (out of 10000). Every award with two slots has
  // 5000 + 5000; rolling each slot on its own gave nothing a quarter of the time (a summon slot that never opens: the client
  // sat on its crystal) and two cards another quarter.
  const roll = Math.random() * 10000;
  let upTo = 0;
  for (let i = 1; i <= 3; i++) {
    const drop = n(row[`dropId${i}`]);
    if (!drop) continue;
    const from = upTo;
    upTo += n(row[`dropRate${i}`]);
    if (roll < from || roll >= upTo) continue;
    const rows = Object.values(table('Cfg_Drop_Json')).filter((d) => n(d.dropId) === drop);
    const released = rows.filter((d) => isReleased(n(d.itemId)));
    const pick = weighted(released.length ? released : rows, 'dropWeight');
    if (pick) out.push({ itemId: n(pick.itemId), num: n(pick.itemNum) || 1 });
  }
  return out;
}

/** The Cfg_SelectAward choice `itemId` of a selectId, if it is one of its options. */
/** One option of a choice box (Cfg_SelectAward selectId). The client (UI_Lobby_Basic_MutilSelectAwardLayer) sends the option's
 *  ROW id (e.g. 103041), not its item id; both are accepted. An option with needOwnItem (a hero's Soul Prism, offered for
 *  heroes the player already has) needs that item, when the player record is given. A skin (the selector "Star Pick: Skin" 120640)
 *  must be one the player does not have; needOwnItem -1 is what the box gives when nothing else is left to pick. */
export function selectOption(selectId: number, pick: number, p?: PlayerRecord): ItemGrant | null {
  const rows = Object.values(table('Cfg_SelectAward_Json')).filter((x) => n(x.selectId) === selectId);
  const r = rows.find((x) => n(x.id) === pick) ?? rows.find((x) => n(x.itemId) === pick);
  if (!r) return null;
  if (p && !canPick(p, r)) return null;
  if (p && n(r.needOwnItem) < 0 && rows.some((x) => n(x.needOwnItem) >= 0 && canPick(p, x))) return null;
  return { itemId: n(r.itemId), num: n(r.itemNum) || 1 };
}

/** As the client's list (ItemModel.GetTargetedItems). An owned hero or gear may still be picked: its copy is worth something. */
function canPick(p: PlayerRecord, r: Record<string, unknown>): boolean {
  const need = n(r.needOwnItem), item = n(r.itemId);
  if (need > 0 && !ownsItem(p, need)) return false;
  return !(n(r.ownFilter) === 1 && n(table('Cfg_Item_Json')[item]?.itemType) === 8 && ownsItem(p, item));
}

/**
 * Madust (itemType 20, e.g. Cosmic Madust 120615): "shaped into any hero you own". A reward that contains it lets the player pick
 * a hero (client: ItemModel.GetTargetedItems over Cfg_SelectAward selectId = the Madust's para1, owned heroes only, ownFilter 2)
 * and gives that hero's card copies instead: option itemNum x Madust count / dustNumOfGoldCard (6), at least 1. The client then
 * shows the Madust merging into the card (UIItemMergeLayer, MagicDustItemId = the reply's itemId).
 * Returns the items with every Madust replaced, and the Madust item id; null when the pick is not a valid option. Without a pick
 * the items are returned as they are.
 */
export function shapeDust(p: PlayerRecord, items: ItemGrant[], pick: number): { items: ItemGrant[]; dustItemId: number } | null {
  if (!pick) return { items, dustItemId: 0 };
  let dustItemId = 0;
  const out: ItemGrant[] = [];
  for (const g of items) {
    const it = table('Cfg_Item_Json')[g.itemId] ?? {};
    const choice = choiceSelectId(g.itemId);
    if (choice) {
      // a choice box ("Star Pick: Silver Hero" 120630 at pass levels 31/41/51): the picked option instead of the box, which can't
      // be opened anywhere (it showed as "Items received: Name / Description / New skin")
      const opt = selectOption(choice, pick, p);
      if (!opt) return null;
      out.push({ itemId: opt.itemId, num: opt.num * g.num });
      continue;
    }
    if (n(it.itemType) !== 20) {
      out.push(g);
      continue;
    }
    const opt = selectOption(n(it.para1), pick, p);
    if (!opt || !ownsItem(p, opt.itemId)) return null; // only heroes the player owns can be shaped
    const per = n(globalStr('dustNumOfGoldCard')) || 6;
    out.push({ itemId: opt.itemId, num: Math.max(1, Math.floor((opt.num * g.num) / per)) });
    dustItemId = g.itemId;
  }
  return { items: out, dustItemId };
}

/** Choice boxes (itemType 24: "Star Pick: Silver/Gold Hero" 120628-120630): para1 is their Cfg_SelectAward selectId. */
export function choiceSelectId(itemId: number): number {
  const it = table('Cfg_Item_Json')[itemId];
  return n(it?.itemType) === 24 ? n(it?.para1) : 0;
}

/** Items that can't be used from the bag and must be turned into a pick when given: choice boxes (24) and Madust (20). */
export const mustPick = (g: ItemGrant) => [20, 24].includes(n(table('Cfg_Item_Json')[g.itemId]?.itemType));

/** Whether the player has an item: a hero / gear card item as the hero or gear itself, anything else in the bag. */
function ownsItem(p: PlayerRecord, itemId: number): boolean {
  const it = table('Cfg_Item_Json')[itemId] ?? {};
  const type = n(it.itemType), para = n(it.para1);
  if (type === 3) return p.roles.some((r) => r.rolecfgid === para);
  if (type === 5) return p.equips.some((e) => e.equipId === para);
  if (type === 8 && p.roles.some((r) => r.skins.includes(para))) return true;
  return p.items.some((i) => i.itemid === itemId && i.itemnum > 0);
}

/** Give items to a player (caller saves). Returns CAwardMsg list: originAward = amount won, realAward = the new total. */
/** Cosmetic item types that convert when already owned: battle items 6, skins 8, emotes 10, card backs 14, monuments 15,
 *  flash cards 16, portraits 17, frames 18, battle maps 19. */
const OVERFLOW_TYPES = new Set([6, 8, 10, 14, 15, 16, 17, 18, 19]);

/** Gear already owned turns into Fantasy Plumes by rarity (globalConfig drawOwnedEquipAward = awards 67;68;69: bronze 25, silver 100,
 *  gold 1000), as the summon rules say and the summon reveal shows. Gear has no levels, so a copy has no other use. */
const ITEM_PLUME = 120607;
function gearPlumes(equipId: number): number {
  const award = n(String(globalStr('drawOwnedEquipAward') ?? '').split(';')[n(table('Cfg_Equip_Json')[equipId]?.rare) - 1]);
  return n(table('Cfg_Award_Json')[award]?.itemNum1);
}

/** One-time (login): the spare gear copies collected before they were converted, paid by mail (the caller saves). Only once:
 *  copies from card trades are kept as they are (grant's keepGear). */
export function convertSpareGear(p: PlayerRecord): number {
  const r = p as PlayerRecord & { spareGearPaid?: number };
  if (r.spareGearPaid) return 0;
  r.spareGearPaid = 1;
  let plumes = 0;
  for (const i of p.items) {
    const it = table('Cfg_Item_Json')[i.itemid];
    if (n(it?.itemType) !== 5 || i.itemnum <= 1) continue;
    plumes += (i.itemnum - 1) * gearPlumes(n(it!.para1));
    i.itemnum = 1;
  }
  if (plumes) log.info(`user ${p.userId}: spare gear copies paid as ${plumes} Fantasy Plumes`);
  return plumes;
}

/** Skins in the bag whose hero the player owns become the hero's skins. A skin given before its hero (Season Pass skin with the
 *  hero still missing: grant keeps it as a bag item only) was never added when the hero came later, so it couldn't be equipped
 *  (player report 2026-12-09, Lunar Eclipse Queen). Called when a hero is granted and at every login. Returns how many it added. */
export function attachBagSkins(p: PlayerRecord): number {
  let added = 0;
  for (const i of p.items) {
    if (i.itemnum <= 0) continue;
    const it = table('Cfg_Item_Json')[i.itemid];
    if (n(it?.itemType) !== 8) continue;
    const skin = n(it!.para1);
    const role = p.roles.find((r) => r.rolecfgid === n(table('Cfg_HeroSkin_Json')[skin]?.heroId));
    if (role && skin && !role.skins.includes(skin)) {
      role.skins.push(skin);
      added++;
    }
  }
  if (added) log.info(`user ${p.userId}: ${added} skin(s) from the bag added to their heroes`);
  return added;
}

/** keepGear: gear copies stay copies (card trades: swapped or refunded cards must not turn into Plumes). */
/** The frame (flash card) on a bag item: a battle item's frame is kept by its bag item id (players.ts flashCards). A bag update
 *  (realAward) replaces the client's item, frame included (CardModel.ParseItemCard), so one with frame 0 took it off on screen:
 *  a second Merry's Clay turned into its overflow item and the gold frame on the first one vanished (live report 2026-12-12). */
export const frameOf = (p: PlayerRecord, itemid: number) => p.flashCards?.[itemid] ?? 0;
export function grant(p: PlayerRecord, items: ItemGrant[], depth = 0, keepGear = false): Record<string, unknown>[] {
  const msgs: Record<string, unknown>[] = [];
  for (const { itemId, num } of items) {
    const it = table('Cfg_Item_Json')[itemId] ?? {};
    const type = n(it.itemType);
    const para = n(it.para1);
    if (type === 23 && para && depth < 3) {
      for (let k = 0; k < num; k++) msgs.push(...grant(p, resolveAward(para), depth + 1, keepGear));
      continue;
    }
    if (type === 3 && para && !p.roles.some((r) => r.rolecfgid === para) && table('Cfg_Hero_Json')[para]) {
      const hero = table('Cfg_Hero_Json')[para];
      p.roles.push({ roleuid: `${p.userId}_${para}`, rolecfgid: para, rolelv: n(hero.initLevel) || 1, skin: para * 10, skins: [para * 10] });
      attachBagSkins(p);
    }
    if (type === 5 && para && !p.equips.some((e) => e.equipId === para) && table('Cfg_Equip_Json')[para]) {
      p.equips.push({ equipId: para, equipLv: n(table('Cfg_Equip_Json')[para].initLevel) || 1 });
    }
    // A cosmetic already owned (Cfg_Item overflowLimit reached) turns into overflowChangeItem x overflowChangeItemNum per copy
    // (Gold, some emotes Plumes), shown by the client from CAwardMsg.convertMsg. Owned gear turns into Plumes (gearPlumes); hero copies stay: they are
    // level-up material (converted by hand at max level, request1305).
    const limit = n(it.overflowLimit) || 1; // cosmetics are unique even where the config left the limit at 0
    const plumes = type === 5 && !keepGear ? gearPlumes(para) : 0;
    if (plumes || (OVERFLOW_TYPES.has(type) && n(it.overflowChangeItem))) {
      const heroId = type === 8 ? n(table('Cfg_HeroSkin_Json')[para]?.heroId) : 0;
      const role = type === 8 ? p.roles.find((r) => r.rolecfgid === heroId) : undefined;
      const owned = type === 8 ? (role?.skins.includes(para) ? 1 : 0) : (p.items.find((i) => i.itemid === itemId)?.itemnum ?? 0);
      const keep = type === 8 && !role ? num : Math.max(0, Math.min(num, limit - owned));
      const extra = num - keep;
      if (extra > 0) {
        if (keep > 0) msgs.push(...grant(p, [{ itemId, num: keep }], depth + 1, keepGear));
        const to = plumes ? ITEM_PLUME : n(it.overflowChangeItem);
        const gain = Math.floor(extra * (plumes || Number(it.overflowChangeItemNum) || 0));
        const total = addItem(p, to, gain);
        const have = p.items.find((i) => i.itemid === itemId)?.itemnum ?? (type === 8 ? 1 : 0);
        const bag = (itemid: number, itemnum: number) => ({ bagitem: { itemid, itemnum, flashCard: 0 } });
        const kept = { bagitem: { itemid: itemId, itemnum: have, flashCard: frameOf(p, itemId) } };
        msgs.push({ originAward: bag(itemId, extra), realAward: kept,
          convertMsg: { originAward: bag(itemId, extra), realAward: kept, toOriginAward: bag(to, gain), toRealAward: bag(to, total) } });
        continue;
      }
    }
    if (type === 8 && para) {
      const heroId = n(table('Cfg_HeroSkin_Json')[para]?.heroId);
      const role = p.roles.find((r) => r.rolecfgid === heroId);
      if (role && !role.skins.includes(para)) role.skins.push(para);
    }
    if (itemId === GLOWSPAR_ITEM) {
      // Glowspar Extraction as a reward (Season Pass level 20): days of the service, not a bag item (realAward 0 keeps it out of the
      // client's bag; the popup shows originAward)
      for (let k = 0; k < num; k++) grantGlowspar(p);
      msgs.push({ originAward: { bagitem: { itemid: itemId, itemnum: num, flashCard: 0 } }, realAward: { bagitem: { itemid: itemId, itemnum: 0, flashCard: 0 } } });
      continue;
    }
    // choice boxes and Madust can't be opened from the bag: every reward that holds one must take the pick first (shapeDust)
    if ((type === 20 || type === 24) && depth === 0) log.warn(`user ${p.userId}: ${num} x ${itemId} (itemType ${type}) given without a pick`);
    const total = addItem(p, itemId, num);
    // a new hero or skin brings its portrait (portraits.ts); kept out of the reward list so a summon still shows its 1 / 10 cards
    // and told to the client on its own: response1609's award goes into the bag without a popup (else the portrait shows only after the next login)
    if (type === 3 || type === 8) for (const it of missingPortraits(p)) {
      const bagitem = { itemid: it, itemnum: addItem(p, it, 1), flashCard: 0 };
      sessionOf(p.userId)?.send(1609, { cheese: { award: { originAward: { bagitem: { ...bagitem, itemnum: 0 } }, realAward: { bagitem } },
        cheeseUpdateTime: String(Math.floor(Date.now() / 1000)) } });
    }
    // The client learns of a new (or changed) hero / gear only from AwardMsg.role / .equip (ItemModel.ParseAward(AwardMsg)): with
    // the bag count alone a summoned hero or gear stayed missing from the Collection until the next login. Skins update the hero.
    const heroId = type === 3 ? para : type === 8 ? n(table('Cfg_HeroSkin_Json')[para]?.heroId) : 0;
    const role = heroId ? rolesOf(p).find((r) => r.rolecfgid === heroId) : undefined;
    const equip = type === 5 ? equipsOf(p).find((e) => e.equipId === para) : undefined;
    msgs.push({
      originAward: { bagitem: { itemid: itemId, itemnum: num, flashCard: 0 } },
      realAward: { bagitem: { itemid: itemId, itemnum: total, flashCard: frameOf(p, itemId) }, ...(role ? { role } : {}), ...(equip ? { equip } : {}) },
    });
  }
  return msgs;
}

/** Protocol.ItemRecord list for showing what an award contains (ArenaReward.items etc.). */
export function itemRecords(items: ItemGrant[], awardid = 0) {
  return items.map((g, index) => ({ index, itemId: g.itemId, itemNum: g.num, receive: 0, awardid, awardSelectId: 0 }));
}
