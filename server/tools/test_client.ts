// Helpers for tests with scripted players: a server of its own (free ports, an empty data folder) and a client that speaks the protocol.
import { spawn, type ChildProcess } from 'node:child_process';
import fs from 'node:fs';
import net from 'node:net';
import os from 'node:os';
import path from 'node:path';
import { Lv1Msg, msgType, root } from '../src/proto.ts';
import '../src/lobby_proto.ts';

export const sleep = (ms: number) => new Promise((r) => setTimeout(r, ms));
let failures = 0;
export const check = (ok: boolean, what: string) => { console.log(`${ok ? 'ok  ' : 'FAIL'} ${what}`); if (!ok) failures++; };
export const failed = () => failures;

export class Server {
  dir = fs.mkdtempSync(path.join(os.tmpdir(), 'mt-test-'));
  proc?: ChildProcess;
  constructor(public base: number, public env: Record<string, string> = {}) {}
  async start() {
    const b = this.base;
    this.proc = spawn(process.execPath, ['--import', 'tsx', 'src/index.ts'], { stdio: ['ignore', fs.openSync(path.join(this.dir, 'log.txt'), 'a'), 'inherit'], windowsHide: true,
      env: { ...process.env, MT_DATA_DIR: this.dir, MT_MAX_CONN_PER_IP: '40', MT_USERCENTER_PORT: `${b}`, MT_GAME_PORT: `${b + 1}`, MT_CDN_PORT: `${b + 2}`, MT_WS_PORT: `${b + 3}`, MT_ADMIN_PORT: `${b + 4}`, ...this.env } });
    process.once('exit', () => this.proc?.kill()); // also when a test fails
    for (let i = 0; i < 100; i++) {
      await sleep(200);
      if (await new Promise((r) => { const s = net.connect(b + 1, '127.0.0.1', () => { s.destroy(); r(true); }); s.on('error', () => r(false)); })) return;
    }
    throw new Error('the server did not start');
  }
  /** A player's save file (as the server wrote it). */
  save(uid: number) { return JSON.parse(fs.readFileSync(path.join(this.dir, 'players', `${uid}.json`), 'utf-8')); }
  async stop() {
    const p = this.proc!;
    const gone = new Promise((r) => p.once('exit', r));
    p.kill();
    await gone;
  }
  async end() { await this.stop(); fs.rmSync(this.dir, { recursive: true, force: true }); }
}

export interface Frame { cmd: number; err: number; body: any } // eslint-disable-line
/** A post (google.protobuf.Any) as an object. */
export const any = (x: { type_url: string; value: Uint8Array }) => {
  const t = root.lookupType(x.type_url.split('/').pop()!);
  return { kind: t.name, ...t.toObject(t.decode(x.value), { longs: Number, defaults: true }) } as Record<string, any>; // eslint-disable-line
};

export class Player {
  sock!: net.Socket;
  uid = 0;
  frames: Frame[] = [];
  constructor(public server: Server, public name: string) {}
  async login() {
    const r = await fetch(`http://127.0.0.1:${this.server.base}/usercenter/loginWeb`, { method: 'POST', headers: { 'content-type': 'application/json' },
      body: JSON.stringify({ phoneUuid: `test-${this.name}`, uuid: '', svrId: 1, channel: 'ch_2000', language: 'English' }) });
    const { userId, loginToken } = (await r.json()) as { userId: number; loginToken: string };
    this.uid = userId;
    this.frames = [];
    this.sock = net.connect(this.server.base + 1, '127.0.0.1');
    this.sock.on('error', () => {});
    let buf = Buffer.alloc(0);
    this.sock.on('data', (c) => {
      buf = Buffer.concat([buf, c]);
      while (buf.length >= 4 && buf.length >= buf.readInt32BE(0)) {
        const len = buf.readInt32BE(0);
        const env = Lv1Msg.toObject(Lv1Msg.decode(buf.subarray(4, len)), { defaults: true }) as { fields: { cmdid: number; errcode: number }; lv2Msg: Uint8Array };
        buf = buf.subarray(len);
        const t = msgType('response', env.fields.cmdid);
        this.frames.push({ cmd: env.fields.cmdid, err: env.fields.errcode, body: t ? t.toObject(t.decode(env.lv2Msg ?? new Uint8Array()), { longs: Number, defaults: true }) : {} });
      }
    });
    await this.req(1002, { pid: 1002, userid: userId, logintoken: loginToken, languageStr: 'English', nickName: this.name });
    return this;
  }
  logout() { this.sock.destroy(); }
  send(cmd: number, body: Record<string, unknown>) {
    const t = msgType('request', cmd)!;
    const env = Lv1Msg.encode(Lv1Msg.fromObject({ fields: { uid: '1', cmdid: cmd }, lv2Msg: t.encode(t.fromObject(body)).finish() })).finish();
    const f = Buffer.alloc(4 + env.length);
    f.writeInt32BE(f.length, 0);
    Buffer.from(env).copy(f, 4);
    this.sock.write(f);
  }
  /** The first frame of `cmd` matching `pred` among those not taken yet; waits for it. It and the earlier ones of `cmd` are taken. */
  async wait(cmd: number, pred: (f: Frame) => boolean = () => true, ms = 5000): Promise<Frame> {
    for (const end = Date.now() + ms; ;) {
      const i = this.frames.findIndex((f) => f.cmd === cmd && pred(f));
      if (i >= 0) { const f = this.frames[i]; this.frames = this.frames.filter((x, j) => x.cmd !== cmd || j > i); return f; }
      if (Date.now() > end) throw new Error(`${this.name}: no ${cmd} within ${ms} ms`);
      await sleep(15);
    }
  }
  async req(cmd: number, body: Record<string, unknown>) {
    this.frames = this.frames.filter((f) => f.cmd !== cmd);
    this.send(cmd, body);
    return this.wait(cmd);
  }
  has(cmd: number, pred: (f: Frame) => boolean = () => true) { return this.frames.some((f) => f.cmd === cmd && pred(f)); }
  async feed(circle = 3) { return ((await this.req(1933, { page: 0, cricleType: circle })).body.tweets as []).map(any); }
  deck() { return this.req(1914, { ty: 1, lupIdx: 0, friendId: 0, iType: 3 }); }
}
