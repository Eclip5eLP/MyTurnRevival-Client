// The gear released 2026-12-10 (was unreleased: Cfg_Item beginDate 2030) in real AI-vs-AI battles: team A wears the gear on all four heroes, team B wears
// released gear. For each piece we count the statuses that show up only when it is worn (by name), effect script errors, and
// battles that end normally. Usage: npx tsx tools/test_unreleased_gear.ts [battles per gear, default 20]
import { table, globalStr } from '../src/cfg.ts';
import { Engine, BTeam, BCell } from '../src/battle/engine.ts';

const N = Number(process.argv[2]) || 20;
const lang = table('Cfg_Language_Json');
const en = (k: unknown) => String(lang[String(k ?? '')]?.en ?? '').replace(/<[^>]+>/g, '').replace(/\s+/g, ' ').trim();
const STATES = table('Cfg_SkillState_Json');
const stateName = (id: number) => en(STATES[id]?.name_language) || String(id);
const GEAR: Record<number, string> = { 109981: 'Maiming Mace', 109986: 'Barbwire', 109989: 'Blizzard Heart', 109992: 'Crusader Emblem',
  109995: 'Firelord Crown', 109999: 'Goddess Tear' };
const HEROES_A = [110003, 110010, 110021, 110005];
const HEROES_B = [110006, 110010, 110004, 110011];

function team(id: string, heroes: number[], gear: number): BTeam {
  const t = new BTeam(id, true, id);
  t.manaBase = Number(globalStr('initMana')) || 3;
  heroes.forEach((h, i) => {
    const lv = table('Cfg_HeroLvUp_Json')[h * 100 + 1] ?? {};
    const hero = table('Cfg_Hero_Json')[h] ?? {};
    t.cells.push(new BCell(t, `${id}_${i + 1}`, i + 1, h, 1, Number(lv.hpMax), Number(lv.hpMax), Number(lv.attack), 0, Number(hero.max_anger) || 100,
      h * 10, `${id}_${h}`, gear ? [gear] : [], 0));
  });
  return t;
}

// effect script errors are logged as warnings: count them
let errors = 0;
const origWarn = console.warn;
const origLog = console.log;
const hook = (orig: typeof console.log) => (...a: unknown[]) => {
  if (a.some((x) => typeof x === 'string' && x.includes('effect row'))) { errors++; return; }
  orig(...a);
};
console.warn = hook(origWarn);

function run(gear: number, seed: number) {
  const a = team('A', HEROES_A, gear), b = team('B', HEROES_B, 109909);
  const e = new Engine(`g${gear}_${seed}`, [a, b], { seed });
  const states = new Map<number, number>();
  const take = () => {
    for (const ev of e.takeEvents()) {
      if (ev.type === 'StateEvent' && ev.body.ty === 1 && String(ev.body.ownerid).startsWith('B') === false) {
        states.set(Number(ev.body.statecfgid), (states.get(Number(ev.body.statecfgid)) ?? 0) + 1);
      }
      if (ev.type === 'StateEvent' && ev.body.ty === 1 && String(ev.body.ownerid).startsWith('B')) {
        const k = -Number(ev.body.statecfgid); // negative = on the enemy team
        states.set(k, (states.get(k) ?? 0) + 1);
      }
    }
  };
  e.start(); e.startTurn(a); take();
  let turns = 0;
  while (!e.over && turns < 60) {
    const t = e.turnTeam;
    for (let i = 0; i < 12 && !e.over; i++) {
      const p = e.aiPick(t);
      if (!p) break;
      if (e.useCard(t, p.card.uid, p.target?.cellid ?? '')) break;
      take();
    }
    e.endTurn(t); take(); turns++;
  }
  return { states, ended: !!e.over, winA: e.over?.teamid === 'A' };
}

function sum(gear: number) {
  const tot = new Map<number, number>(); let ended = 0, wins = 0;
  const e0 = errors;
  for (let s = 1; s <= N; s++) {
    const r = run(gear, s);
    for (const [k, v] of r.states) tot.set(k, (tot.get(k) ?? 0) + v);
    if (r.ended) ended++;
    if (r.winA) wins++;
  }
  return { tot, ended, wins, errors: errors - e0 };
}

const base = sum(109909); // a released gear piece on team A for comparison
origLog(`baseline (released gear 109909): ${base.ended}/${N} ended, A won ${base.wins}, script errors ${base.errors}`);
for (const [id, name] of Object.entries(GEAR)) {
  const r = sum(Number(id));
  const only: string[] = [];
  for (const [k, v] of r.tot) {
    const b = base.tot.get(k) ?? 0;
    if (v > b * 1.5 + 2) only.push(`${k < 0 ? 'enemy ' : ''}${stateName(Math.abs(k))} ${b}->${v}`);
  }
  origLog(`${name} (${id}): ${r.ended}/${N} ended, A won ${r.wins}, script errors ${r.errors}; more often: ${only.slice(0, 8).join(', ') || '-'}`);
}
