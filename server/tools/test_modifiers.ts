// Modifiers in one place (docs/MODIFIER_AUDIT.md, tools/unify_modifiers.py): the scripts that multiplied getStateSum(..., LE5_n) & co.
// themselves now call the engine's judge* helpers, and stored hits / heals / energy land through delayDamage / delayHeal / delayAnger.
// - Delayed damage gets the card's own bonuses: Crusader Emblem +50% on Meteor Shower (live report 2026-12-13), credited to the caster.
// - Direct hits and heals that did half the maths themselves count a hero's card-kind bonus once (it was counted twice).
// - Delayed energy gets the energy rate once; delayed heals get Curse at landing and count for the healer.
// The every-card comparison is tools/snapshot_cards.ts (before / after a change).
// Usage: npx tsx tools/test_modifiers.ts
import { table } from '../src/cfg.ts';
import { Engine, BTeam, BCell, BCard, BState } from '../src/battle/engine.ts';

const n = (v: unknown) => Number(v) || 0;
const lv = (h: number) => table('Cfg_HeroLvUp_Json')[h * 100 + 1] ?? {};
const mk = (t: BTeam, pos: number, h: number) => new BCell(t, `${t.teamid}_${pos}`, pos, h, 1, 300, 300, n(lv(h).attack), 0, 100,
  h * 10, `${t.teamid}_${h}`, [], 0);
let ok = true;
const check = (what: string, cond: boolean) => { console.log(`${cond ? 'ok  ' : 'FAIL'} ${what}`); ok &&= cond; };

function setup(id: string, hero: number) {
  const A = new BTeam('A', false, 'A'), B = new BTeam('B', true, 'B');
  [hero, 110001, 110002, 110003].forEach((h, i) => A.cells.push(mk(A, i + 1, h)));
  [110006, 110008, 110014, 110024].forEach((h, i) => B.cells.push(mk(B, i + 1, h)));
  const e = new Engine(id, [A, B], { seed: 1 });
  e.start();
  e.startTurn(A);
  A.manaNow = 10;
  return { e, A, B };
}
/** A bare carrier of modifier values (no config): the engine only sums them. */
function bonus(c: BCell, key: string, value: number) {
  const s = new BState(`t${key}${c.cellid}`, 999900, {}, c, c.cellid, 1, 0);
  s.seq = [{ key, value, perStack: false }];
  c.states.push(s);
}
function play(e: Engine, A: BTeam, skill: number, target: string, emblem = false) {
  const card = new BCard('t' + skill, skill, A, A.cells[0]);
  A.cardsNow.push(card);
  if (emblem) e.addState(card, 46, 1);
  e.useCard(A, card.uid, target);
}
const teamHp = (t: BTeam) => t.cells.reduce((s, c) => s + c.hpNow, 0);

// Meteor Shower (Astral Evoker 110039): Delay, damage to all enemies at the end of their turn
function meteor(emblem: boolean) {
  const { e, A, B } = setup('ms' + emblem, 110039);
  const hp0 = teamHp(B);
  play(e, A, 103940, B.cells[0].cellid, emblem);
  const stored = B.cells[0].states.find((s) => s.cfgId === 103941)?.seq[0]?.value ?? 0;
  e.endTurn(A);
  e.startTurn(B);
  e.endTurn(B);
  return { stored, dealt: hp0 - teamHp(B), credited: A.cells[0].stats.dam };
}
const m0 = meteor(false), m1 = meteor(true);
check(`Meteor Shower stores ${m0.stored}, with Crusader Emblem ${m1.stored} (+50%)`, m0.stored > 0 && m1.stored === Math.ceil(m0.stored * 1.5 - 1e-9));
check(`Meteor Shower dealt ${m1.dealt} at turn end, ${m1.credited} counted for the Evoker`, m1.dealt === 4 * m1.stored && m1.credited === m1.dealt);

