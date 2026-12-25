// Planned maintenance (admin page): at a set time the server closes, optionally a prepared release is installed, a gift is mailed, and
// it opens again. The news entry (usercenter getNewNotify: game and website) and the in-game banner follow from the plan's state; every
// text is part of the plan and editable on the admin page (`Texts`).
//   planned -> deploying (with "install the release") -> closed -> done
// The plan is in <dataDir>/admin/plan.json, so a restart (the deploy itself) carries on where it was. The server cannot replace its own
// container: it leaves deploy/request.json, and deploy/release.sh on the host (cron, every minute) installs the release and writes
// deploy/result.json; deploy/ready.json is the release waiting there (deploy/deploy.py --prepare).
import fs from 'node:fs';
import path from 'node:path';
import { config } from './config.ts';
import { log } from './log.ts';
import { sessions } from './game.ts';
import { allPlayers, savePlayer, type PlayerRecord } from './players.ts';
import { sendMail } from './mail.ts';
import type { ItemGrant } from './awards.ts';
import { pauseBattles, resumeBattles } from './battle.ts';
import { setMaintenance, maintenance, addNotice } from './admin.ts';

const MIN = 60_000;
/** No new matches in the last minutes before the start, so that most battles are over by then (the rest is paused). */
export const NO_MATCHES = 10 * MIN;
const BANNER = 60 * MIN; // the in-game banner runs this long before the start
const PICKED_UP = 3 * MIN, INSTALLED = 15 * MIN; // how long the host may take to start / to finish installing
const TOO_LATE = 60 * MIN; // the server was off at the planned time: do not start this much later
const SHOWN_AFTER = 3 * 24 * 60 * MIN; // "Maintenance complete" stays in the news

export interface Plan {
  id: string;
  at: number;
  /** Length: the planned end, or with `untilInstalled` only the estimate in the news. 0 = until it is ended by hand. */
  minutes: number;
  install: boolean;
  untilInstalled: boolean;
  gift: ItemGrant[];
  /** Missing: a plan from before 2026-12-23. */
  texts?: Texts;
  /** The "complete" entry is in the news list. */
  posted?: boolean;
  state: 'planned' | 'deploying' | 'closed' | 'done' | 'cancelled';
  doneAt?: number;
  installed?: { ok: boolean; text: string };
  mailed?: number;
  by: string;
}

const dir = path.join(config.dataDir, 'admin');
const hostDir = path.join(dir, 'deploy');
const planFile = path.join(dir, 'plan.json');
const read = <T>(f: string): T | null => {
  try {
    return JSON.parse(fs.readFileSync(f, 'utf8')) as T;
  } catch {
    return null;
  }
};
function write(f: string, v: unknown) {
  fs.mkdirSync(path.dirname(f), { recursive: true });
  fs.writeFileSync(`${f}.tmp`, JSON.stringify(v, null, 1));
  fs.renameSync(`${f}.tmp`, f);
}
const host = (name: 'ready' | 'request' | 'running' | 'result') => path.join(hostDir, `${name}.json`);

let plan: Plan | null | undefined;
export const currentPlan = (): Plan | null => (plan === undefined ? (plan = read<Plan>(planFile)) : plan);
/** A plan that cannot be written still runs to its end (this server remembers it). */
const save = () => {
  try {
    write(planFile, plan);
  } catch (e) {
    log.warn(`maintenance: plan not saved (${(e as Error).message})`);
  }
};
const active = (p = currentPlan()) => !!p && (p.state === 'planned' || p.state === 'deploying' || p.state === 'closed');
/** The release waiting on the host, for the admin page. */
export const preparedRelease = () => read<{ commit: string; at: string; client?: string; website?: number }>(host('ready'));

// ------------------------------------------------------------------------------------------------ what players see
const day = (t: number) => new Date(t).toLocaleDateString('en-GB', { day: 'numeric', month: 'long', timeZone: 'UTC' });
const clock = (t: number) => `${new Date(t).toLocaleTimeString('en-GB', { hour: '2-digit', minute: '2-digit', timeZone: 'UTC' })} UTC`;
const about = (min: number) => (min % 60 ? `${min} minutes` : min === 60 ? 'an hour' : `${min / 60} hours`);

/** Everything players read about a maintenance. Filled in by `defaultTexts`, shown and editable on the admin page before and while it is
 * planned. An empty title (or banner) = not shown. */
