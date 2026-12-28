// Bosses that clean themselves (boss.ts CLEANSE_TURNS): Iron Lion and Dark Moon lose Scarlet Mark, Burn and every other debuff after their
// turns 4 and 8, through a real card; Warlord with his own card every second turn; the others never. Iron Lion only from 2027-01-04 on.
// Usage: npx tsx tools/test_boss_cleanse.ts
import { table } from '../src/cfg.ts';
import { Engine, BTeam, BCell, BCard } from '../src/battle/engine.ts';
import { applyAct } from '../src/battle/replay.ts';
import { BOSSES, bossOpts, bossPlan, bossTeams, cleanses } from '../src/boss.ts';
let ok = true;
const check = (w: string, c: unknown) => { console.log(`${c ? 'ok  ' : 'FAIL'} ${w}`); ok &&= !!c; };
const real = Date.now;
/** Boss turns after which marks, Burn and Weaken are gone, and the marks left at the end. */
function run(id: string, day: string, frost = false, tired = false) {
  Date.now = () => Date.parse(day);
  const a = new BTeam('A', false, 'A'), row = table('Cfg_ArenaNPC_Json')[BOSSES[id].npc], b = new BTeam(String(row.id), true, 'boss');
  [110048, 110002, 110003, 110004].forEach((h, i) => a.cells.push(new BCell(a, `A_${i + 1}`, i + 1, h, 15, 90000, 90000, 13, 0, 100, h * 10, `A_${h}`, [], 0)));
  const hero = Number(row.heroId1);
  b.cells.push(new BCell(b, 'B_2', 2, hero, 10, 999, 999, 10, 0, 100, hero * 10, `B_${hero}`, [], 0));
  const ex = String(table('Cfg_Hero_Json')[hero].skills).split(';').map(Number).find((x) => Number(table('Cfg_SkillDefine_Json')[x]?.skill_type) === 3)!;
  b.bigskills.push(new BCard('skillexB', ex, b, b.cells[0]));
  for (const t of [a, b]) t.manaBase = t.manaNow = 3;
  bossTeams([a, b], id);
  const e = new Engine('cl', [a, b], { seed: 5, aiEase: 0, ...bossOpts([a, b]) });
  e.start();
  applyAct(e, {}, { op: 'startFight' });
  const boss = b.cells[0], has = (s: number) => boss.states.some((x) => x.cfgId === s), clean: number[] = [];
  let refused = 0, before = true;
  while (!e.over) {
    const turn = e.roundIdx + 1;
    if (e.turnTeam === a) {
      e.addState(boss, 104821, 30, []); e.addState(boss, 15, 1, [{ key: 'LEX', value: 5, perStack: false }]); e.addState(boss, 12, 1, []);
      if (frost) e.addState(boss, 11, 1, []);
      if (tired) e.addState(boss, 28, 3, []);
    } else {
      applyAct(e, {}, { op: 'bossHand', t: 1, skills: bossPlan(e, b, id) });
      for (const c of [...e.bossCards]) if (!e.over) { if (c.skillId === 102990) before &&= has(12); const r = applyAct(e, {}, { op: 'useCard', t: 1, uid: c.uid, target: e.aiTarget(c)?.cellid ?? '' }); if (r && c.skillId === 102990) refused++; }
      if (!has(104821) && !has(15)) clean.push(turn);
    }
    e.takeEvents();
    if (!e.over) applyAct(e, {}, { op: 'endTurn', t: e.teams.indexOf(e.turnTeam) });
  }
  return { clean: clean.join(','), refused, before };
}
for (const id of ['ironlion', 'darkmoon']) for (const frost of [false, true]) {
  const r = run(id, '2027-02-10T12:00:00Z', frost);
  check(`${id}${frost ? ' (frozen)' : ''}: clean after turns ${r.clean}, Weaken still counted that turn, card never refused`, r.clean === '4,8' && r.before && !r.refused);
}
for (const id of ['ironlion', 'darkmoon']) {
  const r = run(id, '2027-02-10T12:00:00Z', false, true);
  check(`${id} with 3 Fatigue: clean after turns ${r.clean}`, r.clean === '4,8');
}
check('ironlion this week (2026-12-28): never', run('ironlion', '2026-12-30T12:00:00Z').clean === '' && !cleanses('ironlion', Date.parse('2027-01-03T23:59:59Z') / 1000) && cleanses('ironlion', Date.parse('2027-01-04T00:00:00Z') / 1000));
const w = run('warlord', '2027-02-10T12:00:00Z');
check(`warlord: clean after turns ${w.clean} (his own card)`, ['1', '3', '5', '7', '9'].every((t) => w.clean.split(',').includes(t)));
for (const id of ['bloodwitch', 'soulreaper', 'fallenwings', 'evergreen']) check(`${id}: never`, run(id, '2027-02-10T12:00:00Z').clean === '');
Date.now = real;
console.log(ok ? 'OK' : 'FAILED');
process.exit(ok ? 0 : 1);
