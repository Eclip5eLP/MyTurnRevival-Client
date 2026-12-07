// Headless test client: logs in like the real client, queues for Standard matchmaking and plays a battle (its attack cards,
// then End Turn). Lets one emulator test PvP against a second "player".
//   npx tsx tools/fakeclient.ts [--name bot1] [--host 127.0.0.1] [--battle-type 5] [--idle] [--fast]   (--idle: only ends turns)
//   --battle-type 6 = Draft: buys a gold run if needed (collects a finished run first), drafts (legal random picks), readies,
//   plays the battle. --runs N plays N Draft matches in a row. --uc-port / --game-port: other server ports (default 10819/10820).
//   --ranked 0|1: before a Standard (5) match, pick casual or Ranked Standard (revival message 9103); prints the Standard rank
//   before and after. --ws <url>: connect through the WebSocket listener. --surrender: give up 3 s into the battle (to check results quickly).
//   --only <cardid,...>: play only these cards. --choose <n>: which option of a "choose a card" it takes (0 = first).
//   --accept-trade <tweetId>: accept that Circle card trade (1941) instead of playing, print the result and quit.
import fs from 'node:fs';
import net from 'node:net';
import { EventEmitter } from 'node:events';
import { root, Lv1Msg, msgType } from '../src/proto.ts';
import '../src/rankedmode.ts'; // registers the 9103 schema
import { table } from '../src/cfg.ts';

const arg = (k: string, d: string) => {
  const i = process.argv.indexOf(`--${k}`);
  return i > 0 ? process.argv[i + 1] : d;
};
const name = arg('name', 'bot1');
const host = arg('host', '127.0.0.1');
const battleType = Number(arg('battle-type', '5'));
const idle = process.argv.includes('--idle');
const rankedArg = arg('ranked', '');
const fast = process.argv.includes('--fast'); // no human-like delays (use with a server started with MT_FAST=1)
const wait = (ms: number) => (fast ? 150 : ms);
const acceptTrade = arg('accept-trade', '');
// --mulligan <seconds>: answer the starting-hand exchange after that long, swapping the first 2 cards (else it times out)
const mulliganSecs = Number(arg('mulligan', '0'));
let mulliganSent = false;
const ucPort = Number(arg('uc-port', '10819'));
const gamePort = Number(arg('game-port', '10820'));
let runsLeft = Number(arg('runs', '1'));
const say = (m: string) => console.log(`[${name}] ${m}`);
let oppSeen = 0;
const oppLeaked: number[] = [];

let token = '';
async function login(): Promise<number> {
  const r = await fetch(`${ucPort === 443 ? `https://${host}` : `http://${host}:${ucPort}`}/usercenter/loginWeb`, {
    method: 'POST',
    headers: { 'content-type': 'application/json' },
    body: JSON.stringify({ phoneUuid: `fake-${name}`, uuid: '', svrId: 1, channel: 'ch_2000', language: 'English' }),
  });
  const j = (await r.json()) as { userId: number; loginToken: string };
  token = j.loginToken;
  return j.userId;
}

let uidSeq = 1;
function frame(cmdid: number, body: Record<string, unknown>): Buffer {
  const t = msgType('request', cmdid)!;
  const env = Lv1Msg.encode(Lv1Msg.fromObject({
    fields: { uid: uidSeq++, pyrid: 0, errcode: 0, secretkey: 0, cmdid, iszip: false, tm: Math.floor(Date.now() / 1000) },
    lv2Msg: t.encode(t.fromObject(body)).finish(),
  })).finish();
  const f = Buffer.alloc(4 + env.length);
  f.writeInt32BE(4 + env.length, 0);
  Buffer.from(env).copy(f, 4);
  return f;
}

function anyOf(type: string, body: Record<string, unknown>) {
  const t = root.lookupType(`Protocol.${type}`);
  return { type_url: `type.googleapis.com/Protocol.${type}`, value: t.encode(t.fromObject(body)).finish() };
}

