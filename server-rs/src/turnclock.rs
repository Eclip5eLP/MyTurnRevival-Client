//! The turn clock: every card played gives some time back; a player who let a whole turn run out gets short turns until they play one.
pub const CARD_BONUS_MS: i64 = 1500;
/// No turn is extended past this, from its start.
pub const TURN_MAX_MS: i64 = 120_000;
/// Turn of a player who is away.
pub const AWAY_SECS: i64 = 20;
/// The client locks the hand when its own countdown ends: too late to extend by then.
pub const LATE_MS: i64 = 2500;

/// When the turn ends after a card was played at `now`. Never earlier than before.
pub fn extend_turn(now: i64, began: i64, ends_at: i64, full_secs: i64, was_away: bool) -> i64 {
    if ends_at - now < LATE_MS { return ends_at; }
    let full = full_secs * 1000;
    let want = (if was_away { ends_at.max(began + full) } else { ends_at }) + CARD_BONUS_MS;
    ends_at.max(want.min(now + full).min(began + TURN_MAX_MS.max(full)))
}
