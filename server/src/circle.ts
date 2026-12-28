// The Circle (Moments feed: Following / Official / World / Mine tabs), card trades and Circle duel posts.
//   1931 {tweet, tweetType, userId, battleId, rightId} post: 0 text, 1 battle share (battleId = finished battle, rightId = opponent)
//   1932 {tweetId, content, atId, atNickName, cricleType} comment     1936 {tweetId} delete my post
//   1937 {tweetId, replyId} delete a comment (its author or the post's owner)   1939 {userId, tweetId} like (no unlike)
//   1933 {page, cricleType} one page (30, newest first); count = total. CircleType: 0 Following, 1 Official, 2 Guild (unused),
//        3 World, 4 Mine
//   1938 {userId, battleId, rightId} battle details of a shared battle (watch dialog)
//   1940 {swapOutItemId, swapInItemId} offer N copies of my card for N of another card of the same rarity
//        (N = Cfg_GlobalConfig friendCardChangeNum by rarity: 6 bronze / 3 silver / 1 gold). The offered copies are held.
//   1941 accept an offer (the accepter pays N of the wanted card at once and gets the offered ones)
//   1942 collect: completed offers pay the publisher, offers older than friendCardChangeTimeLimit hours are refunded. The 2.1
//        client never sends it (UICircleLayer.CheckUncollectedCard has no caller), so the server settles by itself and pushes
//        response1942 (settleSwaps: on accept, when the Circle opens, silently at login)
//   1943 {tweetId} withdraw my offer (refund)      1944 push: CoolDown counters (Player.cools at login)
//   1950 {status 1 post / 2 cancel, batteType, content} friendly-match challenge post (QeiCuo); 1951 accept one (starts the
//        friendly-match flow of friendbattle.ts); 1955 delete my waiting challenge
// Pushes: 1934 {cricleType, tweet} a new post (the poster's client only shows its own post through this), 1935 {cricleType, tweet}
//   an updated post (likes and comments are never updated locally). Posts are google.protobuf.Any of Protocol.Tweet / SwapInfo /
//   OfficeTweet (MomentModel.Moments.Parse checks Any.Is in that order).
// Official tab: one OfficeTweet per Cfg_OfficialCircle group (publisherId = 100000000 + row id; text, speaker and the official
// comments come from the config). Stored in <dataDir>/social/circle.json. Moderators remove posts/comments (admin.ts).
import { on, sessions, sessionOf } from './game.ts';
import { log } from './log.ts';
import protobuf from 'protobufjs';
import { root } from './proto.ts';
import { table, globalStr, globalInts } from './cfg.ts';
import { loadPlayer, savePlayer, addItem, type PlayerRecord } from './players.ts';
import { arenaOf, RANKED } from './arena.ts';
import { grant, frameOf } from './awards.ts';
import { careerEvent } from './career.ts';
import { pstatsOf } from './pstats.ts';
import { taskProgress } from './tasks.ts';
import { event } from './admin.ts';
import { battleEndHooks, playHooks, FRIENDLY_TYPES, activeBattle, type BattleEndInfo } from './battle.ts';
import { followingOf, fansOf } from './social.ts';
import { matchFromDuel } from './friendbattle.ts';
import { matchesStopped } from './maintenance.ts';
import { jsonStore, nowSec, cleanText, tooSoon } from './social_store.ts';
import { shownName } from './names.ts';
import { n, nextMidnight } from './util.ts';

/** "Share to guild" (Guild.lua): a battle post on the guild board, from a finished battle id or a fight already shared.
 * '' = posted; 'no_battle'; 'already_shared' (this player already put that battle on this guild's board). The caller saves p. */
export function shareBattleToGuild(p: PlayerRecord, gid: number, battleId: string, fight?: FightRec, text = ''): string {
  const uid = p.userId;
  const f = fight ? structuredClone(fight) : battleFight(battleId, uid);
  if (!f || !gid) return 'no_battle';
  if (db().tweets.some((t) => !t.removed && t.guild === gid && t.uid === uid && t.fight?.tvid === f.tvid)) return 'already_shared';
  const tw = newTweet(uid, BATTLE, text, { fight: f, guild: gid });
  for (const h of guildPostHooks) h(p);
  save();
  announce(tw);
  return '';
}

/** A replay dialog's "share to guild" (guild.ts 9137 kind 2): the player's next battle share (1931, sent by the game's share
 * window, which knows the battle id and takes a comment) goes on this guild's board instead, within 2 minutes; gid 0 cancels
 * (the window was closed without sharing). */
const redirects = new Map<number, { gid: number; until: number }>();
export function redirectBattleShare(uid: number, gid: number) {
  if (gid) redirects.set(uid, { gid, until: Date.now() + 120_000 }); else redirects.delete(uid);
}

export const FRIENDS = 0;
export const OFFICIAL = 1;
export const WORLD = 3;
export const MINE = 4;
const TEXT = 0;
const BATTLE = 1;
const DUEL = 3; // TweetType.QeiCuo
const SWAP = 4; // TweetType.SwqpCard

interface ReplyRec { id: string; t: number; uid: number; text: string; atId: number; atName: string }
interface LineupMember { rolecfgid: number; rolelv: number; equipId: number; equipLv: number; talentId: number; skin: number }
/** uid: the player, or for an AI opponent its Cfg_ArenaNPC id (as the Battle log does: the game then shows the NPC's portrait),
 * with `name` its English name. Battles kept before that have uid 0 for the AI. */
export interface Side { uid: number; lineup: LineupMember[]; items: number[]; name?: string; avatar?: string }
export interface FightRec { pub: Side; rev?: Side; winner: number; tvid: string; status: number; battleType: number }
/** num = publisher's cards (outItem), inNum = reviewer's cards (inItem); offers before mixed rarities had one num for both. */
interface SwapRec { outItem: number; inItem: number; num: number; inNum?: number; rarity: number; status: number; reviewerId: number; expired?: boolean }
const inNumOf = (s: SwapRec) => s.inNum ?? s.num;
interface TweetRec {
  id: string; type: number; uid: number; t: number; text: string; likes: number[]; replys: ReplyRec[]; nextReply: number;
  fight?: FightRec; swap?: SwapRec; removed?: boolean;
  /** a guild board post (guild.ts): only that guild's members see it, in the Circle's Guild tab */
  guild?: number;
  /** a shared lobby (lobbies.ts): its id. The post lives as long as the lobby. */
  lobby?: string;
}
interface BattleRec { t: number; type: number; winner: number; sides: Side[] }
interface CircleDb {
  nextId: number;
  tweets: TweetRec[];
  /** Likes and comments on Official posts (id "o<groupID>"). */
  official: Record<string, { likes: number[]; replys: ReplyRec[]; nextReply: number }>;
  /** Finished battles that can be shared (1931 type 1) or looked up (1938), kept BATTLE_DAYS. */
  battles: Record<string, BattleRec>;
  /** Per user and day: posts, duel posts, trade offers by rarity, accepted trades. */
  daily: Record<string, { day: string; posts: number; duels: number; offers: Record<string, number>; accepts: number }>;
  /** Completed trades per user (cardSwapCount). */
  swapCount: Record<string, number>;
  /** battles under way that came from a battle post (career "Circle" wins) */
  postBattles: string[];
}
const store = jsonStore<CircleDb>('circle', () => ({ nextId: 1, tweets: [], official: {}, battles: {}, daily: {}, swapCount: {}, postBattles: [] }));
const db = () => store.get();
const save = () => store.save();

