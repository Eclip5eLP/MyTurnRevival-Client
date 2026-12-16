//! Boss battles (revival mode): the player's deck against one boss that cannot be killed. The boss plays a fixed pattern.
use crate::battle_engine::*;
use crate::cfg::row_rc;
use crate::jx::*;
use crate::script::V;

pub struct BossDef { pub npc: i64, pub role: &'static str, pub floor: &'static str, pub color: &'static str, pub attack: Option<f64> }

pub const BOSS_HP: f64 = 9999.0;
pub fn boss_turns() -> i64 { std::env::var("MT_BOSS_TURNS").ok().and_then(|v| v.parse::<i64>().ok()).filter(|x| *x != 0).unwrap_or(10) }
/// From this turn on its Attack grows by RAGE_STEP of the base every turn.
pub const RAGE_TURN: f64 = 6.0;
pub const RAGE_STEP: f64 = 0.25;
/// Stun: one hero could otherwise keep the boss from ever moving.
pub const BOSS_IMMUNE: [i64; 1] = [3];
pub const BOSS_IDS: [&str; 6] = ["bloodwitch", "soulreaper", "fallenwings", "darkmoon", "warlord", "ironlion"];

pub fn boss_def(id: &str) -> Option<BossDef> {
    Some(match id {
        "bloodwitch" => BossDef { npc: 990045, role: "10000014", floor: "10000014", color: "#FF8A7A", attack: None },
        "soulreaper" => BossDef { npc: 990041, role: "10000009", floor: "10000009", color: "#7CFFD0", attack: Some(9.0) },
        "fallenwings" => BossDef { npc: 990048, role: "10000016", floor: "10000014", color: "#FFA0A0", attack: Some(8.0) },
        "darkmoon" => BossDef { npc: 990049, role: "10000017", floor: "10000008", color: "#D9A6FF", attack: None },
        "warlord" => BossDef { npc: 990038, role: "10000004", floor: "10000004", color: "#FFD78C", attack: Some(18.0) },
        "ironlion" => BossDef { npc: 990033, role: "10000003", floor: "10000003", color: "#FFB45A", attack: Some(11.0) },
        _ => return None,
    })
}
/// The boss with this Cfg_ArenaNPC row, or "".
pub fn boss_of_npc(npc: i64) -> &'static str { BOSS_IDS.iter().copied().find(|k| boss_def(k).map(|d| d.npc == npc).unwrap_or(false)).unwrap_or("") }

fn rage(turn: i64) -> bool { turn as f64 >= RAGE_TURN }
/// The Skill card the player played last (Dark Moon copies it), 0 when there is none he could play.
fn last_skill(e: &Engine, t: usize) -> i64 {
    let o = e.other(t);
    let mut last = 0;
    for list in &e.teams_a[o].used_cards {
        for c in list {
            let cfg = row_rc("Cfg_SkillDefine_Json", e.cards[*c].skill_id);
            if cfg.gf("skill_type") == 2.0 && cfg.gf("unDirectUse") == 0.0 { last = e.cards[*c].skill_id; }
        }
    }
    last
}

/// Cards to play this turn (skill ids), in order. `turn` counts from 1; `ex`: its energy is full.
pub fn boss_plan(id: &str, turn: i64, ex: bool, e: &Engine, t: usize) -> Vec<i64> {
    let odd = turn % 2 != 0;
    let mut cards: Vec<i64>;
    match id {
        "bloodwitch" => {
            let (attack, storm, serve, clash, siphon) = (104510, 104520, 104530, 104540, 104550);
            cards = if ex { vec![storm, attack] } else if odd { vec![serve, attack, attack, clash] } else { vec![attack, attack, siphon] };
            if rage(turn) { cards.push(clash); }
        }
        "soulreaper" => {
            let (attack, scythe, corpse, touch, decay) = (104110, 104120, 104130, 104140, 104150);
            cards = if ex { vec![scythe, attack, corpse] } else if odd { vec![touch, attack, attack, decay] } else { vec![attack, attack, corpse, corpse, decay] };
            if rage(turn) { cards.extend([corpse, corpse]); }
        }
        "fallenwings" => {
            let (attack, ragnarok, harvest, tyrfing, judgment) = (104810, 104820, 104830, 104840, 104850);
            cards = if ex { vec![ragnarok, 104860, 104870, 104880] } else if odd { vec![attack, attack, tyrfing, tyrfing, judgment] } else { vec![attack, attack, judgment, tyrfing, harvest] };
            if rage(turn) { cards.push(tyrfing); }
        }
        "darkmoon" => {
            let (attack, eclipse, despair, surge) = (104910, 104920, 104930, 104940);
            let copy = last_skill(e, t);
            let base = if ex { vec![eclipse, attack, despair] } else if turn % 3 == 0 { vec![surge, attack, attack, despair] } else { vec![attack, attack, despair] };
            cards = vec![];
            if copy != 0 { cards.push(copy); }
            cards.extend(base);
            if rage(turn) { cards.push(attack); }
        }
        "warlord" => {
            let (attack, invincible, marks, pinpoint, mobilize) = (103810, 103820, 103830, 103840, 103850);
            cards = if ex { vec![invincible, marks, attack, pinpoint] } else if odd { vec![marks, mobilize, attack, attack, pinpoint] } else { vec![pinpoint, pinpoint, attack, attack] };
            if rage(turn) { cards.push(pinpoint); }
        }
        "ironlion" => {
            let (attack, genesis, cannon, ray) = (103310, 103320, 103340, 103350);
            cards = if ex { vec![genesis, attack, ray] } else if odd { vec![attack, attack, ray] } else { vec![attack, attack, cannon] };
            if rage(turn) { cards.push(cannon); }
        }
        _ => cards = vec![],
    }
    cards
}

/// The boss team for its fight (called on every set-up, also when a battle is restored).
pub fn boss_teams(e: &mut Engine, id: &str) -> Result<(), String> {
    for t in e.teams.clone() {
        if !e.teams_a[t].is_npc { continue; }
        for c in e.teams_a[t].cells.clone() {
            e.cells[c].hp_base = BOSS_HP;
            e.cells[c].hp_now = BOSS_HP;
            if let Some(a) = boss_def(id).and_then(|d| d.attack) { e.cells[c].atk_base = a; }
        }
        let tm = &mut e.teams_a[t];
        tm.mana_base = 10.0;
        tm.mana_now = 10.0;
        tm.draw_per_turn = Some(0);
        tm.temps.insert("coinGiven".into(), V::Num(1.0));
    }
    if boss_def(id).is_none() { return Err(format!("unknown boss {id}")); }
    Ok(())
}
pub fn boss_opts(e: &Engine, immune: Option<Vec<i64>>) -> (String, BossOpts) {
    let boss = e.teams.iter().copied().find(|t| e.teams_a[*t].is_npc).unwrap_or(1);
    let id = e.teams_a[boss].teamid.clone();
    (id.clone(), BossOpts { team: id, turns: boss_turns(), immune: immune.unwrap_or_else(|| BOSS_IMMUNE.to_vec()), rage_turn: RAGE_TURN, rage_step: RAGE_STEP })
}