const userId = await login();
const me = String(userId);
say(`userId ${userId}`);
// --ws <url>: talk to the WebSocket listener (ws.ts) like the client's native shim, e.g. --ws ws://127.0.0.1:10822/ws.
// Each frame is split into two binary messages at a random point, to check the server treats them as one byte stream.
const wsUrl = arg('ws', '');
const sock = wsUrl ? wsSocket(wsUrl) : net.connect(gamePort, host);
function wsSocket(url: string) {
  const ev = new EventEmitter();
  const ws = new WebSocket(url);
  ws.binaryType = 'arraybuffer';
  ws.onopen = () => ev.emit('connect');
  ws.onmessage = (m) => ev.emit('data', Buffer.from(m.data as ArrayBuffer));
  ws.onclose = () => ev.emit('close');
  ws.onerror = () => say(`ws error`);
  return Object.assign(ev, {
    write(b: Buffer) {
      const cut = 1 + Math.floor(Math.random() * (b.length - 1));
      ws.send(b.subarray(0, cut));
      ws.send(b.subarray(cut));
      return true;
    },
    end() { ws.close(); },
  });
}
const send = (cmd: number, body: Record<string, unknown>) => sock.write(frame(cmd, body));
const hand = new Map<string, { cardid: number; cellid: string }>();
let mana = 0;
let playing = false;
let enemyCells: string[] = [];
let myCells: string[] = [];

sock.on('connect', () => send(1002, { pid: 1002, userid: userId, logintoken: token, uuid: '', channel: 'ch_2000', gameId: 20035, languageStr: 'English', nickName: name }));
let buf = Buffer.alloc(0);
sock.on('data', (chunk) => {
  buf = Buffer.concat([buf, chunk]);
  while (buf.length >= 4 && buf.length >= buf.readInt32BE(0)) {
    const len = buf.readInt32BE(0);
    const env = Lv1Msg.decode(buf.subarray(4, len)) as unknown as { fields: { cmdid: number }; lv2Msg: Uint8Array };
    buf = buf.subarray(len);
    const cmd = env.fields.cmdid;
    const t = msgType('response', cmd);
    const body = t && env.lv2Msg?.length ? (t.toObject(t.decode(env.lv2Msg), { longs: String }) as Record<string, any>) : {};
    onMsg(cmd, body);
  }
});
sock.on('close', () => {
  say('disconnected');
  process.exit(0);
});

// --script <file>: continue a battle the server restored (a record of data/battles with its last actions cut off): the cut actions
// (JSON list) are sent as this player, --gap ms apart. Reproduces a reported battle against a real client.
const script = arg('script', '') ? JSON.parse(fs.readFileSync(arg('script', ''), 'utf8')) as { op: string; uid?: string; target?: string; uids?: string[] }[] : null;
async function runScript() {
  await new Promise((r) => setTimeout(r, Number(arg('start', '15000'))));
  for (const x of script!) {
    say(`script ${JSON.stringify(x)}`);
    const ev = x.op === 'useCard' ? anyOf('UseCardEvent', { cardid: x.uid, atkteamid: String(userId), defteamid: '', atkcellid: '', defcellid: x.target ?? '' })
      : x.op === 'choose' ? anyOf('ChooseCardEvent', { cardids: x.uids }) : anyOf('EndRoundEvent', { teamid: String(userId) });
    send(1112, { clntevents: [ev], userId });
    await new Promise((r) => setTimeout(r, Number(arg('gap', '2000'))));
  }
  say('script done');
}

