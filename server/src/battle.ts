// M2 battles: matchmaking (1443) -> battle start push (1111) -> server-authoritative turn loop (1112 events).
// Protocol: docs/PROTOCOL.md §3. Rules: battle/engine.ts (config scripts via battle/script.ts).
import fs from 'node:fs';
import { event } from './admin.ts';
import path from 'node:path';
import { on, type Session } from './game.ts';
import { log } from './log.ts';
import { config } from './config.ts';
import { table, globalStr, globalInts, withCfg } from './cfg.ts';
import { battleCfg, battleCfgVersion, sweepBattleCfgs } from './cfg_versions.ts';
import { root, withDefaults } from './proto.ts';
import { loadPlayer, savePlayer, addItem, ITEM_GOLD, type PlayerRecord } from './players.ts';
import { cardTypes, Engine, BTeam, BCell, BCard, NO_WINNER, ROUND_CAP, type Ev } from './battle/engine.ts';
import { applyAct, type Act } from './battle/replay.ts';
import { bossOpts, bossPlan, bossScore, bossTeams, BOSSES } from './boss.ts';
import { extendTurn, AWAY_SECS } from './battle/turnclock.ts';
import { matchCrystals, ITEM_CRYSTAL } from './economy.ts';
import { battleCheese, currentSeason } from './active.ts';
import { pstatsOf, RECENT_MAX, FRIEND_TYPES, PWD_TYPES } from './pstats.ts';
import { applyCardStars, cardsMsg, cardStar, recordCardBattle, deckCardIds } from './cards.ts';
import { battleTaskProgress, battleEndProgress, taskProgress } from './tasks.ts';
import { myCollectsOf } from './collects.ts';
import { battleMap, isMap } from './maps.ts';
import { isReleased } from './awards.ts';
import { applyResult, newArenaMsg, rankingMsg, rankedUnlocked, arenaOf, STANDARD, RANKED, PEAK } from './arena.ts';
import { isRankedMode, RANKED_QUEUE } from './rankedmode.ts';
import { shownName } from './names.ts';
import { matchesStopped } from './maintenance.ts';

interface TeamMeta {
  userId: number; // 0 = AI
  avatar: string;
  playerLv: number;
  equipLv: Map<string, number>;
  myCollects?: number[]; // card back, monument, emotes in use (collects.ts); the opponent sees them
  flashCards?: Record<string, number>; // item id -> flash card on it (PlayerRecord.flashCards), for BTeam.bagItems
}

interface Battle {
  battleId: string;
  battleType: number;
  engine: Engine;
  /** test only (MT_TEST_FULL_EX): the turn whose energy was already filled */
  exFilledFor?: string;
  /** Turn whose clock (response1117) was sent, and when that turn ends (ms). */
  clockFor?: string;
  turnEndsAt?: number;
  turnBegan?: number;
  /** Cards played in this turn, and the players whose last turn ran out without one (battle/turnclock.ts). */
  turnCards?: number;
  away?: Set<BTeam>;
  meta: Map<BTeam, TeamMeta>;
  /** Human players' connections (AI teams have none). Re-bound on reconnect. */
  sessions: Map<BTeam, Session>;
  /** Humans whose battle scene is loaded (request1605 ty 1). */
  ready: Set<BTeam>;
  started: boolean;
  finished?: boolean;
  surrendered?: boolean;
  aiTimer?: ReturnType<typeof setTimeout>;
  /** Spectators (request1130), by userId: they get every frame with both hands masked. */
  /** Spectators already counted for the "spectate N battles" task. */
  spectateCounted?: Set<number>;
  watchers?: Map<number, { s: Session; name: string; team: string }>; // team: the watched player's (the spectator's "my team")
  /** The trial setup (BattleType.Trial), for the sandbox menu and its reset. */
  trial?: Trial;
  /** Users that sent an emote in this battle (event task: send emotes in N matches). */
  emoted?: Set<number>;
  /** Teams that asked to skip this turn's hero chat (request1123). */
  skipChat?: Set<string>;
  timerFor?: string;
  lastShow?: number;
  /** Mulligan: the player's offered opening hand until DiscardEvent (or the deadline). */
  /** Mulligan: each human's offered opening hand until its DiscardEvent (or the deadline). */
  inits?: Map<BTeam, BCard[]>;
  initDeadline?: number;
  /** Humans that answered the mulligan. */
  initDone?: Set<BTeam>;
  startEvents?: Ev[];
  clientBusyUntil?: number;
  turnTimer?: ReturnType<typeof setTimeout>;
  /** How to rebuild this battle after a server restart (see battle/replay.ts). */
  rec: BattleRec;
}

/**
 * A deck that does not come from the player's saved lineup (Draft mode, peak.ts): heroes in board order with their gear and
 * talent, and the battle items (Cfg_Item ids).
 */
export interface Deck {
  heroes: { heroId: number; lv: number; skin: number; equipId: number; equipLv: number; talentId: number }[];
  items: number[];
}

/** A team as it was set up: a human (snapshot of the player data the team was built from) or a Cfg_ArenaNPC AI; either may
 *  fight with a given deck instead of its own (Draft). */
type TeamSpec = ({ human: Pick<PlayerRecord, 'userId' | 'nickname' | 'avatar' | 'playerLv' | 'roles' | 'equips' | 'lineups'> } | { npc: number })
  & { deck?: Deck };
interface BattleRec {
  battleId: string;
  battleType: number;
  seed: number;
  /** Teams in engine order (index 0 moves first). */
  teams: TeamSpec[];
  mulligan: boolean;
  drawInit: number;
  actions: Act[];
  /** The card data it is played with (cfg_versions.ts). */
  cfg?: string;
  /** Played with flat "DEF" damage (Engine opts.defStages); older battles replay with the old numbers. Not needed from 2026-12-25 on. */
  flatDef?: true;
  /** The battle map both players see (a Cfg_Item id, maps.ts). Unset = an older battle or the tutorial: the default map. */
  map?: number;
  /** Ranked Standard (rankedmode.ts): the result moves the Standard rank. Unset = casual. */
  ranked?: boolean;
  /** Tutorial level (Cfg_NewerLevel id, tutorial.ts): battle type 4, levelId for the scripts, its draw counts and turn time. */
  tutorial?: number;
  /** Skin trial setup (the same object as Battle.trial: the trial menu's changes are saved with the next action). A trial
   *  restored after a server restart without it ignored Reset, Select Gear and Select Item. */
  trial?: Trial;
  /** Boss battle (boss.ts): which boss. */
  boss?: string;
}

// Live battles are stored here after every action and rebuilt from it at startup (restoreBattles).
const battleDir = path.join(config.dataDir, 'battles');
fs.mkdirSync(battleDir, { recursive: true });
const recFile = (id: string) => path.join(battleDir, `${id}.json`);
function saveRec(b: Battle) {
  try {
    fs.writeFileSync(recFile(b.battleId), JSON.stringify(b.rec));
  } catch (err) {
    log.warn(`battle ${b.battleId}: could not save (${err})`);
  }
}

/** Every state change of a battle goes through here: recorded (with the RNG state it starts from), applied, saved. */
function act(b: Battle, a: Act): number {
  a.rng = b.engine.rngState;
  b.rec.actions.push(a);
  const err = applyAct(b.engine, b, a);
  saveRec(b);
  return err;
}
const ti = (b: Battle, t: BTeam) => b.engine.teams.indexOf(t);

const battles = new Map<number, Battle>(); // by userId
let nextBattle = 1;

// ------------------------------------------------------------------------------------------------ teams
function makeCell(team: BTeam, pos: number, heroId: number, lv: number, roleuid: string, skin: number, equipId: number): BCell {
  const h = table('Cfg_Hero_Json')[heroId] ?? {};
  const row = table('Cfg_HeroLvUp_Json')[heroId * 100 + lv] ?? table('Cfg_HeroLvUp_Json')[heroId * 100 + 1] ?? {};
  const hp = Number(row.hpMax) || 100;
  return new BCell(team, `${team.teamid}_${pos}`, pos, heroId, lv, hp, hp, Number(row.attack) || 10, Number(h.init_anger) || 0,
    Number(h.max_anger) || 100, skin || heroId * 10, roleuid, equipId ? [equipId] : [], 0);
}

/** The team's battle items as Cfg_Item ids, for BTeam.items: the client keeps them as Team.Items and the result screen
 *  (UIBattleResultInfoHeroPos.InitItem -> CommonCardSimple.Init -> InitByItemID) draws one card per item from them. */
const teamItems = new WeakMap<BTeam, number[]>();
/** The lineup's item slots as they are (0 = empty slot), for BTeam.bagItems: PvpSceneModel.InitFlashCards keeps one flash
 *  card per entry and assumes 3 when the list is empty, which overflows CheckSameFlashCardTypeIndex's 10 slots with 4 heroes
 *  (the port's battle setup stopped part-way), so two entries always. BTeam.items stays the real items only (teamItems). */
const teamSlots = new WeakMap<BTeam, number[]>(); // always 2 entries
function setItems(t: BTeam, itemIds: number[]) {
  const slots = itemIds.map((id) => (id && table('Cfg_Item_Json')[id] ? id : 0));
  while (slots.length < 2) slots.push(0); // a lineup saved without items has itemsid []
  teamSlots.set(t, slots);
  const ids = itemIds.filter((id) => id && table('Cfg_Item_Json')[id]);
  teamItems.set(t, ids);
  t.initItems = itemSkills(ids);
}

/** Battle items are stored as their card skill (Cfg_Item.para1); the deck script turns team initItems into cards. */
function itemSkills(itemIds: number[]): number[] {
  return itemIds.map((id) => Number(table('Cfg_Item_Json')[id]?.para1) || 0).filter((id) => id && table('Cfg_SkillDefine_Json')[id]);
}

function finishTeam(t: BTeam) {
  // Dev: MT_START_ANGER=100 starts every hero with that much energy (EX testing).
  if (process.env.MT_START_ANGER) for (const c of t.cells) c.anger = Math.min(c.angerMax, Number(process.env.MT_START_ANGER) || 0);
  t.manaBase = Number(globalStr('initMana')) || 3;
  t.manaNow = t.manaBase;
  // EX skill per hero (skill_type 3), usable when the hero's energy is full. A talent brings its own skill list (Cfg_HeroTalent.skill).
  for (const c of t.cells) {
    const list = (c.talent && String(table('Cfg_HeroTalent_Json')[c.talent]?.skill ?? '')) || String(table('Cfg_Hero_Json')[c.heroId]?.skills ?? '');
    const ids = list.split(';').map(Number);
    const ex = ids.find((id) => Number(table('Cfg_SkillDefine_Json')[id]?.skill_type) === 3);
    if (ex) t.bigskills.push(new BCard(`skillex${c.cellid.replace(/_/g, "x")}`, ex, t, c));
  }
}

/** Fill a team from a given deck (Draft). */
function deckTeam(t: BTeam, deck: Deck): BTeam {
  deck.heroes.slice(0, 4).forEach((h, i) => {
    const c = makeCell(t, i + 1, h.heroId, h.lv, `${t.teamid}_${h.heroId}`, h.skin, h.equipId);
    c.equipLv = h.equipLv || 1;
    c.talent = h.talentId || 0;
    t.cells.push(c);
  });
  setItems(t, deck.items);
  finishTeam(t);
  return t;
}

function playerTeam(p: PlayerRecord, deck?: Deck): BTeam {
  const t = new BTeam(String(p.userId), false, shownName(p.userId, p.nickname));
  if (deck) return deckTeam(t, deck);
  const lineup = p.lineups.find((l) => l.used === 1 && l.itype === 1) ?? p.lineups[0];
  (lineup?.members ?? []).forEach((m, i) => {
    const r = p.roles.find((x) => x.roleuid === m.roleuid);
    if (!r) return;
    const c = makeCell(t, i + 1, r.rolecfgid, r.rolelv, r.roleuid, r.skin, m.equipId);
    c.equipLv = p.equips.find((x) => x.equipId === m.equipId)?.equipLv ?? 1;
    c.talent = m.talentId || r.talentInUse || 0;
    c.flashCard = r.flashCard ?? 0;
    t.cells.push(c);
  });
  setItems(t, lineup?.itemsid ?? []);
  finishTeam(t);
  return t;
}

/**
 * Lineup strength for matchmaking ("lineupStar"): 100 per hero level + 30 per gear level of the active lineup. Cfg_LineupStarMatch
 * maps it to the AI intensity to look for (aiIntensity); the NPC band with the closest Cfg_ArenaNPC.lineupIntensity is used.
 */
export function lineupStar(p: PlayerRecord): number {
  const lineup = p.lineups.find((l) => l.used === 1 && l.itype === 1) ?? p.lineups[0];
  let s = 0;
  for (const m of lineup?.members ?? []) {
    s += 100 * (p.roles.find((r) => r.roleuid === m.roleuid)?.rolelv ?? 1);
    s += 30 * (p.equips.find((e) => e.equipId === m.equipId)?.equipLv ?? 0);
  }
  return s;
}

function aiTeam(strength = 0): { team: BTeam; npc: Record<string, unknown> } {
  const npc = pickNpc(strength);
  return { team: npcTeam(npc), npc };
}

/**
 * AI opponent = a Cfg_ArenaNPC row. The client requires it: for an AI team, Team.LangNickName parses teamid as the NPC id and
 * shows that row's name. Matchable PvP AIs have matchNpc = 1 and isPvpAI = 1; lineupIntensity is their strength (0 = scripted
 * NPCs), picked by the player's lineupStar.
 */
export function pickNpc(strength: number): Record<string, unknown> {
  const npcs = Object.values(table('Cfg_ArenaNPC_Json')).filter((r) => r.matchNpc === 1 && r.isPvpAI === 1);
  const row = Object.values(table('Cfg_LineupStarMatch_Json')).find((r) => Number(r.lineupStarLowerInterval) <= strength
    && strength <= Number(r.lineupStarUpperInterval));
  const want = Number(row?.aiIntensity) || 0;
  const bands = [...new Set(npcs.map((r) => Number(r.lineupIntensity)))];
  const best = bands.reduce((a, b) => (Math.abs(b - want) < Math.abs(a - want) ? b : a), bands[0]);
  const band = npcs.filter((r) => Number(r.lineupIntensity) === best);
  return band[Math.floor(Math.random() * band.length)];
}

function npcTeam(npc: Record<string, unknown>, deck?: Deck): BTeam {
  const t = new BTeam(String(npc.id), true, String(npc.name_language ?? ''), Number(npc.triggerevent) || 0);
  if (deck) return deckTeam(t, deck);
  for (let i = 0; i < 4; i++) {
    const heroId = Number(npc[`heroId${i}`]);
    if (!heroId) continue;
    const c = makeCell(t, i + 1, heroId, Number(npc[`heroLv${i}`]) || 1, `${t.teamid}_${heroId}`, Number(npc[`heroSkin${i}`]) || 0, Number(npc[`equip${i}`]) || 0);
    c.equipLv = Number(npc[`equipLv${i}`]) || 1;
    t.cells.push(c);
  }
  setItems(t, [Number(npc.prop1) || 0, Number(npc.prop2) || 0]);
  finishTeam(t);
  return t;
}

