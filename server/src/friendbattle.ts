// Friendly matches between two players (Social screen "Challenge", passcode match, Circle challenge posts).
//   1911 {friendID, status 1 invite / 2 cancel, batteType}   1912 {friendID = inviter, status 1 accept / 2 refuse}
//   1914 {lupIdx, friendId, iType} my deck for the match (TeamLineupChooseDialog; deck slot = lineupId of itype 1)
//   3101 {op 1 start / 2 cancel, pwd} passcode match: result 1 waiting {pwd, timeOut}, 2 matched {player} (pushed to both),
//        3 failed/timeout      3102 {targetUserId, pwd, battleType} invite the matched player (result 1 ok, 2 gone, 3 busy)
//   3103 {targetUserId} poll the matched player's state -> {userId, status}
// Push 1913 {friend, status, battleType} (EnumFriendFight): 1 incoming invite, 2 cancelled, 4 refused, 5 busy, 6 not a friend,
//   7 choose your deck (both), 8 deck chosen (to that player: wait dialog), 9 match ready (closes the dialogs); then the battle
//   starts as usual (1111) with the chosen BattleType and ends with response1920 (battle.ts).
// BattleType: 3 PVPFriend ("fair": heroes and gear at Cfg_GlobalConfig friendlyMatchConstLv), 10 UnlimitVs (own levels),
//   11/16 ArenaVs (own levels); 12/13/14/17 are the passcode variants of 3/10/11/16. Normal invites need a mutual follow.
import { on, sessionOf, type Session } from './game.ts';
import { loadPlayer, type PlayerRecord } from './players.ts';
import { globalStr } from './cfg.ts';
import { startBattle, battleTypeOf, battleIdOf, leaveQueue, FRIENDLY_TYPES } from './battle.ts';
import { friendMsg, mutual } from './social.ts';
import { log } from './log.ts';
import { event } from './admin.ts';
import { n } from './util.ts';

const FAIR = new Set([3, 12]);
const PSW = new Set([12, 13, 14, 17]);
const INVITE_SECS = 60;
const DECK_SECS = 90;

interface Invite { from: number; to: number; type: number; at: number; timer: ReturnType<typeof setTimeout> }
/** How a match between two players who agreed on it went on: 'started' (its battle id), or it came to nothing because of `by` (backed out, no
 * deck chosen in time, gone, in another battle). */
export type MatchEnd = (started: string | null, by: number[]) => void;
interface Match { a: number; b: number; type: number; decks: Map<number, number>; timer: ReturnType<typeof setTimeout>; end?: MatchEnd; starting?: boolean }
const invites = new Map<number, Invite>(); // by inviter
const matches = new Map<number, Match>(); // by both players

const push1913 = (to: number, about: number, status: number, battleType: number) =>
  sessionOf(to)?.send(1913, { friend: friendMsg(to, about), status, battleType });

const busy = (uid: number) => !!battleTypeOf(uid) || matches.has(uid) || invites.has(uid) || [...invites.values()].some((i) => i.to === uid);

function dropInvite(from: number) {
  const inv = invites.get(from);
  if (inv) clearTimeout(inv.timer);
  invites.delete(from);
  return inv;
}

function invite(from: number, to: number, type: number): number {
  if (!sessionOf(to)) return 4; // offline: shown like a refusal
  if (busy(to) || busy(from)) return 5;
  const timer = setTimeout(() => {
    if (invites.get(from)?.to !== to) return;
    dropInvite(from);
    push1913(to, from, 2, type);
    push1913(from, to, 4, type);
  }, INVITE_SECS * 1000);
  invites.set(from, { from, to, type, at: Date.now(), timer });
  push1913(to, from, 1, type);
  return 0;
}

/** Both players agreed: each chooses a deck (1913 status 7), then the battle starts. */
function beginMatch(a: number, b: number, type: number, end?: MatchEnd) {
  const timer = setTimeout(() => {
    if (matches.get(a) !== m) return;
    for (const [x, y] of [[a, b], [b, a]]) push1913(x, y, 2, type);
    endMatch(m, null, [a, b].filter((x) => !m.decks.has(x)));
  }, DECK_SECS * 1000);
  const m: Match = { a, b, type, decks: new Map(), timer, end };
  for (const x of [a, b]) leaveQueue(x);
  matches.set(a, m);
  matches.set(b, m);
  push1913(a, b, 7, type);
  push1913(b, a, 7, type);
}

