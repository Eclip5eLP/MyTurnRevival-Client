// Unreleased content (tools/content_progression.py, run: npx tsx tools/test_bronze_progression.ts): bronze heroes in summons and hero level stats.
// - every rotating/standing pool's pull table has the bronze-hero row (~20% of single pulls), and pulls really give them;
// - Cfg_HeroLvUp: HP +1% per level up (rounded), Attack +1 at levels 5, 10 and 15, for every hero.
import { table, baseTable } from '../src/cfg.ts';
import { draw, activePools } from '../src/shop.ts';
import type { PlayerRecord } from '../src/players.ts';

const n = (v: unknown) => Number(v) || 0;
const checks: [string, boolean][] = [];
const items = table('Cfg_Item_Json'), heroes = table('Cfg_Hero_Json');
const bronzeHero = (id: number) => n(items[id]?.itemType) === 3 && n(heroes[n(items[id]?.para1)]?.rare) === 1;

for (const { row } of activePools()) {
  const rows = Object.values(table('Cfg_Draw_Json')).filter((r) => n(r.drawId) === n(row.singDraw));
  const total = rows.reduce((s, r) => s + n(r.dropWeight), 0);
  const br = rows.find((r) => n(r.award) === 9910);
  checks.push([`pool ${row.id}: bronze-hero row ${br ? ((100 * n(br.dropWeight)) / total).toFixed(1) : 0}% of table ${row.singDraw}`,
    !!br && Math.abs(n(br.dropWeight) / total - 0.2) < 0.001]);
  const p = { userId: 1, items: [{ itemid: 120601, itemnum: 1e9 }], roles: [], equips: [] } as unknown as PlayerRecord;
  let got = 0, pulls = 0;
  for (let i = 0; i < 200; i++) {
    (p as unknown as { shop?: { poolDraws: Record<string, number>; records: unknown[] } }).shop = undefined;
    const r = draw(p, n(row.id), 2) as { err: number; awards?: { award: { originAward?: { bagitem?: { itemid: number } } } }[] };
    if (r.err) break;
    for (const a of r.awards!) { pulls++; if (bronzeHero(n(a.award.originAward?.bagitem?.itemid))) got++; }
  }
  checks.push([`pool ${row.id}: ${got}/${pulls} pulls were bronze heroes`, pulls === 2000 && got / pulls > 0.14 && got / pulls < 0.23]);
}

const base = baseTable('Cfg_HeroLvUp_Json'), lv = table('Cfg_HeroLvUp_Json');
let bad = 0;
for (const [k, r] of Object.entries(base)) {
  const l = n(r.heroLv), x = lv[k];
  const hp = Math.round(n(r.hpMax) * (1 + (l - 1) / 100) + 1e-9), atk = n(r.attack) + [5, 10, 15].filter((t) => l >= t).length;
  if (n(x?.hpMax) !== hp || n(x?.attack) !== atk) bad++;
}
const sq = (l: number) => `${lv[110001 * 100 + l]?.hpMax}/${lv[110001 * 100 + l]?.attack}`;
checks.push([`Cfg_HeroLvUp: ${Object.keys(base).length - bad}/${Object.keys(base).length} rows as planned; Squire lv1 ${sq(1)}, lv5 ${sq(5)}, lv10 ${sq(10)}`,
  bad === 0 && sq(1) === '106/10' && sq(10) === '116/12']);

for (const [x, ok] of checks) console.log(ok ? 'ok  ' : 'FAIL', x);
process.exit(checks.every((c) => c[1]) ? 0 : 1);