const PAGE = 30;
const BATTLE_DAYS = 7;
const MAX_TEXT = () => n(globalStr('maxCharFriendGroupMoment')) || 240;
const MAX_REPLIES = () => n(globalStr('circleCommentsLimit')) || 100;
const MAX_TWEETS = () => n(globalStr('friendMomentListLimit')) * 10 || 5000; // kept server-wide (cfg: 500 per list)
const DAILY_POSTS = () => n(globalStr('friendMomentDailyMoodRestriction')) || 25;
const DAILY_DUELS = () => n(globalStr('friendMomentDailyConfrontationRestriction')) || 25;
const DUEL_SECS = () => Number(process.env.MT_POST_SECS) || n(globalStr('circleFriendlyMatchTime')) || 180;
/** A battle post stays this long after its poster's connection is gone (a short disconnect). */
const DUEL_AWAY_SECS = Number(process.env.MT_POST_AWAY_SECS) || 60;
/** Battle posts: Fair Decks, Duel Decks (the draft types have no pick phase for two friends). */
export const POST_TYPES = new Set([3, 10]);
const SWAP_HOURS = () => n(globalStr('friendCardChangeTimeLimit')) || 24;
const OFFICIAL_BASE = 100000000;

function today(uid: number) {
  const day = new Date().toISOString().slice(0, 10);
  const d = db().daily[uid];
  if (d?.day === day) return d;
  return (db().daily[uid] = { day, posts: 0, duels: 0, offers: {}, accepts: 0 });
}

// ------------------------------------------------------------------------------------------------ messages
const any = (type: string, body: Record<string, unknown>) => {
  const t = root.lookupType(`Protocol.${type}`);
  return { type_url: `type.googleapis.com/Protocol.${type}`, value: t.encode(t.fromObject(body)).finish() };
};
function who(uid: number) {
  const p = loadPlayer(uid);
  return { nickName: p ? shownName(p.userId, p.nickname, p) : '', avatar: p?.avatar ?? '', avatarStars: p ? arenaOf(p).stars ?? 0 : 0 };
}
const replyMsg = (r: ReplyRec) => {
  const w = who(r.uid);
  return { replyId: r.id, time: r.t, reviewerId: r.uid, reviewerContent: r.text, avatar: w.avatar, avatarStars: w.avatarStars,
    nickName: w.nickName, atId: r.atId, atNickName: r.atName };
};
const lineupMsg = (s?: Side) => (s?.lineup ?? []).map((m) => ({ ...m }));

function fightMsg(tw: Pick<TweetRec, 'id' | 't' | 'uid' | 'text' | 'likes' | 'replys' | 'type'>, f: FightRec) {
  const a = who(f.pub.uid);
  const b = f.rev?.name ? { nickName: f.rev.name, avatar: f.rev.avatar ?? '', avatarStars: 0 } : f.rev ? who(f.rev.uid) : { nickName: '', avatar: '', avatarStars: 0 };
  return {
    tweetId: tw.id, time: tw.t, avatar: a.avatar, avatarStars: a.avatarStars, nickName: a.nickName, publisherId: f.pub.uid,
    reviewerId: f.rev?.uid ?? 0, reviewerAvatar: b.avatar, reviewerAvatarStars: b.avatarStars, reviewerNickName: b.nickName,
    publisherLineup: lineupMsg(f.pub), publisherLineupItem: f.pub.items, reviewerLineup: lineupMsg(f.rev),
    reviewerLineupItem: f.rev?.items ?? [], status: f.status, winner: f.winner, tvid: f.tvid, content: tw.text,
    likes: tw.likes, replys: tw.replys.map(replyMsg), battleType: f.battleType, tweetType: tw.type,
  };
}

function swapMsg(tw: TweetRec) {
  const s = tw.swap!;
  const w = who(tw.uid);
  return {
    tweetId: tw.id, time: tw.t, avatar: w.avatar, avatarStars: w.avatarStars, nickName: w.nickName, status: s.status,
    publisherId: tw.uid, publisherItem: { itemid: s.outItem, itemnum: s.num, flashCard: 0 }, reviewerId: s.reviewerId,
    reviewerItem: { itemid: s.inItem, itemnum: inNumOf(s), flashCard: 0 }, reviewerNickName: s.reviewerId ? who(s.reviewerId).nickName : '',
    likes: tw.likes, replys: tw.replys.map(replyMsg), tweetType: SWAP,
  };
}

function tweetAny(tw: TweetRec) {
  if (tw.type === SWAP) return any('SwapInfo', swapMsg(tw));
  const w = who(tw.uid);
  const lobby = tw.lobby ? lobbyPostOf(tw.lobby) : null;
  if (lobby) {
    tw.text = lobby.name;
    tw.fight = { ...tw.fight!, battleType: 100 + lobby.mode, tvid: lobby.count };
  }
  return any('Tweet', {
    tweetId: tw.id, time: tw.t, publisherId: tw.uid, content: tw.text, avatar: w.avatar, avatarStars: w.avatarStars, nickName: w.nickName,
    likes: tw.likes, replys: tw.replys.map(replyMsg), tweetType: tw.type, ...(tw.fight ? { battleMsgs: fightMsg(tw, tw.fight) } : {}),
  });
}