function onMsg(cmd: number, body: Record<string, any>) {
  if (cmd === 1002 && acceptTrade) {
    say(`logged in as ${body.pyr?.actinfo?.nickname}; accepting trade ${acceptTrade}`);
    send(1941, { tweetId: acceptTrade });
  } else if (cmd === 1941) {
    say(`1941: ${JSON.stringify(body)}`);
    setTimeout(() => process.exit(0), 500);
  } else if (cmd === 1002 && script) {
    runScript();
  } else if (cmd === 1002) {
    say(`logged in as ${body.pyr?.actinfo?.nickname}; queueing for battleType ${battleType}`);
    if (battleType === 6) return draftEntry(body.pyr?.newPeak ?? {});
    if (rankedArg !== '') return send(9103, { set: 1, ranked: Number(rankedArg) });
    send(1443, { itype: 1, battleType });
  } else if (cmd === 9104) {
    say(`9104: this battle was ${body.ranked ? 'Ranked' : 'casual'}`);
  } else if (cmd === 9103) {
    say(`ranked mode: ${body.ranked ?? 0}; queueing for battleType ${battleType}`);
    send(1443, { itype: 1, battleType });
  } else if (cmd >= 1451 && cmd <= 1482 && battleType === 6) {
    onDraft(cmd, body);
  } else if (cmd === 1111) {
    say(`battle ${body.battleId}: ${(body.teams ?? []).map((t: any) => `${t.teamid}${t.isAI ? '(AI)' : ''}`).join(' vs ')}`);
    if (process.argv.includes('--surrender')) setTimeout(() => send(1113, { op: 1 }), wait(3000)); // quick end (result checks)
    // --dump: per team, the entries the 2.1 client's PvpSceneModel.CheckSameFlashCardTypeIndex writes into its int[10]
    // (one per hero + one per hero gear + one per bagItems entry, or 3 when bagItems is empty)
    if (process.argv.includes('--dump')) for (const t of body.teams ?? []) {
      const cells = t.cells ?? [], gear = cells.reduce((n: number, c: any) => n + (c.equips ?? []).length, 0);
      const bag = (t.bagItems ?? []).length;
      say(`team ${t.teamid}: ${cells.length} heroes, ${gear} gear, bagItems ${bag}, items ${JSON.stringify(t.items ?? [])} -> ${cells.length + gear + (bag || 3)} flash slots`);
    }
    for (const t of body.teams ?? []) {
      const ids = (t.cells ?? []).sort((a: any, b: any) => a.pos - b.pos).map((c: any) => c.cellid);
      if (t.teamid === me) {
        myCells = ids;
        // the hand as the battle state has it (the state after the mulligan, a reconnect), as the client takes it
        const init = (t.initskills ?? []).map((c: any) => c.uid);
        if (init.length && mulliganSecs && !mulliganSent) {
          mulliganSent = true;
          setTimeout(() => send(1112, { clntevents: [anyOf('DiscardEvent', { cardids: init.slice(0, 2) })], userId }), mulliganSecs * 1000);
        }
        if ((t.nowskills ?? []).length) {
          hand.clear();
          for (const c of t.nowskills) hand.set(c.uid, { cardid: c.cardid, cellid: c.cellid ?? '' });
        }
      } else {
        enemyCells = ids;
        const cards = [...(t.nowskills ?? []), ...(t.initskills ?? [])];
        oppSeen += cards.length;
        oppLeaked.push(...cards.filter((c: any) => c.cardid !== 1000).map((c: any) => c.cardid));
        if (cards.length) say(`1111: opponent hand ${cards.length} card(s), leaked ${cards.filter((c: any) => c.cardid !== 1000).length}`);
      }
    }
    setTimeout(() => send(1605, { ty: 1 }), wait(1500));
  } else if (cmd === 1112) {
    for (const a of body.srvevents ?? []) {
      // protobufjs turns a resolvable google.protobuf.Any into { '@type': url, ...fields } in toObject().
      const url = String(a['@type'] ?? a.type_url ?? '');
      const type = url.split('.').pop()!;
      let ev: Record<string, any> = a;
      if (!a['@type']) {
        const t = root.lookupType(`Protocol.${type}`);
        ev = t.toObject(t.decode(typeof a.value === 'string' ? Buffer.from(a.value, 'base64') : (a.value ?? new Uint8Array()))) as Record<string, any>; // empty events have no value
      }
      if (type === 'CardGroupEvent' && ev.teamid === me) {
        for (const c of ev.cards ?? []) {
          if (c.ty === 1 || c.ty === 5) hand.set(c.uid, { cardid: c.cardid, cellid: c.cellid ?? '' });
          else if (c.ty === 2 || c.ty === 9) hand.delete(c.uid);
        }
      } else if (type === 'CardGroupEvent' && ev.teamid) {
        // Opponent's cards: drawn ones (NewCard 1 / InitCard 4,5 / ReplaceCard 3 / CardInLib 8) must arrive masked (cardid 1000).
        for (const c of ev.cards ?? []) {
          if (![1, 3, 4, 5, 8].includes(c.ty)) continue;
          oppSeen++;
          if (c.cardid !== 1000) oppLeaked.push(c.cardid);
        }
        if (oppSeen && oppSeen % 10 === 0) say(`opponent hand cards seen ${oppSeen}, leaked ${oppLeaked.length}${oppLeaked.length ? ` (${oppLeaked.slice(0, 5)})` : ''}`);
      } else if (type === 'ShowChooseCardEvent' && ev.teamid === me && !script) {
        const pick = (ev.cards ?? [])[Number(arg('choose', '0'))] ?? ev.cards?.[0];
        say(`choose ${pick?.cardid}`);
        setTimeout(() => send(1112, { clntevents: [anyOf('ChooseCardEvent', { cardids: [pick.uid] })], userId }), wait(2500));
      } else if (type === 'ResumeMPEvent' && ev.teamid === me) mana = ev.mp ?? 0;
      else if (type === 'TurnEvent') {
        if (ev.teamid === me) {
          mana = ev.mp ?? 0;
          say(`my turn: mana ${mana}, hand ${hand.size}`);
          if (!playing && !script) setTimeout(playTurn, wait(4000));
        }
      }
    }
  } else if (cmd === 1444) {
    say(`battle over: ${body.battleResult === 1 ? 'WIN' : 'LOSE'}; opponent hand cards seen ${oppSeen}, leaked ${oppLeaked.length}`);
    if (battleType === 5) say(`standard rank: ${JSON.stringify({ rank: body.standard?.rank, score: body.standard?.score, stars: body.newArena?.stars })}`);
    if (battleType === 6) {
      say(`draft run: ${JSON.stringify({ state: body.newPeak?.currState, results: body.newPeak?.battleResult, rank: body.newPeak?.ranking?.rank, score: body.newPeak?.ranking?.score })}`);
      if (--runsLeft > 0) return setTimeout(() => draftEntry(body.newPeak ?? {}), wait(1500));
    }
    setTimeout(() => sock.end(), 500);
  }
}

