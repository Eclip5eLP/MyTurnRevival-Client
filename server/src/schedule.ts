// The endless rotations that need dates in the client's config: task events (Cfg_EventConfig) and Season Pass seasons
// (Cfg_ActiveSeason). The client reads an event's / season's open time and countdown from its config, and a row holds one window,
// so each row gets the window that is running now or comes next. One source for both users:
//   - cdn/build.py writes them into content/cfg_patches (server/tools/schedule_write.ts) for the build;
//   - live.ts recomputes them on the running server and, when a window rolls over, re-dates the served cfg.bundle.
// Events: two tracks side by side, as in the original: main events (3-14, 17, 18) each run their original length rounded to whole
// weeks (1-3 weeks); hero events (10000001-10000013) 2 weeks each. Counted from the same epoch as the summon banners (shop.ts).
// Seasons: the 12 themed seasons (10-21) one per calendar month (UTC), as active.ts currentSeason(). Task progress starts over each
// run (events.ts keys it by startDate). Adding an event = a content change; the rotation includes it at once.
import { baseTable, type Row } from './cfg.ts';

export const EPOCH = 1767571200; // 2026-01-05 00:00 UTC, a Monday (shop.ts ROTATION_EPOCH)
const WEEK = 7 * 86400;
export const MAIN_EVENTS = [3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 17, 18];
export const HERO_EVENTS = Array.from({ length: 13 }, (_, i) => 10000001 + i);
export const SEASONS = [10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21];

/** The running or next window of each id in an endless rotation. */
function windows(ids: number[], length: (id: number) => number, now: number): Map<number, [number, number]> {
  const cycle = ids.reduce((s, id) => s + length(id), 0);
  const k = Math.floor((now - EPOCH) / cycle);
  const out = new Map<number, [number, number]>();
  for (const base of [k, k + 1]) {
    let start = EPOCH + base * cycle;
    for (const id of ids) {
      const end = start + length(id);
      if (!out.has(id) && end > now) out.set(id, [start, end]);
      start = end;
    }
  }
  return out;
}

const monthStart = (m: number) => Date.UTC(Math.floor(m / 12), m % 12, 1) / 1000; // m = year * 12 + month0

/** Season of a month index (active.ts currentSeason uses the same). */
export const seasonOfMonth = (m: number) => SEASONS[((m % SEASONS.length) + SEASONS.length) % SEASONS.length];

export interface Schedule {
  events: Record<string, Row>;
  seasons: Record<string, Row>;
  /** Identifies this set of windows: when it changes, the served config needs new dates. */
  key: string;
  /** Start of the most recent window (unix s): names the live config version. */
  latest: number;
}

/** The running / next window of every event and season as text, for loginWeb: "e:<id>:<start>:<end>" and
 *  "s:<id>:<begin>:<end>:<year>:<month>", joined with ";". The Unity port puts these into its config tables at every login
 *  (Revival/LiveSchedule.cs), so the rotation runs by itself: no content update, download or deploy when a window rolls over. */
export function scheduleText(now?: number): string {
  const s = schedule(now);
  return [...Object.entries(s.events).map(([id, r]) => `e:${id}:${r.startDate}:${r.endDate}`),
    ...Object.entries(s.seasons).map(([id, r]) => `s:${id}:${r.beginDate}:${r.endDate}:${r.year}:${r.month}`)].join(';');
}

export function schedule(now = Math.floor(Date.now() / 1000)): Schedule {
  const evBase: Record<string, Row> = {};
  for (const r of Object.values(baseTable('Cfg_EventConfig_Json'))) evBase[String(r.eventId)] = r;
  const n = (v: unknown) => Number(v) || 0;
  const mainLen = (id: number) => {
    const r = evBase[id];
    const days = (n(r.endDate) - n(r.startDate)) / 86400;
    return Math.max(1, Math.min(3, Math.round(days / 7))) * WEEK;
  };
  const events: Record<string, Row> = {};
  const starts: number[] = [];
  for (const [ids, len] of [[MAIN_EVENTS, mainLen], [HERO_EVENTS, () => 2 * WEEK]] as [number[], (id: number) => number][]) {
    for (const [id, [s, e]] of windows(ids, len, now)) {
      events[id] = { ...evBase[id], startDate: s, endDate: e, bufferDate: e };
      if (s <= now) starts.push(s);
    }
  }
  const seBase: Record<string, Row> = {};
  for (const r of Object.values(baseTable('Cfg_ActiveSeason_Json'))) seBase[String(r.season)] = r;
  const d = new Date(now * 1000);
  const cur = d.getUTCFullYear() * 12 + d.getUTCMonth();
  const seasons: Record<string, Row> = {};
  for (let m = cur; m < cur + SEASONS.length; m++) {
    const id = seasonOfMonth(m);
    const a = monthStart(m);
    const row: Row = { ...seBase[id], beginDate: a, endDate: monthStart(m + 1), year: Math.floor(m / 12), month: (m % 12) + 1 };
    // 16-21: our own banners (tools/season_banners.py) carry the season's name: no "Season N" caption
    if (id >= 16) Object.assign(row, { bgImg_language: `activeSeason_bgImg_${id}`, markVisible_language: 'activeSeason_markVisible_1' });
    seasons[id] = row;
  }
  starts.push(monthStart(cur));
  const key = JSON.stringify([Object.entries(events).map(([k, r]) => [k, r.startDate]), Object.entries(seasons).map(([k, r]) => [k, r.beginDate])]);
  return { events, seasons, key, latest: Math.max(...starts) };
}
