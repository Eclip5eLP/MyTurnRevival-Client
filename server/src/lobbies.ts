// Custom lobbies (revival feature; client: content/lua/Lobby.lua): a room of up to 16 players with 6 tables of two seats. Two players at a
// table are matched at once: both choose a deck (friendbattle.ts), then a friendly battle starts (no rewards, no rank); afterwards both
// stand in the lobby again. The room closes when its last member has left. Notes: docs/SOCIAL.md.
//
// Ways in: the 6-digit code, or the lobby's post in the Circle (only while the lobby is open; circle.ts postLobby).
// A member who is offline for 2 minutes is removed (not while in a battle). Looking for a match, another battle or watching one frees the
// member's seat (battle.ts playHooks). The owner removes members (they cannot come back), changes name / mode / open, hands the lobby over.
// Stored in <dataDir>/social/lobbies.json, so a server restart keeps the lobbies.
//
// Messages (revival-only, 9160-9169; schemas in lobby_proto.ts and Lobby.lua):
//   9160 {} -> {postId, postSecs, postStatus, postMode, lobby, chat[]}   my waiting battle post and my lobby; also sent at login and on changes
//   9161 {name, mode, open} -> {err}      9162 {code | postId} -> {err}   create / join: then 9160 is pushed
//   9163 {} -> {err} leave                9164 {table 1-6, seat 1-2; table 0 = stand up} -> {err}
//   9165 {text} -> {err} chat             9167 {on} -> {err} put the lobby in the Circle / take the post away
//   9166 {action, userId, name, mode} -> {err}   owner: 1 remove a player, 2 hand over, 3 name and mode, 4 open, 5 code only
//   push 9168 {lobby, reason}  the lobby after each change; no lobby: I am out ('removed', 'offline', 'left')      push 9169 {line} a chat line
// Errors are short strings (err), the client words them.
import crypto from 'node:crypto';
import { on, sessionOf } from './game.ts';
import './lobby_proto.ts';
import { log } from './log.ts';
import { loadPlayer } from './players.ts';
import { battleEndHooks, playHooks, battleTypeOf } from './battle.ts';
import { matchFromDuel, leaveMatch, cannotPlay } from './friendbattle.ts';
import { matchesStopped } from './maintenance.ts';
import { dropPost, postHooks, postStateOf, postLobby, updateLobbyPost, removeTweet, setLobbyLookup, POST_TYPES } from './circle.ts';
import { avatarIcons, rankRow } from './guild.ts';
import { event } from './admin.ts';
import { jsonStore, nowSec, cleanText, tooSoon } from './social_store.ts';
import { cleanName, shownName } from './names.ts';
import { maskWords } from './wordfilter.ts';
import { n } from './util.ts';

const MAX_PLAYERS = 16;
const TABLES = 6;
const AWAY_SECS = Number(process.env.MT_LOBBY_AWAY_SECS) || 120;
const NAME_MAX = 24;
const CHAT_MAX = 120;
const CHAT_LINES = 50;
const WRONG_CODES = 10; // per minute

const FREE = 0, CHOOSING = 1, FIGHTING = 2;
interface Member { uid: number; away: number }
interface Table { seats: [number, number]; state: number }
interface Line { userId: number; name: string; text: string; time: number; kind: number }
interface Lobby { id: string; code: string; name: string; mode: number; open: boolean; owner: number; members: Member[]; tables: Table[];
  banned: number[]; chat: Line[]; postId: string }
const store = jsonStore<{ next: number; list: Lobby[] }>('lobbies', () => ({ next: 1, list: [] }));
const db = store.get;

const lobbyOf = (uid: number) => db().list.find((l) => l.members.some((m) => m.uid === uid));
const nameOf = (uid: number) => { const p = uid ? loadPlayer(uid) : null; return p ? shownName(uid, p.nickname, p) : ''; };
const tableOf = (l: Lobby, uid: number) => l.tables.find((t) => t.seats.includes(uid));