export interface Texts {
  planned: Entry;
  running: Entry;
  /** Goes into the ordinary news list when the server opens (admin.ts addNotice). */
  done: Entry;
  /** The gift's mail. */
  mail: Entry;
  banner: string;
}
interface Entry { title: string; content: string }
const DONE_TITLE = 'Maintenance complete';

export function defaultTexts(p: Pick<Plan, 'at' | 'minutes' | 'gift'>): Texts {
  const text = (...lines: (string | false | 0)[]) => lines.filter(Boolean).join('\n\n');
  return {
    planned: { title: `Maintenance on ${day(p.at)}`, content: text(
      `The server goes down for maintenance on ${day(p.at)} at ${clock(p.at)}${p.minutes ? `, for about ${about(p.minutes)}` : ''}.`,
      `New matches stop ${NO_MATCHES / MIN} minutes before. Battles still running then are paused and go on afterwards.`,
      p.gift.length && 'Everyone gets a small gift by mail afterwards.') },
    running: { title: 'Maintenance in progress', content: text(
      `The server is down for maintenance${p.minutes ? ` until about ${clock(p.at + p.minutes * MIN)}` : ''}.`,
      'Running battles are paused and go on afterwards.', p.gift.length && 'Everyone gets a small gift by mail afterwards.') },
    done: { title: DONE_TITLE, content: text('The server is back online. Thank you for your patience!', p.gift.length && 'A small gift is waiting in your mailbox.') },
    mail: { title: 'Thank you for your patience', content: 'The maintenance is complete. Here is a small gift for the wait. Have fun!' },
    banner: `Maintenance at ${clock(p.at)}. New matches stop ${NO_MATCHES / MIN} minutes before.`,
  };
}
const textsOf = (p: Plan) => p.texts ?? defaultTexts(p);

/** The announcement / "in progress" entry, above the news list. What comes afterwards is an ordinary entry of that list. */
export function maintenanceNotice(): Record<string, string>[] {
  const p = currentPlan();
  if (!active(p)) return [];
  const x = textsOf(p!)[p!.state === 'planned' ? 'planned' : 'running'];
  return x.title ? [{ ty: '1', ...x, startDate: '0', endDate: '4102444800', image: '' }] : [];
}
/** The server is open again: the "complete" entry joins the news list. As it came it goes after three days; one of your own stays. A release
 * that was not installed must not be announced, so then only the default text. */
function postDone(p: Plan) {
  const x = p.installed?.ok === false ? defaultTexts(p).done : textsOf(p).done;
  if (x.title) addNotice({ ...x, endDate: x.title === DONE_TITLE ? String(Math.floor(((p.doneAt ?? Date.now()) + SHOWN_AFTER) / 1000)) : '' });
  p.posted = true;
  save();
}

/** The login dialog's text while a planned maintenance runs ('' = none runs). */
export const maintenanceText = () => (currentPlan()?.state === 'deploying' || currentPlan()?.state === 'closed' ? textsOf(currentPlan()!).running.content.split('\n')[0] : '');

/** The scrolling banner in the game (response1002 marquees / push 2401): the client shows it by itself in its time window. */
export function marquees() {
  const p = currentPlan();
  if (p?.state !== 'planned' || !textsOf(p).banner) return [];
  return [{ mId: p.id, st: Math.floor((p.at - BANNER) / 1000), et: Math.floor(p.at / 1000), interval: 90, priority: 1, repeat: 0, msg: textsOf(p).banner }];
}
const toAll = (cmd: number, body: Record<string, unknown>) => { for (const s of sessions) if (s.userId) s.send(cmd, body); };

/** Shortly before the start: no new matches. */
export const matchesStopped = (now = Date.now()) => currentPlan()?.state === 'planned' && now > currentPlan()!.at - NO_MATCHES;

