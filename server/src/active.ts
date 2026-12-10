// M4 battle pass ("Set" / War Order, Protocol.Active; ActiveTaskController 2061-2066).
//   Pass XP is cheese (item 120603, "BP exp"): Active.allExp = the player's cheese. Level = highest Cfg_ActiveLevel row with
//   needActiveExp <= allExp. Rewards: Cfg_ActiveReward (season, activeLv, awardType 1 free / 2 gold pass; commonAward or a
//   selectAward choice).
//   Revival rules: every player owns the Gold Pass, always (Active.pState = 1; the client reads pState > 0 as "has gold pass").
//   Seasons: the 12 themed seasons (10-21) take turns by calendar month, forever; the season's XP starts over each month.
//   Cheese income: Cfg_GlobalConfig cheeseBattleBonus per won battle, up to cheeseWeeklyLimit per week.
import { on } from './game.ts';
import { table, globalStr } from './cfg.ts';
import { loadPlayer, savePlayer, addItem, type PlayerRecord } from './players.ts';
import { log } from './log.ts';
import { resolveAward, selectOption, grant, itemRecords, shapeDust, mustPick, type ItemGrant } from './awards.ts';
import { n, monthKey } from './util.ts';

export const ITEM_CHEESE = 120603;

interface ActiveRecordState {
  /** Season key YYYYMM the claims belong to. */
  month: string;
  claimed: string[]; // `${activeLv}:${awardType}`
  week: string;
  weekCheese: number;
  /** The season the claims belong to. */
  season?: number;
  /** Extra rewards taken this season (2072) and the rolled, not yet taken one (2071). */
  extraClaimed?: number;
  pendingExtra?: { itemId: number; num: number }[];
}

const weekKey = () => {
  const d = new Date();
  d.setUTCHours(0, 0, 0, 0);
  d.setUTCDate(d.getUTCDate() - ((d.getUTCDay() + 6) % 7)); // Monday
  return d.toISOString().slice(0, 10);
};

/**
 * Seasons in rotation: the 12 themed ones (10-21, each with its own skin, 10-20 also a card back), one per calendar month, forever.
 * 22-29 have reward rows too but only the generic rewards (placeholders for seasons never released), so they are left out.
 * tools/event_schedule.py dates the Cfg_ActiveSeason rows the same way for the client's season countdown.
 */
const SEASONS = [10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21];
function seasons(): number[] {
  return SEASONS;
}
export function currentSeason(): number {
  const list = seasons();
  const d = new Date();
  const months = d.getUTCFullYear() * 12 + d.getUTCMonth();
  return list[months % list.length] ?? 10;
}

function stateOf(p: PlayerRecord): ActiveRecordState {
  const r = p as PlayerRecord & { active?: ActiveRecordState };
  r.active ??= { month: monthKey(), claimed: [], week: weekKey(), weekCheese: 0 };
  if (r.active.month !== monthKey()) {
    // New season: XP (cheese) and claims start over.
    r.active.month = monthKey();
    r.active.claimed = [];
    r.active.extraClaimed = 0;
    delete r.active.pendingExtra;
    const have = p.items.find((i) => i.itemid === ITEM_CHEESE)?.itemnum ?? 0;
    if (have) addItem(p, ITEM_CHEESE, -have);
  }
  if (r.active.season !== currentSeason()) {
    // the season's rewards differ: claims belong to one season (XP stays, it belongs to the month)
    Object.assign(r.active, { season: currentSeason(), claimed: [], extraClaimed: 0 });
    delete r.active.pendingExtra;
  }
  if (r.active.week !== weekKey()) Object.assign(r.active, { week: weekKey(), weekCheese: 0 });
  return r.active;
}

const cheeseOf = (p: PlayerRecord) => p.items.find((i) => i.itemid === ITEM_CHEESE)?.itemnum ?? 0;

export function activeLevel(exp: number): number {
  let lv = 1;
  for (const r of Object.values(table('Cfg_ActiveLevel_Json'))) if (n(r.needActiveExp) <= exp) lv = Math.max(lv, n(r.activeLv));
  return lv;
}

function rewardRow(season: number, lv: number, awardType: number) {
  return Object.values(table('Cfg_ActiveReward_Json')).find((r) => n(r.season) === season && n(r.activeLv) === lv && n(r.awardType) === awardType);
}

/**
 * Past the last level, every cheeseNumForExtraReward cheese earns one extra reward (Cfg_GlobalConfig extraCheeseAward: 200 Gold,
 * a Star Key or a Cosmic Key at random). Returns how many are waiting.
 */
