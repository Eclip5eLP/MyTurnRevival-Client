// Delayed debuffs say when they land. Put on an enemy in the attacker's turn they do nothing at the end of that turn and hit at the end of the
// carrier's next one ("your next turn"); Decay (42, Voodoo Doll) may also be given in the carrier's own turn and lands at its end ("your turn").
import { Engine, BTeam, BCell } from '../src/battle/engine.ts';
import { table } from '../src/cfg.ts';
import fs from 'node:fs';

let ok = true;
const check = (what: string, good: unknown) => { ok &&= !!good; console.log(good ? 'ok  ' : 'FAIL', what); };
const en = JSON.parse(fs.readFileSync('../content/lang/en.json', 'utf8')) as Record<string, string>;
const text = (id: number) => en[`skillState_desc_${id}`] ?? String(table('Cfg_Language_Json')[`skillState_desc_${id}`]?.en ?? '');
const setup = () => {
  const a = new BTeam('A', false, 'A'), b = new BTeam('B', true, 'B');
  const mk = (t: BTeam, pos: number, h: number) => new BCell(t, `${t.teamid}_${pos}`, pos, h, 15, 300, 300, 10, 0, 100, h * 10, `${t.teamid}_${h}`, [], 0);
  a.cells.push(...[110001, 110002].map((h, i) => mk(a, i + 1, h)));
  b.cells.push(...[110003, 110004].map((h, i) => mk(b, i + 1, h)));
  const e = new Engine('delay', [a, b], { seed: 1 });
  e.start();
  if (e.turnTeam !== a) e.endTurn(b);
  return { e, a, b };
};
for (const id of [45, 102021, 103151, 103941, 104151, 104152, 105121, 109942, 109943, 109944, 42]) {
  const run = (own: boolean) => {
    const { e, a, b } = setup(), team = own ? a : b, cell = team.cells[0];
    e.addState(cell, id, 1, [{ key: 'LEX', value: 7 }]);
    const lost = () => 300 - cell.hpNow, seen: number[] = [];
    e.endTurn(a); seen.push(lost());
    if (!e.over) e.endTurn(b);
    seen.push(lost());
    return seen;
  };
  const enemy = run(false), own = run(true);
  check(`${id}: on an enemy ${enemy}, in the carrier's own turn ${own}: "${text(id)}"`, enemy[0] === 0 && enemy[1] > 0 && own[0] > 0
    && text(id).includes(id === 42 ? 'at the end of your turn' : 'at the end of your next turn'));
}
console.log(ok ? 'OK' : 'FAILED');
process.exit(ok ? 0 : 1);
