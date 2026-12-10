// Draft mode (client: Peak, BattleType 6) per-player state: the current run, the daily free entry, totals. The draft itself
// (matchmaking, pick phase, battle start) is in peak.ts; this module only holds what goes into Protocol.NewPeak, so the login
// Player message (players.ts) can include it without importing the battle code.
//
// A run (ui_lobby_peak_3: "playing until you won 5 or lost 2"): entered for free once a day, or with gold / crystals / a Draft
// Ticket at a reward multiple; NewPeak.currState drives the lobby Start button (MainUIModel.TryGetStartGameParams,
// PeakController.RotationStarButtonFunc): 0 free entry available, 1 must buy (Buy2DialogLayer), 2 run in progress (Start = match,
// request1443 type 6), 3 run over, reward to collect (request1452).
import { globalStr } from './cfg.ts';
import { rankingMsg, PEAK } from './arena.ts';
import type { PlayerRecord } from './players.ts';
import { monthKey } from './util.ts';

export const MAX_WINS = 5;
export const MAX_LOSSES = 2;

export type EntryKind = 'free' | 'gold' | 'crystal' | 'ticket';

export interface PeakRun {
  kind: EntryKind;
  multiple: number;
  /** One entry per finished match: 1 win, 2 loss (NewPeak.battleResult; PeakModel.GetWinNum counts the 1s). */
  results: number[];
  startedAt: number;
}

export interface PeakRecord {
  /** Day key (dayKey) of the last free entry used. */
  freeDay?: string;
  run?: PeakRun;
  accWins: number;
  /** YYYYMM of monthWins. */
  month: string;
  monthWins: number;
  /** Deck of the last won match (NewPeak.lastWinRoles / Equips / Items). */
  lastWin?: { roles: number[]; equips: number[]; items: number[] };
}

export function peakOf(p: PlayerRecord): PeakRecord {
  const r = p as PlayerRecord & { peak?: PeakRecord };
  r.peak ??= { accWins: 0, month: monthKey(), monthWins: 0 };
  if (r.peak.month !== monthKey()) Object.assign(r.peak, { month: monthKey(), monthWins: 0 });
  return r.peak;
}


/** The free entry refreshes daily at duelModeFreeTicketRefreshTime (hour, UTC; 6). */
const refreshHour = () => Number(globalStr('duelModeFreeTicketRefreshTime')) || 0;
export function dayKey(now = Date.now()): string {
  return new Date(now - refreshHour() * 3600_000).toISOString().slice(0, 10);
}
/** Next free-entry refresh (unix seconds). PeakModel.IsPeakUnavailable treats nextRefreshTime < 1 as "mode closed". */
export function nextRefresh(now = Date.now()): number {
  const d = new Date(now - refreshHour() * 3600_000);
  return Math.floor(Date.UTC(d.getUTCFullYear(), d.getUTCMonth(), d.getUTCDate() + 1, refreshHour()) / 1000);
}

export const runOver = (run?: PeakRun) => !!run && (wins(run) >= MAX_WINS || run.results.length - wins(run) >= MAX_LOSSES);
export const wins = (run?: PeakRun) => run?.results.filter((x) => x === 1).length ?? 0;
export const freeAvailable = (p: PlayerRecord) => peakOf(p).freeDay !== dayKey();

export function currState(p: PlayerRecord): number {
  const run = peakOf(p).run;
  if (run) return runOver(run) ? 3 : 2;
  return freeAvailable(p) ? 0 : 1;
}

/** Protocol.NewPeak. */
export function newPeakMsg(p: PlayerRecord) {
  const r = peakOf(p);
  return {
    nextRefreshTime: nextRefresh(),
    freeCount: freeAvailable(p) ? 1 : 0,
    currMultiple: r.run?.multiple ?? 1,
    currState: currState(p),
    battleResult: r.run?.results ?? [],
    lastWinRoles: r.lastWin?.roles ?? [],
    lastWinEquips: r.lastWin?.equips ?? [],
    lastWinItems: r.lastWin?.items ?? [],
    activeRewardCount: 0,
    accWins: r.accWins,
    ranking: rankingMsg(p, PEAK),
    monthTotalWins: r.monthWins,
    turnState: 0,
  };
}
