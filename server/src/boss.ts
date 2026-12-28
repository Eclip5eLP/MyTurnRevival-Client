// Boss battles (revival mode, prototype): the player's own deck against one boss that cannot be killed. The fight ends when the
// player's heroes have fallen or after their 10th turn; the score is the damage the boss took (BCell.taken).
// The boss plays a fixed pattern instead of cards it drew, so the fight is the same for everybody and can be learned.
import type { Engine, BTeam } from './battle/engine.ts';

export interface BossDef {
  /** Cfg_ArenaNPC row (content/cfg_patches): the client reads the boss team's name and portrait from it. */
  npc: number;
  /** Event art for the banner, mode card and window (SglPic_Event_Role_* / _Floor_*), and the banner's name colour. */
  role: string;
  floor: string;
  color: string;
  /** Cards to play this turn (skill ids), in order. `turn` counts from 1; `ex`: its energy is full. */
  plan: (turn: number, ex: boolean, e: Engine, t: BTeam) => number[];
  /** It can remove its debuffs (the boss window and the wiki say so): Warlord with his own card, others on CLEANSE_TURNS from `cleanseFrom` on. */
  cleanse?: boolean;
  /** Unix time: before it the boss has no cleanse yet (a week that has begun is not changed). */
  cleanseFrom?: number;
  /** Attack instead of the hero's own (difficulty). */
  attack?: number;
  /** The fight takes place on this battle map (maps.ts), whatever map the player has equipped. */
  map?: number;
}

export const BOSS_HP = 9999;
export const BOSS_TURNS = Number(process.env.MT_BOSS_TURNS) || 10; // (env: local testing)
/** From this turn on its Attack grows by RAGE_STEP of the base every turn. */
export const RAGE_TURN = 6;
export const RAGE_STEP = 0.25;
/** Stun: one hero could otherwise keep the boss from ever moving. Frost (11) was in here until 2026-12-08 (user: it made Frost teams
 *  unplayable; may come back if it is too strong). */
export const BOSS_IMMUNE = [3];

/** Scarlet Mark and Burn grow without end on a boss (2026-12-28: 358 marks, set off by every weapon card). No limit (user decision), but some
 *  bosses clean themselves: the Inventor's Debuff Cleanser as the last card of these turns, so that turn's Weaken still counted. */
const CLEANSER = 102990;
const CLEANSE_TURNS = [4, 8];
/** Whether a boss cleans itself in fights that take place now. */
export const cleanses = (id: string, now = Date.now() / 1000) => !!BOSSES[id].cleanse && now >= (BOSSES[id].cleanseFrom ?? 0);
const cleanser = (id: string, turn: number) => (cleanses(id) && CLEANSE_TURNS.includes(turn) ? [CLEANSER] : []);

const rage = (turn: number) => turn >= RAGE_TURN;
/** The Skill card the player played last (Dark Moon copies it), 0 when there is none he could play. */
function lastSkill(e: Engine, t: BTeam): number {
  const used = e.other(t).usedCards.flat().filter((c) => Number(c.cfg.skill_type) === 2 && !Number(c.cfg.unDirectUse));
  return used.at(-1)?.skillId ?? 0;
}

