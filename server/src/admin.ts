// Admin tools: maintenance mode, bans, kicks, mail/grants, gift codes, player lookup, audit log, event log, statistics.
//   State: <dataDir>/admin/state.json. Audit trail: <dataDir>/admin/audit.jsonl (every admin action, who and what).
//   Events: <dataDir>/events/YYYY-MM-DD.jsonl (logins, battles, summons, purchases, crystals) -> statistics.
//   HTTP API on config.adminPort (bound to MT_ADMIN_BIND, default 127.0.0.1): GET / serves the admin page, /api/* needs
//   "Authorization: Bearer <Penumbra access token>" of an admin (role admin or MT_ADMIN_PENUMBRA_IDS), or the static
//   MT_ADMIN_TOKEN (local tools). Public access goes through the Cloudflare tunnel path /usercenter/admin/ (deploy/README.md).
//   Staff roles (game-only, independent of Penumbra roles; state.staff, managed on the Staff page by admins):
//     owner     Penumbra role "admin" or MT_ADMIN_PENUMBRA_IDS: always admin, cannot be removed from the page
//     admin     everything
//     moderator players (lookup, kick, bans up to MOD_MAX_BAN_HOURS, unban), online list, event log, card comments, Circle posts
//               and their comments (circle.ts). Not against staff, not over an admin's ban, and without players' IP addresses.
import crypto from 'node:crypto';
import fs from 'node:fs';
import http from 'node:http';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { config } from './config.ts';
import { log } from './log.ts';
import { sessions, sessionOf } from './game.ts';
import { loadPlayer, savePlayer, allPlayers, archivePlayer, playerCount, type PlayerRecord } from './players.ts';
import { sendMail } from './mail.ts';
import * as guildAdmin from './guild.ts';
import { endSessions, accountStats, penumbraOf, detachedSaves, clearDetached, accountOfPenumbra, linkPenumbra, devicesOfUser,
  moveDevice, markDetached, forgetUser } from './accounts.ts';
import { type ItemGrant } from './awards.ts';
import { table } from './cfg.ts';
import { penumbraUser } from './link.ts';
import { backupNow } from './backup.ts';
import { listComments, removeComment } from './comments.ts';
import { listTweets, removeTweet, removeReply } from './circle.ts';
import { socialSummary } from './social.ts';
import { activeBattle, isWatching, listBattles } from './battle.ts';
import { BADGES, badgeOf, forgetBadge, setStaffBadgeLookup, type Badge } from './names.ts';
import { n } from './util.ts';
import { planMaintenance, cancelPlan, endMaintenance, startMaintenance, currentPlan, preparedRelease, defaultTexts, editTexts, maintenanceNotice, type Texts } from './maintenance.ts';
import { referrals } from './referrals.ts';

const dir = path.join(config.dataDir, 'admin');
const stateFile = path.join(dir, 'state.json');
const auditFile = path.join(dir, 'audit.jsonl');
const eventDir = path.join(config.dataDir, 'events');

interface Ban { until: number; reason: string; by: string; at: number; role?: Role } // until 0 = permanent (ms otherwise)
interface GiftCode { title: string; text: string; items: ItemGrant[]; maxUses: number; expires: number; redeemed: number[]; by: string; at: number }
type Role = 'owner' | 'admin' | 'moderator';
interface Staff { role: 'admin' | 'moderator'; name: string; by: string; at: number }
interface AdminState {
  staff?: Record<string, Staff>; // Penumbra user id -> game role
  owners?: number[]; // Penumbra ids seen with the Penumbra role "admin" (only known when they sign in)
  maintenance: { on: boolean; message: string; whitelist: number[] };
  bans: Record<string, Ban>;
  giftCodes: Record<string, GiftCode>;
  notices?: unknown[]; // overrides content/notices.json when set
  downloads?: { on: boolean; message: string }; // APK downloads (download.ts); missing = on
}

let state: AdminState | null = null;
function st(): AdminState {
  if (state) return state;
  try {
    state = JSON.parse(fs.readFileSync(stateFile, 'utf8')) as AdminState;
  } catch {
    state = { maintenance: { on: false, message: '', whitelist: [] }, bans: {}, giftCodes: {} };
  }
  return state;
}
function save() {
  fs.mkdirSync(dir, { recursive: true });
  fs.writeFileSync(`${stateFile}.tmp`, JSON.stringify(st(), null, 1));
  fs.renameSync(`${stateFile}.tmp`, stateFile);
}
function audit(by: string, action: string, detail: Record<string, unknown>) {
  fs.mkdirSync(dir, { recursive: true });
  fs.appendFileSync(auditFile, JSON.stringify({ ...detail, at: new Date().toISOString(), by, action }) + '\n'); // the entry's own fields win
  log.info(`admin ${by}: ${action} ${JSON.stringify(detail)}`);
}

// ------------------------------------------------------------------------------------------------ used by the game
/** Analytics/event log (one JSON line per event, per day). */
export function event(type: string, userId: number, data: Record<string, unknown> = {}) {
  try {
    fs.mkdirSync(eventDir, { recursive: true });
    fs.appendFileSync(path.join(eventDir, `${new Date().toISOString().slice(0, 10)}.jsonl`),
      JSON.stringify({ t: Date.now(), type, u: userId, ...data }) + '\n');
  } catch (e) {
    log.warn(`event log: ${(e as Error).message}`);
  }
}

