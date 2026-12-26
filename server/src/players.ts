// Player storage + construction of the Protocol.Player message (ShareData.proto).
// Dev storage: one JSON file per user in server/data/players/ (gitignored). Replaced by a real DB later in M1.
import { shownName } from './names.ts';
import fs from 'node:fs';
import { createHash } from 'node:crypto';
import { glowsparExpires } from './glowspar.ts';
import path from 'node:path';
import { config } from './config.ts';
import { log } from './log.ts';
import { noteGain } from './pstats.ts';
import { table, globalInts } from './cfg.ts';
import { newArenaMsg, rankingMsg, STANDARD, RANKED } from './arena.ts';
import { shopMsg } from './shop.ts';
import { newPeakMsg } from './peak_state.ts';
import { activeMsg } from './active.ts';
import { taskProgress } from './tasks.ts';
import { mailsMsg } from './mail.ts';
import { signDataMsg } from './signin.ts';
import { achievementMsg, syncLevel } from './career.ts';
import { cardsMsg } from './cards.ts';
import { swapsMsg, coolsMsg, duelsMsg } from './circle.ts';
import { renameCool } from './profile.ts';
import { checkComeback, comebackTime } from './comeback.ts';
import { missingPortraits } from './portraits.ts';
import { dropRemoved, namesRemoved } from './removed.ts';

const dir = path.join(config.dataDir, 'players');
fs.mkdirSync(dir, { recursive: true });

export interface PlayerRecord {
  userId: number;
  uuid: string;
  deviceUuid: string;
  nickname: string;
  createdAt: number;
  playerLv: number;
  playerExp: number;
  avatar: string;
  signature: string;
  loginDays: number;
  lastLoginDate: string;
  tutorials: { tutorialID: number; num: number }[];
  /** Owned heroes (Protocol.Role), equipment (Protocol.Equip), bag items, saved lineups. Filled by grantStarter(). */
  roles: RoleRecord[];
  equips: { equipId: number; equipLv: number; flashCard?: number }[];
  items: { itemid: number; itemnum: number }[];
  lineups: LineupRecord[];
  /** Flash cards on battle-item cards, by battle item id (request1612 itype 3). */
  flashCards?: Record<string, number>;
}

/** The profile's "Favorite hero" (1614 sets it). Never chosen: the highest-level hero (the first owned on a tie), so the profile
 * shows a real card instead of the empty template ("Name" / "Description"). */
export function favouriteCardOf(p: PlayerRecord): number {
  const set = (p as PlayerRecord & { favouriteCardId?: number }).favouriteCardId ?? 0;
  if (set) return set;
  let best: RoleRecord | undefined;
  for (const r of p.roles ?? []) if (!best || r.rolelv > best.rolelv) best = r;
  return best?.rolecfgid ?? 0;
}

export interface RoleRecord {
  roleuid: string;
  rolecfgid: number;
  rolelv: number;
  skin: number;
  skins: number[];
  /** Unlocked talents (Cfg_HeroTalent ids); `inUse` = the one the hero fights with (Talent.state 2). */
  talents?: number[];
  talentInUse?: number;
  /** Flash card (animated card frame, Cfg_Item type 16) on this hero; 0 = the base frame (request1612). */
  flashCard?: number;
}

export interface LineupRecord {
  itype: number;
  lineupId: number;
  used: number;
  name: string;
  members: { roleuid: string; equipId: number; talentId: number }[];
  itemsid: number[];
}

/**
 * New-account contents from Cfg_GlobalConfig. The original start (initHeroes = 110001 only) relied on the tutorial handing out the
 * rest; while the tutorial is skipped (config.skipTutorial) we grant what it ends with: HeroesDefaultValue / EquipsDefaultValue
 * / initItem* + ItemIdsDefaultValue, and one lineup from initTeam with the default equips.
 */
/**
 * The deck chooser (TeamLineupChooseDialog, buttons 1-7) switches by looking up lineup (itype 1, lineupId = button index) in
 * what login sent (TeamLineupModel.Get); a missing slot makes SaveCurTeamLineup return silently, so the buttons did nothing.
 * Every slot exists from the start, as a copy of the first deck (unused); the player edits and saves them with request1201.
 */
export const DECK_SLOTS = 7;