const npcMeta = (npc: Record<string, unknown>): TeamMeta => ({ userId: 0, avatar: String(npc.portrait ?? ''), playerLv: 1, equipLv: new Map() });
const snapshot = (p: PlayerRecord) => ({ userId: p.userId, nickname: p.nickname, avatar: p.avatar, playerLv: p.playerLv,
  roles: p.roles, equips: p.equips, lineups: p.lineups });

// ------------------------------------------------------------------------------------------------ messages
// hpmax / atk are the bases: the client adds the cell's and team's LE1-LE4 buffs itself (Engine.atkNow / hpMax).
function bCell(e: Engine, c: BCell) {
  return {
    roleuid: c.roleuid, pos: c.pos, cellid: c.cellid, name: '', hpmax: c.hpBase, hpnow: c.hpNow, anger: c.anger,
    angermax: c.angerMax, atk: c.atkBase, heroid: c.heroId, career: Number(table('Cfg_Hero_Json')[c.heroId]?.heroType) || 0,
    lastdamage: 0, lv: c.lv, states: c.states.map((s) => e.bStateMsg(s)),
    equips: c.initItems.map((id) => ({ equipId: id, equipLv: c.equipLv })), skin: c.skin, flashCard: c.flashCard, talentId: c.talent,
  };
}

function bTeam(b: Battle, t: BTeam, withInit = false, viewer?: BTeam | { watching: BTeam }) {
  // A spectator's client treats the watched player (PvpSceneModel.WatcherUserID) as its own team and draws that hand face up, so
  // it gets that hand and not the other one; masking both showed every card as MASK_CARD (a hand of "Tear of Bonds").
  const hide = viewer && 'watching' in viewer ? viewer.watching !== t : !!viewer && viewer !== t && masking(b);
  const card = (c: BCard, ty: number) => (hide ? { ...b.engine.bCard(c, ty), cardid: MASK_CARD, states: [] } : b.engine.bCard(c, ty));
  const e = b.engine;
  const m = b.meta.get(t)!;
  return {
    // manamax = the base without the max-mana states: the client keeps it as Team.baseManaMax and shows baseManaMax + its own sum of
    // LE30 (states 26 / 27, Team.UpdateManaMax). Sending the total counted every LE30 twice (live: 7/11 with a max of 9).
    mananow: t.manaNow, manamax: t.manaBase, teamid: t.teamid, cardnum: t.cardsLib.length, nickname: t.nickname,
    states: t.states.map((s) => e.bStateMsg(s)), cells: t.cells.map((c) => bCell(e, c)), bigskills: t.bigskills.map((c) => e.bCard(c, 0)),
    nowskills: withInit ? [] : t.cardsNow.map((c) => card(c, 0)), // during the mulligan the hand is the offer (initskills)
    initskills: withInit && b.inits?.get(t) ? b.inits.get(t)!.map((c) => card(c, 4)) : [],
    initendtime: withInit && b.inits?.get(t) ? b.initDeadline ?? 0 : 0, playerLv: m.playerLv, initItems: t.initItems,
    avatar: m.avatar, matchScore: 0, signature: '', isAI: t.isNPC,
    // only real items: the result screen draws one card per entry, and empty ones showed as a blank column labelled
    // "Temporary summon" on the 2.1 APK (checked on the emulator, 2026-12-06)
    items: (!t.isNPC && b.trial?.items) || (teamItems.get(t) ?? []), rank: 0,
    // the lineup's item slots with their flash cards (empty slot = item 0). The 2.1 client (PvpSceneModel.InitFlashCards)
    // keeps one flash card per entry and assumes 3 empty ones when the list is empty; CheckSameFlashCardTypeIndex has 10
    // slots for heroes + their gear + these, so with 4 heroes an empty list overflows it (battle setup stops part-way).
    bagItems: (teamSlots.get(t) ?? [0, 0]).map((itemid) => ({ itemid, itemnum: itemid ? 1 : 0, flashCard: itemid ? m.flashCards?.[itemid] ?? 0 : 0 })),
    // the cosmetics, with the battle's map in place of the player's own choice
    myCollects: [...(m.myCollects ?? []).filter((id) => !isMap(id)), ...(b.rec.map ? [b.rec.map] : [])],
    isDifficultUp: false, difficultUpIds: [], cardsLib: hide ? [] : e.libCards(t), // the own draw pile (sorted); the other side's stays hidden
  };
}

/** Engine events -> google.protobuf.Any list for response1112.srvevents. */
function packEvents(evs: Ev[]) {
  const out: { type_url: string; value: Uint8Array }[] = [];
  for (const ev of evs) {
    const t = root.lookupType(`Protocol.${ev.type}`);
    const err = t.verify(ev.body);
    if (err) log.warn(`battle event ${ev.type}: ${err}`);
    out.push({ type_url: `type.googleapis.com/Protocol.${ev.type}`, value: t.encode(t.fromObject(ev.body)).finish() });
  }
  return out;
}

function teamsLine(e: Engine) {
  return e.teams.map((t) => `${t.teamid}: hp ${t.cells.map((c) => c.hpNow).join('/')} mana ${t.manaNow}/${e.manaMax(t)} hand ${t.cardsNow.length} lib ${t.cardsLib.length}`).join(' | ');
}

/**
 * How long the client needs to animate a batch of events. The client never reports when it is done (it only sends
 * 1111-1113/1118/1121-1123/1130/1140 in battle), so the server paces AI actions by this estimate.
 */
function showTime(evs: Ev[]): number {
  let ms = 0;
  for (const e of evs) {
    if (e.type === 'SkillStartFragment') ms += 1100; // card fly + cast animation
    else if (e.type === 'ShowPkgStartFragment') ms += 80;
    else if (e.type === 'AttributeEvent' && (e.body.ty === 1 || e.body.ty === 5)) ms += 150; // hp / damage numbers (overlap)
    else if (e.type === 'CardGroupEvent') ms += 80 * ((e.body.cards as unknown[])?.length ?? 1);
    else if (e.type === 'TurnEvent') ms += 1200; // "your turn" banner + draws
    // StateEvents (buff icons) play alongside the rest: no time of their own
  }
  return Math.min(15000, ms);
}

/** The client plays events as a queue: track when it will be done with everything sent so far. */
function queueShow(b: Battle, evs: Ev[]) {
  b.lastShow = showTime(evs);
  b.clientBusyUntil = Math.max(Date.now(), b.clientBusyUntil ?? 0) + b.lastShow;
}
/** Wait until the client should be done animating, at most 20 s (in PvP nothing else throttles the estimate). MT_FAST=1: no
 * waiting (headless tests). */
const untilClientIdle = (b: Battle, extra: number) => process.env.MT_FAST ? 50 : Math.min(20000, Math.max(0, (b.clientBusyUntil ?? 0) - Date.now())) + extra;

/**
 * Anti-cheat: a player never receives the opponent's hand. In that player's copy of the stream, the opponent's NewCard /
 * InitCard / ReplaceCard / CardLib cards carry MASK_CARD (a valid card id: the client's ParseCardData needs one; the opponent's
 * hand is drawn face down). Played cards still reveal themselves (RemoveCard and SkillStartFragment carry the real card).
 * Only in PvP; MT_SHOW_HANDS=1 turns it off.
 */
const MASK_CARD = 1000;
const MASK_TYS = new Set([1, 3, 4, 5, 8]);
/** ShowChooseOneEvent tells the OTHER player which card was taken; the chooser's client closed its own choice already. */
/** The other player's copy of a "Choose: A or B" (kind 2): the pick is played, not taken into the hand (engine.ts selectCard). */
const choiceFor = (ev: Ev, myTeam: string): Ev => (ev.type === 'ShowChooseCardEvent' && ev.body.teamid !== myTeam && ev.body.kind === 2
  ? { type: ev.type, body: { ...ev.body, ty: 2 } } : ev);
const notMyChoice = (evs: Ev[], myTeam: string) => evs.map((ev) => choiceFor(ev, myTeam)).filter((ev) => !(ev.type === 'ShowChooseOneEvent' && ev.body.teamid === myTeam && !ev.body.toChooser));
/** Spectators and Battle TV replays never make the choice, so every "Choose: A or B" (kind 2) is a played pick for them, the
 *  watched player's too. With ty 1 the client put the picked offer card into that hand (DoShowChooseOneEvent -> ClearNoChooseCard)
 *  next to the card the effect really creates: a Blank Scroll showed its scroll twice to spectators (live report 2026-12-11). */
const watchedChoices = (evs: Ev[]): Ev[] => evs.map((ev) => (ev.type === 'ShowChooseCardEvent' && ev.body.kind === 2
  ? { type: ev.type, body: { ...ev.body, ty: 2 } } : ev));
export function maskFor(evs: Ev[], myTeam: string, watcher = false): Ev[] {
  evs = watcher ? watchedChoices(evs) : notMyChoice(evs, myTeam);
  return evs.flatMap((ev): Ev | Ev[] => {
    const tid = ev.body.teamid;
    if (tid === undefined || tid === myTeam) return ev;
    if (ev.type === 'ShowChooseCardEvent') return choiceFor(ev, myTeam);
    if (ev.type === 'CardGroupEvent') {
      const all = ev.body.cards as { cardid: number; ty: number }[];
      const cards = all.map((c) => (MASK_TYS.has(c.ty) ? { ...c, cardid: MASK_CARD, states: [] } : c));
      // A card leaving the other hand is revealed first: the client's RemoveCard ignores the card it carries (PvpCardModel
      // .RemoveCard looks the uid up and drops it), and the played-card flip shows the hand's own card object
      // (PvpEnemyCardView.PlayFlopCardAnim -> FlipStart(this.card)), which was the face-down MASK_CARD: every card the opponent
      // played showed as Tear of Bonds. ReplaceCard (ty 3, same uid) swaps that object for the real card in place
      // (PvpCardModel.ReplaceCard -> PvpBaseCardView.ResetCardData; PvpEnemyCardView.DoReplaceCard only refreshes, it stays face down).
      const removed = all.filter((c) => c.ty === 2);
      const body = { ...ev.body, cards };
      // One event per card: the client goes on after a ReplaceCard only when it was the last card of its event (PvpNCardController
      // .GetCardDataFromCache), so two or more in one event hang its card queue for good (frozen battle after the opponent swapped
      // 2+ starting cards, or discarded a hand: Thunder Fist's EX).
      return [...removed.map((c) => ({ type: ev.type, body: { ...ev.body, cards: [{ ...c, ty: 3 }] } })), { type: ev.type, body }];
    }
    if (ev.type === 'ReplaceCardEvent') {
      if (String((ev.body.newcard as { uid?: string }).uid ?? '').startsWith('skillex')) return ev; // EX cards are public
      return { type: ev.type, body: { ...ev.body, newcard: { ...(ev.body.newcard as object), cardid: MASK_CARD, states: [] } } };
    }
    if (ev.type === 'CardLibEvent') return { type: ev.type, body: { ...ev.body, cards: [] } }; // the client only reads num for the other team
    // revealed library cards: face down but the same count (the client animates each one; an empty list could hold its queue)
    if (ev.type === 'ShowCardInLibEvent') {
      const cards = (ev.body.cards as { cardid: number }[]).map((c) => ({ ...c, cardid: MASK_CARD, states: [] }));
      return { type: ev.type, body: { ...ev.body, cards } };
    }
    return ev;
  });
}
const masking = (b: Battle) => humans(b).length > 1 && !process.env.MT_SHOW_HANDS;

/** Send the pending engine events to every human in the battle (response1112 push), except `except`; returns `except`'s copy. */
function flush(b: Battle, except?: Session) {
  const evs = b.engine.takeEvents();
  queueShow(b, evs);
  if (!evs.length) return [];
  log.game(`battle ${b.battleId}: ${evs.length} events [${summarize(evs)}] => ${teamsLine(b.engine)}`);
  let mine: ReturnType<typeof packEvents> = [];
  const masked = masking(b);
  for (const [t, s] of b.sessions) {
    const packed = packEvents(masked ? maskFor(evs, t.teamid) : notMyChoice(evs, t.teamid));
    if (s === except) mine = packed;
    else s.send(1112, { srvevents: packed });
  }
  if (b.watchers?.size) {
    const byTeam = new Map<string, ReturnType<typeof packEvents>>();
    for (const w of b.watchers.values()) {
      if (!byTeam.has(w.team)) byTeam.set(w.team, packEvents(maskFor(evs, w.team, true)));
      w.s.send(1112, { srvevents: byTeam.get(w.team)! });
    }
  }
  return mine;
}

function summarize(evs: Ev[]) {
  const out: string[] = [];
  for (const e of evs) {
    if (e.type.endsWith('Fragment')) continue;
    if (e.type === 'AttributeEvent' && e.body.ty !== 5) {
      out.push(`Attr${e.body.ty}(${e.body.defcell}=${e.body.fvalue}/${e.body.fvalueshow})`);
      continue;
    }
    if (e.type === 'CardGroupEvent') {
      const cs = e.body.cards as { cardid: number; ty: number }[];
      out.push(`Cards(${e.body.teamid}:${cs.map((c) => `${c.cardid}/${c.ty}`).join(' ')})`);
      continue;
    }
    if (e.type === 'CardLibEvent' || e.type === 'TurnEvent' || e.type === 'ResumeMPEvent') {
      out.push(`${e.type.replace('Event', '')}(${JSON.stringify(e.body).slice(1, -1).replace(/"/g, '')})`);
      continue;
    }
    const s = e.type.replace('Event', '');
    if (out[out.length - 1]?.startsWith(s)) {
      const m = /x(\d+)$/.exec(out[out.length - 1]);
      out[out.length - 1] = `${s} x${m ? Number(m[1]) + 1 : 2}`;
    } else out.push(s);
  }
  return out.join(', ');
}

/** Decode request1112.clntevents (google.protobuf.Any) into {type, body}. */
function unpackEvents(list: unknown): { type: string; body: Record<string, unknown> }[] {
  const out: { type: string; body: Record<string, unknown> }[] = [];
  for (const a of (list as { type_url?: string; value?: Uint8Array | string }[]) ?? []) {
    const name = String(a.type_url ?? '').split('/').pop() ?? '';
    try {
      const t = root.lookupType(name);
      const bytes = typeof a.value === 'string' ? Buffer.from(a.value, 'base64') : (a.value ?? new Uint8Array());
      out.push({ type: name.replace(/^Protocol\./, ''), body: t.toObject(t.decode(bytes), { defaults: true }) as Record<string, unknown> });
    } catch (e) {
      log.warn(`battle: cannot decode client event ${name}: ${(e as Error).message}`);
    }
  }
  return out;
}

// ------------------------------------------------------------------------------------------------ flow
const humans = (b: Battle) => b.engine.teams.filter((t) => !t.isNPC);
const isAuto = (t: BTeam) => t.isNPC || config.autoplay;
function teamOfUser(b: Battle, userId: number): BTeam | undefined {
  return b.engine.teams.find((t) => b.meta.get(t)?.userId === userId);
}

