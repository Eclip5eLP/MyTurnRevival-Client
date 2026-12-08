// Lobby requests the home scene sends right after login. Minimal, valid answers until each system is implemented.
import { on } from './game.ts';
import { withDefaults } from './proto.ts';
import { loadPlayer, savePlayer, rolesOf, equipsOf, addItem, talentsOf, favouriteCardOf, type PlayerRecord } from './players.ts';
import { table, globalInts } from './cfg.ts';
import { arenaOf, profileArenaRecords, STANDARD, RANKED } from './arena.ts';
import { cardsMsg, cardsOf, profileCardsMsg } from './cards.ts';
import { achievementMsg } from './career.ts';
import { follows, profileSocial, recordVisit } from './social.ts';
import { shownName } from './names.ts';
import { pstatsOf, type LogEntry } from './pstats.ts';
import { tvLooks } from './battle.ts';
import { circleStatsOf } from './circle.ts';
import { commentStatsOf } from './comments.ts';

/** Battle log entries from before 2026-12-08 have no talents and card frames: from the replay, once (kept on the entry). */
function withTalents(r: LogEntry): LogEntry {
  if (r.lineups.some((l) => !l.heroTalents)) {
    const found = tvLooks(r.tvid);
    for (const l of r.lineups) {
      if (l.heroTalents) continue;
      l.heroTalents = found.get(l.userId)?.talents ?? [];
      l.skins = [...l.skins.slice(0, l.roleIds.length), ...(found.get(l.userId)?.frames ?? [])];
    }
  }
  return r;
}

const PEAK = 6; // BattleType.Peak

const nextMidnight = () => {
  const d = new Date();
  d.setUTCHours(24, 0, 0, 0);
  return Math.floor(d.getTime() / 1000);
};

/** Called after a profile answer (1608): viewer, profile owner. */
export const profileHooks: ((viewer: number, owner: number) => void)[] = [];

