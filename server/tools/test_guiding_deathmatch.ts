// Deathmatch (from round 9: healing given -50% per stack) also lowers a Guiding Light that was put on an enemy before it. With Beacon of
// Light (104431) the mark is permanent and kept healing the full amount (live report 2026-12-28).
// Usage: npx tsx tools/test_guiding_deathmatch.ts
import { table } from '../src/cfg.ts';
import { Engine, BTeam, BCell, BCard } from '../src/battle/engine.ts';

const n = (v: unknown) => Number(v) || 0;
const lv = (h: number) => table('Cfg_HeroLvUp_Json')[h * 100 + 15] ?? {};
const mk = (t: BTeam, pos: number, h: number) => new BCell(t, `${t.teamid}_${pos}`, pos, h, 15, 900, 900, n(lv(h).attack), 0, 100, h * 10, `${t.teamid}_${h}`, [], 0);
let ok = true;
const check = (what: string, cond: boolean) => { console.log(`${cond ? 'ok  ' : 'FAIL'} ${what}`); ok &&= cond; };

/** The Archbishop's team moves first or second; returns the healing of one hit on the marked enemy and the mark's number, per Deathmatch stack. */
function run(first: boolean) {
  const A = new BTeam('A', false, 'A'), B = new BTeam('B', false, 'B');
  [110001, 110002, 110003, 110004].forEach((h, i) => A.cells.push(mk(A, i + 1, h)));
  [110044, 110006, 110008, 110014].forEach((h, i) => B.cells.push(mk(B, i + 1, h)));
  const e = new Engine('gl', first ? [B, A] : [A, B], { seed: 3 });
  e.start();
  const [t1, t2] = first ? [B, A] : [A, B];
  const play = (id: number, owner: BCell, target: BCell) => {
    const c = new BCard('skill_' + id + Math.random(), id, owner.team, owner);
    owner.team.cardsNow.push(c);
    owner.team.manaNow = 10;
    const r = e.useCard(owner.team, c.uid, target.cellid);
    if (r) check(`card ${id} refused: ${r}`, false);
  };
  const stacks = () => B.cells[0].states.filter((s) => s.cfgId === 6).reduce((a, s) => a + s.nowStack, 0);
  const seen: Record<number, [number, number]> = {};
  let marked = false;
  e.startTurn(t1); // ending a turn starts the next one
  for (let i = 0; i < 26 && !seen[2] && !e.over; i++) {
    const t = i % 2 ? t2 : t1;
    if (t === B) {
      if (!marked) { play(104431, B.cells[0], A.cells[0]); marked = true; }
      const mark = A.cells[0].states.find((s) => s.cfgId === 104431);
      check(`the mark is still there in turn ${i + 1}`, !!mark);
      B.cells[1].hpNow = 400;
      play(100610, B.cells[1], A.cells[0]);
      seen[stacks()] ??= [B.cells[1].hpNow - 400, n(mark?.seq.find((x) => x.value)?.value)];
      A.cells[0].hpNow = 900;
    }
    e.endTurn(t);
  }
  return seen;
}
for (const first of [true, false]) {
  const s = run(first);
  console.log(`  Archbishop ${first ? 'first' : 'second'}: ${JSON.stringify(s)}`);
  check('6 HP before Deathmatch', s[0]?.[0] === 6);
  check('3 HP with one stack', s[1]?.[0] === 3);
  check('1 HP with two stacks (as a mark played then)', s[2]?.[0] === 1);
  check('the number on the mark is the healing', [0, 1, 2].every((k) => s[k]?.[0] === s[k]?.[1]));
}
console.log(ok ? 'OK' : 'FAIL');
process.exit(ok ? 0 : 1);
