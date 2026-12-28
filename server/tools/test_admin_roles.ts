// The admin page's roles over the real HTTP API and the real sign-in: starts its own server (temp data, ports 10951-10957) with a
// stand-in for Penumbra (authorize.php, token.php, userinfo.php), players that are connected over TCP, posts, comments and a guild.
//   npx tsx tools/test_admin_roles.ts           run the checks
//   npx tsx tools/test_admin_roles.ts --serve   keep it running for a browser: http://localhost:10950/usercenter/admin/
//                                               (also /account.html; GET /as/<mod|admin|owner|nobody> chooses who signs in next)
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import net from 'node:net';
import http from 'node:http';
import crypto from 'node:crypto';
import { spawn } from 'node:child_process';
import { fileURLToPath } from 'node:url';

const DATA = fs.mkdtempSync(path.join(os.tmpdir(), 'mt-roles-'));
process.env.MT_DATA_DIR = DATA; // before config.ts is read: nothing here touches server/data
const { Lv1Msg, msgType } = await import('../src/proto.ts');
await import('../src/guild.ts'); // registers the 91xx schemas
const [PEN, UC, GAME] = [10950, 10951, 10952];
const serve = process.argv.includes('--serve');
let failures = 0;
const check = (ok: boolean, what: string) => { console.log(`${ok ? 'ok  ' : 'FAIL'} ${what}`); if (!ok) failures++; };
const J = (f: string) => JSON.parse(fs.readFileSync(path.join(DATA, f), 'utf8'));

// ---- stand-in for Penumbra; everything else goes to the server, so page and sign-in share one origin
const USERS: Record<string, { id: number; username: string; role: string }> = {
  mod: { id: 28, username: 'TestMod', role: 'user' }, admin: { id: 5, username: 'TestAdmin', role: 'user' },
  owner: { id: 1, username: 'TestOwner', role: 'admin' }, nobody: { id: 77, username: 'Visitor', role: 'user' } };
let as = 'mod';
const WEB = fileURLToPath(new URL('../../website', import.meta.url));
const codes = new Map<string, { who: string; challenge: string }>();
http.createServer((req, res) => {
  const url = new URL(req.url!, `http://localhost:${PEN}`);
  const json = (s: number, b: unknown) => res.writeHead(s, { 'Content-Type': 'application/json' }).end(JSON.stringify(b));
  if (url.pathname.startsWith('/as/')) { as = url.pathname.slice(4); return json(200, { as }); }
  if (url.pathname === '/authorize.php') {
    const code = crypto.randomBytes(8).toString('hex');
    codes.set(code, { who: as, challenge: url.searchParams.get('code_challenge')! });
    return res.writeHead(302, { Location: `${url.searchParams.get('redirect_uri')}?code=${code}&state=${url.searchParams.get('state')}` }).end();
  }
  const page = path.join(WEB, path.normalize(url.pathname)); // the website (account page with its staff button)
  if (!url.pathname.startsWith('/usercenter') && page.startsWith(WEB) && /\.\w+$/.test(page) && fs.existsSync(page)) {
    const type = { '.html': 'text/html', '.js': 'text/javascript', '.css': 'text/css', '.svg': 'image/svg+xml' }[path.extname(page)];
    return fs.createReadStream(page).pipe(res.writeHead(200, type ? { 'Content-Type': type } : {}));
  }
  let raw = Buffer.alloc(0);
  req.on('data', (c) => (raw = Buffer.concat([raw, c])));
  req.on('end', () => {
    if (url.pathname === '/api/token.php') {
      const b = new URLSearchParams(raw.toString()), c = codes.get(b.get('code')!);
      const ok = c && crypto.createHash('sha256').update(b.get('code_verifier')!).digest('base64url') === c.challenge;
      return ok ? json(200, { access_token: `t-${c.who}` }) : json(400, { error: 'invalid_grant' });
    }
    if (url.pathname === '/api/userinfo.php') {
      const u = USERS[String(req.headers.authorization).replace('Bearer t-', '')];
      return u ? json(200, { user: u, app: '000016' }) : json(401, {});
    }
    const p = http.request({ host: '127.0.0.1', port: UC, path: req.url, method: req.method, headers: req.headers }, (r) => { res.writeHead(r.statusCode!, r.headers); r.pipe(res); });
    p.on('error', () => res.writeHead(502).end());
    p.end(raw);
  });
}).listen(PEN, '127.0.0.1');

// ---- the server
fs.mkdirSync(path.join(DATA, 'admin'), { recursive: true });
fs.writeFileSync(path.join(DATA, 'admin/state.json'), JSON.stringify({ maintenance: { on: false, message: '', whitelist: [] }, bans: {}, giftCodes: {},
  staff: { 28: { role: 'moderator', name: 'TestMod', by: 'test', at: 1 }, 5: { role: 'admin', name: 'TestAdmin', by: 'test', at: 1 } } }));
