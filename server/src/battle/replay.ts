// Battle persistence by replay. The engine is deterministic apart from its seeded RNG (Engine.rngState), so a battle is stored as
// how it was set up plus every state-changing call into the engine, each with the RNG state it started from. Restoring = building
// the same teams, a new Engine with the same seed, the same start sequence, then applying the actions in order.
// battle.ts records live battles to server/data/battles/<battleId>.json and restores unfinished ones at startup.
import type { Engine, BTeam, BCard } from './engine.ts';

export type Act =
  | { op: 'finishInit'; t: number; discard: string[]; rng?: number }
  | { op: 'startFight'; rng?: number }
  | { op: 'useCard'; t: number; uid: string; target: string; rng?: number }
  | { op: 'endTurn'; t: number; rng?: number }
  | { op: 'choose'; t: number; uids: string[]; rng?: number }
  | { op: 'surrender'; t: number; rng?: number }
  | { op: 'bossHand'; t: number; skills: number[]; rng?: number };

/** What the mulligan phase needs to apply a finishInit: each team's offered opening hand. */
export interface InitState {
  inits?: Map<BTeam, BCard[]>;
}

/**
 * Apply one action to the engine. Live play and replay both go through here, so they cannot drift apart.
 * Returns useCard's error code (0 = ok) where there is one.
 */
export function applyAct(e: Engine, st: InitState, a: Act): number {
  const team = (i: number) => e.teams[i];
  switch (a.op) {
    case 'finishInit': {
      const t = team(a.t);
      const init = st.inits?.get(t);
      if (init) e.finishInit(t, init, a.discard);
      return 0;
    }
    case 'startFight':
      e.emitInitSwaps();
      e.giveCoin();
      e.startTurn(e.teams[0]);
      return 0;
    case 'useCard':
      return Number(e.useCard(team(a.t), a.uid, a.target)) || 0;
    case 'endTurn':
      e.endTurn(team(a.t));
      return 0;
    case 'choose':
      e.choose(team(a.t), a.uids);
      return 0;
    case 'bossHand':
      e.bossHand(team(a.t), a.skills);
      return 0;
    case 'surrender':
      e.over = e.other(team(a.t));
      return 0;
  }
}

/** A compact digest of the battle state (tests: live vs replayed). */
export function digest(e: Engine): string {
  return JSON.stringify({
    round: e.roundIdx, turn: e.turnTeam.teamid, over: e.over?.teamid ?? null, rng: e.rngState,
    teams: e.teams.map((t) => ({
      mana: t.manaNow, lib: t.cardsLib.map((c) => c.uid), hand: t.cardsNow.map((c) => c.uid),
      cells: t.cells.map((c) => [c.hpNow, c.anger, c.states.map((s) => `${s.cfgId}x${s.nowStack}`)]),
    })),
  });
}