/**
 * A purchase or other spending in the event log (type "purchase"): what (a short label), cost {itemId: amount paid} and, where
 * the spending buys something, items [{itemId, num}] as granted (before duplicate conversion). Shop purchases were not logged
 * at all, so after the guild chest exploit (2026-12-14) nobody could tell what a player had bought.
 */
export function purchase(userId: number, what: string, cost: Record<string, number>, items: { itemId: number; num: number }[] = []) {
  const paid = Object.fromEntries(Object.entries(cost).filter(([, v]) => v > 0));
  if (!Object.keys(paid).length && !items.length) return;
  event('purchase', userId, { what, cost: paid, ...(items.length ? { items } : {}) });
}

export const maintenance = () => st().maintenance;
/** Close or open the server; closing disconnects everyone who is not on the list. */
export function setMaintenance(on: boolean) {
  const m = st().maintenance;
  m.on = on;
  save();
  if (on) for (const s of [...sessions]) if (s.userId && !m.whitelist.includes(s.userId)) kick(s.userId);
}
/** True when this user may not play right now (maintenance without whitelist). */
export const blockedByMaintenance = (userId: number) => st().maintenance.on && !st().maintenance.whitelist.includes(userId);

/** The active ban of a user, if any (expired temporary bans are removed). */
export function banOf(userId: number): Ban | null {
  const b = st().bans[String(userId)];
  if (!b) return null;
  if (b.until && b.until < Date.now()) {
    delete st().bans[String(userId)];
    save();
    return null;
  }
  return b;
}

export const noticesOverride = () => st().notices;

/** Whether the website offers the APK (download.ts serves it only while on). */
export const downloadsState = () => st().downloads ?? { on: true, message: '' };

/** content/notices.json (what the game shows while no admin list is set). */
function fileNotices(): unknown[] {
  try {
    const j = JSON.parse(fs.readFileSync(path.join(config.contentDir, 'notices.json'), 'utf8'));
    return Array.isArray(j) ? j : [];
  } catch {
    return [];
  }
}
const NOTICE_KEYS = { ty: 8, title: 120, content: 6000, startDate: 12, endDate: 12, image: 600 } as const;
/** One notice as the client reads it: these keys only, strings, dates as unix seconds. */
function cleanNotice(x: unknown) {
  const o = (x ?? {}) as Record<string, unknown>;
  const out: Record<string, string> = {};
  for (const [k, max] of Object.entries(NOTICE_KEYS)) out[k] = String(o[k] ?? '').slice(0, max);
  out.ty ||= '1';
  for (const k of ['startDate', 'endDate'] as const) out[k] = String(Math.max(0, Math.floor(Number(out[k]) || 0)));
  if (out.endDate === '0') out.endDate = '4102444800'; // no end
  return out;
}
/** A new entry on top of the news list (maintenance.ts). */
export function addNotice(x: object) {
  st().notices = [cleanNotice(x), ...(noticesOverride() ?? fileNotices())].slice(0, 20);
  save();
}
/** The texts of a planned maintenance as the admin page sends them; a field that is missing gets its default. */
function planTexts(x: unknown, d: Texts): Texts {
  const o = (x ?? {}) as Record<string, any>;
  const str = (v: unknown, or: string, max: number) => (typeof v === 'string' ? v.trim().slice(0, max) : or);
  const entry = (k: 'planned' | 'running' | 'done' | 'mail') => ({ title: str(o[k]?.title, d[k].title, NOTICE_KEYS.title), content: str(o[k]?.content, d[k].content, NOTICE_KEYS.content) });
  const mail = entry('mail');
  return { planned: entry('planned'), running: entry('running'), done: entry('done'), mail: mail.title ? mail : d.mail, banner: str(o.banner, d.banner, 300) };
}

/** The retired Unity 2018 APK gets the game's own forced-update dialog at login (loginWeb code 30) instead of playing. It is told
 *  apart by the content version it reports (3.0.x); the port reports its own (3.1.0-...), or nothing before its first download. */
export const isOldApp = (resVersion: string) => /^3\.0\./.test(resVersion.trim());

/** Gift code from the game's gift-code box (link.ts). */
export function redeemGiftCode(code: string, userId: number): 'unknown' | 'expired' | 'used' | GiftCode {
  const g = st().giftCodes[code];
  if (!g) return 'unknown';
  if (g.expires && g.expires < Date.now()) return 'expired';
  if (g.redeemed.includes(userId) || (g.maxUses && g.redeemed.length >= g.maxUses)) return 'used';
  g.redeemed.push(userId);
  save();
  event('giftcode', userId, { code });
  return g;
}

function kick(userId: number) {
  const s = sessionOf(userId);
  if (s) {
    s.userId = 0;
    s.socket.destroy();
  }
}

