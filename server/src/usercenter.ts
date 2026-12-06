// HTTP "usercenter": what mtlogin.feiyuapi.com:10819/usercenter/* used to answer (formats in docs/PROTOCOL.md §1).
import http from 'node:http';
import { receiveCdKey } from './link.ts';
import { devLua, devLuaOn } from './devlua.ts';
import { accountApi } from './account.ts';

const WEB_API = new Set(['webConfig', 'globalStats', 'account', 'linkCode', 'linkConfirm', 'linkResolve', 'downloadState']);
import { noticesOverride, banOf, blockedByMaintenance, maintenance, handleAdmin, oldAppMustUpdate } from './admin.ts';
import { handleDownload } from './download.ts';
import { payWithCrystals } from './pay.ts';
import { deviceAccount, newSession } from './accounts.ts';
import { newDeviceLinkToken, deviceLinkState } from './linkwindow.ts';
import fs from 'node:fs';
import path from 'node:path';
import { config } from './config.ts';
import { log } from './log.ts';
import { scheduleText } from './schedule.ts';

type Json = Record<string, unknown>;

/** The player's address. Behind the Cloudflare tunnel every request comes from cloudflared on this host, so the
 *  CF-Connecting-IP header is used, but only when the peer is local/private (a header sent from the internet is ignored). */
export function clientIp(req: http.IncomingMessage): string {
  const peer = String(req.socket.remoteAddress ?? '').replace(/^::ffff:/, '');
  const local = /^(127\.|10\.|192\.168\.|172\.(1[6-9]|2\d|3[01])\.|::1$|f[cd])/.test(peer);
  const cf = req.headers['cf-connecting-ip'];
  return local && typeof cf === 'string' && cf ? cf : peer;
}

/** loginWeb creates accounts: at most 20 calls per minute per address. */
const loginHits = new Map<string, number[]>();
function allowLogin(ip: string): boolean {
  const now = Date.now();
  const hits = (loginHits.get(ip) ?? []).filter((t) => now - t < 60_000);
  hits.push(now);
  loginHits.set(ip, hits);
  if (loginHits.size > 10_000) loginHits.clear();
  return hits.length <= 20;
}

/** content/notices.json, re-read on every request so notices can change without a restart. */
function readNotices(): unknown {
  try {
    return JSON.parse(fs.readFileSync(path.join(config.contentDir, 'notices.json'), 'utf8'));
  } catch {
    return [];
  }
}

/**
 * The client's JSON is hand-built (CreateJson) without escaping, so values such as `debugInfo` (download log text) can
 * contain raw newlines or quotes. Parse strictly first, then with control characters escaped, then by extracting
 * "key":value pairs with a regex.
 */
export function lenientJson(text: string): Json {
  try {
    return JSON.parse(text);
  } catch {
    /* fall through */
  }
  try {
    return JSON.parse(text.replace(/[\u0000-\u001f]/g, (c) => '\\u' + c.charCodeAt(0).toString(16).padStart(4, '0')));
  } catch {
    /* fall through */
  }
  const out: Json = {};
  for (const m of text.matchAll(/"([A-Za-z_][A-Za-z0-9_]*)"\s*:\s*(?:"((?:[^"\\]|\\.)*?)"(?=\s*[,}]\s*(?:"[A-Za-z_]|$))|(-?\d+(?:\.\d+)?|true|false|null))/g)) {
    out[m[1]] = m[2] !== undefined ? m[2] : JSON.parse(m[3]);
  }
  return out;
}

/** Client posts form-urlencoded `data=<json>`. Accept raw JSON too (handy for curl tests). */
function parseBody(raw: string, contentType: string | undefined): Json {
  if (contentType?.includes('application/json')) return lenientJson(raw);
  const data = new URLSearchParams(raw).get('data');
  return data ? lenientJson(data) : {};
}

const handlers: Record<string, (req: Json, http: { ip: string }) => unknown> = {
  getSvrList: () => ({
    svrlist: [{ serverId: config.serverId, name: config.serverName, status: config.serverStatus, svrOpenDate: '2026-11-25' }],
    iswhitelist: 0,
    hideweb: 0,
    debugInfo: 1,
    obbUrl: config.obbUrl,
    isLog: 1,
  }),
  loginWeb: (req) => {
    // Guest account of this device (accounts.ts) + a fresh session token the TCP login must present.
    const key = String(req.uuid || req.phoneUuid || '');
    if (!key) return { code: 1, desct: 'no device id', descc: '' };
    const userId = deviceAccount(key);
    // maintenance (admin.ts) and bans: refused here with a message; the TCP login checks again
    const ban = banOf(userId);
    if (ban || blockedByMaintenance(userId)) {
      const text = ban ? `This account is suspended${ban.until ? ` until ${new Date(ban.until).toISOString().slice(0, 16).replace('T', ' ')} UTC` : ''}.${ban.reason ? ` Reason: ${ban.reason}` : ''}`
        : maintenance().message || 'The server is under maintenance. Please try again later.';
      return { code: 20, desct: ban ? 'Account suspended' : 'Maintenance', descc: text, maintainUrl: config.maintainUrl, maintainImgUrl: '' };
    }
    // the old APK while "Require the new app" is on (admin.ts): the client's forced-update dialog, Confirm opens the download page
    const update = oldAppMustUpdate(String(req.resVersion ?? ''));
    if (update) return { code: 30, desct: 'Update required', descc: update, maintainUrl: `${config.appUrl.replace(/\/?$/, '/')}download.html`, maintainImgUrl: '' };
    return {
      code: config.serverStatus,
      desct: '',
      descc: '',
      ip: config.publicGameHost,
      port: config.publicGamePort,
      userId,
      loginTime: Math.floor(Date.now() / 1000),
      loginToken: newSession(userId),
      appUrl: config.appUrl,
      resVersion: config.resVersion,
      resUrl: config.resUrl,
      payNotifyUrl: '',
      serverID: config.serverId,
      serverName: config.serverName,
      localIp: config.publicGameHost,
      maintainUrl: config.maintainUrl,
      maintainImgUrl: '',
      // event / Season Pass dates for the port's config (its content is static; live.ts only re-dates the old APK's CDN)
      schedule: scheduleText(Math.floor(Date.now() / 1000) + Number(process.env.MT_LIVE_OFFSET ?? 0)),
    };
  },
  // The login screen's Link Account button (linkwindow.ts): link a device before it has played (no guest save is made).
  preLink: (req) => {
    const key = String(req.uuid || req.phoneUuid || ''); // the same key as loginWeb
    if (!key) return { code: 1, url: '', token: '' };
    const token = newDeviceLinkToken(key);
    return { code: 0, token, url: `${config.appUrl.replace(/\/?$/, '/')}account.html#link=${token}` };
  },
  preLinkState: (req) => deviceLinkState(String(req.token ?? '')),
  // NoticeModel.ParseNotice: the body is a bare JSON array of {ty, title, content, startDate, endDate, image}, all strings.
  getNewNotify: () => noticesOverride() ?? readNotices(),
  // gift-code box: Penumbra link codes and admin gift codes (link.ts)
  receiveCdKey: (req, http) => receiveCdKey(req, http.ip),
  log: () => ({ code: 1 }),
  // Crystal payments from the patched client (client/smali/RevivalPay.smali): see pay.ts.
  pay: (req, http) => payWithCrystals(req, http.ip),
};

