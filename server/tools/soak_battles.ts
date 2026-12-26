// Soak test: many AI-vs-AI battles with random released heroes, gear and battle items, through applyAct like live battles.
// After every action: no exception, hand <= limit, 0 <= mana <= max, 0 <= HP <= max HP, Shield <= max HP, 0 <= energy <= max, no status over
// its stack limit, only known card ids in hands, no engine
// warnings; a battle still running after 60 turns counts as a stall.
// Usage: npx tsx tools/soak_battles.ts [battles=200] [seed=1]
import { table, globalStr } from '../src/cfg.ts';
import { log } from '../src/log.ts';
import { Engine, BTeam, BCell, type BCard } from '../src/battle/engine.ts';
import { applyAct, type Act, type InitState } from '../src/battle/replay.ts';

const N = Number(process.argv[2]) || 200;
let rng = Number(process.argv[3]) || 1;
const rand = (n: number) => { rng = (rng * 1103515245 + 12345) % 2147483648; return rng % n; };
const now = Date.now() / 1000;
const items = Object.values(table('Cfg_Item_Json')).filter((r) => Number(r.beginDate || 0) <= now);
const heroes = items.filter((r) => Number(r.itemType) === 3).map((r) => Number(r.para1)).filter((h) => table('Cfg_Hero_Json')[h] && table('Cfg_HeroLvUp_Json')[h * 100 + 1]);
const gear = items.filter((r) => Number(r.itemType) === 5).map((r) => Number(r.para1)).filter((g) => table('Cfg_SkillDefine_Json')[g]);
const bitems = items.filter((r) => Number(r.itemType) === 6).map((r) => Number(r.para1)).filter((s) => table('Cfg_SkillDefine_Json')[s]);
const pick = <T,>(a: T[], k: number) => { const c = [...a]; const out: T[] = []; while (out.length < k && c.length) out.push(c.splice(rand(c.length), 1)[0]); return out; };

const talents = new Map<number, number[]>();
for (const t of Object.values(table('Cfg_HeroTalent_Json'))) if (Number(t.visible)) talents.set(Number(t.heroId), [...(talents.get(Number(t.heroId)) ?? []), Number(t.id)]);

let warns: string[] = [];
const origWarn = log.warn;
log.warn = (m: string) => { warns.push(m); };

function team(id: string): BTeam {
  const t = new BTeam(id, true, id);
  t.manaBase = Number(globalStr('initMana')) || 3;
  pick(heroes, 4).forEach((h, i) => {
    const lv = table('Cfg_HeroLvUp_Json')[h * 100 + 1] ?? {};
    const hero = table('Cfg_Hero_Json')[h] ?? {};
    const eq = rand(3) ? pick(gear, 1) : [];
    t.cells.push(new BCell(t, `${id}_${i + 1}`, i + 1, h, 1, Number(lv.hpMax), Number(lv.hpMax), Number(lv.attack), 0, Number(hero.max_anger) || 100, h * 10, `${id}_${h}`, eq, rand(3) ? pick(talents.get(h) ?? [], 1)[0] ?? 0 : 0));
  });
  t.initItems = pick(bitems, 2);
  return t;
}

