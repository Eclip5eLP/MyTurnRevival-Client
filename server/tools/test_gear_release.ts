// The gear released 2026-12-09 (tools/content_gear.py), one check per piece:
// - Maiming Mace (109981): an Attack card Curses the enemy it hits.
// - Barbwire (109986): an Attack card puts Lockdown (103241) on the enemy it hits, with the gear's value; that enemy then takes
//   the value as damage when it plays a card.
// - Goddess Tear (109999): at the start of the wearer's turn its debuffs are removed (a teammate's stay).
// - Blizzard Heart (109989): at the end of the wearer's turn it gains Frost Counter (58), once per wearer.
// Usage: npx tsx tools/test_gear_release.ts
import { table } from '../src/cfg.ts';
import { Engine, BTeam, BCell, BCard } from '../src/battle/engine.ts';

const lv = (h: number) => table('Cfg_HeroLvUp_Json')[h * 100 + 1] ?? {};
const mk = (t: BTeam, pos: number, h: number) => new BCell(t, `${t.teamid}_${pos}`, pos, h, 1, 200, 200,
  Number(lv(h).attack), 0, 100, h * 10, `${t.teamid}_${h}`, [], 0);
const has = (c: BCell, id: number) => c.states.filter((s) => Number(s.cfg.state_id) === id && !s.disable);
let ok = true;
const check = (what: string, cond: boolean) => { console.log(`${cond ? 'ok  ' : 'FAIL'} ${what}`); ok &&= cond; };

function setup(gearA: number[], gearA2: number[] = []) {
  const a = new BTeam('A', false, 'A'), b = new BTeam('B', true, 'B');
  const wearer = mk(a, 1, 110003), mate = mk(a, 2, 110010), foe = mk(b, 1, 110006), foe2 = mk(b, 2, 110004);
  a.cells.push(wearer, mate); b.cells.push(foe, foe2);
  const e = new Engine('gr' + Math.random(), [a, b], { seed: 1 });
  e.start();
  // gear is a card: playing it installs its state on the wearer (2998101 ...: target=theAtkCell())
  const equip = (cell: BCell, gear: number) => {
    const card = new BCard('g' + Math.random(), gear, cell.team, cell);
    e.withCtx({ atkTeam: cell.team, atkCell: cell, nowSkill: card, skillTarget: cell, nowState: null, effRow: 0 },
      () => e.runEffect(Number(table('Cfg_SkillDefine_Json')[gear].inst_effect), {}, { target: cell }));
  };
  for (const g of gearA) equip(wearer, g);
  for (const g of gearA2) equip(mate, g);
  const attack = (target: BCell) => {
    const card = new BCard('atk' + Math.random(), 100310, a, wearer);
    e.withCtx({ atkTeam: a, atkCell: wearer, nowSkill: card, skillTarget: target, nowState: null, effRow: 0 },
      () => e.runEffect(Number(table('Cfg_SkillDefine_Json')[100310].inst_effect), {}, { target }));
  };
  return { e, a, b, wearer, mate, foe, foe2, attack };
}

{ // Maiming Mace
  const s = setup([109981]);
  s.attack(s.foe);
  check('Maiming Mace: the hit enemy is Cursed', has(s.foe, 104651).length === 1 && has(s.foe2, 104651).length === 0);
  const plain = setup([]);
  plain.attack(plain.foe);
  check('no gear: no Curse', has(plain.foe, 104651).length === 0);
}
{ // Barbwire
  const s = setup([109986]);
  s.attack(s.foe);
  const lock = has(s.foe, 103241)[0];
  const value = lock ? Number(lock.seq.find((q) => q.key === 'LEX')?.value ?? lock.seq[0]?.value) : 0;
  const std = Number(table('Cfg_EquipLvUp_Json')[109986 * 100 + 1]?.equipStdAtk);
  check(`Barbwire: Lockdown on the hit enemy only, value ${value} (0.6 x ${std} = ${Math.ceil(0.6 * std)})`,
    !!lock && has(s.foe2, 103241).length === 0 && value === Math.ceil(0.6 * std));
  // the foe's team plays one of the foe's cards: Lockdown fires (trigAfterSkillType, by = the card's owner)
  const before = s.foe.hpNow;
  s.e.fire('trigAfterSkillType', [s.b], { deep: true, skillType: 2, by: s.foe });
  check(`Barbwire: the foe takes ${value} when it plays a card (HP ${before} -> ${s.foe.hpNow})`, before - s.foe.hpNow === value);
  const before2 = s.foe2.hpNow;
  s.e.fire('trigAfterSkillType', [s.b], { deep: true, skillType: 2, by: s.foe2 });
  check('Barbwire: a card of the other enemy hurts nobody', s.foe2.hpNow === before2);
}
{ // Goddess Tear
  const s = setup([109999]);
  s.e.addState(s.wearer, 15, 1, [{ key: 'LEX', value: 3, perStack: false }]); // Burn (permanent)
  s.e.addState(s.mate, 15, 1, [{ key: 'LEX', value: 3, perStack: false }]);
  s.e.endTurn(s.a); // B's turn
  s.e.endTurn(s.b); // A's turn starts: the wearer is cleansed
  check('Goddess Tear: the wearer\'s Burn is removed at its turn start, the teammate\'s is not',
    has(s.wearer, 15).length === 0 && has(s.mate, 15).length > 0);
}
{ // Blizzard Heart, two wearers: one Frost Counter each
  const s = setup([109989], [109989]);
  s.e.endTurn(s.a);
  const c1 = has(s.wearer, 58), c2 = has(s.mate, 58);
  check(`Blizzard Heart: Frost Counter on each wearer once (${c1.length}, ${c2.length})`, c1.length === 1 && c2.length === 1);
  check('Blizzard Heart: one stack each, not one per wearer', (c1[0]?.nowStack ?? 0) <= 1 && (c2[0]?.nowStack ?? 0) <= 1);
}
console.log(ok ? 'OK' : 'FAIL');
process.exit(ok ? 0 : 1);