// ------------------------------------------------------------------------------------------------ statistics
function readEvents(days: number): Record<string, unknown>[] {
  const out: Record<string, unknown>[] = [];
  for (let i = days - 1; i >= 0; i--) {
    const f = path.join(eventDir, `${new Date(Date.now() - i * 86_400_000).toISOString().slice(0, 10)}.jsonl`);
    if (!fs.existsSync(f)) continue;
    for (const line of fs.readFileSync(f, 'utf8').split('\n')) {
      if (!line) continue;
      try {
        out.push(JSON.parse(line));
      } catch { /* partial line */ }
    }
  }
  return out;
}

export function stats(days: number) {
  const ev = readEvents(days);
  const day = (t: number) => new Date(t).toISOString().slice(0, 10);
  const perDay: Record<string, { active: Set<number>; logins: number; newAccounts: number; battles: number; summons: number; crystalsEarned: number; crystalsSpent: number }> = {};
  const d = (t: number) => (perDay[day(t)] ??= { active: new Set(), logins: 0, newAccounts: 0, battles: 0, summons: 0, crystalsEarned: 0, crystalsSpent: 0 });
  const heroes: Record<string, { played: number; won: number }> = {};
  const modes: Record<string, number> = {};
  for (const e of ev) {
    const x = d(Number(e.t));
    const u = Number(e.u);
    if (u) x.active.add(u);
    if (e.type === 'login') x.logins++;
    if (e.type === 'account') x.newAccounts++;
    if (e.type === 'summon') x.summons += Number(e.count) || 1;
    if (e.type === 'crystals') {
      const n = Number(e.delta) || 0;
      if (n > 0) x.crystalsEarned += n; else x.crystalsSpent -= n;
    }
    if (e.type === 'battle') {
      x.battles++;
      modes[String(e.mode)] = (modes[String(e.mode)] ?? 0) + 1;
      for (const h of (e.heroes as number[] | undefined) ?? []) {
        const r = (heroes[String(h)] ??= { played: 0, won: 0 });
        r.played++;
        if (e.won) r.won++;
      }
    }
  }
  const refs = referrals(days); // website visits
  for (const date of Object.keys(refs.perDay)) d(Date.parse(date));
  const name = (id: string) => {
    const L = table('Cfg_Language_Json');
    const key = Object.values(table('Cfg_Hero_Json')).find((h) => String(h.hero_id) === id)?.hero_name_language;
    return String(L[String(key)]?.en ?? id);
  };
  return {
    days: Object.entries(perDay).sort().map(([date, x]) => ({ date, active: x.active.size, logins: x.logins, newAccounts: x.newAccounts,
      battles: x.battles, summons: x.summons, crystalsEarned: x.crystalsEarned, crystalsSpent: x.crystalsSpent,
      visits: refs.perDay[date] ?? 0 })),
    referrals: refs,
    activeUsers: new Set(ev.map((e) => Number(e.u)).filter(Boolean)).size,
    modes,
    heroes: Object.entries(heroes).map(([id, r]) => ({ id: Number(id), name: name(id), played: r.played, winRate: r.played ? r.won / r.played : 0 }))
      .sort((a, b) => b.played - a.played),
  };
}

function playerSummary(p: PlayerRecord) {
  const item = (id: number) => (p.items ?? []).find((i) => i.itemid === id)?.itemnum ?? 0;
  return {
    userId: p.userId, nickname: p.nickname ?? '', level: p.playerLv, createdAt: p.createdAt, lastLogin: p.lastLoginDate, loginDays: p.loginDays,
    gold: item(120600), crystals: item(120601), heroes: p.roles?.length ?? 0, online: !!sessionOf(p.userId),
    penumbra: penumbraOf(p.userId) ?? null, ban: banOf(p.userId), mails: (p as PlayerRecord & { mails?: unknown[] }).mails?.length ?? 0,
    // name badge (names.ts): what is shown, and the admin's own setting ('' = automatic from staff role)
    badge: badgeOf(p.userId, p), badgeSet: (p as PlayerRecord & { badge?: string }).badge ?? '',
  };
}

// ------------------------------------------------------------------------------------------------ HTTP API
type Ctx = { by: string; role: Role; body: Record<string, unknown>; q: URLSearchParams };
type Who = { by: string; role: Role; id?: string } | { denied: string };
const authCache = new Map<string, { who: Who; until: number }>();
const MOD_MAX_BAN_HOURS = 24 * 30;
/** Routes moderators may use; every other route needs admin. */
const MOD_ROUTES = new Set(['GET /api/me', 'GET /api/overview', 'GET /api/online', 'GET /api/battles', 'GET /api/players', 'GET /api/player',
  'POST /api/ban', 'POST /api/unban', 'GET /api/bans', 'POST /api/kick', 'GET /api/events', 'GET /api/comments',
  'POST /api/comments/delete', 'GET /api/items', 'GET /api/circle', 'POST /api/circle/delete', 'POST /api/circle/reply-delete',
  'GET /api/guilds', 'POST /api/guilds/edit']);

/** Badge of a game account from the game staff role of its linked Penumbra account (names.ts). Penumbra's own "admin" role is
 *  only known at sign-in, so owners count through MT_ADMIN_PENUMBRA_IDS here (or get a badge set on their player page). */