const problems: Record<string, string[]> = {};
const note = (kind: string, what: string) => { (problems[kind] ??= []).length < 5 && problems[kind].push(what); };
let stalls = 0, done = 0, actions = 0;
for (let b = 0; b < N; b++) {
  const A = team('A'), B = team('B');
  const e = new Engine(`soak${b}`, [A, B], { seed: 1000 + b, aiEase: 0, aiPlaysAll: true }); // the AI as live (battle.ts aiOpts)
  const lineup = (t: BTeam) => `${t.cells.map((c) => c.heroId).join('/')} gear ${t.cells.map((c) => c.initItems[0] ?? 0).join('/')} items ${t.initItems}`;
  const where = () => `battle ${b} (A ${lineup(A)} vs B ${lineup(B)}) round ${e.roundIdx}`;
  const handBefore = new Map<BTeam, [number, number]>(), shieldBefore = new Map<BCell, number>();
  try {
    e.start();
    const st: InitState = { inits: new Map(e.teams.map((t) => [t, e.dealInit(t, 5)] as [BTeam, BCard[]])) };
    e.takeEvents();
    const act = (a: Act) => {
      warns = [];
      const r = applyAct(e, st, a);
      e.takeEvents();
      actions++;
      for (const w of warns) note('engine warning', `${w.slice(0, 160)} @ ${where()}`);
      for (const t of e.teams) {
        // A hand may stay above the limit when the limit drops (a hero with "+1 hand limit" dies): cards are never taken away.
        // Only a hand that grew while over the limit is wrong.
        // (One action can raise the hand under the old limit and then lower the limit, so the old limit counts too.)
        const [prev, prevLimit] = handBefore.get(t) ?? [0, 10];
        const limit = Math.max(prevLimit, e.handLimit(t));
        if (t.cardsNow.length > limit && t.cardsNow.length > prev) note('hand over limit', `${t.teamid} ${prev} -> ${t.cardsNow.length}/${limit} @ ${where()}`);
        handBefore.set(t, [t.cardsNow.length, e.handLimit(t)]);
        if (t.manaNow < 0 || t.manaNow > Math.max(e.manaMax(t), 10)) note('mana out of range', `${t.teamid} ${t.manaNow}/${e.manaMax(t)} @ ${where()}`);
        for (const c of t.cardsNow) if (!table('Cfg_SkillDefine_Json')[c.skillId]) note('unknown card in hand', `${c.skillId} @ ${where()}`);
        for (const c of t.cells) {
          // (max HP can drop below a Shield that was fine: only one that grew counts)
          const sh = c.states.filter((s) => s.cfgId === 19).flatMap((s) => s.seq).reduce((x, q) => x + (q.key === 'LE18' ? q.value : 0), 0);
          if (sh > e.hpMax(c) && sh > (shieldBefore.get(c) ?? 0)) note('Shield over max HP', `${c.heroId} ${sh}/${e.hpMax(c)} after ${JSON.stringify(a)} @ ${where()}`);
          shieldBefore.set(c, sh);
          if (c.anger < 0 || c.anger > c.angerMax || !Number.isInteger(c.anger)) note('energy out of range', `${c.heroId} ${c.anger}/${c.angerMax} @ ${where()}`);
          if (!Number.isInteger(c.hpNow)) note('HP not whole', `${c.heroId} ${c.hpNow} @ ${where()}`);
          for (const s of c.states) {
            const lim = Number(s.cfg.stack_limit), max = s.cfgId === 8 ? 3 : lim;
            if (max > 0 && s.nowStack > max || s.nowStack < 0) note('status over its limit', `${c.heroId} state ${s.cfgId} ${s.nowStack}/${max} @ ${where()}`);
            if (!Number.isInteger(s.nowStack)) note('fractional stack', `${c.heroId} state ${s.cfgId} ${s.nowStack} after ${JSON.stringify(a)} @ ${where()}`);
            if (s.seq.some((q) => !Number.isFinite(q.value))) note('status without a number', `${c.heroId} state ${s.cfgId} @ ${where()}`);
          }
          if (c.states.filter((s) => s.cfgId === 19).length > 1) note('two Shields', `${c.heroId} @ ${where()}`);
        }
        for (const c of t.cells) if (c.hpNow < 0 || c.hpNow > e.hpMax(c)) note('HP out of range', `${c.heroId} ${c.hpNow}/${e.hpMax(c)} @ ${where()}`);
      }
      return r;
    };
    act({ op: 'finishInit', t: 0, discard: [] });
    act({ op: 'finishInit', t: 1, discard: [] });
    st.inits = undefined;
    act({ op: 'startFight' });
    for (let turns = 0; !e.over && turns < 60; turns++) {
      const t = e.turnTeam;
      const ti = e.teams.indexOf(t);
      for (let i = 0; i < 100 && !e.over; i++) {
        if (e.pendingChoice?.team === t) act({ op: 'choose', t: ti, uids: [] });
        const p = e.aiPick(t);
        if (!p) break;
        const r = act({ op: 'useCard', t: ti, uid: p.card.uid, target: p.target?.cellid ?? '' });
        if (r) { note('AI pick refused', `card ${p.card.skillId} -> ${r} @ ${where()}`); break; }
      }
      if (!e.over) act({ op: 'endTurn', t: ti });
    }
    if (e.over) done++;
    else { stalls++; note('stall (60 turns)', where()); }
  } catch (err) {
    note('exception', `${String((err as Error).stack ?? err).split('\n').slice(0, 3).join(' | ')} @ ${where()}`);
  }
}
log.warn = origWarn;
console.log(`${N} battles, ${actions} actions: ${done} finished, ${stalls} stalled`);
for (const [k, v] of Object.entries(problems)) { console.log(`== ${k}`); for (const x of v) console.log('  ' + x); }
process.exit(0);
