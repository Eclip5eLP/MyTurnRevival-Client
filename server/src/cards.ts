// Card stars ("the total stars of the ten cards in your deck"): every hero, gear and battle item card collects stars by winning
// with it. Player.cards = {cardId, star, ...WinCount}; ids are the hero id (1100xx), gear id (1099xx) or battle item id
// (CardModel keys, checked in the client: Chef 110021 / Fruit of Life 109909 show their stars).
// A win gives every card of the active deck 1 star, in every mode (the account's Star Road gain, Cfg_ArenaStar winStarChange, is up to
// +10 per win and is not the card's: tasks like "Get 10 cards to 3 stars" show cards grow slowly). Stars never go down. The result screen gets the old value and the gain (GrStar.cardOriginalStars / cardStars).
import type { PlayerRecord } from './players.ts';
import { globalStr, table } from './cfg.ts';

interface CardRec {
  star: number;
  standardWinCount: number;
  rankingWinCount: number;
  /** Profile "Card stats": per Season Pass season (Cfg_ActiveSeason id) [Standard wins, battles, Ranked wins, battles, Draft wins,
   *  battles]; recorded since 2026-11-28 (earlier battles were never counted). */
  seasons?: Record<string, number[]>;
  /** Wins per calendar month ("YYYY-MM", UTC): the card leaderboard's month list (ranking.ts). Since 2026-11-28. */
  months?: Record<string, number>;
}
type Cards = Record<string, CardRec>;

export function cardsOf(p: PlayerRecord): Cards {
  const r = p as PlayerRecord & { cards?: Cards; cardStars?: Record<string, number>; cardStarFix?: number };
  if (!r.cards) {
    r.cards = {};
    for (const [id, star] of Object.entries(r.cardStars ?? {})) r.cards[id] = { star, standardWinCount: 0, rankingWinCount: 0 };
    delete r.cardStars;
  }
  if (!r.cardStarFix) {
    // once: cards had the Star Road gain (up to +10 per Standard win); bring them back to 1 per counted win
    for (const c of Object.values(r.cards)) c.star = Math.min(c.star, c.standardWinCount + c.rankingWinCount);
    r.cardStarFix = 1;
  }
  return r.cards;
}

/** The active deck's card ids (heroes, their gear, battle items). */
export function deckCardIds(p: PlayerRecord): number[] {
  const lineup = p.lineups.find((l) => l.used === 1 && l.itype === 1) ?? p.lineups[0];
  if (!lineup) return [];
  const heroes = lineup.members.map((m) => p.roles.find((r) => r.roleuid === m.roleuid)?.rolecfgid ?? 0);
  const gear = lineup.members.map((m) => m.equipId);
  return [...heroes, ...gear, ...lineup.itemsid].filter(Boolean);
}

/** Apply a battle result to the deck's cards. Returns GrStar maps: before = cardOriginalStars, after = cardStars, which the
 *  client ADDS to the original (UIBattleResultInfoHeroPos shows old + cardStars), so it is the gain, not the new total. */
export function applyCardStars(p: PlayerRecord, battleType: number, won: boolean, starGain: number) {
  const cards = cardsOf(p);
  const before: Record<number, number> = {};
  const after: Record<number, number> = {};
  const cap = Number(globalStr('starUpperLimit')) || 9999999;
  void starGain;
  const gain = won ? 1 : 0;
  for (const id of deckCardIds(p)) {
    const c = (cards[id] ??= { star: 0, standardWinCount: 0, rankingWinCount: 0 });
    before[id] = c.star;
    c.star = Math.min(cap, c.star + gain);
    if (won && battleType === 5) c.standardWinCount++;
    if (won && battleType === 7) c.rankingWinCount++;
    after[id] = c.star - before[id];
  }
  return { before, after };
}

/** Count a finished battle for the Profile's Card stats tab. mode: 0 Standard, 1 Ranked, 2 Draft (the client's
 *  PlayerModel.Profile.GetCardWinRate: 0 sums arena*, 1 ranking/rank*, 2 peak*). ids: the cards that took part. */
export function recordCardBattle(p: PlayerRecord, mode: 0 | 1 | 2, won: boolean, ids: number[], season: number) {
  const cards = cardsOf(p);
  for (const id of new Set(ids.filter(Boolean))) {
    const c = (cards[id] ??= { star: 0, standardWinCount: 0, rankingWinCount: 0 });
    const row = ((c.seasons ??= {})[season] ??= [0, 0, 0, 0, 0, 0]);
    if (won) row[mode * 2]++;
    row[mode * 2 + 1]++;
    if (won) { const m = new Date().toISOString().slice(0, 7); (c.months ??= {})[m] = (c.months[m] ?? 0) + 1; }
  }
}

/** Protocol.Card.battleWinData from the per-season counts. */
function winData(c?: CardRec) {
  return Object.entries(c?.seasons ?? {}).map(([season, r]) => ({ seasonId: Number(season), arenaWinCount: r[0], arenaBattleCount: r[1],
    rankingWinCount: r[2], rankBattleCount: r[3], peakWinCount: r[4], peakBattleCount: r[5] }));
}

/** Player.cards. maxStar = star (stars never go down); the hero details' "Switch view" art unlocks at maxStar >=
 *  illustrationUnlockStars (500, content/cfg_patches; 2.1 had 250), so without it the art never unlocked. */
export function cardsMsg(p: PlayerRecord) {
  return Object.entries(cardsOf(p)).map(([id, c]) => ({ cardId: Number(id), star: c.star, maxStar: c.star,
    standardWinCount: c.standardWinCount, rankingWinCount: c.rankingWinCount }));
}

/** Profile (response1608.cards): every card the player owns with its cardType (3 hero, 5 gear, 6 battle item, the Cfg_Item
 *  types) plus its stars and wins. PlayerModel.Profile.GetOwnCardNum counts the entries of type 3/5/6 for the Overview's
 *  "Cards owned"; without cardType (and with only the cards that had won) it said 0. */
export function profileCardsMsg(p: PlayerRecord) {
  const cards = cardsOf(p);
  const out = new Map<number, Record<string, unknown>>();
  const add = (id: number, type: number) => {
    if (!id || out.has(id)) return;
    const c = cards[id];
    out.set(id, { cardId: id, cardType: type, star: c?.star ?? 0, maxStar: c?.star ?? 0, standardWinCount: c?.standardWinCount ?? 0,
      rankingWinCount: c?.rankingWinCount ?? 0, battleWinData: winData(c) });
  };
  for (const r of p.roles) add(r.rolecfgid, 3);
  for (const e of p.equips) add(e.equipId, 5);
  for (const i of p.items) if (i.itemnum > 0 && Number(table('Cfg_Item_Json')[i.itemid]?.itemType) === 6) add(i.itemid, 6);
  for (const [id, c] of Object.entries(cards)) if (!out.has(Number(id))) out.set(Number(id), { cardId: Number(id), cardType: 0,
    star: c.star, maxStar: c.star, standardWinCount: c.standardWinCount, rankingWinCount: c.rankingWinCount, battleWinData: winData(c) });
  return [...out.values()];
}

export const cardStar = (p: PlayerRecord, id: number) => cardsOf(p)[id]?.star ?? 0;
