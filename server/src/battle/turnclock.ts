// The turn clock (user decisions 2026-12-07): every card played gives some time back, so long turns (Phantom decks) get done without
// longer turns for everyone; a player who let a whole turn run out without a card gets short turns until they play one.

/** Time a played card (or EX skill) gives back. */
export const CARD_BONUS_MS = 1500;
/** No turn is extended past this, from its start. */
export const TURN_MAX_MS = 120_000;
/** Turn of a player who is away. */
export const AWAY_SECS = 20;
/** The client locks the hand when its own countdown (whole seconds, so up to 2 s early) ends and a new end time does not unlock it:
 *  too late to extend by then. */
export const LATE_MS = 2500;

/** When the turn ends after a card was played at `now`. `began` / `endsAt`: ms; `fullSecs`: the normal turn length;
 *  `wasAway`: it was a short turn and the player is back. Never earlier than before. */
export function extendTurn(now: number, began: number, endsAt: number, fullSecs: number, wasAway: boolean): number {
  if (endsAt - now < LATE_MS) return endsAt;
  const full = fullSecs * 1000;
  const want = (wasAway ? Math.max(endsAt, began + full) : endsAt) + CARD_BONUS_MS;
  return Math.max(endsAt, Math.min(want, now + full, began + Math.max(TURN_MAX_MS, full)));
}
