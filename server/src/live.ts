// Live re-dating: keeps the event and Season Pass dates in the served config current without a content build.
// The client takes an event's / season's dates from cfg.bundle, so when a window of the rotation (schedule.ts) rolls over, the
// server writes the new dates into a copy of the built cfg.bundle and serves it from an overlay with a new content version:
//   1. cdn/build.py left room after the live tables (Cfg_EventConfig, Cfg_ActiveSeason, Cfg_GlobalConfig; JSON allows trailing
//      spaces) and wrote their size and first bytes to <cdn>/live_slots.json, plus the schedule it built with to schedule_key.txt;
//   2. here: unpack the bundle (unityfs.ts), overwrite the three texts in place (same length: nothing else moves), pack it,
//      write <data>/live/res/Assetbundles/Android/{assets/hotres/cfg.bundle, updateFiles} and resversion.txt;
//   3. the version becomes <built version>.<days since the rotation epoch of the newest window>; Cfg_GlobalConfig.version inside
//      the bundle says the same (the client wipes its downloads when the two differ), getSvrList hands it out, and the CDN
//      (cdn.ts) serves the overlay first. Clients pick it up at their next login: a ~3 MB update of cfg.bundle alone.
// The server's own tables follow the schedule all the time (cfg.ts overrides), whether or not an overlay is needed.
// MT_LIVE_OFFSET (seconds, tests only) shifts the schedule's clock.
import crypto from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import { config } from './config.ts';
import { setOverride, table } from './cfg.ts';
import { log } from './log.ts';
import { schedule, EPOCH, setLaunchStarts } from './schedule.ts';
import { readUnityFS, writeUnityFS } from './unityfs.ts';

const CFG = 'assets/hotres/cfg.bundle';
export const liveRoot = () => path.join(config.dataDir, 'live', 'res');
const builtVersion = config.resVersion;
let applied = '';

interface Slots { version: string; tables: Record<string, { length: number; prefix: string }> }

/** When each launch event began: the first time this server ran with it (schedule.ts LAUNCHES). */
const launchFile = path.join(config.dataDir, 'launches.json');
let launches: Record<string, number> | null = null;
setLaunchStarts((event) => {
  if (!launches) {
    try {
      launches = JSON.parse(fs.readFileSync(launchFile, 'utf8')) as Record<string, number>;
    } catch (err) {
      if ((err as NodeJS.ErrnoException).code !== 'ENOENT') throw err; // unreadable: never start an event anew
      launches = {};
    }
  }
  if (!launches[event]) {
    launches[event] = Math.floor(Date.now() / 1000);
    fs.mkdirSync(config.dataDir, { recursive: true });
    fs.writeFileSync(`${launchFile}.tmp`, JSON.stringify(launches));
    fs.renameSync(`${launchFile}.tmp`, launchFile);
    log.info(`launch event ${event} begins`);
  }
  return launches[event];
});

/** Bring the schedule up to date; returns the content version clients should have. */
export function refreshLive(now = Math.floor(Date.now() / 1000) + Number(process.env.MT_LIVE_OFFSET ?? 0)): string {
  const s = schedule(now);
  setOverride('Cfg_EventConfig_Json', s.events);
  setOverride('Cfg_ActiveSeason_Json', s.seasons);
  const cdn = path.resolve(config.cdnRoot);
  let slots: Slots;
  let builtKey: string;
  try {
    slots = JSON.parse(fs.readFileSync(path.join(cdn, 'live_slots.json'), 'utf8'));
    builtKey = fs.readFileSync(path.join(cdn, 'schedule_key.txt'), 'utf8').trim();
  } catch {
    return config.resVersion; // a CDN built before live re-dating: nothing to do
  }
  if (s.key === builtKey) {
    if (applied !== 'built') {
      fs.rmSync(liveRoot(), { recursive: true, force: true });
      config.resVersion = builtVersion;
      applied = 'built';
    }
    return config.resVersion;
  }
  const version = `${slots.version}.${Math.floor((s.latest - EPOCH) / 86400)}`;
  if (applied === version) return version;
  try {
    writeOverlay(cdn, slots, version);
    config.resVersion = version;
    applied = version;
    log.info(`live config ${version}: events and seasons re-dated`);
  } catch (err) {
    log.warn(`live config ${version} failed, serving ${config.resVersion}: ${(err as Error).message}`);
  }
  return config.resVersion;
}

function writeOverlay(cdn: string, slots: Slots, version: string) {
  const bundle = readUnityFS(fs.readFileSync(path.join(cdn, 'Assetbundles', 'Android', CFG)));
  const texts: Record<string, Record<string, unknown>> = {
    Cfg_EventConfig_Json: table('Cfg_EventConfig_Json'),
    Cfg_ActiveSeason_Json: table('Cfg_ActiveSeason_Json'),
    Cfg_GlobalConfig_Json: { ...table('Cfg_GlobalConfig_Json'), version: { id: 'version', value: version } },
  };
  for (const [name, slot] of Object.entries(slots.tables)) {
    const rows = texts[name];
    if (!rows) continue;
    const json = Buffer.from(JSON.stringify(rows), 'utf8');
    if (json.length > slot.length) throw new Error(`${name}: ${json.length} B does not fit its ${slot.length} B slot`);
    const head = Buffer.alloc(4);
    head.writeInt32LE(slot.length);
    const at = bundle.data.indexOf(Buffer.concat([head, Buffer.from(slot.prefix, 'utf8')]));
    if (at < 0) throw new Error(`${name}: slot not found in cfg.bundle`);
    bundle.data.fill(0x20, at + 4, at + 4 + slot.length);
    json.copy(bundle.data, at + 4);
  }
  const packed = writeUnityFS(bundle);
  const md5 = crypto.createHash('md5').update(packed).digest('hex');
  const dir = path.join(liveRoot(), 'Assetbundles', 'Android');
  fs.mkdirSync(path.join(dir, path.dirname(CFG)), { recursive: true });
  fs.writeFileSync(path.join(dir, CFG + '.tmp'), packed);
  fs.renameSync(path.join(dir, CFG + '.tmp'), path.join(dir, CFG));
  // updateFiles: the built list with the new version line and the new cfg.bundle entry (the list always has cfg.bundle)
  const lines = fs.readFileSync(path.join(cdn, 'Assetbundles', 'Android', 'updateFiles'), 'utf8').split('\n').filter(Boolean);
  const entry = `${CFG}|${md5}|${packed.length}|${md5}`;
  const out = [version, ...lines.slice(1).filter((l) => !l.startsWith(CFG + '|')), entry];
  fs.writeFileSync(path.join(dir, 'updateFiles'), out.join('\n') + '\n');
  fs.writeFileSync(path.join(liveRoot(), 'resversion.txt'), version + '\n');
}

/** Check at startup and then every 10 minutes. */
export function startLive() {
  refreshLive();
  setInterval(() => refreshLive(), 10 * 60_000).unref();
}