/**
 * Free cosmetics (Cfg_GlobalConfig defaultEmoji: basic emotes, the default card back 121000 and monument 121100, default
 * portraits) are owned by everyone, so the cosmetics lists show them. myCollects must never be empty: CollectingModel.Parse
 * returns early on an empty list and never pads the 16 emote slots, so no emote could be equipped (UIEmojiPanel needs an
 * empty slot). Default = default card back + monument.
 */
function grantDefaultCosmetics(p: PlayerRecord) {
  for (const itemid of globalInts('defaultEmoji')) if (!p.items.some((i) => i.itemid === itemid)) p.items.push({ itemid, itemnum: 1 });
  const r = p as PlayerRecord & { myCollects?: number[] };
  if (!r.myCollects?.length) r.myCollects = [121000, 121100];
  // Avatar "<portrait item>_<avatar frame item>" (collects.ts 1607); an empty one shows a blank circle.
  if (!p.avatar) p.avatar = `${globalInts('defaultPlayerIcon')[0] || 126085}_0`;
  // the portraits of owned heroes and skins (portraits.ts); new ones also come with the hero / skin (awards.ts)
  for (const itemid of missingPortraits(p)) p.items.push({ itemid, itemnum: 1 });
}
function ensureDeckSlots(p: PlayerRecord) {
  const decks = p.lineups.filter((l) => l.itype === 1);
  const base = decks.find((l) => l.used === 1) ?? decks[0];
  if (!base) return;
  for (let id = 0; id < DECK_SLOTS; id++) {
    if (decks.some((l) => l.lineupId === id)) continue;
    p.lineups.push({ ...structuredClone(base), lineupId: id, used: 0, name: '' });
  }
}

export function grantStarter(p: PlayerRecord, full = config.skipTutorial) {
  const heroes = full ? globalInts('HeroesDefaultValue') : globalInts('initHeroes');
  const equips = (full ? globalInts('EquipsDefaultValue') : globalInts('initEquips')).filter(Boolean);
  const heroCfg = table('Cfg_Hero_Json');
  for (const id of heroes) {
    if (!id || !heroCfg[id] || p.roles.some((r) => r.rolecfgid === id)) continue;
    const skin = id * 10; // Cfg_HeroSkin: <heroId>0 is the base skin of every hero
    p.roles.push({ roleuid: `${p.userId}_${id}`, rolecfgid: id, rolelv: Number(heroCfg[id].initLevel) || 1, skin, skins: [skin] });
  }
  const equipCfg = table('Cfg_Equip_Json');
  for (const id of equips) {
    if (!equipCfg[id] || p.equips.some((e) => e.equipId === id)) continue;
    p.equips.push({ equipId: id, equipLv: Number(equipCfg[id].initLevel) || 1 });
  }
  const ids = globalInts('initItemIds');
  const nums = globalInts('initItemNums');
  const extra = full ? globalInts('ItemIdsDefaultValue') : [];
  [...ids.map((id, i) => [id, nums[i] ?? 1]), ...extra.map((id) => [id, 1])].forEach(([itemid, itemnum]) => {
    if (itemid && !p.items.some((x) => x.itemid === itemid)) p.items.push({ itemid, itemnum });
  });
  if (!p.lineups.length) {
    const team = globalInts(full ? 'initTeam' : 'newerLevelInitTeam');
    p.lineups.push({
      // TeamLineupModel.InitTeamLineup makes the lineup with used=1 and itype=1 current; the choose dialog indexes its toggles
      // by lineupId, 0-based (up to Cfg_GlobalConfig maxTeamLineupNum).
      itype: 1,
      lineupId: 0,
      used: 1,
      name: '',
      members: team.map((heroId, i) => ({
        roleuid: p.roles.find((r) => r.rolecfgid === heroId)?.roleuid ?? '',
        equipId: full ? equips[i] ?? 0 : 0,
        talentId: 0,
      })),
      // a skipped tutorial grants what finishing it would (finishTutorialGrant): the default battle items
      itemsid: full ? globalInts('ItemIdsDefaultValue').slice(0, 2) : globalInts('initBattleItem'),
    });
  }
}