function endMatch(m: Match, started: string | null, by: number[] = []) {
  clearTimeout(m.timer);
  matches.delete(m.a);
  matches.delete(m.b);
  m.end?.(started, by);
}

/** The player backs out of the deck choice; the other one is told (status 2 cancelled / 4 refused). */
export function leaveMatch(uid: number, status = 2) {
  const m = matches.get(uid);
  if (!m || m.starting) return;
  push1913(m.a === uid ? m.b : m.a, uid, status, m.type);
  endMatch(m, null, [uid]);
}

/** Why a player cannot start a match now ('' = can): offline, or in a battle / another match. */
export const cannotPlay = (uid: number) => (!sessionOf(uid) ? 'offline' : busy(uid) ? 'busy' : '');

/** Circle challenge accepted (circle.ts 1951): same flow as an accepted invite, no follow needed. */
export function matchFromDuel(publisher: number, accepter: number, type: number, end?: MatchEnd): boolean {
  if (!FRIENDLY_TYPES.has(type) || busy(publisher) || busy(accepter) || !sessionOf(publisher) || !sessionOf(accepter)) return false;
  sessionOf(publisher)?.send(1952, { friend: friendMsg(publisher, accepter), status: 3, tweetId: '', battleType: type });
  beginMatch(publisher, accepter, type, end);
  return true;
}

/** The player's record for this battle: the chosen deck becomes the active one; fair matches level everything to friendlyMatchConstLv. */
function prepFor(m: Match) {
  return (p: PlayerRecord): PlayerRecord => {
    const q = structuredClone(p);
    const slot = m.decks.get(q.userId);
    const deck = q.lineups.find((l) => l.itype === 1 && l.lineupId === slot);
    if (deck) for (const l of q.lineups) if (l.itype === 1) l.used = l === deck ? 1 : 0;
    if (FAIR.has(m.type)) {
      const lv = n(globalStr('friendlyMatchConstLv')) || 10;
      for (const r of q.roles) r.rolelv = lv;
      for (const e of q.equips) e.equipLv = lv;
    }
    return q;
  };
}

function deckChosen(s: Session, lupIdx: number) {
  const m = matches.get(s.userId);
  if (!m || m.starting) return;
  m.decks.set(s.userId, lupIdx);
  // my wait dialog: the client opens it when the friend's id is mine, and names the one it waits for with the friend's name
  const foe = m.a === s.userId ? m.b : m.a;
  s.send(1913, { friend: { ...friendMsg(s.userId, s.userId), name: friendMsg(s.userId, foe).name }, status: 8, battleType: m.type });
  if (m.decks.size < 2) return;
  clearTimeout(m.timer);
  // gone, or in a battle that began while the deck choice was open
  const failed = () => {
    const by = [m.a, m.b].filter((x) => !sessionOf(x) || battleTypeOf(x));
    if (!by.length) return false;
    for (const [x, y] of [[m.a, m.b], [m.b, m.a]]) push1913(x, y, 2, m.type);
    endMatch(m, null, by);
    return true;
  };
  if (failed()) return;
  m.starting = true;
  push1913(m.a, m.b, 9, m.type);
  push1913(m.b, m.a, 9, m.type);
  log.game(`friendly match ${m.a} vs ${m.b} type ${m.type}`);
  event('friendly-match', m.a, { opponent: m.b, battleType: m.type });
  setTimeout(() => {
    if (failed()) return;
    startBattle([sessionOf(m.a)!, sessionOf(m.b)!], m.type, undefined, { prep: prepFor(m) });
    endMatch(m, battleIdOf(m.a));
  }, 600);
}

// passcode match: pwd -> waiting player
const waiting = new Map<number, { uid: number; timer: ReturnType<typeof setTimeout> }>();
const PSW_SECS = () => n(globalStr('codeFriendlyMatchTime')) || 180;
const matchedWith = new Map<number, number>();
function leavePsw(uid: number) {
  for (const [pwd, w] of waiting) if (w.uid === uid) { clearTimeout(w.timer); waiting.delete(pwd); }
}