// Bolster (state 13, -50% damage taken) / Vulnerable (14, +25%) on the target of a Delay card count once, when the damage lands: they were
// counted when the card was played as well, a quarter with Bolster on both turns (live report 2026-12-21).
function delayed(hero: number, skill: number, state: number, atCast: boolean, atLanding: boolean) {
  const { e, A, B } = setup(`dl${skill}${state}${atCast}${atLanding}`, hero);
  const c = B.cells[0];
  const hp0 = c.hpNow;
  if (atCast) e.addState(c, state, 1, []);
  play(e, A, skill, c.cellid);
  if (atCast) c.states = c.states.filter((s) => s.cfgId !== state);
  e.endTurn(A);
  e.startTurn(B);
  if (atLanding) e.addState(c, state, 1, []);
  e.endTurn(B);
  return hp0 - c.hpNow;
}
for (const [name, hero, skill] of [['Meteor Shower', 110039, 103940], ['Curse of Decay', 110041, 104150], ['Bomb Chest', 110031, 103150]] as [string, number, number][]) {
  const d = (state: number, a: boolean, b: boolean) => delayed(hero, skill, state, a, b);
  const full = d(13, false, false), half = Math.floor(full / 2);
  check(`${name} ${full}; Bolster when played ${d(13, true, false)}, when it lands ${d(13, false, true)}, both ${d(13, true, true)}`,
    full > 0 && d(13, true, false) === full && d(13, false, true) === half && d(13, true, true) === half);
  check(`${name} with Vulnerable both times ${d(14, true, true)} (+25% once)`, d(14, true, true) === Math.ceil(full * 1.25));
}

// Delay damage set off early counts Bolster / Vulnerable like a normal landing: Astral Blast with talent 1 (103921) and the Stormbringer's talent
// Attack (102011) had scripts of their own, which ignored them since the change above (live report 2026-12-26).
function setOff(hero: number, delay: number, trigger: number, state: number, stored: boolean) {
  const { e, A, B } = setup(`so${trigger}${state}${stored}`, hero);
  const c = B.cells[0];
  if (stored) play(e, A, delay, c.cellid);
  if (state) e.addState(c, state, 1, []);
  A.manaNow = 3; // Astral Blast's own damage grows with it
  const hp0 = c.hpNow, dam0 = A.cells[0].stats.dam;
  play(e, A, trigger, c.cellid);
  return { lost: hp0 - c.hpNow, credited: A.cells[0].stats.dam - dam0, left: c.states.some((s) => [103941, 102021].includes(s.cfgId)) };
}
for (const [name, hero, delay, trigger] of [['Astral Blast on Meteor Shower', 110039, 103940, 103921], ['Stormbringer Attack on Summon Thor', 110020, 102020, 102011]] as [string, number, number, number][]) {
  const d = (state: number) => setOff(hero, delay, trigger, state, true).lost - setOff(hero, delay, trigger, state, false).lost;
  const [full, bolster, vulnerable] = [d(0), d(13), d(14)];
  check(`${name}: ${full}, with Bolster ${bolster}, with Vulnerable ${vulnerable}`, full > 0 && bolster === Math.floor(full / 2) && vulnerable === Math.ceil(full * 1.25));
  const r = setOff(hero, delay, trigger, 0, true);
  check(`${name}: used up and counted for the hero (${r.credited})`, !r.left && r.credited >= r.lost);
}

// Bartitsu (Detective 110023) gives 1 Block: its script took the damage row's 1.2, and the 0.2 left over blocked one more hit (live log 2026-12-26)
{
  const { e, A, B } = setup('bartitsu', 110023);
  const d = A.cells[0], blocks = () => d.states.filter((s) => s.cfgId === 8).reduce((s, x) => s + x.nowStack, 0);
  play(e, A, 102340, B.cells[0].cellid);
  const got = blocks(), hits: number[] = [];
  e.endTurn(A);
  for (let i = 0; i < 2; i++) { const h = d.hpNow; B.manaNow = 10; const c = new BCard(`hit${i}`, 100610, B, B.cells[0]); B.cardsNow = [c]; e.useCard(B, c.uid, d.cellid); hits.push(h - d.hpNow); }
  check(`Bartitsu: ${got} Block, two attacks then cost ${hits.join(' and ')} HP`, got === 1 && hits[0] === 0 && hits[1] > 0);
}

