// A revived hero brings nothing back from before its death (live report 2026-12-05: "If a character dies while still having a
// delay damage and then immediately gets resurrected, it will still receive the delay damage"; Frozen / Stun effects stayed on
// too). Death clears the dead_clear states (onDeadly), but killing skills apply their debuff after the hit to the same targets
// (damageCal, then addState), which put it on the corpse; addState now refuses dead_clear states on a dead hero.
//   npx tsx tools/test_revive_clear.ts
import { table, globalStr } from '../src/cfg.ts';
import { Engine, BTeam, BCell } from '../src/battle/engine.ts';

function team(id: string, heroes: number[], npc = true): BTeam {
  const t = new BTeam(id, npc, id);
  t.manaBase = Number(globalStr('initMana')) || 3;
  heroes.forEach((h, i) => {
    const lv = table('Cfg_HeroLvUp_Json')[h * 100 + 1] ?? {};
    t.cells.push(new BCell(t, `${id}_${i + 1}`, i + 1, h, 1, Number(lv.hpMax), Number(lv.hpMax), Number(lv.attack), 0, 100, h * 10, `${id}_${h}`, [], 0));
  });
  return t;
}
const a = team('A', [110001, 110003, 110004, 110006], false);
const b = team('B', [110006, 110010, 110004, 110011]);
const e = new Engine('revive', [a, b], { seed: 3 });
e.start();
e.startTurn(a);
e.takeEvents();
const ids = (c: BCell) => c.states.map((s) => s.cfgId);
const DEBUFFS = [15, 3, 11, 104151]; // Fire, Stun, Frost, Curse of Decay (all dead_clear)
const val = [{ key: 'LEX', value: 10, perStack: false }];
const checks: [string, boolean][] = [];

// 1. debuffs the hero had before it died
const v1 = a.cells[1];
for (const id of DEBUFFS) e.addState(v1, id, 1, val);
e.damage(0, v1, 99999, 'all', 'all');
e.revive(v1);
checks.push([`debuffs from before the death are gone after a revive: ${ids(v1)}`, DEBUFFS.every((d) => !ids(v1).includes(d))]);

// 2. the killing skill applies its debuff after the hit
const v2 = a.cells[2];
e.damage(0, v2, 99999, 'all', 'all');
e.takeEvents();
for (const id of DEBUFFS) e.addState(v2, id, 1, val);
const evs = e.takeEvents().filter((x) => x.type === 'StateEvent');
checks.push([`no debuff lands on the corpse (${ids(v2)}), no StateEvent for it (${evs.length})`, DEBUFFS.every((d) => !ids(v2).includes(d)) && evs.length === 0]);
e.revive(v2);
const hp = v2.hpNow;
e.endTurn(a); // Fire / Curse of Decay would hit at the owner's turn end
checks.push([`revived hero: no debuffs (${ids(v2)}), no delayed damage at turn end (hp ${hp} -> ${v2.hpNow})`, DEBUFFS.every((d) => !ids(v2).includes(d)) && v2.hpNow >= hp]);

// 3. living heroes still take them
const v3 = a.cells[3];
e.addState(v3, 15, 1, val);
checks.push([`a living hero still gets Fire`, ids(v3).includes(15)]);

for (const [x, ok] of checks) console.log(ok ? 'ok  ' : 'FAIL', x);
process.exit(checks.every((c) => c[1]) ? 0 : 1);
