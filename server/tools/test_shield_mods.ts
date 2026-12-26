// Shield and heal modifiers (live report 2026-12-02: "with Deathmatch healing becomes 0, shields should become 1 like heals?").
// Deathmatch (state 6: Healing and Shield you grant -50% per stack, up to 2) reduced heals but never Shields: the ~100 shield
// scripts install the base value and expect the modifiers on install (Engine.shieldGiven). Also Crusader Emblem (state 46 on
// skill cards, LE35 +50% damage / healing / Shield) was counted nowhere, Rune Pupil (LE31_2) and Curse (LE32_0, Shield received
// -50%) did not touch Shields, and a reduced heal rounds down like the card text (25 x 50% = 12).
import { table, globalStr } from '../src/cfg.ts';
import { Engine, BTeam, BCell, BCard } from '../src/battle/engine.ts';

function team(id: string, heroes: number[]): BTeam {
  const t = new BTeam(id, true, id);
  t.manaBase = Number(globalStr('initMana')) || 3;
  heroes.forEach((h, i) => {
    const lv = table('Cfg_HeroLvUp_Json')[h * 100 + 1] ?? {};
    t.cells.push(new BCell(t, `${id}_${i + 1}`, i + 1, h, 1, Number(lv.hpMax), Number(lv.hpMax), Number(lv.attack), 0, 100, h * 10, `${id}_${h}`, [], 0));
  });
  return t;
}
const shieldOf = (c: BCell) => c.states.filter((s) => s.cfgId === 19).flatMap((s) => s.seq).filter((x) => x.key === 'LE18').reduce((n, x) => n + x.value, 0);
type Setup = { deathmatch?: number; crest?: boolean; pupil?: boolean; curse?: boolean; preShield?: number };
function play(cardId: number, who: number, setup: Setup) {
  const a = team('A', [110002, 110001, 110003, 110004]);
  const b = team('B', [110006, 110002, 110004, 110011]);
  const e = new Engine('shieldmods', [a, b], { seed: 3 });
  e.start(); e.startTurn(a);
  for (const t of [a, b]) for (const c of t.cells) for (let i = 0; i < (setup.deathmatch ?? 0); i++) e.addState(c, 6, 1, []);
  const hero = a.cells[who], squire = a.cells[1];
  if (setup.pupil) { const g = e.createCard(hero, 109915) as BCard; a.cardsNow = [g]; a.manaNow = 10; e.useCard(a, g.uid, hero.cellid); }
  if (setup.curse) e.addState(squire, 104651, 1, []);
  if (setup.preShield) e.addState(squire, 19, 1, [{ key: 'LE18', value: setup.preShield, perStack: false }]);
  for (const c of a.cells) c.hpNow = 10;
  const card = e.createCard(hero, cardId) as BCard;
  if (setup.crest) e.addState(card, 46, 1, []);
  const before = b.cells.map((c) => c.hpNow), shield0 = shieldOf(squire);
  a.cardsNow = [card]; a.manaNow = 10; e.useCard(a, card.uid, cardId === 100330 ? b.cells[0].cellid : squire.cellid);
  return { dmg: b.cells.reduce((n, c, i) => n + before[i] - c.hpNow, 0), heal: squire.hpNow - 10, shield: shieldOf(squire) - shield0,
    total: shieldOf(squire), cap: Math.floor(Number(globalStr('shieldLimit')) * e.hpMax(squire)) };
}
const SHIELD = 100140, HEAL = 100230, BOLT = 100330; // Shield Block (Squire), Healing Spell (Priest), Apprentice damage skill
const checks: [string, boolean][] = [];
const eq = (what: string, got: number, want: number) => checks.push([`${what}: ${got} (want ${want})`, got === want]);
eq('Shield Block, no Deathmatch', play(SHIELD, 1, {}).shield, 25);
eq('Shield Block, Deathmatch 1', play(SHIELD, 1, { deathmatch: 1 }).shield, 12);
eq('Shield Block, Deathmatch 2', play(SHIELD, 1, { deathmatch: 2 }).shield, 0);
eq('Healing Spell, Deathmatch 1 (rounded down like the card text)', play(HEAL, 0, { deathmatch: 1 }).heal, 12);
eq('Healing Spell, Deathmatch 2', play(HEAL, 0, { deathmatch: 2 }).heal, 0);
eq('Crusader Emblem: Shield Block', play(SHIELD, 1, { crest: true }).shield, 38);
eq('Crusader Emblem: Healing Spell', play(HEAL, 0, { crest: true }).heal, 38);
eq('Crusader Emblem: damage skill', play(BOLT, 2, { crest: true }).dmg, Math.ceil(play(BOLT, 2, {}).dmg * 1.5));
eq('Rune Pupil: Shield Block (skill card +50%)', play(SHIELD, 1, { pupil: true }).shield, 38);
eq('Curse on the receiver: Shield Block', play(SHIELD, 1, { curse: true }).shield, 12);
// Shield item 109944 (20 to every ally; its row applies Deathmatch itself): the receiver's Curse still halves it (20 instead
// of 10 on a Cursed hero, live 2026-12-06)
const ITEM = 109944;
eq('Shield item, no modifiers', play(ITEM, 1, {}).shield, 20);
eq('Shield item, Curse on the receiver', play(ITEM, 1, { curse: true }).shield, 10);
eq('Shield item, Deathmatch 1 (applied by the row)', play(ITEM, 1, { deathmatch: 1 }).shield, 10);
eq('Shield item, Deathmatch 1 + Curse', play(ITEM, 1, { deathmatch: 1, curse: true }).shield, 5);
// Over the cap the script installs delta / addSum; with the modifiers applied on install that fills exactly to the cap.
const capped = play(SHIELD, 1, { pupil: true, preShield: 96 });
eq(`Shield cap with Rune Pupil (96 + 37.5 over a cap of ${capped.cap})`, capped.total, capped.cap);
// the scripts do not know the Crusader Emblem (LE35): it went over the cap
const emblem = play(SHIELD, 1, { crest: true, preShield: 96 });
eq(`Shield cap with Crusader Emblem (96 + 38 over a cap of ${emblem.cap})`, emblem.total, emblem.cap);
for (const [what, ok] of checks) console.log(`${ok ? 'ok  ' : 'FAIL'} ${what}`);
process.exit(checks.every(([, ok]) => ok) ? 0 : 1);
