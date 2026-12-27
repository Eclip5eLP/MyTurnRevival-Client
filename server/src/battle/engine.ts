// Battle engine: the runtime model the config scripts (script.ts) operate on, plus turn flow and client events.
//
// Almost all game rules are config scripts: deck building (effect 1001 via state 1 "createCardsLib"), mana growth (1018),
// state durations (1037/1038), shields (1030), deaths (1010), card effects (Cfg_SkillDefine.inst_effect -> Cfg_SkillEffect
// rows). The engine provides: objects (team/cell/card/state), the ~80 builtins, state stacking, trigger dispatch, the damage
// pipeline and the turn loop. Semantics reconstructed from how the scripts use them and from the client; see
// docs/BATTLE_ENGINE.md for what is known, guessed and missing.
import { currentCfg, type Cfg } from '../cfg.ts';
import { log } from '../log.ts';
import { Scope, exec, num, symName, isSym, truthy, ScriptAbort, type Builtin, type Value } from './script.ts';

// ------------------------------------------------------------------------------------------------ model
export interface StateEntry {
  key: string;
  value: number;
  perStack: boolean;
}
/** Cfg_KeyWord 150007 Frost: cards with it deal Frost damage (doubled while the target has the Frost state's LE113). */
const KEYWORD_FROST = 150007;
const STATE_SHIELD = 19;
const STATE_CHARGE = 56;
const STATE_CHARGE_OFF = 225;
/** States put on an enemy whose trigger scripts are written from the installer's side: 5 forced Taunt (1078 looks for the Warlord's
 *  talent among liveAtkCells, where 1079, for an own Taunt, uses liveDefCells), 104152 / 104153 Death's Triumph (passes the Curse of
 *  Decay on among liveDefCells, the bearer included). Run from the bearer's side, the curse jumped to the Soul Reaper's own team. */
const INSTALLER_SIDE = new Set([5, 104152, 104153]);

export class BState {
  readonly kind = 4;
  temps = new Map<string, Value>();
  seq: StateEntry[] = [];
  /** The card-kind stages of the card that installed it ([0, ...kinds], else [0]): a delayed hit or heal it carries is received at
   *  those stages when it lands (delayDamage / delayHeal). */
  originStages: number[] = [0];
  /** Who installed it last (cell id, or team id for items): a delayed hit or heal it carries counts for them on the result screen.
   *  Unlike `installer` (the first installer, which decides the side some triggers run from) it follows the latest stack. */
  originBy = '';
  disable = 0;
  constructor(
    public uid: string,
    public cfgId: number,
    public cfg: Record<string, any>,
    public owner: Obj,
    public installer: string,
    public nowStack: number,
    public nowDuration: number,
  ) {}
}
export class BCard {
  readonly kind = 3;
  states: BState[] = [];
  temps = new Map<string, Value>();
  level = 1;
  /** A "Choose" option (skill_type 7) played by the card that offered it (useCard in its afterChooseEffect): the option is part of
   *  that card, so the card's bonus states count for it too (cardSum), in the option's own stages (_0, _7). Crusader Emblem's state 46
   *  sits on the played Skill card and carries LE35_7 for its options (cfg patch 1065003): Healing Spray's heal, Ground Elixir's
   *  Shield got no +50% (live report 2026-12-12). */
  parent: BCard | null = null;
  constructor(public uid: string, public skillId: number, public team: BTeam, public ownerCell: BCell | null) {}
  get cfg(): Record<string, any> {
    return this.team.cfg.table('Cfg_SkillDefine_Json')[this.skillId] ?? {};
  }
}
export class BCell {
  readonly kind = 2;
  states: BState[] = [];
  temps = new Map<string, Value>();
  usedItems: number[] = [];
  lastDamage = 0;
  hurt = 0;
  /** All damage taken except from its own cards (boss battles' score). */
  taken = 0;
  /** Battle statistics for the result screen (BattleShowLog dam/heal/obs). */
  stats = { dam: 0, heal: 0, obs: 0 };
  /** Level of the hero's gear (Cfg_EquipLvUp id = equipId * 100 + level). */
  equipLv = 1;
  /** Flash card (card frame) the owner put on this hero (BRole.flashCard). */
  flashCard = 0;
  constructor(
    public team: BTeam,
    public cellid: string,
    public pos: number,
    public heroId: number,
    public lv: number,
    public hpBase: number,
    public hpNow: number,
    public atkBase: number,
    public anger: number,
    public angerMax: number,
    public skin: number,
    public roleuid: string,
    public initItems: number[],
    public talent: number,
  ) {}
}
export class BTeam {
  readonly kind = 1;
  states: BState[] = [];
  temps = new Map<string, Value>();
  cells: BCell[] = [];
  cardsLib: BCard[] = [];
  cardsNow: BCard[] = [];
  usedCards: BCard[][] = [[]];
  bigskills: BCard[] = [];
  initItems: number[] = [];
  usedItems: number[] = [];
  /** Damage/heal/shield with no hero as source (battle items): the result screen's last show-log entry per team. */
  itemStats = { dam: 0, heal: 0, obs: 0 };
  /** Cards drawn at turn start; unset = Cfg_GlobalConfig drawCardNumPerTurn (tutorial levels: Cfg_NewerLevel *HandNumInit). */
  drawPerTurn?: number;
  /** Cards drawn on the team's first turn instead of the usual amount (tutorial levels: Cfg_NewerLevel *HandNumInit). */
  firstDraw?: number;
  manaBase = 3;
  manaNow = 3;
  /** Mana spent on cards this battle (event tasks, Profile > Career). */
  manaSpent = 0;
  /** Cards played and EX skills used this battle (Profile > Career). */
  cardsPlayed = 0;
  exUsed = 0;
  createCount = 0;
  selectLib1: BCard[] = [];
  selectLib2: BCard[] = [];
  lastCardsGot: BCard[] = [];
  /** The card data the battle is played with: the version current when its teams were set up (cfg.ts withCfg). */
  readonly cfg = currentCfg();
  constructor(public teamid: string, public isNPC: boolean, public nickname: string, public triggerevent = 0) {}
}
export type Obj = BTeam | BCell | BCard | BState;

const isTeam = (v: Value): v is BTeam => v instanceof BTeam;
const isCell = (v: Value): v is BCell => v instanceof BCell;
const isCard = (v: Value): v is BCard => v instanceof BCard;
const isState = (v: Value): v is BState => v instanceof BState;
const seq = (v: Value): Value[] => (Array.isArray(v) ? v : v === undefined || v === null || isSym(v) ? [] : [v]);
const live = (c: BCell) => c.hpNow > 0;

// ------------------------------------------------------------------------------------------------ events
/** One server event (google.protobuf.Any payload as a plain object; encoded in battle.ts). */
export interface Ev {
  type: string;
  body: Record<string, unknown>;
}

interface Ctx {
  atkTeam: BTeam;
  atkCell: BCell | null;
  nowSkill: BCard | null;
  nowState: BState | null;
  skillTarget: BCell | null;
  effRow: number; // current Cfg_SkillEffect row id (client looks up hitFx etc. by it)
}

const SKILLTYPE_ATTACK = 1;
/** A card's types: skill_type, plus skill_type_extra when set ("also counts as an Attack card": Divine Verdict 104240/1,
 *  100340/1, 100660, 101850, 102250/1, 102340, 104260/1, 104640/1, 108240, 120740, 120840 are skills (2/4) with extra 1). */
export const cardTypes = (cfg: Record<string, unknown>): number[] => {
  const st = num(cfg.skill_type), extra = num(cfg.skill_type_extra);
  return extra && extra !== st ? [st, extra] : [st];
};

/** Revival rule: a battle still running after this many rounds (both sides had their turn) ends with no winner, and both
 *  players get a loss. The 2.1 game had no cap (only fatigue from `tiredRound`), so stalled battles never ended. */
export const ROUND_CAP = Number(process.env.MT_ROUND_CAP) || 50;
/** `Engine.over` for a battle that ended without a winner (round cap): every team lost. */
export const NO_WINNER = new BTeam('', true, '');

/**
 * Shield script rows that scale their Shield themselves: they read Deathmatch (stateFilter(..., stateId, EQ, 6)) and install the
 * final value (1020005, Astral Empowerment 103951: x addSum, x (1 - 0.5 x stacks), at least 1; Shield Device 109944, Rebirth
 * Feather 109953 and Timescape Case 109964 rows; 2492001). Every other shield row passes the base value and expects the modifiers
 * on install (Engine.shieldGiven).
 */
const selfScaled = new WeakMap<Cfg, Set<number>>();
function selfScaledShieldRows(cfg: Cfg): Set<number> {
  const hit = selfScaled.get(cfg);
  if (hit) return hit;
  const rows = new Set<number>();
  for (const r of Object.values(cfg.table('Cfg_SkillEffect_Json')) as Record<string, unknown>[]) {
    const code = String(r.para3 ?? '').replace(/\/\/[^\n]*/g, '').replace(/\s+/g, '');
    if (code.includes('LE18') && code.includes('stateId,EQ,6)')) rows.add(Number(r.id));
  }
  selfScaled.set(cfg, rows);
  return rows;
}

/**
 * The client plays what happens outside a card (a Choose pick, turn-start effects) per show package, and loses track when another
 * package starts inside it (FightModel.BeginDamage / EndDamage share one IsSingleDamagePerform flag): the outer one is never
 * finished and every later event waits for it, i.e. the battle freezes (live report 2026-12-07: Healing Spray's damage set off a gear). So
 * inside such a package no other is announced; its events simply belong to the outer one.
 */
export function flatPackages(evs: Ev[]): Ev[] {
  const cards = new Set<unknown>(); // cards being played (SkillStart..SkillEnd): packages of these may nest
  const inner = new Set<unknown>();
  let single: unknown = null;
  return evs.filter((ev) => {
    if (ev.type === 'SkillStartFragment') cards.add(ev.body.skuid);
    else if (ev.type === 'SkillEndFragment') cards.delete(ev.body.skuid);
    else if (ev.type === 'ShowPkgStartFragment') {
      if (single !== null) {
        inner.add(ev.body.uid);
        return false;
      }
      if (!cards.has(ev.body.skillid)) single = ev.body.uid;
    } else if (ev.type === 'ShowPkgEndFragment') {
      if (inner.delete(ev.body.uid)) return false;
      if (ev.body.uid === single) single = null;
    }
    return true;
  });
}

/** Entangle: "stacks up to 3" (skillState_desc_7). */
const STACKED_TURNS_MAX = 3;

export class Engine {
  teams: BTeam[];
  roundIdx = 0;
  turnTeam: BTeam;
  over: BTeam | null = null; // winner (NO_WINNER: ended at the round cap, everyone lost)
  events: Ev[] = [];
  private uidSeq = 1;
  private pkgSeq = 1;
  private ctx: Ctx;
  private midDamage = 0;
  /** Heroes whose death is final (after the getDeadlyHurt saves) and not revived since: their states stop triggering. */
  readonly fallen = new Set<BCell>();
  private depth = 0;
  readonly builtins: Record<string, Builtin>;

  /** Seeded RNG (mulberry32) so a battle can be rebuilt by replaying its actions (battle/replay.ts). */
  rngState: number;
  random(): number {
    let t = (this.rngState = (this.rngState + 0x6d2b79f5) | 0);
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  }

  constructor(public battleId: string, teams: BTeam[], public opts: { levelId?: number; btlModel?: string; isGuide?: boolean; seed?: number; roundTime?: number; protect?: string; aiEase?: number;
    /** The AI plays cards however few it has left (evalFor). */
    aiPlaysAll?: boolean;
    /** Boss battle (boss.ts): the boss's team, the player's turns, states it can't get, its growing Attack. */
    boss?: { team: string; turns: number; immune: number[]; rageTurn: number; rageStep: number };
    /** Replays of battles from before 2026-12-17: the scripts' "DEF" stages counted as EX / derived-skill bonuses (stageSet). */
    defStages?: boolean } = {}) {
    this.rngState = opts.seed ?? Math.floor(Math.random() * 0x7fffffff);
    this.teams = teams;
    this.turnTeam = teams[0];
    this.ctx = { atkTeam: teams[0], atkCell: null, nowSkill: null, nowState: null, skillTarget: null, effRow: 0 };
    this.builtins = this.makeBuiltins();
  }

  private get cfg(): Cfg {
    return this.teams[0].cfg;
  }
  uid(prefix: string) {
    return `${prefix}${this.uidSeq++}`;
  }
  other(t: BTeam) {
    return this.teams[0] === t ? this.teams[1] : this.teams[0];
  }
  teamOf(o: Obj): BTeam {
    if (isTeam(o)) return o;
    if (isCell(o)) return o.team;
    if (isCard(o)) return o.team;
    return this.teamOf(o.owner);
  }
  emit(type: string, body: Record<string, unknown>) {
    this.events.push({ type, body });
  }
  takeEvents(): Ev[] {
    this.syncLib();
    const e = flatPackages(this.events);
    this.events = [];
    return e;
  }