function humanMeta(p: PlayerRecord): TeamMeta {
  return { userId: p.userId, avatar: p.avatar, playerLv: p.playerLv, equipLv: new Map(), myCollects: myCollectsOf(p), flashCards: p.flashCards };
}

/** Shop "Try" (request1501 ty 9 = BattleType.Trial): a practice battle with one hero wearing a skin. */
const TRIAL = 9;
/** BattleType.Activity_Battle: an event task's challenge (request2509, events.ts). */
export const ACTIVITY_BATTLE = 15;
interface Trial {
  /** The tried hero; for a map the first hero of the player's team (the one the trial menu changes). */
  cfgid: number;
  skinId: number;
  /** A battle map is tried (its Cfg_Item id): the player's own team fights the dummies on it. */
  map?: number;
  /** Sandbox changes from the trial menu (1505-1507), by hero id; applied in place and kept for a reset (1504). */
  equips?: Record<string, number>;
  talents?: Record<string, number>;
  order?: string[];
  items?: number[];
  /** This battle opened with 8 cards (trialTeams). Fixed at its start: gear and items picked later must not change how it is rebuilt. */
  openAll?: boolean;
  /** The opponent's Cfg_ArenaNPC row (set by older builds; now always the second trialLineup entry). */
  npc?: number;
}

/**
 * Skin trials are played with training dummies (H099, the stitched plush dog): GlobalConfig trialLineup = "7001;7002", two
 * Cfg_ArenaNPC lineups of four dummies at level 10. The first is the player's side (its slot 1 carries gear: the tried hero's
 * slot), the second the opponent.
 */
const trialLineup = () => {
  const ids = globalInts('trialLineup').filter((id) => table('Cfg_ArenaNPC_Json')[id]);
  return { own: ids[0], foe: ids[1] ?? ids[0] };
};

/**
 * The player's record as the trial sees it: the tried hero wears the skin; a hero not owned replaces the first lineup slot at
 * level 1 and keeps that slot's gear. Only the battle's copy changes, so the snapshot in the battle file replays the
 * same team after a server restart.
 */
function trialRecord(p: PlayerRecord, t: Trial): PlayerRecord {
  const q = structuredClone(p);
  const lineup = q.lineups.find((l) => l.used === 1 && l.itype === 1) ?? q.lineups[0];
  if (t.map) {
    // the team as it is; a gap gets a dummy (the trial menu only works with four heroes)
    const own = table('Cfg_ArenaNPC_Json')[trialLineup().own ?? 0];
    if (lineup) lineup.members = lineup.members.filter((m) => q.roles.some((r) => r.roleuid === m.roleuid));
    for (let i = lineup?.members.length ?? 4; own && lineup && i < 4; i++) addDummy(q, lineup.members, own, i);
    return trialChanges(q, lineup, t);
  }
  let role = q.roles.find((r) => r.rolecfgid === t.cfgid);
  if (!role) {
    role = { roleuid: `trial_${t.cfgid}`, rolecfgid: t.cfgid, rolelv: 1, skin: t.skinId, skins: t.skinId ? [t.skinId] : [] };
    q.roles.push(role);
  }
  if (t.skinId) role.skin = t.skinId; // 0 = the hero card's "Trial" button: the hero's own skin
  if (lineup && !lineup.members.some((m) => m.roleuid === role.roleuid)) {
    if (lineup.members.length) lineup.members[0] = { ...lineup.members[0], roleuid: role.roleuid, talentId: 0 };
    else lineup.members.push({ roleuid: role.roleuid, equipId: 0, talentId: 0 });
  }
  // the allies are training dummies (the trialLineup player row): the tried hero keeps its own slot (gear, talent), the other
  // three slots get a dummy each (own roleuid, so "Move hero" can still order them)
  const own = table('Cfg_ArenaNPC_Json')[trialLineup().own ?? 0];
  if (lineup && own) {
    const at = Math.max(0, lineup.members.findIndex((m) => m.roleuid === role.roleuid));
    const keep = lineup.members[at];
    lineup.members = [0, 1, 2, 3].map((i) => {
      if (i === at) return keep;
      const hero = Number(own[`heroId${i}`]) || 0;
      if (!hero) return null;
      const roleuid = `trial_dummy_${i + 1}`;
      q.roles.push({ roleuid, rolecfgid: hero, rolelv: Number(own[`heroLv${i}`]) || 1, skin: Number(own[`heroSkin${i}`]) || 0, skins: [] });
      return { roleuid, equipId: 0, talentId: 0 };
    }).filter((m): m is NonNullable<typeof m> => !!m);
    // The tried hero always has gear: the trialLineup row's slot gear (equip0, 109909 at level 10) when its slot had none (a hero
    // not owned takes slot 1, which may have no gear). With dummy allies the deck was only that hero's five cards (live report
    // 2026-12-06: "the deck contains only five cards ... no gear or items").
    const tried = lineup.members.find((m) => m.roleuid === role.roleuid);
    const gear = Number(own.equip0) || 0;
    if (tried && !tried.equipId && gear) {
      tried.equipId = gear;
      if (!q.equips.some((e) => e.equipId === gear)) q.equips.push({ equipId: gear, equipLv: Number(own.equipLv0) || Number(globalStr('trialEquipLv')) || 10 });
    }
  }
  return trialChanges(q, lineup, t);
}

/** A training dummy (slot i of the trialLineup player row) at the end of a trial team. */
function addDummy(q: PlayerRecord, members: PlayerRecord['lineups'][number]['members'], own: Record<string, unknown>, i: number) {
  const hero = Number(own[`heroId${i}`]) || 0;
  if (!hero) return;
  const roleuid = `trial_dummy_${i + 1}`;
  q.roles.push({ roleuid, rolecfgid: hero, rolelv: Number(own[`heroLv${i}`]) || 1, skin: Number(own[`heroSkin${i}`]) || 0, skins: [] });
  members.push({ roleuid, equipId: 0, talentId: 0 });
}

/** What was picked in the trial menu: gear, talents, order, items. */
function trialChanges(q: PlayerRecord, lineup: PlayerRecord['lineups'][number] | undefined, t: Trial): PlayerRecord {
  if (lineup) {
    for (const m of lineup.members) {
      const hero = q.roles.find((r) => r.roleuid === m.roleuid)?.rolecfgid ?? 0;
      if (t.equips?.[hero]) {
        m.equipId = t.equips[hero];
        if (!q.equips.some((e) => e.equipId === m.equipId)) q.equips.push({ equipId: m.equipId, equipLv: Number(globalStr('trialEquipLv')) || 10 });
      }
      if (t.talents?.[hero] !== undefined) {
        m.talentId = t.talents[hero];
        // 0 = Cosmic Origin (no talent): playerTeam would fall back to the talent the hero has in use (live report 2026-12-17)
        const role = q.roles.find((r) => r.roleuid === m.roleuid);
        if (role && !m.talentId) role.talentInUse = undefined;
      }
    }
    if (t.order?.length) lineup.members.sort((a, b) => t.order!.indexOf(a.roleuid) - t.order!.indexOf(b.roleuid));
    if (t.items) lineup.itemsid = [...t.items];
    // and two battle items: empty item slots get the defaults a new deck gets (ItemIdsDefaultValue)
    const defaults = globalInts('ItemIdsDefaultValue').filter((id) => !lineup.itemsid.includes(id));
    lineup.itemsid = [0, 1].map((i) => lineup.itemsid[i] || defaults.shift() || 0).filter(Boolean);
  }
  return q;
}

/** Friendly battles (BattleType PVPFriend, UnlimitVs, ArenaVs, Arena2Vs and their passcode variants): no rewards or rank, and
 *  the client expects the result as response1920 (FriendController.OnRsp1920), not 1444. */
export const FRIENDLY_TYPES = new Set([3, 10, 11, 12, 13, 14, 16, 17]);
/** Summary of a finished battle for social.ts / circle.ts (opponents list, battle shares, Circle duels). */
/** winnerId: the winning player (0 = the AI won, or nobody: the round cap); winnerTeam: the winning team's teamid ('' = nobody). */
export interface BattleEndInfo { battleId: string; battleType: number; ranked: boolean; winnerId: number; winnerTeam: string; teams: { userId: number; team: BTeam; avatar: string }[] }
export const battleEndHooks: ((info: BattleEndInfo) => void)[] = [];
/** A player goes somewhere else to play: they look for a match, a battle of theirs starts, or they watch one. Their waiting battle post and
 * their seat at a lobby table end with it (circle.ts, lobbies.ts). */
export const playHooks: ((userId: number) => void)[] = [];
const playing = (userId: number) => { for (const h of playHooks) h(userId); };
/** The type of the battle a user is in (presence status), or 0. */
export function battleTypeOf(userId: number): number {
  const b = battles.get(userId);
  return b && !b.engine.over ? b.battleType : 0;
}

/** Draft battles: each human's drafted deck, and the AI opponent (NPC row + its drafted deck) when there is one human. */
export interface DraftDecks {
  decks: Map<number, Deck>;
  ai?: { npc: Record<string, unknown>; deck: Deck };
}

/** Create a battle: 2 players (PvP) or 1 player vs a Cfg_ArenaNPC AI. Sends each human its 1111.
 *  `opts.prep` adjusts a player's record for this battle only (friendly matches: chosen deck, fair levels);
 *  `opts.draft` gives drafted decks (Draft mode, peak.ts). */
export function startBattle(players: Session[], battleType: number, trial?: Trial,
  opts: { prep?: (p: PlayerRecord) => PlayerRecord; draft?: DraftDecks; ranked?: boolean; tutorial?: number; npc?: number; inScene?: boolean; boss?: string } = {}) {
  const draft = opts.draft;
  const recs = players.map((s) => loadPlayer(s.userId)).filter((p): p is PlayerRecord => !!p)
    .map((p) => (trial ? trialRecord(p, trial) : p)).map((p) => (opts.prep ? opts.prep(p) : p));
  if (recs.length !== players.length) return;
  const teams = recs.map((p) => playerTeam(p, draft?.decks.get(p.userId)));
  const meta = new Map<BTeam, TeamMeta>(teams.map((t, i) => [t, humanMeta(recs[i])]));
  const specs = new Map<BTeam, TeamSpec>(teams.map((t, i) => [t, { human: structuredClone(snapshot(recs[i])),
    ...(draft?.decks.get(recs[i].userId) ? { deck: draft.decks.get(recs[i].userId) } : {}) }]));
  const level = opts.tutorial ? table('Cfg_NewerLevel_Json')[opts.tutorial] : undefined;
  if (opts.boss) opts = { ...opts, npc: BOSSES[opts.boss].npc };
  if (trial && !opts.npc) opts = { ...opts, npc: trialLineup().foe };
  if (teams.length === 1) {
    const tnpc = level ? table('Cfg_ArenaNPC_Json')[Number(level.npcId)] : opts.npc ? table('Cfg_ArenaNPC_Json')[opts.npc] : undefined; // fixed opponent
    const { team: ai, npc } = draft?.ai ? { team: npcTeam(draft.ai.npc, draft.ai.deck), npc: draft.ai.npc }
      : tnpc ? { team: npcTeam(tnpc), npc: tnpc } : aiTeam(lineupStar(recs[0]));
    teams.push(ai);
    meta.set(ai, npcMeta(npc));
    specs.set(ai, { npc: Number(npc.id), ...(draft?.ai ? { deck: draft.ai.deck } : {}) });
    // who goes first (the tutorial's scripted levels and skin trials: the player)
    if (!level && !trial && !opts.boss && (process.env.MT_AI_FIRST || (!process.env.MT_HUMAN_FIRST && Math.random() < 0.5))) teams.reverse();
  } else if (Math.random() < 0.5) teams.reverse(); // who goes first
  const battleId = `b${Date.now()}_${nextBattle++}`;
  if (opts.tutorial) tutorialTeams(teams, opts.tutorial);
  if (trial) trialTeams(teams, trial);
  if (opts.boss) bossTeams(teams, opts.boss);
  const engine = new Engine(battleId, teams, { ...tutorialOpts(opts.tutorial, teams), ...modeOpts(battleType), ...aiOpts(opts.tutorial), ...(opts.boss ? bossOpts(teams) : {}) });
  const drawInit = Number(globalStr('drawCardNumPerTurn')) || 5;
  // the tutorial levels deal their own opening hands (firstDraw); skin trials have no exchange: the opponent (training dummies)
  // has no cards, and the client's exchange dialog waits for both sides' opening hands (live report 2026-12-06: stuck in it)
  const mulligan = MULLIGAN && !opts.tutorial && !trial;
  const rec: BattleRec = { battleId, battleType, seed: engine.rngState, teams: teams.map((t) => specs.get(t)!), mulligan, drawInit,
    actions: [], cfg: battleCfgVersion(), flatDef: true, ...(opts.tutorial ? {} : { map: trial?.map ?? (opts.boss ? BOSSES[opts.boss].map : undefined) ?? battleMap(recs) }), ...(opts.ranked ? { ranked: true } : {}), ...(opts.tutorial ? { tutorial: opts.tutorial } : {}), ...(trial ? { trial } : {}), ...(opts.boss ? { boss: opts.boss } : {}) };
  const sessions = new Map<BTeam, Session>();
  for (const s of players) {
    const t = teams.find((x) => meta.get(x)?.userId === s.userId);
    if (t) sessions.set(t, s);
  }
  const b: Battle = { battleId, battleType, engine, sessions, ready: new Set(), started: false, meta, rec, ...(trial ? { trial } : {}) };
  for (const s of players) battles.set(s.userId, b);
  for (const s of players) playing(s.userId);
  engine.start(); // battle-start scripts (decks); their events go out after StartFight
  b.startEvents = engine.takeEvents();
  if (mulligan) {
    // Opening hands for the exchange dialog, for both teams: PvpInitCardController.InitCards only opens the dialog when both the
    // player's and the opponent's offered cards are there. AI teams keep theirs.
    b.inits = new Map(teams.map((t) => [t, engine.dealInit(t, drawInit)]));
    b.initDone = new Set(teams.filter((t) => t.isNPC));
    for (const t of teams) if (t.isNPC) act(b, { op: 'finishInit', t: ti(b, t), discard: [] });
  }
  saveRec(b);
  log.game(`battle ${battleId} type ${battleType}${opts.ranked ? ' ranked' : ''}: ${teams.map((t) => `${t.teamid}(${t.cells.map((c) => c.heroId).join('/')})`).join(' vs ')}`);
  if (opts.inScene) {
    // The client is on the battle board already (a trial's reset): it ignores a new battle there (PvpSceneController.StartBattle does
    // nothing in the battle scene), so it kept the old board while the server played the new battle (live report 2026-12-07: "Reset,
    // select item, and select gear do not work"). Start at once and send the started battle as a reconnect, which rebuilds the board.
    b.started = true;
    act(b, { op: 'startFight' });
    engine.takeEvents();
    b.startEvents = [];
    for (const s of players) sendReconnect(s, b);
    return;
  }
  for (const s of players) {
    const viewer = teams.find((x) => meta.get(x)?.userId === s.userId);
    s.send(1111, {
      pid: 1111, teams: teams.map((t) => bTeam(b, t, false, viewer)), battleId, reconnect: 1, // ProcressEvent1111: 1 new (Common), 2 Reconnect, 3 Watch
      roundIdx: 0, teamid: String(s.userId), // the receiving player's own team
      roundEndTime: 0, battleType, levelId: opts.tutorial ?? 0, lookusers: [], lookusernames: [],
    });
  }
  // Each client loads the scene and reports request1605 (its battle state, SCENE_LOADED); start when all did, or after 12 s.
  b.turnTimer = setTimeout(() => begin(b), 12000);
}

