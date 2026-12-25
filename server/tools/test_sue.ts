// Sue (110050, unreleased; tools/content_sue.py): one-target melodies, the EX's choice and the whole-side melody after it, the three talents, Silver.
import { table } from '../src/cfg.ts';
import { Engine, BTeam, BCell, BCard } from '../src/battle/engine.ts';
let ok = true;
const check = (w: string, c: unknown) => { console.log(`${c ? 'ok  ' : 'FAIL'} ${w}`); ok &&= !!c; };
const ATK = 13, DMG = 21, HEAL = 33, WIDE = 105021; // ceil(1.6 x 13), ceil(2.5 x 13)
function setup(talent = 0) {
  const a = new BTeam('A', false, 'A'), b = new BTeam('B', true, 'B');
  const mk = (t: BTeam, pos: number, h: number, tal = 0) => new BCell(t, `${t.teamid}_${pos}`, pos, h, 15, 300, 300, ATK, 0, 100, h * 10, `${t.teamid}_${h}`, [], tal);
  const s = mk(a, 2, 110050, talent);
  a.cells.push(mk(a, 1, 110003), s, mk(a, 3, 110004));
  b.cells.push(...[110001, 110003, 110004].map((h, i) => mk(b, i + 1, h)));
  const e = new Engine('sue', [a, b], { seed: 1 });
  e.start();
  if (e.turnTeam !== a) e.endTurn(b);
  a.cardsNow = [];
  for (const c of [...a.cells, ...b.cells]) { c.hpNow = 200; c.anger = 0; c.states = []; }
  let n = 0;
  const play = (id: number, target = '', opt = 0) => {
    a.manaNow = 10;
    const c = new BCard(`k${n++}`, id, a, s);
    if (Number(c.cfg.skill_type) === 3) { a.bigskills = [c]; s.anger = 100; } else a.cardsNow.push(c);
    const r = e.useCard(a, c.uid, target), p = e.pendingChoice;
    if (p) e.choose(p.team, opt ? [p.team.selectLib1.find((x) => x.skillId === opt)!.uid] : []);
    return r;
  };
  return { e, a, b, s, play, wide: () => s.states.some((x) => x.cfgId === WIDE) };
}
type X = ReturnType<typeof setup>;
const en = (x: X) => x.a.cells.map((c) => c.anger).join('/'), up = (x: X) => x.a.cells.map((c) => c.hpNow - 200).join('/'), down = (x: X) => x.b.cells.map((c) => 200 - c.hpNow).join('/');
const all = (x: X) => `${en(x)} ${up(x)} ${down(x)}`;
const o = '0/0/0';