  // ---------------------------------------------------------------------------------------------- derived attributes
  /** Sum of a modifier key over an object's enabled states (+ its team's states for cells, as the client does). */
  stateSum(o: Obj, key: string): number {
    let s = 0;
    const lists: BState[][] = [this.statesOf(o)];
    if (isCell(o)) lists.push(o.team.states);
    for (const list of lists)
      for (const st of list) {
        if (st.disable) continue;
        for (const e of st.seq) if (e.key === key) s += e.perStack ? e.value * st.nowStack : e.value;
      }
    return s;
  }
  stateMulti(o: Obj, key: string): number {
    let m = 1;
    for (const st of this.statesOf(o)) {
      if (st.disable) continue;
      for (const e of st.seq) if (e.key === key) m *= 1 + (e.perStack ? e.value * st.nowStack : e.value);
    }
    return m;
  }
  /** Attack and max HP as the client works them out (PvpNCardController.GetAtkValueAdd / GetMaxHpValueAdd -> valueAddFunc):
   *  floor(base x (1 + percent) + flat), at least 1. LE1 / LE3 are the percent buffs, LE2 / LE4 the flat ones. The client adds
   *  these to the base it gets in BCell (atk / hpmax), so BCell carries the bases: sending these totals counted every buff twice
   *  (Squire's "Max HP +30" talent showed 136/166). */
  atkNow(c: BCell) {
    return Math.max(1, Math.floor(c.atkBase * (1 + this.stateSum(c, 'LE1')) + this.stateSum(c, 'LE2')));
  }
  hpMax(c: BCell) {
    return Math.max(1, Math.floor(c.hpBase * (1 + this.stateSum(c, 'LE3')) + this.stateSum(c, 'LE4')));
  }
  manaMax(t: BTeam) {
    const lim = num(this.cfg.globalStr('manaMaxLimit')) || 10;
    return Math.max(0, Math.min(lim, t.manaBase + Math.round(this.stateSum(t, 'LE30'))));
  }
  /** cardsNowMaxNum (10) + LE33. LE33 sits on the team or on a hero: Lunar Essence (gear 109938, "Hand size +2") puts it on the
   *  hero wearing it (disabled while Entangled), so living heroes' states count too. */
  handLimit(t: BTeam) {
    let add = this.stateSum(t, 'LE33');
    for (const c of t.cells) if (live(c)) add += this.stateSum(c, 'LE33') - this.stateSum(t, 'LE33');
    return (num(this.cfg.globalStr('cardsNowMaxNum')) || 10) + Math.round(add);
  }
  /**
   * A card's cost, computed exactly as the client shows it (PvpCardBuffController.ResetCardPower): the base cost plus, from the
   * card's hero, its team and the card itself, LE13_0 + LE13_<skill_type> (cost changes: Chant 23, Sage Notes 109948, 1066 _2/_4,
   * 905 _8) and LE14_0 + LE14_<skill_type> (Fatigue 28/29, installed on the HERO by the scripts), rounded up, at least 0. The
   * client applies them to every card type, so the server does too: what the card shows is what it costs.
   * (Fatigue used to be read from the card and the team only, so a fatigued hero's cards showed +1 and cost nothing extra,
   * live report 2026-12-01.)
   */
  cardMp(c: BCard) {
    const st = num(c.cfg.skill_type);
    const holders: Obj[] = [c, c.ownerCell ?? c.team]; // a cell's stateSum includes its team's states
    let mod = 0;
    for (const o of holders) {
      for (const key of ['LE13', 'LE14']) mod += this.stateSum(o, `${key}_0`) + (st ? this.stateSum(o, `${key}_${st}`) : 0);
    }
    return Math.max(0, Math.ceil(num(c.cfg.mp) + mod));
  }
  statesOf(o: Obj): BState[] {
    return isState(o) ? [] : o.states;
  }
  setStates(o: Obj, list: BState[]) {
    if (isState(o)) return;
    const before = new Set(o.states);
    const after = new Set(list);
    // the list first, then the events: emitState syncs the hero's Shield from its states (syncShield), and with the old list
    // still in place a Shield that ran out (the duration tick removes it here) was never sent as 0, so the bar stayed white
    o.states = list.filter(isState);
    for (const st of before) if (!after.has(st)) this.emitState(2, st);
    for (const st of after) if (!before.has(st)) this.emitState(1, st);
  }

  // ---------------------------------------------------------------------------------------------- client views
  bCard(c: BCard, ty: number) {
    return {
      cardid: c.skillId,
      // the BASE cost: the client keeps it as Card.ServerPower and adds the card's / hero's / team's cost states itself
      // (PvpCardBuffController.ResetCardPower). Sending the reduced cost counted every LE13 twice: a Vault Key gear at 3-1 showed
      // 1, could be dropped with 1 Mana and was refused (live 2026-11-30).
      mp: num(c.cfg.mp),
      uid: c.uid,
      ty,
      cellid: c.ownerCell?.cellid ?? '',
      level: c.level,
      revol: 0,
      states: c.states.map((s) => this.bStateMsg(s)),
    };
  }
  bStateMsg(s: BState) {
    return {
      uid: s.uid,
      installer: s.installer,
      owner: this.ownerId(s.owner),
      statecfgid: s.cfgId,
      nowstack: s.nowStack,
      nowDuration: s.nowDuration,
      disable: s.disable,
      seqtype: s.seq.map((e) => e.key),
      seqvalue: s.seq.map((e) => e.value), // raw per-stack value: the client multiplies by the stack itself
    };
  }
  ownerId(o: Obj): string {
    if (isTeam(o)) return o.teamid;
    if (isCell(o)) return o.cellid;
    if (isCard(o)) return o.uid;
    return o.uid;
  }
  /** Current HP never above Max HP: a lowered Max HP (Thunder Fist's talent "All In", Max HP -30, a Max HP buff running out)
   *  takes current HP down with it. The hero showed 106/76 (live report 2026-12-06). During start() no event: the team data
   *  sent with the battle carries the value. */
  private starting = false;
  clampHp(o: Obj) {
    const cells = isCell(o) ? [o] : isTeam(o) ? o.cells : [];
    for (const c of cells) {
      if (c.hpNow <= 0) continue;
      const max = this.hpMax(c);
      if (c.hpNow <= max) continue;
      const d = max - c.hpNow;
      c.hpNow = max;
      if (!this.starting) this.emitAttr(1, c, max, d, { skeffcfgid: 0 });
    }
  }
  emitState(ty: 1 | 2 | 3, s: BState) {
    this.emitStateEvent(ty, s);
    // every add / stack change / removal of a Max HP modifier comes through here, after the owner's list is final
    if (s.seq.some((e) => e.key === 'LE3' || e.key === 'LE4')) this.clampHp(s.owner);
  }
  private emitStateEvent(ty: 1 | 2 | 3, s: BState) {
    const c = this.ctx;
    this.emit('StateEvent', {
      ty,
      stateUid: s.uid,
      installid: s.installer,
      ownerid: this.ownerId(s.owner),
      statecfgid: s.cfgId,
      stacknum: s.nowStack,
      skillid: c.nowSkill?.uid ?? '',
      skcfgid: c.nowSkill?.skillId ?? 0,
      duration: s.nowDuration,
      skeffcfgid: this.pkgEffRow(),
      disable: s.disable,
      seqtype: s.seq.map((e) => e.key),
      seqvalue: s.seq.map((e) => e.value), // raw per-stack value: the client multiplies by the stack itself
    });
    if (isCell(s.owner)) this.syncShield(s.owner);
  }
  /** Shield (LE18 of the hero's states) last sent per hero. */
  private shownShield = new Map<BCell, number>();
  /**
   * AttributeEvent ty 4 (FrameEvent Shield) when a hero's Shield changes: the client redraws the white Shield part of the HP bar
   * only on HP / Shield events (PvpControlUILayer.UpdateHpEvent -> HeroBarHp.SetShielProgress), so a Shield gained without an HP
   * change stayed invisible until the next hit or heal (live report: "the HP bar sometimes doesn't turn white"). The change is
   * shown in the white Shield font.
   */
  private syncShield(c: BCell) {
    let v = 0;
    for (const st of c.states) {
      if (st.disable) continue;
      for (const e of st.seq) if (e.key === 'LE18') v += e.perStack ? e.value * st.nowStack : e.value;
    }
    v = Math.max(0, Math.round(v));
    const before = this.shownShield.get(c) ?? 0;
    if (v === before) return;
    this.shownShield.set(c, v);
    this.emitAttr(4, c, v, v - before, { skeffcfgid: 0 }); // no effect row: see addAnger(noFx)
  }
  /** Effect row ids of the open show packages (ShowPkgStart..End), innermost last. */
  openPkgs: number[] = [];
  /** skeffcfgid for State/Attribute events: the client's SkillEffectPerform (one per open package) warns "EffectCfgId not
   *  matched" when an event names another row, e.g. a trigger effect firing inside the package; it applies the event anyway. */
  pkgEffRow(): number {
    return this.openPkgs.at(-1) ?? this.ctx.effRow;
  }
  /** Heroes the running effect row has sent an event with its hit effect for (showHitFx). */
  private fxShown = new Set<BCell>();
  /** AttributeEvent: ty 0-5 (client maps it through a 6-entry table to FrameEvent: 1 HP, 2 MP, 3 Rage, 4 Shield, 5 hit effect only); fvalue = new value, fvalueshow = delta shown. */
  emitAttr(ty: number, def: BCell | null, fvalue: number, show: number, extra: Record<string, unknown> = {}) {
    const c = this.ctx;
    if (def && extra.skeffcfgid !== 0) this.fxShown.add(def);
    this.emit('AttributeEvent', {
      ty,
      skillid: c.nowSkill?.uid ?? '',
      skcfgid: c.nowSkill?.skillId ?? 0,
      skeffcfgid: this.pkgEffRow(),
      atkcell: c.atkCell?.cellid ?? '',
      defcell: def?.cellid ?? '',
      crit: 0,
      fvalue,
      fvalueshow: show,
      showtype: 0,
      subsequence: 0,
      zhengdong: 0,
      // the number's font (HurtValueNormal.GetStateFontIndex): a state containing "A" = Hurt (red), "B" = Heal (green), none of
      // A-D = Shield (white). Always '' made every number white.
      strshowtype: ty === 1 && show < 0 ? 'A' : ty === 1 && show > 0 ? 'B' : '',
      showInstaller: '',
      ...extra,
    });
  }
  emitMp(t: BTeam) {
    this.emit('ResumeMPEvent', { teamid: t.teamid, mp: t.manaNow });
    if (this.inSkillPerform) this.emitTeamMp(t);
    else this.mpShown.set(t, t.manaNow);
  }
  /** Mana as a team attribute inside a card's perform (AttributeEvent ty 2 = FrameEvent MP, defcell = team id). The client applies
   *  ResumeMPEvent only to the player's own team (FightController.OnMsgResumeMPEvent checks IsMyTeam); the opponent's mana
   *  display is updated from these (SkillEffectPerformStep.DoPlay -> TeamAttribuData -> RoleEvent.UpdateMp). */
  inSkillPerform = false;
  private mpShown = new Map<BTeam, number>();
  emitTeamMp(t: BTeam, change?: number) {
    const before = change !== undefined ? t.manaNow - change : this.mpShown.get(t) ?? t.manaNow;
    this.mpShown.set(t, t.manaNow);
    const c = this.ctx;
    this.emit('AttributeEvent', { ty: 2, skillid: c.nowSkill?.uid ?? '', skcfgid: c.nowSkill?.skillId ?? 0, skeffcfgid: this.pkgEffRow(),
      atkcell: c.atkCell?.cellid ?? '', defcell: t.teamid, crit: 0, fvalue: t.manaNow, fvalueshow: t.manaNow - before, showtype: 0,
      subsequence: 0, zhengdong: 0, strshowtype: '', showInstaller: '' });
  }
  /**
   * CardLibEvent: the library count and its cards. The client's "Cards left in the draw pile" view (deck counter tap) is filled
   * only from these cards (FightController.OnMsgCardLibEventRsp -> Role.OnCardLibraryChanged); they were always sent empty, so
   * the view stayed empty (live report 2026-12-02). Sorted by card id, so the draw order stays hidden; the opponent's copy keeps
   * only the count (battle.ts maskFor).
   */
  emitLib(t: BTeam) {
    this.libSent.set(t, this.libKey(t));
    this.emit('CardLibEvent', { teamid: t.teamid, num: t.cardsLib.length, ty: 0, cards: this.libCards(t) });
  }
  /** The library each team's last CardLibEvent showed (its card uids). */
  private libSent = new Map<BTeam, string>();
  private libKey = (t: BTeam) => t.cardsLib.map((c) => c.uid).sort().join();
  /**
   * Scripts change the library themselves (setTeamAttr cardsLib: War Stomp, Guru Scroll, Tactical Pack, Tracking Shot, revives, a new
   * turn's removed cards ...) and said nothing to the client: the draw pile's number and list stayed old until the next draw (live
   * report 2026-12-16). Whatever changed it, the events of an action now end with the library as it is. Off until the opening hands
   * are done (emitInitSwaps).
   */
  private libLive = false;
  private syncLib() {
    if (!this.libLive || this.over) return;
    for (const t of this.teams) if (this.libSent.get(t) !== this.libKey(t)) this.emitLib(t);
  }
  /** The library as BCards for the client, sorted by card id (not in draw order). */
  libCards(t: BTeam) {
    return [...t.cardsLib].sort((a, b) => a.skillId - b.skillId || (a.uid < b.uid ? -1 : 1)).map((c) => this.bCard(c, 8));
  }
  /** Hand changes: CardGroupEvent with BCard.ty = CardEventType (1 NewCard, 2 RemoveCard, 9 CardOverflow ...). */
  emitCards(t: BTeam, cards: BCard[], ty: number) {
    if (!cards.length) return;
    this.emit('CardGroupEvent', { teamid: t.teamid, skuid: this.ctx.nowSkill?.uid ?? '', cards: cards.map((c) => this.bCard(c, ty)) });
  }
  setHand(t: BTeam, list: BCard[]) {
    // A card id the client does not know NREs in PvpCardModel.ParseCardData (scripts sometimes createCard() with an unset
    // variable = 0): never put such cards in a hand.
    const bad = list.filter((c) => !this.cfg.table('Cfg_SkillDefine_Json')[c.skillId]);
    if (bad.length) {
      log.warn(`battle ${this.battleId}: dropping unknown card ids ${bad.map((c) => c.skillId).join(',')} (effect row ${this.ctx.effRow})`);
      list = list.filter((c) => !bad.includes(c));
    }
    const before = new Set(t.cardsNow);
    // Hand limit (cardsNowMaxNum 10 + LE33) for every way into the hand, not only draws: cards that scripts create or return
    // to a full hand burn like overflowing draws (CardOverflow). Cards already in the hand are never removed by this.
    const over = list.length - Math.max(this.handLimit(t), t.cardsNow.filter((c) => list.includes(c)).length);
    let burned: BCard[] = [];
    if (over > 0) {
      burned = list.filter((c) => !before.has(c)).slice(-over);
      list = list.filter((c) => !burned.includes(c));
    }
    const after = new Set(list);
    const removed = t.cardsNow.filter((c) => !after.has(c));
    const added = list.filter((c) => !before.has(c));
    t.cardsNow = [...list];
    this.emitCards(t, removed, 2);
    this.emitCards(t, added, 1);
    this.emitCards(t, burned, 9);
    if (added.length) {
      t.lastCardsGot = added;
      this.fire('getCard', [t]);
    }
  }

  // ---------------------------------------------------------------------------------------------- scripts
  private withCtx<T>(patch: Partial<Ctx>, f: () => T): T {
    const saved = this.ctx;
    this.ctx = { ...saved, ...patch };
    try {
      return f();
    } finally {
      this.ctx = saved;
    }
  }

  /** Run all Cfg_SkillEffect rows of an effect id in one shared scope. */
  runEffect(effectId: number, patch: Partial<Ctx> = {}, vars: Record<string, Value> = {}): Scope | null {
    if (!effectId) return null;
    const rows = effectRows(this.cfg, effectId);
    if (!rows.length) return null;
    if (this.depth > 40) throw new ScriptAbort(`effect nesting too deep at ${effectId}`);
    const scope = new Scope(this.builtins);
    for (const [k, v] of Object.entries(vars)) scope.set(k, v);
    this.depth++;
    try {
      this.withCtx(patch, () => {
        for (const r of rows) {
          this.ctx.effRow = r.id;
          const shown = this.fxShown;
          this.fxShown = new Set();
          try {
            // para1 (target), para2 (values), para3 (body), in that order: Holy Bolts' (104440/104441) target block uses a
            // scratch `a=0` and its value block sets a=1.2; values first made every bolt deal atk x 0. No row needs para2 first.
            exec(r.para1, scope);
            exec(r.para2, scope);
            exec(r.para3, scope);
          } catch (e) {
            if (e instanceof ScriptAbort) throw e;
            log.warn(`battle ${this.battleId}: effect row ${r.id}: ${(e as Error).message}`);
          } finally {
            this.fxShown = shown;
          }
          if (this.over) break;
        }
      });
    } finally {
      this.depth--;
    }
    return scope;
  }