// ------------------------------------------------------------------------------------------------ official posts
interface OfficialPost { id: string; groupID: number; rowId: number; time: number; sort: number }
let officialCache: OfficialPost[] | null = null;
function officialPosts(): OfficialPost[] {
  if (!officialCache) {
    const groups = new Map<number, Record<string, unknown>>();
    for (const r of Object.values(table('Cfg_OfficialCircle_Json'))) {
      if (n(r.display) !== 1) continue;
      const g = groups.get(n(r.groupID));
      if (!g || n(r.sort) < n(g.sort)) groups.set(n(r.groupID), r);
    }
    officialCache = [...groups.values()].map((r) => ({ id: `o${n(r.groupID)}`, groupID: n(r.groupID), rowId: n(r.id), time: n(r.startTime), sort: n(r.sort) }))
      .sort((a, b) => b.time - a.time || b.sort - a.sort);
  }
  const t = nowSec();
  return officialCache.filter((o) => o.time <= t);
}
const officialState = (id: string) => (db().official[id] ??= { likes: [], replys: [], nextReply: 1 });
function officialAny(o: OfficialPost) {
  const st = officialState(o.id);
  return any('OfficeTweet', { tweetId: o.id, time: o.time, publisherId: OFFICIAL_BASE + o.rowId, content: '', likes: st.likes,
    replys: st.replys.map(replyMsg) });
}

// ------------------------------------------------------------------------------------------------ feed
// Battle posts (type DUEL): status 1 waits for an opponent, 2 both choose their decks. The post is gone once it is cancelled, 10 minutes
// old, its battle started, or its poster left (offline, another battle, a seat at a lobby table). Posts from before 2026-12-25 stayed
// as result posts (status 4).
const waitingPost = (uid: number) => db().tweets.find((t) => t.type === DUEL && !t.lobby && t.uid === uid && !t.removed && t.fight!.status < 4);
/** Tells the poster's client about its waiting post (lobbies.ts, 9160). */
export const postHooks: ((uid: number) => void)[] = [];
export function postStateOf(uid: number) {
  const tw = waitingPost(uid);
  return tw ? { postId: tw.id, postSecs: Math.max(0, tw.t + DUEL_SECS() - nowSec()), postStatus: tw.fight!.status, postMode: tw.fight!.battleType } : null;
}
const pairing = new Set<string>(); // posts whose two players choose their decks right now
/** Ends the player's battle post (by default only a waiting one: during the deck choice the match decides). */
export function dropPost(uid: number, any = false) {
  const tw = waitingPost(uid);
  if (!tw || (!any && tw.fight!.status !== 1)) return;
  removeTweet(tw.id);
  for (const h of postHooks) h(uid);
}
const awaySince = new Map<string, number>();
function expire() {
  const t = nowSec();
  for (const tw of db().tweets) {
    if (tw.type !== DUEL || tw.lobby || tw.removed || tw.fight!.status >= 4 || pairing.has(tw.id)) continue;
    if (sessionOf(tw.uid)) awaySince.delete(tw.id); else if (!awaySince.has(tw.id)) awaySince.set(tw.id, t);
    // status 2 / 3 without a match under way: the server restarted meanwhile
    if (tw.fight!.status > 1 || tw.t + DUEL_SECS() <= t || t - (awaySince.get(tw.id) ?? t) >= DUEL_AWAY_SECS) {
      awaySince.delete(tw.id);
      dropPost(tw.uid, true);
    }
  }
}
const visible = (tw: TweetRec) => !tw.removed && !(tw.lobby && !lobbyPostOf(tw.lobby)) && !(tw.type === SWAP && (tw.swap!.status !== 0 || tw.swap!.expired
  || tw.t + SWAP_HOURS() * 3600 < nowSec()));

// Shared lobbies (lobbies.ts): a DUEL post with battle type 100 + the lobby's mode, the lobby's name as text and "players/max" as tvid;
// the client draws it with a Join button (Revival/LobbyPost.cs).
let lobbyPostOf: (lobbyId: string) => { name: string; mode: number; count: string } | null = () => null;
let lobbyPostGone: (lobbyId: string) => void = () => {};
export function setLobbyLookup(f: typeof lobbyPostOf, gone: typeof lobbyPostGone) { lobbyPostOf = f; lobbyPostGone = gone; }
/** Shares a lobby; returns the post's id. */
export function postLobby(uid: number, lobby: string): string {
  const tw = newTweet(uid, DUEL, '', { lobby, fight: { pub: { uid, items: [], lineup: [] }, winner: 0, tvid: '', status: 1, battleType: 100 } });
  save();
  announce(tw);
  return tw.id;
}
/** The lobby's name, mode or number of players changed. */
export function updateLobbyPost(id: string) {
  const tw = findTweet(id);
  if (tw) update(tw, WORLD);
}

// Guild board: the Circle's Guild tab (Guild.lua) switches the player's "guild view" on and shows the World view, whose requests
// (1933 World) then get the guild's posts; a post made in the guild view (1931) is a guild post. Guild posts stay out of World and
// Following. guild.ts sets the lookup (no import cycle) and the switch.
const guildView = new Map<number, boolean>();
let guildIdOf: (uid: number) => number = () => 0;
export function setCircleGuildLookup(f: (uid: number) => number) { guildIdOf = f; }
export function setGuildView(uid: number, on: boolean) { if (on) guildView.set(uid, true); else guildView.delete(uid); }
const inGuildView = (uid: number) => guildView.get(uid) === true && guildIdOf(uid) > 0;
/** Guild board posts made by a player (guild task "post on the guild board"). They get the caller's record, which the caller saves: one
 *  that loaded and saved its own copy was overwritten by the caller's older one (live report 2026-12-07). */
export const guildPostHooks: ((p: PlayerRecord) => void)[] = [];

// Filter of the Circle feeds (revival-only message 9150 {filter} -> {filter}; the port's UICircleLayer filter button, sent when the Circle
// opens and on every change): 0 everything, 1 posts (text, lineups, challenges), 2 replays, 3 card trades. Kept per session, as the guild view.
protobuf.parse('syntax = "proto3"; package Protocol; message request9150 { int32 filter = 1; } message response9150 { int32 filter = 1; }', root, { keepCase: true });
root.resolveAll();
const circleFilter = new Map<number, number>();
const KIND = (t: TweetRec) => (t.type === BATTLE ? 2 : t.type === SWAP ? 3 : 1);
const shows = (uid: number, t: TweetRec) => { const f = circleFilter.get(uid) ?? 0; return !f || KIND(t) === f; };

export function feed(uid: number, circle: number): TweetRec[] {
  return feedAll(uid, circle).filter((t) => shows(uid, t));
}
function feedAll(uid: number, circle: number): TweetRec[] {
  expire();
  const gid = guildIdOf(uid);
  if (circle === WORLD && inGuildView(uid)) {
    return db().tweets.filter(visible).filter((t) => t.guild === gid).sort((a, b) => b.t - a.t);
  }
  const all = db().tweets.filter(visible).filter((t) => !t.guild || (circle === MINE && t.uid === uid));
  let list: TweetRec[] = [];
  if (circle === WORLD) list = all;
  else if (circle === MINE) list = all.filter((t) => t.uid === uid);
  else if (circle === FRIENDS) {
    const ids = new Set([uid, ...followingOf(uid)]);
    list = all.filter((t) => ids.has(t.uid));
  }
  return list.sort((a, b) => b.t - a.t);
}

