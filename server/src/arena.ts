// Standard / Ranked progression.
//   Stars (Standard only, Star Road = Protocol.NewArena): Cfg_ArenaStar brackets give winStarChange / loseStarChange by current
//     stars; Star Road level = highest Cfg_ArenaStarTotal row with totalStar <= stars; reached tiers can be claimed (1446/1447).
//   Rank points (Protocol.Ranking: Player.standard for mode 5, Player.ranking for mode 7 = BattleType.Ranking): Cfg_Rank rows of
//     that mode. A win gives winPoint (+winStreakPoint from the 2nd win in a row); a loss takes failPoint, but never below the
//     current tier's floor when that tier has rankProtect. The tier (Ranking.rank, 1 = OAK .. 15 = GALAXY) is the highest row with
//     totalPoint <= score.
//   Seasons are calendar months: on the first result/login of a new month the finished season is settled (its tier's
//     Cfg_RankReward award becomes claimable through request1449) and the score starts over.
import { table, globalStr } from './cfg.ts';
import type { PlayerRecord } from './players.ts';
import { resolveAward, selectOption, grant, itemRecords, shapeDust, mustPick, type ItemGrant } from './awards.ts';

// NAMES vs the modes players see (Standard / Ranked / Draft):
//   STANDARD (5) = battle type 5 and the Cfg_Rank mods-5 ladder. Both the "Standard" (casual, rank unchanged) and the "Ranked"
//                  mode cards play type 5; only Ranked moves this ladder (rankedmode.ts). Its Rank chest is the main lobby's.
//   RANKED (7)   = the client's BattleType.Ranking, which in 2.1 IS the "Draft mode" card (mods-7 ladder, Draft lobby's Rank
//                  chest). Kept under the client's name.
//   PEAK (6)     = BattleType.Peak, the old run format (not on the mode panel).
export const STANDARD = 5;
export const seasonKeyNow = () => { const d = new Date(); return `${d.getUTCFullYear()}${String(d.getUTCMonth() + 1).padStart(2, '0')}`; };
export const RANKED = 7;
export const PEAK = 6;

/**
 * Draft (BattleType.Peak) rank tiers. Cfg_Rank has no mods-6 rows in any client build, so they are built from the mode's rules
 * text (UI_Lobby_PVP_PeakRank_InfoContent): 15 tiers; tiers 1-5 need 5 wins points each, 6-10 need 6, 11-14 need 7; a win is
 * +1 point, +1 more on a win streak in tiers 1-10; a loss is -1 except in tiers 1-5 ("novice protection"); tiers 6-10 never
 * drop to the tier below.
 */
const PEAK_ROWS = (() => {
  const rows: Record<string, unknown>[] = [];
  let total = 0;
  for (let rank = 1; rank <= 15; rank++) {
    rows.push({ id: 300 + rank, mods: PEAK, rank, totalPoint: total, winPoint: 1, failPoint: rank <= 5 ? 0 : 1,
      winStreakPoint: rank <= 10 ? 1 : 0, rankProtect: rank > 5 && rank <= 10 ? 1 : 0 });
    total += rank <= 5 ? 5 : rank <= 10 ? 6 : 7;
  }
  return rows;
})();

export interface RankRecord {
  score: number;
  rank: number;
  maxScore: number;
  streak: number;
  winBattleCount: number;
  /** Season key YYYYMM. */
  season: string;
  lastMonthScore: number;
  /** Season key of lastMonthScore (set at the rollover since 2026-12-01; older records: the month before `season`). */
  lastSeason?: string;
  /** Best points of lastSeason (since 2026-12-21; older records only have its final score). */
  lastMonthMax?: number;
  /** Settled season reward waiting for request1449: Cfg_RankReward lookup (mods, rankId row id, month). */
  pendingReward?: { rankId: number; month: number };
  /** Ranking.monthRewardSt: 0 none, 1 available, 2 received. */
  monthRewardSt: number;
  /** Rank Chest rows (Cfg_RankReward ids) taken this season. */
  chest?: number[];
  /** All-time best points (kept across seasons; the profile's "Highest" rank). Records from before 2026-12-18 start from what
   *  was still known then (profileArenaRecords adds last season's and the archived final scores). */
  best?: number;
}

export interface ArenaRecord {
  stars: number;
  starLv: number;
  winBattleCount: number;
  /** Star Road rewards taken (Cfg_ArenaStarTotal.awardCode). */
  claimed?: number[];
  modes?: Record<string, RankRecord>;
  // pre-season fields of the first version (migrated into modes['5'])
  score?: number;
  rank?: number;
  maxScore?: number;
  streak?: number;
}