  /** Evaluate a standalone script (AI weight/target) for a card. */
  evalFor(src: string, card: BCard): Value {
    // The 2.1 AI eases off against a weakened opponent ("难度降低", difficulty lowered; not in the 2020 build): a card's weight
    // drops to 0 once the opposing team's average HP is below a threshold (attack cards 25%, skill cards / EX 50%, a few 35% /
    // 75%, battle items 75%). opts.aiEase scales every threshold (1 = as shipped; 0 = never eases off: every battle but the tutorial, battle.ts).
    const ease = this.opts.aiEase;
    if (ease !== undefined && ease !== 1) src = src.replace(/totalHpRate(\s*)<(\s*)(\d+)/g, (_m, a, b, v) => `totalHpRate${a}<${b}${Math.floor(Number(v) * ease)}`);
    // 274 cards also weigh 0 while the hand is at most aiCardNumLeft (4) cards: the AI ended most turns with cards it could pay for.
    if (this.opts.aiPlaysAll) src = src.replace(/getGlobalConfig\(\s*aiCardNumLeft\s*\)/g, '0');
    const scope = new Scope(this.builtins);
    return this.withCtx({ atkTeam: card.team, atkCell: card.ownerCell, nowSkill: card, nowState: null, effRow: 0 }, () => {
      try {
        exec(src, scope);
      } catch (e) {
        log.warn(`battle ${this.battleId}: AI script for ${card.skillId}: ${(e as Error).message}`);
      }
      return scope.get('result');
    });
  }

  // ---------------------------------------------------------------------------------------------- states & triggers
  addState(owner: Obj, cfgId: number, stacks: number, entries: StateEntry[] = []): BState | null {
    const cfg = this.cfg.table('Cfg_SkillState_Json')[cfgId];
    if (!cfg || isState(owner)) return null;
    // A dead hero takes no state that death clears (dead_clear: Fire, Frost, Stun, the "take damage at turn end" curses, ...).
    // Killing skills apply their debuff after the hit to the same targets (damageCal, then addState), so it landed on the corpse
    // after onDeadly had cleared it and came back with a revive: delayed damage hit the revived hero, Frozen / Stun stayed on
    // (live report 2026-12-05). Heroes still in their getDeadlyHurt saves (dying) can take states as before.
    if (isCell(owner) && !live(owner) && !this.dying.has(owner) && num(cfg.dead_clear)) return null;
    if (this.opts.boss?.immune.includes(cfgId) && isCell(owner) && owner.team.teamid === this.opts.boss.team) return null;
    const limit = num(cfg.stack_limit);
    const existing = owner.states.find((s) => s.cfgId === cfgId);
    const installer = this.ctx.atkCell?.cellid ?? this.ctx.atkTeam.teamid;
    // A replacing state (stack_effet 3) whose values are all 0 is no state: Fire carries the damage the hit dealt
    // (addState(t, 15, 1, LEX, last(damage))), and a fully shielded hit must neither leave "Fire 0" behind nor touch the Fire the
    // target already has (it used to clear it).
    if (num(cfg.stack_effet) === 3 && entries.length && entries.every((e) => e.value <= 0)) return existing ?? null;
    // stack_effet 3 (Burn, Shield, Delayed Energy, Counters, ... 35 states) ADDS the new values to the existing state: Burn
    // stacks, and the shield scripts (903) cap what they add by "limit - current shield", i.e. they expect the sum.
    if (existing && num(cfg.stack_effet) === 3 && entries.length) {
      for (const e of entries) {
        const old = existing.seq.find((x) => x.key === e.key && x.perStack === e.perStack);
        if (old) old.value += e.value;
        else existing.seq.push(e);
      }
      existing.nowDuration = Math.max(existing.nowDuration, num(cfg.duration));
      existing.originStages = this.castStages();
      existing.originBy = installer;
      const shield = entries.find((e) => e.key === 'LE18');
      if (shield) this.creditFor(owner).obs += Math.max(0, shield.value);
      this.emitState(3, existing);
      return existing;
    }
    // stack_effet 1 (Entangle 7, the only one): its stacks are the turns left. The scripts read nowDuration as the stacks and stop
    // at 3, the client shows it as the number. (It used to stay at 1 turn however often it was applied.)
    if (existing && num(cfg.stack_effet) === 1) {
      existing.nowDuration = Math.min(STACKED_TURNS_MAX, existing.nowDuration + stacks * num(cfg.duration));
      this.emitState(3, existing);
      return existing;
    }
    if (existing && num(cfg.stack_effet) !== 3) {
      const before = existing.nowStack;
      existing.nowStack = limit > 0 ? Math.min(limit, existing.nowStack + stacks) : existing.nowStack + stacks;
      if (existing.nowStack <= 0 && before > 0) { // stacks taken away down to none: the state ends
        this.setStates(owner, owner.states.filter((x) => x !== existing));
        return null;
      }
      existing.nowDuration = Math.max(existing.nowDuration, num(cfg.duration));
      for (const e of entries) {
        const old = existing.seq.find((x) => x.key === e.key && !x.perStack);
        if (old) old.value = e.value;
        else existing.seq.push(e);
      }
      if (existing.nowStack !== before || entries.length) this.emitState(3, existing);
      return existing;
    }
    if (existing) owner.states = owner.states.filter((s) => s !== existing);
    const st = new BState(this.uid('s'), cfgId, cfg, owner, installer, limit > 0 ? Math.min(limit, stacks) : stacks, num(cfg.duration));
    st.seq.push(...entries);
    st.originStages = this.castStages();
    st.originBy = installer;
    const shield = entries.find((e) => e.key === 'LE18');
    if (shield) this.creditFor(owner).obs += Math.max(0, shield.value);
    st.temps.set('trigLeft', num(cfg.trig_times));
    // Thunder Fist's talent "Attack cards ... are no longer affected by Charge" (state 225): its scripts switch Charge off after the
    // hero's own cards only, so Charge from an ally or an item still counted for the next attack.
    if (cfgId === STATE_CHARGE && isCell(owner) && owner.states.some((x) => x.cfgId === STATE_CHARGE_OFF)) st.disable = 1;
    owner.states = [...owner.states, st].sort((a, b) => num(a.cfg.priority) - num(b.cfg.priority));
    // dur_effect registers the state's lasting modifiers (lastingEffect(...)) when it is installed.
    if (num(cfg.dur_effect)) this.runEffect(num(cfg.dur_effect), { nowState: st, atkTeam: this.teamOf(owner), atkCell: isCell(owner) ? owner : this.ctx.atkCell });
    if (existing) this.emitState(2, existing);
    this.emitState(1, st);
    return st;
  }

  /** Fire a trigger on the states of the given objects (and, for teams, their cells and hand cards when deep). */
  /** `by` (skill-use triggers): the hero whose card is being played. A state worn by a hero (gear, buffs) reacts only to that
   *  hero's own cards (Reflux Glove: energy when *its* hero uses an EX); team and card states react to every card. */
  fire(trigger: string, objs: Obj[], opts: { deep?: boolean; skillType?: number | number[]; by?: BCell | null } = {}) {
    const found: BState[] = [];
    for (const o of objs) {
      if (isState(o)) continue;
      found.push(...o.states);
      if (opts.deep && isTeam(o)) {
        for (const c of o.cells) found.push(...c.states);
        for (const c of o.cardsNow) found.push(...c.states);
      }
    }
    found.sort((a, b) => num(a.cfg.priority) - num(b.cfg.priority));
    for (const st of found) {
      if (this.over) return;
      if (st.disable) continue;
      const owner = st.owner;
      if (!isState(owner) && !owner.states.includes(st)) continue; // removed meanwhile
      if ('by' in opts && isCell(owner) && owner !== opts.by) continue;
      // A fallen hero's states stop working, except the few flagged ownerDeadValid (revive 4, death 9, 207 "revive at turn start",
      // gear 109917/109928/109941/109974). "Fallen" starts once death is final, so the "about to die" saves (getDeadlyHurt: 2, 5,
      // 206, 234, 104153, not flagged) still fire at 0 HP.
      if (isCell(owner) && this.fallen.has(owner) && !num(st.cfg.ownerDeadValid)) continue;
      const trig = String(st.cfg.trigger ?? '');
      const match = trig.split(';').some((t) => {
        const [name, param = '0'] = t.split(':');
        if (name !== trigger) return false;
        if (opts.skillType !== undefined && param !== '0') {
          const want = param.split('_').map(Number);
          return (Array.isArray(opts.skillType) ? opts.skillType : [opts.skillType]).some((x) => want.includes(x));
        }
        return true;
      });
      if (!match) continue;
      const eff = num(st.cfg.trig_effect);
      if (!eff) continue;
      const team = INSTALLER_SIDE.has(st.cfgId) ? this.other(this.teamOf(st)) : this.teamOf(st);
      this.emit('TriggerStartFragment', { trigger });
      this.runEffect(eff, { nowState: st, atkTeam: team, atkCell: isCell(owner) ? owner : this.ctx.atkCell });
      this.emit('TriggerEndFragment', { trigger });
    }
  }

