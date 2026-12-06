// The rotation the Unity port gets at login (loginWeb "schedule", schedule.ts scheduleText): for every hour of three years one
// main event, one hero event and one season are running, in the text exactly as the server's own tables have them.
import { schedule, scheduleText, MAIN_EVENTS, HERO_EVENTS } from '../src/schedule.ts';
const t0 = Math.floor(Date.now() / 1000);
let bad = 0, n = 0; const runs = new Map<string, Set<number>>();
for (let t = t0; t < t0 + 3 * 365 * 86400; t += 3600) {
  n++;
  const s = schedule(t);
  const rows = scheduleText(t).split(';').map((x) => x.split(':'));
  const on = rows.filter((r) => Number(r[2]) <= t && t < Number(r[3]));
  const main = on.filter((r) => r[0] === 'e' && MAIN_EVENTS.includes(Number(r[1])));
  const hero = on.filter((r) => r[0] === 'e' && HERO_EVENTS.includes(Number(r[1])));
  const season = on.filter((r) => r[0] === 's');
  const same = rows.every((r) => r[0] === 'e' ? s.events[r[1]].startDate === Number(r[2]) && s.events[r[1]].endDate === Number(r[3])
    : s.seasons[r[1]].beginDate === Number(r[2]) && s.seasons[r[1]].endDate === Number(r[3]));
  if (main.length !== 1 || hero.length !== 1 || season.length !== 1 || !same) bad++;
  for (const r of on) (runs.get(r[0] + r[1]) ?? runs.set(r[0] + r[1], new Set()).get(r[0] + r[1])!).add(Number(r[2]));
}
const all = MAIN_EVENTS.length + HERO_EVENTS.length + 12, least = Math.min(...[...runs.values()].map((x) => x.size));
const ok = bad === 0 && runs.size === all && least >= 2;
console.log(`${ok ? 'ok  ' : 'FAIL'} ${n} hours: ${bad} wrong; ${runs.size}/${all} events and seasons ran, each at least ${least} times; text ${scheduleText(t0).length} B`);
process.exit(ok ? 0 : 1);