const seasonKey = (d = new Date()) => `${d.getUTCFullYear()}${String(d.getUTCMonth() + 1).padStart(2, '0')}`;

export function arenaOf(p: PlayerRecord): ArenaRecord {
  const r = p as PlayerRecord & { arena?: ArenaRecord };
  r.arena ??= { stars: 0, starLv: 1, winBattleCount: 0 };
  return r.arena;
}

function rankRows(mode: number) {
  if (mode === PEAK) return PEAK_ROWS;
  return Object.values(table('Cfg_Rank_Json')).filter((r) => Number(r.mods) === mode).sort((a, b) => Number(a.totalPoint) - Number(b.totalPoint));
}

function tierRow(mode: number, score: number) {
  const rows = rankRows(mode);
  let row = rows[0];
  for (const r of rows) if (Number(r.totalPoint) <= score) row = r;
  return row;
}

/** The player's record for a rank mode, with the month rollover applied. */
export function rankOf(p: PlayerRecord, mode: number): RankRecord {
  const a = arenaOf(p);
  a.modes ??= {};
  let rec = a.modes[mode];
  if (!rec) {
    rec = { score: 0, rank: 1, maxScore: 0, streak: 0, winBattleCount: 0, season: seasonKey(), lastMonthScore: 0, monthRewardSt: 0 };
    if (mode === STANDARD && a.score !== undefined) Object.assign(rec, { score: a.score, maxScore: a.maxScore ?? 0, streak: a.streak ?? 0 });
    delete a.score; delete a.rank; delete a.maxScore; delete a.streak;
    rec.rank = Number(tierRow(mode, rec.score)?.rank) || 1;
    a.modes[mode] = rec;
  }
  const now = seasonKey();
  if (rec.season !== now) {
    const prevMonth = Number(rec.season.slice(4));
    if (rec.score > 0 || rec.winBattleCount > 0) {
      rec.pendingReward = { rankId: Number(tierRow(mode, rec.score)?.id), month: prevMonth };
      rec.monthRewardSt = 1;
    }
    rec.lastMonthScore = rec.score;
    rec.lastMonthMax = Math.max(rec.maxScore, rec.score);
    rec.lastSeason = rec.season; // which season lastMonthScore is (ranking.ts season archive)
    rec.best = Math.max(rec.best ?? 0, rec.maxScore, rec.score);
    Object.assign(rec, { score: 0, rank: 1, streak: 0, maxScore: 0, season: now, chest: [] });
  }
  rec.rank = Number(tierRow(mode, rec.score)?.rank) || 1;
  return rec;
}

/** Extra win points: whoever reached rank 11 last month (the tiers with Cfg_Rank.extraPoint) gets them until rank 11 is reached again. */
function comebackPoint(mode: number, rec: RankRecord): number {
  const y = Number(rec.season.slice(0, 4)), m = Number(rec.season.slice(4));
  if (rec.lastSeason && rec.lastSeason !== seasonKey(new Date(Date.UTC(y, m - 2, 1)))) return 0; // did not play last month
  if (Number(tierRow(mode, rec.maxScore)?.extraPoint)) return 0;
  return Number(tierRow(mode, rec.lastMonthMax ?? rec.lastMonthScore)?.extraPoint) || 0;
}

/** Apply a battle result. Returns the star change (Standard; for GrStar.stars). A Standard battle moves the Standard rank
 *  (Cfg_Rank mods 5) only when it was played as Ranked (rankedmode.ts); Star Road stars change either way. */
export function applyResult(p: PlayerRecord, battleType: number, won: boolean, ranked = false): number {
  let starDelta = 0;
  const a = arenaOf(p);
  if (battleType === STANDARD) {
    const bracket = Object.values(table('Cfg_ArenaStar_Json')).find((r) => Number(r.lowerLimit) <= a.stars && a.stars <= Number(r.upperLimit));
    starDelta = Number(won ? bracket?.winStarChange : bracket?.loseStarChange) || 0;
    a.stars = Math.max(0, a.stars + starDelta);
    let lv = 1;
    for (const r of Object.values(table('Cfg_ArenaStarTotal_Json'))) if (Number(r.totalStar) <= a.stars) lv = Math.max(lv, Number(r.lv));
    a.starLv = lv;
    if (won) a.winBattleCount++;
  }
  if (battleType !== STANDARD && battleType !== RANKED && battleType !== PEAK) return starDelta;
  if (battleType === STANDARD && !ranked) return starDelta; // casual Standard
  const rec = rankOf(p, battleType);
  const row = tierRow(battleType, rec.score);
  if (won) {
    rec.winBattleCount++;
    rec.score += comebackPoint(battleType, rec);
    rec.streak = Math.max(1, rec.streak + 1);
    rec.score += Number(row?.winPoint) || 0;
    if (rec.streak >= 2) rec.score += Number(row?.winStreakPoint) || 0;
  } else {
    rec.streak = 0;
    const floor = Number(row?.rankProtect) ? Number(row?.totalPoint) || 0 : 0;
    rec.score = Math.max(floor, rec.score - (Number(row?.failPoint) || 0));
  }
  rec.maxScore = Math.max(rec.maxScore, rec.score);
  rec.best = Math.max(rec.best ?? 0, rec.score);
  rec.rank = Number(tierRow(battleType, rec.score)?.rank) || 1;
  return starDelta;
}

