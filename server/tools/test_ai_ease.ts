// AI ease: the 2.1 weights of most attacking cards drop to 0 once the opposing team's average HP is below 25-75%, so the AI never
// finished anyone. Off (aiEase 0) in every battle but the tutorial: no card may lose its weight however low the enemy is.
import { table, globalStr } from '../src/cfg.ts';
import { Engine, BTeam, BCell, BCard } from '../src/battle/engine.ts';

const lv = (h: number) => table('Cfg_HeroLvUp_Json')[h * 100 + 1] ?? {};
function setup(aiEase?: number, hpRate = 0.4, cardId = 101550) {
  const mk = (id: string, hs: number[]) => {
    const t = new BTeam(id, true, id);
    t.manaBase = Number(globalStr('initMana')) || 3;
    hs.forEach((h, i) => t.cells.push(new BCell(t, `${id}_${i + 1}`, i + 1, h, 1, Number(lv(h).hpMax), Number(lv(h).hpMax), Number(lv(h).attack), 0, 100, h * 10, `${id}_${h}`, [], 0)));
    return t;
  };
  const A = mk('A', [110015, 110001, 110002, 110003]), B = mk('B', [110001, 110002, 110003, 110004]);
  const e = new Engine('ease', [A, B], { seed: 1, ...(aiEase !== undefined ? { aiEase } : {}) });
  e.start();
  for (const c of B.cells) c.hpNow = Math.floor(e.hpMax(c) * hpRate);
  const card = new BCard('silver', cardId, A, A.cells[0]); // Silver Holy Bullet: "skill card, attack, difficulty lowered" (< 50%)
  A.cardsNow = [card, ...Array.from({ length: 6 }, (_, i) => new BCard(`pad${i}`, 101530, A, A.cells[0]))]; // above aiCardNumLeft
  return Number(e.evalFor(String(card.cfg.AIWeight ?? ''), card)) || 0;
}
const checks: [string, boolean][] = [];
const std40 = setup(undefined, 0.4), off40 = setup(0, 0.4), off5 = setup(0, 0.05);
checks.push([`as shipped (tutorial), enemy at 40%: weight ${std40} (eases off, want 0)`, std40 === 0]);
checks.push([`ease off, enemy at 40%: weight ${off40} (want > 0)`, off40 > 0]);
checks.push([`ease off, enemy at 5%: weight ${off5} (want > 0)`, off5 > 0]);
// every card whose script has the rule: with the ease off, its weight against an almost dead team is what it is against a healthy one
const eased = Object.entries(table('Cfg_SkillDefine_Json')).filter(([, r]) => /totalHpRate\s*</.test(String(r.AIWeight))).map(([k]) => Number(k));
const lost = eased.filter((id) => setup(0, 1, id) > 0 && setup(0, 0.05, id) <= 0);
checks.push([`${eased.length} cards with the rule, ${lost.length} still lose their weight on a weak enemy${lost.length ? ': ' + lost.slice(0, 8) : ''}`, eased.length > 300 && lost.length === 0]);
// aiCardNumLeft: as shipped a basic Attack is kept while the hand is small; aiPlaysAll plays it
const held = (aiPlaysAll?: boolean) => {
  const mk = (id: string) => {
    const t = new BTeam(id, true, id);
    [110013, 110001].forEach((h, i) => t.cells.push(new BCell(t, `${id}_${i + 1}`, i + 1, h, 1, 100, 100, 10, 0, 100, h * 10, `${id}_${h}`, [], 0)));
    return t;
  };
  const A = mk('A'), e = new Engine('hold', [A, mk('B')], { seed: 1, aiEase: 0, aiPlaysAll });
  e.start();
  A.manaNow = 10;
  A.cardsNow = [new BCard('attack', 101310, A, A.cells[0])];
  return e.aiPick(A)?.card.skillId ?? 0;
};
checks.push(['as shipped (tutorial): the last card is kept', held() === 0]);
checks.push(['aiPlaysAll: the last card is played', held(true) === 101310]);
for (const [x, ok] of checks) console.log(ok ? 'ok  ' : 'FAIL', x);
process.exit(checks.every((c) => c[1]) ? 0 : 1);