// ------------------------------------------------------------------------------------------------ what the clients get
function fullMsg(l: Lobby) {
  return {
    code: l.code, name: l.name, mode: l.mode, open: l.open ? 1 : 0, shared: l.postId ? 1 : 0, max: MAX_PLAYERS,
    players: l.members.map((m) => {
      const p = loadPlayer(m.uid);
      return { userId: m.uid, name: nameOf(m.uid), ...avatarIcons(p), online: sessionOf(m.uid) ? 1 : 0, owner: m.uid === l.owner ? 1 : 0,
        level: p?.playerLv ?? 0, rankIcon: p ? String(rankRow(p)?.rankIcon ?? '') : '' };
    }),
    tables: l.tables.map((t) => {
      const [a, b] = t.seats.map((u) => (u ? avatarIcons(loadPlayer(u)) : { avatarIcon: '', frameIcon: '' }));
      return { a: t.seats[0], b: t.seats[1], aName: nameOf(t.seats[0]), bName: nameOf(t.seats[1]), state: t.state,
        aAvatar: a.avatarIcon, aFrame: a.frameIcon, bAvatar: b.avatarIcon, bFrame: b.frameIcon };
    }),
  };
}
/** Response 9160, unasked: at login and when my battle post or lobby changed. */
export function sendLobbyState(uid: number, reply?: { uid: unknown }) {
  const s = sessionOf(uid);
  if (!s) return;
  const l = lobbyOf(uid);
  s.send(9160, { userId: uid, ...(postStateOf(uid) ?? {}), ...(l ? { lobby: fullMsg(l), chat: l.chat } : {}) }, reply as { uid: string } | undefined);
}
function changed(l: Lobby) {
  store.save();
  const body = { lobby: fullMsg(l), reason: '' };
  for (const m of l.members) sessionOf(m.uid)?.send(9168, body);
}
/** kind 0 a player's message; 1 joined, 2 left, 3 was removed, 4 is the owner now (worded by the client). */
function say(l: Lobby, userId: number, text: string, kind: number) {
  const line = { userId, name: nameOf(userId), text, time: nowSec(), kind };
  l.chat.push(line);
  l.chat.splice(0, Math.max(0, l.chat.length - CHAT_LINES));
  for (const m of l.members) sessionOf(m.uid)?.send(9169, { line });
  store.save();
}

// ------------------------------------------------------------------------------------------------ members
function unshare(l: Lobby) {
  const id = l.postId;
  l.postId = '';
  if (id) removeTweet(id);
}
function join(l: Lobby, uid: number) {
  l.members.push({ uid, away: 0 });
  say(l, uid, '', 1);
  changed(l);
  sendLobbyState(uid);
  if (l.postId) updateLobbyPost(l.postId);
}
/** Takes a member out; the last one closes the lobby. A battle of theirs goes on (the table is free after it). */
function leave(l: Lobby, uid: number, reason: 'left' | 'removed' | 'offline') {
  const t = tableOf(l, uid);
  if (t?.state === CHOOSING) leaveMatch(uid); // its end frees the seat
  if (t && t.state !== FIGHTING) t.seats[t.seats.indexOf(uid)] = 0;
  l.members = l.members.filter((m) => m.uid !== uid);
  sessionOf(uid)?.send(9168, { reason });
  if (!l.members.length) {
    unshare(l);
    db().list = db().list.filter((x) => x !== l);
    store.save();
    return log.game(`lobby ${l.code} closed`);
  }
  say(l, uid, '', reason === 'removed' ? 3 : 2);
  if (l.owner === uid) {
    // the longest member; someone who is there before someone who is away
    l.owner = (l.members.find((m) => sessionOf(m.uid)) ?? l.members[0]).uid;
    say(l, l.owner, '', 4);
  }
  changed(l);
  if (l.postId) updateLobbyPost(l.postId);
}

