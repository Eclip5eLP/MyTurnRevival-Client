// Draft mode: matchmaking, the alternating pick phase, the deck stage and the battle with the drafted decks.
//
// Two entries in the 2.1 client lead here (UIMainUILobbyTypeDialog, UI_MainUI_LobbyType_Prefab):
//   * BtnPvp, the "Draft mode" card players can open: lobby type 2 (MainUIModel: Rank). Its lobby shows the Ranked tier
//     (Cfg_Rank mods 7, the 15 tiers the Draft rules text describes) and "Today's card pool"; Start sends request1443
//     {1, battleType 7} straight to matching (no deck chooser). It is clickable once peakModSwitch is 2 for the player
//     (CheckIsOpen(Func_PeakMode) -> _unLockPeak; economy.ts: Chronicles chapter 5). Rank and season: arena.ts RANKED.
//   * BtnArena, lobby type 1, the older run format (BattleType.Peak 6: 5 wins / 2 losses, tickets 1451/1452, NewPeak). Its
//     click flag (_unLockPreGroup) is only set by RefreshCanClick, which nothing calls, so 2.1 never opens it; the server
//     still implements it (run state and Protocol.NewPeak: peak_state.ts).
//
// Protocol (decoded from the 2.1 client: PeakController, PeakModel, UIPeakMainLayer, UIPeakStage1View/3View, Buy2DialogLayer):
//   1451 {type 0 gold / 1 crystals / 2 Draft Ticket, multiple} buy a run          -> response1451 {newPeak, awards}
//   1443 {itype 1, battleType 6} match (Start, or the dialog's Free button = take the daily free run)
//   push 1470 {stage, cards = pool, cardLv, userId, heroTalents}  opens UIPeakMainLayer, stage 1 = pick screen
//   push 1473 {userId, endTime, totalCd}                          whose pick it is (PeakModel.ParseTurn; 1470 does not set it)
//   1471 {carId, state 1}  a card is looked at: relayed to the opponent as push 1472 {sCardId, sUserId}; no answer
//   1471 {carId, state 2}  pick                -> 1471 {sCardId, sUserId, stage, sSkinId} to both
//   1475 {carId, skin}     skin for a picked/looked-at hero -> 1475 {sUserId, carId, skin} to both
//   push 1480 {stage (2 = deck screen, UI_Lobby_PeakStage_3), userIds = ready users, endTime, totalCd}
//   1481 {linedata, state 1 edit / 2 ready}  state 2 -> 1481 {userId} to both (marks that user ready); state 1 no answer
//   1482 {userId, carId, telentId} talent (Random Pool only) -> 1482 echo
//   both ready -> the normal battle (1111 battleType 6) with the drafted decks; result 1444 carries newPeak
//   1452 {itemId} collect the finished run's reward -> response1452 {newPeak, awards}
//   1453 {} today's pool for the lobby's card pool dialog -> {cards, cardLv, refreshTime, heroTalents}
// PeakStage.left is always the receiving player (UIPeakStage1View.RefreshCardStatusWhenTeamFull counts left as "mine").
// Pool: 12 heroes (3 rows), 9 gear (3 x 3), 5 items (1 row of 5) (PeakModel.GetPeakCard); each side drafts 4 heroes of different
// colours (UIPeakStage1View.RefreshHeroCardsWithSameType), 4 gear and 2 items, picking alternately (20 picks).
import { purchase } from './admin.ts';
import { on, type Session } from './game.ts';
import { log } from './log.ts';
import { table, globalStr, globalInts } from './cfg.ts';
import { loadPlayer, savePlayer, addItem, ITEM_GOLD, type PlayerRecord } from './players.ts';
import { grant, isReleased, type ItemGrant } from './awards.ts';
import { PEAK, RANKED } from './arena.ts';
import { functionSwitches } from './economy.ts';
import { startBattle, aiMatchMs, pickNpc, registerMatchHook, registerResultHook, activeBattle, type Deck } from './battle.ts';
import { peakOf, newPeakMsg, currState, dayKey, nextRefresh, wins, runOver, freeAvailable, type EntryKind } from './peak_state.ts';
import { shownName } from './names.ts';

const ITEM_CRYSTAL = 120601;
const ITEM_TICKET = 120606; // Draft Ticket (ItemModel.GetMyArenaTick)
const ITEM_PLUME = 120607; // Fantasy Plume
const ITEM_OBSIDIAN_FRAME = 120638; // Random Obsidian Card Frame