/**
 * The tutorial is over (finished or skipped, tutorial.ts): everything a skipped start gets (HeroesDefaultValue, the default
 * equips and battle items) and the starting deck initTeam with those equips, in every deck slot still holding the tutorial's
 * one-hero lineup (newerLevelInitTeam).
 */
export function finishTutorialGrant(p: PlayerRecord) {
  grantStarter(p, true);
  const team = globalInts('initTeam');
  const equips = globalInts('EquipsDefaultValue');
  const tutorialTeam = globalInts('newerLevelInitTeam').filter(Boolean);
  for (const l of p.lineups.filter((x) => x.itype === 1)) {
    const heroes = l.members.map((m) => p.roles.find((r) => r.roleuid === m.roleuid)?.rolecfgid ?? 0).filter(Boolean);
    if (heroes.length > tutorialTeam.length) continue; // already a real deck
    l.members = team.map((heroId, i) => ({ roleuid: p.roles.find((r) => r.rolecfgid === heroId)?.roleuid ?? '', equipId: equips[i] ?? 0, talentId: 0 }));
    l.itemsid = globalInts('ItemIdsDefaultValue').slice(0, 2);
  }
}

const file = (id: number) => path.join(dir, `${id}.json`);

/** The stored player, or null if there is none. A file that exists but does not parse falls back to the previous save
 *  (<id>.json.bak); if that fails too it throws, so a damaged save is never replaced by a fresh account. */
