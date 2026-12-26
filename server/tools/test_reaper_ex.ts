// The Soul Reaper's EX with talent 3 (104121): a normal attack (the enemy with the most HP), then, if it dies, one of its skill cards at random. It was taken for an
// EX that asks first (Sue's): no target selection, no animation, the damage before everything else (live report 2026-12-26).
import { Engine, BTeam, BCell, BCard } from '../src/battle/engine.ts';
let ok = true;
const check = (w: string, c: unknown) => { console.log(`${c ? 'ok  ' : 'FAIL'} ${w}`); ok &&= !!c; };
function setup(skill: number, hp: number) {
  const a = new BTeam('A', false, 'A'), b = new BTeam('B', true, 'B');
  const mk = (t: BTeam, pos: number, h: number, tal = 0) => new BCell(t, `${t.teamid}_${pos}`, pos, h, 15, 300, 300, 10, 0, 100, h * 10, `${t.teamid}_${h}`, [], tal);
  const s = mk(a, 1, 110041, skill === 104121 ? 110041003 : 0);
  a.cells.push(s, mk(a, 2, 110003));
  b.cells.push(...[110001, 110003, 110004].map((h, i) => mk(b, i + 1, h)));
  const e = new Engine('reaper', [a, b], { seed: 1 });
  e.start();
  if (e.turnTeam !== a) e.endTurn(b);
  a.cardsNow = [];
  for (const c of [...a.cells, ...b.cells]) { c.hpNow = 200; c.anger = 0; c.states = []; }
  for (const x of b.cells) x.hpNow = hp; // it hits the enemy with the most HP: all the same here
  const types: string[] = [], emit = e.emit.bind(e);
  e.emit = ((t: string, body: Record<string, unknown>) => { types.push(t); return emit(t as never, body as never); }) as never;
  const c = new BCard('ex', skill, a, s);
  a.bigskills = [c]; s.anger = 100;
  const r = e.useCard(a, 'ex', 'B_2');
  return { e, a, b, r, types };
}
for (const skill of [104120, 104121]) {
  const x = setup(skill, 190), at = (t: string) => x.types.indexOf(t);
  console.log('    ', x.b.cells.map((c) => c.hpNow).join('/'), [...new Set(x.types)].join(' '));
  check(`${skill}: plays with its animation around the damage`, x.r === 0 && at('SkillStartFragment') >= 0 && at('SkillEndFragment') > at('SkillStartFragment')
    && x.types.filter((t) => t === 'SkillStartFragment').length === 1);
  check(`${skill}: nobody died, nothing to choose`, !x.e.pendingChoice);
}
const y = setup(104121, 5);
check(`104121 on a dying target ${y.b.cells.map((c) => c.hpNow).join('/')}`, y.r === 0);
const own = [100130, 100140, 100150].concat([100330, 100340, 100350], [100430, 100440, 100450, 100460]);
check(`one skill card of the fallen hero in the hand: ${y.a.cardsNow.map((c) => c.skillId)}`, y.a.cardsNow.length === 1 && own.includes(y.a.cardsNow[0].skillId) && !y.e.pendingChoice);
console.log(ok ? 'OK' : 'FAIL');
process.exit(ok ? 0 : 1);