// one target, then the whole side after the EX (no target sent, as the client does), then one target again
for (const [id, t, one, wide] of [
  [105030, 'A_1', `30/0/0 ${o} ${o}`, `30/30/30 ${o} ${o}`], [105040, 'B_2', `${o} ${o} 0/${DMG}/0`, `${o} ${o} ${DMG}/${DMG}/${DMG}`],
  [105050, 'A_3', `${o} 0/0/${HEAL} ${o}`, `${o} ${HEAL}/${HEAL}/${HEAL} ${o}`],
  [105031, 'A_1', `30/30/0 ${o} ${o}`, `30/30/30 ${o} ${o}`], [105031, 'A_2', `0/30/0 ${o} ${o}`, `30/30/30 ${o} ${o}`],
  [105051, 'A_3', `${o} 0/${HEAL}/${HEAL} ${o}`, `${o} ${HEAL}/${HEAL}/${HEAL} ${o}`], [105051, 'A_2', `${o} 0/${HEAL}/0 ${o}`, `${o} ${HEAL}/${HEAL}/${HEAL} ${o}`],
  [105041, 'B_2', `${o} ${o} 0/${DMG}/0`, `${o} ${o} ${DMG}/${DMG}/${DMG}`],
] as const) {
  const x = setup();
  const r = x.play(id, t);
  check(`${id} on ${t}: ${all(x)}`, r === 0 && all(x) === one);
  const y = setup();
  y.play(105020, '', 105022);
  check(`${id}: the EX readies it`, y.wide());
  y.play(id);
  check(`${id} after the EX: ${all(y)}, used up`, all(y) === wide && !y.wide());
  const before = all(y);
  y.play(id, t);
  check(`${id}: the one after it has one target again`, all(y) !== before && !y.wide());
}
// the choice: only the chosen half
for (const ex of [105020, 105021]) for (const opt of [105022, 105023]) {
  const x = setup();
  const add = (c: BCell, id: number) => (x.e as never as { addState(c: BCell, id: number, n: number): void }).addState(c, id, 1);
  const put = (c: BCell) => { c.states = []; add(c, 22); add(c, 14); }; // Empower, Vulnerable
  const has = (c: BCell, p: number) => c.states.some((s) => Number(s.cfg.remove) === 1 && Number(s.cfg.positive) === p);
  put(x.a.cells[0]); put(x.b.cells[0]);
  const was = [has(x.a.cells[0], 1), has(x.a.cells[0], -1), has(x.b.cells[0], 1), has(x.b.cells[0], -1)].join();
  const hand = x.a.cardsNow.length;
  const r = x.play(ex, '', opt);
  const now = [has(x.a.cells[0], 1), has(x.a.cells[0], -1), has(x.b.cells[0], 1), has(x.b.cells[0], -1)].join();
  check(`EX ${ex} option ${opt}: ally buff,debuff, enemy buff,debuff ${was} -> ${now}`, r === 0 && was === 'true,true,true,true' && now === (opt === 105022 ? 'true,false,true,true' : 'true,true,false,true'));
  const got = x.a.cardsNow.slice(hand);
  check(`EX ${ex}: cards added ${got.map((c) => c.skillId)}`, ex === 105020 ? !got.length : got.length === 1 && x.e.cardMp(got[0]) === 1 && got[0].ownerCell === x.s && Number(got[0].cfg.skill_type) === 2);
}
{ // the EX asks first; its animation and effect come with the answer
  const x = setup();
  const types = () => x.e.takeEvents().map((v: { type: string }) => v.type);
  types();
  x.a.manaNow = 10; x.s.anger = 100;
  const c = new BCard('ex', 105020, x.a, x.s);
  x.a.bigskills = [c];
  const r = x.e.useCard(x.a, 'ex', ''), asked = types();
  check(`EX: asks before anything happens (${asked})`, r === 0 && x.e.pendingChoice && asked.at(-1) === 'ShowChooseCardEvent' && !asked.includes('SkillStartFragment') && !x.wide() && x.s.anger === 0);
  x.e.choose(x.a, [x.a.selectLib1[0].uid]);
  const done = types();
  check('EX: then the animation, the effect inside it', done.indexOf('ShowChooseOneEvent') < done.indexOf('SkillStartFragment') && done.indexOf('SkillStartFragment') < done.indexOf('StateEvent')
    && done.indexOf('StateEvent') < done.indexOf('SkillEndFragment') && x.wide() && x.a.usedCards.at(-1)!.includes(c));
}
{ // unused, it ends with the turn; no answer to the choice still plays an option
  const x = setup();
  x.play(105020);
  check('EX without an answer: goes on', !x.e.pendingChoice && x.wide());
  x.e.endTurn(x.a);
  check('the state is gone after the turn', !x.wide());
}
{ // talent 2: a kill readies the next melody, also when the whole-side one kills; no kill, nothing
  const x = setup();
  x.play(105041, 'B_1');
  check('talent 2: no kill, nothing', !x.wide());
  x.b.cells[0].hpNow = 5;
  x.play(105041, 'B_1');
  check('talent 2: a kill readies the next melody', x.wide() && x.b.cells[0].hpNow <= 0);
  x.b.cells[1].hpNow = 5;
  x.play(105041);
  check('talent 2: and again', x.wide() && x.b.cells[1].hpNow <= 0 && !x.e.over);
  const z = setup();
  z.b.cells[0].hpNow = 149; z.b.cells[1].hpNow = 150;
  z.play(105041, 'B_1'); z.play(105041, 'B_2');
  check(`talent 2: double damage only below half HP (${149 - z.b.cells[0].hpNow} / ${150 - z.b.cells[1].hpNow})`, z.b.cells[0].hpNow === 149 - 2 * DMG && z.b.cells[1].hpNow === 150 - DMG);
  const y = setup();
  y.b.cells[0].hpNow = 5;
  y.play(105040, 'B_1');
  check('without the talent: a kill does nothing', !y.wide());
}
const D = table('Cfg_SkillDefine_Json'), L = table('Cfg_Language_Json');
check('mana 2 each', [105030, 105040, 105050, 105031, 105041, 105051].map((i) => D[i].mp).join() === '2,2,2,2,2,2');
for (const i of [110050001, 110050002, 110050003]) {
  const t = table('Cfg_HeroTalent_Json')[i], ids = String(t?.skill).split(';').map(Number);
  const x = setup(i);
  check(`talent ${i}: cards ${x.e.heroSkills(x.s)}, texts`, x.e.heroSkills(x.s).join() === ids.join() && ids.length === 5 && ids.every((s) => Number(D[s]?.owner) === 110050) && ['name', 'desc', 'story'].every((k) => L[t[`${k}_language`]]?.en));
}
const lv = table('Cfg_HeroLvUp_Json');
check('Silver: rarity, level-up costs, surplus cards', Number(table('Cfg_Hero_Json')[110050].rare) === 2 && Number(table('Cfg_Item_Json')[120250].overflowChangeItemNum) === 10
  && Array.from({ length: 15 }, (_, i) => String(i + 1).padStart(2, '0')).every((n) => ['consumeNum1', 'consumeNum2'].every((k) => lv[`110050${n}`][k] === lv[`110044${n}`][k])));
console.log(ok ? 'OK' : 'FAIL');
process.exit(ok ? 0 : 1);