// Every loadPlayer is a copy of its own, so saving one that was loaded before another copy was saved undoes what that one changed (the
// guild "post" task was lost that way). Such saves are logged with where they came from; the save itself goes on.
const saves = new Map<number, number>(); // userId -> saves so far
const loadedAt = new WeakMap<object, number>(); // record -> the save count it was read or last saved at
const loaded = (p: PlayerRecord) => { loadedAt.set(p, saves.get(p.userId) ?? 0); return p; };
function checkStale(p: PlayerRecord) {
  const now = saves.get(p.userId) ?? 0;
  const at = loadedAt.get(p);
  if (at !== undefined && at < now) {
    const from = (new Error().stack ?? '').split(/\n/).slice(3, 7).map((l) => l.trim().replace(/^at /, '').replace(/\(?file:.*\/src\//, '(')).join(' < ');
    log.warn(`user ${p.userId}: an older copy of the save was written over a newer one: ${from}`);
  }
  saves.set(p.userId, now + 1);
  loadedAt.set(p, now + 1);
}

// The text of recently written saves, so loading one does not read the file again (reading the save on every request was
// ~30% of the server's time under load, tools/load_test.ts). An entry is used only while the file still has the size and
// modification time it had when written, so a save changed on disk by hand is read from the file. Every load still parses
// its own copy (checkStale above relies on that). Least recently used entries go first.
const TEXT_CACHE_MAX = Number(process.env.MT_SAVE_CACHE ?? 1000);
const texts = new Map<number, { text: string; size: number; mtimeMs: number }>();
function cachedText(userId: number, f: string): string | undefined {
  const c = texts.get(userId);
  if (!c) return undefined;
  const st = fs.statSync(f, { throwIfNoEntry: false });
  texts.delete(userId);
  if (!st || st.size !== c.size || st.mtimeMs !== c.mtimeMs) return undefined;
  texts.set(userId, c); // most recently used
  return c.text;
}
function rememberText(userId: number, f: string, text: string) {
  texts.delete(userId);
  if (TEXT_CACHE_MAX <= 0) return;
  const st = fs.statSync(f);
  texts.set(userId, { text, size: st.size, mtimeMs: st.mtimeMs });
  if (texts.size > TEXT_CACHE_MAX) texts.delete(texts.keys().next().value!);
}

const parsed = (text: string): PlayerRecord => (namesRemoved(text) ? dropRemoved(JSON.parse(text)) : JSON.parse(text));

export function loadPlayer(userId: number): PlayerRecord | null {
  if (!Number.isInteger(userId) || userId <= 0) return null;
  const f = file(userId);
  let text: string;
  try {
    text = cachedText(userId, f) ?? fs.readFileSync(f, 'utf8');
  } catch {
    return null; // no save yet
  }
  try {
    return loaded(parsed(text));
  } catch {
    texts.delete(userId);
    try {
      return parsed(fs.readFileSync(`${f}.bak`, 'utf8'));
    } catch {
      throw new Error(`player ${userId}: save file damaged and no usable backup`);
    }
  }
}

/** Every stored player (leaderboards). */
export function allPlayers(): PlayerRecord[] {
  return fs.readdirSync(dir).filter((f) => f.endsWith('.json')).map((f) => {
    try {
      return loadPlayer(Number(f.slice(0, -5)));
    } catch {
      return null; // a damaged save is reported when that player logs in
    }
  }).filter((p): p is PlayerRecord => !!p);
}

// ---------------------------------------------------------------------------------------------- board views
/**
 * Leaderboards (ranking.ts), the profile lookup by uuid and the website's top 10 read every player. Reading every save from disk
 * for that took 0.8 s per leaderboard at 1,000 players (tools/bench_scale.ts) and blocked everyone meanwhile, so the server keeps
 * a small copy of each player in memory with only what those read: built from disk once, refreshed by every savePlayer.
 * Views are copies: changing one never changes a save. Treat them as read-only (rankOf's season rollover on them is harmless).
 */
const VIEW_KEYS = ['userId', 'uuid', 'nickname', 'signature', 'avatar', 'playerLv', 'arena', 'cards', 'cardStars', 'cardStarFix', 'badge', 'tester'];
type View = { v: PlayerRecord; hash: string }; // hash of the view's JSON: tells a changed view from an unchanged one
let views: Map<number, View> | null = null;
let viewVersion = 0;
function viewJson(p: PlayerRecord): string {
  const o: Record<string, unknown> = {};
  for (const k of VIEW_KEYS) if ((p as unknown as Record<string, unknown>)[k] !== undefined) o[k] = (p as unknown as Record<string, unknown>)[k];
  return JSON.stringify(o);
}
const hashOf = (s: string) => createHash('sha1').update(s).digest('base64');
function viewMap(): Map<number, View> {
  if (views) return views;
  const m = new Map<number, View>();
  for (const f of fs.readdirSync(dir)) {
    if (!/^\d+\.json$/.test(f)) continue;
    try {
      const p = loadPlayer(Number(f.slice(0, -5)));
      if (!p) continue;
      const json = viewJson(p);
      m.set(p.userId, { v: JSON.parse(json), hash: hashOf(json) });
    } catch { /* a damaged save is reported when that player logs in */ }
  }
  views = m;
  viewVersion++;
  return m;
}
function noteView(p: PlayerRecord) {
  if (!views) return; // built from disk on first use
  const json = viewJson(p);
  const hash = hashOf(json);
  if (views.get(p.userId)?.hash === hash) return; // nothing a board shows changed (most saves)
  views.set(p.userId, { v: JSON.parse(json), hash });
  viewVersion++;
}
/** Every stored player, with only the fields boards read (see VIEW_KEYS). Read-only. */
export const playerViews = (): PlayerRecord[] => [...viewMap().values()].map((x) => x.v);
/** Number of stored players. */
export const playerCount = () => viewMap().size;
/** Changes whenever a view changes: leaderboard caches compare it. */
export const boardVersion = () => (viewMap(), viewVersion);

/** Atomic save: write a temp file, keep the previous save as .bak, then rename (a crash never leaves a half-written file). */
/** Run after every save (career.ts pushes changed Chronicles progress to the player's client). */
export const saveHooks: ((p: PlayerRecord) => void)[] = [];

const BAK_EVERY_MS = 60_000;
const bakAt = new Map<number, number>(); // userId -> when its .bak was last refreshed

export function savePlayer(p: PlayerRecord) {
  checkStale(p);
  const f = file(p.userId);
  const tmp = `${f}.tmp`;
  const text = JSON.stringify(p); // compact: a third smaller and faster than indented
  fs.writeFileSync(tmp, text);
  // The previous save as .bak, refreshed at most once a minute per player (copying it on every save was ~13% of the time under
  // load): a damaged save falls back to one at most about a minute older. A player's first save of the run always copies.
  const now = Date.now();
  if (now - (bakAt.get(p.userId) ?? 0) >= BAK_EVERY_MS && fs.existsSync(f)) {
    fs.copyFileSync(f, `${f}.bak`);
    bakAt.set(p.userId, now);
  }
  fs.renameSync(tmp, f);
  rememberText(p.userId, f, text);
  noteView(p);
  for (const h of saveHooks) {
    try { h(p); } catch (e) { log.warn(`save hook: ${(e as Error).message}`); }
  }
}

/** Admin delete: the save (and its .bak) moves to <dataDir>/deleted/<id>-<time>.json, out of every list, recoverable by hand. */
export function archivePlayer(userId: number): string | null {
  const f = file(userId);
  if (!fs.existsSync(f)) return null;
  const out = path.join(config.dataDir, 'deleted');
  fs.mkdirSync(out, { recursive: true });
  const to = path.join(out, `${userId}-${Date.now()}.json`);
  fs.renameSync(f, to);
  if (fs.existsSync(`${f}.bak`)) fs.renameSync(`${f}.bak`, `${to}.bak`);
  texts.delete(userId);
  bakAt.delete(userId);
  if (views?.delete(userId)) viewVersion++;
  return to;
}

export function getOrCreatePlayer(userId: number, init: { uuid: string; deviceUuid: string; nickname: string }): PlayerRecord {
  const today = new Date().toISOString().slice(0, 10);
  let p = loadPlayer(userId);
  if (!p) {
    p = {
      userId,
      uuid: init.uuid,
      deviceUuid: init.deviceUuid,
      nickname: init.nickname || `Player${userId}`,
      createdAt: Date.now(),
      playerLv: 1,
      playerExp: 0,
      avatar: '',
      signature: '',
      loginDays: 0,
      lastLoginDate: '',
      tutorials: config.skipTutorial ? [1, 2, 3, 4, 5].map((tutorialID) => ({ tutorialID, num: 1 })) : [],
      roles: [],
      equips: [],
      items: [],
      lineups: [],
    };
  }
  // Dev accounts from before the lineup fix (itype 0 / id 1).
  for (const l of p.lineups ?? []) if (l.itype === 0 && l.lineupId === 1) Object.assign(l, { itype: 1, lineupId: 0 });
  // Accounts created before starter contents existed (M1 dev data) get them on next login.
  p.roles ??= [];
  p.equips ??= [];
  p.items ??= [];
  p.lineups ??= [];
  grantStarter(p);
  ensureDeckSlots(p);
  grantDefaultCosmetics(p);
  if (config.skipTutorial && !p.tutorials.some((t) => t.tutorialID === 5)) {
    p.tutorials = [1, 2, 3, 4, 5].map((tutorialID) => ({ tutorialID, num: 1 }));
  }
  if (p.lastLoginDate !== today) {
    checkComeback(p, p.lastLoginDate, today);
    p.loginDays += 1;
    p.lastLoginDate = today;
  }
  savePlayer(p);
  return p;
}

/** Protocol.Player for response1002. Fields are filled in as the client turns out to need them. */
export function toPlayerMessage(p: PlayerRecord, serverId: number, languageStr: string, channel: string) {
  return {
    actinfo: { uuid: p.uuid, deviceUuid: p.deviceUuid, userId: p.userId, nickname: shownName(p.userId, p.nickname, p), password: '',
      subExpires: String(glowsparExpires(p)), comebackAwardTime: comebackTime(p) },
    baseinfo: {
      userState: 0,
      stateTime: '',
      channel,
      gameId: 20035,
      vipLevel: 0,
      vipExp: 0,
      language: 0,
      languageStr,
      serverId,
      battleCount: 0,
      countAwardFlag: 0,
      playerLv: syncLevel(p), // = Chronicles chapter (career.ts)
      playerExp: p.playerExp,
      signature: p.signature,
      avatar: p.avatar,
      offlineTime: 0,
      friendReceiveGold: 0,
      questionnaire: 0,
      loginDays: p.loginDays,
      loginDate: p.lastLoginDate,
      cheeseUpdateTime: '0',
      myCollects: (p as PlayerRecord & { myCollects?: number[] }).myCollects ?? [], // cosmetics in use (collects.ts)
      favouriteCardId: favouriteCardOf(p),
      signData: signDataMsg(p), // daily sign-in (signin.ts)
    },
    tutorials: p.tutorials,
    roles: rolesOf(p),
    equips: equipsOf(p),
    bagitems: p.items.map((i) => ({ itemid: i.itemid, itemnum: i.itemnum, flashCard: p.flashCards?.[i.itemid] ?? 0 })),
    lineups: p.lineups,
    newArena: newArenaMsg(p),
    standard: rankingMsg(p, STANDARD),
    ranking: rankingMsg(p, RANKED),
    newPeak: newPeakMsg(p), // Draft mode run (peak_state.ts)
    newShop: shopMsg(p), // Summon pools
    active: activeMsg(p), // battle pass (gold pass for everyone)
    mails: mailsMsg(p),
    achievementTask: achievementMsg(p), // career chapters (career.ts)
    cards: cardsMsg(p), // card stars (cards.ts)
    swaps: swapsMsg(p.userId), // card trades (circle.ts)
    cools: [...coolsMsg(p.userId), renameCool(p)],
    duels: duelsMsg(p.userId),
  };
}

/** Protocol.Skill list for a hero: Cfg_Hero.skills (';' list), all at level 1. */
function heroSkills(heroId: number) {
  const ids = String(table('Cfg_Hero_Json')[heroId]?.skills ?? '').split(';').map(Number).filter(Boolean);
  return ids.map((skillid) => ({ skillid, skilllv: 1, skillrevol: 0, mpreduce: 0 }));
}

/** Protocol.Role list of a player. */
export function rolesOf(p: PlayerRecord) {
  return p.roles.map((r) => ({
    roleuid: r.roleuid,
    rolecfgid: r.rolecfgid,
    rolelv: r.rolelv,
    // 0 = the base skin (<heroId>0): the client's SkinModel.GetCfgSkinID maps 0 back, and the hero details' Skins slot only shows
    // the hero's own icon for 0 (the base skin has no item, so its real id left the slot white)
    skin: r.skin === r.rolecfgid * 10 ? 0 : r.skin,
    skins: r.skins,
    skills: heroSkills(r.rolecfgid),
    talents: talentsOf(r),
    flashCard: r.flashCard ?? 0,
  }));
}

/** Protocol.Talent list of a hero: every visible Cfg_HeroTalent row, state TalentModel.TalentState (0 locked, 1 unlocked, 2 in use). */
export function talentsOf(r: RoleRecord) {
  return Object.values(table('Cfg_HeroTalent_Json'))
    .filter((t) => Number(t.heroId) === r.rolecfgid && Number(t.visible) !== 0)
    .sort((a, b) => Number(a.sort) - Number(b.sort))
    .map((t) => {
      const id = Number(t.id);
      const state = r.talentInUse === id ? 2 : r.talents?.includes(id) ? 1 : 0;
      return { talentId: id, state, forget: 0 };
    });
}

/** Protocol.Equip list of a player. A gear frame kept in flashCards under the gear's bag item (Merry's Clay 120471, before
 *  2026-12-14 collects.ts useFlashCard put those there) counts for the gear until the frame is changed again. */
export function equipsOf(p: PlayerRecord) {
  const old = new Map<number, number>();
  for (const [k, v] of Object.entries(p.flashCards ?? {})) {
    const row = table('Cfg_Item_Json')[k];
    if (Number(row?.itemType) === 5 && v) old.set(Number(row.para1), v);
  }
  return p.equips.map((e) => ({ equipId: e.equipId, equipLv: e.equipLv, flashCard: e.flashCard ?? old.get(e.equipId) ?? 0 }));
}

/** Add (or remove, n < 0) bag items; returns the new count. */
export function addItem(p: PlayerRecord, itemid: number, n: number): number {
  if (n < 0 && itemid === ITEM_GOLD) taskProgress(p, 30, -n); // pass task "spend N gold"
  if (n < 0 && itemid === 120607) taskProgress(p, 31, -n); // "spend N Fantasy Plume"
  let it = p.items.find((x) => x.itemid === itemid);
  if (!it) {
    it = { itemid, itemnum: 0 };
    p.items.push(it);
  }
  it.itemnum = Math.max(0, it.itemnum + n);
  if (n > 0) taskProgress(p, 38, n, { item: itemid }); // event: collect N candies
  noteGain(p, itemid, n); // Profile > Career: gold / crystals / Fantasy Plumes earned
  return it.itemnum;
}

export const ITEM_GOLD = 120600;