const findTweet = (id: string) => db().tweets.find((t) => t.id === String(id) && !t.removed);

/** A new post: the poster sees it through 1934 (inserted into the given circle, Mine and World); followers get a badge. */
function announce(tw: TweetRec) {
  if (tw.guild) { // a guild post: the poster sees it in the guild view (World; the client adds it to World and Mine either way)
    if (shows(tw.uid, tw)) sessionOf(tw.uid)?.send(1934, { cricleType: MINE, tweet: tweetAny(tw) });
    return;
  }
  const body = { cricleType: FRIENDS, tweet: tweetAny(tw) };
  for (const u of [tw.uid, ...fansOf(tw.uid)]) if (shows(u, tw)) sessionOf(u)?.send(1934, body);
}
/** An updated post: everyone online gets 1935 (the client only replaces a post it has loaded). */
function update(tw: TweetRec | OfficialPost, circle: number) {
  const body = { cricleType: circle, tweet: 'groupID' in tw ? officialAny(tw) : tweetAny(tw) };
  const guild = 'guild' in tw ? tw.guild : undefined; // a guild post only goes to its guild's members
  for (const s of sessions) {
    if (!s.userId || (guild && guildIdOf(s.userId) !== guild)) continue;
    for (const c of new Set([circle, WORLD, FRIENDS, MINE])) s.send(1935, { ...body, cricleType: c });
  }
}

function newTweet(uid: number, type: number, text: string, extra: Partial<TweetRec> = {}): TweetRec {
  const tw: TweetRec = { id: String(db().nextId++), type, uid, t: nowSec(), text, likes: [], replys: [], nextReply: 1, ...extra };
  db().tweets.push(tw);
  if (db().tweets.length > MAX_TWEETS()) db().tweets.splice(0, db().tweets.length - MAX_TWEETS());
  return tw;
}

/** Chronicles / pass tasks: Circle posts (Cfg_Task conType 11 "make a Circle post", 41 "post a status update"). */
function countPost(p: PlayerRecord, status: boolean) {
  careerEvent(p, 11);
  if (status) careerEvent(p, 41);
  taskProgress(p, 11, 1, { status });
}

// ------------------------------------------------------------------------------------------------ battles
function sideOf(uid: number, team: BattleEndInfo['teams'][number]['team'], avatar = ''): Side {
  const ai = !uid && team.isNPC ? { uid: Number(team.teamid) || 0, name: String(table('Cfg_Language_Json')[team.nickname]?.en ?? team.nickname) } : null;
  // an AI side without its avatar shows the viewer's own portrait in the replay dialog
  return { uid: ai?.uid ?? uid, ...(ai ? { name: ai.name, avatar } : {}), items: [], lineup: team.cells.map((c) => ({ rolecfgid: c.heroId, rolelv: c.lv,
    equipId: c.initItems[0] ?? 0, equipLv: (c as unknown as { equipLv?: number }).equipLv ?? 1, talentId: c.talent ?? 0, skin: c.skin })) };
}
function onBattleEnd(info: BattleEndInfo) {
  const humans = info.teams.filter((t) => t.userId);
  if (!humans.length) return;
  const t = nowSec();
  const sides = info.teams.map((x) => sideOf(x.userId, x.team, x.avatar));
  // the AI won: its NPC id (winner 0 with an NPC uid on the other side would read as nobody's win)
  const aiWin = info.winnerId ? 0 : info.teams.findIndex((x) => !x.userId && String(x.team.teamid) === info.winnerTeam);
  // a Ranked battle is stored as RANKED (7), as in the battle log; the client's texts for it say Ranked (common_battleType_peak)
  db().battles[info.battleId] = { t, type: info.ranked ? RANKED : info.battleType, winner: info.winnerId || (aiWin >= 0 ? sides[aiWin].uid : 0), sides };
  for (const [id, b] of Object.entries(db().battles)) if (b.t < t - BATTLE_DAYS * 86400) delete db().battles[id];
  // a battle that came from a battle post (the post itself is gone since its start)
  const fromPost = db().postBattles.indexOf(info.battleId);
  if (fromPost >= 0) {
    db().postBattles.splice(fromPost, 1);
    noteCircleWin(info.winnerId);
  }
  save();
}
/** Profile > Career, Circle: likes and replies received on the player's posts, card trades done, likes the player gave. */
export function circleStatsOf(uid: number) {
  let likes = 0, replys = 0, given = 0;
  for (const tw of db().tweets) {
    if (tw.removed) continue;
    if (tw.uid === uid) {
      likes += tw.likes.filter((x) => x !== uid).length;
      replys += tw.replys.filter((x) => x.uid !== uid).length;
    }
    if (tw.likes.includes(uid)) given++;
  }
  for (const o of Object.values(db().official)) if (o.likes.includes(uid)) given++;
  return { likes, replys, swaps: db().swapCount[uid] ?? 0, given };
}

/** Profile > Career: a Circle challenge (friendly match started from a post) was won. */
function noteCircleWin(winnerId: number) {
  const p = winnerId ? loadPlayer(winnerId) : null;
  if (!p) return;
  pstatsOf(p).tweetWin++;
  savePlayer(p);
}

function battleFight(battleId: string, me: number): FightRec | null {
  const b = db().battles[battleId];
  const mine = b?.sides.find((s) => s.uid === me);
  if (!b || !mine) return null;
  const other = b.sides.find((s) => s !== mine);
  return { pub: mine, rev: other, winner: b.winner, tvid: battleId, status: 4, battleType: b.type };
}