  // ---------------------------------------------------------------------------------------------- damage / heal
  /**
   * The modifier stages of a heal / delayed heal: for the played card's own effect (its hero heals) only the general one (_0) and
   * the card's types (cardTypes), as damage() does; otherwise the stage letters as given. Multiplying every stage made Rune Pupil
   * (109915: +50% heal as LE9_2, LE9_4 and LE9_7) count three times on any heal: the Nurse's EX delayed heal 15 became
   * 15 x 1.5^3 = 51 (live report 2026-12-01).
   */
  ownStages(flags: string): number[] {
    const atk = this.ctx.atkCell;
    const card = this.ctx.nowSkill && atk && this.ctx.nowSkill.ownerCell === atk ? this.ctx.nowSkill : null;
    if (flags.trim() === 'NONE') return [];
    if (card) return [0, ...cardTypes(card.cfg).filter((t) => t > 0)];
    return this.freeStages(flags);
  }
  /** Stages of a hit or heal that is not the played card's own (gear, statuses, items): 'all' is the general one. Read as all nine, every
   *  card kind's bonus multiplied in, e.g. Fruit of Life's heal took Rune Pupil's three and Infinite Helmet's EX one (2026-12-26). */
  private freeStages(flags: string): number[] {
    const s = this.stageSet(flags);
    return s.length === 9 ? [0] : s;
  }
  /** A card's bonus states, with those of the card that played it (BCard.parent). */
  private cardSum(card: BCard, key: string): number {
    return this.stateSum(card, key) + (card.parent ? this.stateSum(card.parent, key) : 0);
  }
  /**
   * A Shield as it is installed (addState(target, 19, 1, LE18, value) in the ~70 shield scripts). The scripts pass the base
   * value and expect the modifiers to be applied on install: they cap by "limit - current shield" and, over the cap, pass
   * delta / addSum (addSum = their product of the LE31 / LE32 factors). The client shows it the same way
   * (PvpNCardController.GetShieldBuffValue: (1 + LE31_0)(1 + LE31_type)(1 + LE35_0)(1 + LE35_type), each at least 0, and the card
   * text rounds down when that is below 1). They were never applied: Deathmatch (state 6, LE31_0 -0.5 per stack) left Shields
   * at full strength, and Rune Pupil / Curse / Crusader's Crest did not change them either.
   * Stages: the playing card's own ([0, ...its types]), else the general one only. Caster: LE31 / LE35 (the hero and the card);
   * receiver: LE32 (Curse 104651: "Healing and Shield received -50%").
   */
  /** The card-kind stages of what is being played: [0, ...the card's kinds] (items count as gear, 8), else [0]. */
  castStages(): number[] {
    const card = this.ctx.nowSkill;
    if (!card || (card.ownerCell && card.ownerCell !== this.ctx.atkCell)) return [0];
    const kinds = cardTypes(card.cfg).map((t) => (t === 9 ? 8 : t)).filter((t) => t > 0 && t <= 8);
    return [0, ...new Set(kinds)];
  }
  /**
   * One side of a hit, heal or Shield, worked out the way damage() / heal() do it, for scripts that need the number before it lands:
   * a delayed hit stored when the card is played, a value the script builds on. Every script that used to multiply getStateSum(...,
   * LE5_n) & co. itself calls this instead (judgeDamage / judgeTaken / judgeHealing / judgeReceived; docs/MODIFIER_AUDIT.md): those
   * read the hero only, so a bonus on the card (Crusader Emblem's LE35, the "treated as attack" LE5 / LE34) never counted, e.g.
   * Meteor Shower (live report 2026-12-13).
   * keys: the families of that side; stages: the ones the script names. When `o` is the hero playing the current card, that card's
   * own bonuses count at those stages too. Each factor is at least 0; the product rounds up when it raises the value and, when it
   * lowers it, down ('' as toInt), up ('CEIL') or up to at least 1 ('MIN1'), as the script had it. derived: a value made from a hit
   * just dealt (lifesteal: Life Siphon, ...) skips the "damage, healing and Shield" all-in-one bonuses (allInOne): the hit had them.
   */
  judge(o: BCell, value: number, keys: string[], stages: number[], round = '', derived = false): number {
    const card = this.ctx.nowSkill && this.ctx.atkCell === o && this.ctx.nowSkill.ownerCell === o ? this.ctx.nowSkill : null;
    let m = 1;
    for (const n of stages) {
      for (const key of keys) {
        let s = this.stateSum(o, `${key}_${n}`) + (card ? this.cardSum(card, `${key}_${n}`) : 0);
        if (derived) s = key === 'LE35' ? 0 : s - this.allInOneSum(o, `${key}_${n}`);
        m *= Math.max(0, 1 + s);
      }
    }
    if (m >= 1) return Math.ceil(value * m - 1e-9);
    if (round === 'CEIL') return Math.ceil(value * m - 1e-9);
    if (round === 'MIN1') return Math.max(1, Math.ceil(value * m - 1e-9));
    return Math.floor(value * m + 1e-9);
  }
  /** The part of `key` (e.g. LE9_3) on `o` that comes from all-in-one states: ones raising damage, healing and Shield of the same
   *  card kind together (Infinite Helmet 109900 and its belt state 62 for EX, Rune Pupil 109915 for Skill cards). The 2.1 scripts
   *  left those out by state id for values made from a hit; this finds them by what they carry, so new gear is covered. */
  allInOneSum(o: Obj, key: string): number {
    const k = key.split('_')[1];
    if (!k || k === '0') return 0; // card-kind stages only, as the 2.1 lists were (EX, Skill)
    let s = 0;
    const lists: BState[][] = [this.statesOf(o)];
    if (isCell(o)) lists.push(o.team.states);
    for (const list of lists) {
      for (const st of list) {
        if (st.disable) continue;
        const has = (f: string) => st.seq.some((e) => e.key === `${f}_${k}`);
        if (!(has('LE5') && has('LE9') && has('LE31'))) continue;
        for (const e of st.seq) if (e.key === key) s += e.perStack ? e.value * st.nowStack : e.value;
      }
    }
    return s;
  }
  /** Damage a state stored when its card was played (Meteor Shower, Delay cards, ...), landing now: the caster's side was worked
   *  out then (judgeDamage), so only the receiver's (LE7, at the stages of the card that installed it) applies. Not a direct hit
   *  (no Block, no "when attacked"); a Shield takes it. It counts for the hero who installed it: run from the state's trigger, the
   *  hit hero was the "attacker", its own EX bonuses applied (DEF stages) and nobody got the damage on the result screen. */
  delayDamage(target: BCell, value: number, st: BState | null): number[] {
    const stages = st?.originStages ?? [0];
    return this.damage(0, target, value, 'C', stages.map((n) => String.fromCharCode(65 + n)).join('') || 'NONE', st?.originBy ?? null);
  }
  /** Healing a state stored when its card was played (judgeHeal: the caster's side), landing now: the receiver's LE11 at the stages
   *  of the card that installed it (Curse halves it), counted for the healer. Was healCal(..., E): stage E only, and the healed hero
   *  as the caster. */
  delayHeal(target: BCell, value: number, st: BState | null): number[] {
    if (!isCell(target) || !live(target)) return [0];
    let r = 1;
    for (const n of st?.originStages ?? [0]) r *= Math.max(0, 1 + this.stateSum(target, `LE11_${n}`));
    const v = r < 1 ? Math.floor(value * r + 1e-9) : Math.ceil(value * r - 1e-9);
    return [this.applyHeal(target, v, this.creditById(st?.originBy ?? null))];
  }
  /** Result-screen stats of a cell id or team id (items), or null. */
  private creditById(id: string | null): { dam: number; heal: number; obs: number } | null {
    if (!id) return null;
    for (const t of this.teams) {
      if (t.teamid === id) return t.itemStats;
      const c = t.cells.find((x) => x.cellid === id);
      if (c) return c.stats;
    }
    return null;
  }
  /** Caster heal factor of one stage: (1 + LE9) x (1 + LE35), the hero's and the playing card's states. */
  healFactor(atk: BCell, n: number, derived = false): number {
    const card = this.ctx.nowSkill && this.ctx.nowSkill.ownerCell === atk ? this.ctx.nowSkill : null;
    let f = 1;
    for (const key of derived ? ['LE9'] : ['LE9', 'LE35']) f *= Math.max(0, 1 + this.stateSum(atk, `${key}_${n}`) - (derived ? this.allInOneSum(atk, `${key}_${n}`) : 0) + (card ? this.cardSum(card, `${key}_${n}`) : 0));
    return f;
  }
  /** Rows that apply Deathmatch to their Shield themselves (see selfScaledShieldRows) get only the receiver's part
   *  (receiverOnly): the shield items (Shield Device 109944, ...) halved nothing for a Cursed hero, 20 instead of 10 (live
   *  report 2026-12-06), because their rows were left alone entirely. */
  /** Shield for a hero: every script calls this (giveShield, tools/unify_modifiers.py) with the plain amount; the bonuses and the limit
   *  (max HP) are applied here. derived: made from a hit just dealt, which had the all-in-one bonuses already (see judge). */
  giveShield(target: BCell, value: number, derived = false): BState | null {
    const v = Math.min(this.shieldGiven(target, value, false, derived), this.shieldRoom(target));
    if (v <= 0) return target.states.find((s) => s.cfgId === STATE_SHIELD) ?? null;
    return this.addState(target, STATE_SHIELD, 1, [{ key: 'LE18', value: v, perStack: false }]);
  }
  shieldGiven(target: BCell, value: number, receiverOnly = false, derived = false): number {
    const atk = receiverOnly ? null : this.ctx.atkCell;
    const card = this.ctx.nowSkill && atk && this.ctx.nowSkill.ownerCell === atk ? this.ctx.nowSkill : null;
    const stages = card ? [0, ...cardTypes(card.cfg).filter((t) => t > 0)] : [0];
    let m = 1;
    for (const n of stages) {
      if (!receiverOnly) for (const key of derived ? ['LE31'] : ['LE31', 'LE35']) {
        m *= Math.max(0, 1 + (atk ? this.stateSum(atk, `${key}_${n}`) - (derived ? this.allInOneSum(atk, `${key}_${n}`) : 0) : 0) + (card ? this.cardSum(card, `${key}_${n}`) : 0));
      }
      m *= Math.max(0, 1 + this.stateSum(target, `LE32_${n}`));
    }
    const v = Math.round(value * m * 1e6) / 1e6; // over the cap the script passes delta / addSum: undo the float error first
    return m < 1 ? Math.floor(v) : Math.ceil(v);
  }
  /** How much more Shield the hero can take: shieldLimit x max HP in all. The scripts stay below it themselves, but with the bonuses
   *  they know: gear stacks for another card kind or the Crusader Emblem came on top when it was installed (Kylin's Black Tortoise with 5
   *  Infinite Helmet stacks: 92 x 3.5 = 322 Shield at 92 max HP, live report 2026-12-26). */
  shieldRoom(target: BCell): number {
    let now = 0;
    for (const st of target.states) for (const e of st.seq) if (st.cfgId === STATE_SHIELD && e.key === 'LE18') now += e.value;
    return Math.max(0, Math.floor(num(this.cfg.globalStr('shieldLimit')) * this.hpMax(target)) - now);
  }
  /** Stage letters (A..I) as numbers, for the judge* builtins. */
  stageList(flags: string): number[] {
    return this.stageSet(flags);
  }
  private stageSet(flags: string): number[] {
    const f = flags.trim();
    if (!f || f === 'all') return [0, 1, 2, 3, 4, 5, 6, 7, 8];
    if (f === 'NONE') return []; // the script worked the modifiers out itself (judge*): none here
    // 'DEF' marks a value that is already worked out: Counter, Burn, Bleed, Lockdown, Scarlet Mark, self-damage. Read as stages 3-5 it
    // took the EX (_3) and derived-skill (_4) bonuses of the hero it runs on: Rune Pupil and Infinite Helmet raised Counter damage (10 -> 15,
    // both 23; the Counter's card had its bonus when it was played) and the Burn their own hero took (live report 2026-12-17).
    if (f === 'DEF' && !this.opts.defStages) return [];
    return [...f].map((ch) => ch.charCodeAt(0) - 65).filter((n) => n >= 0 && n <= 8);
  }
  /**
   * damageCal(kind, target, value, atkFlags, stageFlags). Modifier stages n (letters A..I = suffix _0.._8) of LE5_n (damage
   * dealt, attacker), LE7_n (damage taken, target) and, for attack cards, LE34_n (attack card damage) multiply the value.
   * Then the target's "shield" and "immune" triggers adjust the mid damage (scripts 1030/1031), HP drops, and
   * getDamage / dealDamage / getDeadlyHurt / die fire. Returns [damage dealt], Shield-absorbed part included (after Block).
   */
  damage(kind: number, target: BCell, value: number, atkFlags: string, stageFlags: string, creditTo: string | null = null): number[] {
    if (!isCell(target) || !live(target)) return [0];
    const atk = this.ctx.atkCell;
    let v = value;
    // A card's own hit (the played card's hero hits): only the general (_0) and the card type's (_<skill_type>) modifiers count,
    // as every script that does the maths itself has it (type-2 cards read LE5_0/LE5_2 and LE7_0/LE7_2, EX _0/_3, gear _0/_8;
    // ~60 scripts). Modifiers the card itself carries add to its hero's in the same stage: the "treated as attack" skill cards get
    // the attack-card bonus that way (1018008/1018009: state 40 LE5_<type> / 25 LE34_<type> = attack bonus x (1 + skill bonus)).
    // Other hits (counters, delayed damage, items) keep the stage letters as given.
    const card = this.ctx.nowSkill && atk && this.ctx.nowSkill.ownerCell === atk ? this.ctx.nowSkill : null;
    const type = card ? num(card.cfg.skill_type) : -1;
    const stages = card ? this.stageSet(stageFlags).filter((n) => n === 0 || n === type) : this.freeStages(stageFlags);
    // Rounding as the scripts do it: attacker and defender factors apply one after the other, each rounded up when it raises the
    // value and down when it lowers it (攻击方加成取整 / 防御方加成取整: toCeil if >= 1, else toInt).
    const scale = (x: number, m: number) => (m >= 1 ? Math.ceil(x * m - 1e-9) : Math.floor(x * m + 1e-9));
    if (atk && atkFlags.includes('A')) {
      let m = 1;
      for (const n of stages) m *= Math.max(0, 1 + this.stateSum(atk, `LE5_${n}`) + (card ? this.cardSum(card, `LE5_${n}`) : 0));
      for (const n of stages) m *= Math.max(0, 1 + this.stateSum(atk, `LE34_${n}`) + (card ? this.cardSum(card, `LE34_${n}`) : 0));
      // LE35: damage, healing and Shield of the card (Crusader Emblem 109992 puts state 46, LE35_2 / LE35_4 +50%, on the team's
      // skill cards; the client counts it in GetDamage/Heal/ShieldBuffValue). It was not counted anywhere.
      for (const n of stages) m *= Math.max(0, 1 + this.stateSum(atk, `LE35_${n}`) + (card ? this.cardSum(card, `LE35_${n}`) : 0));
      v = scale(v, m);
    }
    let m2 = 1;
    for (const n of stages) m2 *= Math.max(0, 1 + this.stateSum(target, `LE7_${n}`));
    v = Math.max(0, scale(v, m2));
    // Rush (keyword 150005: "if this is the first card played this turn, its damage is doubled"): turn-start script 1018005 marks
    // the Rush cards in hand with state 17 (dur 1032: LE103 1) and the first card played clears every mark (1012001), so a card
    // that still has LE103 is that first card. No script doubles a direct hit (only the delayed-damage ones do it themselves,
    // 2174101 / 2205101 ...): the original server did it natively.
    if (card && v > 0 && atkFlags.includes('F')) v *= 1 + Math.max(0, this.stateSum(card, 'LE103'));
    // Frost (state 11, LE113): while the target has Frost, every Frost hit on it is doubled (zh 再次受到冰霜伤害时伤害翻倍, keyword
    // 150007: 若目标已处于冰霜状态…使造成的伤害翻倍). A Frost hit is one from a card with the Frost keyword (150007). It used to be
    // used up after one hit (live report 2026-12-09: only the next card was doubled). LE113 stays in the state: the client draws the
    // ice on the hero's attack cards from it (PvpBaseCardView.FxLE113) and takes it off only when a state carrying LE113 is removed.
    // Only the card's own hit: a Frost counter (1061007) doubles for Frost by itself and runs while the card is still the
    // current skill, which made it x4. Frostmage's talent Attack card (101611) has the keyword too, so it doubles the same way.
    // Only direct hits ('F'): Frostfire Shot's talent (100331) triggers the target's Burn after its hit, which is Burn damage.
    // Items (team-owned, no hero: atkCell is null while they run) count too: Frost-Fire Flask (109957, 8 Frost damage) did not
    // double on a frozen enemy (live report 2026-12-12). A counter it triggers runs with its own hero as atkCell, so stays out.
    // Only the card's damage, which the scripts tag with the general modifier stage ('ABCDEFGHI' / 'all'): Laevateinn (104860 /
    // 104861) freezes its target and then triggers every Scarlet Mark ('AF', 'DEF': damage = the mark's stacks), and the mark
    // on the frozen target was doubled too (live report 2026-12-14: "the mark damage triggers twice").
    const frostCard = card ?? (!atk && this.ctx.nowSkill && !this.ctx.nowSkill.ownerCell ? this.ctx.nowSkill : null);
    const frost = frostCard && v > 0 && atkFlags.includes('F') && this.stageSet(stageFlags).includes(0)
      && seq(frostCard.cfg.keyWords).map(num).includes(KEYWORD_FROST)
      && target.states.some((st) => !st.disable && st.seq.some((e) => e.key === 'LE113' && e.value > 0));
    if (frost) v *= 2;
    this.midDamage = v;
    // Block ("blocks the next initiative damage", script 1031 on the "immune" trigger) only stops direct hits: the scripts tag
    // them 'AF' (cards, EX, area cards of either kind). Delayed damage (Burn 5045, Rot Curse, the 50xx "delay damage" scripts,
    // Sky Fire 1018) is 'AC' and counters / self-damage are 'A': Block lets those through. Shield takes every hit.
    void kind;
    // The hit as it lands, before Block and Shield: damageCal returns it and the scripts read it with last(...) -- Burn "takes
    // the same damage" (keyword 150006: 造成伤害后…受到等量伤害), lifesteal, Dragon Cleaver ... -- and the target's hit energy
    // follows it. Footage of the original (tournament final, youtu.be/JqsAoux59xU at 2:21-2:23): Volcanic Hammer (10 fire
    // damage) on a hero with Block -> "Block", HP stays 40, Burn is applied and energy goes 26 -> 32. The server used to return 0
    // for a blocked hit (no Burn) and gave energy only for HP actually lost (none behind Block or a Shield).
    const dealt = Math.max(0, Math.ceil(this.midDamage));
    if (atkFlags.includes('F')) this.fire('immune', [target]);
    if (this.midDamage > 0) this.fire('shield', [target]);
    const dmg = Math.max(0, Math.ceil(this.midDamage));
    const credited = this.creditById(creditTo);
    if (credited) {
      // a delayed hit (delayDamage): its installer's, if it hit the other team (items: the team's)
      const by = this.teams.flatMap((t) => t.cells).find((c) => c.cellid === creditTo);
      if (by ? by.team !== target.team : creditTo !== target.team.teamid) credited.dam += dmg;
      if (by) by.lastDamage = dealt;
    } else if (atk) {
      // lastDamage is what the attack scripts total as the hit (2001011 ... "sumDamage") and build on: Dragon Cleaver's 1.5x
      // Delay (109993), lifesteal, Pyromaniac Flint's Burn ... It is the hit before Block and Shield, like damageCal's return:
      // a shielded hit used to count as 0 and the follow-up effects vanished.
      atk.lastDamage = dealt;
      if (atk.team !== target.team) atk.stats.dam += dmg;
    } else if (this.ctx.atkTeam !== this.teamOf(target)) this.ctx.atkTeam.itemStats.dam += dmg;
    const before = target.hpNow;
    target.hpNow = Math.max(this.floorHp(target), target.hpNow - dmg);
    target.hurt += dmg;
    if (card?.ownerCell !== target) target.taken += dmg;
    this.emitAttr(1, target, target.hpNow, -dmg);
    this.hitEnergy(target, dealt);
    // "When damaged" / "when dealing damage" (getDamage / dealDamage) are about active hits: every such state's text says being
    // attacked, active or direct damage (Counter 150029 "受到主动伤害时", 102231 "被攻击时", 235 "每受到1点直接伤害", 105134
    // "造成直接伤害时"). Counter damage ('A') and delayed damage ('AC') don't trigger them, so two heroes with Counter no longer
    // counter each other's counters (1061 aims at the played card's owner: the chain hit the attacker itself until the nesting
    // limit stopped it).
    // getDamage is "when attacked": it fires for every direct hit, also one that Block stopped or a Shield took whole (Counter
    // did not answer a blocked hit, live report 2026-12-02; the getDamage states' texts all say "when attacked"). dealDamage
    // ("when dealing direct damage") needs damage actually dealt.
    if (atkFlags.includes('F')) {
      this.fire('getDamage', [target]);
      if (atk && dmg > 0) this.fire('dealDamage', [atk]);
    }
    if (before > 0 && target.hpNow <= 0) this.onDeadly(target);
    return [dealt];
  }
  /** Lowest HP a hit can leave: 1 for the protected team (tutorial levels can only be won: opts.protect), else 0. */
  private floorHp(c: BCell): number {
    return this.opts.protect && c.team.teamid === this.opts.protect ? 1 : 0;
  }
  /** Heroes at 0 HP whose getDeadlyHurt triggers are running (see onDeadly). */
  dying = new Set<BCell>();
  private onDeadly(c: BCell) {
    if (this.floorHp(c)) { // any other way to 0 HP (scripts setting hp): back to 1
      c.hpNow = 1;
      this.emitAttr(1, c, 1, 1);
      return;
    }
    // While its "about to die" triggers run the hero still counts as alive (live*Cells): the scripts expect it in the list --
    // Python Scale 209917 / 109928 give the others Block / Weak when size(liveAtkCells()) > 1 and skip t == target, Death's
    // Triumph 5052 handles t == target in its loop. Without it the Scale did nothing when one ally was left (live report).
    this.dying.add(c);
    try {
      this.fire('getDeadlyHurt', [c]);
    } finally {
      this.dying.delete(c);
    }
    if (c.hpNow > 0) return; // saved (revive/immortal)
    this.fallen.add(c);
    this.fire('die', [c]);
    if (c.hpNow > 0) return;
    // dead_clear states go away with the hero
    const keep = c.states.filter((s) => !num(s.cfg.dead_clear));
    this.setStates(c, keep);
    // Energy stays with a fallen hero (footage of the original: kept through death, back with a revive). No 2.1 death script
    // (1010) touches it; a dead hero can't gain any (addAnger) or use its EX (canUse) anyway.
    this.dropDeadCards(c);
    this.checkEnd();
  }
  /** Whose result-screen stats a heal or Shield given to `to` counts for: the acting hero (or the team's items), except when a
   *  state's trigger runs on the OTHER side and helps its installer's team. Guiding Light (104431) sits on the enemy and heals
   *  the Archbishop's most injured ally on every hit, so the hit enemy got the healing (live report 2026-12-11). */
  private creditFor(to: Obj): { dam: number; heal: number; obs: number } {
    const atk = this.ctx.atkCell;
    const inst = this.ctx.nowState?.installer;
    if (atk && inst && inst !== atk.cellid && atk.team !== this.teamOf(to)) {
      const by = this.teams.flatMap((t) => t.cells).find((c) => c.cellid === inst);
      if (by && by.team === this.teamOf(to)) return by.stats;
    }
    return atk?.stats ?? this.ctx.atkTeam.itemStats;
  }
  heal(kind: number, target: BCell, value: number, flags = 'all'): number[] {
    if (!isCell(target)) return [0];
    if (!live(target) && kind !== 2) return [0];
    const atk = this.ctx.atkCell;
    const derived = flags.trim() === 'DERIVED'; // made from a hit just dealt (see judge)
    const stages = this.ownStages(derived ? 'all' : flags);
    // The caster's factor (LE9 heal bonus, LE35 Crusader Emblem; the hero's and the card's) rounded as the client's card text
    // does it (SkillDescExpression.RoundingRule: down when it lowers the value, up otherwise): Deathmatch's 50% of 25 is 12, as
    // the card says, not 13. Then the receiver's LE11.
    let m = 1;
    if (atk) for (const n of stages) m *= this.healFactor(atk, n, derived);
    let v = m < 1 ? Math.floor(value * m + 1e-9) : Math.ceil(value * m - 1e-9);
    let r = 1;
    for (const n of stages) r *= Math.max(0, 1 + this.stateSum(target, `LE11_${n}`));
    v = r < 1 ? Math.floor(v * r + 1e-9) : Math.ceil(v * r - 1e-9);
    return [this.applyHeal(target, v, null)];
  }
  /** HP back (capped at max HP), counted for `credit` (else the acting hero, see creditFor), shown to the client. */
  private applyHeal(target: BCell, v: number, credit: { heal: number } | null): number {
    const max = this.hpMax(target);
    const amount = Math.max(0, Math.min(max - target.hpNow, v));
    target.hpNow += amount;
    (credit ?? this.creditFor(target)).heal += amount;
    this.emitAttr(1, target, target.hpNow, amount);
    return amount;
  }
  /** A fallen hero's cards leave the library. The hand is the scripts' job (effect 1010002 turns them into Tears, skill 1000)
   *  and so is revive (1044004 shuffles a full set back in); no script empties the library, but revive refilling it and the
   *  deck rebuild (1001) only using live heroes show the original server did. */
  private dropDeadCards(c: BCell) {
    const t = c.team;
    const n = t.cardsLib.length;
    t.cardsLib = t.cardsLib.filter((k) => k.ownerCell !== c);
    if (t.cardsLib.length !== n) this.emitLib(t);
  }
  revive(c: BCell) {
    if (!isCell(c) || live(c)) return;
    this.fallen.delete(c);
    c.hpNow = 1;
    this.emitAttr(1, c, c.hpNow, 1);
    this.fire('revive', [c]);
  }
  /** Energy for taking damage ("the harder you're hit, the more Energy you get", loading tip 17): 1 Energy per 2% of max HP
   *  lost (players' account of the original). Not in any 2.1 script: the original server did it natively. Fractions carry over
   *  between hits, so small hits add up. */
  private hitEnergyRest = new Map<BCell, number>();
  /** Energy for being hit: 50 per max HP of the hit (before Block and Shield), the remainder carried over. */
  hitEnergy(c: BCell, hpLost: number) {
    const max = this.hpMax(c);
    if (hpLost <= 0 || max <= 0 || c.hpNow <= 0) return;
    const total = (this.hitEnergyRest.get(c) ?? 0) + (hpLost * 50) / max;
    const gain = Math.floor(total + 1e-9);
    this.hitEnergyRest.set(c, total - gain);
    if (gain > 0) this.addAnger(c, gain, true);
  }