function extraAvailable(p: PlayerRecord): number {
  const top = Math.max(...Object.values(table('Cfg_ActiveLevel_Json')).map((r) => n(r.needActiveExp)));
  const step = n(globalStr('cheeseNumForExtraReward')) || 500;
  const total = Math.max(0, Math.floor((cheeseOf(p) - top) / step));
  return Math.max(0, total - (stateOf(p).extraClaimed ?? 0));
}

/** Protocol.Active (Player.active and the 206x answers). awards = every reached level/track with receiveState 0 available / 1 taken. */
export function activeMsg(p: PlayerRecord) {
  const st = stateOf(p);
  const season = currentSeason();
  const exp = cheeseOf(p);
  const lv = activeLevel(exp);
  const awards = [];
  for (let l = 1; l <= lv; l++) {
    for (const t of [1, 2]) {
      const row = rewardRow(season, l, t);
      if (!row || (!n(row.commonAward) && !n(row.selectAward))) continue;
      awards.push({ activeLv: l, awardType: t, receiveState: st.claimed.includes(`${l}:${t}`) ? 1 : 0, items: [] });
    }
  }
  return { allExp: exp, awards, pState: 1, resetPrompt: 0, seasonId: season, weekExp: st.weekCheese, extraAwardNum: extraAvailable(p), extraAwards: [] };
}

/** Cheese for a won battle (response1444.cheese). Returns the CheeseAward or null when the weekly limit is reached. */
export function battleCheese(p: PlayerRecord) {
  const st = stateOf(p);
  const limit = n(globalStr('cheeseWeeklyLimit')) || 10000;
  const amount = Math.min(n(globalStr('cheeseBattleBonus')) || 10, limit - st.weekCheese);
  if (amount <= 0) return null;
  st.weekCheese += amount;
  const [award] = grant(p, [{ itemId: ITEM_CHEESE, num: amount }]);
  return { award, cheeseUpdateTime: String(Math.floor(Date.now() / 1000)) };
}

function claim(p: PlayerRecord, lv: number, awardType: number, pick = 0) {
  const st = stateOf(p);
  const row = rewardRow(currentSeason(), lv, awardType);
  const key = `${lv}:${awardType}`;
  if (!row || lv > activeLevel(cheeseOf(p)) || st.claimed.includes(key)) return null;
  let items = resolveAward(n(row.commonAward));
  let dustItemId = 0;
  if (n(row.selectAward)) {
    const opt = pick ? selectOption(n(row.selectAward), pick, p) : null;
    if (!opt) return null;
    items.push(opt);
  } else if (pick) {
    // a Madust reward or a choice box: the picked hero's copies / the picked option instead (awards.ts shapeDust). The pass
    // (UIWarOrderRewardItem.SelectOptionalCards) sends such a pick as request2065 itemId.
    const shaped = shapeDust(p, items, pick);
    if (!shaped) return null;
    ({ items, dustItemId } = shaped);
  } else if (items.some(mustPick)) return null; // a choice box / Madust needs the pick
  st.claimed.push(key);
  return { items, awards: grant(p, items), dustItemId };
}

/** Madust items (itemType 20) in an award. */
const dustIn = (items: { itemId: number; num: number }[]) =>
  items.filter((g) => n(table('Cfg_Item_Json')[g.itemId]?.itemType) === 20);

/**
 * Repair (once per player): before 2026-11-28 a pass level whose reward is Madust gave the Madust itself, which cannot be used
 * afterwards (the hero is picked when claiming). For each such claimed level of the current season whose Madust is still in the
 * bag, the Madust is taken back and the level can be claimed again (this time with the hero pick).
 */
export function repairDustClaims(p: PlayerRecord): number {
  const r = p as PlayerRecord & { dustRepair?: number };
  if (r.dustRepair) return 0;
  r.dustRepair = 1;
  const st = stateOf(p);
  let undone = 0;
  for (const key of [...st.claimed]) {
    const [lv, type] = key.split(':').map(Number);
    const row = rewardRow(currentSeason(), lv, type);
    if (!row || n(row.selectAward)) continue;
    const dust = dustIn(resolveAward(n(row.commonAward)));
    if (!dust.length || !dust.every((g) => (p.items.find((i) => i.itemid === g.itemId)?.itemnum ?? 0) >= g.num)) continue;
    for (const g of dust) addItem(p, g.itemId, -g.num);
    st.claimed = st.claimed.filter((k) => k !== key);
    undone++;
    log.info(`user ${p.userId}: pass level ${key} gave Madust; taken back, claimable again`);
  }
  return undone;
}

