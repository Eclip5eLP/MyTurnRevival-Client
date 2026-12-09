// Cards that take from the draw pile themselves reset an empty one first, like a normal draw (player report 2026-12-09):
// Craftsmanship (101150) draws and copies, Tactical Research (100730) offers the top 3. Usage: npx tsx tools/test_empty_draw.ts
import { table } from '../src/cfg.ts';
import { Engine, BTeam, BCell, BCard } from '../src/battle/engine.ts';
const lv = (h: number) => table('Cfg_HeroLvUp_Json')[h * 100 + 1] ?? {};
const mk = (t: BTeam, pos: number, h: number) => new BCell(t, `${t.teamid}_${pos}`, pos, h, 1, Number(lv(h).hpMax), Number(lv(h).hpMax), Number(lv(h).attack), 0, 100, h * 10, `${t.teamid}_${h}`, [], 0);
const checks: [string, boolean][] = [];
for (const [name, hero, skill] of [['Craftsmanship', 110011, 101150], ['Tactical Research', 110007, 100730]] as const) {
  for (const empty of [false, true]) {
    const a = new BTeam('A', false, 'A'), b = new BTeam('B', true, 'B');
    a.cells.push(mk(a, 1, hero), mk(a, 2, 110001));
    b.cells.push(mk(b, 1, 110001));
    const e = new Engine('ed', [a, b], { seed: 3 });
    e.start();
    a.cardsNow = [];
    if (empty) a.cardsLib = [];
    const lib0 = a.cardsLib.length;
    const card = new BCard('c1', skill, a, a.cells[0]);
    e.withCtx({ atkTeam: a, atkCell: a.cells[0], nowSkill: card, skillTarget: null, nowState: null, effRow: 0 }, () =>
      e.runEffect(Number(table('Cfg_SkillDefine_Json')[skill].inst_effect), {}, {}));
    const offered = e.pendingChoice ? (a as unknown as { selectLib1?: unknown[] }).selectLib1?.length ?? -1 : 0;
    const got = skill === 101150 ? a.cardsNow.length : offered;
    const want = skill === 101150 ? 2 : 3;
    checks.push([`${name}, draw pile ${empty ? 'empty' : lib0}: ${skill === 101150 ? 'hand' : 'offered'} ${got}, pile now ${a.cardsLib.length}`, got === want]);
  }
}
for (const [x, ok] of checks) console.log(ok ? 'ok  ' : 'FAIL', x);
process.exit(checks.every((c) => c[1]) ? 0 : 1);