export function startUsercenter() {
  const server = http.createServer((req, res) => {
    if ((req.url ?? '').startsWith('/usercenter/admin')) return handleAdmin(req, res); // admin page + API (admin.ts)
    const dl = /^\/usercenter\/download\/([^/?#]+)/.exec(req.url ?? '');
    if (dl && (req.method === 'GET' || req.method === 'HEAD')) return handleDownload(req, res, decodeURIComponent(dl[1])); // APK (download.ts)
    const url = new URL(req.url ?? '/', 'http://x');
    const name = url.pathname.replace(/^\/usercenter\//, '');
    let raw = '';
    req.setEncoding('utf8');
    req.on('data', (c) => {
      raw += c;
      if (raw.length > 4 * 1024 * 1024) req.destroy(); // 4 MB (was 64 KB; the Unity port's client may send larger bodies)
    });
    req.on('end', async () => {
      if (name === 'devLua' && req.method === 'POST' && devLuaOn() && ['127.0.0.1', '::1', '::ffff:127.0.0.1'].includes(req.socket.remoteAddress ?? '')) {
        let body: Record<string, unknown> = {};
        try { body = raw ? JSON.parse(raw) : {}; } catch { /* empty */ }
        const r = await devLua(body); // development only (devlua.ts)
        res.writeHead(r.status, { 'Content-Type': 'application/json; charset=utf-8' }).end(JSON.stringify(r.body));
        return;
      }
      if (req.method === 'POST' && WEB_API.has(name)) {
        // website account page (account.ts): Penumbra bearer token where needed, JSON in and out
        const auth = String(req.headers.authorization ?? '');
        let body: Record<string, unknown> = {};
        try { body = raw ? JSON.parse(raw) : {}; } catch { /* empty */ }
        let r: { status: number; body: unknown } | null;
        try {
          r = await accountApi(name, auth.startsWith('Bearer ') ? auth.slice(7).trim() : '', body);
        } catch (e) {
          log.warn(`${url.pathname} threw: ${(e as Error).stack}`);
          r = { status: 500, body: { error: 'Server error.' } };
        }
        log.http(`POST ${url.pathname} -> ${r?.status}`);
        res.writeHead(r?.status ?? 404, { 'Content-Type': 'application/json; charset=utf-8', 'Cache-Control': 'no-store' }).end(JSON.stringify(r?.body ?? {}));
        return;
      }
      const body = parseBody(raw, req.headers['content-type']);
      const h = url.pathname.startsWith('/usercenter/') && Object.hasOwn(handlers, name) ? handlers[name] : undefined;
      if (!h) {
        log.http(`${req.method} ${url.pathname} -> 404`);
        res.writeHead(404).end();
        return;
      }
      const ip = clientIp(req);
      if ((name === 'loginWeb' || name === 'preLink') && !allowLogin(ip)) {
        res.writeHead(429).end();
        return;
      }
      let out: unknown;
      try {
        out = h(body, { ip });
      } catch (e) {
        log.warn(`${url.pathname} threw: ${(e as Error).stack}`);
        res.writeHead(500).end();
        return;
      }
      const shown = Object.keys(body).length ? JSON.stringify(body) : `RAW(${req.headers['content-type']}): ${raw.slice(0, 300)}`;
      const shownSafe = shown.replace(/"token":"[^"]*"/, '"token":"***"');
      log.http(`${req.method} ${url.pathname} ${shownSafe} -> ${JSON.stringify(out).replace(/"loginToken":"[^"]*"/, '"loginToken":"***"').replace(/"token":"[^"]*"/, '"token":"***"').replace(/#link=[^"]*/, '#link=***').replace(/"schedule":"[^"]*"/, '"schedule":"..."')}`);
      res.writeHead(200, { 'Content-Type': 'application/json; charset=utf-8' }).end(JSON.stringify(out));
    });
  });
  server.listen(config.usercenterPort, () => log.info(`usercenter listening on :${config.usercenterPort}`));
  return server;
}