async function playTurn() {
  playing = true;
  // --ex <pos>: use that hero's EX skill first (needs full energy, e.g. a server with MT_START_ANGER=100)
  if (arg('ex', '')) {
    const p = arg('ex', '');
    say(`EX of hero ${p}`);
    send(1112, { clntevents: [anyOf('UseCardEvent', { cardid: `skillex${me}x${p}`, atkteamid: me, defteamid: '', atkcellid: `${me}_${p}`, defcellid: '' })], userId });
    await new Promise((r) => setTimeout(r, wait(8000)));
  }
  if (!idle) {
    for (const [uid, c] of [...hand]) {
      const cfg = table('Cfg_SkillDefine_Json')[c.cardid] ?? {};
      const cost = Number(cfg.mp) || 0;
      if (cost > mana) continue;
      if (arg('only', '') && !arg('only', '').split(',').includes(String(c.cardid))) continue;
      // Target by Cfg_SkillDefine.skillTarget (client CardType): 1 enemy, 2/5 ally, 6 any; others need none.
      const st = Number(cfg.skillTarget);
      const def = st === 1 ? enemyCells[0] : st === 2 || st === 5 || st === 6 ? myCells[0] : '';
      say(`play ${c.cardid} (${uid}) -> ${def || '-'}`);
      send(1112, { clntevents: [anyOf('UseCardEvent', { cardid: uid, atkteamid: me, defteamid: '', atkcellid: c.cellid, defcellid: def ?? '' })], userId });
      hand.delete(uid);
      mana -= cost;
      await new Promise((r) => setTimeout(r, wait(arg('only', '') ? 6000 : 2500)));
    }
  }
  say('end turn');
  send(1112, { clntevents: [anyOf('EndRoundEvent', { teamid: me })], userId });
  playing = false;
}