/**
 * request1605 ty values that mean "my battle scene is up": the battle states (Constant.EnumGameModelType) 1 StandardModeBattle,
 * 2 PVE, 3 Friend, 12 Arena, 25 Rank, and 100, which our Lua (content/lua/RankedMode.lua) sends when the battle screen opens.
 * Event stages (38 ActivityBattle) and skin trials (33 Trial) report their state *before* the request that creates the battle
 * (2509 / 1501) and nothing once the scene is up, so they waited for the 12 s fallback; the opening hand cannot be sent earlier
 * (sent before the scene is up, the client builds the battle screen twice and the starting-hand dialog shows no cards).
 */
const SCENE_LOADED = new Set([1, 2, 3, 12, 25, 100]);

/** A client's battle scene is up: start (opening hand / mulligan) once every human's is. */
function sceneLoaded(b: Battle, userId: number) {
  const me = teamOfUser(b, userId);
  if (!me || b.ready.has(me)) return;
  b.ready.add(me);
  if (humans(b).every((t) => b.ready.has(t))) {
    clearTimeout(b.turnTimer);
    // short: until the starting hand arrives, a tap on a hero opens its info popup over the board (see RankedMode.lua)
    b.turnTimer = setTimeout(() => begin(b), Number(process.env.MT_BEGIN_DELAY ?? 300));
  }
}

/**
 * Mulligan ("exchange unwanted cards"). The 2.1 client opens its exchange dialog (InitCardDialogLayer) only on the reconnect
 * path: BattleReconnectController.RefreshBattle -> CheckInitSelectCard -> RoleEvent.OnReConnectInitCard ->
 * PvpControlUILayer.InitCards -> PvpInitCardController.ShowMaskDialog. So once the battle scene is up, each human gets a second
 * response1111 with reconnect = 2 carrying its offered hand in BTeam.initskills (ty 4 InitCardBegin) and the deadline in
 * initendtime. The answer is a DiscardEvent{cardids}; StartFightEvent then carries the final hands (the client runs
 * PvpCardModel.ParseInitFinishCardData on it).
 */
const MULLIGAN = !process.env.MT_NO_MULLIGAN;
const MULLIGAN_SECS = Number(process.env.MT_MULLIGAN_SECS ?? 30); // from the reconnect-1111: dialog fly-in + choosing (env: tests)
const MULLIGAN_SLACK = 15;
/** A player back during the exchange gets at least this long to choose (from the reconnect's 1111). */
const MULLIGAN_RECONNECT_SECS = 20;
/** response1111.pid (which 2.1 ignores) for a state before the first turn: the port keeps the hand locked until the TurnEvent
 * (BattleReconnectController.BeforeFirstTurn). Else the player going first could play at once, before the swap was shown. */
const BEFORE_FIRST_TURN = 1;

/** Scenes loaded: offer the mulligan (if any), else start the fight. */
function begin(b: Battle) {
  if (b.started) return;
  b.started = true;
  clearTimeout(b.turnTimer);
  if (!b.inits?.size) return startFight(b);
  b.initDeadline = Math.floor(Date.now() / 1000) + MULLIGAN_SECS;
  const e = b.engine;
  for (const [t, s] of b.sessions) {
    s.send(1111, {
      pid: 1111, teams: e.teams.map((x) => bTeam(b, x, true, t)), battleId: b.battleId, reconnect: 2, roundIdx: 0,
      // teamid = the team that goes first (teams[0]: startFight starts its turn, Leah's Coin goes to teams[1]). The client takes
      // "is it my turn" from it (PvpSceneModel.Init / BattleReconnectController.InitTurnRound -> SetTurnMe), and the exchange
      // dialog's "Going first" / "Going second" marker reads that (InitCardDialogLayer.CheckFOLD). It was the receiver's own team,
      // so everyone saw "Going first".
      teamid: e.teams[0].teamid, roundEndTime: b.initDeadline, battleType: b.battleType, levelId: b.rec.tutorial ?? 0, lookusers: [], lookusernames: [],
    });
  }
  log.game(`battle ${b.battleId}: mulligan offered (${MULLIGAN_SECS} s)`);
  // Only a fallback for a client that never answers: at the deadline the client sends the DiscardEvent itself (live: 32.1 /
  // 32.5 s after the offer). With 3 s of slack the server sometimes finished first, the StartFightEvent reached a client still
  // in the exchange dialog and it showed no hand (the cards were there: hand 5, nothing drawn).
  b.turnTimer = setTimeout(() => finishMulligan(b), config.autoplay ? 4000 : (MULLIGAN_SECS + MULLIGAN_SLACK) * 1000);
}

/** A human answered the exchange dialog (DiscardEvent). */
function mulliganAnswer(b: Battle, t: BTeam, discard: string[]) {
  const init = b.inits?.get(t);
  if (!init || b.initDone?.has(t)) return;
  act(b, { op: 'finishInit', t: ti(b, t), discard });
  b.initDone!.add(t);
  log.game(`battle ${b.battleId}: ${t.teamid} exchanges ${discard.length} card(s)`);
  if (humans(b).every((h) => b.initDone!.has(h))) finishMulligan(b);
}

/** Deadline or everyone answered: keep the offered hand for those who did not answer, then fight. */
function finishMulligan(b: Battle) {
  if (!b.inits) return;
  clearTimeout(b.turnTimer);
  for (const t of b.inits.keys()) if (!b.initDone!.has(t)) act(b, { op: 'finishInit', t: ti(b, t), discard: [] });
  const offered = b.inits;
  b.initDone = undefined;
  b.inits = undefined;
  b.engine.takeEvents(); // the hands go out with StartFightEvent
  for (const t of b.engine.teams) log.game(`battle ${b.battleId}: ${t.teamid} starts with ${t.cardsNow.map((c) => `${c.skillId}/${c.uid}`).join(' ')}`);
  startFight(b, offered);
}

/** `offered`: the opening hands the mulligan offered (before the exchange), when there was one. */
function startFight(b: Battle, offered?: Map<BTeam, BCard[]>) {
  const e = b.engine;
  // The battle state once more (response1111 reconnect 2, no offer), as a reconnect gets it. The mulligan dialog is opened on the
  // client's reconnect path (BattleReconnectController.DoBattleReconnect), which clears the fight and, while the exchange is open,
  // skips InitTurnRound: PvpSceneModel.halfRoundNum stayed -1 for the whole battle and PvpCardView.CardPowerFull never lit a card
  // (no blue / yellow card glow; a reconnect fixed it). This runs InitTurnRound.
  // The hands in it are the OFFERED ones, as the client held them before: the mulligan swaps (RemoveCard / NewCard) still follow
  // and play the exchange animation. The own hand as ty 0 (CardEventType 4 InitCardBegin would never glow: PvpCardView
  // .CardPowerFull skips it); the other side's as the offer had it (ty 4, masked in PvP).
  // Only after a mulligan: the tutorial levels (no mulligan) never take the reconnect path and keep their scripted start.
  if (offered && b.sessions.size) {
    const endsAt = Math.floor((Date.now() + turnSecs(e) * 1000) / 1000);
    for (const [me, s] of b.sessions) {
      const teams = e.teams.map((t) => {
        const x = bTeam(b, t, false, me);
        const hand = offered.get(t);
        if (!hand) return x;
        const hide = t !== me && masking(b);
        return { ...x, nowskills: hand.map((c) => (hide ? { ...e.bCard(c, 4), cardid: MASK_CARD, states: [] } : e.bCard(c, t === me ? 0 : 4))) };
      });
      s.send(1111, { pid: BEFORE_FIRST_TURN, teams, battleId: b.battleId, reconnect: 2, roundIdx: 0, teamid: e.teams[0].teamid, roundEndTime: endsAt,
        battleType: b.battleType, levelId: b.rec.tutorial ?? 0, lookusers: [], lookusernames: [] });
    }
  }
  // StartFightEvent goes out per player (own view of the hands); the rest of the stream is masked in flush().
  for (const [me, s] of b.sessions) {
    s.send(1112, { srvevents: packEvents([{ type: 'StartFightEvent', body: { teams: e.teams.map((t) => bTeam(b, t, false, me)) } }]) });
  }
  e.events.unshift(...(b.startEvents ?? []));
  b.startEvents = [];
  act(b, { op: 'startFight' }); // init swaps + first turn
  flush(b);
  // Spectators who were there before the first turn have no hands yet (they got the coin alone, seen 2026-12-28): the whole state
  for (const w of b.watchers?.values() ?? []) sendWatched(w.s, b, e.teams.find((t) => t.teamid === w.team) ?? e.teams[0]);
  afterAction(b);
}

/** After any action: finish the battle, let the AI play if it is its turn, or (re)arm the human's turn timer. */
function afterAction(b: Battle) {
  const e = b.engine;
  if (e.over) return finish(b);
  const t = e.turnTeam;
  // Local testing only (never set in production): keep Taunt (state 2) on the AI's second hero.
  if (process.env.MT_TEST_TAUNT === '1' && !isAuto(t)) {
    const ai = e.teams.find(isAuto);
    const cell = ai?.cells[1];
    if (cell && cell.hpNow > 0 && !cell.states.some((st) => st.cfgId === 2)) {
      e.addState(cell, 2, 1);
      flush(b);
    }
  }
  // Local testing only: full energy for the human's heroes at the start of each of their turns (EX skill tests).
  // Local testing only: refill the human's energy during the AI's turn (as hits and end-of-turn gains do in real play).
  if (process.env.MT_TEST_FULL_EX === '1' && !isAuto(t) && b.exFilledFor !== `${e.roundIdx}:${t.teamid}`) {
    b.exFilledFor = `${e.roundIdx}:${t.teamid}`;
    const h = t;
    for (const c of h?.cells ?? []) if (c.hpNow > 0 && c.anger < c.angerMax) e.addAnger(c, c.angerMax - c.anger);
    flush(b);
  }
  // Turn clock (response1117) at every turn start, for both sides. The client's own countdown sets
  // PvpSceneModel.IsRoundTimeOut when it runs out and only a 1117 for the player's own team clears it again; while it is
  // set, SuperSkillTap.OnClickSuperSkill silently ignores every EX tap (the "EX only works once" bug).
  if (b.clockFor !== `${e.roundIdx}:${t.teamid}`) {
    b.clockFor = `${e.roundIdx}:${t.teamid}`;
    b.turnBegan = Date.now();
    b.turnEndsAt = b.turnBegan + (!e.opts.roundTime && b.away?.has(t) ? Math.min(AWAY_SECS, turnSecs(e)) : turnSecs(e)) * 1000;
    b.turnCards = 0;
    b.skipChat?.clear();
    for (const s of b.sessions.values()) sendClock(s, b);
  }
  if (isAuto(t)) {
    clearTimeout(b.aiTimer);
    b.aiTimer = setTimeout(() => aiStep(b), aiWait(b, AI_TURN_START_MAX));
    return;
  }
  // Human turn: end it automatically when the round time (TurnEvent.roundtime, + first-round extra) runs out.
  if (b.timerFor !== `${e.roundIdx}:${t.teamid}`) {
    b.timerFor = `${e.roundIdx}:${t.teamid}`;
    armTurnTimer(b, t);
  }
}

function armTurnTimer(b: Battle, t: BTeam) {
  const e = b.engine;
  clearTimeout(b.turnTimer);
  const expire = () => {
    if (e.over || e.turnTeam !== t) return;
    if (notBackYet(b, t)) return void (b.turnTimer = setTimeout(expire, 5000));
    log.game(`battle ${b.battleId}: turn timeout for ${t.teamid} (${b.turnCards ?? 0} cards)`);
    if (!b.turnCards) (b.away ??= new Set()).add(t);
    act(b, { op: 'endTurn', t: ti(b, t) });
    flush(b);
    afterAction(b);
  };
  b.turnTimer = setTimeout(expire, Math.max(0, (b.turnEndsAt ?? Date.now() + turnSecs(e) * 1000) - Date.now()) + 3000);
}

/** A human played a card: some time back (battle/turnclock.ts), for both players' clocks. */
function cardPlayed(b: Battle, t: BTeam) {
  const e = b.engine;
  if (e.turnTeam === t) b.turnCards = (b.turnCards ?? 0) + 1; // (a card can end the turn)
  const wasAway = b.away?.delete(t) ?? false;
  if (e.over || e.turnTeam !== t || e.opts.roundTime || !b.turnEndsAt || b.timerFor !== `${e.roundIdx}:${t.teamid}`) return;
  const end = extendTurn(Date.now(), b.turnBegan ?? Date.now(), b.turnEndsAt, turnSecs(e), wasAway);
  if (end === b.turnEndsAt) return;
  b.turnEndsAt = end;
  armTurnTimer(b, t);
  for (const s of b.sessions.values()) sendClock(s, b);
}

/** Turn length: TurnEvent.roundtime (pvpRoundTimeLimit), plus roundOneExtraTime in the first round. */
function turnSecs(e: Engine): number {
  if (process.env.MT_TURN_SECS) return Number(process.env.MT_TURN_SECS); // local testing only
  if (e.opts.roundTime) return e.opts.roundTime;
  return (Number(globalStr('pvpRoundTimeLimit')) || 45) + (e.roundIdx === 0 ? Number(globalStr('roundOneExtraTime')) || 0 : 0);
}

/** response1117: whose turn it is and when it ends (Unix seconds; the client counts down against its server clock). */
function sendClock(s: Session, b: Battle) {
  s.send(1117, { teamid: b.engine.turnTeam.teamid, endtime: Math.floor((b.turnEndsAt ?? Date.now() + turnSecs(b.engine) * 1000) / 1000) });
}

/**
 * How long the AI waits before its next move: until the client should be done animating, but never longer than `max`. The client
 * plays events as a queue, so moving early only queues the next card; waiting for a pessimistic estimate made the AI feel slow
 * (8-10 s before its first card on a phone).
 */
const AI_TURN_START_MAX = 2500;
const AI_STEP_MAX = 1800;
/** When the result screen goes out after the last blow: the remaining animation estimate, capped (it used to wait the full
 *  estimate plus 2.5 s, which felt like 5+ s of nothing after the last hero fell), plus a moment for the death animation. */
// After a surrender / "Quit trial" the result ends the board at once (endType 2): no need to wait for running animations.
const resultDelay = (b: Battle) => (process.env.MT_FAST ? 50 : b.surrendered ? 300 : Math.min(2000, untilClientIdle(b, 0)) + 900);
const aiWait = (b: Battle, max: number) => (process.env.MT_FAST ? 50 : Math.min(max, untilClientIdle(b, 250)));