/**
 * The rolled extra reward with the client's pick (request2072 selectItemId). A rolled Madust (award 66 drops 120623-120627) or
 * choice box opens the client's hero picker (ShowMergeAndCommonAwardPreview -> UISelectAwardLayer) and selectItemId is then the
 * picked option: the hero's copies are given instead. Anything else must be the rolled item itself. null = refused.
 */
export function takeExtra(p: PlayerRecord, extra: ItemGrant[], pick: number): { items: ItemGrant[]; dustItemId: number } | null {
  if (extra.some(mustPick)) {
    const shaped = shapeDust(p, extra, pick);
    return shaped && !shaped.items.some(mustPick) ? shaped : null;
  }
  return extra.some((g) => g.itemId === pick) ? { items: extra, dustItemId: 0 } : null;
}

/** Tests only (server/tools/test_glowspar_pass.ts). */
export const claimForTest = (p: PlayerRecord, lv: number, awardType: number, pick = 0) => claim(p, lv, awardType, pick);

export function registerActive() {
  on(2061, (s, _req, hdr) => {
    const p = loadPlayer(s.userId);
    if (!p) return s.send(2061, {}, { uid: hdr.uid, errcode: 1 });
    const active = activeMsg(p);
    savePlayer(p);
    s.send(2061, { active }, { uid: hdr.uid });
  });
  // request2064 {activeLv, awardType}: take a level reward.
  on(2064, (s, req, hdr) => {
    const r = req as { activeLv?: number; awardType?: number };
    const p = loadPlayer(s.userId);
    const res = p ? claim(p, n(r.activeLv), n(r.awardType) || 1) : null;
    if (!p || !res) return s.send(2064, { activeLv: n(r.activeLv), awardType: n(r.awardType) }, { uid: hdr.uid, errcode: 1 });
    savePlayer(p);
    // `active` refreshes the pass screen: without it the claimed level stayed claimable and a second tap failed
    s.send(2064, { rewardType: 1, awards: res.awards, active: activeMsg(p), activeLv: n(r.activeLv),
      awardType: n(r.awardType) || 1 }, { uid: hdr.uid });
  });
  // request2065 {activeLv, awardType, sItemId, animType}: take a choice reward.
  on(2065, (s, req, hdr) => {
    const r = req as { activeLv?: number; awardType?: number; sItemId?: number; animType?: number };
    const p = loadPlayer(s.userId);
    const res = p ? claim(p, n(r.activeLv), n(r.awardType) || 1, n(r.sItemId)) : null;
    if (!p || !res) return s.send(2065, { activeLv: n(r.activeLv), awardType: n(r.awardType) }, { uid: hdr.uid, errcode: 1 });
    savePlayer(p);
    s.send(2065, { awards: res.awards, active: activeMsg(p), activeLv: n(r.activeLv), awardType: n(r.awardType) || 1, animType: n(r.animType),
      showAwards: [], secondAwards: [], itemId: res.dustItemId || n(r.sItemId) }, { uid: hdr.uid });
  });
  // request2070: "Purchase Lv." - buy the cheese missing to the next level with crystals (cheeseCostMultiply per cheese; the
  // client's dialog: "spend 50 Diamonds to purchase 50 Cheese"). Not above buyBattlePassLv.
  // request2067 {}: the "Season Pass was reset" notice was confirmed. Only sent when Active.resetPrompt is 1 (we always send 0).
  on(2067, (s, _req, hdr) => s.send(2067, {}, { uid: hdr.uid }));

  // request2071 {}: roll the extra reward (kept until taken, so asking again can't reroll); the client then sends 2072 with it.
  on(2071, (s, _req, hdr) => {
    const p = loadPlayer(s.userId);
    if (!p || extraAvailable(p) < 1) return s.send(2071, { showAwards: [] }, { uid: hdr.uid, errcode: 1 });
    const st = stateOf(p);
    const award = n(globalStr('extraCheeseAward')) || 66;
    if (!st.pendingExtra?.length) st.pendingExtra = resolveAward(award);
    savePlayer(p);
    s.send(2071, { showAwards: itemRecords(st.pendingExtra, award) }, { uid: hdr.uid });
  });
  // request2072 {selectItemId, animType}: take the rolled extra reward.
  on(2072, (s, req, hdr) => {
    const r = req as { selectItemId?: number; animType?: number };
    const p = loadPlayer(s.userId);
    const st = p ? stateOf(p) : null;
    const shaped = p && st?.pendingExtra?.length ? takeExtra(p, st.pendingExtra, n(r.selectItemId)) : null;
    if (!p || !st || !shaped || extraAvailable(p) < 1)
      return s.send(2072, { extraAwardNum: p ? extraAvailable(p) : 0 }, { uid: hdr.uid, errcode: 1 });
    const awards = grant(p, shaped.items);
    delete st.pendingExtra;
    st.extraClaimed = (st.extraClaimed ?? 0) + 1;
    savePlayer(p);
    s.send(2072, { extraAwardNum: extraAvailable(p), awards, animType: n(r.animType), itemId: shaped?.dustItemId || n(r.selectItemId) }, { uid: hdr.uid });
  });

  // request2073: no caller in 2.1 and no response handler; acknowledged.
  on(2073, (s, _req, hdr) => s.send(2073, {}, { uid: hdr.uid }));

  on(2070, (s, _req, hdr) => {
    const p = loadPlayer(s.userId);
    if (!p) return s.send(2070, {}, { uid: hdr.uid, errcode: 1 });
    const exp = cheeseOf(p);
    const lv = activeLevel(exp);
    const next = Object.values(table('Cfg_ActiveLevel_Json')).find((r) => n(r.activeLv) === lv + 1);
    const need = next ? n(next.needActiveExp) - exp : 0;
    const price = need * (n(globalStr('cheeseCostMultiply')) || 1);
    const crystals = p.items.find((i) => i.itemid === 120601)?.itemnum ?? 0;
    if (!next || need <= 0 || lv + 1 > (n(globalStr('buyBattlePassLv')) || 50) || crystals < price) {
      return s.send(2070, { active: activeMsg(p) }, { uid: hdr.uid, errcode: 1 });
    }
    const left = addItem(p, 120601, -price);
    addItem(p, ITEM_CHEESE, need);
    savePlayer(p);
    s.send(2070, { active: activeMsg(p), consumeAwards: { originAward: { bagitem: { itemid: 120601, itemnum: price, flashCard: 0 } },
      realAward: { bagitem: { itemid: 120601, itemnum: left, flashCard: 0 } } } }, { uid: hdr.uid });
  });
  // request1609: cheese state poll (lobby "Set" bar, shop): CheeseAward.award = the cheese bag entry (PlayerModel.ParseCheese ->
  // ItemModel.ParseAward), cheeseUpdateTime = now. A missing award would be default-filled with an empty hero (crash).
  on(1609, (s, _req, hdr) => {
    const p = loadPlayer(s.userId);
    const have = p ? cheeseOf(p) : 0;
    s.send(1609, { cheese: { award: { originAward: { bagitem: { itemid: ITEM_CHEESE, itemnum: 0, flashCard: 0 } },
      realAward: { bagitem: { itemid: ITEM_CHEESE, itemnum: have, flashCard: 0 } } }, cheeseUpdateTime: String(Math.floor(Date.now() / 1000)) } },
    { uid: hdr.uid });
  });
  // request1743: buy cheeseBuyNum cheese for cheesePrice crystals (UIShopCheeseItem).
  on(1743, (s, _req, hdr) => {
    const p = loadPlayer(s.userId);
    const num = n(globalStr('cheeseBuyNum')) || 200;
    const price = n(globalStr('cheesePrice')) || 10;
    if (!p || (p.items.find((i) => i.itemid === 120601)?.itemnum ?? 0) < price) return s.send(1743, {}, { uid: hdr.uid, errcode: 1 });
    const left = addItem(p, 120601, -price);
    const [cheese] = grant(p, [{ itemId: ITEM_CHEESE, num }]);
    savePlayer(p);
    s.send(1743, { cost: { originAward: { bagitem: { itemid: 120601, itemnum: price, flashCard: 0 } },
      realAward: { bagitem: { itemid: 120601, itemnum: left, flashCard: 0 } } }, cheese }, { uid: hdr.uid });
  });
  // request2066: take every available reward at once.
  on(2066, (s, _req, hdr) => {
    const p = loadPlayer(s.userId);
    if (!p) return s.send(2066, {}, { uid: hdr.uid, errcode: 1 });
    const awards: Record<string, unknown>[] = [];
    for (const a of activeMsg(p).awards) {
      if (a.receiveState) continue;
      const row = rewardRow(currentSeason(), a.activeLv, a.awardType);
      if (row && n(row.selectAward)) continue; // choices need the player's pick
      awards.push(...(claim(p, a.activeLv, a.awardType)?.awards ?? []));
    }
    savePlayer(p);
    s.send(2066, { active: activeMsg(p), awards }, { uid: hdr.uid });
  });
}
