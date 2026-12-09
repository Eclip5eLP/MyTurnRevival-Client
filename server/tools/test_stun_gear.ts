// A stunned hero can't equip Gear (nor play Skills / Attacks), for the AI too; teammates and the same hero without Stun can.
// Usage: npx tsx tools/test_stun_gear.ts
import { table } from '../src/cfg.ts';
import { Engine, BTeam, BCell, BCard } from '../src/battle/engine.ts';
const mk = (t: BTeam, pos: number, h: number) => new BCell(t, `${t.teamid}_${pos}`, pos, h, 1, 100, 100, 5, 0, 100, h * 10, `${t.teamid}_${h}`, [], 0);
const a = new BTeam('A', false, 'A'), b = new BTeam('B', true, 'B');
a.cells.push(mk(a, 1, 110001), mk(a, 2, 110004));
b.cells.push(mk(b, 1, 110001), mk(b, 2, 110004));
const e = new Engine('st', [a, b], { seed: 1 });
e.start();
e.turnTeam = b;
const gears = Object.values(table('Cfg_SkillDefine_Json')).filter((r) => Number(r.skill_type) === 8).map((r) => Number(r.skill_id));
/** How many of all Gear cards the AI plays when each is the only card in hand. */
const picks = (owner: BCell) => gears.filter((id) => {
  b.manaNow = 10;
  b.cardsNow = [new BCard(`g${id}`, id, b, owner)];
  return !!e.aiPick(b);
}).length;
const [stunned, mate] = b.cells;
const before = picks(stunned);
const ctx = { atkTeam: a, atkCell: a.cells[0], nowSkill: null, skillTarget: stunned, nowState: null, effRow: 0 };
e.withCtx(ctx, () => e.addState(stunned, 3, 1));
const has = stunned.states.some((s) => Number(s.cfg.state_id) === 3);
const during = picks(stunned), other = picks(mate);
stunned.states = [];
const after = picks(stunned);
const ok = has && before > 0 && during === 0 && other > 0 && after === before;
console.log(`${gears.length} Gear: AI plays ${before}, stunned (${has}) ${during}, teammate ${other}, after ${after}: ${ok ? 'OK' : 'FAIL'}`);
process.exit(ok ? 0 : 1);