function aiStep(b: Battle) {
  const e = b.engine;
  const t = e.turnTeam;
  if (e.over || !isAuto(t)) return;
  if (b.rec.boss && t.isNPC) return bossStep(b, 0);
  if (e.pendingChoice?.team === t) {
    act(b, { op: 'choose', t: ti(b, t), uids: [] });
    flush(b);
  }
  // No limit on cards: like a player's, the turn ends when its time is up (which also stops cards that keep bringing new ones).
  const pick = Date.now() < (b.turnEndsAt ?? Infinity) ? e.aiPick(t) : null;
  if (pick && !act(b, { op: 'useCard', t: ti(b, t), uid: pick.card.uid, target: pick.target?.cellid ?? '' })) {
    flush(b);
    if (e.over) return finish(b);
    b.aiTimer = setTimeout(() => aiStep(b), aiWait(b, AI_STEP_MAX));
    return;
  }
  act(b, { op: 'endTurn', t: ti(b, t) });
  flush(b);
  afterAction(b);
}

/** The boss's turn (boss.ts): its planned cards one after the other, then the turn ends. */
export function bossStep(b: Battle, n: number) {
  const e = b.engine;
  const t = e.turnTeam;
  if (n === 0) act(b, { op: 'bossHand', t: ti(b, t), skills: bossPlan(e, t, b.rec.boss!) });
  const card = e.bossCards[n];
  if (card) {
    const target = e.aiTarget(card);
    const err = act(b, { op: 'useCard', t: ti(b, t), uid: card.uid, target: target?.cellid ?? '' });
    if (err && err !== 8) log.warn(`battle ${b.battleId}: boss card ${card.skillId} rejected (${err})`); // 8: Frost locks its Attack cards
    flush(b);
    if (e.over) return finish(b);
    b.aiTimer = setTimeout(() => bossStep(b, n + 1), err ? 0 : aiWait(b, AI_STEP_MAX));
    return;
  }
  act(b, { op: 'endTurn', t: ti(b, t) });
  flush(b);
  afterAction(b);
}

function finish(b: Battle) {
  const e = b.engine;
  if (b.finished) return;
  b.finished = true;
  clearTimeout(b.aiTimer);
  clearTimeout(b.turnTimer);
  log.game(`battle ${b.battleId} over: ${e.over === NO_WINNER ? `round cap (${ROUND_CAP}), nobody wins` : `${e.over!.teamid} wins`}`);
  if (b.rec.boss) {
    log.game(`battle ${b.battleId}: boss ${b.rec.boss}, ${b.meta.get(humans(b)[0])?.userId} dealt ${bossScore(e)} damage in ${e.roundIdx + 1} turn(s)`);
    if (e.over === humans(b)[0]) b.surrendered = true; // nobody falls on the board: leave it at once (resultFor's endType)
  }
  saveRec(b);
  keepForTv(b);
  const info: BattleEndInfo = { battleId: b.battleId, battleType: b.battleType, ranked: !!b.rec.ranked, winnerId: b.meta.get(e.over!)?.userId ?? 0,
    winnerTeam: e.over === NO_WINNER ? '' : String(e.over!.teamid),
    teams: e.teams.map((t) => ({ userId: b.meta.get(t)?.userId ?? 0, team: t, avatar: b.meta.get(t)?.avatar ?? '' })) };
  for (const h of battleEndHooks) {
    try { h(info); } catch (err) { log.warn(`battle end hook: ${(err as Error).stack}`); }
  }
  // Task progress from the battle itself (pass tasks and event tasks; Cfg_Task.mods picks the battle types). Not for the tutorial or
  // a trial.
  if (b.battleType !== 4 && b.battleType !== TRIAL) {
    for (const t of e.teams) {
      const uid = b.meta.get(t)?.userId;
      const p = uid ? loadPlayer(uid) : null;
      if (!p) continue;
      const skillTypes = new Map<number, number>();
      for (const c of t.usedCards.flat()) for (const ty of cardTypes(c.cfg)) skillTypes.set(ty, (skillTypes.get(ty) ?? 0) + 1); // "also an Attack card" counts as one
      // the battle type as played: a Ranked match is battle type 5 (Standard mode tasks), not 7 (BattleType.Ranking = the Draft
      // card); mapping it to 7 made Ranked wins count for "Win 5 Draft mode matches" and not for the Standard ones
      battleEndProgress(p, { battleType: b.battleType, won: e.over === t, heroes: t.cells.map((c) => c.heroId),
        skillTypes, mana: t.manaSpent, turns: e.roundIdx, emoted: !!b.emoted?.has(uid!) });
      recordProfileBattle(b, t, p);
      savePlayer(p);
    }
  }
  // Every player, not only those with a session: after a server restart a player who had not come back before the battle ended
  // kept it as their running battle and no match ever formed for them (joinQueue skips players in a battle).
  for (const t of e.teams) {
    const uid = b.meta.get(t)?.userId;
    if (uid && battles.get(uid) === b) battles.delete(uid);
  }
  sendWatchersResult(b);
  for (const [t, s] of b.sessions) {
    const sender = resultSenders.get(b.battleType);
    if (sender) {
      const won = e.over === t;
      setTimeout(() => sender(s, b.meta.get(t)!.userId, won, b.rec.tutorial ?? 0), resultDelay(b));
      continue;
    }
    if (FRIENDLY_TYPES.has(b.battleType)) {
      // FriendController.OnRsp1920: battleResult 1 = win; endType 2 = forced end (surrender) shows the result at once.
      const body = resultFor(b, t);
      const won = e.over === t;
      s.send(9104, { ranked: 0, battleId: b.battleId }); // not Ranked (see below)
      setTimeout(() => s.send(1920, { endType: b.surrendered ? 2 : 1, battleResult: won ? 1 : 2, showlogs: body.showlogs,
        winStars: 0, failStars: 0, battleType: b.battleType }), resultDelay(b));
      continue;
    }
    const body = resultFor(b, t);
    // Let the client finish the last animations (death, result banner) before the result arrives.
    // Every battle says whether it was played as Ranked (rankedmode.ts 9104), so a Draft result after a Ranked game is not titled "Ranked"
    // ... and how many crystals it gave: the victory screen only shows gold, RankedMode.lua adds a crystal entry
    const crystals = ((body.awards ?? []) as { originAward?: { bagitem?: { itemid?: number; itemnum?: number } } }[])
      .filter((a) => a.originAward?.bagitem?.itemid === ITEM_CRYSTAL).reduce((n, a) => n + (a.originAward?.bagitem?.itemnum ?? 0), 0);
    setTimeout(() => {
      s.send(9104, { ranked: b.rec.ranked ? 1 : 0, battleId: b.battleId, crystals });
      s.send(1444, body);
    }, resultDelay(b));
  }
}

/** Profile > Career / Recent / Battle log (pstats.ts): this battle from team t's side. */
function recordProfileBattle(b: Battle, t: BTeam, p: PlayerRecord) {
  const e = b.engine;
  const st = pstatsOf(p);
  const won = e.over === t;
  const foe = e.other(t);
  const sum = (k: 'dam' | 'heal' | 'obs') => t.cells.reduce((n, c) => n + c.stats[k], 0) + t.itemStats[k];
  const alive = t.cells.filter((c) => c.hpNow > 0).length;
  if (won && alive === 1) st.oneLive++;
  if (won && alive === t.cells.length) st.allLive++;
  st.streak = won ? st.streak + 1 : 0;
  st.maxStreak = Math.max(st.maxStreak, st.streak);
  st.kills += foe.cells.filter((c) => c.hpNow <= 0).length;
  st.ex += t.exUsed;
  st.cards += t.cardsPlayed;
  st.mana += t.manaSpent;
  st.dam += sum('dam');
  st.obs += sum('obs');
  st.heal += sum('heal');
  if (FRIEND_TYPES.has(b.battleType) && won) st.friendWin++;
  if (PWD_TYPES.has(b.battleType) && won) st.pwdWin++;
  // the log shows the type with UI_BattleType_Info (UIBattleProfileItem.SetMatchType: 5 Info2, 6 Info3, 7 Info4): Draft is 6 and
  // a Ranked match is stored as 7, whose text (Info4) content/lang now says "Ranked" (7 itself is never played)
  const type = b.rec.ranked ? RANKED : b.battleType;
  st.recent = [...st.recent, { battleType: type, isWin: won, damage: sum('dam'), shield: sum('obs'), heal: sum('heal') }].slice(-RECENT_MAX);
  const lineup = (x: BTeam) => {
    const m = b.meta.get(x);
    // an AI team's nickname is a language key (npcName_308): the log shows it as written, so store the English name
    const name = m?.userId ? x.nickname : String(table('Cfg_Language_Json')[x.nickname]?.en ?? x.nickname);
    return { userId: m?.userId || Number(x.teamid) || 0, nickName: name, roleIds: x.cells.map((c) => c.heroId),
      equipIds: x.cells.map((c) => c.initItems[0] ?? 0), itemIds: [...(teamItems.get(x) ?? [])], avatar: m?.avatar ?? '', heroTalents: talentsMsg(x),
      // skins, then the heroes' card frames, then the battle items' (no field of their own: the port's Revival/BattleLog.cs)
      skins: [...x.cells.map((c) => c.skin), ...x.cells.map((c) => c.flashCard), ...(teamItems.get(x) ?? []).map((id) => m?.flashCards?.[id] ?? 0)] };
  };
  st.log = [...st.log, { ty: type, tvid: b.battleId, time: Math.floor(Date.now() / 1000), winnerId: b.meta.get(e.over as BTeam)?.userId || Number((e.over as BTeam)?.teamid) || 0,
    lineups: [lineup(t), lineup(foe)] }].slice(-RECENT_MAX);
}

/** response1444 for one player: it ends the battle on the client (NewArenaController.OnRsp1444 -> result layers). */
const showlogsOf = (e: Engine) => e.teams.flatMap((t) => [
  ...t.cells.map((c) => ({ teamid: t.teamid, cellid: c.cellid, dam: c.stats.dam, heal: c.stats.heal, obs: c.stats.obs, lv: c.lv, equipLv: c.equipLv })),
  { teamid: t.teamid, cellid: '', ...t.itemStats, lv: 0, equipLv: 0 },
]);

/** The battle a user is spectating, until they leave it or have got its result. */
const watching = new Map<number, Battle>();
/** Results for spectators whose connection was gone when the battle ended: shown when they are back (resumeWatching). */
const missedResult = new Map<number, { at: number; send: (s: Session) => void }>();
const MISSED_RESULT_MS = 10 * 60_000;
/** The battle as a spectator sees it: response1111 with reconnect 3 (BattleReconnectType.Watch), also to refresh it. */
function sendWatched(s: Session, b: Battle, side: BTeam) {
  const e = b.engine, ws = [...b.watchers!.entries()];
  s.send(1111, {
    pid: 1111, teams: e.teams.map((t) => bTeam(b, t, false, { watching: side })), battleId: b.battleId, reconnect: 3, roundIdx: e.roundIdx,
    teamid: e.turnTeam.teamid, roundEndTime: Math.floor((b.turnEndsAt ?? Date.now()) / 1000), battleType: b.battleType, levelId: 0,
    lookusers: ws.map(([id]) => id), lookusernames: ws.map(([, w]) => w.name),
  });
}
/** A spectator logs in again. After a lost connection the client is still on the battle's board: it goes on with a fresh state, or gets the
 *  result it missed (live report 2026-12-28: the board stood still for good, the battle went to the old connection). After a new start of
 *  the app (request1002.reconnect 1) they are in the lobby and no longer watch. */
export function resumeWatching(s: Session, reconnect: boolean) {
  const uid = s.userId, b = watching.get(uid), w = b?.watchers?.get(uid), missed = missedResult.get(uid);
  missedResult.delete(uid);
  if (!reconnect || battles.has(uid)) {
    watching.delete(uid);
    b?.watchers?.delete(uid);
    return;
  }
  if (missed && Date.now() - missed.at < MISSED_RESULT_MS) setTimeout(() => missed.send(s), 1500);
  if (!b || !w) return;
  w.s = s; // the battle's frames and its result go here from now on
  if (!b.engine.over) setTimeout(() => {
    if (w.s === s && watching.get(uid) === b && !b.engine.over) sendWatched(s, b, b.engine.teams.find((t) => t.teamid === w.team) ?? b.engine.teams[0]);
  }, 1500);
}
export const isWatching = (userId: number) => watching.has(userId);
/**
 * The result for the spectators: response1444 as the players get it, for the side they watch and without anything won. The client
 * shows its result and statistics screens and leaves the battle from there; without it spectators sat on the finished board (live
 * report 2026-12-17). Not to someone who has left in the meantime or is in a battle of their own: the message opens those screens.
 */
function sendWatchersResult(b: Battle, atOnce = false) {
  const e = b.engine;
  for (const [uid, w] of b.watchers ?? []) {
    const me = e.teams.find((t) => t.teamid === w.team) ?? e.teams[0];
    const lose = !e.over || e.over === NO_WINNER ? e.other(me) : e.other(e.over);
    const body = withDefaults('Protocol.response1444', {
      battleResult: e.over === me ? 1 : 2, endType: atOnce || b.surrendered ? 2 : 1, battleType: b.battleType === TRIAL ? 8 : b.battleType, showlogs: showlogsOf(e),
      result: { exCAs: {}, inCAs: {}, killRoles: lose.cells.filter((c) => c.hpNow <= 0).length, winGold: 0, fsGold: 0, star: e.teams.map((t) => {
        const p = b.meta.get(t)?.userId ? loadPlayer(b.meta.get(t)!.userId) : null;
        return { teamid: Number(t.teamid) || 0, stars: 0, tfStars: 0, cardStars: Object.fromEntries(t.cells.map((c) => [c.heroId, 0])),
          cardOriginalStars: Object.fromEntries(t.cells.map((c) => [c.heroId, p ? cardStar(p, c.heroId) : 0])) };
      }), firstWinGold: 0, goldenPassGold: 0, difficultUpGold: 0, battleBonusGold: 0 },
      awards: [], cards: [], lables: [], difficultUpStars: {},
    }) as Record<string, unknown>;
    for (const k of ['active', 'cheese', 'lineup']) delete body[k]; // as in resultFor: absent, not empty
    setTimeout(() => {
      if (watching.get(uid) !== b || battles.has(uid)) return;
      watching.delete(uid);
      const send = (s: Session) => {
        s.send(9104, { ranked: b.rec.ranked ? 1 : 0, battleId: b.battleId, crystals: 0 });
        s.send(1444, body);
      };
      if (w.s.socket?.destroyed) missedResult.set(uid, { at: Date.now(), send });
      else send(w.s);
    }, atOnce ? 0 : resultDelay(b));
  }
}

