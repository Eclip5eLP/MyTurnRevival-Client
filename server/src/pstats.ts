// Profile statistics (the Profile layer's Career, Recent and Battle log tabs). Stored on the save as PlayerRecord.pstats.
// No imports from the game modules (players.ts uses it for "gold earned"), only types.
//
// Career (UIProfileCareerDataView; labels from UI_MainProfile_Tips46-99):
//   battleStats: onlineTime (minutes, shown as h/m), oneLiveWinCount (wins with one hero standing), allLiveWinCount (wins with all
//     four standing), maxWinningStreak, killRoles (heroes defeated), useAces (EX skills), useCards (cards played), magic (mana
//     spent), damage, shield, heal.
//   collectionStats: gold / diamond (crystals) / rainbow (Fantasy Plumes) earned, callCount (summons).
//   socialStats: friendBattle/pwdBattle/tweetBattle WinCount and LockCount (= matches spectated), tweetLikes / tweetReplys
//     (received on own Circle posts), cardSwapCount, cardReplyLikes (likes on own card comments), giveLikes (likes given).
// Recent (UIProfileRecentBattleRecord): careerData.battleData, the last 20 battles {battleType, isWin, damage, shield, heal}.
// Battle log (UIProfileBattleRecordView): response1608.records, Protocol.BattleRecord {ty, tvid, time, winnerId, lineups}; tvid is
//   the battle id, replayable while data/battles/tv keeps it (7 days).
import type { PlayerRecord } from './players.ts';

export const RECENT_MAX = 20;

export interface RecentBattle { battleType: number; isWin: boolean; damage: number; shield: number; heal: number }
export interface LogLineup { userId: number; nickName: string; roleIds: number[]; equipIds: number[]; itemIds: number[]; avatar: string; skins: number[];
  /** Since 2026-12-08; older entries get it from the replay (battle.ts tvLooks). */
  heroTalents?: { heroId: number; talentId: number }[] }
export interface LogEntry { ty: number; tvid: string; time: number; winnerId: number; lineups: LogLineup[] }

export interface PStats {
  minutes: number;
  oneLive: number; allLive: number; streak: number; maxStreak: number;
  kills: number; ex: number; cards: number; mana: number; dam: number; obs: number; heal: number;
  gold: number; crystals: number; plumes: number;
  friendWin: number; friendWatch: number; pwdWin: number; pwdWatch: number; tweetWin: number; tweetWatch: number;
  likesGiven: number;
  recent: RecentBattle[];
  log: LogEntry[];
}

export function pstatsOf(p: PlayerRecord): PStats {
  const r = p as PlayerRecord & { pstats?: Partial<PStats> };
  const d: PStats = { minutes: 0, oneLive: 0, allLive: 0, streak: 0, maxStreak: 0, kills: 0, ex: 0, cards: 0, mana: 0, dam: 0, obs: 0,
    heal: 0, gold: 0, crystals: 0, plumes: 0, friendWin: 0, friendWatch: 0, pwdWin: 0, pwdWatch: 0, tweetWin: 0, tweetWatch: 0,
    likesGiven: 0, recent: [], log: [] };
  r.pstats = { ...d, ...(r.pstats ?? {}) };
  return r.pstats as PStats;
}

/** Whether the player fought `userId` in one of their last battles ("like your opponent after a battle"). */
export const metInBattle = (p: PlayerRecord, userId: number) => pstatsOf(p).log.some((l) => l.lineups.some((x) => x.userId === userId));

const ITEM_GOLD = 120600, ITEM_CRYSTAL = 120601, ITEM_PLUME = 120607;
/** Count an item gain for "Gold / Crystals / Fantasy Plumes earned" (players.ts addItem). */
export function noteGain(p: PlayerRecord, itemid: number, n: number) {
  if (n <= 0) return;
  const st = pstatsOf(p);
  if (itemid === ITEM_GOLD) st.gold += n;
  else if (itemid === ITEM_CRYSTAL) st.crystals += n;
  else if (itemid === ITEM_PLUME) st.plumes += n;
}

export const PWD_TYPES = new Set([12, 13, 14, 17]);
export const FRIEND_TYPES = new Set([3, 10, 11, 16]);