// ---------------------------------------------------------------------------------------------------------------- Draft
let pool: number[] = [];
const picked = new Set<number>();
const mine: number[] = [];
const kindOf = (id: number) => (table('Cfg_Hero_Json')[id] ? 'hero' : table('Cfg_Equip_Json')[id] ? 'equip' : 'item');
const NEED: Record<string, number> = { hero: 4, equip: 4, item: 2 };
const color = (id: number) => Number(table('Cfg_Hero_Json')[id]?.heroType) || 0;

function draftEntry(np: Record<string, any>) {
  const st = np.currState ?? 0;
  say(`draft state ${st}, results ${JSON.stringify(np.battleResult ?? [])}`);
  if (st === 3) return send(1452, { itemId: 0 });
  if (st === 1) return send(1451, { type: 0, multiple: 1 });
  send(1443, { itype: 1, battleType: 6 }); // 0 = free run, 2 = run in progress
}

function myPick(): number {
  const has = (k: string) => mine.filter((c) => kindOf(c) === k);
  const colors = new Set(has('hero').map(color));
  const ok = pool.filter((c) => !picked.has(c) && has(kindOf(c)).length < NEED[kindOf(c)] && !(kindOf(c) === 'hero' && colors.has(color(c))));
  return ok[Math.floor(Math.random() * ok.length)] ?? pool.find((c) => !picked.has(c) && has(kindOf(c)).length < NEED[kindOf(c)]) ?? 0;
}

function onDraft(cmd: number, body: Record<string, any>) {
  if (cmd === 1451 || cmd === 1452) {
    say(`${cmd}: state ${body.newPeak?.currState}, awards ${JSON.stringify((body.awards ?? []).map((a: any) => a.originAward?.bagitem))}`);
    if (body.newPeak) draftEntry(body.newPeak);
  } else if (cmd === 1470) {
    pool = body.cards ?? [];
    picked.clear();
    mine.length = 0;
    say(`draft: pool ${pool.length} cards, lv ${body.cardLv}, first ${body.stage?.firstUserId}, vs ${body.stage?.right?.nickName}`);
  } else if (cmd === 1473) {
    if (body.userId === userId) {
      setTimeout(() => {
        const c = myPick();
        send(1471, { carId: c, state: 1 });
        setTimeout(() => send(1471, { carId: c, state: 2 }), wait(600));
      }, wait(1500));
    }
  } else if (cmd === 1471) {
    if (!body.sCardId) return say('1471 refused');
    picked.add(body.sCardId);
    if (body.sUserId === userId) mine.push(body.sCardId);
  } else if (cmd === 1480) {
    const left = body.stage?.left ?? {};
    say(`deck stage: heroes ${(left.roles ?? []).map((r: any) => r.rolecfgid)}, gear ${(left.equips ?? []).map((e: any) => e.equipId)}, items ${left.items}; vs ${(body.stage?.right?.roles ?? []).map((r: any) => r.rolecfgid)}`);
    const linedata = { itype: 6, lineupId: 0, used: 1, name: '', itemsid: left.items ?? [],
      members: (left.roles ?? []).map((r: any, i: number) => ({ roleuid: r.roleuid, talentId: 0, equipId: left.equips?.[i]?.equipId ?? 0 })) };
    setTimeout(() => send(1481, { linedata, state: 2 }), wait(2000));
  } else if (cmd === 1481) {
    say(`ready: ${body.userId}`);
  }
}