  /**
   * noFx: the event carries no effect row (skeffcfgid 0). The client plays the row's hit effect for every attribute event that
   * names it, so the energy a hit gives its target (hitEnergy, server-native) replayed the hit effect without a number: Bright
   * Light showed "hit+8, hit, hit+8, hit, hit+8, hit" (live report 2026-12-01; emulator recording before / after).
   */
  addAnger(c: BCell, d: number, noFx = false, rated = true) {
    if (!isCell(c) || !live(c)) return;
    // rated false: delayed energy (delayAnger), whose script applied the rate when the energy was stored
    // LE15 is an energy-gain rate: Hollow (state 57, script 1067) and 1063 install -1, i.e. -100% (the scripts that pay
    // delayed energy compute value*(1+LE15) the same way). The old check looked for a positive sum and never fired.
    if (d > 0 && rated) d = Math.round(d * Math.max(0, 1 + this.stateSum(c, 'LE15')));
    if (d === 0) return;
    const v = Math.max(0, Math.min(c.angerMax, c.anger + d));
    const delta = v - c.anger;
    c.anger = v;
    this.emitAttr(3, c, v, delta, noFx ? { skeffcfgid: 0 } : {});
  }

  // ---------------------------------------------------------------------------------------------- cards
  createCard(owner: Value, skillId: number): BCard {
    const cell = isCell(owner) ? owner : null;
    const team = isCell(owner) ? owner.team : isTeam(owner) ? owner : this.ctx.atkTeam;
    return new BCard(this.uid('skill'), skillId, team, cell); // uid must start with 'skill': the client types state owners by id (skill* = card, *_* = hero, else team)
  }
  /** The hero's card kit: the talent's `skill` list when a talent is in use (talents can swap cards), else Cfg_Hero.skills. */
  heroSkills(c: BCell): number[] {
    const fromTalent = c.talent ? String(this.cfg.table('Cfg_HeroTalent_Json')[c.talent]?.skill ?? '') : '';
    const list = fromTalent || String(this.cfg.table('Cfg_Hero_Json')[c.heroId]?.skills ?? '');
    return list.split(';').map(Number).filter(Boolean);
  }
  /** Draws fill the hand up to the limit and stop there (8 cards + draw 5 -> 10; a full hand draws nothing): the rest stays in the
   *  library, nothing burns. Cards that scripts create or return to a full hand still burn (setHand). */
  draw(t: BTeam, n: number) {
    const got: BCard[] = [];
    this.fire('beforeDrawing', [t]);
    for (let i = 0; i < n; i++) {
      if (t.cardsNow.length + got.length >= this.handLimit(t)) break; // (got is moved into cardsNow before a rebuild)
      if (!t.cardsLib.length) {
        // The cards drawn so far go into the hand first: the rebuild (state 1, effect 1001) leaves out gear and battle items that
        // are in the hand, so a Holy Codex drawn as the old library's last card was otherwise rebuilt into the new one (two
        // copies while it was equipped).
        if (got.length) {
          this.setHand(t, [...t.cardsNow, ...got.splice(0)]);
        }
        this.refillLib(t);
        if (!t.cardsLib.length) break;
      }
      got.push(t.cardsLib.shift()!);
    }
    this.emitLib(t);
    if (got.length) this.setHand(t, [...t.cardsNow, ...got]);
    this.fire('afterDrawing', [t]);
  }

  /** An empty library resets (as for a draw). Also the script builtin refillCardsLib: two cards that take from the library
   *  themselves (Craftsmanship 2115001, Tactical Research 2073001/2073101) did nothing on an empty one (player report 2026-12-09);
   *  their patched scripts call it first (content/cfg_patches/Cfg_SkillEffect_Json.json). */
  refillLib(t: BTeam) {
    if (t.cardsLib.length) return;
    this.fire('createCardsLib', [t]);
    this.emitLib(t);
  }

  // ---------------------------------------------------------------------------------------------- flow
  /** Battle start: system states (1029), deck (createCardsLib), second-player coin (sequenceLast). */
  start() {
    // Heroes that are full before the battle-start scripts are full after them: Max HP raised at the start raises current HP
    // too. The talent script (901, Squire's "A Growing Boy" +30) sets HP to max itself, but a Max HP gear installed after it
    // (109913 +30) did not: 136/166 (live report 2026-12-02). Heroes a mode starts damaged keep their HP. No event: the team data
    // sent with the battle carries the new value.
    const full = new Set(this.teams.flatMap((t) => t.cells).filter((c) => c.hpNow >= this.hpMax(c)));
    this.starting = true;
    for (const t of this.teams) this.runEffect(1029, { atkTeam: t, atkCell: null });
    for (const c of full) if (c.hpNow > 0 && this.hpMax(c) > c.hpNow) c.hpNow = this.hpMax(c);
    for (const t of this.teams) this.clampHp(t); // and lowered Max HP lowers it (Thunder Fist's "All In" -30)
    this.starting = false;
    for (const t of this.teams) {
      t.manaNow = this.manaMax(t);
      this.withCtx({ atkTeam: t, atkCell: null }, () => this.fire('createCardsLib', [t]));
      this.emitLib(t);
    }
    // The second player's coin (state 21 sequenceLast) is handed out after the mulligan (giveCoin, from the startFight action):
    // a NewCard for a team before StartFightEvent stalls the client's card queue.
  }

  /** A pending "choose a card" (selectCard) for a human team. */
  pendingChoice: { team: BTeam; num: number; ctx: Ctx; after: number; show?: Record<string, unknown>; ex?: BCard; cost?: number } | null = null;
  /**
   * A card that asks first: its animation and effect (afterChooseEffect) come with the answer (choose); its inst_effect only offers the
   * options. An EX with a choice and no target (Sue's Ambush on All Sides) and cards with `askFirst` in the config (Kylin's Spirit Beast Qi).
   */
  private askingEx: BCard | null = null;
  private askingCost = 0;

  requestChoice(ty: number, n: number, kind = 1) {
    const t = this.ctx.atkTeam;
    const after = num(this.ctx.nowSkill?.cfg.afterChooseEffect);
    const offer = t.selectLib1.filter((c) => this.cfg.table('Cfg_SkillDefine_Json')[c.skillId]);
    if (!offer.length) return;
    const pending = { team: t, num: Math.min(n, offer.length), ctx: { ...this.ctx }, after, ...(this.askingEx ? { ex: this.askingEx, cost: this.askingCost } : {}) };
    if (t.isNPC) {
      this.pendingChoice = pending;
      this.choose(t, []); // AI: random pick
      return;
    }
    const show = { teamid: t.teamid, ty, kind, num: pending.num, cards: offer.map((c) => this.optionCard(c)) };
    this.pendingChoice = { ...pending, show }; // `show`: sent again to the chooser after a reconnect (battle.ts sendReconnect)
    this.emit('ShowChooseCardEvent', show);
  }

  /**
   * An offered card as the chooser sees it. A "Choose" option (skill_type 7) is part of the card that offers it and takes that
   * card's bonuses when it is played (BCard.parent, cardSum). The client works out the number on a card from the card's own states,
   * so the option showed the plain value (Healing Spray with the Crusader Emblem: "Deal 10 damage", then 15; live report
   * 2026-12-16). The bonus entries that count for the option go along with it; display only, the engine's card stays as it is.
   */
  private optionCard(c: BCard) {
    const msg = this.bCard(c, 0), by = this.ctx.nowSkill;
    if (!by || by === c || by.ownerCell !== c.ownerCell || num(c.cfg.skill_type) !== 7) return msg;
    const counts = (key: string) => /^LE(5|9|31|34|35)_(0|7)$/.test(key);
    for (const s of by.states.filter((x) => !x.disable && x.seq.some((e) => counts(e.key)))) {
      const seq = s.seq.filter((e) => counts(e.key));
      msg.states.push({ ...this.bStateMsg(s), owner: c.uid, seqtype: seq.map((e) => e.key), seqvalue: seq.map((e) => e.value) });
    }
    return msg;
  }