// ------------------------------------------------------------------------------------------------ admin page
export function planMaintenance(by: string, x: Pick<Plan, 'at' | 'minutes' | 'install' | 'untilInstalled' | 'gift' | 'texts'>): Plan | { error: string } {
  if (active() && currentPlan()!.state !== 'planned') return { error: 'a maintenance is running' };
  if (!(x.at > Date.now())) return { error: 'the time is in the past' };
  if (x.untilInstalled && !x.install) return { error: '"only as long as needed" needs a release to install' };
  if (x.install && !preparedRelease()) return { error: 'no release is prepared (deploy/deploy.py --prepare)' };
  const next: Plan = { id: `m${Date.now()}`, ...x, state: 'planned', by };
  try {
    write(planFile, next);
  } catch (e) {
    return { error: `the plan could not be saved: ${(e as Error).message}` };
  }
  cancelPlan();
  plan = next;
  save();
  showBanner();
  return plan;
}
const showBanner = () => { for (const marquee of marquees()) toAll(2401, { marquee }); };
/** New wording for a maintenance that is planned or running. */
export function editTexts(texts: Texts): boolean {
  if (!active()) return false;
  plan!.texts = texts;
  save();
  if (plan!.state === 'planned') {
    toAll(2402, { mId: plan!.id });
    showBanner();
  }
  return true;
}
export function cancelPlan(): boolean {
  if (currentPlan()?.state !== 'planned') return false;
  plan!.state = 'cancelled';
  save();
  toAll(2402, { mId: plan!.id });
  return true;
}
/** "End maintenance": also ends a planned one early (gift and news as usual). */
export function endMaintenance(): string {
  const p = currentPlan();
  if (p?.state === 'deploying') return 'a release is being installed; the server opens when that is done';
  if (p?.state === 'closed') finish(p);
  else open();
  return '';
}
export function startMaintenance() {
  setMaintenance(true);
  pauseBattles(maintenance().whitelist);
}
function open() {
  resumeBattles();
  setMaintenance(false);
}

// ------------------------------------------------------------------------------------------------ the steps
function finish(p: Plan) {
  // Everyone once, also when the server stops half-way: each save remembers the last maintenance it got the gift of.
  if (p.gift.length) {
    let count = 0;
    const mail = textsOf(p).mail;
    for (const q of allPlayers() as (PlayerRecord & { maintGift?: string })[]) {
      if (q.maintGift === p.id) continue;
      q.maintGift = p.id;
      sendMail(q, mail.title, mail.content, p.gift);
      savePlayer(q);
      count++;
    }
    p.mailed = (p.mailed ?? 0) + count;
  }
  p.state = 'done';
  p.doneAt = Date.now();
  save();
  postDone(p);
  open();
  log.info(`maintenance ${p.id} done${p.installed ? `, release: ${p.installed.ok ? 'installed' : `NOT installed (${p.installed.text})`}` : ''}, gifts: ${p.mailed ?? 0}`);
}

export function tick(now = Date.now()) {
  const p = currentPlan();
  if (!p || !active(p)) return;
  if (p.state === 'planned') {
    if (now < p.at) return;
    if (now > p.at + TOO_LATE) {
      log.warn(`maintenance ${p.id} was due ${new Date(p.at).toISOString()}: too late, cancelled`);
      return void cancelPlan();
    }
    p.state = p.install ? 'deploying' : 'closed';
    save();
    log.info(`maintenance ${p.id} starts`);
    startMaintenance();
    if (p.install) {
      try {
        fs.rmSync(host('result'), { force: true });
        write(host('request'), { id: p.id });
      } catch (e) {
        p.installed = { ok: false, text: `the installer could not be asked: ${(e as Error).message}` };
      }
    }
    return;
  }
  if (p.state === 'deploying') {
    const r = read<{ id: string; ok: boolean; text?: string }>(host('result'));
    if (p.installed) { /* could not even be asked */ } else if (r?.id === p.id) p.installed = { ok: !!r.ok, text: String(r.text ?? '') };
    else if (fs.existsSync(host('request')) && now > p.at + PICKED_UP) {
      fs.rmSync(host('request'), { force: true });
      p.installed = { ok: false, text: 'the installer on the server did not start (deploy/release.sh, cron)' };
    } else if (now > p.at + INSTALLED) p.installed = { ok: false, text: 'the installer on the server did not finish' };
    else return;
    p.state = 'closed';
    save();
    if (!p.installed.ok) log.warn(`maintenance ${p.id}: release not installed: ${p.installed.text}`);
  }
  if ((p.untilInstalled && p.installed) || (!p.untilInstalled && p.minutes && now >= p.at + p.minutes * MIN)) finish(p);
}

export function startMaintenancePlans() {
  const p = currentPlan();
  if (p?.state === 'done' && !p.posted) postDone(p);
  setInterval(() => {
    try {
      tick();
    } catch (e) {
      log.warn(`maintenance: ${(e as Error).stack}`);
    }
  }, 1000).unref();
}
