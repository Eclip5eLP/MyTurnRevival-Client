// Profile and cosmetics settings (PlayerController / CollectingController).
//   1606 {sign}       profile signature (Base.signature)
//   1607 {avatarID}   "<portrait item>_<avatar frame item>" (UIProfileAvatarLayer.RequestCollections; Base.avatar)
//   1614 {cardId}     favorite hero card (profile "Favorite hero"; Base.favouriteCardId / response1608.favouriteCardId)
//   1619 {likeId}     like a player's profile (once per liker and day); response {likeId, likeNum}
//   1613 {myCollects} cosmetics in use: card back (Cfg_Item type 14), monument (15), battle map (19, maps.ts) and up to 16 emotes (10)
//                     (UIMyCollecting; Base.myCollects, also sent to the opponent in battle as BTeam.myCollects)
//   1611 {itemId, consume, itype}  buy a collectible in the Collection (UIBuyOptionsLayer; flash cards also from card details)
//   1612 {target, itemid, itype}   put a flash card (animated card frame) on a hero / gear / battle-item card
// Only owned items (bag) or the free defaults (Cfg_GlobalConfig defaultEmoji) are accepted; anything else is refused.
import { purchase } from './admin.ts';
import { pstatsOf, metInBattle } from './pstats.ts';
import { on } from './game.ts';
import { table, globalInts } from './cfg.ts';
import { loadPlayer, savePlayer, addItem, type PlayerRecord } from './players.ts';
import { grant } from './awards.ts';
import { taskProgress } from './tasks.ts';
import { DEFAULT_MAP, MAP_TYPE } from './maps.ts';

const SIGN_MAX = 60;
const EMOJI_MAX = 16;
const owned = (p: PlayerRecord, id: number) => id === DEFAULT_MAP || globalInts('defaultEmoji').includes(id) || p.items.some((i) => i.itemid === id && i.itemnum > 0);
const typeOf = (id: number) => Number(table('Cfg_Item_Json')[id]?.itemType) || 0;
const num = (v: unknown) => Number(v) || 0;
const have = (p: PlayerRecord, id: number) => p.items.find((i) => i.itemid === id)?.itemnum ?? 0;

/** request1611 itype = CollectingType + 1 -> the table that prices it (skins match on itemId, the rest on activeItem). */
const BUY_TABLES: Record<number, string> = { 1: 'Cfg_CardBack_Json', 2: 'Cfg_Emotion_Json', 3: 'Cfg_Monument_Json', 4: 'Cfg_FlashCard_Json',
  5: 'Cfg_HeroSkin_Json', 6: 'Cfg_Portrait_Json', 7: 'Cfg_PortraitFrame_Json' };

/**
 * Buy a collectible: consume 1 pays resourceType x consume, 2 pays resourceType2 x consume2. Refused when the row is a free default,
 * not on sale yet (beginPurchase in the future: card backs, monuments and frames came from shop/pass/events in the original),
 * already owned (a duplicate would need the overflow conversion) or for a skin of a hero the player doesn't have.
 */
export function buyCollectible(p: PlayerRecord, itemId: number, consume: number, itype: number) {
  const t = BUY_TABLES[itype];
  if (!t || !itemId) return { err: 1 };
  const key = itype === 5 ? 'itemId' : 'activeItem';
  const row = Object.values(table(t)).find((r) => num(r[key]) === itemId);
  // Skins are only sold in the shop (Appearance offers); the Collection shows them as locked (client patch) without selling them.
  if (itype === 5) return { err: 1 };
  if (!row || num(row.defaultPossess) === 1) return { err: 1 };
  if (num(row.beginPurchase) > Date.now() / 1000) return { err: 1 };
  const [res, price] = consume === 2 ? [num(row.resourceType2), num(row.consume2)] : [num(row.resourceType), num(row.consume)];
  if (!res || price <= 0) return { err: 1 };
  if (itype === 5) {
    const role = p.roles.find((r) => r.rolecfgid === num(row.heroId));
    if (!role || role.skins.includes(num(row.id))) return { err: 1 };
  } else if (have(p, itemId) > 0) return { err: 1 };
  if (have(p, res) < price) return { err: 2 };
  const left = addItem(p, res, -price);
  const award = grant(p, [{ itemId, num: 1 }])[0];
  purchase(p.userId, `collection ${t}`, { [res]: price }, [{ itemId, num: 1 }]);
  return { cost: { originAward: { bagitem: { itemid: res, itemnum: price, flashCard: 0 } }, realAward: { bagitem: { itemid: res, itemnum: left, flashCard: 0 } } }, award };
}