// ------------------------------------------------------------------------------------------------ card trades
const SWAP_KEYS = ['friendCopperCardExchangeCount', 'friendSilverCardExchangeCount', 'friendGoldCardExchangeCount'];
/** Rarity of a card item (Cfg_Item type 3 hero card / 5 gear card): 1 bronze, 2 silver, 3 gold; 0 = not tradable. */
function rarityOf(itemId: number): number {
  const it = table('Cfg_Item_Json')[itemId];
  if (!it) return 0;
  if (n(it.itemType) === 3) {
    const h = table('Cfg_Hero_Json')[n(it.para1)];
    return h && n(h.active) === 1 ? n(h.rare) : 0;
  }
  if (n(it.itemType) === 5) return n(table('Cfg_Equip_Json')[n(it.para1)]?.rare);
  return 0;
}
const swapNum = (rarity: number) => globalInts('friendCardChangeNum')[rarity - 1] || [6, 3, 1][rarity - 1] || 1;
const have = (p: PlayerRecord, itemId: number) => p.items.find((i) => i.itemid === itemId)?.itemnum ?? 0;
const openOffers = (uid: number) => db().tweets.filter((t) => t.type === SWAP && t.uid === uid && !t.removed && t.swap!.status === 0 && !t.swap!.expired
  && t.t + SWAP_HOURS() * 3600 >= nowSec());

/** Player.cools / response1944: Card_Swap_Limit = my open offer (limit 1), per-rarity offers today (cfg limits). */
const acceptLimit = () => n(globalStr('friendCardChangeReceiveLimit')) || 2;
const acceptCool = (uid: number) => ({ hour: 0, what: 'Card_Accept_Limit', count: today(uid).accepts >= acceptLimit() ? 1 : 0, nextTime: nextMidnight() });
/** Cfg_Language text of the error dialog (content/cfg_patches): today's trades are used up. */
const ERR_TRADE_LIMIT = 160498;
export function coolsMsg(uid: number) {
  const d = today(uid);
  return [
    { hour: 0, what: 'Card_Swap_Limit', count: openOffers(uid).length, nextTime: nextMidnight() },
    ...SWAP_KEYS.map((what, i) => ({ hour: 0, what, count: d.offers[i + 1] ?? 0, nextTime: nextMidnight() })),
    acceptCool(uid), // the port's own: no more trades to accept today (2.1 knows one limit for offering and accepting)
  ];
}
/** Player.swaps: my offers (status 0 open, 1 done but not collected, 2 collected) for the trade panel. */
export function swapsMsg(uid: number) {
  return db().tweets.filter((t) => t.type === SWAP && t.uid === uid && !t.removed).slice(-20).map(swapMsg);
}
/** Player.duels: my waiting Circle challenge, if any. */
export function duelsMsg(uid: number) {
  expire();
  return db().tweets.filter((t) => t.type === DUEL && !t.lobby && t.uid === uid && !t.removed && t.fight!.status < 4).map((t) => fightMsg(t, t.fight!));
}
/** Player.tweets: not needed by the 2.1 client (the feed is paged with 1933). */

/** A card trade's bag change; the item keeps its frame on the client (awards.ts frameOf). */
const bagMsg = (p: PlayerRecord, itemId: number, num: number, total: number) => ({
  originAward: { bagitem: { itemid: itemId, itemnum: num, flashCard: 0 } },
  realAward: { bagitem: { itemid: itemId, itemnum: total, flashCard: frameOf(p, itemId) } },
});

// ------------------------------------------------------------------------------------------------ moderation (admin.ts)
export function listTweets(userId?: number) {
  return db().tweets.filter((t) => !t.removed && (!userId || t.uid === userId)).slice(-300).reverse()
    .map((t) => ({ id: t.id, type: t.type, userId: t.uid, nickname: who(t.uid).nickName, time: t.t, text: t.text, likes: t.likes.length,
      replys: t.replys.map((r) => ({ id: r.id, userId: r.uid, nickname: who(r.uid).nickName, time: r.t, text: r.text })) }));
}
export function removeTweet(id: string): boolean {
  const tw = findTweet(id);
  if (!tw) return false;
  if (tw.type === SWAP && tw.swap!.status === 0) refundOffer(tw);
  tw.removed = true;
  if (tw.lobby) lobbyPostGone(tw.lobby); // also when its poster or a moderator deleted it
  save();
  for (const s of sessions) if (s.userId) for (const c of [FRIENDS, WORLD, MINE]) s.send(1936, { cricleType: c, tweetId: tw.id });
  return true;
}
export function removeReply(tweetId: string, replyId: string): boolean {
  const tw = findTweet(tweetId);
  const st = tw ?? (String(tweetId).startsWith('o') ? db().official[tweetId] : undefined);
  const i = st?.replys.findIndex((r) => r.id === String(replyId)) ?? -1;
  if (!st || i < 0) return false;
  st.replys.splice(i, 1);
  save();
  for (const s of sessions) if (s.userId) for (const c of [FRIENDS, WORLD, MINE, OFFICIAL]) s.send(1937, { tweetId, replyId, cricleType: c });
  return true;
}

function refundOffer(tw: TweetRec) {
  const p = loadPlayer(tw.uid);
  const s = tw.swap!;
  s.status = 2;
  s.expired = true;
  if (!p) return [];
  const msgs = grant(p, [{ itemId: s.outItem, num: s.num }], 0, true);
  savePlayer(p);
  return msgs;
}

/** Pays the publisher for completed offers and refunds expired ones (what 1942 "collect" did). Returns the response1942 body;
 *  saves the player and the Circle. Live report 2026-12-05: the 2.1 client never sends 1942, so posters were never paid. */
function settleSwaps(p: PlayerRecord) {
  const ids: string[] = [];
  const items: Record<string, unknown>[] = [];
  const refunds: Record<string, unknown>[] = [];
  for (const tw of db().tweets.filter((t) => t.type === SWAP && t.uid === p.userId && !t.removed)) {
    const sw = tw.swap!;
    if (sw.status === 1) {
      items.push(...grant(p, [{ itemId: sw.inItem, num: inNumOf(sw) }], 0, true));
      sw.status = 2;
      db().swapCount[p.userId] = (db().swapCount[p.userId] ?? 0) + 1;
      ids.push(tw.id);
    } else if (sw.status === 0 && !sw.expired && tw.t + SWAP_HOURS() * 3600 < nowSec()) {
      refunds.push(...grant(p, [{ itemId: sw.outItem, num: sw.num }], 0, true));
      sw.status = 2;
      sw.expired = true;
      ids.push(tw.id);
    }
  }
  if (ids.length) {
    savePlayer(p);
    save();
    event('trade-settled', p.userId, { tweetIds: ids });
  }
  return { items, tweetId: ids.join(';'), cardSwapCount: db().swapCount[p.userId] ?? 0, notChangedItems: refunds };
}
/** Settles an online player's trades and pushes the result (award popups) unless they are in a battle: then it waits for the
 *  Circle or the next login. */
function settleAndPush(uid: number) {
  const s = sessionOf(uid);
  if (!s || activeBattle(uid)) return;
  const p = loadPlayer(uid);
  if (!p) return;
  const body = settleSwaps(p);
  if (body.tweetId) s.send(1942, body);
}
/** Login: settled into the save before the Player message is built (bag and Player.swaps already show the result). */
export function settleSwapsAtLogin(p: PlayerRecord) {
  settleSwaps(p);
}

