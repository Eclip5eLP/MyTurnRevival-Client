// Max HP raised at battle start (Squire talent 110001001 "A Growing Boy": Max HP +30) raises current HP too: heroes start full
// (live report 2026-12-02: 136/166: the server sent max 136 incl. the +30 and the client added the +30 again). And the own library goes out with its cards (the draw pile view), sorted, not in draw order.
import { table, globalStr } from '../src/cfg.ts';
import { Engine, BTeam, BCell } from '../src/battle/engine.ts';

function team(id: string, heroes: number[], talents: number[] = [], gear: number[] = []): BTeam {
  const t = new BTeam(id, true, id);
  t.manaBase = Number(globalStr('initMana')) || 3;
  heroes.forEach((h, i) => {
    const lv = table('Cfg_HeroLvUp_Json')[h * 100 + 1] ?? {};
    t.cells.push(new BCell(t, `${id}_${i + 1}`, i + 1, h, 1, Number(lv.hpMax), Number(lv.hpMax), Number(lv.attack), 0, 100, h * 10, `${id}_${h}`, gear[i] ? [gear[i]] : [], talents[i] ?? 0));
  });
  return t;
}
const a = team('A', [110001, 110002, 110003, 110004], [110001001], [109913]); // the reporter's Squire: talent + gear 109913
const b = team('B', [110006, 110002, 110004, 110011]);
const e = new Engine('starthp', [a, b], { seed: 1 });
e.start();
const sq = a.cells[0];
const evs = e.takeEvents() as { type: string; body: Record<string, any> }[];
const lib = evs.filter((x) => x.type === 'CardLibEvent' && x.body.teamid === 'A').at(-1);
const ids = (lib?.body.cards ?? []).map((c: { cardid: number }) => c.cardid);
const checks: [string, boolean][] = [
  [`Squire with talent + gear starts at ${sq.hpNow}/${e.hpMax(sq)} (base ${sq.hpBase})`, e.hpMax(sq) > sq.hpBase + 30 - 1 && sq.hpNow === e.hpMax(sq)],
  // What the client shows: BCell.hpmax (the base) through its own GetMaxHpValueAdd, floor(base x (1 + LE3) + LE4).
  [`client shows max ${Math.floor(sq.hpBase * (1 + e.stateSum(sq, 'LE3')) + e.stateSum(sq, 'LE4'))} = server ${e.hpMax(sq)}`,
    Math.floor(sq.hpBase * (1 + e.stateSum(sq, 'LE3')) + e.stateSum(sq, 'LE4')) === e.hpMax(sq)],
  [`library event: ${ids.length} cards for ${a.cardsLib.length} in the library, sorted`, ids.length === a.cardsLib.length && ids.length > 0
    && ids.every((x: number, i: number) => i === 0 || ids[i - 1] <= x)],
];
// Mulligan: opening hand dealt, one card exchanged, fight starts. The last library event must be the library after the hands.
const init = e.dealInit(a, 4);
e.finishInit(a, init, [init[0].uid]);
e.takeEvents(); // the mulligan's own events are dropped (battle.ts finishMulligan)
e.emitInitSwaps();
const lib2 = (e.takeEvents() as { type: string; body: Record<string, any> }[]).filter((x) => x.type === 'CardLibEvent' && x.body.teamid === 'A').at(-1);
const uids2 = new Set((lib2?.body.cards ?? []).map((c: { uid: string }) => c.uid));
checks.push([`after the mulligan: library event ${uids2.size} cards for ${a.cardsLib.length}, none of the hand`,
  uids2.size === a.cardsLib.length && a.cardsNow.every((c) => !uids2.has(c.uid))]);
// Max HP lowered at start (Thunder Fist 110019, talent 110019001 "All In": Max HP -30) lowers current HP: 106/76 (live 2026-12-06)
{
  const tf = team('C', [110019, 110002, 110003, 110004], [110019001]);
  const e2 = new Engine('starthp2', [tf, team('D', [110006, 110002, 110004, 110011])], { seed: 2 });
  e2.start();
  const c = tf.cells[0];
  checks.push([`Thunder Fist with "All In" starts at ${c.hpNow}/${e2.hpMax(c)} (base ${c.hpBase})`, e2.hpMax(c) === c.hpBase - 30 && c.hpNow === e2.hpMax(c)]);
  // mid-battle: a Max HP -20 state on a full hero takes current HP down and tells the client
  e2.takeEvents();
  const d = tf.cells[1];
  const before = d.hpNow;
  const st = e2.addState(d, Number(Object.entries(table('Cfg_SkillState_Json')).find(([, r]) => !Number(r.dur_effect) && !r.trigger && !Number(r.dead_clear) && Number(r.stack_effet) !== 3)?.[0]), 1, [{ key: 'LE4', value: -20, perStack: false }]);
  const ev = (e2.takeEvents() as { type: string; body: Record<string, any> }[]).find((x) => x.type === 'AttributeEvent');
  checks.push([`Max HP -20 mid-battle: ${before} -> ${d.hpNow}/${e2.hpMax(d)}, event ${ev ? ev.type : 'none'}`, !!st && d.hpNow === e2.hpMax(d) && d.hpNow === before - 20 && !!ev]);
}
for (const [what, ok] of checks) console.log(`${ok ? 'ok  ' : 'FAIL'} ${what}`);
process.exit(checks.every(([, ok]) => ok) ? 0 : 1);