/** Put flash card `itemid` (0 = the base frame) on card `target` of kind itype (1 hero, 2 gear, 3 battle item). */
export function useFlashCard(p: PlayerRecord, target: number, itemid: number, itype: number): boolean {
  const items = table('Cfg_Item_Json');
  const role = itype === 1 ? p.roles.find((r) => r.rolecfgid === target) : undefined;
  // Merry's Clay is gear (equip 109801, bag item 120471 of type 5), but its frames (Cfg_FlashCard 148/1148/2148/3148) say
  // cardType 3 (battle item): a frame like that goes on the gear, which is where the client reads gear frames at login
  // (Protocol.Equip.flashCard). Kept in flashCards they vanished on relogin (live 1000017, 2026-12-14).
  const gear = itype === 2 ? p.equips.find((e) => e.equipId === target)
    : itype === 3 ? p.equips.find((e) => e.equipId === target || e.equipId === num(items[target]?.para1)) : undefined;
  // A battle item is a bag item (Anger Spirit 120505) whose Cfg_Item para1 is its card (109945); the bag list shows its frame by
  // the bag item id (players.ts flashCards). The target may be either. Cfg_FlashCard names the bag item for those (100 of the
  // 104 item frames); the 2026-12-06 fix only took the card, so Anger Spirit's frames still failed (2026-12-14).
  const bag = itype === 3 && !gear ? (have(p, target) > 0 ? target : p.items.find((i) => i.itemnum > 0 && num(items[i.itemid]?.para1) === target)?.itemid ?? 0) : 0;
  const card = gear ? gear.equipId : bag && bag === target ? num(items[bag]?.para1) || target : target;
  if (itype === 1 ? !role : itype === 2 ? !gear : itype === 3 ? !gear && !bag : true) return false;
  if (itemid) {
    const fc = table('Cfg_FlashCard_Json')[num(items[itemid]?.para1)];
    if (typeOf(itemid) !== 16 || have(p, itemid) <= 0 || !fc || (num(fc.cardId) !== card && num(fc.cardId) !== (bag || card)) || num(fc.cardType) !== itype) return false;
  }
  if (role) role.flashCard = itemid;
  else if (gear) {
    gear.flashCard = itemid;
    for (const [k] of Object.entries(p.flashCards ?? {})) if (num(items[k]?.para1) === gear.equipId) delete p.flashCards![k]; // the old place
  } else (p.flashCards ??= {})[bag] = itemid;
  return true;
}

export function myCollectsOf(p: PlayerRecord): number[] {
  return (p as PlayerRecord & { myCollects?: number[] }).myCollects ?? [];
}