const out = fs.openSync(path.join(DATA, 'server.log'), 'w');
const child = spawn(process.execPath, ['--import', 'tsx', 'src/index.ts'], { cwd: fileURLToPath(new URL('..', import.meta.url)), stdio: ['ignore', out, out], windowsHide: true,
  env: { ...process.env, MT_DATA_DIR: DATA, MT_PENUMBRA_URL: `http://localhost:${PEN}`, MT_ADMIN_TOKEN: '', MT_ADMIN_PENUMBRA_IDS: '', MT_USERCENTER_PORT: String(UC), MT_GAME_PORT: String(GAME),
    MT_CDN_PORT: '10953', MT_WS_PORT: '10954', MT_ADMIN_PORT: '10955', MT_PUBLIC_GAME_PORT: String(GAME) } });
const stop = (code: number) => { child.kill(); process.exit(code); };
process.on('SIGINT', () => stop(0));
for (const e of ['uncaughtException', 'unhandledRejection']) process.on(e, (x) => { console.log(x); stop(1); });
for (let i = 0; ; i++) {
  try { await fetch(`http://127.0.0.1:${UC}/usercenter/admin/config`); break; } catch { if (i > 100) { console.log(fs.readFileSync(path.join(DATA, 'server.log'), 'utf8').slice(-2000)); stop(1); } await new Promise((r) => setTimeout(r, 250)); }
}

// ---- players
type Login = { userId: number; loginToken: string; code?: number; descc?: string };
const loginWeb = async (dev: string) => (await (await fetch(`http://127.0.0.1:${UC}/usercenter/loginWeb`, { method: 'POST', headers: { 'content-type': 'application/json' },
  body: JSON.stringify({ phoneUuid: `roles-${dev}`, uuid: '', svrId: 1, channel: 'ch_2000', language: 'English' }) })).json()) as Login;
class Player {
  sock!: net.Socket; open = false; userId = 0;
  wait: { cmd: number; res: (b: Record<string, any>) => void }[] = [];
  constructor(public name: string) {}
  async join() {
    const l = await loginWeb(this.name);
    this.userId = l.userId;
    const done = this.next(1002);
    this.sock = net.connect(GAME, '127.0.0.1', () => { this.open = true; this.send(1002, { pid: 1002, userid: l.userId, logintoken: l.loginToken, languageStr: 'English', nickName: this.name }); });
    this.sock.on('close', () => (this.open = false)); this.sock.on('error', () => {});
    let buf = Buffer.alloc(0);
    this.sock.on('data', (c) => {
      buf = Buffer.concat([buf, c]);
      while (buf.length >= 4 && buf.length >= buf.readInt32BE(0)) {
        const len = buf.readInt32BE(0);
        const env = Lv1Msg.toObject(Lv1Msg.decode(buf.subarray(4, len)), { defaults: true }) as { fields: { cmdid: number }; lv2Msg: Uint8Array };
        buf = buf.subarray(len);
        const i = this.wait.findIndex((w) => w.cmd === env.fields.cmdid);
        if (i < 0) continue;
        const t = msgType('response', env.fields.cmdid);
        this.wait.splice(i, 1)[0].res(t ? t.toObject(t.decode(env.lv2Msg ?? new Uint8Array()), { longs: Number, defaults: true }) : {});
      }
    });
    await done;
    return this;
  }
  next(cmd: number) { return new Promise<Record<string, any>>((res, rej) => { const t = setTimeout(() => rej(new Error(`${this.name}: no answer to ${cmd}`)), 8000); this.wait.push({ cmd, res: (b) => { clearTimeout(t); res(b); } }); }); }
  send(cmd: number, body: Record<string, unknown>) {
    const t = msgType('request', cmd)!;
    const env = Lv1Msg.encode(Lv1Msg.fromObject({ fields: { uid: '1', cmdid: cmd }, lv2Msg: t.encode(t.fromObject(body)).finish() })).finish();
    const f = Buffer.alloc(4 + env.length); f.writeInt32BE(f.length, 0); Buffer.from(env).copy(f, 4); this.sock.write(f);
  }
  req(cmd: number, body: Record<string, unknown>) { const w = this.next(cmd); this.send(cmd, body); return w; }
}
const people: Record<string, Player> = {};
for (const n of ['Alice', 'Bob', 'ModPlayer', 'AdminPlayer', 'OwnerPlayer']) people[n] = await new Player(n).join();
const { Alice, Bob, ModPlayer, AdminPlayer, OwnerPlayer } = people;
await Alice.req(1931, { publisherId: Alice.userId, tweet: 'A rude post', tweetType: 0 });
await Bob.req(1931, { publisherId: Bob.userId, tweet: 'A second post', tweetType: 0 });