// ------------------------------------------------------------------------------------------------ handlers
/** Today's offer counts from the posts themselves: an offer posted today counts unless it was cancelled (removed with
 *  status 2; expiry only comes after friendCardChangeTimeLimit hours, so a same-day removal is a cancel or a moderator).
 *  Cancels before the 1943 fix (2026-12-06) never gave the day's slot back, so those players got errcode 2 until midnight. */
export function recountTodayOffers(): number {
  const day = new Date().toISOString().slice(0, 10);
  let fixed = 0;
  for (const [uid, d] of Object.entries(db().daily)) {
    if (d.day !== day) continue;
    const counts: Record<string, number> = {};
    for (const tw of db().tweets) {
      if (tw.type !== SWAP || String(tw.uid) !== uid || new Date(tw.t * 1000).toISOString().slice(0, 10) !== day) continue;
      if (tw.removed && tw.swap!.status === 2) continue;
      counts[tw.swap!.rarity] = (counts[tw.swap!.rarity] ?? 0) + 1;
    }
    for (const r of Object.keys(d.offers)) {
      if ((d.offers[r] ?? 0) > (counts[r] ?? 0)) { d.offers[r] = counts[r] ?? 0; fixed++; }
    }
  }
  if (fixed) save();
  return fixed;
}

export function registerCircle() {
  battleEndHooks.push(onBattleEnd);
  playHooks.push((uid) => dropPost(uid));
  setInterval(expire, 5000).unref();
  const fixed = recountTodayOffers();
  if (fixed) log.info(`circle: ${fixed} daily trade-offer count(s) given back (offers cancelled before the 1943 fix)`);

  on(9150, (s, req, hdr) => {
    const f = Math.max(0, Math.min(3, n((req as { filter?: number }).filter)));
    if (f) circleFilter.set(s.userId, f); else circleFilter.delete(s.userId);
    s.send(9150, { filter: f }, { uid: hdr.uid });
  });
  on(1933, (s, req, hdr) => {
    const r = req as { page?: number; cricleType?: number };
    if (!n(r.page)) settleAndPush(s.userId); // the Circle opens: finished or expired offers of mine (what 1942 was for)
    const page = Math.max(0, n(r.page));
    const circle = n(r.cricleType);
    if (circle === OFFICIAL) {
      const all = officialPosts();
      return s.send(1933, { page, count: all.length, cricleType: circle, tweets: all.slice(page * PAGE, page * PAGE + PAGE).map(officialAny) }, { uid: hdr.uid });
    }
    const list = feed(s.userId, circle);
    s.send(1933, { page, count: list.length, cricleType: circle, tweets: list.slice(page * PAGE, page * PAGE + PAGE).map(tweetAny) }, { uid: hdr.uid });
  });

  on(1931, (s, req, hdr) => {
    const r = req as { tweet?: string; tweetType?: number; battleId?: string; rightId?: number };
    const type = n(r.tweetType);
    const text = cleanText(r.tweet, MAX_TEXT());
    const p = loadPlayer(s.userId);
    const fail = (code = 1) => s.send(1931, {}, { uid: hdr.uid, errcode: code });
    if (!p || (type !== TEXT && type !== BATTLE) || (type === TEXT && !text)) return fail();
    const rd = redirects.get(s.userId);
    if (rd) {
      redirects.delete(s.userId);
      if (type === BATTLE && rd.until >= Date.now()) { // to the guild board (no Circle post, no daily post count)
        const err = shareBattleToGuild(p, rd.gid, String(r.battleId ?? ''), undefined, text);
        // no 1931 reply on failure: an errcode makes the game show "Error code N" (2.1 has no error code texts); Guild.lua's toast
        // says why and the share window stays open to close
        if (err) { s.send(9137, { err }); return; }
        savePlayer(p);
        return s.send(1931, {}, { uid: hdr.uid });
      }
    }
    if (today(s.userId).posts >= DAILY_POSTS() || tooSoon(s.userId, 'post', 10_000)) return fail(2);
    let fight: FightRec | undefined;
    if (type === BATTLE) {
      fight = battleFight(String(r.battleId ?? ''), s.userId) ?? undefined;
      if (!fight) return fail(3);
    }
    today(s.userId).posts++;
    const gid = inGuildView(s.userId) ? guildIdOf(s.userId) : 0;
    const tw = newTweet(s.userId, type, text, { ...(fight ? { fight } : {}), ...(gid ? { guild: gid } : {}) });
    if (gid) for (const h of guildPostHooks) h(p);
    countPost(p, type === TEXT);
    if (type === BATTLE) taskProgress(p, 25, 1); // share N battle replays
    savePlayer(p);
    save();
    event('circle-post', s.userId, { tweetId: tw.id, kind: type, text });
    s.send(1931, {}, { uid: hdr.uid });
    announce(tw);
  });

  on(1932, (s, req, hdr) => {
    const r = req as { tweetId?: string; content?: string; atId?: number; atNickName?: string; cricleType?: number };
    const id = String(r.tweetId ?? '');
    const text = cleanText(r.content, MAX_TEXT());
    const official = officialPosts().find((o) => o.id === id);
    const tw = official ? null : findTweet(id);
    const st = official ? officialState(id) : tw;
    const circle = n(r.cricleType);
    if (!st || !text || tooSoon(s.userId, 'reply', 3000)) return s.send(1932, { tweetId: id, circleType: circle }, { uid: hdr.uid, errcode: 1 });
    if (st.replys.length >= MAX_REPLIES()) st.replys.shift();
    const atId = n(r.atId);
    const reply: ReplyRec = { id: String(st.nextReply++), t: nowSec(), uid: s.userId, text, atId,
      atName: atId ? shownName(atId, loadPlayer(atId)?.nickname) : '' };
    st.replys.push(reply);
    save();
    event('circle-comment', s.userId, { tweetId: id, replyId: reply.id, text });
    // response first: OnRsp1932 fires AddMomentReplyEvent, which redraws the post from the loaded data; the 1935 after it
    // brings the new comment (the other order showed it only after a reload, seen in the emulator)
    s.send(1932, { tweetId: id, circleType: circle }, { uid: hdr.uid });
    update(official ?? tw!, circle);
  });

  on(1939, (s, req, hdr) => {
    const r = req as { userId?: number; tweetId?: string; cricleType?: number };
    const id = String(r.tweetId ?? '');
    const official = officialPosts().find((o) => o.id === id);
    const st = official ? officialState(id) : findTweet(id);
    const circle = n(r.cricleType);
    if (!st) return s.send(1939, { userId: n(r.userId), tweetId: id, cricleType: circle }, { uid: hdr.uid, errcode: 1 });
    const fresh = !st.likes.includes(s.userId);
    if (fresh) {
      st.likes.push(s.userId);
      save();
      // "Give N likes" / "Like N posts in the Official Circle" (conType 24): every like counts, on any post (it counted only official
      // posts, so the pass task "Give 1 like" never moved for likes on players' posts)
      const me = loadPlayer(s.userId);
      if (me) { taskProgress(me, 24, 1); savePlayer(me); }
    }
    s.send(1939, { userId: n(r.userId), tweetId: id, cricleType: circle }, { uid: hdr.uid });
    if (fresh) update(official ?? (st as TweetRec), circle);
  });

  on(1936, (s, req, hdr) => {
    const r = req as { tweetId?: string; cricleType?: number };
    const tw = findTweet(String(r.tweetId ?? ''));
    if (!tw || tw.uid !== s.userId) return s.send(1936, { cricleType: n(r.cricleType), tweetId: String(r.tweetId ?? '') }, { uid: hdr.uid, errcode: 1 });
    if (tw.lobby) return void removeTweet(tw.id);
    if (tw.type === SWAP && tw.swap!.status === 0) refundOffer(tw);
    tw.removed = true;
    save();
    s.send(1936, { cricleType: n(r.cricleType), tweetId: tw.id }, { uid: hdr.uid });
  });

  on(1937, (s, req, hdr) => {
    const r = req as { tweetId?: string; replyId?: string; cricleType?: number };
    const id = String(r.tweetId ?? '');
    const tw = findTweet(id);
    const st = tw ?? (officialPosts().some((o) => o.id === id) ? officialState(id) : undefined);
    const i = st?.replys.findIndex((x) => x.id === String(r.replyId ?? '')) ?? -1;
    const mayDelete = !!st && i >= 0 && (st.replys[i].uid === s.userId || tw?.uid === s.userId);
    if (!mayDelete) return s.send(1937, { tweetId: id, replyId: String(r.replyId ?? ''), cricleType: n(r.cricleType) }, { uid: hdr.uid, errcode: 1 });
    st!.replys.splice(i, 1);
    save();
    s.send(1937, { tweetId: id, replyId: String(r.replyId ?? ''), cricleType: n(r.cricleType) }, { uid: hdr.uid });
  });

  on(1938, (s, req, hdr) => {
    const r = req as { userId?: number; battleId?: string };
    const tvid = String(r.battleId ?? '');
    const tw = db().tweets.find((t) => t.fight?.tvid === tvid && !t.removed);
    const f = tw?.fight ?? battleFight(tvid, n(r.userId));
    if (!f) return s.send(1938, {}, { uid: hdr.uid, errcode: 1 });
    s.send(1938, { fightInfo: fightMsg(tw ?? { id: '', t: db().battles[tvid]?.t ?? 0, uid: f.pub.uid, text: '', likes: [], replys: [], type: BATTLE }, f) }, { uid: hdr.uid });
  });

  // ---------------------------------------------------------------- trades
  on(1940, (s, req, hdr) => {
    const r = req as { swapOutItemId?: number; swapInItemId?: number };
    const out = n(r.swapOutItemId);
    const inn = n(r.swapInItemId);
    const p = loadPlayer(s.userId);
    const rarity = rarityOf(out);
    const fail = (code = 1) => s.send(1940, { items: [] }, { uid: hdr.uid, errcode: code });
    // Rarities may differ: "the exchange rate for Gold, Silver and Bronze is 1:3:6" (trade rules), so each side gives
    // friendCardChangeNum of its own rarity (1 Gold for 3 Silver). The daily offer limit counts the offered card's rarity.
    if (!p || !rarity || out === inn || !rarityOf(inn)) return fail();
    const num = swapNum(rarity);
    const inNum = swapNum(rarityOf(inn));
    const d = today(s.userId);
    const limit = n(globalStr(SWAP_KEYS[rarity - 1])) || 1;
    if (openOffers(s.userId).length >= (n(globalStr('friendCardChangeSendLimit')) || 1) || (d.offers[rarity] ?? 0) >= limit) return fail(ERR_TRADE_LIMIT);
    if (have(p, out) < num) return fail(3);
    const left = addItem(p, out, -num);
    savePlayer(p);
    d.offers[rarity] = (d.offers[rarity] ?? 0) + 1;
    const tw = newTweet(s.userId, SWAP, '', { swap: { outItem: out, inItem: inn, num, inNum, rarity, status: 0, reviewerId: 0 } });
    save();
    event('trade-offer', s.userId, { tweetId: tw.id, out, in: inn, num, inNum });
    s.send(1940, { items: [bagMsg(p, out, num, left)], info: swapMsg(tw) }, { uid: hdr.uid });
    announce(tw);
    s.send(1944, { swapCool: coolsMsg(s.userId)[0] });
    for (const c of coolsMsg(s.userId).slice(1)) s.send(1944, { swapCool: c });
  });

  on(1941, (s, req, hdr) => {
    const r = req as { tweetId?: string };
    const tw = findTweet(String(r.tweetId ?? ''));
    const p = loadPlayer(s.userId);
    const fail = (code = 1) => s.send(1941, { items1: [], items2: [], cardSwapCount: db().swapCount[s.userId] ?? 0, tweetId: String(r.tweetId ?? '') }, { uid: hdr.uid, errcode: code });
    if (!p || !tw || tw.type !== SWAP || !visible(tw) || tw.uid === s.userId) return fail();
    const sw = tw.swap!;
    const d = today(s.userId);
    if (d.accepts >= acceptLimit()) return fail(ERR_TRADE_LIMIT);
    if (have(p, sw.inItem) < inNumOf(sw)) return fail(3);
    // the client only enables "Trade" when the offered card is already in the accepter's bag (UIFriendGroupCardExchangeItem
    // .UIUpdateOnce: ItemModel.GetItem(publisherItem) != null): only cards the player has unlocked can be received
    if (!p.items.some((i) => i.itemid === sw.outItem)) return fail(4);
    const left = addItem(p, sw.inItem, -inNumOf(sw));
    const got = grant(p, [{ itemId: sw.outItem, num: sw.num }], 0, true);
    taskProgress(p, 16, 1); // trade cards in the Circle N times: the accepter ...
    const poster = loadPlayer(tw.uid); // ... and the player whose offer it was
    if (poster) { taskProgress(poster, 16, 1); savePlayer(poster); }
    savePlayer(p);
    d.accepts++;
    sw.status = 1;
    sw.reviewerId = s.userId;
    db().swapCount[s.userId] = (db().swapCount[s.userId] ?? 0) + 1;
    save();
    event('trade', s.userId, { tweetId: tw.id, from: tw.uid, gave: sw.inItem, got: sw.outItem, num: sw.num, inNum: inNumOf(sw) });
    s.send(1941, { items1: [bagMsg(p, sw.inItem, inNumOf(sw), left), ...got], items2: got, cardSwapCount: db().swapCount[s.userId], tweetId: tw.id }, { uid: hdr.uid });
    s.send(1944, { swapCool: acceptCool(s.userId) });
    // the publisher collects with 1942 (sent when the Circle opens); an open Circle also sees the finished trade now
    sessionOf(tw.uid)?.send(1935, { cricleType: MINE, tweet: tweetAny(tw) });
    for (const x of sessions) if (x.userId && x.userId !== tw.uid) x.send(1936, { cricleType: WORLD, tweetId: tw.id });
    settleAndPush(tw.uid); // the publisher is paid now (the client never collects by itself)
  });

  on(1942, (s, _req, hdr) => {
    const p = loadPlayer(s.userId);
    if (!p) return s.send(1942, {}, { uid: hdr.uid, errcode: 1 });
    s.send(1942, settleSwaps(p), { uid: hdr.uid });
  });

  on(1943, (s, req, hdr) => {
    const id = String((req as { tweetId?: string }).tweetId ?? '');
    const tw = findTweet(id);
    if (!tw || tw.type !== SWAP || tw.uid !== s.userId || tw.swap!.status !== 0) return s.send(1943, { tweetId: id, items: [] }, { uid: hdr.uid, errcode: 1 });
    const items = refundOffer(tw);
    tw.removed = true;
    // A cancelled offer gives back today's slot for its rarity (1 per day each): without this, cancelling and posting again failed
    // with errcode 2 until midnight (live report 2026-12-06).
    const d = today(s.userId);
    const rarity = tw.swap!.rarity;
    if (new Date(tw.t * 1000).toISOString().slice(0, 10) === d.day && (d.offers[rarity] ?? 0) > 0) d.offers[rarity]--;
    save();
    s.send(1943, { tweetId: id, items }, { uid: hdr.uid });
    for (const c of coolsMsg(s.userId)) s.send(1944, { swapCool: c });
  });

  // ---------------------------------------------------------------- Circle challenges (friendly-match posts)
  on(1950, (s, req, hdr) => {
    const r = req as { status?: number; tweetId?: string; batteType?: number; content?: string };
    const p = loadPlayer(s.userId);
    // errcode = the Cfg_Language text of the notice
    const fail = (errcode = 1) => s.send(1950, { status: n(r.status), time: 0, tweetId: '' }, { uid: hdr.uid, errcode });
    if (!p) return fail();
    if (n(r.status) === 2) {
      dropPost(s.userId);
      return s.send(1950, { status: 2, time: 0, tweetId: String(r.tweetId ?? '') }, { uid: hdr.uid });
    }
    const bt = n(r.batteType) || 3;
    expire();
    if (matchesStopped()) return fail(160520);
    if (!POST_TYPES.has(bt) || activeBattle(s.userId)) return fail();
    if (today(s.userId).duels >= DAILY_DUELS()) return fail(160523);
    if (duelsMsg(s.userId).length || tooSoon(s.userId, 'duel', 5000)) return fail(160524);
    today(s.userId).duels++;
    const lineup = p.lineups.find((l) => l.used === 1 && l.itype === 1) ?? p.lineups[0];
    const side: Side = { uid: s.userId, items: lineup?.itemsid ?? [], lineup: (lineup?.members ?? []).map((m) => {
      const role = p.roles.find((x) => x.roleuid === m.roleuid);
      return { rolecfgid: role?.rolecfgid ?? 0, rolelv: role?.rolelv ?? 1, equipId: m.equipId, equipLv: p.equips.find((e) => e.equipId === m.equipId)?.equipLv ?? 1,
        talentId: m.talentId, skin: role?.skin ?? 0 };
    }) };
    const tw = newTweet(s.userId, DUEL, cleanText(r.content, MAX_TEXT()), { fight: { pub: side, winner: 0, tvid: '', status: 1, battleType: bt } });
    save();
    s.send(1950, { status: 1, time: tw.t + DUEL_SECS(), tweetId: tw.id }, { uid: hdr.uid });
    announce(tw);
    for (const h of postHooks) h(s.userId);
  });

  on(1951, (s, req, hdr) => {
    const id = String((req as { tweetId?: string }).tweetId ?? '');
    expire();
    const tw = findTweet(id);
    const f = tw?.fight;
    if (!tw || tw.type !== DUEL || tw.lobby || !f || f.status !== 1 || tw.uid === s.userId || !sessionOf(tw.uid)) {
      return s.send(1951, { tweetId: id }, { uid: hdr.uid, errcode: 160521 });
    }
    if (matchesStopped()) return s.send(1951, { tweetId: id }, { uid: hdr.uid, errcode: 160520 });
    const publisher = tw.uid;
    const ok = matchFromDuel(publisher, s.userId, f.battleType, (battleId, by) => {
      pairing.delete(id);
      if (battleId) {
        db().postBattles.push(battleId);
        db().postBattles.splice(0, Math.max(0, db().postBattles.length - 200));
      }
      if (battleId !== null || by.includes(publisher)) return dropPost(publisher, true);
      f.status = 1; // the other one backed out: the post waits again
      f.rev = undefined;
      save();
      update(tw, WORLD);
      expire();
      for (const h of postHooks) h(publisher);
    });
    if (!ok) return s.send(1951, { tweetId: id }, { uid: hdr.uid, errcode: 160522 });
    pairing.add(id);
    dropPost(s.userId); // the accepter's own waiting post
    f.status = 2;
    f.rev = { uid: s.userId, lineup: [], items: [] };
    save();
    s.send(1951, { tweetId: id }, { uid: hdr.uid });
    update(tw, WORLD);
    for (const h of postHooks) h(publisher);
  });

  on(1955, (s, req, hdr) => {
    const id = String((req as { tweetId?: string }).tweetId ?? '');
    const tw = findTweet(id);
    if (tw && tw.type === DUEL && tw.uid === s.userId) { if (tw.lobby) removeTweet(tw.id); else dropPost(s.userId); }
    s.send(1955, { tweetId: id }, { uid: hdr.uid });
  });
}

