// Featured summons: after a gold hero that is not the featured one, the next gold hero is always the featured one.
// Rank: whoever reached rank 11 last month gets +1 extra win point per win until rank 11 is reached again.
import { loadPlayer, type PlayerRecord } from '../src/players.ts';
import { draw, activePools, shopOf } from '../src/shop.ts';
import { table } from '../src/cfg.ts';
import { applyResult, rankOf, seasonKeyNow, STANDARD, RANKED } from '../src/arena.ts';
const base = loadPlayer(Number(process.argv[2]) || 1000015)!;
const checks: [string, boolean][] = [];
const n = Number;

const pool = activePools(base).find((x) => n(x.row.cardPoolType) === 4)!.row;
const up = pool.upGoldList as number[];
const p = structuredClone(base);
shopOf(p).upNext = {};
let wrong = 0, total = 0, broken = 0, owed = false;
for (let i = 0; i < 4000; i++) {
  for (const it of p.items) if ([120608, 120601].includes(it.itemid)) it.itemnum = 99999;
  shopOf(p).poolDraws = {};
  const before = shopOf(p).upNext![4] ?? false;
  if (before !== owed) broken++;
  const r = draw(p, n(pool.id), 1) as { awards: { awardId: number }[] };
  const row = Object.values(table('Cfg_Draw_Json')).find((x) => n(x.award) === r.awards[0].awardId && [n(pool.singDraw), n(pool.ensureGoldDraw)].includes(n(x.drawId)))!;
  const got = shopOf(p).records[0].itemid;
  if (n(row.guarantyRatioType) < 1) continue; // not a gold hero: must not touch the guarantee
  total++;
  const isUp = up.includes(got);
  if (owed && !isUp) broken++;
  owed = !isUp;
  if (!isUp) wrong++;
}
checks.push([`${total} gold heroes, ${wrong} not the featured one, never two in a row`, total > 100 && wrong > 10 && broken === 0]);

const prev = () => { const d = new Date(); d.setUTCDate(1); d.setUTCMonth(d.getUTCMonth() - 1); return `${d.getUTCFullYear()}${String(d.getUTCMonth() + 1).padStart(2, '0')}`; };
for (const mode of [STANDARD, RANKED]) {
  const win = (max: number, season = prev()) => {
    const q = structuredClone(base) as PlayerRecord;
    const rec = rankOf(q, mode);
    Object.assign(rec, { score: Math.max(0, max - 3), maxScore: max, season, streak: 0 }); // fell a little below the best
    applyResult(q, mode, true, true);
    return { q, rec: rankOf(q, mode) };
  };
  const a = win(55);
  checks.push([`mode ${mode}: reached rank 11 last month: first win +2`, a.rec.season === seasonKeyNow() && a.rec.score === 2]);
  checks.push([`mode ${mode}: only rank 10 last month: first win +1`, win(54).rec.score === 1]);
  checks.push([`mode ${mode}: rank 11 two seasons ago: +1`, win(60, '202501').rec.score === 1]);
  Object.assign(a.rec, { score: 54, maxScore: 55, streak: 0 });
  applyResult(a.q, mode, true, true);
  checks.push([`mode ${mode}: rank 11 reached again this month: no extra point`, rankOf(a.q, mode).score === 55]);
}
for (const [x, ok] of checks) console.log(ok ? 'ok  ' : 'FAIL', x);
process.exit(checks.every((c) => c[1]) ? 0 : 1);