function staffBadge(userId: number): Badge | null {
  const pid = penumbraOf(userId);
  if (pid === undefined) return null;
  if (config.adminPenumbraIds.includes(pid)) return 'developer';
  const r = st().staff?.[String(pid)]?.role;
  return r === 'admin' ? 'developer' : r === 'moderator' ? 'moderator' : null;
}

/** Game staff role of a Penumbra user (same rule as the admin sign-in below), or null. For the account page's staff button. */
export function staffRole(u: { id: number; role?: string }): Role | null {
  const known = st().owners ?? [];
  if ((u.role === 'admin') !== known.includes(u.id)) {
    st().owners = u.role === 'admin' ? [...known, u.id] : known.filter((x) => x !== u.id);
    save();
  }
  if (u.role === 'admin' || config.adminPenumbraIds.includes(u.id)) return 'owner';
  return st().staff?.[String(u.id)]?.role ?? null;
}

/** Why a moderator may not kick or ban this player (staff are off limits to them), or null. */
function offLimits(role: Role, userId: number): string | null {
  const pid = penumbraOf(userId);
  if (role !== 'moderator' || pid === undefined) return null;
  const staff = config.adminPenumbraIds.includes(pid) || st().owners?.includes(pid) || st().staff?.[String(pid)];
  return staff ? 'moderators cannot kick or ban staff' : null;
}
/** A ban set by an admin can only be changed or lifted by an admin. */
const adminBan = (role: Role, userId: number) => {
  const b = role === 'moderator' ? banOf(userId) : null;
  return b?.role && b.role !== 'moderator' ? 'an admin set this ban, only an admin can change it' : null;
};

async function authorize(req: http.IncomingMessage): Promise<Who | null> {
  const h = String(req.headers.authorization ?? '');
  const token = h.startsWith('Bearer ') ? h.slice(7).trim() : '';
  if (!token) return null;
  const staticToken = process.env.MT_ADMIN_TOKEN ?? '';
  if (staticToken.length >= 24 && token.length === staticToken.length
    && crypto.timingSafeEqual(Buffer.from(token), Buffer.from(staticToken))) return { by: 'local-token', role: 'owner' };
  const hit = authCache.get(token);
  if (hit && hit.until > Date.now()) return hit.who;
  const u = await penumbraUser(token);
  if (!u) return null;
  const by = `${u.username}#${u.id}`;
  const role = staffRole(u);
  const who: Who = role ? { by, role, id: String(u.id) }
    : { denied: `${u.username} (Penumbra id ${u.id}) is not on the staff list. An admin can add this id on the Staff page.` };
  authCache.set(token, { who, until: Date.now() + 60_000 }); // short: role changes apply within a minute
  return who;
}

const planMinutes = (body: { minutes?: unknown }) => Math.min(1440, Math.max(0, n(body.minutes)));
const items = (v: unknown): ItemGrant[] => (Array.isArray(v) ? v : []).map((x) => ({ itemId: n((x as ItemGrant).itemId), num: n((x as ItemGrant).num) }))
  .filter((x) => x.itemId > 0 && x.num > 0 && x.num <= 1_000_000 && table('Cfg_Item_Json')[x.itemId]);

/** Item lookup for staff (mail attachments, gift codes): every Cfg_Item with its English name, a type label, the hero it belongs
 *  to (Soul Prisms, hero cards, skins share names otherwise), the description, and whether it was ever released. */
const ITEM_TYPES: Record<number, string> = {
  3: 'Hero card', 5: 'Gear card', 6: 'Battle item', 7: 'Currency / resource', 8: 'Skin', 9: 'Cheese', 10: 'Emote', 12: 'Soul Prism',
  14: 'Card back', 15: 'Monument', 16: 'Card frame', 17: 'Portrait', 18: 'Portrait frame', 20: 'Madust', 21: 'Random box',
  22: 'Cosmic box', 23: 'Pack', 24: 'Choice box (player picks a card)',
};
let itemCache: Record<string, unknown>[] | null = null;
function itemCatalog() {
  if (itemCache) return itemCache;
  const lang = table('Cfg_Language_Json');
  const en = (k: unknown) => String(lang[String(k ?? '')]?.en ?? '').replace(/<[^>]+>/g, '').replace(/\s+/g, ' ').trim();
  // character and class name, e.g. "Musashi (Samurai)": staff and players know heroes by either
  const heroName = (id: number) => {
    const h = table('Cfg_Hero_Json')[id];
    const [who, cls] = [en(h?.hero_name1_language), en(h?.hero_name_language)];
    return who && cls && who !== cls ? `${who} (${cls})` : who || cls;
  };
  const skinHero = new Map(Object.values(table('Cfg_HeroSkin_Json')).map((r) => [n(r.itemId), n(r.heroId)]));
  const now = Date.now() / 1000;
  itemCache = Object.values(table('Cfg_Item_Json')).map((r) => {
    const type = n(r.itemType);
    const hero = type === 3 || type === 12 ? heroName(n(r.para1)) : type === 8 ? heroName(skinHero.get(n(r.itemId)) ?? 0) : '';
    return { id: n(r.itemId), name: en(r.itemName_language) || `#${r.itemId}`, type, typeName: ITEM_TYPES[type] ?? `Type ${type}`,
      hero, desc: en(r.itemDesc_language).slice(0, 160), released: n(r.beginDate) <= now };
  }).sort((a, b) => a.id - b.id);
  return itemCache;
}