/** Ranked mode needs Cfg_GlobalConfig rankModeUnlock stars. */
export function rankedUnlocked(p: PlayerRecord): boolean {
  return arenaOf(p).stars >= (Number(globalStr('rankModeUnlock')) || 0);
}

/** Star Road tiers reached so far (Cfg_ArenaStarTotal rows with a reward and totalStar <= stars). */
function reachedTiers(a: ArenaRecord) {
  return Object.values(table('Cfg_ArenaStarTotal_Json'))
    .filter((r) => Number(r.totalStar) > 0 && Number(r.totalStar) <= a.stars && (Number(r.commonAward) || Number(r.selectAward)))
    .sort((x, y) => Number(x.totalStar) - Number(y.totalStar));
}

/** Protocol.NewArena. rewards = reached tiers as ArenaReward{star, receiveState 0 available / 1 received, awardCode}; the client
 *  matches them to its Star Road list by awardCode (NewArena.RefreshStarRewards). */
export function newArenaMsg(p: PlayerRecord) {
  const a = arenaOf(p);
  const rewards = reachedTiers(a).map((r) => ({
    star: Number(r.totalStar), receiveState: a.claimed?.includes(Number(r.awardCode)) ? 1 : 0, items: [], awardCode: Number(r.awardCode),
  }));
  return { stars: a.stars, rewards, firstWinSt: 0, matchHistory: [], winBattleCount: a.winBattleCount, firstWinNextRefreshTime: 0,
    starLv: a.starLv };
}

const nextMonthStart = () => {
  const d = new Date();
  return Math.floor(Date.UTC(d.getUTCFullYear(), d.getUTCMonth() + 1, 1) / 1000);
};

/** Protocol.Ranking for a mode (Player.standard = 5, Player.ranking = 7). */
export function rankingMsg(p: PlayerRecord, mode: number) {
  const r = rankOf(p, mode);
  // seasonRewards: Rank Chest rows already taken; the client marks a row Received when an entry's index is its Cfg_RankReward id
  // (NewArenaController.RefreshRewardStatus), otherwise Available when the tier of maxScore reaches the row's tier.
  // A taken tier is reported under the same tier's row of the neighbouring months as well: the client shows the rows of its own
  // (local) month, which differs from the server's UTC season around midnight on the 1st (rankChestRow).
  const seasonRewards = (r.chest ?? []).flatMap((id) => sameTierRows(id)).map((id) => ({ index: id, itemId: 0, itemNum: 0, receive: 1,
    awardid: Number(table('Cfg_RankReward_Json')[id]?.award) || 0, awardSelectId: 0 }));
  return { score: r.score, rank: r.rank, month: `${r.season.slice(0, 4)}-${r.season.slice(4)}`, weekWinBc: 0, weekRewardSt: 0, seasonRewards, nextSeasonEndTime: nextMonthStart(),
    lastWeekScore: 0, maxScore: r.maxScore, maxWeekScore: 0, winBattleCount: r.winBattleCount, monthRewardSt: r.monthRewardSt,
    lastMonthScore: r.lastMonthScore, extraRate: 0, freeTimes: 0, totalTimes: 0 };
}
/**
 * Protocol.ArenaRecord list for the profile (response1608 rankRecords / standardRecords / peakRecords): this season first.
 * UIProfileInfoView.InitPVPInfo reads entry 0 of each list unchecked, so a list must never be empty.
 * The profile labels these "Highest ... rank": segment / score are the all-time best, not the current rank (the port shows the
 * points under the rank name). `archived` = the player's best final score in the saved past-season boards (ranking.ts), for
 * the seasons before `best` was kept.
 */
