// Timescape Case (109964) in the AI's hand: not played while nothing would be restored, played (and restoring HP) once the team
// lost 30+ HP since the start of its last turn.
import { table } from '../src/cfg.ts';
import { Engine, BTeam, BCell, BCard } from '../src/battle/engine.ts';
const lv = (h: number) => table('Cfg_HeroLvUp_Json')[h * 100 + 1] ?? {};
const mk = (t: BTeam, pos: number, h: number) => new BCell(t, `${t.teamid}_${pos}`, pos, h, 1, Number(lv(h).hpMax), Number(lv(h).hpMax), Number(lv(h).attack), 0, 100, h * 10, `${t.teamid}_${h}`, [], 0);
const human = new BTeam('H', false, 'H');
const hero = mk(human, 1, 110001);
human.cells.push(hero);
const ai = new BTeam('A', true, 'A');
const a1 = mk(ai, 1, 110001), a2 = mk(ai, 2, 110003);
ai.cells.push(a1, a2);
const e = new Engine('tsai', [human, ai], { seed: 1 });
e.start();
e.startTurn(human); e.endTurn(human); // -> AI turn 1 (records last-turn HP = full)
ai.cardsNow = [new BCard('ts', 109964, ai, null)];
ai.manaNow = 10;
const first = e.aiPick(ai)?.card.skillId ?? 0;
e.endTurn(ai);
e.withCtx({ atkTeam: human, atkCell: hero, nowSkill: null, skillTarget: a1, nowState: null, effRow: 0 }, () => { e.damage(0, a1, 40, '', ''); e.damage(0, a2, 15, '', ''); });
e.endTurn(human); // -> AI turn 2
ai.cardsNow = [new BCard('ts2', 109964, ai, null)];
ai.manaNow = 10;
const hp = [a1.hpNow, a2.hpNow];
const pick = e.aiPick(ai);
if (pick) e.useCard(ai, pick.card.uid, pick.target?.cellid ?? '');
console.log(`turn 1 (full HP): AI picks ${first || 'nothing'}; turn 2 after 55 damage: picks ${pick?.card.skillId ?? 'nothing'}, HP ${hp} -> ${a1.hpNow},${a2.hpNow} (max ${e.hpMax(a1)},${e.hpMax(a2)})`);
const ok = first === 0 && pick?.card.skillId === 109964 && a1.hpNow > hp[0] && a2.hpNow > hp[1];
console.log(ok ? 'OK' : 'FAIL');
process.exit(ok ? 0 : 1);