const pause = (ms: number) => new Promise((r) => setTimeout(r, ms));
/** One admin request as `who`. */
async function api(who: string, method: string, p: string, body?: unknown): Promise<{ status: number; body: any }> {
  const r = await fetch(`http://localhost:${PEN}/usercenter/admin${p}`, { method, headers: { Authorization: `Bearer t-${who}`, 'Content-Type': 'application/json' }, body: body ? JSON.stringify(body) : undefined });
  return { status: r.status, body: await r.json() };
}
const post = (who: string, p: string, body: unknown) => api(who, 'POST', p, body);
// a comment under Alice's post, a card comment
const tweet = (await api('owner', 'GET', '/api/circle')).body.find((t: any) => t.userId === Alice.userId);
await Bob.req(1932, { tweetId: tweet.id, publisherId: Alice.userId, content: 'A rude comment', cricleType: 0 });
await Bob.req(4000, { cardId: 1105201, comment: 'A rude card comment' });
await Alice.req(9123, { name: 'Rude Guild', desc: 'A rude text', icon: 1, joinMode: 0, minLevel: 1 });
// staff members' own game accounts, linked like players do it (code from the website, entered in the game)
for (const [who, p] of [['mod', ModPlayer], ['admin', AdminPlayer], ['owner', OwnerPlayer]] as const) {
  const uc = async (name: string, body: unknown) => (await (await fetch(`http://localhost:${PEN}/usercenter/${name}`, { method: 'POST', headers: { Authorization: `Bearer t-${who}`, 'Content-Type': 'application/json' }, body: JSON.stringify(body) })).json()) as any;
  const { code } = await uc('linkCode', {});
  await fetch(`http://127.0.0.1:${UC}/usercenter/receiveCdKey`, { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify({ userId: p.userId, cdKeyCode: code }) });
  if ((await uc('account', {})).save?.userId !== p.userId) check(false, `${who}: game account linked`);
}

console.log(JSON.stringify({ data: DATA, players: Object.fromEntries(Object.values(people).map((p) => [p.name, p.userId])), tweet: tweet.id }));
if (serve) {
  console.log(`http://localhost:${PEN}/usercenter/admin/`);
  setInterval(async () => { for (const p of Object.values(people)) if (!p.open) await p.join().catch(() => {}); }, 15000);
  await new Promise(() => {});
}

// ---- who gets in
check((await api('mod', 'GET', '/api/me')).body.role === 'moderator', 'moderator signs in as moderator');
check((await api('admin', 'GET', '/api/me')).body.role === 'admin' && (await api('owner', 'GET', '/api/me')).body.role === 'owner', 'admin and owner sign in with their roles');
check((await api('nobody', 'GET', '/api/me')).status === 403 && (await api('forged', 'GET', '/api/me')).status === 401, 'everyone else is turned away');

const staffOf = async (who: string) => ((await (await fetch(`http://localhost:${PEN}/usercenter/account`, { method: 'POST', headers: { Authorization: `Bearer t-${who}`, 'Content-Type': 'application/json' }, body: '{}' })).json()) as any).staff;
check((await staffOf('mod')) === 'moderator' && !(await staffOf('nobody')), 'the account page offers the panel to staff only');

// ---- every route of the server, as a moderator: admin routes answer 403 and change nothing
const src = fs.readFileSync(fileURLToPath(new URL('../src/admin.ts', import.meta.url)), 'utf8');
const all = [...src.slice(src.indexOf('const routes')).matchAll(/^  '(GET|POST) (\/api\/[^']+)'/gm)].map((m) => `${m[1]} ${m[2]}`);
const allowed = new Set(['/me', '/overview', '/online', '/battles', '/players', '/player', '/ban', '/unban', '/bans', '/kick', '/events', '/comments', '/comments/delete', '/items', '/circle', '/circle/delete', '/circle/reply-delete', '/guilds', '/guilds/edit'].map((x) => `/api${x}`));
const before = fs.readFileSync(path.join(DATA, 'admin/state.json'), 'utf8');
const wrong: string[] = [];
let closed = 0;
for (const r of all) {
  const [m, p] = r.split(' ');
  if (allowed.has(p)) { if (m === 'GET' && (await api('mod', m, p)).status !== 200) wrong.push(r); continue; }
  closed++;
  if ((await api('mod', m, p, m === 'POST' ? {} : undefined)).status !== 403) wrong.push(r);
}
check(all.length > 35 && !wrong.length, `${closed} admin routes are closed to moderators, the rest answers ${wrong.join(', ')}`);
check(fs.readFileSync(path.join(DATA, 'admin/state.json'), 'utf8') === before, 'the refused requests changed nothing');