// ------------------------------------------------------------------------------------------------ tables
function stand(l: Lobby, uid: number): boolean {
  const t = tableOf(l, uid);
  if (!t || t.state !== FREE) return false;
  t.seats[t.seats.indexOf(uid)] = 0;
  return true;
}
function startTable(l: Lobby, t: Table) {
  const [a, b] = t.seats;
  t.state = CHOOSING;
  const ok = matchFromDuel(a, b, l.mode, (battleId, by) => {
    t.state = battleId !== null ? FIGHTING : FREE;
    for (const uid of by) if (t.seats.includes(uid)) t.seats[t.seats.indexOf(uid)] = 0;
    changed(l);
  });
  if (ok) return;
  t.state = FREE;
  for (const uid of [a, b]) if (cannotPlay(uid)) t.seats[t.seats.indexOf(uid)] = 0;
}
function sit(l: Lobby, uid: number, table: number, seat: number): string {
  const t = l.tables[table - 1];
  const mine = tableOf(l, uid);
  if (mine && mine.state !== FREE) return 'playing';
  if (!table) return stand(l, uid) ? (changed(l), '') : '';
  if (!t || (seat !== 1 && seat !== 2)) return 'gone';
  if (t.seats[seat - 1] === uid) return stand(l, uid) ? (changed(l), '') : '';
  if (t.state !== FREE || t.seats[seat - 1]) return 'taken';
  if (matchesStopped()) return 'maintenance';
  if (cannotPlay(uid)) return 'busy';
  dropPost(uid); // one place to wait at a time
  stand(l, uid);
  t.seats[seat - 1] = uid;
  if (t.seats[0] && t.seats[1]) startTable(l, t);
  changed(l);
  return '';
}
/** A battle that is over (or was not restored after a restart) frees its table. */
function freeTable(l: Lobby, t: Table) {
  t.state = FREE;
  t.seats = [0, 0];
  changed(l);
}

function tick() {
  for (const l of [...db().list]) {
    for (const t of l.tables) if (t.state === FIGHTING && !t.seats.some((u) => battleTypeOf(u))) freeTable(l, t);
    let moved = false;
    for (const m of [...l.members]) {
      const away = !sessionOf(m.uid);
      if (!away || battleTypeOf(m.uid)) {
        if (m.away) moved = true;
        m.away = 0;
      } else if (!m.away) {
        m.away = nowSec();
        moved = true;
      } else if (nowSec() - m.away >= AWAY_SECS) leave(l, m.uid, 'offline');
    }
    if (moved) changed(l);
  }
}

// ------------------------------------------------------------------------------------------------ requests
function newCode(): string {
  for (;;) {
    const code = String(crypto.randomInt(100000, 1000000));
    if (!db().list.some((l) => l.code === code)) return code;
  }
}
const wrong = new Map<number, number[]>();
const lobbyName = (s: unknown) => maskWords(cleanText(cleanName(String(s ?? '')), NAME_MAX));