// Lightning Storm (Thunder God 110020): its script did stages A and C, then damageCal(..., BCDEFG) applied C again
function storm(b: number) {
  const { e, A, B } = setup('ls' + b, 110020);
  if (b) bonus(A.cells[0], 'LE5_2', b);
  const hp0 = teamHp(B);
  play(e, A, 102040, B.cells[0].cellid);
  return hp0 - teamHp(B);
}
const s0 = storm(0), s1 = storm(1);
check(`Lightning Storm ${s0}, with +100% Skill damage ${s1} (x2, was x4)`, s0 > 0 && s1 === 2 * s0);

// Life Siphon (110045): heal from damage dealt; its script did LE9 / LE11, then healCal applied them again
function siphon(key: string, v: number) {
  const { e, A, B } = setup('si' + key + v, 110045);
  for (const c of A.cells) c.hpNow = 50;
  if (key) bonus(A.cells[0], key, v);
  play(e, A, 104550, B.cells[0].cellid);
  return A.cells.reduce((s, c) => s + c.hpNow - 50, 0);
}
const h0 = siphon('', 0), h1 = siphon('LE9_2', 1), h2 = siphon('LE11_0', -0.5);
check(`Life Siphon heals ${h0}, with +100% Skill healing ${h1} (x2, was x4)`, h0 > 0 && h1 === 2 * h0);
check(`Life Siphon on a Cursed hero (-50% healing received) heals ${h2} (half, was a quarter)`, h2 === Math.floor(h0 / 2 + 1e-9));

// Delayed heal (state 101031, Restorative Spell & co.): lands at the bearer's turn start, Curse halves it, the healer gets it
function delayedHeal(curse: boolean) {
  const { e, A, B } = setup('dh' + curse, 110001);
  const healer = A.cells[0], c = A.cells[1];
  c.hpNow = 100;
  play(e, A, 101030, c.cellid);
  e.endTurn(A);
  e.startTurn(B);
  if (curse) e.addState(c, 104651, 1, []); // Cursed during the enemy's turn, when the heal lands (at its end)
  e.endTurn(B);
  e.startTurn(A);
  return { healed: c.hpNow - 100, credit: healer.stats.heal, own: c.stats.heal };
}
const d0 = delayedHeal(false), d1 = delayedHeal(true);
check(`Restorative Spell heals ${d0.healed} next turn, ${d1.healed} with Curse (half)`, d0.healed > 0 && d1.healed === Math.floor(d0.healed / 2 + 1e-9));
check(`delayed heal counts for the healer (${d0.credit}), not the healed hero (${d0.own})`, d0.credit === d0.healed && d0.own === 0);

// Delayed energy (state 53, Mind Palace 102321): the energy rate (LE15) applies once
function delayedEnergy(rate: number, stored: boolean) {
  const { e, A, B } = setup('de' + rate + stored, 110001);
  const c = A.cells[0];
  if (rate) bonus(c, 'LE15', rate);
  if (stored) e.addState(c, 53, 1, [{ key: 'LEX', value: 20 * (1 + rate), perStack: false }]); // as the storing scripts: x (1 + LE15)
  c.anger = 0;
  e.endTurn(A);
  e.startTurn(B);
  e.endTurn(B);
  e.startTurn(A);
  return c.anger;
}
const en0 = delayedEnergy(0, true) - delayedEnergy(0, false), en1 = delayedEnergy(1, true) - delayedEnergy(1, false);
check(`delayed energy 20 lands as ${en0}, with +100% energy rate ${en1} (once, was x4)`, en0 === 20 && en1 === 40);

console.log(ok ? 'OK' : 'FAIL');
process.exit(ok ? 0 : 1);