export function profileArenaRecords(p: PlayerRecord, mode: number, archived = 0) {
  const r = rankOf(p, mode);
  const best = Math.max(r.best ?? 0, r.maxScore, r.score, r.lastMonthScore ?? 0, archived);
  return [{ score: best, segment: Number(tierRow(mode, best)?.rank) || 1, winBattleCount: r.winBattleCount, maxWinningStreak: r.streak,
    month: `${r.season.slice(0, 4)}-${r.season.slice(4)}` }];
}

/**
 * Claim a Star Road tier (request1446 module 1 / request1447 with a choice). `param` is the tier's star count or awardCode.
 * Gives commonAward (Cfg_Award) plus, for choice tiers, the picked Cfg_SelectAward option.
 */
export function claimStarReward(p: PlayerRecord, param: number, pick = 0): { awards: Record<string, unknown>[]; items: ItemGrant[]; dustItemId: number } | null {
  const a = arenaOf(p);
  const row = reachedTiers(a).find((r) => Number(r.totalStar) === param || Number(r.awardCode) === param);
  if (!row || a.claimed?.includes(Number(row.awardCode))) return null;
  let items = resolveAward(Number(row.commonAward));
  let dustItemId = 0;
  const sel = Number(row.selectAward);
  if (sel) {
    const opt = pick ? selectOption(sel, pick, p) : null;
    if (!opt) return null; // a choice tier needs a valid pick (1447)
    items.push(opt);
  } else if (pick) {
    const shaped = shapeDust(p, items, pick); // a Madust tier / choice box: the picked hero's copies or option (awards.ts)
    if (!shaped) return null;
    ({ items, dustItemId } = shaped);
  } else if (items.some(mustPick)) return null; // a choice box / Madust needs the pick
  a.claimed = [...(a.claimed ?? []), Number(row.awardCode)];
  return { awards: grant(p, items), items, dustItemId };
}

/**
 * Rank Chest (request1449 module 2, id = Cfg_RankReward id): a reward row of the current month for the mode, available once the
 * season's best tier (maxScore) reaches the row's tier (rankId -> Cfg_Rank.rank). Once per season.
 */
export function claimRankChest(p: PlayerRecord, mode: number, id: number): Record<string, unknown>[] | null {
  const rec = rankOf(p, mode);
  const row = rankChestRow(mode, Number(rec.season.slice(4)), id);
  if (!row || rec.chest?.includes(Number(row.id))) return null;
  id = Number(row.id);
  const need = Number(table('Cfg_Rank_Json')[Number(row.rankId)]?.rank) || 99;
  const best = Number(tierRow(mode, rec.maxScore)?.rank) || 1;
  if (best < need) return null;
  rec.chest = [...(rec.chest ?? []), id];
  return grant(p, resolveAward(Number(row.award)));
}

/**
 * The Cfg_RankReward row of the season month for a claimed row id. The client picks the rows of its local month (the chest showed
 * "Rank resets in 0 days" with December's rows while the server's UTC season was still November, and every claim failed with
 * "Unknown error"), so a row of another month counts as the same tier (rankId) of the season month.
 */
function rankChestRow(mode: number, month: number, id: number) {
  const row = table('Cfg_RankReward_Json')[id];
  if (!row || Number(row.mods) !== mode) return undefined;
  if (Number(row.month) === month) return row;
  return Object.values(table('Cfg_RankReward_Json')).find((x) => Number(x.mods) === mode && Number(x.month) === month
    && Number(x.rankId) === Number(row.rankId));
}

/** A Rank Chest row id and the same tier's rows of the months before and after (12 wraps to 1). */
function sameTierRows(id: number): number[] {
  const row = table('Cfg_RankReward_Json')[id];
  if (!row) return [id];
  const m = Number(row.month);
  const near = new Set([m === 1 ? 12 : m - 1, m === 12 ? 1 : m + 1]);
  return [id, ...Object.values(table('Cfg_RankReward_Json')).filter((x) => Number(x.mods) === Number(row.mods)
    && Number(x.rankId) === Number(row.rankId) && near.has(Number(x.month))).map((x) => Number(x.id))];
}

/** Claim the settled season reward of a mode (request1449). */
export function claimSeasonReward(p: PlayerRecord, mode: number): Record<string, unknown>[] | null {
  const rec = rankOf(p, mode);
  if (rec.monthRewardSt !== 1 || !rec.pendingReward) return null;
  const row = Object.values(table('Cfg_RankReward_Json')).find((x) => Number(x.mods) === mode && Number(x.rankId) === rec.pendingReward!.rankId
    && Number(x.month) === rec.pendingReward!.month);
  rec.monthRewardSt = 2;
  rec.pendingReward = undefined;
  return row ? grant(p, resolveAward(Number(row.award))) : [];
}

export { itemRecords };