export function registerLobbies() {
  setLobbyLookup((id) => {
    const l = db().list.find((x) => x.id === id && x.open);
    return l ? { name: l.name, mode: l.mode, count: `${l.members.length}/${MAX_PLAYERS}` } : null;
  }, (id) => {
    const l = db().list.find((x) => x.id === id && x.postId);
    if (!l) return; // unshare() took it away itself
    l.postId = '';
    changed(l);
  });
  // after a restart: nobody chooses a deck any more; battles were restored before this, tick() frees the others
  for (const l of db().list) for (const t of l.tables) if (t.state === CHOOSING) { t.state = FREE; t.seats = [0, 0]; }
  setInterval(tick, 5000).unref();
  postHooks.push((uid) => sendLobbyState(uid));
  playHooks.push((uid) => {
    const l = lobbyOf(uid);
    if (l && stand(l, uid)) changed(l);
  });
  battleEndHooks.push((info) => {
    const ids = info.teams.map((t) => t.userId).filter(Boolean);
    for (const l of db().list) for (const t of l.tables) if (t.state === FIGHTING && ids.length === 2 && ids.every((u) => t.seats.includes(u))) freeTable(l, t);
  });

  on(9160, (s, _req, hdr) => sendLobbyState(s.userId, { uid: hdr.uid }));

  on(9161, (s, req, hdr) => {
    const r = req as { name?: string; mode?: number; open?: number };
    const answer = (err = '') => s.send(9161, { err }, { uid: hdr.uid });
    const name = lobbyName(r.name);
    const mode = n(r.mode);
    if (lobbyOf(s.userId)) return answer('in_lobby');
    if (!name) return answer('no_name');
    if (!POST_TYPES.has(mode)) return answer('gone');
    if (tooSoon(s.userId, 'lobby', 3000)) return answer('slow');
    const l: Lobby = { id: `L${db().next++}`, code: newCode(), name, mode, open: !!n(r.open), owner: s.userId, members: [], banned: [], chat: [], postId: '',
      tables: Array.from({ length: TABLES }, () => ({ seats: [0, 0], state: FREE }) as Table) };
    db().list.push(l);
    log.game(`lobby ${l.code} opened by ${s.userId}`);
    event('lobby', s.userId, { lobby: l.id, name, mode, open: l.open });
    answer();
    join(l, s.userId);
  });

  on(9162, (s, req, hdr) => {
    const r = req as { code?: string; postId?: string };
    const answer = (err = '') => s.send(9162, { err }, { uid: hdr.uid });
    const postId = String(r.postId ?? '');
    let l: Lobby | undefined;
    if (postId) l = db().list.find((x) => x.open && x.postId === postId);
    else {
      const tries = (wrong.get(s.userId) ?? []).filter((t) => t > nowSec() - 60);
      if (tries.length >= WRONG_CODES) return answer('slow');
      const code = String(r.code ?? '').trim();
      l = db().list.find((x) => x.code === code);
      if (l) wrong.delete(s.userId); else wrong.set(s.userId, [...tries, nowSec()]);
    }
    if (!l) return answer(postId ? 'gone' : 'wrong_code');
    const mine = lobbyOf(s.userId);
    if (mine === l) { answer(); return sendLobbyState(s.userId); }
    if (mine) return answer('in_lobby');
    if (l.banned.includes(s.userId)) return answer('banned');
    if (l.members.length >= MAX_PLAYERS) return answer('full');
    answer();
    join(l, s.userId);
  });

  on(9163, (s, _req, hdr) => {
    const l = lobbyOf(s.userId);
    if (l && tableOf(l, s.userId)?.state === FIGHTING) return s.send(9163, { err: 'playing' }, { uid: hdr.uid });
    s.send(9163, { err: '' }, { uid: hdr.uid });
    if (l) leave(l, s.userId, 'left');
  });

  on(9164, (s, req, hdr) => {
    const r = req as { table?: number; seat?: number };
    const l = lobbyOf(s.userId);
    s.send(9164, { err: l ? sit(l, s.userId, n(r.table), n(r.seat)) : 'gone' }, { uid: hdr.uid });
  });

  on(9165, (s, req, hdr) => {
    const l = lobbyOf(s.userId);
    const text = maskWords(cleanText((req as { text?: string }).text, CHAT_MAX));
    const err = !l ? 'gone' : !text ? '' : tooSoon(s.userId, 'lobbychat', 1000) ? 'slow' : '';
    s.send(9165, { err }, { uid: hdr.uid });
    if (!l || !text || err) return;
    event('lobby-chat', s.userId, { lobby: l.id, text });
    say(l, s.userId, text, 0);
  });

  on(9166, (s, req, hdr) => {
    const r = req as { action?: number; userId?: number; name?: string; mode?: number };
    const l = lobbyOf(s.userId);
    const answer = (err = '') => s.send(9166, { err }, { uid: hdr.uid });
    if (!l || l.owner !== s.userId) return answer('not_owner');
    const action = n(r.action), uid = n(r.userId);
    if (action === 1 || action === 2) {
      if (uid === s.userId || !l.members.some((m) => m.uid === uid)) return answer('gone');
      if (action === 1) {
        l.banned.push(uid);
        event('lobby-remove', s.userId, { lobby: l.id, player: uid });
        answer();
        return leave(l, uid, 'removed');
      }
      l.owner = uid;
      say(l, uid, '', 4);
    } else if (action === 3) {
      const name = lobbyName(r.name), mode = n(r.mode);
      if (!name) return answer('no_name');
      if (!POST_TYPES.has(mode)) return answer('gone');
      l.name = name;
      l.mode = mode; // tables that are choosing or fighting keep theirs
    } else if (action === 4 || action === 5) {
      l.open = action === 4;
      if (!l.open) unshare(l);
    } else return answer('gone');
    answer();
    changed(l);
    if (l.postId) updateLobbyPost(l.postId);
  });

  on(9167, (s, req, hdr) => {
    const l = lobbyOf(s.userId);
    const answer = (err = '') => s.send(9167, { err }, { uid: hdr.uid });
    if (!l) return answer('gone');
    if (!n((req as { on?: number }).on)) {
      if (l.owner !== s.userId) return answer('not_owner');
      unshare(l);
    } else {
      if (!l.open) return answer('code_only');
      if (l.postId) return answer('shared');
      if (tooSoon(s.userId, 'lobbypost', 10_000)) return answer('slow');
      l.postId = postLobby(s.userId, l.id);
    }
    answer();
    changed(l);
  });
}