function resultFor(b: Battle, me: BTeam) {
  const e = b.engine;
  const won = e.over === me;
  const lose = e.over === NO_WINNER ? e.other(me) : e.other(e.over!);
  const player = loadPlayer(b.meta.get(me)!.userId);
  const lineup = player?.lineups.find((l) => l.used === 1 && l.itype === 1);
  // Rewards: a win pays Cfg_GlobalConfig battleWinGold (no daily cap: battleGoldDayMax is not applied); stars, card stars, pass
  // XP and crystals below.
  // A skin trial (BattleType.Trial) and an event challenge (Activity_Battle, events.ts) are practice: no gold, stars, cards, pass XP
  // or task progress (the event task itself is the reward).
  const p = b.battleType === TRIAL || b.battleType === ACTIVITY_BATTLE || FRIENDLY_TYPES.has(b.battleType) ? null : player;
  // A drafted deck (Draft mode) pays duelModebattleWinGold per win; its cards are borrowed, so they collect no card stars.
  const drafted = b.rec.teams.some((t) => t.deck);
  const winGold = won && p ? Number(globalStr(drafted ? 'duelModebattleWinGold' : 'battleWinGold')) || 0 : 0;
  const awards: unknown[] = [];
  const starDelta = p ? applyResult(p, b.battleType, won, !!b.rec.ranked) : 0;
  const cardStarChange = p && !drafted ? applyCardStars(p, b.battleType, won, starDelta) : null;
  // Profile "Card stats": Standard / Ranked / Draft battles, with the heroes, gear and battle items that took part
  if (p && (b.battleType === STANDARD || b.battleType === RANKED || b.battleType === PEAK)) {
    const mode = b.battleType === PEAK || drafted ? 2 : b.battleType === RANKED || b.rec.ranked ? 1 : 0;
    const ids = drafted ? me.cells.map((c) => c.heroId) : deckCardIds(p);
    recordCardBattle(p, mode, won, ids, currentSeason());
  }
  const extra = p ? resultHooks.get(b.battleType)?.(p, won, me) ?? {} : {};
  if (p && winGold) {
    const total = addItem(p, ITEM_GOLD, winGold);
    // originAward = what was won, realAward = the bag item afterwards (the client stores realAward.itemnum as the new count).
    awards.push({ originAward: { bagitem: { itemid: ITEM_GOLD, itemnum: winGold, flashCard: 0 } },
      realAward: { bagitem: { itemid: ITEM_GOLD, itemnum: total, flashCard: 0 } } });
  }
  if (p) awards.push(...matchCrystals(p, b.rec.ranked ? RANKED : b.battleType, won)); // random crystal drop (economy.json crystals.matchDrop)
  const cheese = p && won ? battleCheese(p) : null; // battle pass XP
  if (p) {
    const sum = (k: 'dam' | 'heal' | 'obs') => me.cells.reduce((t, c) => t + c.stats[k], 0) + me.itemStats[k];
    event('battle', p.userId, { mode: b.battleType, won, heroes: me.cells.map((c) => c.heroId) });
    battleTaskProgress(p, b.battleType, won, { kills: e.other(me).cells.filter((c) => c.hpNow <= 0).length, dam: sum('dam'), heal: sum('heal'), obs: sum('obs') });
  }
  if (p) savePlayer(p);
  const body = withDefaults('Protocol.response1444', {
    battleResult: won ? 1 : 2, // BattleStatus
    // ranking = the rank of the mode just played: after a Standard battle the client shows it on the Standard lobby badge
    ...(player ? { newArena: newArenaMsg(player), standard: rankingMsg(player, STANDARD),
      ranking: rankingMsg(player, b.battleType === STANDARD ? STANDARD : RANKED) } : {}),
    // endType 2 = forced end: NewArenaController.OnRsp1444 -> PvpSceneModel.SetBattleResult stores (endType == 2), and
    // PvpControlUILayer.OnRspFightEnd only leaves the board at once when it is set. With 1 the client waits for the battle to
    // end on the board (heroes dying), which never happens after a surrender: it stayed on the board until a restart.
    endType: b.surrendered ? 2 : 1,
    // UxBattleResultLayer.OnExit only moves on (stats screen -> lobby) for some battle types; for 9 (Trial) it just closes and
    // leaves the player on the board. A trial reports itself as 8 (PracticeTraining), which takes the stats-screen path.
    battleType: b.battleType === TRIAL ? 8 : b.battleType,
    // Per team: one entry per hero, then one for the battle items (cellid ''). UIBattleResultInfoLayer.InitHeroProgressInfo shows
    // entries 0..n-2 as hero cards and the LAST one as the items slot, so without it the 4th hero vanished from the stats screen.
    showlogs: showlogsOf(e),
    // UIBattleResultInfoLayer.InitHeroStarByGameResule needs one GrStar per team (teamid as int) with cardStars per hero.
    result: { exCAs: {}, inCAs: {}, killRoles: lose.cells.filter((c) => c.hpNow <= 0).length, winGold, fsGold: 0,
      star: e.teams.map((t) => {
        // Card stars (cards.ts): our deck's old values and gains; other teams show their current stars with no gain (AI: 0).
        if (t === me && cardStarChange) {
          return { teamid: Number(t.teamid) || 0, stars: starDelta, tfStars: 0, cardStars: cardStarChange.after, cardOriginalStars: cardStarChange.before };
        }
        const other = b.meta.get(t)?.userId ? loadPlayer(b.meta.get(t)!.userId) : null;
        const stars = Object.fromEntries(t.cells.map((c) => [c.heroId, other ? cardStar(other, c.heroId) : 0]));
        const none = Object.fromEntries(t.cells.map((c) => [c.heroId, 0]));
        return { teamid: Number(t.teamid) || 0, stars: 0, tfStars: 0, cardStars: none, cardOriginalStars: stars };
      }),
      firstWinGold: 0, goldenPassGold: 0, difficultUpGold: 0, battleBonusGold: 0 },
    awards,
    cards: player ? cardsMsg(player) : [],
    lables: [],
    difficultUpStars: {},
    ...(lineup ? { lineup } : {}),
    ...extra,
  });
  delete (body as Record<string, unknown>).active; // ActiveTaskModel.ParseActive: only when there is task data
  if (cheese) (body as Record<string, unknown>).cheese = cheese;
  else delete (body as Record<string, unknown>).cheese; // a default CheeseAward carries an empty award (see 1609)
  if (!lineup) delete (body as Record<string, unknown>).lineup;
  return body;
}

/**
 * Mode hooks (Draft, peak.ts): a match hook takes over request1443 for its battle type (it answers the request itself); a
 * result hook runs when a player's result is built (after rank/gold) and returns extra response1444 fields.
 */
type MatchHook = (s: Session, itype: number, hdr: { uid: unknown }) => void;
type ResultHook = (p: PlayerRecord, won: boolean, team: BTeam) => Record<string, unknown>;
const matchHooks = new Map<number, MatchHook>();
const resultHooks = new Map<number, ResultHook>();
export const registerMatchHook = (battleType: number, h: MatchHook) => matchHooks.set(battleType, h);
export const registerResultHook = (battleType: number, h: ResultHook) => resultHooks.set(battleType, h);
/** A mode with its own result message instead of response1444 (the tutorial's 2202, tutorial.ts). */
type ResultSender = (s: Session, userId: number, won: boolean, level: number) => void;
const resultSenders = new Map<number, ResultSender>();
export const registerResultSender = (battleType: number, f: ResultSender) => resultSenders.set(battleType, f);

/** Drop a player's running battle without a result (the tutorial restarts its level on reconnect: request2201). */
export function abandonBattle(userId: number) {
  const b = battles.get(userId);
  if (!b) return;
  b.finished = true;
  clearTimeout(b.aiTimer);
  clearTimeout(b.turnTimer);
  for (const t of b.engine.teams) {
    const uid = b.meta.get(t)?.userId;
    if (uid) battles.delete(uid);
  }
  fs.rmSync(recFile(b.battleId), { force: true });
  log.game(`battle ${b.battleId}: abandoned by ${userId}`);
  sendWatchersResult(b, true);
}

/** Tutorial level teams (Cfg_NewerLevel): the opening hand is playerHandNumInit / aiHandNumInit cards (level 1: 1 card), every
 *  later turn draws the normal amount (it used to be that many every turn, so level 1 drew one card a turn). */
function tutorialTeams(teams: BTeam[], level: number) {
  const row = table('Cfg_NewerLevel_Json')[level];
  if (!row) return;
  for (const t of teams) t.firstDraw = Number(t.isNPC ? row.aiHandNumInit : row.playerHandNumInit) || undefined;
}
/** A trial restarted after gear or items were picked from its menu opens with the whole deck (8 cards) in hand: the picked card is there at once. */
function trialTeams(teams: BTeam[], trial: Trial) {
  trial.openAll ??= !!trial.items || !!Object.keys(trial.equips ?? {}).length;
  if (!trial.openAll) return;
  for (const t of teams) if (!t.isNPC) t.firstDraw = 8;
}
/** Tutorial engine options: levelId and its turn time. (No level is protected any more: every tutorial level can be lost;
 *  the engine's `protect` option stays for possible later use.) */
const tutorialOpts = (level: number | undefined, _teams: BTeam[]) => (level ? { levelId: level, isGuide: true,
  roundTime: Number(globalStr('newerLevelRoundTimeLimit')) || 600 } : {});
/** Battle model the scripts read (getBattleAttr(btlModel)): skin trials are "Trial" (1018004: full mana and energy at the start;
 *  1010007: once 3+ heroes have fallen everyone is revived and fully healed), everything else "Normal". */
const modeOpts = (battleType: number) => ({ btlModel: battleType === TRIAL ? 'Trial' : 'Normal' });
/** AI strength: the 2.1 AI's "ease off below N% enemy HP" (engine evalFor) is off: it made the AI stop playing cards when the
 *  player got low and never finish anyone (players' complaint 2026-12-07; Ranked already had it halved). So is keeping its last 4
 *  cards (2026-12-23: players won 94% of their battles against it). The tutorial keeps both. */
const aiOpts = (tutorial: number | undefined) => (tutorial ? {} : { aiEase: 0, aiPlaysAll: true });

/** A battle in progress for this user (used by login to offer the battle reconnect). */
export const battleIdOf = (userId: number) => battles.get(userId)?.battleId ?? '';
export function activeBattle(userId: number): boolean {
  const b = battles.get(userId);
  return !!b && !b.engine.over;
}

/** Battles in progress, one entry per battle (admin overview). players: userIds in move order, 0 = AI. */
export function listBattles() {
  const live = new Map<string, Battle>();
  for (const b of battles.values()) if (!b.engine.over && !b.finished) live.set(b.battleId, b);
  return [...live.values()].map((b) => ({
    battleId: b.battleId, battleType: b.battleType, ranked: !!b.rec.ranked,
    started: Number(/^b(\d+)_/.exec(b.battleId)?.[1]) || 0, // ids are b<ms>_<n>
    round: b.engine.roundIdx,
    players: b.engine.teams.map((t) => b.meta.get(t)?.userId ?? 0),
    watchers: b.watchers?.size ?? 0,
  })).sort((a, b) => a.started - b.started);
}

/** After a login with waitbattle = 1 the client waits for the battle push (1111 reconnect = 2). */
export function resumeBattle(s: Session) {
  const b = battles.get(s.userId);
  if (b && !b.engine.over) setTimeout(() => sendReconnect(s, b), 1500);
}

/** Battle state for a reconnecting client: response1111 with reconnect = 2 (BattleReconnectController.DoBattleReconnect). */
function sendReconnect(s: Session, b: Battle, uid: unknown = 0) {
  const me = teamOfUser(b, s.userId);
  if (!me) return;
  b.sessions.set(me, s);
  b.clientBusyUntil = Date.now();
  const e = b.engine;
  // Back during the opening-hand exchange: offer the dialog again as begin() does (initskills + deadline) and leave the
  // mulligan timer running. This went the in-turn way: afterAction replaced the mulligan timer with a turn timer, the exchange
  // never finished and the player started with an empty hand (its 5 cards stayed in the offer) and lost the first turn.
  if (b.started && b.inits) {
    const offer = !b.initDone?.has(me);
    // Back after the deadline (or just before it): the dialog came up with the old deadline, its timer had run out, so it
    // confirmed at once on its own and the dialog stayed up with no cards and a dead Confirm button (live report 2026-12-14:
    // reconnect 40 s into the exchange). Give the returning player time again and move the fallback with it.
    if (offer) {
      const now = Math.floor(Date.now() / 1000);
      if ((b.initDeadline ?? 0) < now + MULLIGAN_RECONNECT_SECS) {
        b.initDeadline = now + MULLIGAN_RECONNECT_SECS;
        clearTimeout(b.turnTimer);
        b.turnTimer = setTimeout(() => finishMulligan(b), config.autoplay ? 4000 : (MULLIGAN_RECONNECT_SECS + MULLIGAN_SLACK) * 1000);
      }
    }
    s.send(1111, {
      pid: BEFORE_FIRST_TURN, teams: e.teams.map((x) => bTeam(b, x, offer, me)), battleId: b.battleId, reconnect: 2, roundIdx: 0,
      teamid: e.teams[0].teamid, roundEndTime: b.initDeadline ?? 0, battleType: b.battleType, levelId: b.rec.tutorial ?? 0,
      lookusers: [], lookusernames: [],
    }, { uid: uid as number });
    log.game(`#${s.id} battle ${b.battleId}: reconnect of ${me.teamid} during the mulligan${offer ? ', offered again' : ''}`);
    return;
  }
  const endsAt = b.turnEndsAt ?? Date.now() + turnSecs(e) * 1000;
  s.send(1111, {
    pid: 1111, teams: e.teams.map((t) => bTeam(b, t, false, me)), battleId: b.battleId, reconnect: 2, roundIdx: e.roundIdx,
    teamid: e.turnTeam.teamid, roundEndTime: Math.floor(endsAt / 1000), battleType: b.battleType, levelId: b.rec.tutorial ?? 0,
    lookusers: [], lookusernames: [],
  }, { uid: uid as number });
  if (b.started && b.turnEndsAt) sendClock(s, b); // else afterAction below starts the clock
  log.game(`#${s.id} battle ${b.battleId}: reconnect of ${me.teamid} (turn of ${e.turnTeam.teamid})`);
  if (!b.started) begin(b);
  else afterAction(b);
  // their own card choice was open: the reconnected client has no window for it (it could not pick until the turn ran out)
  const pc = e.pendingChoice;
  if (b.started && pc?.team === me && pc.show) s.send(1112, { srvevents: packEvents([{ type: 'ShowChooseCardEvent', body: pc.show }]) });
}

// ------------------------------------------------------------------------------------------------ matchmaking
/**
 * Players waiting per battleType. A second player for the same type is matched immediately (PvP); otherwise an AI opponent
 * after MT_AI_MATCH_SECS (default 10 s; the original used standardModeAiMatchTime = 6).
 */
const queue = new Map<number, { s: Session; since: number; stars: number; timer: ReturnType<typeof setTimeout> }[]>();

/** No star window: the original matched within standardModeInitMatchRange (5 % of the higher star count, widened every
 *  standardModeRangeGrowthTime = 30 s), but with the AI taking over after 8 s (10 s since 2026-12-28) and few players online two humans more than 50
 *  stars apart could never meet (live report 2026-12-05: 331 vs 0 stars, both queued, no match). In each queue (casual / ranked
 *  stay apart) a new player meets whoever is waiting there: any human is better than the AI. (A queue never holds two players: the
 *  second one is matched as they join.) */
