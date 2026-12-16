//! Ranked mode (revival feature): the mode panel's Standard card is split in two. Both play battleType 5 with the player's saved deck;
//! only a Ranked battle moves the Standard rank. Revival-only messages: 9103 {set 0 query / 1 set, ranked 0|1} -> {ranked},
//! push 9104 {ranked, battleId, crystals} right before every battle result (1444).
use crate::game::on;
use crate::jx::*;
use crate::players::{load_player, save_player};
use serde_json::{json, Value};

/// Queue key for Ranked Standard players (battle.rs keys casual queues by battleType).
pub const RANKED_QUEUE: i64 = -5;

pub fn is_ranked_mode(p: Option<&Value>) -> bool { p.map(|p| p.gb("rankedMode")).unwrap_or(false) }

pub fn register() {
    on(9103, |s, req, hdr| {
        let Some(mut p) = load_player(s.user_id.get()) else { return s.reply(9103, json!({ "ranked": 0 }), hdr) };
        if req.g("set").as_i64() == Some(1) {
            p.put("rankedMode", req.g("ranked").as_i64() == Some(1));
            save_player(&p);
        }
        s.reply(9103, json!({ "ranked": if p.gb("rankedMode") { 1 } else { 0 } }), hdr);
    });
}
