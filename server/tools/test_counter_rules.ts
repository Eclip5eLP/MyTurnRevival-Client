// Counter (live report 2026-12-25): the Revenger's EX gives him his own Counter with his damage bonuses too, as the card shows, and a
// Frost Counter is Counter damage like the others: it doesn't set off the attacker's own Counter against the attacker.
import { table, globalStr } from '../src/cfg.ts';
import { Engine, BTeam, BCell, BCard } from '../src/battle/engine.ts';

function team(id: string, heroes: number[]): BTeam {
  const t = new BTeam(id, true, id);
  t.manaBase = Number(globalStr('initMana')) || 3;
  heroes.forEach((h, i) => {
    const lv = table('Cfg_HeroLvUp_Json')[h * 100 + 1] ?? {};
    t.cells.push(new BCell(t, `${id}_${i + 1}`, i + 1, h, 1, Number(lv.hpMax), Number(lv.hpMax), Number(lv.attack), 0, 100, h * 10, `${id}_${h}`, [], 0));
  });
  return t;
}
const checks: [string, boolean][] = [];
const value = (c: BCell, id: number) => c.states.find((s) => Number(s.cfg.state_id) === id)?.seq[0]?.value;
const setup = (first: number) => {
  const a = team('A', [first, 110002, 110003, 110004]), b = team('B', [110001, 110002, 110004, 110011]);
  const e = new Engine('counter', [a, b], { seed: 5 });
  e.start(); e.startTurn(a);
  const play = (cfg: number, target: string) => { const c = e.createCard(a.cells[0], cfg) as BCard; a.cardsNow = [c]; a.manaNow = 10; e.useCard(a, c.uid, target); };
  return { a, b, e, play };
};

for (const empower of [false, true]) {
  const { a, e, play } = setup(110046);
  a.cells[0].atkNow = 10;
  if (empower) e.addState(a.cells[0], 22, 1);
  a.cells[0].anger = 100;
  play(104620, '');
  const got = a.cells.map((c) => value(c, 52)), want = empower ? [20, 5, 5, 5] : [16, 4, 4, 4];
  checks.push([`Wish for Revenge${empower ? ' with Empower' : ''}: Counter ${got} (want ${want})`, String(got) === String(want)]);
}
for (const block of [false, true]) {
  const { a, b, e, play } = setup(110001);
  const atk = a.cells[0], target = b.cells[0];
  e.addState(target, 58, 1, [{ key: 'LEX', value: 4, perStack: false }]); // Frost Counter 4
  e.addState(atk, 52, 1, [{ key: 'LEX', value: 5, perStack: false }]);    // the attacker's own Counter 5
  if (block) e.addState(atk, 8, 1);
  const hp = atk.hpNow;
  play(100110, target.cellid);
  checks.push([`Frost Counter 4 on an attacker with Counter 5${block ? ' and Block' : ''}: ${hp} -> ${atk.hpNow}`, atk.hpNow === hp - 4]);
  checks.push([`  and the attacker has Frost`, atk.states.some((s) => Number(s.cfg.state_id) === 11)]);
}
for (const [what, ok] of checks) console.log(`${ok ? 'ok  ' : 'FAIL'} ${what}`);
process.exit(checks.every(([, ok]) => ok) ? 0 : 1);