const HEROES = 12;
const EQUIPS = 9; // 9 gear and 5 items, as in the original (user 2026-12-09; was 8 and 4)
const ITEMS = 5;
const NEED = { hero: 4, equip: 4, item: 2 } as const;
type Kind = keyof typeof NEED;

const cardLv = () => Number(globalStr('duelModeConstLv')) || 10;
const pickSecs = () => Number(globalStr('duelModeOneTageTime')) || 15;
const deckSecs = () => Math.max(...globalInts('duelModeTowTageTime'), 30);
const fast = () => !!process.env.MT_FAST;

// ------------------------------------------------------------------------------------------------ rewards
/**
 * Run rewards by wins (Cfg_PeakAward winCount 0-5). Its award1 / award2 ids (81-86, 31-36) are server-side Cfg_Award rows that
 * no client build contains, so the amounts come from the mode's own texts: a free run gives gold (ui_lobby_peak_14: 15, 25,
 * 35, 50, 70, 100), a bought run Fantasy Plumes (ui_lobby_peak_15: 50, 100, 150, 250, 350, 500) times the chosen multiple;
 * 5 wins add a Random Obsidian Card Frame (peakAward1_6).
 */
const FREE_GOLD = [15, 25, 35, 50, 70, 100];
const PAID_PLUMES = [50, 100, 150, 250, 350, 500];
function runReward(kind: EntryKind, multiple: number, w: number): ItemGrant[] {
  const i = Math.min(Math.max(w, 0), 5);
  const out: ItemGrant[] = kind === 'free' ? [{ itemId: ITEM_GOLD, num: FREE_GOLD[i] }] : [{ itemId: ITEM_PLUME, num: PAID_PLUMES[i] * multiple }];
  if (w >= 5) out.push({ itemId: ITEM_OBSIDIAN_FRAME, num: 1 });
  return out;
}