  /** ChooseCardEvent (or a timeout/AI with no uids = random pick). */
  choose(t: BTeam, uids: string[]) {
    const p = this.pendingChoice;
    if (!p || p.team !== t) return;
    this.pendingChoice = null;
    let picked = t.selectLib1.filter((c) => uids.includes(c.uid)).slice(0, p.num);
    if (picked.length < p.num) {
      const rest = t.selectLib1.filter((c) => !picked.includes(c));
      for (let i = rest.length - 1; i > 0; i--) {
        const j = Math.floor(this.random() * (i + 1));
        [rest[i], rest[j]] = [rest[j], rest[i]];
      }
      picked = [...picked, ...rest.slice(0, p.num - picked.length)];
    }
    t.selectLib2 = picked;
    // Which card(s) the team took: the other player's client shows the choice face down (PvpChooseCardController) and only
    // resolves it on this (DoShowChooseOneEvent); without it that client's event queue waited for good and it drew no more
    // cards (friendly duels: Detective copies, cube / deck picks). battle.ts flush() keeps it from the chooser's own client.
    // (the AI's choices are never shown, so they need no answer either). toChooser: the server picked for the player (the turn
    // ended with the choice open), so their own client still shows it and needs this too (the handler resolves any team's).
    if (!t.isNPC) this.emit('ShowChooseOneEvent', { teamid: t.teamid, cards: picked.map((c) => this.bCard(c, 0)), ...(uids.length ? {} : { toChooser: true }) });
    if (p.ex) this.withCtx(p.ctx, () => this.perform(p.ex!, p.cost ?? 0, p.after, null));
    else if (p.after) this.withCtx(p.ctx, () => this.runEffect(p.after));
    this.checkEnd();
  }

  /** Mulligan exchanges to announce after StartFightEvent. */
  initSwaps: { team: BTeam; removed: BCard[]; added: BCard[] }[] = [];

  emitInitSwaps() {
    for (const sw of this.initSwaps) {
      this.emitCards(sw.team, sw.removed, 2);
      this.emitCards(sw.team, sw.added, 1);
    }
    this.initSwaps = [];
    // The library after the opening hands: the draw pile view lists the cards of the last CardLibEvent, and the mulligan's own
    // events are dropped (the hands go out with StartFightEvent), so it still showed the opening hand in the pile (22 for 21).
    this.libLive = true;
    for (const t of this.teams) this.emitLib(t);
  }

  /** Teams whose next turn does not draw (their first hand came from the mulligan). */
  skipDraw = new Set<BTeam>();

  /** Mulligan: take the opening hand off the library (shown in the exchange dialog, BTeam.initskills). */
  dealInit(t: BTeam, n: number): BCard[] {
    const cards = t.cardsLib.splice(0, n);
    return cards;
  }

  /** Mulligan result: discarded cards go back into the library (shuffled), replacements are drawn; the hand is set without
   *  NewCard events (the client gets the final hand as CardGroupEvent ty 5 InitCardFinish). */
  finishInit(t: BTeam, init: BCard[], discardUids: string[]): BCard[] {
    const keep = init.filter((c) => !discardUids.includes(c.uid));
    const back = init.filter((c) => discardUids.includes(c.uid));
    const repl = t.cardsLib.splice(0, back.length);
    t.cardsLib.push(...back);
    for (let i = t.cardsLib.length - 1; i > 0; i--) {
      const j = Math.floor(this.random() * (i + 1));
      [t.cardsLib[i], t.cardsLib[j]] = [t.cardsLib[j], t.cardsLib[i]];
    }
    t.cardsNow = [...keep, ...repl];
    this.skipDraw.add(t);
    // The exchange as card events (the client does not apply StartFightEvent's final hand to the offered cards):
    // RemoveCard for the discarded ones, NewCard for their replacements. battle.ts sends them right after StartFightEvent.
    this.initSwaps.push({ team: t, removed: back, added: repl });
    return t.cardsNow;
  }

  /** Leah's Coin (state 21 sequenceLast) for the second player: handed out right after the mulligan, with the opening hands
   *  (before the first TurnEvent; the mulligan swaps' NewCards go out at the same point). It used to come at the start of the
   *  second player's first turn, where a hand filled by the opponent's first turn (Pirate Queen) burned it. */
  giveCoin() {
    const t = this.teams[1];
    if (!t || t.temps.get('coinGiven')) return;
    t.temps.set('coinGiven', 1);
    this.withCtx({ atkTeam: t, atkCell: null, nowSkill: null }, () => this.fire('sequenceLast', [t]));
  }

  /** Boss battle: the cards of the boss's turn, dealt to its hand (its energy decides whether its EX is among them). */
  bossCards: BCard[] = [];
  bossHand(t: BTeam, skills: number[]) {
    const cell = t.cells[0];
    this.bossCards = skills.map((id) => t.bigskills.find((c) => c.skillId === id) ?? this.createCard(cell, id));
    this.setHand(t, []); // what is left of its last turn
    this.setHand(t, this.bossCards.filter((c) => !t.bigskills.includes(c)));
  }

  /**
   * Training menu: the picked gear (for the hero `cellid`) or battle item goes to the hand and replaces the one it takes the place of,
   * wherever that is: worn, in the hand or in the library. The battle goes on. The 2.1 server's own script for it (effect 101) took
   * the gear cards of all heroes and left the old item. With a full hand the card is the next one drawn.
   */
  trialPick(t: BTeam, skillId: number, cellid = '', lv = 1, oldItem = 0) {
    const cell = t.cells.find((c) => c.cellid === cellid) ?? null;
    const GEAR = 8, WATCH = 109954, FROM_WATCH = 109, EMBLEM = 109992, EMBLEM_BONUS = 46, FRESH = 101;
    const itemOf = (c: BCard) => (c.states.some((s) => s.cfgId === FROM_WATCH) ? WATCH : c.skillId); // Recall Watch turned into a skill
    const goes = (c: BCard) => (cell ? num(c.cfg.skill_type) === GEAR && c.ownerCell === cell : [skillId, oldItem].includes(itemOf(c)));
    this.withCtx({ atkTeam: t, atkCell: cell, nowSkill: null, nowState: null, skillTarget: null, effRow: 0 }, () => {
      this.emit('NormalStartFragment', {});
      if (cell) {
        this.setStates(cell, cell.states.filter((s) => ![5, 6].includes(num(s.cfg.mark)))); // 5 gear, 6 what it adds to its hero
        cell.initItems = [skillId];
        cell.usedItems = [];
        cell.equipLv = lv;
        // Crusader Emblem marks the Skill cards in the hand
        if (!t.cells.some((c) => c.states.some((s) => s.cfgId === EMBLEM))) {
          for (const c of t.cardsNow) if (c.states.some((s) => s.cfgId === EMBLEM_BONUS)) this.removeCardState(c, EMBLEM_BONUS);
        }
      } else {
        t.initItems = [skillId, ...t.initItems.filter((i) => i !== skillId && i !== oldItem)];
        t.usedItems = t.usedItems.filter((i) => i !== skillId && i !== oldItem);
      }
      t.cardsLib = t.cardsLib.filter((c) => !goes(c));
      const hand = t.cardsNow.filter((c) => !goes(c));
      const card = this.createCard(cell ?? t, skillId);
      this.addState(card, FRESH, 1);
      const room = hand.length < this.handLimit(t);
      if (!room) t.cardsLib.unshift(card);
      this.setHand(t, room ? [...hand, card] : hand);
      this.emit('NormalEndFragment', {});
    });
  }
  private removeCardState(c: BCard, cfgId: number) {
    for (const s of c.states) if (s.cfgId === cfgId) this.emitState(2, s);
    c.states = c.states.filter((s) => s.cfgId !== cfgId);
  }

  startTurn(t: BTeam) {
    this.turnTeam = t;
    const boss = this.opts.boss;
    if (boss && t.teamid === boss.team) {
      const rage = Math.max(0, this.roundIdx + 2 - boss.rageTurn) * boss.rageStep;
      for (const c of t.cells) {
        const base = (c.temps.get('bossAtk') as number) ?? c.atkBase;
        c.temps.set('bossAtk', base);
        c.atkBase = Math.round(base * (1 + rage));
      }
    }
    t.usedCards.push([]);
    this.withCtx({ atkTeam: t, atkCell: null, nowSkill: null }, () => {
      this.emit('NormalStartFragment', {});
      // "Delay: ... at the start of your next turn" states (Seventh Chant 103551, Delayed Energy 53, Delayed Draw 104451, ... 15 in
      // all) last 1 turn and expire at turn start (durationPoint 1): their turnStart trigger must run before the duration tick
      // (script 1037) removes them, or they never pay out.
      this.fire('turnStart', [t], { deep: true });
      this.fire('turnStartStateDuration', [t]);
      t.manaNow = this.manaMax(t);
      this.emitMp(t);
      if (this.skipDraw.has(t)) this.skipDraw.delete(t);
      else {
        const first = t.firstDraw;
        t.firstDraw = undefined;
        this.draw(t, first ?? t.drawPerTurn ?? (num(this.cfg.globalStr('drawCardNumPerTurn')) || 5));
      }
      this.emit('NormalEndFragment', {});
    });
    const roundTime = this.opts.roundTime ?? (num(this.cfg.globalStr('pvpRoundTimeLimit')) || 45);
    this.emit('TurnEvent', { teamid: t.teamid, mp: t.manaNow, cardnum: t.cardsLib.length, roundtime: roundTime }); // cardnum = library size (client Team.CardNum, the deck counter)
  }

  endTurn(t: BTeam) {
    if (this.turnTeam !== t || this.over) return;
    if (this.pendingChoice?.team === t) this.choose(t, []);
    this.withCtx({ atkTeam: t, atkCell: null, nowSkill: null }, () => {
      this.emit('NormalStartFragment', {});
      this.fire('beforeTurnEnd', [t], { deep: true });
      this.fire('turnEnd', [t], { deep: true });
      this.fire('turnEndStateDuration', [t]);
      this.emit('NormalEndFragment', {});
    });
    this.emit('EndRoundEvent', { teamid: t.teamid });
    if (this.over) return;
    if (this.opts.boss && t.teamid !== this.opts.boss.team && this.roundIdx + 1 >= this.opts.boss.turns) {
      this.over = t; // the boss's fight is over: its score counts
      return;
    }
    const next = this.other(t);
    if (next === this.teams[0]) this.roundIdx++;
    if (this.roundIdx >= ROUND_CAP) {
      this.over = NO_WINNER;
      return;
    }
    this.startTurn(next);
  }

  /**
   * Whether the owner may use this card now: dead heroes can't act; LE23 (Stun/Frost) blocks attack cards, LE24 (Stun) skill
   * cards, LE25 (Stun) EX skills. Returns a FightErrorCode or 0.
   */
  canUse(card: BCard, isEx: boolean): number {
    // unDirectUse cards (Vault Key 109971 "Hold: turns into a random Gear card", 102740, 104950/1, 109954) only change while held;
    // their own effect does nothing, so playing one would just throw it away (and the AI must not pick them)
    if (!isEx && num(card.cfg.unDirectUse)) return 9;
    const cell = card.ownerCell;
    if (!cell) return 0;
    if (cell.hpNow <= 0) return 7;
    const st = num(card.cfg.skill_type);
    if (isEx) return this.stateSum(cell, 'LE25') > 0 ? 8 : 0;
    if (cardTypes(card.cfg).includes(SKILLTYPE_ATTACK) && this.stateSum(cell, 'LE23') > 0) return 8;
    if ((st === 2 || st === 4) && this.stateSum(cell, 'LE24') > 0) return 8;
    return 0;
  }

  /**
   * A stunned hero's (LE24) hand cards other than plain Attacks are locked, Gear included: the client's own rule
   * (PvpCardControlLayer.CheckCanDrag). Asked before a card is played (AI and players), not in useCard, so that replays of
   * battles from before 2026-12-08, where the AI equipped Gear while stunned, still run as they were played.
   */
  stunLocked(card: BCard): boolean {
    return !!card.ownerCell && num(card.cfg.skill_type) !== SKILLTYPE_ATTACK && this.stateSum(card.ownerCell, 'LE24') > 0;
  }

  /** Validate and play a card. Returns a rejection reason (logged; the client always gets ErrEvent ty 6, see battle.ts) or 0. */
  useCard(t: BTeam, cardUid: string, targetCellId: string): number {
    if (this.over) return 1;
    if (this.turnTeam !== t) return 2;
    if (this.pendingChoice) return 6;
    let card = t.cardsNow.find((c) => c.uid === cardUid);
    let isEx = false;
    if (!card) {
      card = t.bigskills.find((c) => c.uid === cardUid);
      isEx = !!card;
    }
    if (!card) return 3;
    const cost = isEx ? 0 : this.cardMp(card);
    if (cost > t.manaNow) return 4;
    if (isEx && (!card.ownerCell || card.ownerCell.anger < card.ownerCell.angerMax)) return 5;
    const blocked = this.canUse(card, isEx);
    if (blocked) return blocked;
    const target = this.teams.flatMap((x) => x.cells).find((c) => c.cellid === targetCellId) ?? null;
    this.withCtx({ atkTeam: t, atkCell: card.ownerCell, nowSkill: card, skillTarget: target, nowState: null, effRow: 0 }, () => {
      if (cost) {
        t.manaNow -= cost;
        t.manaSpent += cost;
        this.emitMp(t);
      }
      if (isEx) t.exUsed++;
      else t.cardsPlayed++;
      if (isEx) {
        const cell = card!.ownerCell!;
        cell.anger = 0;
        this.emitAttr(3, cell, 0, -cell.angerMax);
      } else this.setHand(t, t.cardsNow.filter((c) => c !== card));
      // (not an EX with a target: the Soul Reaper's with talent 3 has an afterChooseEffect, too, but never offers anything)
      if (((isEx && !num(card!.cfg.skillTarget)) || num(card!.cfg.askFirst)) && num(card!.cfg.afterChooseEffect)) {
        this.askingEx = card!;
        this.askingCost = cost;
        try {
          this.runEffect(num(card!.cfg.inst_effect)); // offers the options (selectCard), nothing else
        } finally {
          this.askingEx = null;
        }
        return;
      }
      this.perform(card!, cost, num(card!.cfg.inst_effect), target);
    });
    this.checkEnd();
    return 0;
  }

  /** The card is played: its triggers, the fragments its animation runs in, its effect. */
  private perform(card: BCard, cost: number, effect: number, target: BCell | null) {
    const t = card.team;
    // a skill that "also counts as an Attack card" fires the attack triggers too (Crystal Pickaxe 109988 trigAfterSkillType:1
    // with Divine Verdict, live report 2026-12-01)
    this.fire('trigUseSkillType', [t], { deep: true, skillType: cardTypes(card.cfg), by: card.ownerCell });
    this.emit('NormalStartFragment', {});
    this.emit('SkillStartFragment', { skcfgid: card.skillId, skuid: card.uid, atkcell: card.ownerCell?.cellid ?? '' });
    this.inSkillPerform = true;
    try {
      if (cost) this.emitTeamMp(t, -cost); // the cost, for the opponent's mana display
      this.runEffect(effect, { effRow: 0 }, { target: target ?? undefined });
    } finally {
      this.inSkillPerform = false;
    }
    this.emit('SkillEndFragment', { skcfgid: card.skillId, skuid: card.uid, atkcell: card.ownerCell?.cellid ?? '' });
    this.emit('NormalEndFragment', {});
    t.usedCards[t.usedCards.length - 1].push(card);
    if (!this.over) this.fire('trigAfterSkillType', [t], { deep: true, skillType: cardTypes(card.cfg), by: card.ownerCell });
  }