export const aiMatchMs = () => Number(process.env.MT_AI_MATCH_SECS ?? 10) * 1000;

export function leaveQueue(userId: number) {
  for (const [type, list] of queue) {
    const i = list.findIndex((w) => w.s.userId === userId);
    if (i >= 0) {
      clearTimeout(list[i].timer);
      list.splice(i, 1);
    }
    if (!list.length) queue.delete(type);
  }
}

function joinQueue(s: Session, battleType: number) {
  leaveQueue(s.userId);
  if (battles.has(s.userId)) return;
  const me = loadPlayer(s.userId);
  // Ranked Standard players have their own queue: ranked meets ranked, casual meets casual.
  const ranked = battleType === STANDARD && isRankedMode(me);
  const key = ranked ? RANKED_QUEUE : battleType;
  const opts = ranked ? { ranked } : {};
  const list = queue.get(key) ?? [];
  const stars = me ? arenaOf(me).stars : 0;
  const other = list.find((w) => w.s.userId !== s.userId && !w.s.socket.destroyed);
  if (other) {
    leaveQueue(other.s.userId);
    log.game(`match: ${other.s.userId} vs ${s.userId} (type ${battleType}${ranked ? ', ranked' : ''})`);
    setTimeout(() => startBattle([other.s, s], battleType, undefined, opts), 1000);
    return;
  }
  const entry = {
    s,
    since: Date.now(),
    stars,
    timer: setTimeout(() => {
      leaveQueue(s.userId);
      if (!s.socket.destroyed) startBattle([s], battleType, undefined, opts);
    }, aiMatchMs()),
  };
  list.push(entry);
  queue.set(key, list);
}

/**
 * Rebuild the battles that were running when the server stopped (server/data/battles/*.json): same teams, same seed, same start,
 * then every recorded action with its RNG state. Players get them back through the normal login reconnect (waitbattle + 1111).
 */
/** A battle as it was set up, from its record (started, opening hands dealt; no actions applied yet), with the card data it was played with. */
export const rebuild = (rec: BattleRec): Battle => withCfg(battleCfg(rec.cfg), () => setUp(rec));
function setUp(rec: BattleRec): Battle {
  const meta = new Map<BTeam, TeamMeta>();
  const teams = rec.teams.map((spec) => {
    if ('human' in spec) {
      const p = spec.human as PlayerRecord;
      const t = playerTeam(p, spec.deck);
      meta.set(t, humanMeta(p));
      return t;
    }
    const npc = table('Cfg_ArenaNPC_Json')[spec.npc];
    if (!npc) throw new Error(`unknown NPC ${spec.npc}`);
    const t = npcTeam(npc, spec.deck);
    meta.set(t, npcMeta(npc));
    return t;
  });
  if (rec.tutorial) tutorialTeams(teams, rec.tutorial);
  if (rec.trial) trialTeams(teams, rec.trial);
  if (rec.boss) bossTeams(teams, rec.boss);
  const engine = new Engine(rec.battleId, teams, { seed: rec.seed, ...tutorialOpts(rec.tutorial, teams), ...modeOpts(rec.battleType), ...aiOpts(rec.tutorial), ...(rec.flatDef ? {} : { defStages: true }), ...(rec.boss ? bossOpts(teams) : {}) });
  const b: Battle = { battleId: rec.battleId, battleType: rec.battleType, engine, sessions: new Map(), ready: new Set(), started: false,
    meta, rec, ...(rec.trial ? { trial: rec.trial } : {}) };
  engine.start();
  b.startEvents = engine.takeEvents();
  if (rec.mulligan) {
    b.inits = new Map(teams.map((t) => [t, engine.dealInit(t, rec.drawInit)]));
    b.initDone = new Set();
  }
  return b;
}

// Finished battles are kept for Battle TV (request1140: Circle battle shares) as long as circle.ts keeps shares (7 days).
const tvDir = path.join(battleDir, 'tv');
fs.mkdirSync(tvDir, { recursive: true });
const TV_DAYS = 7;
let lastTvSweep = 0;
function keepForTv(b: Battle) {
  try {
    if (b.battleType === 4 || b.battleType === TRIAL) return fs.rmSync(recFile(b.battleId), { force: true });
    fs.renameSync(recFile(b.battleId), path.join(tvDir, `${b.battleId}.json`));
    // Old replays go at most once an hour: the folder holds a week of battles (2,281 files on 2026-12-14), and listing and
    // checking all of them at every battle end grew with the number of battles.
    if (Date.now() - lastTvSweep < 3600_000) return;
    lastTvSweep = Date.now();
    const old = Date.now() - TV_DAYS * 86400_000;
    for (const f of fs.readdirSync(tvDir)) if (fs.statSync(path.join(tvDir, f)).mtimeMs < old) fs.rmSync(path.join(tvDir, f), { force: true });
    sweepBattleCfgs(TV_DAYS + 1);
  } catch (err) {
    log.warn(`battle ${b.battleId}: not kept for TV (${err})`);
  }
}

/** BattleRecordLineup.heroTalents: the battle log's lineup window shows a hero without an entry with the default talent icon. */
const talentsMsg = (t: BTeam) => t.cells.filter((c) => c.talent).map((c) => ({ heroId: c.heroId, talentId: c.talent }));

/** The talents and card frames of a kept battle's teams, for battle log entries stored without them. */
export function tvLooks(battleId: string) {
  const out = new Map<number, { talents: ReturnType<typeof talentsMsg>; frames: number[] }>();
  try {
    const file = path.join(tvDir, `${path.basename(battleId)}.json`);
    if (!fs.existsSync(file)) return out;
    const rec = JSON.parse(fs.readFileSync(file, 'utf-8')) as BattleRec;
    for (const t of rec.teams) {
      if (!('human' in t)) continue;
      const team = playerTeam(t.human as PlayerRecord, t.deck);
      out.set(t.human.userId, { talents: talentsMsg(team), frames: team.cells.map((c) => c.flashCard) });
    }
  } catch (err) {
    log.warn(`battle ${battleId}: no talents / frames for the log (${err})`);
  }
  return out;
}

/** Battle TV: replay a finished battle's record into its opening response1111 and the whole (unmasked) event stream. */
export function tvReplay(battleId: string) {
  const file = path.join(tvDir, `${path.basename(battleId)}.json`);
  if (!/^[\w-]+$/.test(battleId) || !fs.existsSync(file)) return null;
  const rec = JSON.parse(fs.readFileSync(file, 'utf-8')) as BattleRec;
  const b = rebuild(rec);
  const e = b.engine;
  const first = e.teams[0];
  // An AI team's nickname is a language key the replay header shows as written: send the English name.
  const named = (x: ReturnType<typeof bTeam>, t: BTeam) => (b.meta.get(t)?.userId ? x
    : { ...x, nickname: String(table('Cfg_Language_Json')[t.nickname]?.en ?? t.nickname) });
  const rsp1111 = { pid: 1111, teams: e.teams.map((t) => named(bTeam(b, t, false), t)), battleId: rec.battleId, reconnect: 1, roundIdx: 0,
    teamid: first.teamid, roundEndTime: 0, battleType: rec.battleType, levelId: 0, lookusers: [], lookusernames: [] };
  // The client plays the mulligan of a replay from card events (PvpInitCardController.InitCards -> DoCardWithTeamForTV opens the
  // opening-hand dialog): each team's offered hand as CardEventType 4 InitCardBegin, and its kept hand as 5 InitCardFinish, which
  // closes it (PvpNCardController.InitCardFinish -> ClearInitCard). Without them "Waiting for your opponent to choose" stayed up.
  const evs: Ev[] = e.teams.filter((t) => b.inits?.get(t)).map((t) => ({ type: 'CardGroupEvent',
    body: { teamid: t.teamid, skuid: '', cards: b.inits!.get(t)!.map((c) => e.bCard(c, 4)) } }));
  for (const a of rec.actions) {
    e.rngState = a.rng ?? e.rngState;
    if (a.op === 'finishInit') {
      applyAct(e, b, a);
      e.takeEvents();
      const t = e.teams[a.t];
      evs.push({ type: 'CardGroupEvent', body: { teamid: t.teamid, skuid: '', cards: t.cardsNow.map((c) => e.bCard(c, 5)) } });
      continue;
    }
    if (a.op === 'startFight') {
      e.takeEvents(); // the mulligan's own events: the hands go out with StartFightEvent
      evs.push({ type: 'StartFightEvent', body: { teams: e.teams.map((t) => named(bTeam(b, t, false), t)) } }, ...(b.startEvents ?? []));
      b.inits = undefined;
    }
    applyAct(e, b, a);
    if (a.op !== 'finishInit') evs.push(...e.takeEvents());
  }
  const showlogs = e.teams.flatMap((t) => [
    ...t.cells.map((c) => ({ teamid: t.teamid, cellid: c.cellid, dam: c.stats.dam, heal: c.stats.heal, obs: c.stats.obs, lv: c.lv, equipLv: c.equipLv })),
    { teamid: t.teamid, cellid: '', ...t.itemStats, lv: 0, equipLv: 0 },
  ]);
  const win = e.over && e.over !== NO_WINNER ? Number(e.over.teamid) || 0 : 0;
  return { rsp1111, srvevents: packEvents(watchedChoices(evs)), showlogs, winTeamid: win, winStars: 0, failStars: 0, ranked: rec.ranked ? 1 : 0 };
}

/** Maintenance: battles stop where they are (only the clocks and the AI act by themselves) and go on afterwards as after a restart. */
const paused = new Set<string>();
export function pauseBattles(except: number[] = []) {
  for (const b of new Set(battles.values())) {
    const users = b.engine.teams.map((t) => b.meta.get(t)?.userId ?? 0).filter(Boolean);
    if (b.engine.over || users.some((u) => except.includes(u))) continue;
    clearTimeout(b.aiTimer);
    clearTimeout(b.turnTimer);
    for (const u of users) battles.delete(u);
    paused.add(`${b.battleId}.json`);
  }
}
export function resumeBattles() {
  if (paused.size) restoreBattles((f) => paused.has(f));
  paused.clear();
  reopenedAt = Date.now();
}
/** Players need a moment to come back after a restart or a maintenance: until then nobody loses a turn of a battle from before it
 *  while they are not there. */
const COME_BACK_MS = 180_000;
let reopenedAt = 0;
const notBackYet = (b: Battle, t: BTeam) => Date.now() < reopenedAt + COME_BACK_MS && Number(/^b(\d+)_/.exec(b.battleId)?.[1]) < reopenedAt
  && !!b.meta.get(t)?.userId && (b.sessions.get(t)?.socket.destroyed ?? true);

function restoreBattles(which: (file: string) => boolean = () => true) {
  for (const f of fs.readdirSync(battleDir).filter((x) => x.endsWith('.json') && which(x))) {
    try {
      const rec = JSON.parse(fs.readFileSync(path.join(battleDir, f), 'utf-8')) as BattleRec;
      const b = rebuild(rec);
      const { engine, meta } = b;
      const teams = engine.teams;
      b.startEvents = undefined;
      for (const a of rec.actions) {
        engine.rngState = a.rng ?? engine.rngState;
        if (a.op === 'startFight') {
          b.inits = undefined;
          b.initDone = undefined;
          b.started = true;
        }
        applyAct(engine, b, a);
        if (a.op === 'finishInit') b.initDone?.add(teams[a.t]);
      }
      engine.takeEvents(); // the clients saw these already
      if (engine.over) {
        fs.rmSync(path.join(battleDir, f), { force: true });
        continue;
      }
      for (const t of teams) {
        const uid = meta.get(t)?.userId;
        if (uid) battles.set(uid, b);
      }
      log.game(`battle ${rec.battleId} restored after ${rec.actions.length} action(s): round ${engine.roundIdx}, turn of ${engine.turnTeam.teamid}`);
    } catch (err) {
      log.warn(`battle file ${f}: not restored (${err})`);
    }
  }
}

