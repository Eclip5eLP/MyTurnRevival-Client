// Entangle (state 7): stacks are turns left, up to 3, one gone at the end of each of the hero's turns; its gear is off meanwhile and
// back on afterwards (live report 2026-12-07: never stacked).   npx tsx tools/test_entangle.ts
import { table } from '../src/cfg.ts';
import { Engine, BTeam, BCell } from '../src/battle/engine.ts';
const lv = (h: number) => table('Cfg_HeroLvUp_Json')[h * 100 + 1] ?? {};
const mk = (t: BTeam, pos: number, h: number) => new BCell(t, `${t.teamid}_${pos}`, pos, h, 1, 500, 500, Number(lv(h).attack), 0, 100, h * 10, `${t.teamid}_${h}`, [], 0);
let ok = true;
const check = (what: string, got: unknown, want: unknown) => { const good = String(got) === String(want); ok &&= good; console.log(good ? 'ok  ' : 'FAIL', what, got, good ? '' : `(want ${want})`); };
const run = (item: number, plays: number[], want: number[]) => {
  const a = new BTeam('A', false, 'A');
  a.cells.push(mk(a, 1, 110011));
  const b = new BTeam('B', true, 'B');
  const foe = mk(b, 1, 110001);
  b.cells.push(foe);
  const e = new Engine('en', [a, b], { seed: 1 });
  e.start();
  // gear: Barrier Orb's state through its own card
  const gearCfg = Object.values(table('Cfg_SkillState_Json')).find((r) => Number(r.mark) === 5 && Number(r.duration) === -1)!;
  e.addState(foe, Number(gearCfg.state_id), 1);
  const gear = () => foe.states.find((s) => s.cfgId === Number(gearCfg.state_id));
  const turns = () => foe.states.find((s) => s.cfgId === 7)?.nowDuration ?? 0;
  e.startTurn(a);
  plays.forEach((n, i) => {
    for (let k = 0; k < n; k++) e.withCtx({ atkTeam: a, atkCell: a.cells[0], skillTarget: foe, nowSkill: null } as never, () => (e as any).runEffect(item, {}));
    check(`effect ${item}, after play round ${i + 1}: Entangle`, turns(), want[i]);
    if (n) check('  gear off', !!gear()?.disable, true);
  });
  let left = turns();
  while (left > 0) {
    e.endTurn(a);
    check('  during the hero\'s turn', turns(), left);
    e.takeEvents();
    e.endTurn(b);
    const evs = e.takeEvents().filter((x) => x.type === 'StateEvent' && x.body.statecfgid === 7);
    left--;
    check('  after the hero\'s turn', turns(), left);
    check('  the client is told', evs.some((x) => left ? x.body.ty === 3 && x.body.duration === left : x.body.ty === 2), true);
    check('  gear off', !!gear()?.disable, left > 0);
  }
};
run(Number(process.argv[2]) || 100540, [1, 1, 1, 1], [1, 2, 3, 3]);
run(109947, [1, 1], [2, 3]);
console.log(ok ? 'OK' : 'FAIL');
process.exit(ok ? 0 : 1);
