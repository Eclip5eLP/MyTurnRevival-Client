// Live reports 2026-12-27. The AI's targets: never past a Taunt, never an enemy for an ally's card, always one for a card that aims (the
// Paladin's Justice Charge with talent 2 went to the front enemy). Guiding Light heals the side that cast it, also for the killing hit.
import { table, globalStr } from '../src/cfg.ts';
import { Engine, BTeam, BCell, type BCard } from '../src/battle/engine.ts';

const n = (v: unknown) => Number(v) || 0;
function team(id: string, heroes: number[]): BTeam {
  const t = new BTeam(id, true, id);
  t.manaBase = n(globalStr('initMana')) || 3;
  heroes.forEach((h, i) => {
    const lv = table('Cfg_HeroLvUp_Json')[h * 100 + 1] ?? {};
    t.cells.push(new BCell(t, `${id}_${i + 1}`, i + 1, h, 1, n(lv.hpMax), n(lv.hpMax), n(lv.attack), 0, 100, h * 10, `${id}_${h}`, [], 0));
  });
  return t;
}
const setup = (first: number, seed = 5) => {
  const a = team('A', [first, 110002, 110003, 110004].filter((h, i) => !i || h !== first)), b = team('B', [110001, 110005, 110008, 110011]);
  const e = new Engine('aim', [a, b], { seed });
  e.start(); e.startTurn(a);
  const play = (cfg: number, target: string) => { const c = e.createCard(a.cells[0], cfg) as BCard; a.cardsNow = [c]; a.manaNow = 10; return e.useCard(a, c.uid, target); };
  return { a, b, e, play };
};
let ok = true;
const check = (what: string, good: boolean, more = '') => { ok &&= good; console.log(`${good ? 'ok  ' : 'FAIL'} ${what}${more ? `: ${more}` : ''}`); };

const bad: string[] = [];
let cards = 0;
for (const [id, cfg] of Object.entries(table('Cfg_SkillDefine_Json'))) {
  const kind = n(cfg.skillTarget);
  if (![1, 2, 3, 6, 7].includes(kind)) continue;
  cards++;
  const hero = table('Cfg_Hero_Json')[n(cfg.owner)] ? n(cfg.owner) : 110001;
  for (let seed = 1; seed <= 12; seed++) {
    const { a, b, e } = setup(hero, seed);
    const taunt = b.cells[1 + (seed % 3)];
    e.addState(taunt, seed % 2 ? 2 : 5, 1);
    for (const c of [...a.cells, ...b.cells]) if (c !== taunt) c.hpNow = 1 + seed * 7;
    const card = e.createCard(a.cells[0], n(id)) as BCard;
    const to = e.aiTarget(card);
    const good = kind === 1 ? to === taunt : kind === 2 ? to?.team === a : kind === 3 ? to?.team === a && to !== a.cells[0] : !to || to.team === a || to === taunt;
    if (!good) { bad.push(`${id} -> ${to?.cellid ?? 'nobody'}`); break; }
  }
}
check(`${cards} cards that aim: Taunt first, allies' cards to allies`, !bad.length, bad.join(', '));
{
  const { a, b, e } = setup(110014);
  e.addState(b.cells[2], 2, 1);
  const c = e.createCard(a.cells[0], 101441) as BCard;
  a.cardsNow = [c]; a.manaNow = 10; a.bigskills = [];
  const hp = b.cells.map((x) => x.hpNow);
  e.useCard(a, c.uid, e.aiTarget(c)?.cellid ?? '');
  check('Justice Charge with talent 2 hits the Taunt', String(b.cells.map((x, i) => x.hpNow < hp[i])) === 'false,false,true,false');
}

for (const guide of [104430, 104431]) for (const kill of [false, true]) {
  const { a, b, e, play } = setup(110044);
  const mark = b.cells[0];
  a.cells[3].hpNow -= 40; b.cells[3].hpNow -= 40;
  play(guide, mark.cellid);
  if (kill) mark.hpNow = 1;
  const before = [a.cells[3].hpNow, b.cells[3].hpNow];
  play(100110, mark.cellid);
  const healed = [a.cells[3].hpNow - before[0], b.cells[3].hpNow - before[1]];
  check(`Guiding Light ${guide}${kill ? ', the hit kills' : ''}: heals the caster's side ${healed[0]}, the enemy ${healed[1]}`,
    healed[0] > 0 && healed[1] === 0 && (mark.hpNow <= 0) === kill);
}
console.log(ok ? 'OK' : 'FAILED');
process.exit(ok ? 0 : 1);