const routes: Record<string, (c: Ctx) => unknown> = {
  'GET /api/overview': () => ({ online: [...sessions].filter((s) => s.userId).length, ...accountStats(), maintenance: st().maintenance,
    bans: Object.keys(st().bans).length, battles: listBattles().length, uptime: Math.round(process.uptime()),
    downloads: downloadsState(), saves: playerCount() }),
  // battles in progress with the players' nicknames (AI opponents are 0)
  'GET /api/battles': () => listBattles().map((b) => ({ ...b, names: b.players.map((u) => (u ? loadPlayer(u)?.nickname ?? '' : 'AI')) })),
  'GET /api/online': ({ role }) => [...sessions].filter((s) => s.userId).map((s) => ({ userId: s.userId, ...(role === 'moderator' ? {} : { ip: s.ip }), nickname: loadPlayer(s.userId)?.nickname ?? '' })),
  'GET /api/players': ({ q }) => {
    const term = (q.get('q') ?? '').trim().toLowerCase();
    const list = allPlayers().filter((p) => !term || String(p.userId) === term || String(p.nickname ?? '').toLowerCase().includes(term))
      .sort((a, b) => String(b.lastLoginDate ?? '').localeCompare(String(a.lastLoginDate ?? '')) || b.userId - a.userId);
    return { total: list.length, players: list.slice(0, Math.min(1000, n(q.get('limit')) || 200)).map(playerSummary) };
  },
  'GET /api/player': ({ q }) => {
    const p = loadPlayer(n(q.get('id')));
    // with the hero: "Alvis (Squire)" for the hero card "Squire", "Soul Prism · Alvis (Squire)" (prisms and skins share names)
    const label = (name: string, hero: string) => (!hero || name.includes(hero) ? name : hero.includes(name) ? hero : `${name} · ${hero}`);
    const names = new Map(itemCatalog().map((i) => [Number(i.id), label(String(i.name), String(i.hero ?? ''))]));
    return p ? { ...playerSummary(p), items: (p.items ?? []).map((i) => ({ ...i, name: names.get(i.itemid) ?? '' })), roles: (p.roles ?? []).map((r) => ({ id: r.rolecfgid, lv: r.rolelv })), social: socialSummary(p.userId) } : { error: 'not found' };
  },
  'POST /api/mail': ({ by, body }) => {
    const title = String(body.title ?? '').slice(0, 80);
    const text = String(body.text ?? '').slice(0, 2000);
    if (!title) return { error: 'title missing' };
    const att = items(body.items);
    const targets = body.to === 'all' ? allPlayers() : [loadPlayer(n(body.to))].filter((p): p is PlayerRecord => !!p);
    for (const p of targets) {
      sendMail(p, title, text, att);
      savePlayer(p);
    }
    audit(by, 'mail', { to: body.to, title, items: att, count: targets.length });
    return { sent: targets.length };
  },
  'POST /api/ban': ({ by, role, body }) => {
    const id = n(body.userId);
    if (!loadPlayer(id)) return { error: 'no such player' };
    const hours = n(body.hours);
    if (role === 'moderator' && (hours <= 0 || hours > MOD_MAX_BAN_HOURS)) return { error: `moderators can ban for 1 to ${MOD_MAX_BAN_HOURS} hours` };
    const no = offLimits(role, id) ?? adminBan(role, id);
    if (no) return { error: no };
    st().bans[String(id)] = { until: hours > 0 ? Date.now() + hours * 3600_000 : 0, reason: String(body.reason ?? '').slice(0, 200), by, at: Date.now(), role };
    save();
    endSessions(id);
    kick(id);
    audit(by, 'ban', { userId: id, hours: hours || 'permanent', reason: body.reason });
    return { ok: true };
  },
  // Delete a save (admins): kicked, its file archived to data/deleted/, devices/Penumbra link/sessions forgotten (the phone
  // starts a new account at its next login), ban entry dropped. body.confirm must repeat the user id.
  'POST /api/player/delete': ({ by, body }) => {
    const id = n(body.userId);
    const p = loadPlayer(id);
    if (!p) return { error: 'no such player' };
    if (n(body.confirm) !== id) return { error: 'confirmation does not match the user id' };
    endSessions(id);
    kick(id);
    forgetUser(id);
    delete st().bans[String(id)];
    save();
    const where = archivePlayer(id);
    audit(by, 'delete-save', { userId: id, nickname: p.nickname, archived: where ? path.basename(where) : null });
    return { ok: true };
  },
  'POST /api/downloads': ({ by, body }) => {
    st().downloads = { on: !!body.on, message: String(body.message ?? '').slice(0, 300) };
    save();
    audit(by, 'downloads', st().downloads!);
    return st().downloads;
  },
  'POST /api/unban': ({ by, role, body }) => {
    const no = adminBan(role, n(body.userId));
    if (no) return { error: no };
    delete st().bans[String(n(body.userId))];
    save();
    audit(by, 'unban', { userId: n(body.userId) });
    return { ok: true };
  },
  'GET /api/bans': () => Object.entries(st().bans).map(([id, b]) => ({ userId: Number(id), nickname: loadPlayer(Number(id))?.nickname ?? '', ...b })),
  // Name badge next to the player's name in the game (names.ts). '' = automatic (linked staff role), 'none' = hidden.
  'POST /api/player/badge': ({ by, body }) => {
    const p = loadPlayer(n(body.userId));
    if (!p) return { error: 'not found' };
    const b = String(body.badge ?? '');
    if (b && b !== 'none' && !(BADGES as readonly string[]).includes(b)) return { error: `badge must be ${BADGES.join(', ')}, none or empty` };
    const rec = p as PlayerRecord & { badge?: string };
    if (b) rec.badge = b;
    else delete rec.badge;
    savePlayer(p);
    forgetBadge(p.userId);
    // names are sent at login and in each list, so a fresh login shows it everywhere; not in the middle of a battle
    if (!activeBattle(p.userId) && !isWatching(p.userId)) kick(p.userId);
    audit(by, 'badge', { userId: p.userId, badge: b || 'auto' });
    return { ok: true, badge: badgeOf(p.userId, p) };
  },
  'POST /api/kick': ({ by, role, body }) => {
    const no = offLimits(role, n(body.userId));
    if (no) return { error: no };
    kick(n(body.userId));
    audit(by, 'kick', { userId: n(body.userId) });
    return { ok: true };
  },
  'POST /api/maintenance': ({ by, body }) => {
    const m = st().maintenance;
    m.message = String(body.message ?? m.message).slice(0, 500);
    if (Array.isArray(body.whitelist)) m.whitelist = body.whitelist.map(n).filter(Boolean);
    save();
    if (body.on) startMaintenance();
    else {
      const error = endMaintenance();
      if (error) return { error };
    }
    audit(by, 'maintenance', { on: m.on, message: m.message, whitelist: m.whitelist });
    return m;
  },
  // planned maintenance (maintenance.ts)
  'GET /api/plan': () => {
    const plan = currentPlan();
    return { plan: plan && { ...plan, texts: plan.texts ?? defaultTexts(plan) }, release: preparedRelease() };
  },
  'POST /api/plan/default-texts': ({ body }) => defaultTexts({ at: n(body.at), minutes: planMinutes(body), gift: items(body.gift) }),
  'POST /api/plan/texts': ({ by, body }) => {
    const plan = currentPlan();
    const texts = plan && planTexts(body.texts, defaultTexts(plan));
    if (!texts || !editTexts(texts)) return { error: 'nothing is planned' };
    audit(by, 'maintenance-texts', { ...texts });
    return { ok: true };
  },
  'POST /api/plan': ({ by, body }) => {
    const at = n(body.at), minutes = planMinutes(body), gift = items(body.gift);
    const r = planMaintenance(by, { at, minutes, install: !!body.install, untilInstalled: !!body.untilInstalled, gift, texts: planTexts(body.texts, defaultTexts({ at, minutes, gift })) });
    if (!('error' in r)) audit(by, 'maintenance-plan', { ...r, start: new Date(at).toISOString() });
    return r;
  },
  'POST /api/plan/cancel': ({ by }) => {
    const ok = cancelPlan();
    if (ok) audit(by, 'maintenance-cancel', {});
    return ok ? { ok } : { error: 'nothing is planned' };
  },
  'GET /api/giftcodes': () => Object.entries(st().giftCodes).map(([code, g]) => ({ code, ...g, redeemed: g.redeemed.length })),
  'POST /api/giftcodes': ({ by, body }) => {
    const code = (String(body.code ?? '').toUpperCase().replace(/[^A-Z0-9]/g, '') || crypto.randomBytes(5).toString('hex').toUpperCase()).slice(0, 20);
    const att = items(body.items);
    if (!att.length) return { error: 'no valid items' };
    st().giftCodes[code] = { title: String(body.title ?? 'Gift').slice(0, 80), text: String(body.text ?? '').slice(0, 1000), items: att,
      maxUses: n(body.maxUses), expires: n(body.days) ? Date.now() + n(body.days) * 86_400_000 : 0, redeemed: [], by, at: Date.now() };
    save();
    audit(by, 'giftcode', { code, items: att, maxUses: n(body.maxUses), days: n(body.days) });
    return { code };
  },
  'POST /api/giftcodes/delete': ({ by, body }) => {
    delete st().giftCodes[String(body.code ?? '')];
    save();
    audit(by, 'giftcode-delete', { code: body.code });
    return { ok: true };
  },
  // News (the in-game notice board and the website, usercenter getNewNotify). content/notices.json is only what a server without
  // an own list starts with. All values are strings (the client's own format, content/README.md).
  'GET /api/notices': () => ({ notices: noticesOverride() ?? fileNotices(), maintenance: maintenanceNotice() }),
  'POST /api/notices': ({ by, body }) => {
    if (!Array.isArray(body.notices)) return { error: 'notices missing' };
    st().notices = body.notices.slice(0, 20).map(cleanNotice);
    save();
    audit(by, 'notices', { count: st().notices!.length });
    return { ok: true };
  },
  'GET /api/stats': ({ q }) => stats(Math.min(90, Math.max(1, n(q.get('days')) || 7))),
  'GET /api/audit': () => (fs.existsSync(auditFile) ? fs.readFileSync(auditFile, 'utf8').split('\n').filter(Boolean).slice(-200).reverse().map((l) => {
    const e = JSON.parse(l);
    // until 2026-12-28 a planned maintenance's start (a number) replaced the time of its entry; its id holds the real one (m<ms>)
    return typeof e.at === 'number' ? { ...e, at: new Date(Number(String(e.id).slice(1)) || e.at).toISOString(), start: new Date(e.at).toISOString() } : e;
  }) : []),
  'GET /api/items': () => itemCatalog(),
  'GET /api/me': ({ by, role }) => ({ by, role }),
  'GET /api/staff': () => Object.entries(st().staff ?? {}).map(([id, x]) => ({ id, ...x }))
    .concat(config.adminPenumbraIds.map((id) => ({ id: String(id), role: 'owner', name: '(MT_ADMIN_PENUMBRA_IDS)', by: 'config', at: 0 }) as never)),
  'POST /api/staff': ({ by, body }) => {
    const id = String(n(body.id) || '');
    const r = String(body.role ?? '');
    if (!id) return { error: 'Penumbra user id missing' };
    st().staff ??= {};
    if (r === 'admin' || r === 'moderator') st().staff![id] = { role: r, name: String(body.name ?? '').slice(0, 60), by, at: Date.now() };
    else if (!r) delete st().staff![id];
    else return { error: 'role must be admin, moderator or empty' };
    save();
    authCache.clear();
    setStaffBadgeLookup(staffBadge); // clears the badge cache
    audit(by, 'staff', { id, role: r || 'removed', name: body.name });
    return { ok: true };
  },
  'GET /api/events': ({ q, role }) => {
    const user = n(q.get('userId'));
    const type = q.get('type') ?? '';
    return readEvents(Math.min(30, Math.max(1, n(q.get('days')) || 1))).filter((e) => (!user || e.u === user) && (!type || e.type === type))
      .slice(-500).reverse().map((e) => (role === 'moderator' ? { ...e, ip: undefined } : e));
  },
  'GET /api/comments': ({ q }) => listComments(n(q.get('cardId')) || undefined).sort((a, b) => b.publishTime - a.publishTime).slice(0, 300)
    .map((c) => ({ ...c, nickname: loadPlayer(c.userId)?.nickname ?? '' })),
  'POST /api/comments/delete': ({ by, body }) => {
    const ok = removeComment(n(body.commentId));
    audit(by, 'comment-delete', { commentId: n(body.commentId) });
    return ok ? { ok } : { error: 'no such comment' };
  },
  // Circle moderation: newest posts (optionally of one player) with their comments; remove a post or a single comment.
  'GET /api/circle': ({ q }) => listTweets(n(q.get('userId')) || undefined),
  // guilds (guild.ts): moderators list and edit (name / description), the owner also disbands and grants guild cheese
  'GET /api/guilds': () => guildAdmin.adminList(),
  'POST /api/guilds/edit': ({ by, body }) => {
    const r = guildAdmin.adminEdit(n(body.id), body.name === undefined ? undefined : String(body.name), body.desc === undefined ? undefined : String(body.desc));
    if (r.ok) audit(by, 'guild-edit', { id: body.id, name: body.name, desc: body.desc });
    return r;
  },
  'POST /api/guilds/disband': ({ by, body }) => {
    const r = guildAdmin.adminDisband(n(body.id));
    if (r.ok) audit(by, 'guild-disband', { id: body.id });
    return r;
  },
  'POST /api/guilds/cheese': ({ by, body }) => {
    const r = guildAdmin.adminCheese(n(body.id), n(body.amount), n(body.userId));
    if (r.ok) audit(by, 'guild-cheese', { id: body.id, amount: body.amount, userId: body.userId });
    return r;
  },
  'POST /api/circle/delete': ({ by, body }) => {
    const ok = removeTweet(String(body.tweetId ?? ''));
    audit(by, 'circle-delete', { tweetId: body.tweetId });
    return ok ? { ok } : { error: 'no such post' };
  },
  'POST /api/circle/reply-delete': ({ by, body }) => {
    const ok = removeReply(String(body.tweetId ?? ''), String(body.replyId ?? ''));
    audit(by, 'circle-reply-delete', { tweetId: body.tweetId, replyId: body.replyId });
    return ok ? { ok } : { error: 'no such comment' };
  },
  // Saves detached by a player's link choice (account.ts). Restore = the same swap as the player's choice: the detached save
  // goes back to its Penumbra account (and every device of the account's current save follows); the current save is detached.
  'GET /api/detached': () => Object.entries(detachedSaves()).map(([id, d]) => {
    const current = accountOfPenumbra(d.penumbraId);
    return { userId: Number(id), nickname: loadPlayer(Number(id))?.nickname ?? '', ...d, current: current ?? null,
      currentNickname: current ? loadPlayer(current)?.nickname ?? '' : '' };
  }).sort((a, b) => b.at - a.at),
  'POST /api/detached/restore': ({ by, body }) => {
    const id = n(body.userId);
    const d = detachedSaves()[String(id)];
    if (!d || !loadPlayer(id)) return { error: 'not a detached save' };
    const owner = penumbraOf(id);
    if (owner !== undefined && owner !== d.penumbraId) return { error: `this save is linked to Penumbra ${owner} now` };
    const current = accountOfPenumbra(d.penumbraId);
    linkPenumbra(d.penumbraId, id);
    clearDetached(id);
    if (current !== undefined && current !== id) {
      for (const dev of devicesOfUser(current)) moveDevice(dev, id);
      markDetached(current, d.penumbraId, `admin ${by} restored ${id}`);
      sessionOf(current)?.socket.destroy();
    }
    audit(by, 'restore-save', { userId: id, penumbraId: d.penumbraId, replaced: current ?? null });
    return { ok: true, replaced: current ?? null };
  },
  'POST /api/backup': ({ by }) => {
    const where = backupNow();
    audit(by, 'backup', { where });
    return { ok: true };
  },
};