export function registerFriendBattle() {
  on(1911, (s, req, hdr) => {
    const r = req as { friendID?: number; status?: number; batteType?: number };
    const to = n(r.friendID);
    const type = n(r.batteType) || 3;
    s.send(1911, {}, { uid: hdr.uid });
    if (n(r.status) === 2) {
      const inv = dropInvite(s.userId);
      if (inv) push1913(inv.to, s.userId, 2, inv.type);
      leaveMatch(s.userId); // cancel while waiting for decks
      return;
    }
    if (!FRIENDLY_TYPES.has(type) || to === s.userId || !loadPlayer(to)) return push1913(s.userId, to, 6, type);
    if (!PSW.has(type) && !mutual(s.userId, to)) return push1913(s.userId, to, 6, type);
    dropInvite(s.userId);
    const res = invite(s.userId, to, type);
    if (res) push1913(s.userId, to, res, type);
  });

  on(1912, (s, req, hdr) => {
    const r = req as { friendID?: number; status?: number };
    const from = n(r.friendID);
    s.send(1912, {}, { uid: hdr.uid });
    const inv = invites.get(from);
    if (n(r.status) === 2) {
      // refuse an invite, or leave the deck choice
      if (inv?.to === s.userId) {
        dropInvite(from);
        push1913(from, s.userId, 4, inv.type);
      }
      leaveMatch(s.userId, 4);
      return;
    }
    if (!inv || inv.to !== s.userId) return push1913(s.userId, from, 2, n((req as { batteType?: number }).batteType));
    dropInvite(from);
    beginMatch(from, s.userId, inv.type);
  });

  on(1914, (s, req, hdr) => {
    s.send(1914, {}, { uid: hdr.uid });
    deckChosen(s, n((req as { lupIdx?: number }).lupIdx));
  });
  // Circle challenge deck choice (no 2.1 caller, kept for completeness)
  on(1953, (s, req, hdr) => {
    s.send(1953, { tweetId: String((req as { tweetId?: string }).tweetId ?? '') }, { uid: hdr.uid });
    deckChosen(s, n((req as { lupIdx?: number }).lupIdx));
  });

  on(3101, (s, req, hdr) => {
    const r = req as { op?: number; pwd?: number };
    const pwd = n(r.pwd);
    leavePsw(s.userId);
    if (n(r.op) === 2) return s.send(3101, { result: 3, pwd }, { uid: hdr.uid });
    if (pwd < 100000 || pwd > 999999) return s.send(3101, { result: 3, pwd }, { uid: hdr.uid });
    const w = waiting.get(pwd);
    if (w && w.uid !== s.userId && sessionOf(w.uid)) {
      clearTimeout(w.timer);
      waiting.delete(pwd);
      matchedWith.set(s.userId, w.uid);
      matchedWith.set(w.uid, s.userId);
      s.send(3101, { result: 2, pwd, player: friendMsg(s.userId, w.uid) }, { uid: hdr.uid });
      sessionOf(w.uid)!.send(3101, { result: 2, pwd, player: friendMsg(w.uid, s.userId) });
      return;
    }
    const timer = setTimeout(() => {
      if (waiting.get(pwd)?.uid !== s.userId) return;
      waiting.delete(pwd);
      sessionOf(s.userId)?.send(3101, { result: 3, pwd });
    }, PSW_SECS() * 1000);
    waiting.set(pwd, { uid: s.userId, timer });
    s.send(3101, { result: 1, pwd, timeOut: PSW_SECS() }, { uid: hdr.uid });
  });

  on(3102, (s, req, hdr) => {
    const r = req as { targetUserId?: number; battleType?: number };
    const to = n(r.targetUserId);
    const type = n(r.battleType) || 12;
    if (matchedWith.get(s.userId) !== to || !sessionOf(to) || !FRIENDLY_TYPES.has(type)) return s.send(3102, { result: 2 }, { uid: hdr.uid });
    const res = invite(s.userId, to, type);
    s.send(3102, { result: res ? 3 : 1 }, { uid: hdr.uid });
  });

  on(3103, (s, req, hdr) => {
    const to = n((req as { targetUserId?: number }).targetUserId);
    const f = friendMsg(s.userId, to);
    s.send(3103, { userId: to, status: n(f.status) }, { uid: hdr.uid });
  });
}
