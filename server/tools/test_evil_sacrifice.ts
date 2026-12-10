// Evil Sacrifice (item 109952, script 2995201): "Sacrifice an ally" kills it through a Shield and Block (live report 2026-12-10:
// a shielded ally survived, the script dealt its HP as damage). On-death effects still fire; with one ally left it is not
// sacrificed. Also: Player.cards carries maxStar, which the hero details' Switch view art unlock reads (500 wins).
// Usage: npx tsx tools/test_evil_sacrifice.ts
import { table } from '../src/cfg.ts';
import { Engine, BTeam, BCell, BCard } from '../src/battle/engine.ts';
import { cardsMsg, profileCardsMsg } from '../src/cards.ts';
import type { PlayerRecord } from '../src/players.ts';

const lv = (h: number) => table('Cfg_HeroLvUp_Json')[h * 100 + 1] ?? {};
const mk = (t: BTeam, pos: number, h: number) => new BCell(t, `${t.teamid}_${pos}`, pos, h, 1, 200, 200,
  Number(lv(h).attack), 0, 100, h * 10, `${t.teamid}_${h}`, [], 0);
let ok = true;
const check = (what: string, cond: boolean) => { console.log(`${cond ? 'ok  ' : 'FAIL'} ${what}`); ok &&= cond; };

function sacrifice(allies: number) {
  const a = new BTeam('A', false, 'A'), b = new BTeam('B', true, 'B');
  const cells = [110003, 110010, 110004].slice(0, allies).map((h, i) => mk(a, i + 1, h));
  a.cells.push(...cells); b.cells.push(mk(b, 1, 110006));
  const e = new Engine('es' + Math.random(), [a, b], { seed: 1 });
  e.start();
  const target = cells[0];
  e.addState(target, 19, 1, [{ key: 'LE18', value: 999, perStack: false }]); // Shield 999
  e.addState(target, 8, 1); // Block
  if (allies > 1) e.addState(target, 234, 1); // Finale: on death, the other allies gain Attack
  const card = new BCard('es' + Math.random(), 109952, a, null);
  e.withCtx({ atkTeam: a, atkCell: null, nowSkill: card, skillTarget: target, nowState: null, effRow: 0 },
    () => e.runEffect(Number(table('Cfg_SkillDefine_Json')[109952].inst_effect), {}, { target }));
  return { target, others: cells.slice(1), foe: b.cells[0] };
}

{
  const s = sacrifice(3);
  check(`Evil Sacrifice kills a Shielded, Blocking ally (HP ${s.target.hpNow})`, s.target.hpNow === 0);
  check('the enemy is Cursed', s.foe.states.some((st) => Number(st.cfg.state_id) === 104651));
}
{
  const s = sacrifice(1);
  check(`the only surviving ally is not sacrificed (HP ${s.target.hpNow})`, s.target.hpNow > 0);
}
{
  const p = { cards: { 110003: { star: 512, standardWinCount: 400, rankingWinCount: 112 } }, cardStarFix: 1, roles: [], equips: [],
    items: [] } as unknown as PlayerRecord;
  const m = cardsMsg(p)[0] as { maxStar?: number };
  const pr = profileCardsMsg(p)[0] as { maxStar?: number };
  check(`Player.cards / profile carry maxStar (${m.maxStar}, ${pr.maxStar}) for the 500-win art`, m.maxStar === 512 && pr.maxStar === 512);
}
console.log(ok ? 'OK' : 'FAIL');
