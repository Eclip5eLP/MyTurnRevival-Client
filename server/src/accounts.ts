// Guest accounts and login sessions (M5).
//   loginWeb (HTTPS) maps the device (phoneUuid = Unity's deviceUniqueIdentifier) to a stored game user id and issues a random
//   session token; the TCP login (request1002) must present that userid + logintoken pair. Before this, the user id was a hash
//   of the uuid and the TCP login trusted whatever userid the client sent.
//   Storage: <dataDir>/accounts.json {nextId, devices: {deviceKey: userId}, sessions: {token: {userId, expires}}}. Written
//   atomically (temp file + rename). Penumbra linking (redeem-code box) will add {penumbraId: userId} here later.
import crypto from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import { config } from './config.ts';

interface Store {
  nextId: number;
  devices: Record<string, number>;
  sessions: Record<string, { userId: number; expires: number }>;
  /** Penumbra user id -> game user id (link.ts). */
  penumbra?: Record<string, number>;
  /** Saves detached by a link choice (account.ts): kept on disk, recoverable by an admin. userId -> why/when. */
  detached?: Record<string, { at: number; penumbraId: number; reason: string }>;
}

const file = path.join(config.dataDir, 'accounts.json');
let store: Store | null = null;
let storeMtime = 0;

/** The accounts store; re-read when the file was changed from outside (tools, manual repair). */
function load(): Store {
  let mtime = 0;
  try {
    mtime = fs.statSync(file).mtimeMs;
  } catch { /* not written yet */ }
  if (store && mtime === storeMtime) return store;
  try {
    store = JSON.parse(fs.readFileSync(file, 'utf8')) as Store;
  } catch {
    store ??= { nextId: 1_000_001, devices: {}, sessions: {} };
  }
  storeMtime = mtime;
  return store;
}

function save() {
  const s = load();
  const now = Date.now();
  for (const [t, v] of Object.entries(s.sessions)) if (v.expires < now) delete s.sessions[t];
  fs.mkdirSync(path.dirname(file), { recursive: true });
  const tmp = `${file}.tmp`;
  fs.writeFileSync(tmp, JSON.stringify(s, null, 1));
  fs.renameSync(tmp, file);
  storeMtime = fs.statSync(file).mtimeMs;
}

/** The dev-era id (hash of the uuid): devices that already have a player file under it keep their account. */
function legacyId(key: string): number {
  let h = 0;
  for (const c of key) h = (h * 31 + c.charCodeAt(0)) >>> 0;
  return 100000 + (h % 900000);
}

/** The game user id of a device, created on first sight. */
export function deviceAccount(deviceKey: string): number {
  const s = load();
  const key = deviceKey.trim();
  if (!key) throw new Error('no device id');
  let id = s.devices[key];
  if (!id) {
    const legacy = legacyId(key);
    const taken = new Set(Object.values(s.devices));
    if (!taken.has(legacy) && fs.existsSync(path.join(config.dataDir, 'players', `${legacy}.json`))) id = legacy;
    else {
      while (taken.has(s.nextId)) s.nextId++;
      id = s.nextId++;
    }
    s.devices[key] = id;
    save();
  }
  return id;
}

/** The game user id of a device if it has one (never creates one: the login screen's link, linkwindow.ts). */
export function deviceUserOf(deviceKey: string): number | undefined {
  return load().devices[deviceKey.trim()];
}

/** Everything that points at a deleted save (admin delete): its devices (they get a new account at their next login), its
 *  Penumbra link, a detached entry and its sessions. */
export function forgetUser(userId: number) {
  const s = load();
  for (const [k, v] of Object.entries(s.devices)) if (v === userId) delete s.devices[k];
  for (const [k, v] of Object.entries(s.penumbra ?? {})) if (v === userId) delete s.penumbra![k];
  delete s.detached?.[String(userId)];
  for (const [t, v] of Object.entries(s.sessions)) if (v.userId === userId) delete s.sessions[t];
  save();
}

/** A new session token for a user (handed out by loginWeb). */
export function newSession(userId: number): string {
  const s = load();
  const token = crypto.randomBytes(24).toString('base64url');
  s.sessions[token] = { userId, expires: Date.now() + config.sessionTtlHours * 3600_000 };
  save();
  return token;
}

/** True when the token belongs to this user and is still valid; extends it (sliding expiry). */
export function checkSession(userId: number, token: string): boolean {
  const s = load();
  const sess = token ? s.sessions[token] : undefined;
  if (!sess || sess.userId !== userId || sess.expires < Date.now()) return false;
  const renewed = Date.now() + config.sessionTtlHours * 3600_000;
  if (renewed - sess.expires > 3600_000) {
    sess.expires = renewed;
    save();
  }
  return true;
}

// ---- Penumbra links (link.ts) and device moves
export function accountOfPenumbra(pid: number): number | undefined {
  return load().penumbra?.[String(pid)];
}
export function penumbraOf(userId: number): number | undefined {
  const e = Object.entries(load().penumbra ?? {}).find(([, u]) => u === userId);
  return e ? Number(e[0]) : undefined;
}
export function linkPenumbra(pid: number, userId: number) {
  const s = load();
  (s.penumbra ??= {})[String(pid)] = userId;
  save();
}
/** Record that a save lost its Penumbra link / device by a link choice (kept on disk for admin recovery). */
export function markDetached(userId: number, penumbraId: number, reason: string) {
  const s = load();
  (s.detached ??= {})[String(userId)] = { at: Date.now(), penumbraId, reason };
  save();
}
export function clearDetached(userId: number) {
  const s = load();
  if (s.detached) delete s.detached[String(userId)];
  save();
}
export function detachedSaves() {
  return { ...(load().detached ?? {}) };
}
/** Every device key that logs in as this user. */
export function devicesOfUser(userId: number): string[] {
  return Object.entries(load().devices).filter(([, u]) => u === userId).map(([k]) => k);
}
/** A device key that currently logs in as this user (the most recent one). */
export function deviceOfUser(userId: number): string | undefined {
  const e = Object.entries(load().devices).filter(([, u]) => u === userId);
  return e.length ? e[e.length - 1][0] : undefined;
}
/** Point a device at another game account and end the device's sessions (it must log in again). */
export function moveDevice(deviceKey: string, userId: number) {
  const s = load();
  const old = s.devices[deviceKey];
  s.devices[deviceKey] = userId;
  for (const [t, v] of Object.entries(s.sessions)) if (v.userId === old) delete s.sessions[t];
  save();
}
/** Admin: drop every session of a user (ban, kick). */
export function endSessions(userId: number) {
  const s = load();
  for (const [t, v] of Object.entries(s.sessions)) if (v.userId === userId) delete s.sessions[t];
  save();
}
/** Admin overview. */
export function accountStats() {
  const s = load();
  return { accounts: new Set(Object.values(s.devices)).size, devices: Object.keys(s.devices).length,
    linked: Object.keys(s.penumbra ?? {}).length, sessions: Object.keys(s.sessions).length };
}

/** Sessions replaced by a login on another device: their token stops working (no reconnect ping-pong). */
const replaced = new Set<string>();
export function revokeReplaced(token: string) {
  const s = load();
  if (s.sessions[token]) {
    delete s.sessions[token];
    save();
  }
  replaced.add(token);
  if (replaced.size > 10_000) replaced.clear();
}
export const wasReplaced = (token: string) => replaced.has(token);
