import { startUsercenter } from './usercenter.ts';
import { startAdmin, banOf, blockedByMaintenance, event } from './admin.ts';
import { startGame, on, sessions } from './game.ts';
import { startWs } from './ws.ts';
import { root, withDefaults } from './proto.ts';
import { log } from './log.ts';
import { startCdn } from './cdn.ts';
import { startLive } from './live.ts';
import { config } from './config.ts';
import { getOrCreatePlayer, toPlayerMessage, loadPlayer, playerCount } from './players.ts';
import { registerLobby } from './lobby.ts';
import { registerBattle, activeBattle, resumeBattle, resumeWatching } from './battle.ts';
import { registerRanking } from './ranking.ts';
import { registerShop, refundChoiceBoxes, refundPassChoiceBoxes } from './shop.ts';
import { registerActive } from './active.ts';
import { registerTasks, taskProgress } from './tasks.ts';
import { registerMail, sendMail } from './mail.ts';
import { convertSpareGear, attachBagSkins } from './awards.ts';
import { registerComments } from './comments.ts';
import { registerCollects } from './collects.ts';
import { registerSocial } from './social.ts';
import { registerCircle, settleSwapsAtLogin } from './circle.ts';
import { registerFriendBattle } from './friendbattle.ts';
import { registerLobbies, sendLobbyState } from './lobbies.ts';
import { registerSignIn, activitiesMsg, repairSignInBoxes } from './signin.ts';
import { checkSession, revokeReplaced, wasReplaced } from './accounts.ts';
import { startBackups } from './backup.ts';
import { registerCareer } from './career.ts';
import { registerUpgrade } from './upgrade.ts';
import { registerHomeHero } from './homehero.ts';
import { registerPeak } from './peak.ts';
import { registerRankedMode } from './rankedmode.ts';
import { registerLinkWindow } from './linkwindow.ts';
import { registerDevLua } from './devlua.ts';
import { registerGuilds, pushGuildDots } from './guild.ts';
import { registerTutorial } from './tutorial.ts';
import { registerProfile } from './profile.ts';
import { registerComeback } from './comeback.ts';
import { registerEvents } from './events.ts';
import { registerBossMode } from './bossmode.ts';
import { savePlayer } from './players.ts';
import { pushSwitches } from './switches.ts';
import { cleanName } from './names.ts';
import { repairDustClaims } from './active.ts';
import { repairGuildChestClaims } from './repair_guild_chests.ts';
import { marquees, startMaintenancePlans } from './maintenance.ts';
import { flushStores } from './social_store.ts';

const nMsgs = Object.keys((root.lookup('Protocol') as unknown as { nested: object }).nested).length;
log.info(`loaded ${nMsgs} protobuf types`);

// M0 handlers: time sync. Everything else is logged as "no handler" so we can see what the client asks for.
on(1001, (s, _req, hdr) => s.send(1001, { userId: s.userId, serverTime: String(Date.now()), delayTime: 0 }, { uid: hdr.uid }));
on(1010, (s, _req, hdr) => s.send(1010, { serverTime: String(Date.now()) }, { uid: hdr.uid }));
// request1011 {languageStr}: the player changed the language (SystemLanguage name, e.g. English, German). Remembered for
// per-language content (deploy: a language's cfg variant is chosen at loginWeb from the same name).
on(1011, (s, req, hdr) => {
  const p = loadPlayer(s.userId);
  if (p) {
    (p as typeof p & { language?: string }).language = String((req as { languageStr?: string }).languageStr ?? '').slice(0, 32);
    savePlayer(p);
  }
  s.send(1011, { languageStr: (req as { languageStr?: string }).languageStr ?? "" }, { uid: hdr.uid });
});