export function registerCollects() {
  on(1606, (s, req, hdr) => {
    const p = loadPlayer(s.userId);
    const sign = String((req as { sign?: string }).sign ?? '').replace(/[\u0000-\u001f\u007f]/g, ' ').trim().slice(0, SIGN_MAX);
    if (!p) return s.send(1606, {}, { uid: hdr.uid, errcode: 1 });
    p.signature = sign;
    savePlayer(p);
    s.send(1606, { sign }, { uid: hdr.uid });
  });

  on(1607, (s, req, hdr) => {
    const p = loadPlayer(s.userId);
    const avatarID = String((req as { avatarID?: string }).avatarID ?? '');
    const parts = avatarID.split('_').map(Number);
    const ok = !!p && parts.length === 2 && parts.every((id) => Number.isInteger(id) && (id === 0 || owned(p, id)));
    if (!ok) return s.send(1607, { avatarID: p?.avatar ?? '' }, { uid: hdr.uid, errcode: 1 });
    p.avatar = avatarID;
    savePlayer(p);
    s.send(1607, { avatarID }, { uid: hdr.uid });
  });

  on(1613, (s, req, hdr) => {
    const p = loadPlayer(s.userId);
    const ids = [...new Set(((req as { myCollects?: number[] }).myCollects ?? []).map(Number).filter(Boolean))];
    const count = (t: number) => ids.filter((id) => typeOf(id) === t).length;
    if (p && !ids.length) return s.send(1613, { myCollects: myCollectsOf(p) }, { uid: hdr.uid }); // nothing parsed: keep
    const ok = !!p && ids.every((id) => [10, 14, 15, MAP_TYPE].includes(typeOf(id)) && owned(p, id))
      && count(14) <= 1 && count(15) <= 1 && count(MAP_TYPE) <= 1 && count(10) <= EMOJI_MAX;
    if (!ok) return s.send(1613, { myCollects: p ? myCollectsOf(p) : [] }, { uid: hdr.uid, errcode: 1 });
    (p as PlayerRecord & { myCollects?: number[] }).myCollects = ids;
    savePlayer(p);
    s.send(1613, { myCollects: ids }, { uid: hdr.uid });
  });

  on(1614, (s, req, hdr) => {
    const p = loadPlayer(s.userId);
    const cardId = Number((req as { cardId?: number }).cardId) || 0;
    if (!p || (cardId && !p.roles.some((r) => r.rolecfgid === cardId))) return s.send(1614, { cardId: 0 }, { uid: hdr.uid, errcode: 1 });
    (p as PlayerRecord & { favouriteCardId?: number }).favouriteCardId = cardId;
    savePlayer(p);
    s.send(1614, { cardId }, { uid: hdr.uid });
  });

  on(1619, (s, req, hdr) => {
    const id = Number((req as { likeId?: number }).likeId) || 0;
    const t = loadPlayer(id) as (PlayerRecord & { likes?: number; likedBy?: Record<string, string> }) | null;
    if (!t || id === s.userId) return s.send(1619, { likeId: id, likeNum: t?.likes ?? 0 }, { uid: hdr.uid, errcode: 1 });
    const today = new Date().toISOString().slice(0, 10);
    t.likedBy ??= {};
    if (t.likedBy[s.userId] !== today) {
      t.likedBy[s.userId] = today;
      t.likes = (t.likes ?? 0) + 1;
      savePlayer(t);
      const me = loadPlayer(s.userId);
      if (me) { if (metInBattle(me, id)) taskProgress(me, 37, 1); taskProgress(me, 24, 1); pstatsOf(me).likesGiven++; savePlayer(me); } // like your opponent / give N likes
    }
    s.send(1619, { likeId: id, likeNum: t.likes ?? 0 }, { uid: hdr.uid });
  });

  on(1611, (s, req, hdr) => {
    const r = req as { itemId?: number; consume?: number; itype?: number };
    const p = loadPlayer(s.userId);
    const itemId = num(r.itemId), itype = num(r.itype);
    const res = p ? buyCollectible(p, itemId, num(r.consume) || 1, itype) : { err: 1 };
    if ('err' in res) return s.send(1611, {}, { uid: hdr.uid, errcode: res.err });
    savePlayer(p!);
    s.send(1611, { itemId, itype, cost: res.cost, award: res.award }, { uid: hdr.uid });
  });

  on(1612, (s, req, hdr) => {
    const r = req as { target?: number; itemid?: number; itype?: number };
    const p = loadPlayer(s.userId);
    const target = num(r.target), itemid = num(r.itemid), itype = num(r.itype);
    if (!p || !useFlashCard(p, target, itemid, itype)) return s.send(1612, {}, { uid: hdr.uid, errcode: 1 });
    savePlayer(p);
    s.send(1612, { target, itemid, itype }, { uid: hdr.uid });
  });
}