export const BOSSES: Record<string, BossDef> = {
  // Curses the team; Blood Storm hits the Cursed twice as hard.
  bloodwitch: {
    npc: 990045, role: '10000014', floor: '10000014', color: '#FF8A7A',
    plan: (turn, ex) => {
      const [attack, storm, serve, clash, siphon] = [104510, 104520, 104530, 104540, 104550];
      const cards = ex ? [storm, attack] : turn % 2 ? [serve, attack, attack, clash] : [attack, attack, siphon];
      return rage(turn) ? [...cards, clash] : cards;
    },
  },
  // Weakens, curses with delayed damage, and Corpse Explosion hits more often for every fallen hero.
  soulreaper: {
    npc: 990041, attack: 9, role: '10000009', floor: '10000009', color: '#7CFFD0',
    plan: (turn, ex) => {
      const [attack, scythe, corpse, touch, decay] = [104110, 104120, 104130, 104140, 104150];
      const cards = ex ? [scythe, attack, corpse] : turn % 2 ? [touch, attack, attack, decay] : [attack, attack, corpse, corpse, decay];
      return rage(turn) ? [...cards, corpse, corpse] : cards;
    },
  },
  // Stacks Scarlet Marks and sets them off; her EX brings out her three weapons.
  fallenwings: {
    npc: 990048, attack: 8, role: '10000016', floor: '10000014', color: '#FFA0A0',
    plan: (turn, ex) => {
      const [attack, ragnarok, harvest, tyrfing, judgment] = [104810, 104820, 104830, 104840, 104850];
      const cards = ex ? [ragnarok, 104860, 104870, 104880] : turn % 2 ? [attack, attack, tyrfing, tyrfing, judgment] : [attack, attack, judgment, tyrfing, harvest];
      return rage(turn) ? [...cards, tyrfing] : cards;
    },
  },
  // Answers every attack, steals buffs and plays the player's last Skill card against them.
  darkmoon: {
    npc: 990049, cleanse: true, role: '10000017', floor: '10000008', color: '#D9A6FF',
    plan: (turn, ex, e, t) => {
      const [attack, eclipse, despair, surge] = [104910, 104920, 104930, 104940];
      const copy = lastSkill(e, t);
      const cards = ex ? [eclipse, attack, despair] : turn % 3 === 0 ? [surge, attack, attack, despair] : [attack, attack, despair];
      return [...(copy ? [copy] : []), ...cards, ...(rage(turn) ? [attack] : []), ...cleanser('darkmoon', turn)];
    },
  },
  // Charges up and takes his damage back as Shield.
  warlord: {
    npc: 990038, cleanse: true, attack: 18, role: '10000004', floor: '10000004', color: '#FFD78C',
    plan: (turn, ex) => {
      const [attack, invincible, marks, pinpoint, mobilize] = [103810, 103820, 103830, 103840, 103850];
      const cards = ex ? [invincible, marks, attack, pinpoint] : turn % 2 ? [marks, mobilize, attack, attack, pinpoint] : [pinpoint, pinpoint, attack, attack];
      return rage(turn) ? [...cards, pinpoint] : cards;
    },
  },
  // Builds up energy for Genesis, which hits everyone.
  ironlion: {
    npc: 990033, cleanse: true, cleanseFrom: Date.UTC(2027, 0, 4) / 1000, attack: 11, role: '10000006', floor: '10000003', color: '#FFB45A',
    plan: (turn, ex) => {
      const [attack, genesis, cannon, ray] = [103310, 103320, 103340, 103350];
      const cards = ex ? [genesis, attack, ray] : turn % 2 ? [attack, attack, ray] : [attack, attack, cannon];
      return [...cards, ...(rage(turn) ? [cannon] : []), ...cleanser('ironlion', turn)];
    },
  },
  // Not in the weekly rotation: the Christmas event "Dread Evergreen" (schedule.ts FESTIVE, bossmode.ts). Entangles the team one turn and whips
  // the Entangled (twice as hard) the next. Boss, skin and plan by CrauxZahard.
  evergreen: {
    npc: 990005, attack: 8, role: '10000025', floor: '10000025', color: '#9BE8A0', map: 128004,
    plan: (turn, ex) => {
      const [attack, garden, barrier, coil, vine] = [100510, 100520, 100530, 100540, 100550];
      const cards = ex ? [garden, vine, vine, attack] : turn % 2 ? [coil, coil, vine, attack] : [barrier, vine, vine, attack];
      return rage(turn) ? [...cards, vine] : cards;
    },
  },
};

/** The boss with this Cfg_ArenaNPC row, or ''. */
export const bossOfNpc = (npc: number): string => Object.keys(BOSSES).find((k) => BOSSES[k].npc === npc) ?? '';

/** The boss team for its fight (called on every set-up, also when a battle is restored). */
export function bossTeams(teams: BTeam[], id: string) {
  for (const t of teams) {
    if (!t.isNPC) continue;
    for (const c of t.cells) {
      c.hpBase = c.hpNow = BOSS_HP;
      c.atkBase = BOSSES[id]?.attack ?? c.atkBase;
    }
    t.manaBase = t.manaNow = 10;
    t.drawPerTurn = 0;
    t.temps.set('coinGiven', 1);
  }
  if (!BOSSES[id]) throw new Error(`unknown boss ${id}`);
}
export const bossOpts = (teams: BTeam[]) => {
  const boss = teams.find((t) => t.isNPC)!;
  return { protect: boss.teamid, boss: { team: boss.teamid, turns: BOSS_TURNS, immune: BOSS_IMMUNE, rageTurn: RAGE_TURN, rageStep: RAGE_STEP } };
};

/** The cards of the boss's turn that just began. */
export function bossPlan(e: Engine, t: BTeam, id: string): number[] {
  const c = t.cells[0];
  return BOSSES[id].plan(e.roundIdx + 1, c.anger >= c.angerMax, e, t);
}

/** Damage the boss has taken: the score. */
export const bossScore = (e: Engine): number => e.teams.find((t) => t.isNPC)?.cells.reduce((n, c) => n + c.taken, 0) ?? 0;
