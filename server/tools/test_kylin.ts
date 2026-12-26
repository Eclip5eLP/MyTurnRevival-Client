// Kylin (110051, unreleased; tools/content_kylin.py): the EX's delayed damage lands, Rule the World makes her Skill cards cheaper, every Qi does
// what its text says and replaces the one before, and the three talents.
import { table } from '../src/cfg.ts';
import { Engine, BTeam, BCell, BCard } from '../src/battle/engine.ts';
let ok = true;
const check = (w: string, c: unknown) => { console.log(`${c ? 'ok  ' : 'FAIL'} ${w}`); ok &&= !!c; };
const ATK = 13;
function setup() {
  const a = new BTeam('A', false, 'A'), b = new BTeam('B', true, 'B');
  const mk = (t: BTeam, pos: number, h: number) => new BCell(t, `${t.teamid}_${pos}`, pos, h, 15, 300, 300, ATK, 0, 100, h * 10, `${t.teamid}_${h}`, [], 0);
  const k = mk(a, 1, 110051), ally = mk(a, 2, 110003);
  a.cells.push(k, ally);
  b.cells.push(...[110001, 110003, 110004, 110002].map((h, i) => mk(b, i + 1, h)));
  const e = new Engine('kylin', [a, b], { seed: 1 });
  e.start();
  if (e.turnTeam !== a) e.endTurn(b);
  a.cardsNow = [];
  let n = 0;
  const give = (id: number) => { const c = new BCard(`k${n++}`, id, a, k); (Number(c.cfg.skill_type) === 3 ? a.bigskills : a.cardsNow).push(c); return c; };
  const play = (id: number, target = '', qi = 0) => {
    a.manaNow = 10;
    if (Number(table('Cfg_SkillDefine_Json')[id].skill_type) === 3) { a.bigskills = []; k.anger = 100; }
    const r = e.useCard(a, (a.cardsNow.find((c) => c.skillId === id) ?? give(id)).uid, target);
    const p = e.pendingChoice;
    if (p) e.choose(p.team, [p.team.selectLib1.find((c) => c.skillId === qi)!.uid]);
    return r;
  };
  const qi = () => k.states.filter((s) => s.cfgId >= 105131 && s.cfgId <= 105134).map((s) => s.cfgId).join();
  const stack = (id: number) => k.states.filter((s) => s.cfgId === id).reduce((x, s) => x + s.nowStack, 0);
  const shield = (c: BCell) => Number(c.states.find((s) => s.cfgId === 19)?.seq[0]?.value ?? 0);
  return { e, a, b, k, ally, foes: b.cells, give, play, qi, stack, shield };
}
const hp = (x: ReturnType<typeof setup>) => x.foes.map((c) => 300 - c.hpNow).join('/');