export function registerBattle() {
  restoreBattles();
  reopenedAt = Date.now();
  // request1443 {itype: 1 BeginMatch / 2 CancelMatch, battleType}.
  on(1443, (s, req, hdr) => {
    const r = req as { itype?: number; battleType?: number };
    const itype = r.itype ?? 1;
    const battleType = r.battleType ?? 5;
    // shortly before a maintenance: new matches have to wait (the banner in the game has the time)
    if (itype === 1 && matchesStopped()) return s.send(1443, { itype, matchTime: 0, battleType, haveBattle: false }, { uid: hdr.uid, errcode: 160520 });
    if (itype === 1) playing(s.userId);
    const hook = matchHooks.get(battleType);
    if (hook) {
      if (itype === 1) leaveQueue(s.userId);
      return hook(s, itype, hdr);
    }
    if (process.env.MT_BOSS_TEST && itype === 1) { // local testing only: every match is the boss
      s.send(1443, { itype, matchTime: 0, battleType, haveBattle: false }, { uid: hdr.uid });
      return void setTimeout(() => startBattle([s], ACTIVITY_BATTLE, undefined, { boss: process.env.MT_BOSS_TEST }), 1500);
    }
    const p = loadPlayer(s.userId);
    if (itype === 1 && battleType === RANKED && p && !rankedUnlocked(p)) return s.send(1443, { itype, matchTime: 0, battleType, haveBattle: false }, { uid: hdr.uid, errcode: 1 });
    s.send(1443, { itype, matchTime: 0, battleType, haveBattle: false }, { uid: hdr.uid });
    if (itype === 1) joinQueue(s, battleType);
    else leaveQueue(s.userId);
  });

  // request1501 {ty, cfgid, skinId}: start a level. Only ty 9 (Trial, the shop's "Try" on a skin) is used by the 2.1 client. Ours also sends
  // a map's item id as cfgid ("Try" on a battle map).
  on(1501, (s, req, hdr) => {
    const r = req as { ty?: number; cfgid?: number; skinId?: number };
    const cfgid = Number(r.cfgid) || 0;
    const skinId = Number(r.skinId) || 0;
    const map = isMap(cfgid) && isReleased(cfgid) ? cfgid : 0;
    const p = map ? loadPlayer(s.userId) : null;
    const team = p ? (p.lineups.find((l) => l.used === 1 && l.itype === 1) ?? p.lineups[0])?.members ?? [] : [];
    const first = p?.roles.find((x) => x.roleuid === team.find((m) => p.roles.some((y) => y.roleuid === m.roleuid))?.roleuid)?.rolecfgid ?? 0;
    const ok = r.ty === TRIAL && (map ? !!first : !!table('Cfg_Hero_Json')[cfgid] && (!skinId || !!table('Cfg_HeroSkin_Json')[skinId])) && !battles.has(s.userId);
    s.send(1501, {}, { uid: hdr.uid, ...(ok ? {} : { errcode: 1 }) });
    if (!ok) return;
    leaveQueue(s.userId);
    startBattle([s], TRIAL, map ? { cfgid: first, skinId: 0, map } : { cfgid, skinId });
  });

  // request1130 {requserid, lookuserid, ty, name}: spectate a friend's battle (ty 1) or leave it (ty 2). The answer is an echo; the
  // same message goes to the players and other spectators (their "N watching" list). Joining sends the battle as response1111
  // reconnect 3 (BattleReconnectType.Watch); from then on the spectator gets the battle's 1112 frames with the watched player's hand
  // (the other one masked). Leaving
  // must always be answered: the client only exits the battle scene on the reply.
  on(1130, (s, req, hdr) => {
    const r = req as { lookuserid?: number; ty?: number; name?: string };
    const look = Number(r.lookuserid) || 0, ty = Number(r.ty) || 0;
    const me = loadPlayer(s.userId);
    const body = { requserid: s.userId, lookuserid: look, ty, name: me ? shownName(me.userId, me.nickname, me) : String(r.name ?? '') };
    const b = battles.get(look);
    const others = (x: Battle) => [...x.sessions.values(), ...[...(x.watchers?.values() ?? [])].map((w) => w.s)].filter((o) => o !== s);
    if (ty === 2) {
      watching.delete(s.userId); // also from a battle that is over: no result any more
      missedResult.delete(s.userId);
      for (const x of new Set(battles.values())) if (x.watchers?.delete(s.userId)) for (const o of others(x)) o.send(1130, body);
      return s.send(1130, body, { uid: hdr.uid });
    }
    if (ty !== 1 || !b || b.engine.over || b.battleType === 4 || battles.has(s.userId) || look === s.userId)
      return s.send(1130, body, { uid: hdr.uid, errcode: 1 });
    const side = b.engine.teams.find((t) => b.meta.get(t)?.userId === look) ?? b.engine.teams[0];
    playing(s.userId);
    (b.watchers ??= new Map()).set(s.userId, { s, name: body.name, team: side.teamid });
    watching.set(s.userId, b);
    if (me) { // Profile > Career: friendly / password matches spectated
      const st = pstatsOf(me);
      if (PWD_TYPES.has(b.battleType)) st.pwdWatch++; else if (FRIEND_TYPES.has(b.battleType)) st.friendWatch++;
      savePlayer(me);
    }
    s.send(1130, body, { uid: hdr.uid });
    for (const o of others(b)) o.send(1130, body);
    sendWatched(s, b, side);
    // "spectate N battles": once per battle (the client sends 1130 again after a reconnect or a switch of the watched side)
    const counted = (b.spectateCounted ??= new Set<number>());
    if (me && !counted.has(me.userId)) {
      counted.add(me.userId);
      taskProgress(me, 10, 1);
      savePlayer(me);
    }
  });

  // request1140 {battleId}: Battle TV of a Circle battle share. The id is "<ServerID>_<post time>_<battle id>" (the battle id has
  // a '_' itself). Always answered (the client shows a spinner).
  on(1140, (s, req, hdr) => {
    const id = String((req as { battleId?: string }).battleId ?? '').split('_').slice(2).join('_');
    const tv = id ? tvReplay(id) : null;
    if (!tv) return s.send(1140, {}, { uid: hdr.uid, errcode: 1 });
    playing(s.userId);
    s.send(9104, { ranked: tv.ranked, battleId: id }); // the title at the end names the replayed battle, not the last one played
    s.send(1140, tv, { uid: hdr.uid });
  });

  // Trial sandbox menu (UIBattleTrialModeView, in every type 9 battle). The changes are kept in b.trial. A new order, gear and items
  // apply to the running battle (Engine.trialPick); talents are set up by the battle-start scripts, so picking one restarts the trial
  // with it, as "Reset" (1504, no response) does.
  const trialOf = (s: Session) => {
    const b = battles.get(s.userId);
    if (!b || b.battleType !== TRIAL || !b.trial || b.engine.over) return null;
    const team = b.engine.teams.find((t) => b.meta.get(t)?.userId === s.userId);
    return team ? { b, team, trial: b.trial } : null;
  };
  const resetTrial = (s: Session) => {
    const x = trialOf(s);
    if (!x) return;
    abandonBattle(s.userId);
    startBattle([s], TRIAL, { ...x.trial, openAll: undefined }, { inScene: true });
  };
  on(1504, (s) => resetTrial(s));
  // request1505 {itemId}: gear (Cfg_Item type 5 / an equip id) for the tried hero, or a battle item for the team.
  on(1505, (s, req, hdr) => {
    const x = trialOf(s);
    const itemId = Number((req as { itemId?: number }).itemId) || 0;
    const it = table('Cfg_Item_Json')[itemId];
    const equipId = Number(it?.itemType) === 5 ? Number(it?.para1) || 0 : table('Cfg_Equip_Json')[itemId] ? itemId : 0;
    if (!x || !itemId) return s.send(1505, { roleuid: '', equipId: 0, equipLv: 0 }, { uid: hdr.uid, errcode: 1 });
    const e = x.b.engine;
    if (!x.b.started || e.turnTeam !== x.team || e.pendingChoice) return s.send(1505, { roleuid: '', equipId: 0, equipLv: 0 }, { uid: hdr.uid });
    if (equipId) {
      const c = x.team.cells.find((y) => y.heroId === x.trial.cfgid) ?? x.team.cells[0];
      const lv = Number(globalStr('trialEquipLv')) || 10;
      (x.trial.equips ??= {})[c.heroId] = equipId;
      s.send(1505, { roleuid: c.roleuid, equipId, equipLv: lv }, { uid: hdr.uid });
      if (c.hpNow <= 0) return resetTrial(s); // a fallen hero cannot wear it
      act(x.b, { op: 'trialPick', t: ti(x.b, x.team), skill: equipId, cell: c.cellid, lv });
      return void flush(x.b);
    }
    const [skill] = itemSkills([itemId]);
    if (!skill) return s.send(1505, { roleuid: '', equipId: 0, equipLv: 0 }, { uid: hdr.uid, errcode: 1 });
    const items = (x.trial.items ?? teamItems.get(x.team) ?? []).filter((i) => i && i !== itemId); // the trial's items (defaults included)
    x.trial.items = [itemId, ...items].slice(0, 2); // two slots: the one picked longer ago makes room
    s.send(1505, { roleuid: '', equipId: 0, equipLv: 0 }, { uid: hdr.uid });
    act(x.b, { op: 'trialPick', t: ti(x.b, x.team), skill, old: itemSkills(items.slice(1))[0] });
    flush(x.b);
  });
  // request1506 {roleuids}: the player's heroes in their new order.
  on(1506, (s, req, hdr) => {
    const x = trialOf(s);
    const order = ((req as { roleuids?: string[] }).roleuids ?? []).map(String);
    const cur = x ? x.team.cells.map((c) => c.roleuid) : [];
    if (!x || order.length !== cur.length || !cur.every((u) => order.includes(u))) return s.send(1506, { roleuids: cur }, { uid: hdr.uid, errcode: 1 });
    x.team.cells.sort((a, b) => order.indexOf(a.roleuid) - order.indexOf(b.roleuid));
    x.team.cells.forEach((c, i) => { c.pos = i + 1; });
    x.trial.order = order;
    saveRec(x.b);
    s.send(1506, { roleuids: order }, { uid: hdr.uid });
  });
  // request1507 {rolecfgid, talentId}: try a talent on a hero of the team (owned or not: it is a trial).
  on(1507, (s, req, hdr) => {
    const x = trialOf(s);
    const r = req as { rolecfgid?: number; talentId?: number };
    const hero = Number(r.rolecfgid) || 0, talentId = Number(r.talentId) || 0;
    const c = x?.team.cells.find((y) => y.heroId === hero);
    const ok = !!x && !!c && (!talentId || Number(table('Cfg_HeroTalent_Json')[talentId]?.heroId) === hero);
    if (!ok) return s.send(1507, { rolecfgid: hero, talentId: 0 }, { uid: hdr.uid, errcode: 1 });
    (x!.trial.talents ??= {})[hero] = talentId;
    s.send(1507, { rolecfgid: hero, talentId }, { uid: hdr.uid });
    resetTrial(s);
  });

  // request1605 {ty: Constant.EnumGameModelType}: the client's screen state; SCENE_LOADED values start a waiting battle.
  on(1605, (s, req, hdr) => {
    (s as unknown as { activity?: unknown }).activity = { ty: (req as { ty?: number }).ty ?? 0, since: Date.now() };
    s.send(1605, {}, { uid: hdr.uid });
    const b = battles.get(s.userId);
    if (b && !b.started) log.game(`battle ${b.battleId}: ${s.userId} reports state ${(req as { ty?: number }).ty ?? 0}`);
    if (!b || b.started || !SCENE_LOADED.has(Number((req as { ty?: number }).ty))) return;
    sceneLoaded(b, s.userId);
  });

  // request1112 {clntevents: Any[]}: UseCardEvent / EndRoundEvent / ChooseCardEvent / DiscardEvent.
  on(1112, (s, req, hdr) => {
    const b = battles.get(s.userId);
    const me = b && teamOfUser(b, s.userId);
    if (!b || !me) return s.send(1112, { srvevents: [] }, { uid: hdr.uid });
    const e = b.engine;
    let played = false;
    for (const ev of unpackEvents((req as { clntevents?: unknown }).clntevents)) {
      log.game(`#${s.id} battle ${b.battleId} <- ${ev.type} ${JSON.stringify(ev.body)}`);
      // Before the first turn only the exchange is answered: a card played or a turn ended here would run in the engine (teams[0]
      // counts as on turn) and replace the mulligan's timer.
      if ((!b.started || b.inits) && ev.type !== 'DiscardEvent') return s.send(1112, { srvevents: [] }, { uid: hdr.uid });
      if (ev.type === 'UseCardEvent') {
        const held = me.cardsNow.find((c) => c.uid === String(ev.body.cardid));
        const err = held && e.stunLocked(held) ? 8 : act(b, { op: 'useCard', t: ti(b, me), uid: String(ev.body.cardid), target: String(ev.body.defcellid ?? '') });
        // The client (FightController.OnMsgErrEvent) unlocks card play only for ErrEvent ty 6: any other code leaves the hand
        // locked for the rest of the turn. Every rejection here is "can't play this card now", so it is always sent as 6
        // (ui_fight_errorcode_6, reworded in content/cfg_patches); the engine's reason goes to the log.
        if (!err) played = true;
        if (err) {
          log.game(`battle ${b.battleId}: ${me.teamid} card ${String(ev.body.cardid)} rejected (${err})`);
          e.emit('ErrEvent', { ty: 6 });
          // The client hid the card when it was dropped (CardRemoveFlag.ClientRm) and ErrEvent only unlocks the hand: the card
          // stayed invisible but kept its hand slot (live: a Vault Key, 6 cards in hand, 5 shown). Taking it out and dealing it
          // back makes the client show it again (checked in the emulator: it comes back and plays normally); the deck count is
          // re-sent because the client counts the deal as a draw.
          const card = me.cardsNow.find((c) => c.uid === String(ev.body.cardid));
          if (card) {
            e.emitCards(me, [card], 2);
            e.emitCards(me, [card], 1);
            e.emitLib(me);
          }
          // It also took the card's cost off its own count of the Mana (ClientMananow, which decides what can be played; the
          // number on screen is another one), and only a Mana event sets that right: after a few refused cards every card said
          // "Not enough Mana!" at 9/10 (live report 2026-12-16: 1 + 3 + 1 + 3 + 1 refused while a choice was open).
          e.emitMp(me);
        }
      } else if (ev.type === 'EndRoundEvent') {
        act(b, { op: 'endTurn', t: ti(b, me) });
      } else if (ev.type === 'ChooseCardEvent') {
        act(b, { op: 'choose', t: ti(b, me), uids: ((ev.body.cardids as string[]) ?? []).map(String) });
      } else if (ev.type === 'DiscardEvent' && b.inits) {
        s.send(1112, { srvevents: [] }, { uid: hdr.uid });
        return mulliganAnswer(b, me, ((ev.body.cardids as string[]) ?? []).map(String));
      }
    }
    // The requester gets the events as the 1112 answer, the opponent as a push.
    const packed = flush(b, s) ?? [];
    s.send(1112, { srvevents: packed }, { uid: hdr.uid });
    afterAction(b);
    if (played) cardPlayed(b, me);
  });

  // request1111: the client asks for the battle state (after a reconnect / login with a battle in progress).
  on(1111, (s, _req, hdr) => {
    const b = battles.get(s.userId);
    if (!b || b.engine.over) return s.send(1111, { pid: 1111, reconnect: 0 }, { uid: hdr.uid });
    sendReconnect(s, b, hdr.uid);
  });

  // request1113 {op}: in-battle options; op 1 = surrender.
  on(1113, (s, req, hdr) => {
    const b = battles.get(s.userId);
    log.game(`#${s.id} request1113 op=${(req as { op?: number }).op}`);
    s.send(1113, { pid: 1113, userId: s.userId }, { uid: hdr.uid });
    const me = b && teamOfUser(b, s.userId);
    if (b && me && !b.engine.over && (req as { op?: number }).op === 1) {
      act(b, { op: 'surrender', t: ti(b, me) });
      b.surrendered = true;
      flush(b);
      finish(b);
    }
  });
  // request1122 {op, teamid, cellid}: hero highlight / target hint; echo to the sender, show to the opponent.
  on(1122, (s, req, hdr) => {
    const r = req as { op?: number; teamid?: string; cellid?: string };
    const body = { op: r.op ?? 0, teamid: r.teamid ?? '', cellid: r.cellid ?? '' };
    s.send(1122, body, { uid: hdr.uid });
    const b = battles.get(s.userId);
    if (b) for (const o of b.sessions.values()) if (o !== s) o.send(1122, body);
  });
  // request1123 {teamid}: skip the hero banter (Cfg_BattleChat). op 1 = one side skipped (the other sees a hint), op 2 = stop it.
  // Against the AI (one human) it stops at once; in PvP once both humans skipped. The set is cleared at each turn start.
  on(1123, (s, req, hdr) => {
    const teamid = String((req as { teamid?: string }).teamid ?? '');
    const b = battles.get(s.userId);
    if (!b) return s.send(1123, { op: 2, teamid }, { uid: hdr.uid });
    (b.skipChat ??= new Set()).add(teamid);
    const humans = [...b.sessions.keys()].map((t) => t.teamid);
    const op = humans.every((id) => b.skipChat!.has(id)) ? 2 : 1;
    const all = new Set([s, ...b.sessions.values()]);
    for (const o of all) o.send(1123, { op, teamid }, o === s ? { uid: hdr.uid } : undefined);
  });
  // request1121 {teamid, cellid, emoji}: battle emote; show to both players.
  on(1121, (s, req, hdr) => {
    const r = req as { teamid?: string; cellid?: string; emoji?: number };
    const body = { teamid: r.teamid ?? '', cellid: r.cellid ?? '', emoji: r.emoji ?? 0 };
    s.send(1121, body, { uid: hdr.uid });
    const b = battles.get(s.userId);
    if (b) (b.emoted ??= new Set()).add(s.userId);
    if (b) for (const o of b.sessions.values()) if (o !== s) o.send(1121, body);
  });
  // request1118 {carduid, ty}: hand sorting; echo.
  on(1118, (s, req, hdr) => s.send(1118, { carduid: String((req as { carduid?: string }).carduid ?? ''), ty: (req as { ty?: number }).ty ?? 0 }, { uid: hdr.uid }));
}
