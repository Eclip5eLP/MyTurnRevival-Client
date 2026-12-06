// Draft mode pool by weekday (live report 2026-12-06, a Sunday: "can't change talents in draft mode", 11 x response1482 errcode 1).
// duelModeDailyPlay = "7;1" counts DayOfWeek + 1 (1 Sunday ... 7 Saturday): Saturday and Sunday are Random Pool days (talents can
// be chosen), Monday to Friday Today's Pool.
//   npx tsx tools/test_peak_pool.ts
delete process.env.MT_PEAK_POOL;
const { isRandomPool } = await import('../src/peak.ts');
const days = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'];
const checks: [string, boolean][] = [];
for (let i = 0; i < 7; i++) {
  const d = new Date(Date.UTC(2026, 11, 6 + i, 12)); // 2026-12-06 is a Sunday
  const want = i === 0 || i === 6;
  checks.push([`${days[d.getUTCDay()]}: ${isRandomPool(d) ? 'Random Pool' : "Today's Pool"}`, isRandomPool(d) === want]);
}
for (const [x, ok] of checks) console.log(ok ? 'ok  ' : 'FAIL', x);
process.exit(checks.every((c) => c[1]) ? 0 : 1);