// ---- no IP addresses
const ips = async (who: string) => /"ip"|127\.0\.0\.1/.test(JSON.stringify([(await api(who, 'GET', '/api/online')).body, (await api(who, 'GET', '/api/events')).body, (await api(who, 'GET', `/api/player?id=${Alice.userId}`)).body, (await api(who, 'GET', '/api/battles')).body]));
check(!(await ips('mod')) && await ips('admin'), 'moderators see no IP address, admins do');

// ---- kick and ban
const err = async (who: string, p: string, body: unknown) => String((await post(who, p, body)).body.error ?? '');
check(!(await err('mod', '/api/kick', { userId: Bob.userId })), 'kick');
await pause(300);
check(!Bob.open, 'the kicked player is disconnected');
await Bob.join();
check(Bob.open, 'and can come back');
for (const h of [0, -5, 721, 'x']) check(!!(await err('mod', '/api/ban', { userId: Alice.userId, hours: h })), `ban of ${h} hours refused`);
check(!(await err('mod', '/api/ban', { userId: Alice.userId, hours: 24, reason: 'Rude post' })), 'ban for 24 hours');
await pause(300);
const refused = await loginWeb('Alice');
check(!Alice.open && refused.code === 20 && /Rude post/.test(refused.descc ?? ''), `the banned player is out and is told why (${refused.descc})`);
check(!(await err('mod', '/api/unban', { userId: Alice.userId })) && (await Alice.join()).open, 'unban, the player is back');
for (const p of [OwnerPlayer, AdminPlayer, ModPlayer]) {
  check(!!(await err('mod', '/api/ban', { userId: p.userId, hours: 1 })) && !!(await err('mod', '/api/kick', { userId: p.userId })) && p.open, `${p.name} cannot be banned or kicked by a moderator`);
}
await post('admin', '/api/ban', { userId: Bob.userId, hours: 0, reason: 'Cheating' });
check(!!(await err('mod', '/api/unban', { userId: Bob.userId })) && !!(await err('mod', '/api/ban', { userId: Bob.userId, hours: 1 })) && J('admin/state.json').bans[Bob.userId].until === 0, "an admin's ban cannot be lifted or shortened by a moderator");
check(!(await err('admin', '/api/unban', { userId: Bob.userId })), 'an admin lifts it');
await Bob.join();

// ---- posts, comments, guilds
const circle = async () => (await api('mod', 'GET', '/api/circle')).body as { id: string; replys: { id: string }[] }[];
const reply = (await circle()).find((t) => t.id === tweet.id)!.replys[0];
await post('mod', '/api/circle/reply-delete', { tweetId: tweet.id, replyId: reply.id });
check((await circle()).find((t) => t.id === tweet.id)!.replys.length === 0, 'comment under a post removed');
const gone = Bob.next(1936);
await post('mod', '/api/circle/delete', { tweetId: tweet.id });
check((await gone).tweetId === tweet.id && !(await circle()).some((t) => t.id === tweet.id), "post removed, also from other players' open feeds");
const cards = (await api('mod', 'GET', '/api/comments')).body;
await post('mod', '/api/comments/delete', { commentId: cards[0].commentId });
check(cards.length === 1 && (await api('mod', 'GET', '/api/comments')).body.length === 0, 'card comment removed');
const guild = (await api('mod', 'GET', '/api/guilds')).body[0];
await post('mod', '/api/guilds/edit', { id: guild.id, name: 'Kind Guild', desc: '' });
check((await api('mod', 'GET', '/api/guilds')).body[0].name === 'Kind Guild', 'guild renamed');

// ---- everything is on record, and a removed moderator is out at once
const trail = (await api('owner', 'GET', '/api/audit')).body.filter((x: any) => x.by === 'TestMod#28').map((x: any) => x.action);
check(['kick', 'ban', 'unban', 'circle-delete', 'circle-reply-delete', 'comment-delete', 'guild-edit'].every((a) => trail.includes(a)), "the audit log has all of the moderator's actions");
await post('admin', '/api/plan', { at: Date.now() + 7200_000, minutes: 5 });
await post('admin', '/api/plan/cancel', {});
fs.appendFileSync(path.join(DATA, 'admin/audit.jsonl'), '{"at":1798403400000,"by":"x","action":"maintenance-plan","id":"m1798402606160"}\n'); // as it was written before the fix
const log = (await api('owner', 'GET', '/api/audit')).body;
check(log.some((x: any) => x.action === 'maintenance-plan' && x.by === 'TestAdmin#5' && Math.abs(Date.parse(x.at) - Date.now()) < 60_000) && log.every((x: any) => typeof x.at === 'string')
  && log[0].at === new Date(1798402606160).toISOString(), 'every audit entry has its own time, also those of planned maintenances');
await post('owner', '/api/staff', { id: 28, role: '' });
check((await api('mod', 'GET', '/api/me')).status === 403, 'removed from the staff list: no access from then on');
console.log(failures ? `${failures} FAILED` : 'ALL OK');
stop(failures ? 1 : 0);