const PAGE = fileURLToPath(new URL('../admin/index.html', import.meta.url));

/** Admin requests. Served on the usercenter under /usercenter/admin/ (already routed through the Cloudflare tunnel, so no
 *  extra port or route) and, for LAN use, on MT_ADMIN_PORT. */
export function handleAdmin(req: http.IncomingMessage, res: http.ServerResponse) {
    const url = new URL(req.url ?? '/', 'http://x');
    const p = url.pathname.replace(/^\/usercenter\/admin/, '').replace(/^\/admin/, '') || '/';
    const send = (status: number, body: unknown) => {
      res.writeHead(status, { 'Content-Type': 'application/json; charset=utf-8', 'Cache-Control': 'no-store', 'X-Content-Type-Options': 'nosniff' })
        .end(JSON.stringify(body));
    };
    if (url.pathname === '/usercenter/admin') { // relative asset links need the trailing slash
      res.writeHead(301, { Location: '/usercenter/admin/' + url.search }).end();
      return;
    }
    if (req.method === 'GET' && (p === '/' || p === '/index.html')) {
      res.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8', 'Cache-Control': 'no-store', 'X-Frame-Options': 'DENY',
        'Content-Security-Policy': "default-src 'self'; script-src 'self' 'unsafe-inline'; style-src 'self' 'unsafe-inline'; connect-src 'self' https://accounts.eclip5e.com; img-src 'self' data:; frame-ancestors 'none'" });
      fs.createReadStream(PAGE).pipe(res);
      return;
    }
    const asset = /^\/assets\/([a-z0-9_-]+\.(png|webp|woff2))$/.exec(p);
    if (req.method === 'GET' && asset) { // the website's fonts, wood texture and icons (copied to admin/assets)
      const f = path.join(path.dirname(PAGE), 'assets', asset[1]);
      if (!fs.existsSync(f)) return send(404, { error: 'not found' });
      const type = { png: 'image/png', webp: 'image/webp', woff2: 'font/woff2' }[asset[2]]!;
      res.writeHead(200, { 'Content-Type': type, 'Cache-Control': 'public, max-age=86400', 'X-Content-Type-Options': 'nosniff' });
      fs.createReadStream(f).pipe(res);
      return;
    }
    if (req.method === 'GET' && p === '/config') return send(200, { penumbraUrl: config.penumbraUrl, appId: config.penumbraAppId });
    const route = routes[`${req.method} ${p}`];
    if (!route) return send(404, { error: 'not found' });
    let raw = '';
    req.setEncoding('utf8');
    req.on('data', (c) => {
      raw += c;
      if (raw.length > 256 * 1024) req.destroy();
    });
    req.on('end', async () => {
      const who = await authorize(req);
      if (!who) return send(401, { error: 'sign in with a staff account' });
      if ('denied' in who) return send(403, { error: who.denied, denied: true });
      const key = `${req.method} ${p}`;
      if (who.role === 'moderator' && !MOD_ROUTES.has(key)) return send(403, { error: 'admins only' });
      let body: Record<string, unknown> = {};
      try {
        body = raw ? JSON.parse(raw) : {};
      } catch {
        return send(400, { error: 'bad JSON' });
      }
      try {
        send(200, route({ by: who.by, role: who.role, body, q: url.searchParams }));
      } catch (e) {
        log.warn(`admin ${p} threw: ${(e as Error).stack}`);
        send(500, { error: 'server error' });
      }
    });
}

export function startAdmin() {
  setStaffBadgeLookup(staffBadge); // here, not at load time: names.ts may not be initialised yet (import cycle)
  if (!config.adminPort) return null;
  const bind = process.env.MT_ADMIN_BIND ?? '127.0.0.1';
  const server = http.createServer(handleAdmin);
  server.listen(config.adminPort, bind, () => log.info(`admin listening on ${bind}:${config.adminPort} (also /usercenter/admin/)`));
  return server;
}