  checkEnd() {
    if (this.over) return;
    for (const t of this.teams) {
      if (t.cells.every((c) => !live(c))) {
        this.over = this.other(t); // no BattleResultEvent: the client's queue rejects it; 1444 ends the battle
        return;
      }
    }
  }

  // ---------------------------------------------------------------------------------------------- AI
  /**
   * Where the AI and the boss aim a card: as its AITarget script has it, within what a player could pick. Cards that only a talent lets
   * aim have no script (Justice Charge, Impregnable, Ice Shield, ...): without a target they hit the front enemy, past Taunt, or gave
   * their Taunt to an enemy (live report 2026-12-27). skillTarget: 1 an enemy, 2 an ally, 3 another ally, 6 / 7 either side.
   */
  aiTarget(card: BCard): BCell | null {
    const run = (script: string) => {
      const v = this.evalFor(script, card);
      return isCell(v) ? v : Array.isArray(v) && isCell(v[0]) ? v[0] : null;
    };
    const kind = num(card.cfg.skillTarget);
    let to = run(String(card.cfg.AITarget ?? ''));
    if (kind === 1 && !to) to = run('result=head(taunt(shuffle(liveDefCells())));');
    if (kind === 2 && !to) to = run('result=head(shuffle(liveAtkCells()));');
    if (kind === 3 && (!to || to === card.ownerCell)) to = run('result=head(shuffle(diff(liveAtkCells(),link(emptySeq(),theAtkCell()))));');
    if (to && to.team !== card.team) {
      const taunting = to.team.cells.filter((c) => live(c) && c.states.some((s) => !s.disable && num(s.cfg.mark) === 4));
      if (taunting.length && !taunting.includes(to)) to = run('result=head(taunt(shuffle(liveDefCells())));');
    }
    return to;
  }

  /** One AI decision: the playable card with the highest AIWeight (>0) and its target, or null = end turn. */
  aiPick(t: BTeam): { card: BCard; target: BCell | null } | null {
    let best: { card: BCard; target: BCell | null; w: number } | null = null;
    const candidates = [...t.cardsNow, ...t.bigskills.filter((c) => c.ownerCell && live(c.ownerCell) && c.ownerCell.anger >= c.ownerCell.angerMax)];
    for (const card of candidates) {
      if (card.ownerCell && !live(card.ownerCell)) continue;
      const isEx = t.bigskills.includes(card);
      if (!isEx && this.cardMp(card) > t.manaNow) continue;
      if (this.canUse(card, isEx) || (!isEx && this.stunLocked(card))) continue;
      const w = num(this.evalFor(String(card.cfg.AIWeight ?? ''), card) ?? 0);
      if (w <= 0) continue;
      if (!best || w > best.w) {
        const target = this.aiTarget(card);
        if (!target && [2, 3].includes(num(card.cfg.skillTarget))) continue; // no other ally left to give it to
        best = { card, target, w };
      }
    }
    return best;
  }

