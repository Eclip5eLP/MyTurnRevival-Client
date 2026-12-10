// Crystal payments. The original products (Cfg_Recharge) were bought with real money through the Feiyu SDK; the revival
// client posts the same order to /usercenter/pay instead (APK: client/smali/RevivalPay.smali; Unity port: native RevivalSdk), and the server charges crystals:
//   price = ceil(USD price * economy.json crystalsPerUsd)   (Cfg_Recharge.currencyNum is in US cents)
// The product is then delivered and announced with a response1714 {rechargeId, awards} push on the player's game connection
// (ShopController.OnRsp1714: shows the awards, records the purchase, fires RechargeSuccessEvent).
// Trust: the order must come from the IP of the player's current game connection (no token reaches the Java layer).
//   Crystal packs (module 0/1) are not sold (crystals for crystals); the Gold Pass (recharge 10) is owned by everyone.
import { table } from './cfg.ts';
import { event } from './admin.ts';
import { log } from './log.ts';
import { sessionOf } from './game.ts';
import { loadPlayer, savePlayer, addItem, type PlayerRecord } from './players.ts';
import { resolveAward, grant, type ItemGrant } from './awards.ts';
import { economy, ITEM_CRYSTAL } from './economy.ts';
import { currentSeason } from './active.ts';
import { discountOffered, discountsBought, shopMsg, generalShopsMsg } from './shop.ts';
import { n } from './util.ts';


export function crystalPrice(rechargeId: number): number {
  const row = table('Cfg_Recharge_Json')[rechargeId];
  // Products patched to currency CRY (content/cfg_patches/Cfg_Recharge_Json.json) carry their crystal price (x100) directly.
  if (row?.currency === 'CRY') return Math.ceil(n(row.currencyNum) / 100);
  const usd = n(row?.currencyNum) / 100;
  return Math.ceil(usd * (n(economy().crystalsPerUsd) || 15));
}

/** What a recharge product gives. `shopId` = the Cfg_Discount id the client bought it from (gift packs), when known. */
function productItems(p: PlayerRecord, rechargeId: number, shopId: number): { items: ItemGrant[]; mark?: () => void } | string {
  const row = table('Cfg_Recharge_Json')[rechargeId];
  if (!row) return 'unknown product';
  const module = n(row.module);
  if (module === 0 || module === 1) return 'crystal packs are not sold';
  if (rechargeId === 10) return 'everyone owns the Gold Pass';
  if (rechargeId === 11) {
    // Premium pass bundle: the season's spBattlePassReward, once per season.
    const season = currentSeason();
    const r = p as PlayerRecord & { spPass?: number[] };
    if (r.spPass?.includes(season)) return 'already bought this season';
    const award = n(table('Cfg_ActiveSeason_Json')[season]?.spBattlePassReward);
    return { items: resolveAward(award), mark: () => (r.spPass = [...(r.spPass ?? []), season]) };
  }
  // Gift packs: the Cfg_Discount row the client bought it from (shopId), if it is on offer (shop.ts discountOffered).
  const d = table('Cfg_Discount_Json')[shopId];
  if (!d || n(d.buyType) !== 1 || n(d.buyParam) !== rechargeId) return 'no gift pack behind this order';
  if (!discountOffered(p, shopId)) return 'not on offer (sold out or locked)';
  const items = String(d.award ?? '').split(';').map(Number).filter(Boolean).flatMap((a) => resolveAward(a));
  const bought = discountsBought(p);
  return { items, mark: () => (bought[shopId] = (bought[shopId] ?? 0) + 1) };
}

const usedOrders = new Set<string>();

export function payWithCrystals(order: Record<string, unknown>, ip: string): Record<string, unknown> {
  const userId = n(order.roleId);
  const s = sessionOf(userId);
  const sessIp = s?.ip ?? '';
  log.game(`pay order from ${ip}: ${JSON.stringify(order)}`);
  if (!s || sessIp !== ip) return { code: 1, msg: 'no game session for this player from this address' };
  // The HTTP call carries no secret (the SDK builds the order), so it must look like the player's own purchase: the game
  // session opened a shop/Set screen in the last 10 minutes, and the order id (userId_rechargeId_clientMs, Product.GgenerateOrderID) is fresh and new.
  if (!s.lastShopAt || Date.now() - s.lastShopAt > 10 * 60_000) return { code: 1, msg: 'no shop open in this session' };
  const oid = String(order.orderId ?? '');
  const [oUser, , oMs] = oid.split('_');
  if (Number(oUser) !== userId || Math.abs(Date.now() - Number(oMs)) > 5 * 60_000 || usedOrders.has(oid)) {
    return { code: 1, msg: 'stale or repeated order' };
  }
  usedOrders.add(oid);
  if (usedOrders.size > 50_000) usedOrders.clear();
  // extra = "productId;amountExchange;currency;rechargeId;serverId;userId;shopId" (SDKFeiyu.DoPay / RevivalSdk.DoPay; shopId = the Cfg_Discount id).
  const extra = String(order.extra ?? '').split(';');
  const sells = (id: number) => table('Cfg_Recharge_Json')[id]?.productIdentity === order.productId;
  const rechargeId = [Number(extra[3])].find((id) => id && sells(id))
    ?? n(Object.values(table('Cfg_Recharge_Json')).find((r) => r.productIdentity === order.productId)?.id);
  const shopId = Number(extra[6]) || 0;
  const p = loadPlayer(userId);
  if (!p) return { code: 1 };
  const what = productItems(p, rechargeId, shopId);
  const price = crystalPrice(rechargeId);
  const have = p.items.find((i) => i.itemid === ITEM_CRYSTAL)?.itemnum ?? 0;
  if (typeof what === 'string' || have < price) {
    const why = typeof what === 'string' ? what : `needs ${price} crystals, has ${have}`;
    log.game(`pay ${userId} recharge ${rechargeId}: refused (${why})`);
    return { code: 1, msg: why };
  }
  const left = addItem(p, ITEM_CRYSTAL, -price);
  what.mark?.();
  const awards = grant(p, what.items);
  event('crystals', userId, { delta: -price, reason: `recharge ${rechargeId}` });
  savePlayer(p);
  log.game(`pay ${userId} recharge ${rechargeId} (shop ${shopId}): ${price} crystals -> ${what.items.map((i) => `${i.itemId}x${i.num}`).join(' ')}`);
  // Client side of a purchase (absolute totals, so repeats are harmless):
  //   response1604 isAlert 1 = silent bag refresh (the crystals), response1714 = the purchase (ShopModel.AddRecharge,
  //   RechargeSuccessEvent; it does not refresh the visible counts), response1604 isAlert 0 = "Received Items" popup + refresh,
  //   response1711 / response1741 = the updated offers (the SHOP page reads gift packs from 1741.discounts).
  s.send(1604, { awards: [{ originAward: { bagitem: { itemid: ITEM_CRYSTAL, itemnum: price, flashCard: 0 } },
    realAward: { bagitem: { itemid: ITEM_CRYSTAL, itemnum: left, flashCard: 0 } } }], isAlert: 1 });
  s.send(1714, { rechargeId, awards });
  s.send(1604, { awards, isAlert: 0 });
  s.send(1711, { shop: shopMsg(p) });
  s.send(1741, generalShopsMsg(p));
  return { code: 0, price };
}