// request1002: TCP login. The client sends the userId it got from loginWeb (field `userid`).
on(1002, (s, req, hdr) => {
  const r = req as { userid?: number; uuid?: string; deviceUuid?: string; nickName?: string; channel?: string; languageStr?: string; reconnect?: number };
  const userId = Number(r.userid) || 0;
  // The userid/logintoken pair must come from this server's loginWeb (accounts.ts); errcode 1 sends the client back to login.
  const token = String((req as { logintoken?: string }).logintoken ?? '');
  if (!userId || !checkSession(userId, token)) {
    log.warn(`#${s.id} login refused for user ${userId}: no valid session token`);
    // 160497: "logged in on another device" (the client then returns to the login screen)
    s.send(1002, {}, { uid: hdr.uid, errcode: wasReplaced(token) ? 160497 : 1 });
    return;
  }
  // One live connection per account: an older one (other device, half-dead socket) is closed so two sessions never write
  // the same player file. It gets push 1006 first (LoginController.OnRsp1006: "Your account has been logged in from another
  // device!", OK -> login screen; IsAccountError also stops the heartbeat, which is what reconnects). Closing it alone made
  // the client reconnect through loginWeb with a fresh token and replace the other device in turn: both kept playing
  // (live report 2026-12-06, PC + phone on one account).
  for (const other of sessions) {
    if (other !== s && other.userId === userId) {
      log.game(`#${other.id} replaced by #${s.id}`);
      if (other.token && other.token !== token) revokeReplaced(other.token);
      other.userId = 0;
      if (other.token !== token) other.send(1006, { pid: 1006 }); // the same device reconnecting gets no dialog
      const sock = other.socket;
      setTimeout(() => sock.destroy(), 1000); // after the push has gone out (WebSocket relay)
    }
  }
  const ban = banOf(userId);
  if (ban || blockedByMaintenance(userId)) {
    log.warn(`#${s.id} login refused for user ${userId}: ${ban ? 'banned' : 'maintenance'}`);
    s.send(1002, {}, { uid: hdr.uid, errcode: ban ? 160495 : 160496 });
    setTimeout(() => s.socket.destroy(), 500);
    return;
  }
  const isNew = !loadPlayer(userId);
  s.userId = userId;
  s.token = token;
  event(isNew ? 'account' : 'login', userId, { ip: s.ip });
  if (isNew) event('login', userId, { ip: s.ip });
  const p = getOrCreatePlayer(userId, { uuid: r.uuid ?? '', deviceUuid: r.deviceUuid ?? '', nickname: cleanName(r.nickName ?? '') });
  taskProgress(p, 103, 1); // pass task "log in"
  refundChoiceBoxes(p); // one-time repair: Chosen Summon boxes bought before the fix
  refundPassChoiceBoxes(p); // one-time repair: choice boxes the Season Pass gave instead of the picked hero
  repairDustClaims(p); // one-time repair: pass levels that gave Madust instead of the picked hero's copies
  repairSignInBoxes(p); // one-time repair: sign-in days that gave the unopenable Star Pick box
  repairGuildChestClaims(p); // one-time repair: rewards of guild chests claimed over and over (2026-12-14)
  const plumes = convertSpareGear(p); // one-time: spare gear copies from before duplicates were converted
  if (plumes) sendMail(p, 'Duplicate gear', 'Gear you already own now turns into Fantasy Plumes. Here are the Plumes for the spare copies you had collected.',
    [{ itemId: 120607, num: plumes }]);
  attachBagSkins(p); // skins given before their hero (awards.ts)
  settleSwapsAtLogin(p); // card trades: pay finished offers, refund expired ones (circle.ts)
  savePlayer(p);
  s.send(
    1002,
    {
      pid: 1002,
      uuid: p.uuid,
      password: '',
      pyr: withDefaults('Protocol.Player', toPlayerMessage(p, config.serverId, r.languageStr ?? 'English', r.channel ?? '')),
      nowtime: Math.floor(Date.now() / 1000),
      // LoginController.OnRsp1002: 1 = full login (InitData + enter game), 2 = socket reconnect (ReconnectEvent). The client sends
      // request1002.reconnect = 1 even on a cold start, so always answer 1; waitbattle = 1 flags a battle in progress.
      reconnect: 1,
      serverversion: config.resVersion,
      waitbattle: activeBattle(userId) ? 1 : 0,
      marquees: marquees(),
    },
    { uid: hdr.uid },
  );
  savePlayer(p); // building the Player message can create data (welcome mail, season rollover, task rolls)
  // Function switches (PlayerModel.GetFunctionState: task panel, sign-in, redeem codes, modes): a push, the client never asks.
  pushSwitches(p, s, true);
  pushGuildDots(p, true, s);
  sendLobbyState(userId); // also after a reconnect: the lobby may have gone on without this player
  s.send(2506, activitiesMsg(p)); // lobby activity banner (sign-in, Glowspar); the client only asks when the dialog opens
  savePlayer(p); // activitiesMsg can grant Glowspar days
  if (activeBattle(userId)) resumeBattle(s);
  resumeWatching(s, Number(r.reconnect) === 2);
});

registerLobby();
registerBattle();
registerRanking();
registerShop();
registerActive();
registerTasks();
registerMail();
registerComments();
registerCollects();
registerSocial();
registerCircle();
registerFriendBattle();
registerSignIn();
registerCareer();
registerUpgrade();
registerHomeHero();
registerPeak();
registerRankedMode();
registerLinkWindow();
registerDevLua();
registerGuilds();
registerLobbies();
registerTutorial();
registerProfile();
registerComeback();
registerEvents();
registerBossMode();
// Leaderboard views of every player (players.ts), built before players connect instead of during the first leaderboard request.
{ const t = Date.now(); log.info(`player views: ${playerCount()} players in ${Date.now() - t} ms`); }
startUsercenter();
startGame();
startWs();
startLive();
startCdn();
startBackups();
startAdmin();
startMaintenancePlans();

// Last line of defence: a bug in a timer or callback (battle AI, I/O) is logged instead of taking every player offline.
process.on('uncaughtException', (e) => log.warn(`uncaught: ${e.stack ?? e}`));
process.on('unhandledRejection', (e) => log.warn(`unhandled rejection: ${(e as Error)?.stack ?? e}`));
// docker stop / deploy sends SIGTERM: write the coalesced social stores (social_store.ts) and stop. Player saves and battle records
// are written at once anyway. Without a handler Node in the container ignored SIGTERM and was killed after the grace period.
for (const sig of ['SIGTERM', 'SIGINT'] as const) process.on(sig, () => { log.info(`${sig}: saving and stopping`); flushStores(); process.exit(0); });