  // ---------------------------------------------------------------------------------------------- builtins
  private makeBuiltins(): Record<string, Builtin> {
    const E = this;
    const cmp = (a: Value, op: string, b: Value) => {
      const o = symName(op);
      if (o === 'EQ') return a === b || (typeof a !== 'object' && num(a) === num(b) && !(isSym(a) || isSym(b)));
      if (o === 'NE' || o === 'NEQ') return !(a === b || num(a) === num(b));
      if (o === 'GT') return num(a) > num(b);
      if (o === 'GTE' || o === 'GE') return num(a) >= num(b);
      if (o === 'LT') return num(a) < num(b);
      if (o === 'LTE' || o === 'LE') return num(a) <= num(b);
      return false;
    };
    const getAttr = (o: Value, attr: string): Value => {
      if (isCell(o)) return cellAttr(o, attr);
      if (isTeam(o)) return teamAttr(o, attr);
      if (isCard(o)) return cardAttr(o, attr);
      if (isState(o)) return stateAttr(o, attr);
      return 0;
    };
    const cellAttr = (c: BCell, a: string): Value => {
      switch (a) {
        case 'states':
          return [...c.states];
        case 'hpNow':
          return c.hpNow;
        case 'hpMax':
        case 'hpmax':
          return E.hpMax(c);
        case 'atkNow':
          return E.atkNow(c);
        case 'anger':
          return c.anger;
        case 'heroId':
          return c.heroId;
        case 'lastDamage':
          return c.lastDamage;
        case 'hurt':
          return c.hurt;
        case 'cellUid':
          return c.cellid;
        case 'talent':
          return c.talent;
        case 'talenteffect':
          return num(E.cfg.table('Cfg_HeroTalent_Json')[c.talent]?.effectId ?? 0);
        case 'usedItems':
          return [...c.usedItems];
        case 'initItems':
          return [...c.initItems];
        case 'roleSkills': // the hero's kit as cards: the scripts filter it by skillType and read ownerCell/skillId
          return E.heroSkills(c).map((id) => E.createCard(c, id));
        case 'skin':
          return c.skin;
        case 'pos':
          return c.pos;
        case 'selectable':
          return live(c) ? 1 : 0;
        case 'r':
          return c.pos;
        default:
          return c.temps.get(a) ?? 0;
      }
    };
    const teamAttr = (t: BTeam, a: string): Value => {
      switch (a) {
        case 'cardsNow':
          return [...t.cardsNow];
        case 'cardsLib':
          return [...t.cardsLib];
        case 'manaNow':
          return t.manaNow;
        case 'manaMax':
          return E.manaMax(t);
        case 'states':
          return [...t.states];
        case 'cells':
          return [...t.cells];
        case 'usedCards':
          return t.usedCards.map((x) => [...x]);
        case 'playerLv':
          return 1;
        case 'isNPC':
          return t.isNPC;
        case 'lastCardsGot':
          return [...t.lastCardsGot];
        case 'initItems':
          return [...t.initItems];
        case 'usedItems':
          return [...t.usedItems];
        case 'createCount':
          return t.createCount;
        case 'selectLib1':
          return [...t.selectLib1];
        case 'selectLib2':
          return [...t.selectLib2];
        case 'triggerevent':
          return t.triggerevent;
        default:
          return t.temps.get(a) ?? 0;
      }
    };
    const cardAttr = (c: BCard, a: string): Value => {
      switch (a) {
        case 'ownerCell':
          return c.ownerCell ?? c.team;
        case 'owner': // Cfg_SkillDefine.owner: the hero the skill belongs to (compared with heroId; effect 3233102)
          return num(c.cfg.owner);
        case 'skillId':
          return c.skillId;
        case 'cardMP':
          return E.cardMp(c);
        case 'cardCfgMp':
          return num(c.cfg.mp);
        case 'states':
          return [...c.states];
        case 'skillType':
          return num(c.cfg.skill_type);
        default:
          return c.temps.get(a) ?? 0;
      }
    };
    const stateAttr = (s: BState, a: string): Value => {
      switch (a) {
        case 'seqValue':
          return s.seq.map((e) => (e.perStack ? e.value * s.nowStack : e.value));
        case 'seqType':
          return s.seq.map((e) => e.key);
        case 'disable':
          return s.disable;
        case 'nowStack':
          return s.nowStack;
        case 'nowDuration':
          return s.nowDuration;
        case 'stateId':
          return s.cfgId;
        case 'mark':
        case 'positive':
        case 'remove':
        case 'durationPoint':
          return num(s.cfg[a]);
        default:
          return s.temps.get(a) ?? 0;
      }
    };
    const setAttr = (o: Value, a: string, v: Value) => {
      if (isCell(o)) {
        switch (a) {
          case 'states':
            return E.setStates(o, seq(v).filter(isState));
          case 'hpNow': {
            const before = o.hpNow;
            o.hpNow = Math.max(0, Math.min(E.hpMax(o), Math.round(num(v))));
            if (o.hpNow !== before) E.emitAttr(1, o, o.hpNow, o.hpNow - before);
            if (before > 0 && o.hpNow <= 0) E.onDeadly(o);
            if (o.hpNow > 0) E.fallen.delete(o); // set back to life by a script
            return;
          }
          case 'usedItems':
            o.usedItems = seq(v).map(num);
            return;
          case 'initItems':
            o.initItems = seq(v).map(num);
            return;
          case 'hurt':
            o.hurt = num(v);
            return;
          default:
            o.temps.set(a, v);
            return;
        }
      }
      if (isTeam(o)) {
        switch (a) {
          case 'cardsNow':
            return E.setHand(o, seq(v).filter(isCard));
          case 'cardsLib':
            o.cardsLib = seq(v).filter(isCard);
            return;
          case 'states':
            return E.setStates(o, seq(v).filter(isState));
          case 'selectLib1':
            o.selectLib1 = seq(v).filter(isCard);
            return;
          case 'selectLib2':
            o.selectLib2 = seq(v).filter(isCard);
            return;
          case 'createCount':
            o.createCount = num(v);
            return;
          case 'usedItems':
            o.usedItems = seq(v).map(num);
            return;
          default:
            o.temps.set(a, v);
            return;
        }
      }
      if (isCard(o)) {
        if (a === 'states') {
          // a removal must reach the client: the turn-end duration tick drops a card's cost states this way (Phantom's 24
          // "costs 1 less per card played"), and silently the hand kept showing the lowered cost into the next turns
          const next = seq(v).filter(isState);
          for (const st of o.states) if (!next.includes(st)) E.emitState(2, st);
          o.states = next;
          return;
        }
        o.temps.set(a, v);
        return;
      }
      if (isState(o)) {
        switch (a) {
          case 'disable':
            o.disable = num(v);
            break;
          case 'nowDuration':
            o.nowDuration = num(v);
            break;
          case 'nowStack': {
            const before = o.nowStack;
            o.nowStack = num(v);
            if (o.nowStack <= 0 && before > 0 && !isState(o.owner)) { // no stacks left: the state ends
              E.setStates(o.owner, E.statesOf(o.owner).filter((x) => x !== o));
              return;
            }
            break;
          }
          case 'seqValue': {
            const vals = seq(v).map(num);
            o.seq = vals.map((x, i) => ({ key: o.seq[i]?.key ?? `V${i}`, value: x, perStack: false }));
            break;
          }
          default:
            o.temps.set(a, v);
            return;
        }
        E.emitState(3, o);
      }
    };
    const judgeSide = (args: Value[], keys: string[]): number => {
      const [o, v, stg, ...opts] = args;
      if (!isCell(o)) return num(v);
      const marks = opts.map((x) => (isSym(x) ? symName(x) : ''));
      const stages = E.stageList(isSym(stg) ? symName(stg) : String(stg ?? ''));
      return E.judge(o, num(v), keys, stages, marks.find((m) => m === 'CEIL' || m === 'MIN1') ?? '', marks.includes('DERIVED'));
    };
    const filter = (list: Value, attr: Value, op: Value, val: Value, not = false) =>
      seq(list).filter((x) => cmp(getAttr(x, symName(attr)), symName(op), isSym(val) ? val : val) !== not);
    const sortBy = (list: Value, attr: Value, dir: Value) => {
      const a = symName(attr);
      const d = symName(dir) === 'DESC' ? -1 : 1;
      return [...seq(list)].map((x, i) => ({ x, i, k: num(getAttr(x, a)) })).sort((p, q) => (p.k - q.k) * d || p.i - q.i).map((p) => p.x);
    };
    const cellsOf = (t: BTeam, liveOnly: boolean) => [...t.cells].sort((a, b) => a.pos - b.pos).filter((c) => !liveOnly || live(c) || E.dying.has(c));
    const entriesFrom = (args: Value[], from: number): StateEntry[] => {
      const out: StateEntry[] = [];
      for (let i = from; i + 1 < args.length; i += 2) out.push({ key: symName(args[i]), value: num(args[i + 1]), perStack: false });
      return out;
    };

    return {
      // --- context
      theAtkTeam: () => E.ctx.atkTeam,
      theDefTeam: () => E.other(E.ctx.atkTeam),
      theAtkCell: () => E.ctx.atkCell ?? E.ctx.atkTeam,
      theDefCell: () => E.ctx.skillTarget,
      liveAtkCells: () => cellsOf(E.ctx.atkTeam, true),
      liveDefCells: () => cellsOf(E.other(E.ctx.atkTeam), true),
      allAtkCells: () => cellsOf(E.ctx.atkTeam, false),
      allDefCells: () => cellsOf(E.other(E.ctx.atkTeam), false),
      getNowSkill: () => E.ctx.nowSkill,
      getNowState: () => E.ctx.nowState,
      skillTarget: () => E.ctx.skillTarget ?? cellsOf(E.other(E.ctx.atkTeam), true)[0],
      stateOwner: ([s]) => (isState(s) ? s.owner : undefined),
      classOf: ([o]) => (isTeam(o) ? 1 : isCell(o) ? 2 : isCard(o) ? 3 : isState(o) ? 4 : 0),
      getBattleAttr: ([a]) => {
        switch (symName(a)) {
          case 'roundIdx':
            return E.roundIdx;
          case 'levelId':
            return E.opts.levelId ?? 0;
          case 'btlModel':
            return E.opts.btlModel ?? 'Normal';
          // tutorial levels (Leah's Coin 1002001 gives no coin there)
          case 'isGuide':
            return !!E.opts.isGuide;
          // the teams in turn order and the index of the one whose turn it is: 1014001 `team0=indexOf(sequence,seqIndex)`
          // ("获得当前行动的队伍", the acting team) and compares it with a team
          case 'sequence':
            return [...E.teams];
          case 'seqIndex':
            return Math.max(0, E.teams.indexOf(E.turnTeam ?? E.ctx.atkTeam));
          default:
            return 0;
        }
      },
      getGlobalConfig: ([k]) => num(E.cfg.globalStr(symName(k))),
      getConfigValue: ([t, id, f]) => num(E.cfg.table(symName(t))[num(id)]?.[symName(f)]),
      // --- attributes
      getCellAttr: ([o, a]) => (isCell(o) ? cellAttr(o, symName(a)) : getAttr(o, symName(a))),
      getTeamAttr: ([o, a]) => (isTeam(o) ? teamAttr(o, symName(a)) : getAttr(o, symName(a))),
      getCardAttr: ([o, a]) => (isCard(o) ? cardAttr(o, symName(a)) : 0),
      getStateAttr: ([o, a]) => (isState(o) ? stateAttr(o, symName(a)) : 0),
      getEquipAttr: ([c, a]) => {
        const card = isCard(c) ? c : undefined;
        const lv = card?.ownerCell?.equipLv ?? 1;
        return num(E.cfg.table('Cfg_EquipLvUp_Json')[(card?.skillId ?? 0) * 100 + num(lv)]?.[symName(a)] ?? 0);
      },
      setCellAttr: ([o, a, v]) => setAttr(o, symName(a), v),
      setTeamAttr: ([o, a, v]) => setAttr(o, symName(a), v),
      setCardAttr: ([o, a, v]) => setAttr(o, symName(a), v),
      setStateAttr: ([o, a, v]) => setAttr(o, symName(a), v),
      // --- states
      addState: (args) => {
        const [o, id, n] = args;
        if (!o || isSym(o) || isState(o)) return undefined;
        const entries = entriesFrom(args, 3);
        if (isCell(o)) {
          const self = selfScaledShieldRows(E.cfg).has(E.ctx.effRow); // Deathmatch already applied by the row: receiver (Curse) only
          for (const e of entries) if (e.key === 'LE18' && e.value > 0) {
            e.value = E.shieldGiven(o, e.value, self);
            if (num(id) !== STATE_SHIELD) continue;
            const room = E.shieldRoom(o);
            if (room <= 0) return o.states.find((s) => s.cfgId === STATE_SHIELD);
            e.value = Math.min(e.value, room);
          }
        }
        // 0 stacks add nothing (Charge at its limit; "used 0 times", state 44, after a card got its uses back), negative ones take
        // stacks away (908, Navigator's talent "-2 Attack when attacked"). Both used to count as +1.
        if (n === 0) return (o as BCell).states.find((s) => s.cfgId === num(id));
        return E.addState(o as Obj, num(id), num(n) || 1, entries);
      },
      giveShield: ([t, v, mark]) => (isCell(t) ? E.giveShield(t, num(v), isSym(mark) && symName(mark) === 'DERIVED') ?? undefined : undefined),
      lastingEffect: ([s, key, v]) => {
        if (!isState(s)) return;
        const k = symName(key);
        const e = s.seq.find((x) => x.key === k && x.perStack);
        if (e) e.value = num(v);
        else s.seq.push({ key: k, value: num(v), perStack: true });
      },
      getStateSum: ([o, key]) => (o && !isSym(o) ? E.stateSum(o as Obj, symName(key)) : 0),
      getStateMulti: ([o, key]) => (o && !isSym(o) ? E.stateMulti(o as Obj, symName(key)) : 1),
      stateFilter: ([l, a, op, v]) => filter(l, a, op, v),
      stateFilterNot: ([l, a, op, v]) => filter(l, a, op, v, true),
      // --- cards
      createCard: ([o, id]) => E.createCard(o, num(id)),
      createCardsByCellAndSkillType: ([c, ty]) => {
        if (!isCell(c)) return [];
        return E.heroSkills(c).filter((id) => num(E.cfg.table('Cfg_SkillDefine_Json')[id]?.skill_type) === num(ty)).map((id) => E.createCard(c, id));
      },
      cardFilter: ([l, a, op, v]) => filter(l, a, op, v),
      cardFilterNot: ([l, a, op, v]) => filter(l, a, op, v, true),
      cardSort: ([l, a, d]) => sortBy(l, a, d),
      drawCard: ([t, n]) => (isTeam(t) ? E.draw(t, num(n)) : undefined),
      refillCardsLib: ([t]) => (isTeam(t) ? E.refillLib(t) : undefined),
      replaceCard: ([t, oldC, newC]) => {
        if (!isTeam(t) || !isCard(oldC) || !isCard(newC) || oldC === newC) return;
        const i = t.cardsNow.indexOf(oldC);
        if (i < 0) return;
        newC.uid = oldC.uid;
        t.cardsNow[i] = newC;
        E.emit('ReplaceCardEvent', { newcard: E.bCard(newC, 3), teamid: t.teamid });
      },
      useCard: ([t, c]) => {
        if (!isTeam(t) || !isCard(c)) return;
        const by = E.ctx.nowSkill;
        if (by && by !== c && by.ownerCell === c.ownerCell && num(c.cfg.skill_type) === 7) c.parent = by;
        E.withCtx({ atkTeam: t, atkCell: c.ownerCell, nowSkill: c }, () => E.runEffect(num(c.cfg.inst_effect)));
      },
      // selectCard(n, kind): offer the team's selectLib1; n picks go to selectLib2 and the skill's afterChooseEffect runs. Every
      // script calls (1,1) "look at 3, take 1" or (1,2) "Choose: A or B" -- all pick ONE (the arguments were read the other way
      // round, so Choose cards did both and Cosmic Summon gave 6 cards). The chooser's dialog has ty 1 for both (with 2 the client asks
      // for the picked card's target, and these cards have none); kind 2 tells the OTHER client that the pick is played at once
      // (battle.ts choiceFor): with ty 1 it put the pick into the opponent's hand, as a card that is never played.
      selectCard: ([n, kind]) => E.requestChoice(1, Math.max(1, num(n) || 1), num(kind)),
      showCardsInLib: ([ty, t, cards]) => {
        if (isTeam(t)) E.emit('ShowCardInLibEvent', { ty: num(ty), teamid: t.teamid, cards: seq(cards).filter(isCard).map((c) => E.bCard(c, 8)) });
      },
      showCardDeath: ([t, cards]) => {
        if (isTeam(t)) E.emit('ShowCardDeadEvent', { teamid: t.teamid, cards: seq(cards).filter(isCard).map((c) => E.bCard(c, 6)) });
      },
      // replaceEXskill(cell, skillId): the cell's EX card becomes another skill (talent 110023003's skill 102331 copies an enemy
      // hero's EX). Same uid, so the client swaps it in place (ReplaceCardEvent -> PvpNCardController.AddCard2Cache).
      replaceEXskill: ([c, id]) => {
        const skill = num(id);
        if (!isCell(c) || !E.cfg.table('Cfg_SkillDefine_Json')[skill]) return;
        const t = c.team;
        const i = t.bigskills.findIndex((k) => k.ownerCell === c);
        const card = new BCard(i >= 0 ? t.bigskills[i].uid : `skillex${c.cellid.replace(/_/g, 'x')}`, skill, t, c);
        if (i >= 0) t.bigskills[i] = card;
        else t.bigskills.push(card);
        E.emit('ReplaceCardEvent', { newcard: E.bCard(card, 3), teamid: t.teamid });
      },
      // --- cells
      cellSort: ([l, a, d]) => sortBy(l, a, d),
      cellFilter: ([l, a, op, v]) => filter(l, a, op, v),
      taunt: ([l]) => {
        const cells = seq(l).filter(isCell);
        const t = cells.filter((c) => c.states.some((s) => !s.disable && num(s.cfg.mark) === 4));
        return t.length ? t : cells;
      },
      damageCal: ([k, t, v, af, df]) => (isCell(t) ? E.damage(num(k), t, num(v), symName(af), symName(df)) : [0]),
      healCal: ([k, t, v, f]) => (isCell(t) ? E.heal(num(k), t, num(v), f === undefined ? 'all' : symName(f)) : [0]),
      // judgeHeal: the amount a delayed heal (Restorative Spell & co., state 101031) will heal at the next turn start, where 5004
      // heals it with healCal (target modifiers, capped at max HP then). Capping it here at the HP missing when the card was played
      // made "heal 30" heal 12 when 12 were missing at the time.
      judgeHeal: ([t, v]) => {
        if (!isCell(t)) return [0];
        let x = num(v);
        const atk = E.ctx.atkCell;
        // the caster's heal bonus of the playing card's stages only (no card, e.g. a state's trigger: the general one)
        const stages = E.ctx.nowSkill && atk && E.ctx.nowSkill.ownerCell === atk ? E.ownStages('all') : [0];
        let m = 1;
        if (atk) for (const n of stages) m *= E.healFactor(atk, n);
        x = m < 1 ? Math.floor(x * m + 1e-9) : Math.ceil(x * m - 1e-9);
        return [Math.max(0, x)];
      },
      // One side of a hit / heal for scripts that need the number first (Engine.judge; docs/MODIFIER_AUDIT.md). Arguments: the hero
      // whose modifiers count, the value, the stage letters, then optional CEIL / MIN1 (rounding when it lowers the value) and
      // DERIVED (a value made from a hit just dealt). The final damageCal / healCal of such a value passes NONE.
      judgeDamage: (args) => judgeSide(args, ['LE5', 'LE34', 'LE35']),
      judgeTaken: (args) => judgeSide(args, ['LE7']),
      judgeHealing: (args) => judgeSide(args, ['LE9', 'LE35']),
      judgeReceived: (args) => judgeSide(args, ['LE11']),
      // A stored hit / heal landing (its state passed along: its card's stages, its installer's stats): Engine.delayDamage / delayHeal.
      delayDamage: ([t, v, st]) => (isCell(t) ? E.delayDamage(t, num(v), isState(st) ? st : E.ctx.nowState) : [0]),
      delayHeal: ([t, v, st]) => (isCell(t) ? E.delayHeal(t, num(v), isState(st) ? st : E.ctx.nowState) : [0]),
      // Stored energy landing: the script applied the energy rate (LE15 / LE16) when it stored it; changeCurAnger applied LE15 again.
      delayAnger: ([c, d]) => (isCell(c) ? E.addAnger(c, num(d), false, false) : undefined),
      revive: ([c]) => (isCell(c) ? E.revive(c) : undefined),
      addCellAnger: ([c, d]) => (isCell(c) ? E.addAnger(c, num(d)) : undefined),
      changeCurAnger: ([c, d]) => (isCell(c) ? E.addAnger(c, num(d)) : undefined),
      changeCurMP: ([t, d]) => {
        if (!isTeam(t)) return;
        const lim = num(E.cfg.globalStr('manaNowLimit')) || 10;
        t.manaNow = Math.max(0, Math.min(lim, t.manaNow + Math.round(num(d))));
        E.emitMp(t);
      },
      getMidDamage: () => E.midDamage,
      setMidDamage: ([v]) => {
        E.midDamage = num(v);
      },
      // useEffect(id, cell): the shared effect runs FOR that cell. Its scripts read the cell as theAtkCell() / theAtkTeam() (single
      // Frost 5047: `target=theAtkCell();`, and Frostbite discards from theAtkTeam()'s hand the attack cards that cell owns), so the
      // cell becomes the context's atk cell and team. Passing only `target` put Frost on the attacker instead of the target.
      useEffect: ([id, target]) => {
        if (isCell(target)) E.runEffect(num(id), { atkCell: target, atkTeam: E.teamOf(target) }, { target });
        else E.runEffect(num(id), {}, target === undefined ? {} : { target });
      },
      // --- show
      showPkgId: () => E.pkgSeq++,
      showPkgStart: ([id]) => {
        E.emit('ShowPkgStartFragment', { uid: num(id), skeffcfgid: E.ctx.effRow, skillid: E.ctx.nowSkill?.uid ?? '' });
        E.openPkgs.push(E.ctx.effRow);
      },
      showPkgEnd: ([id]) => {
        E.openPkgs.pop();
        E.emit('ShowPkgEndFragment', { uid: num(id), skeffcfgid: E.ctx.effRow, skillid: E.ctx.nowSkill?.uid ?? '' });
      },
      showHitFx: ([t]) => {
        // net ty 5 = FrameEvent.FxEffect (SkillEffectPerform.netAttribTypeToLocalAttribEvent, 6 entries): the row's hit effect,
        // sound and hit animation on that hero, no number. It was 0 = FrameEvent.NULL, which the client ignores: no such effect ever
        // played (the Valkyrie's golden sword, live report 2026-12-16).
        // Not on a hero this row already hit, healed or revived: that event plays the same effect, so it showed twice (Lockdown, Iron
        // Anchor, Sands of Time; live report 2026-12-17).
        for (const c of seq(t).filter(isCell)) if (!E.fxShown.has(c)) E.emitAttr(5, c, 0, 0);
      },
      log: ([v]) => {
        log.game(`battle ${E.battleId} script log: ${isSym(v) ? v.sym : JSON.stringify(v, (_k, x) => (x instanceof BCell ? x.cellid : x instanceof BCard ? x.uid : x instanceof BState ? x.uid : x instanceof BTeam ? x.teamid : x))}`);
      },
      // --- sequences
      emptySeq: () => [],
      size: ([l]) => seq(l).length,
      head: ([l]) => seq(l)[0],
      last: ([l]) => {
        const s = seq(l);
        return s[s.length - 1];
      },
      take: ([l, n]) => seq(l).slice(0, Math.max(0, num(n))),
      takeRight: ([l, n]) => (num(n) > 0 ? seq(l).slice(-num(n)) : []),
      dropRight: ([l, n]) => seq(l).slice(0, Math.max(0, seq(l).length - num(n))),
      rightAppend: ([l, x]) => [...seq(l), x],
      link: ([a, b]) => [...seq(a), ...seq(b)],
      union: ([a, b]) => [...seq(a), ...seq(b)],
      diff: ([a, b]) => {
        const rm = seq(b);
        const out: Value[] = [];
        const used = new Set<number>();
        for (const x of seq(a)) {
          const j = rm.findIndex((y, k) => !used.has(k) && (y === x || (typeof x !== 'object' && num(x) === num(y))));
          if (j >= 0) used.add(j);
          else out.push(x);
        }
        return out;
      },
      flatten: ([l]) => seq(l).flatMap((x) => seq(x)),
      indexOf: ([l, i]) => seq(l)[num(i)],
      indexWhere: ([l, x]) => seq(l).indexOf(x),
      shuffle: ([l]) => {
        const a = [...seq(l)];
        for (let i = a.length - 1; i > 0; i--) {
          const j = Math.floor(this.random() * (i + 1));
          [a[i], a[j]] = [a[j], a[i]];
        }
        return a;
      },
      // --- math
      toInt: ([v]) => Math.trunc(num(v)),
      toCeil: ([v]) => Math.ceil(num(v) - 1e-9),
      max: ([a, b]) => Math.max(num(a), num(b)),
      rand: ([a, b]) => {
        const lo = num(a);
        const hi = num(b);
        return lo + Math.floor(this.random() * (hi - lo + 1));
      },
      if: () => undefined,
    };
  }
}

// ------------------------------------------------------------------------------------------------ effect rows
interface EffRow {
  id: number;
  para1: string;
  para2: string;
  para3: string;
}
const effectCache = new WeakMap<Cfg, Map<number, EffRow[]>>();
function effectRows(cfg: Cfg, effectId: number): EffRow[] {
  let byEffect = effectCache.get(cfg);
  if (!byEffect) {
    byEffect = new Map();
    for (const r of Object.values(cfg.table('Cfg_SkillEffect_Json'))) {
      const e = num(r.effect_id);
      const list = byEffect.get(e) ?? [];
      list.push({ id: num(r.id), para1: String(r.para1 ?? ''), para2: String(r.para2 ?? ''), para3: String(r.para3 ?? '') });
      byEffect.set(e, list);
    }
    for (const l of byEffect.values()) l.sort((a, b) => a.id - b.id);
    effectCache.set(cfg, byEffect);
  }
  return byEffect.get(effectId) ?? [];
}

export { truthy };