for (const [id, now, later] of [[105120, '20/0/0/0', '60/0/0/0'], [105121, '20/0/0/0', '40/20/20/20']] as const) {
  const x = setup();
  const r = x.play(id, 'B_1');
  check(`EX ${id}: hit ${hp(x)}`, r === 0 && hp(x) === now);
  x.e.endTurn(x.a);
  check(`EX ${id}: nothing yet after the own turn ${hp(x)}`, hp(x) === now);
  x.e.endTurn(x.b);
  check(`EX ${id}: with the delayed damage ${hp(x)}`, hp(x) === later && !x.foes.some((c) => c.states.some((s) => s.cfgId === 105121)));
}
for (const id of [105130, 105135]) { // asks first: cost paid, but nothing plays, nothing returns to the hand before the answer
  const x = setup(), types = () => x.e.takeEvents().map((v: { type: string }) => v.type), c = x.give(id);
  x.a.manaNow = 10;
  types();
  const cost = x.e.cardMp(c), r = x.e.useCard(x.a, c.uid, ''), asked = types();
  check(`Spirit Beast Qi ${id}: asks before anything happens (${asked})`, r === 0 && !!x.e.pendingChoice && asked.includes('ShowChooseCardEvent') && !asked.includes('SkillStartFragment')
    && !x.a.cardsNow.length && !x.qi() && x.a.manaNow === 10 - cost);
  x.e.choose(x.a, [x.a.selectLib1.find((o) => o.skillId === 105132)!.uid]);
  const done = types(), at = (n: string) => done.indexOf(n);
  check(`Spirit Beast Qi ${id}: then plays and comes back (${done})`, at('ShowChooseOneEvent') < at('SkillStartFragment') && at('SkillStartFragment') < at('StateEvent') && at('StateEvent') < at('SkillEndFragment')
    && x.qi() === '105132' && x.a.cardsNow.filter((o) => o.skillId === id).length === 1 && x.a.usedCards.at(-1)!.includes(c));
}
// Black Tortoise with 5 stacks of the Infinite Helmet (109900, EX Shield +50% each): Shield never above max HP (live report 2026-12-26: 322 of 92)
for (const card of [105120, 105110]) {
  const x = setup();
  x.play(105130, '', 105134);
  for (let i = 0; i < 5; i++) { const o = x.e.createCard(x.k, 109900) as BCard; x.a.cardsNow = [o]; x.a.manaNow = 10; x.e.useCard(x.a, o.uid, x.k.cellid); x.k.anger = 100; x.play(105120, 'B_1'); }
  x.play(card, 'B_1');
  check(`Black Tortoise, Infinite Helmet, card ${card}: Shield ${x.shield(x.k)}, max HP ${x.e.hpMax(x.k)}`, x.shield(x.k) === x.e.hpMax(x.k));
}
for (const [id, cost, shield] of [[105150, 5, 0], [105151, 4, ATK]] as const) {
  const x = setup();
  const qi = x.give(105130), wave = x.give(105140), atk = x.give(105110), other = new BCard('o', 100330, x.a, x.ally);
  x.a.cardsNow.push(other);
  const o0 = x.e.cardMp(other), e0 = x.ally.anger, c = x.give(id);
  check(`Rule the World ${id}: costs ${x.e.cardMp(c)}`, x.e.cardMp(c) === cost);
  x.play(id);
  check(`Rule the World ${id}: Skill cards ${x.e.cardMp(qi)} / ${x.e.cardMp(wave)}, Attack ${x.e.cardMp(atk)}, the ally's ${x.e.cardMp(other)}; Energy +${x.ally.anger - e0}, Shield ${x.shield(x.k)} / ${x.shield(x.ally)}`,
    x.e.cardMp(qi) === 0 && x.e.cardMp(wave) === 2 && x.e.cardMp(atk) === 0 && x.e.cardMp(other) === o0 && x.ally.anger - e0 === 30 && x.shield(x.k) === shield && x.shield(x.ally) === shield);
}
{
  const x = setup();
  for (const q of [105131, 105132, 105133, 105134]) {
    x.play(105130, '', q);
    check(`Qi ${q}: the only one (${x.qi()})`, x.qi() === String(q));
    const h0 = x.foes[0].hpNow, a0 = (x.k.anger = 0), s0 = x.shield(x.k), wave = x.give(105140);
    const mp = x.e.cardMp(wave);
    x.a.cardsNow = x.a.cardsNow.filter((c) => c !== wave);
    x.play(105110, 'B_1');
    const dmg = h0 - x.foes[0].hpNow, en = x.k.anger - a0, sh = x.shield(x.k) - s0;
    check(`Qi ${q}: Attack ${dmg}, Energy ${en}, Shield ${sh}, Wave costs ${mp}`,
      dmg === (q === 105133 ? 2 * ATK : ATK) && en === (q === 105131 ? 30 : 20) && sh === (q === 105134 ? 2 * ATK : 0) && mp === (q === 105132 ? 2 : 3));
  }
}
// White Tiger's text: "Attack cards deal {Attack} additional damage", other bonuses go on top as on every hit
for (const [name, extra, want] of [['alone', 0, 2 * ATK], ['with 1 Charge (+50% of the Attack)', 56, Math.ceil(2.5 * ATK)], ['with Empower (+25%)', 22, Math.ceil(ATK * 1.25 * 2)]] as const) {
  const x = setup();
  x.play(105130, '', 105133);
  if (extra) x.e.addState(x.k, extra, 1);
  const h0 = x.foes[0].hpNow;
  x.play(105110, 'B_1');
  check(`White Tiger ${name}: ${h0 - x.foes[0].hpNow}`, Math.abs(h0 - x.foes[0].hpNow - want) <= 1);
}
{
  const x = setup();
  const seen: number[] = [], c = x.give(105135);
  check(`talent 2: costs ${x.e.cardMp(c)}`, x.e.cardMp(c) === 0);
  for (const q of [105131, 105131, 105133]) { x.play(105135, '', q); seen.push(x.stack(56)); }
  check(`talent 2: Charge after Azure, Azure again, Tiger: ${seen}`, seen.join() === '1,1,2');
  check('talent 2: three uses', !x.a.cardsNow.some((c) => c.skillId === 105135));
}
const T = table('Cfg_HeroTalent_Json'), L = table('Cfg_Language_Json'), D = table('Cfg_SkillDefine_Json');
for (const i of [110051001, 110051002, 110051003]) {
  const t = T[i], ids = String(t?.skill).split(';').map(Number);
  check(`talent ${i}: cards ${ids}, texts`, ids.length === 5 && ids.every((s) => Number(D[s]?.owner) === 110051) && ['name', 'desc', 'story'].every((k) => L[t[`${k}_language`]]?.en));
}
console.log(ok ? 'OK' : 'FAIL');
process.exit(ok ? 0 : 1);