// ------------------------------------------------------------------------------------------------ pool
/** Seeded RNG (mulberry32): today's pool is the same for everyone all day. */
function rng(seed: number) {
  let a = seed >>> 0;
  return () => {
    a = (a + 0x6d2b79f5) >>> 0;
    let t = a;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}
const hash = (s: string) => [...s].reduce((h, c) => (Math.imul(h, 31) + c.charCodeAt(0)) >>> 0, 7);

const heroColor = (id: number) => Number(table('Cfg_Hero_Json')[id]?.heroType) || 0;
function kindOf(id: number): Kind {
  if (table('Cfg_Hero_Json')[id]) return 'hero';
  if (table('Cfg_Equip_Json')[id]) return 'equip';
  return 'item';
}

/** The Cfg_Item card of a hero (itemType 3) or gear (itemType 5): para1 = the hero / equip id. */
function cardItem(itemType: number, id: number): number {
  const row = Object.values(table('Cfg_Item_Json')).find((i) => Number(i.itemType) === itemType && Number(i.para1) === id);
  return Number(row?.itemId) || 0;
}

/** Cards that can be drafted: Cfg_Hero / Cfg_Equip / Cfg_Item (battle items, itemType 6) rows with peakRandom > 0, released
 *  only: the unfinished heroes (Bard, Kylin, Shinobi, Onimusha), their gear and three battle items keep peakRandom but their
 *  card items are dated 2031 (awards.ts isReleased), and the random drops leave them out already. */
function candidates() {
  const heroes = Object.values(table('Cfg_Hero_Json')).filter((h) => Number(h.peakRandom) > 0 && Number(h.active) === 1 && Number(h.selectable) === 1)
    .map((h) => Number(h.hero_id)).filter((id) => { const it = cardItem(3, id); return !it || isReleased(it); });
  const equips = Object.values(table('Cfg_Equip_Json')).filter((e) => Number(e.peakRandom) > 0 && Number(e.isActive) === 1).map((e) => Number(e.id))
    .filter((id) => { const it = cardItem(5, id); return !it || isReleased(it); });
  const items = Object.values(table('Cfg_Item_Json')).filter((i) => Number(i.itemType) === 6 && Number(i.peakRandom) > 0 && isReleased(Number(i.itemId)))
    .map((i) => Number(i.itemId));
  return { heroes, equips, items };
}

function sample<T>(list: T[], n: number, rand: () => number): T[] {
  const a = [...list];
  for (let i = a.length - 1; i > 0; i--) {
    const j = Math.floor(rand() * (i + 1));
    [a[i], a[j]] = [a[j], a[i]];
  }
  return a.slice(0, n);
}

/**
 * A pool: 12 heroes, three of each of four colours (the fifth colour sits out), 9 gear and 5 battle items, in client order (heroes,
 * gear, items). The client sorts the heroes by colour and shows them as four columns of three (PeakModel.ParseCardPool, GetPeakCard),
 * one colour each. It was two of every colour and two random ones, so the columns mixed colours (user 2026-12-16).
 */
const COLORS = 4;
export function makePool(rand: () => number): number[] {
  const c = candidates(), each = HEROES / COLORS;
  const byColor = new Map<number, number[]>();
  for (const h of c.heroes) byColor.set(heroColor(h), [...(byColor.get(heroColor(h)) ?? []), h]);
  const colors = sample([...byColor.values()].filter((list) => list.length >= each), COLORS, rand);
  const heroes = colors.flatMap((list) => sample(list, each, rand));
  return [...sample(heroes, HEROES, rand), ...sample(c.equips, EQUIPS, rand), ...sample(c.items, ITEMS, rand)];
}

/** Today's Pool (weekdays) or a fresh Random Pool per match: PeakController.IsRandomCardPool = the weekday is in
 *  duelModeDailyPlay ("7;1"), counted DayOfWeek + 1 (1 Sunday ... 7 Saturday): the mode's text says "Saturday and Sunday with
 *  random cards and optional talents". Compared with getUTCDay() (0 = Sunday) the server ran the Random Pool on Mondays only and
 *  refused weekend talent picks the client offered (live 2026-12-06, a Sunday: 11 x response1482 errcode 1).
 *  MT_PEAK_POOL=random|daily forces one (testing). */
export function isRandomPool(now = new Date()): boolean {
  if (process.env.MT_PEAK_POOL) return process.env.MT_PEAK_POOL === 'random';
  return globalInts('duelModeDailyPlay').includes(now.getUTCDay() + 1);
}
const todayPool = () => makePool(rng(hash(`peak-${dayKey()}`)));

// ------------------------------------------------------------------------------------------------ drafts
interface Side {
  userId: number; // AI: the Cfg_ArenaNPC id (also its battle team id)
  s?: Session;
  npc?: Record<string, unknown>;
  nickname: string;
  avatar: string;
  picks: number[]; // in pick order
  skins: Map<number, number>;
  talents: Map<number, number>;
  lineup?: { heroes: number[]; equips: number[]; items: number[] };
  ready: boolean;
}

interface Draft {
  id: string;
  battleType: number;
  sides: [Side, Side];
  pool: number[];
  random: boolean;
  first: number; // side index that picks first
  turn: number; // side index whose pick it is
  stage: 1 | 2;
  endTime: number;
  totalCd: number;
  timer?: ReturnType<typeof setTimeout>;
  done?: boolean;
}

const drafts = new Map<number, Draft>(); // by human userId
let nextDraft = 1;

const of = (side: Side, k: Kind) => side.picks.filter((id) => kindOf(id) === k);
const taken = (d: Draft) => new Set(d.sides.flatMap((x) => x.picks));
const otherSide = (d: Draft, side: Side) => (d.sides[0] === side ? d.sides[1] : d.sides[0]);

function skinOf(side: Side, heroId: number) {
  return side.skins.get(heroId) || Number(table('Cfg_Hero_Json')[heroId]?.hero_id) * 10;
}

/** Protocol.Role for a drafted hero (PeakModel.ChangeTeamLineupData reads roleuid, rolecfgid, rolelv, skin, talents[0]). */
function roleMsg(side: Side, heroId: number) {
  const skills = String(table('Cfg_Hero_Json')[heroId]?.skills ?? '').split(';').map(Number).filter(Boolean)
    .map((skillid) => ({ skillid, skilllv: 1, skillrevol: 0, mpreduce: 0 }));
  const talent = side.talents.get(heroId);
  return { roleuid: `peak_${heroId}`, rolecfgid: heroId, rolelv: cardLv(), skin: skinOf(side, heroId), skins: [skinOf(side, heroId)], skills,
    talents: talent ? [{ talentId: talent, state: 2, forget: 0 }] : [] };
}

function peakMsg(side: Side) {
  const heroes = side.lineup?.heroes ?? of(side, 'hero');
  const equips = side.lineup?.equips ?? of(side, 'equip');
  return { userId: side.userId, nickName: side.nickname, avatar: side.avatar, roles: heroes.map((h) => roleMsg(side, h)),
    equips: equips.map((equipId) => ({ equipId, equipLv: cardLv() })), items: side.lineup?.items ?? of(side, 'item') };
}

function stageMsg(d: Draft, viewer: Side) {
  return { stage: d.stage, endTime: d.endTime, left: peakMsg(viewer), right: peakMsg(otherSide(d, viewer)), firstUserId: d.sides[d.first].userId,
    totalCd: d.totalCd, currOpUserId: d.stage === 1 ? d.sides[d.turn].userId : 0 };
}

const humansOf = (d: Draft) => d.sides.filter((x) => x.s);
function sendAll(d: Draft, cmd: number, body: (viewer: Side) => Record<string, unknown>, except?: Side) {
  for (const x of humansOf(d)) if (x !== except && !x.s!.socket.destroyed) x.s!.send(cmd, body(x));
}

/** Can `side` take `card` now? Category not full; a hero must not repeat a colour unless no other hero is left for it. */
function legal(d: Draft, side: Side, card: number, strictColor = true): boolean {
  if (!d.pool.includes(card) || taken(d).has(card)) return false;
  const k = kindOf(card);
  if (of(side, k).length >= NEED[k]) return false;
  if (k === 'hero' && strictColor) {
    const colors = new Set(of(side, 'hero').map(heroColor));
    if (colors.has(heroColor(card))) {
      const free = d.pool.filter((c) => kindOf(c) === 'hero' && !taken(d).has(c) && !colors.has(heroColor(c)));
      return free.length === 0;
    }
  }
  return true;
}

/** AI / timeout pick: the category with the most still missing, a random legal card of it. */
function autoPick(d: Draft, side: Side): number {
  const left = d.pool.filter((c) => legal(d, side, c));
  const need = (k: Kind) => (NEED[k] - of(side, k).length) / NEED[k];
  const order = (['hero', 'equip', 'item'] as Kind[]).sort((a, b) => need(b) - need(a));
  for (const k of order) {
    const list = left.filter((c) => kindOf(c) === k);
    if (list.length) return list[Math.floor(Math.random() * list.length)];
  }
  const any = d.pool.filter((c) => legal(d, side, c, false));
  return any[0] ?? 0;
}

function startDraft(sessions: Session[], battleType: number) {
  const recs = sessions.map((s) => loadPlayer(s.userId));
  if (recs.some((p) => !p)) return;
  const human = (s: Session, p: PlayerRecord): Side => ({ userId: p.userId, s, nickname: shownName(p.userId, p.nickname, p), avatar: p.avatar, picks: [], skins: new Map(),
    talents: new Map(), ready: false });
  const sides = sessions.map((s, i) => human(s, recs[i]!));
  if (sides.length === 1) {
    const npc = pickNpc(0);
    const nameKey = String(npc.name_language ?? '');
    sides.push({ userId: Number(npc.id), npc, nickname: String(table('Cfg_Language_Json')[nameKey]?.en ?? nameKey), avatar: String(npc.portrait ?? ''),
      picks: [], skins: new Map(), talents: new Map(), ready: false });
  }
  const random = isRandomPool();
  const first = Math.random() < 0.5 ? 0 : 1;
  const d: Draft = { id: `d${Date.now()}_${nextDraft++}`, battleType, sides: sides as [Side, Side], pool: random ? makePool(Math.random) : todayPool(), random, first,
    turn: first, stage: 1, endTime: 0, totalCd: pickSecs() };
  for (const x of humansOf(d)) drafts.set(x.userId, d);
  log.game(`draft ${d.id}: ${d.sides.map((x) => x.userId).join(' vs ')} (${random ? 'random' : "today's"} pool) ${d.pool.join(',')}`);
  // The pick screen deals the cards first (UIPeakStage1View.DelayShowCardCo): the first turn gets a few extra seconds.
  d.endTime = Math.floor(Date.now() / 1000) + d.totalCd + 4;
  sendAll(d, 1470, (v) => ({ stage: stageMsg(d, v), cards: d.pool, cardLv: cardLv(), userId: v.userId, heroTalents: [] }));
  sendTurn(d, 4000);
}

function sendTurn(d: Draft, extraMs = 0) {
  clearTimeout(d.timer);
  const side = d.sides[d.turn];
  if (!extraMs) d.endTime = Math.floor(Date.now() / 1000) + d.totalCd;
  sendAll(d, 1473, () => ({ userId: side.userId, endTime: d.endTime, totalCd: d.totalCd }));
  let ms: number;
  if (!side.s || side.s.socket.destroyed) {
    const lo = Number(globalStr('duelModeAiSelectTimeMini')) || 2;
    const hi = Number(globalStr('duelModeAiSelectTimeMax')) || 3;
    ms = fast() ? 50 : extraMs + (lo + Math.random() * (hi - lo)) * 1000;
  } else ms = extraMs + (d.totalCd + 2) * 1000;
  d.timer = setTimeout(() => {
    if (d.done || d.stage !== 1 || d.sides[d.turn] !== side) return;
    const card = autoPick(d, side);
    if (side.s) log.game(`draft ${d.id}: ${side.userId} ran out of time, picks ${card}`);
    if (card) pick(d, side, card);
  }, ms);
}

function pick(d: Draft, side: Side, card: number, uid?: unknown) {
  side.picks.push(card);
  log.game(`draft ${d.id}: ${side.userId} picks ${card} (${kindOf(card)}) [${side.picks.length}/10]`);
  for (const x of humansOf(d)) {
    if (x.s!.socket.destroyed) continue;
    x.s!.send(1471, { sCardId: card, sUserId: side.userId, stage: stageMsg(d, x), sSkinId: kindOf(card) === 'hero' ? skinOf(side, card) : 0, twId: '' },
      x === side && uid !== undefined ? { uid: uid as number } : {});
  }
  if (d.sides.every((x) => x.picks.length >= 10)) return deckStage(d);
  d.turn = 1 - d.turn;
  if (d.sides[d.turn].picks.length >= 10) d.turn = 1 - d.turn;
  sendTurn(d);
}

/** Stage 2 (UIPeakStage3View): arrange the deck, pick talents (Random Pool), Ready. */
function deckStage(d: Draft) {
  clearTimeout(d.timer);
  d.stage = 2;
  d.totalCd = deckSecs();
  d.endTime = Math.floor(Date.now() / 1000) + d.totalCd;
  log.game(`draft ${d.id}: picks done, deck stage (${d.totalCd} s)`);
  sendAll(d, 1480, (v) => ({ stage: stageMsg(d, v), userIds: [], endTime: d.endTime, totalCd: d.totalCd }));
  const ai = d.sides.find((x) => !x.s);
  if (ai) {
    if (d.random) for (const h of of(ai, 'hero')) {
      const ts = Object.values(table('Cfg_HeroTalent_Json')).filter((t) => Number(t.heroId) === h && Number(t.visible) !== 0);
      if (ts.length) ai.talents.set(h, Number(ts[Math.floor(Math.random() * ts.length)].id));
    }
    setTimeout(() => setReady(d, ai), fast() ? 50 : 2500 + Math.random() * 3000);
  }
  d.timer = setTimeout(() => {
    for (const x of d.sides) if (!x.ready) setReady(d, x);
  }, fast() ? 3000 : (d.totalCd + 2) * 1000);
}

function setReady(d: Draft, side: Side, uid?: unknown) {
  if (d.done || side.ready) return;
  side.ready = true;
  for (const x of humansOf(d)) {
    if (!x.s!.socket.destroyed) x.s!.send(1481, { userId: side.userId }, x === side && uid !== undefined ? { uid: uid as number } : {});
  }
  if (d.sides.every((x) => x.ready)) {
    clearTimeout(d.timer);
    d.timer = setTimeout(() => fight(d), fast() ? 50 : 1500);
  }
}

function deckOf(d: Draft, side: Side): Deck {
  const heroes = side.lineup?.heroes ?? of(side, 'hero');
  const equips = side.lineup?.equips ?? of(side, 'equip');
  return {
    heroes: heroes.map((heroId, i) => ({ heroId, lv: cardLv(), skin: skinOf(side, heroId), equipId: equips[i] ?? 0, equipLv: cardLv(),
      talentId: d.random ? side.talents.get(heroId) ?? 0 : 0 })),
    items: side.lineup?.items ?? of(side, 'item'),
  };
}

const fighting = new Map<number, Deck>(); // userId -> drafted deck of the running battle (for NewPeak.lastWin*)
function fight(d: Draft) {
  if (d.done) return;
  d.done = true;
  clearTimeout(d.timer);
  for (const x of humansOf(d)) drafts.delete(x.userId);
  const live = humansOf(d).filter((x) => !x.s!.socket.destroyed);
  if (!live.length) return log.game(`draft ${d.id}: nobody left, no battle`);
  const decks = new Map(humansOf(d).map((x) => [x.userId, deckOf(d, x)]));
  for (const [u, deck] of decks) fighting.set(u, deck);
  const ai = d.sides.find((x) => !x.s);
  log.game(`draft ${d.id}: battle ${d.sides.map((x) => `${x.userId}[${deckOf(d, x).heroes.map((h) => h.heroId).join('/')}]`).join(' vs ')}`);
  // A human who left during the draft is played by the AI rules of the battle (turn timeouts); one who stays alone vs AI.
  startBattle(humansOf(d).map((x) => x.s!), d.battleType, undefined, { draft: { decks, ...(ai ? { ai: { npc: ai.npc!, deck: deckOf(d, ai) } } : {}) } });
}

// ------------------------------------------------------------------------------------------------ queue
const queue: { s: Session; type: number; timer: ReturnType<typeof setTimeout> }[] = [];

function leave(userId: number) {
  const i = queue.findIndex((w) => w.s.userId === userId);
  if (i >= 0) {
    clearTimeout(queue[i].timer);
    queue.splice(i, 1);
  }
}

function join(s: Session, type: number) {
  leave(s.userId);
  const other = queue.find((w) => w.type === type && w.s.userId !== s.userId && !w.s.socket.destroyed);
  if (other) {
    leave(other.s.userId);
    log.game(`draft match (type ${type}): ${other.s.userId} vs ${s.userId}`);
    setTimeout(() => startDraft([other.s, s], type), 1000);
    return;
  }
  queue.push({ s, type, timer: setTimeout(() => {
    leave(s.userId);
    if (!s.socket.destroyed && !drafts.has(s.userId) && !activeBattle(s.userId)) startDraft([s], type);
  }, aiMatchMs()) });
}

/** A client that asks to match while its draft is running gets the draft screen again (reconnect). */
function rejoin(s: Session): boolean {
  const d = drafts.get(s.userId);
  const me = d?.sides.find((x) => x.userId === s.userId);
  if (!d || !me) return false;
  me.s = s;
  resend(d, me);
  return true;
}

/** A client that reconnected mid-draft: show it the pick / deck screen again. */
function resend(d: Draft, side: Side) {
  side.s!.send(1470, { stage: stageMsg(d, side), cards: d.pool, cardLv: cardLv(), userId: side.userId, heroTalents: [] });
  if (d.stage === 1) side.s!.send(1473, { userId: d.sides[d.turn].userId, endTime: d.endTime, totalCd: d.totalCd });
  else side.s!.send(1480, { stage: stageMsg(d, side), userIds: d.sides.filter((x) => x.ready).map((x) => x.userId), endTime: d.endTime, totalCd: d.totalCd });
}

// ------------------------------------------------------------------------------------------------ handlers
function spend(p: PlayerRecord, itemId: number, n: number) {
  const have = p.items.find((i) => i.itemid === itemId)?.itemnum ?? 0;
  if (have < n) return null;
  const total = addItem(p, itemId, -n);
  return { originAward: { bagitem: { itemid: itemId, itemnum: -n, flashCard: 0 } }, realAward: { bagitem: { itemid: itemId, itemnum: total, flashCard: 0 } } };
}

export function registerPeak() {
  registerMatchHook(PEAK, (s, itype, hdr) => {
    const p = loadPlayer(s.userId);
    const reply = (err = 0) => s.send(1443, { itype, matchTime: 0, battleType: PEAK, haveBattle: false }, { uid: hdr.uid as number, ...(err ? { errcode: err } : {}) });
    if (itype !== 1) {
      leave(s.userId);
      return reply();
    }
    if (!p || activeBattle(s.userId)) return reply(1);
    if (drafts.has(s.userId)) {
      reply();
      return void rejoin(s);
    }
    const r = peakOf(p);
    // The Buy2DialogLayer "Free" button sends 1443 directly: that takes today's free run.
    if (!r.run && freeAvailable(p)) {
      r.run = { kind: 'free', multiple: 1, results: [], startedAt: Date.now() };
      r.freeDay = dayKey();
      savePlayer(p);
    }
    if (currState(p) !== 2) return reply(1);
    reply();
    join(s, PEAK);
  });

  // The Draft mode card (lobby type 2): request1443 {1, battleType 7}. Open once the mode is unlocked for the player.
  registerMatchHook(RANKED, (s, itype, hdr) => {
    const p = loadPlayer(s.userId);
    const reply = (err = 0) => s.send(1443, { itype, matchTime: 0, battleType: RANKED, haveBattle: false }, { uid: hdr.uid as number, ...(err ? { errcode: err } : {}) });
    if (itype !== 1) {
      leave(s.userId);
      return reply();
    }
    if (!p || activeBattle(s.userId) || functionSwitches(p).peakModSwitch !== 2) return reply(1);
    reply();
    if (!rejoin(s)) join(s, RANKED);
  });

  registerResultHook(PEAK, (p, won) => {
    const r = peakOf(p);
    if (r.run && !runOver(r.run)) r.run.results.push(won ? 1 : 2);
    if (won) {
      r.accWins++;
      r.monthWins++;
      const deck = fighting.get(p.userId);
      if (deck) r.lastWin = { roles: deck.heroes.map((h) => h.heroId), equips: deck.heroes.map((h) => h.equipId), items: deck.items };
    }
    fighting.delete(p.userId);
    log.game(`draft run of ${p.userId}: ${r.run?.results.join(',') ?? '-'} (${wins(r.run)} wins)`);
    return { newPeak: newPeakMsg(p) };
  });

  // request1451 {type 0 gold / 1 crystals / 2 ticket, multiple}: buy a run. Gold only where duelModeMultiplyGoldAllow allows the
  // multiple (only x1); crystals duelModeDiamondTicketPrice per multiple; a ticket is one Draft Ticket for an x1 run.
  on(1451, (s, req, hdr) => {
    const r = req as { type?: number; multiple?: number };
    const p = loadPlayer(s.userId);
    const type = Number(r.type) || 0;
    const multiple = Math.min(5, Math.max(1, Number(r.multiple) || 1));
    const fail = () => s.send(1451, { newPeak: p ? newPeakMsg(p) : {}, awards: [] }, { uid: hdr.uid, errcode: 1 });
    if (!p || peakOf(p).run) return fail();
    let paid = null;
    let kind: EntryKind;
    if (type === 0) {
      if (!globalInts('duelModeMultiplyGoldAllow')[multiple - 1]) return fail();
      paid = spend(p, ITEM_GOLD, (Number(globalStr('duelModeGoldTicketPrice')) || 50) * multiple);
      kind = 'gold';
    } else if (type === 1) {
      paid = spend(p, ITEM_CRYSTAL, (Number(globalStr('duelModeDiamondTicketPrice')) || 4) * multiple);
      kind = 'crystal';
    } else {
      paid = spend(p, ITEM_TICKET, 1);
      kind = 'ticket';
    }
    if (!paid) return fail();
    purchase(p.userId, `draft entry ${kind} x${multiple}`, { [paid.originAward.bagitem.itemid]: -paid.originAward.bagitem.itemnum });
    peakOf(p).run = { kind, multiple: kind === 'ticket' ? 1 : multiple, results: [], startedAt: Date.now() };
    savePlayer(p);
    log.game(`#${s.id} draft run bought by ${p.userId}: ${kind} x${multiple}`);
    s.send(1451, { newPeak: newPeakMsg(p), awards: [paid] }, { uid: hdr.uid });
  });

  // request1452 {itemId}: collect the finished run's reward (itemId = a Cfg_SelectAward choice; no Draft row has one).
  on(1452, (s, _req, hdr) => {
    const p = loadPlayer(s.userId);
    const run = p ? peakOf(p).run : undefined;
    if (!p || !run || !runOver(run)) return s.send(1452, { newPeak: p ? newPeakMsg(p) : {}, awards: [], extAwards: [], itemId: 0 }, { uid: hdr.uid, errcode: 1 });
    const awards = grant(p, runReward(run.kind, run.multiple, wins(run)));
    log.game(`#${s.id} draft run of ${p.userId} collected: ${wins(run)} wins, ${run.kind} x${run.multiple}`);
    peakOf(p).run = undefined;
    savePlayer(p);
    s.send(1452, { newPeak: newPeakMsg(p), awards, extAwards: [], itemId: 0 }, { uid: hdr.uid });
  });

  // request1453: today's pool (lobby card-pool dialog, weekdays only: the client toasts instead on Random Pool days).
  on(1453, (s, _req, hdr) => s.send(1453, { cards: todayPool(), cardLv: cardLv(), refreshTime: nextRefresh(), heroTalents: [] }, { uid: hdr.uid }));

  // request1471 {carId, state 1 look / 2 pick}
  on(1471, (s, req, hdr) => {
    const r = req as { carId?: number; state?: number };
    const d = drafts.get(s.userId);
    const me = d?.sides.find((x) => x.userId === s.userId);
    const card = Number(r.carId) || 0;
    if (!d || !me || d.stage !== 1) return s.send(1471, {}, { uid: hdr.uid, errcode: 1 });
    if (Number(r.state) !== 2) {
      const o = otherSide(d, me);
      if (o.s && !o.s.socket.destroyed && d.pool.includes(card)) o.s.send(1472, { sCardId: card, sUserId: me.userId });
      return;
    }
    if (d.sides[d.turn] !== me || !legal(d, me, card)) {
      log.game(`#${s.id} draft ${d.id}: pick ${card} refused`);
      return s.send(1471, {}, { uid: hdr.uid, errcode: 1 });
    }
    pick(d, me, card, hdr.uid);
  });

  // request1475 {carId, skin}: show a hero in one of the player's own skins.
  on(1475, (s, req, hdr) => {
    const r = req as { carId?: number; skin?: number };
    const d = drafts.get(s.userId);
    const me = d?.sides.find((x) => x.userId === s.userId);
    const p = loadPlayer(s.userId);
    const hero = Number(r.carId) || 0;
    // 0 = the hero's base skin (the 2.1 client sent 0 after the last skin; refusing it left the picture unchanged)
    const skin = Number(r.skin) || hero * 10;
    const owned = (skin === hero * 10 && !!table('Cfg_Hero_Json')[hero]) || p?.roles.find((x) => x.rolecfgid === hero)?.skins.includes(skin);
    if (!d || !me || !owned) return s.send(1475, { sUserId: s.userId, carId: hero, skin: skinOf(me ?? ({ skins: new Map() } as Side), hero) }, { uid: hdr.uid });
    me.skins.set(hero, skin);
    s.send(1475, { sUserId: me.userId, carId: hero, skin }, { uid: hdr.uid });
    const o = otherSide(d, me);
    if (o.s && !o.s.socket.destroyed) o.s.send(1475, { sUserId: me.userId, carId: hero, skin });
  });

  // request1481 {linedata, state 1 edit / 2 ready}: the deck order (hero i fights with gear i) and the items.
  on(1481, (s, req, hdr) => {
    const r = req as { linedata?: { members?: { roleuid?: string; equipId?: number }[]; itemsid?: number[] }; state?: number };
    const d = drafts.get(s.userId);
    const me = d?.sides.find((x) => x.userId === s.userId);
    if (!d || !me || d.stage !== 2) return Number(r.state) === 2 ? s.send(1481, { userId: s.userId }, { uid: hdr.uid, errcode: 1 }) : undefined;
    const members = r.linedata?.members ?? [];
    const heroes = members.map((m) => Number(String(m.roleuid ?? '').replace('peak_', '')) || 0);
    const equips = members.map((m) => Number(m.equipId) || 0);
    const items = (r.linedata?.itemsid ?? []).map(Number);
    const same = (a: number[], b: number[]) => a.length === b.length && [...a].sort().join() === [...b].sort().join();
    if (same(heroes, of(me, 'hero')) && same(equips.filter(Boolean), of(me, 'equip')) && same(items.filter(Boolean), of(me, 'item'))) {
      me.lineup = { heroes, equips, items };
    } else log.game(`#${s.id} draft ${d.id}: lineup does not match the picks, ignored`);
    if (Number(r.state) === 2) setReady(d, me, hdr.uid);
  });

  // request1482 {userId, carId, telentId}: talent for a drafted hero (Random Pool: any of the hero's talents, locked ones too;
  // Today's Pool fights without talents, "Cosmic Origin").
  on(1482, (s, req, hdr) => {
    const r = req as { carId?: number; telentId?: number };
    const d = drafts.get(s.userId);
    const me = d?.sides.find((x) => x.userId === s.userId);
    const hero = Number(r.carId) || 0;
    const talent = Number(r.telentId) || 0;
    const row = table('Cfg_HeroTalent_Json')[talent];
    const ok = d && me && d.random && of(me, 'hero').includes(hero) && (!talent || Number(row?.heroId) === hero);
    if (!ok) return s.send(1482, { userId: s.userId, carId: hero, telentId: me?.talents.get(hero) ?? 0 }, { uid: hdr.uid, errcode: 1 });
    if (talent) me!.talents.set(hero, talent);
    else me!.talents.delete(hero);
    s.send(1482, { userId: s.userId, carId: hero, telentId: talent }, { uid: hdr.uid });
  });
}
