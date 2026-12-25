// Firelord Crown (109995): 2 Mana, 4 Burn Counter at the end of the wearer's turn. Thorn Crown (109972): 2 Mana, 3 Counter on every hit taken (5 until 2026-12-21).
// Until 2026-12-21 it was the other way round (Firelord 5 per hit, which piled up with permanent Burn: +25% win rate in simulations).
// Usage (from server/): npx tsx tools/test_crowns.ts
import { table, globalStr } from '../src/cfg.ts';
import { Engine, BTeam, BCell, BCard } from '../src/battle/engine.ts';
let ok = true;
const check = (w: string, c: unknown) => { console.log(`${c ? 'ok  ' : 'FAIL'} ${w}`); ok &&= !!c; };
const FIRE = 109995, THORN = 109972, COUNTER = 52, BURN_COUNTER = 59, BURN = 15;
function team(id: string, heroes: number[]): BTeam {
  const t = new BTeam(id, true, id);
  t.manaBase = Number(globalStr('initMana')) || 3;
  heroes.forEach((h, i) => t.cells.push(new BCell(t, `${id}_${i + 1}`, i + 1, h, 1, 500, 500, 10, 0, 100, h * 10, `${id}_${h}`, [], 0)));
  return t;
}
const val = (c: BCell, id: number) => Number(c.states.find((s) => s.cfgId === id)?.seq[0]?.value ?? 0);
function start(gear: number) {
  const a = team('A', [110001, 110002, 110003, 110004]), b = team('B', [110006, 110002, 110004, 110011]);
  const e = new Engine('crown', [a, b], { seed: 5 });
  e.start(); e.startTurn(a);
  for (const c of [...a.cells, ...b.cells]) c.states = c.states.filter((s) => ![COUNTER, BURN_COUNTER, 8].includes(s.cfgId));
  const card = e.createCard(a.cells[0], gear) as BCard;
  a.cardsNow = [card]; a.manaNow = 5;
  const cost = e.cardMp(card), r = e.useCard(a, card.uid, a.cells[0].cellid);
  return { a, b, e, w: a.cells[0], foe: b.cells[0], cost, r, left: a.manaNow };
}
/** One basic attack of the foe on the wearer: the damage the foe takes for it. */
function hit(x: ReturnType<typeof start>) {
  const card = x.e.createCard(x.foe, 100110) as BCard;
  x.b.cardsNow = [card]; x.b.manaNow = 10;
  const hp = x.foe.hpNow, r = x.e.useCard(x.b, card.uid, x.w.cellid);
  if (r) check(`attack refused ${r}`, false);
  return hp - x.foe.hpNow;
}

const f = start(FIRE);
check(`Firelord Crown costs 2 (${f.cost}, ${f.left} of 5 left)`, !f.r && f.cost === 2 && f.left === 3);
check('no Burn Counter before the end of the turn', !val(f.w, BURN_COUNTER));
f.e.endTurn(f.a);
check(`4 Burn Counter in the enemy's turn (${val(f.w, BURN_COUNTER)})`, val(f.w, BURN_COUNTER) === 4);
const fh = [hit(f), hit(f), hit(f)];
check(`every hit is answered with 4, nothing piles up: ${fh}`, String(fh) === '4,4,4' && val(f.w, BURN_COUNTER) === 4);
check(`and sets the attacker on fire: ${val(f.foe, BURN)}`, val(f.foe, BURN) === 12);
f.e.endTurn(f.b); f.e.endTurn(f.a);
check(`4 again the next turn, not 8 (${val(f.w, BURN_COUNTER)})`, val(f.w, BURN_COUNTER) === 4);

const t = start(THORN);
check(`Thorn Crown costs 2 (${t.cost})`, !t.r && t.cost === 2);
t.e.endTurn(t.a);
check('no Counter without a hit', !val(t.w, COUNTER));
const th = [hit(t), hit(t), hit(t), hit(t)];
check(`3 more with every hit: ${th}`, String(th) === '0,3,6,9' && val(t.w, COUNTER) === 12);
check('no Burn from it', !val(t.foe, BURN));
t.e.endTurn(t.b);
t.e.endTurn(t.a);
check(`gone after the enemy's turn (${val(t.w, COUNTER)})`, !val(t.w, COUNTER));

// Entangle switches gear off until the end of the hero's own turn: Firelord misses that turn's end, Thorn the hits after it in the same enemy turn
for (const [name, gear, id] of [['Firelord', FIRE, BURN_COUNTER], ['Thorn', THORN, COUNTER]] as const) {
  const x = start(gear);
  const entangle = () => x.e.withCtx({ atkTeam: x.b, atkCell: x.foe, skillTarget: x.w, nowSkill: null } as never, () => (x.e as any).runEffect(100540, {})); // as its card does it
  if (gear === FIRE) entangle();
  x.e.endTurn(x.a);
  if (gear === THORN) entangle();
  hit(x);
  check(`${name} Crown does nothing while Entangled`, !val(x.w, id));
  x.e.endTurn(x.b); x.e.endTurn(x.a);
  hit(x);
  check('  and works again afterwards', val(x.w, id) === (gear === FIRE ? 4 : 3));
}
const d = table('Cfg_SkillDefine_Json');
check('the cards show 4 and 3', Number(d[FIRE].A) * 10 === 4 && Number(d[THORN].A) * 10 === 3);
if (!ok) process.exit(1);
console.log('crowns: all checks passed');
process.exit(0);