export function registerLobby() {
  // Shop requests (1711-1716, 1740-1742): shop.ts.
  // request1609 (cheese state) and 1743 (buy cheese): active.ts.
  // request1605 {ty, strin} (activity state) is handled in battle.ts: ty=1 also signals "battle scene loaded".
  // request1618 {stepId}: UI funnel step ("player opened X"), analytics only. There is no response1618 message: empty ack.
  on(1618, (s, _req, hdr) => s.send(1618, {}, { uid: hdr.uid }));
  // request1933 (Circle feed) and the other social requests: social.ts, circle.ts, friendbattle.ts.
  // request1617 {userId[]}: online/activity state of players (battle VS screen, friends). One response1617 per user.
  on(1617, (s, req, hdr) => {
    for (const id of ((req as { userId?: number[] }).userId ?? [])) {
      const p = loadPlayer(Number(id));
      s.send(1617, { userId: Number(id), nickname: p ? shownName(p.userId, p.nickname, p) : '', attention: follows(s.userId, Number(id)),
        activeState: p ? 1 : 0 } /* battlePassFlag = activeState > 0: the Season Pass mug (every account has the Limited Set) */, { uid: hdr.uid });
    }
  });
  // Talents (CollectingController): 1620 unlock (costs the hero's talent stones, Cfg_Hero.talentStoneConsume; amount from
  // Cfg_HeroTalentConsume by unlock count and hero rarity 1 bronze / 2 silver / 3 gold), 1621 use, 1622 forget (refund, only inside
  // the talent's talentForgetStart..End window). Answers carry Protocol.Talent{talentId, state 0/1/2, forget}.
  const talentReq = (s: { userId: number }, req: unknown) => {
    const r = req as { rolecfgid?: number; talentId?: number };
    const p = loadPlayer(s.userId);
    const role = p?.roles.find((x) => x.rolecfgid === Number(r.rolecfgid));
    const cfg = table('Cfg_HeroTalent_Json')[Number(r.talentId)];
    const ok = !!p && !!role && !!cfg && Number(cfg.heroId) === role.rolecfgid;
    return { p, role, cfg, ok, talentId: Number(r.talentId), rolecfgid: Number(r.rolecfgid) };
  };
  const talentMsg = (role: { talents?: number[]; talentInUse?: number; rolecfgid: number }, id: number) =>
    talentsOf(role as never).find((t) => t.talentId === id) ?? { talentId: id, state: 0, forget: 0 };
  on(1620, (s, req, hdr) => {
    const { p, role, ok, talentId, rolecfgid } = talentReq(s, req);
    if (!ok || role!.talents?.includes(talentId)) return s.send(1620, { rolecfgid, talent: { talentId, state: 0, forget: 0 } }, { uid: hdr.uid, errcode: 1 });
    const hero = table('Cfg_Hero_Json')[rolecfgid] ?? {};
    const stone = Number(hero.talentStoneConsume) || 0;
    const n = (role!.talents?.length ?? 0) + 1;
    const row = Object.values(table('Cfg_HeroTalentConsume_Json')).find((x) => Number(x.count) === n)
      ?? Object.values(table('Cfg_HeroTalentConsume_Json')).at(-1) ?? {};
    const rare = Number(hero.rare) || 1;
    const cost = Number(rare >= 3 ? row.goldCardConsume : rare === 2 ? row.silverCardConsume : row.bronzeCardConsume) || 0;
    const have = p!.items.find((x) => x.itemid === stone)?.itemnum ?? 0;
    if (have < cost) return s.send(1620, { rolecfgid, talent: talentMsg(role!, talentId) }, { uid: hdr.uid, errcode: 2 });
    const left = addItem(p!, stone, -cost);
    role!.talents = [...(role!.talents ?? []), talentId];
    savePlayer(p!);
    s.send(1620, {
      rolecfgid, talent: talentMsg(role!, talentId),
      cost: { originAward: { bagitem: { itemid: stone, itemnum: cost, flashCard: 0 } }, realAward: { bagitem: { itemid: stone, itemnum: left, flashCard: 0 } } },
    }, { uid: hdr.uid });
  });
  on(1621, (s, req, hdr) => {
    const { p, role, ok, talentId, rolecfgid } = talentReq(s, req);
    if (!ok || !role!.talents?.includes(talentId)) return s.send(1621, { rolecfgid, talent: { talentId, state: 0, forget: 0 } }, { uid: hdr.uid, errcode: 1 });
    role!.talentInUse = role!.talentInUse === talentId ? undefined : talentId; // using the active one again takes it off
    savePlayer(p!);
    s.send(1621, { rolecfgid, talent: talentMsg(role!, talentId) }, { uid: hdr.uid });
  });
  on(1622, (s, req, hdr) => {
    const { p, role, cfg, ok, talentId, rolecfgid } = talentReq(s, req);
    const now = Date.now() / 1000;
    const inWindow = ok && now >= Number(cfg!.talentForgetStart) && now <= Number(cfg!.talentForgetEnd);
    if (!ok || !inWindow || !role!.talents?.includes(talentId)) {
      return s.send(1622, { rolecfgid, talent: ok ? talentMsg(role!, talentId) : { talentId, state: 0, forget: 0 } }, { uid: hdr.uid, errcode: 1 });
    }
    role!.talents = role!.talents.filter((x) => x !== talentId);
    if (role!.talentInUse === talentId) role!.talentInUse = undefined;
    savePlayer(p!);
    s.send(1622, { rolecfgid, talent: talentMsg(role!, talentId) }, { uid: hdr.uid });
  });
  // request1201 {linedata}: save a lineup (deck screen: hero order, gear, talent "Select use", battle items). Members must be owned
  // heroes with owned gear and an unlocked talent (0 = none). Replaces the lineup with the same itype + lineupId; used = 1 makes it
  // the active one of that itype. The active lineup's talents are what heroes fight with (RoleRecord.talentInUse, Talent.state 2).
  // request1202 {cardUid, talentId}: a talent was forgotten (1622); take it out of every saved lineup (no response).
  on(1202, (s, req) => {
    const r = req as { cardUid?: string; talentId?: number };
    const p = loadPlayer(s.userId);
    if (!p) return;
    const talent = Number(r.talentId) || 0;
    for (const l of p.lineups) for (const m of l.members) if (m.roleuid === String(r.cardUid ?? '') && m.talentId === talent) m.talentId = 0;
    savePlayer(p);
  });

  on(1201, (s, req, hdr) => {
    const l = (req as { linedata?: Partial<import('./players.ts').LineupRecord> }).linedata ?? {};
    const p = loadPlayer(s.userId);
    const fail = () => s.send(1201, { linedata: l }, { uid: hdr.uid, errcode: 1 });
    if (!p) return fail();
    const members = (l.members ?? []).map((m) => ({ roleuid: String(m.roleuid ?? ''), equipId: Number(m.equipId) || 0,
      talentId: Number(m.talentId) || 0 }));
    // limits: 4 heroes, 2 battle items (owned or starting ones), a short name, at most 20 saved decks
    const items = (l.itemsid ?? []).map(Number);
    const start = globalInts('initBattleItem');
    if (members.length > 4 || items.length > 2 || String(l.name ?? '').length > 40) return fail();
    if (items.some((id) => id && !start.includes(id) && !p.items.some((i) => i.itemid === id && i.itemnum > 0))) return fail();
    if (p.lineups.length >= 20 && !p.lineups.some((x) => x.itype === Number(l.itype) && x.lineupId === Number(l.lineupId))) return fail();
    for (const m of members) {
      const role = p.roles.find((r) => r.roleuid === m.roleuid);
      if (!role) return fail();
      if (m.equipId && !p.equips.some((e) => e.equipId === m.equipId)) return fail();
      if (m.talentId && !role.talents?.includes(m.talentId)) return fail();
    }
    const rec = { itype: Number(l.itype) || 0, lineupId: Number(l.lineupId) || 0, used: Number(l.used) || 0, name: String(l.name ?? ''),
      members, itemsid: items };
    const i = p.lineups.findIndex((x) => x.itype === rec.itype && x.lineupId === rec.lineupId);
    if (i >= 0) p.lineups[i] = rec; else p.lineups.push(rec);
    if (rec.used) for (const x of p.lineups) if (x !== rec && x.itype === rec.itype) x.used = 0;
    if (rec.used && rec.itype === 1) {
      for (const m of members) {
        const role = p.roles.find((r) => r.roleuid === m.roleuid)!;
        role.talentInUse = m.talentId || undefined;
      }
    }
    savePlayer(p);
    s.send(1201, { linedata: rec }, { uid: hdr.uid });
  });
  // request1608 {userId}: profile card of any player (own profile button, friends, battle opponents).
/**
 * Profile > Career (UIProfileCareerDataView). collectionStats.itemTypeVal is read by index without a length check
 * (SetCollectHeroData: entries 0-3 always, 10 when present): without it the tab threw ArgumentOutOfRange, the tab switch never
 * finished and the Career page stayed drawn over every other tab. Order (SetCollectHeroData / SetCollectCardData, disassembled):
 * 0 heroes, 1 gear, 2 battle items, 3 skins, 4 portraits, 5 portrait frames, 6 card backs, 7 card frames, 8 emotes, 9 monuments,
 * 10 Cosmic Talents.
 */
function careerData(p: PlayerRecord) {
  const ofType = (t: number) => p.items.filter((i) => i.itemnum > 0 && Number(table('Cfg_Item_Json')[i.itemid]?.itemType) === t).length;
  const a = arenaOf(p);
  const st = pstatsOf(p);
  const circle = circleStatsOf(p.userId);
  const comments = commentStatsOf(p.userId);
  const summons = Number((p as { career?: { counters?: Record<string, number> } }).career?.counters?.['12']) || 0;
  return {
    battleData: st.recent, // Recent tab: the last 20 battles
    battleStats: { onlineTime: st.minutes, oneLiveWinCount: st.oneLive, allLiveWinCount: st.allLive,
      winningStreak: st.streak, maxWinningStreak: Math.max(st.maxStreak, a.modes?.['5']?.streak ?? 0),
      killRoles: st.kills, useAces: st.ex, useCards: st.cards, magic: st.mana, damage: st.dam, shield: st.obs, heal: st.heal },
    collectionStats: { gold: st.gold, diamond: st.crystals, rainbow: st.plumes, callCount: summons, itemTypeVal: [
      p.roles.length, p.equips.length, ofType(6), ofType(8), ofType(17), ofType(18), ofType(14), ofType(16), ofType(10), ofType(15),
      p.roles.reduce((n, r) => n + (r.talents?.length ?? 0), 0)] },
    socialStats: { friendBattleWinCount: st.friendWin, friendBattleLockCount: st.friendWatch, pwdBattleWinCount: st.pwdWin,
      pwdBattleLockCount: st.pwdWatch, tweetBattleWinCount: st.tweetWin, tweetBattleLockCount: st.tweetWatch,
      tweetLikes: circle.likes, tweetReplys: circle.replys, cardSwapCount: circle.swaps, cardReplyLikes: comments.received,
      giveLikes: st.likesGiven + circle.given + comments.given },
  };
}

  on(1608, (s, req, hdr) => {
    const id = Number((req as { userId?: number }).userId) || s.userId;
    const p = loadPlayer(id);
    if (!p) return s.send(1608, {}, { uid: hdr.uid, errcode: 1 });
    s.send(
      1608,
      withDefaults('Protocol.response1608', {
        userId: p.userId,
        nickname: shownName(p.userId, p.nickname, p),
        sign: p.signature,
        avatar: p.avatar,
        logindays: p.loginDays,
        roleCollect: p.roles.length,
        equipCollect: p.equips.length,
        emojiCollect: p.items.filter((i) => Number(table('Cfg_Item_Json')[i.itemid]?.itemType) === 10).length,
        // Career "Wins" reads winCount (PlayerModel.Profile 0x48); the Overview reads totalWins. Same number: Standard / Ranked / Draft wins.
        totalWins: arenaOf(p).winBattleCount ?? 0,
        winCount: arenaOf(p).winBattleCount ?? 0,
        accWins: arenaOf(p).winBattleCount ?? 0,
        // Overview counters: "Collectibles owned" = collectNum (field collection), "Chronicles chapter" = chapter
        collection: p.items.filter((i) => [8, 10, 14, 15, 16, 17].includes(Number(table('Cfg_Item_Json')[i.itemid]?.itemType))).length,
        chapter: Number(achievementMsg(p).chapter) || 0,
        cardTotalLv: p.roles.reduce((t, r) => t + r.rolelv, 0) + p.equips.reduce((t, e) => t + (e.equipLv ?? 1), 0),
        cardWins: Object.fromEntries(Object.entries(cardsOf(p)).map(([id, c]) => [id, c.standardWinCount + c.rankingWinCount])),
        stars: arenaOf(p).stars ?? 0,
        roles: rolesOf(p),
        equips: equipsOf(p),
        cards: profileCardsMsg(p), // every owned card with its type (Overview "Cards owned")
        // InitPVPInfo reads entry 0 of these unchecked (an empty list crashed the profile)
        standardRecords: profileArenaRecords(p, STANDARD),
        rankRecords: profileArenaRecords(p, RANKED),
        peakRecords: profileArenaRecords(p, PEAK),
        favouriteCardId: favouriteCardOf(p),
        ...profileSocial(s.userId, p.userId), // vistors, fans, friendState, attention, respect
        careerData: careerData(p),
        records: [...pstatsOf(p).log].reverse().map(withTalents).map((r) => ({ ...r, lineups: r.lineups.map((l) => ({ ...l,
          nickName: /^npcName_/.test(l.nickName) ? String(table('Cfg_Language_Json')[l.nickName]?.en ?? l.nickName) : l.nickName })) })), // Battle log: newest first; tvid = battle id (replay while data/battles/tv keeps it)
        likes: (p as { likes?: number }).likes ?? 0,
        isLike: (p as { likedBy?: Record<string, string> }).likedBy?.[s.userId] === new Date().toISOString().slice(0, 10),
      }),
      { uid: hdr.uid },
    );
    recordVisit(s.userId, p.userId);
    for (const h of profileHooks) h(s.userId, p.userId); // guild badge (guild.ts)
  });
}
