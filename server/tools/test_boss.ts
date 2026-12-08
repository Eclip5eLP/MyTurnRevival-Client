// Boss battle (src/boss.ts): AI-played decks against the boss, straight through the engine: it can't die, the fight ends after 10
// player turns or a wipe, the score adds up, Stun doesn't stick (Frost does), and a battle replays identically.   [FROST=1] npx tsx tools/test_boss.ts [boss] [runs]
// FROST=1: the boss is frozen on every turn (the most a Frost team could do).
import { table } from '../src/cfg.ts';
import { Engine, BTeam, BCell } from '../src/battle/engine.ts';
import { applyAct, digest, type Act } from '../src/battle/replay.ts';
import { BOSSES, bossOpts, bossPlan, bossScore, bossTeams, BOSS_TURNS } from '../src/boss.ts';
const id = process.argv[2] || 'bloodwitch', runs = Number(process.argv[3]) || 200;
const mk = (t: BTeam, pos: number, h: number, lv: number, equip = 0) => {
  const row = table('Cfg_HeroLvUp_Json')[h * 100 + lv] ?? table('Cfg_HeroLvUp_Json')[h * 100 + 1], cfg = table('Cfg_Hero_Json')[h];
  return new BCell(t, `${t.teamid}_${pos}`, pos, h, lv, Number(row.hpMax), Number(row.hpMax), Number(row.attack), Number(cfg.init_anger) || 0, Number(cfg.max_anger) || 100, h * 10, `${t.teamid}_${h}`, equip ? [equip] : [], 0);
};
const npcs = Object.values(table('Cfg_ArenaNPC_Json')).filter((r) => r.matchNpc === 1 && r.isPvpAI === 1);
const { BCard } = await import('../src/battle/engine.ts');
const ex = (t: BTeam) => { for (const c of t.cells) {
  const s = String(table('Cfg_Hero_Json')[c.heroId].skills).split(';').map(Number).find((x) => Number(table('Cfg_SkillDefine_Json')[x]?.skill_type) === 3);
  if (s) t.bigskills.push(new BCard(`skillex${c.cellid.replace(/_/g, 'x')}`, s, t, c));
} };
function setup(npc: any, seed: number) {
  const a = new BTeam('A', false, 'A');
  for (let i = 0; i < 4; i++) a.cells.push(mk(a, i + 1, Number(npc[`heroId${i}`]), Number(npc[`heroLv${i}`]) || 1, Number(npc[`equip${i}`]) || 0));
  a.initItems = [npc.prop1, npc.prop2].map((x: any) => Number(table('Cfg_Item_Json')[x]?.para1) || 0).filter(Boolean);
  const row = table('Cfg_ArenaNPC_Json')[BOSSES[id].npc];
  const b = new BTeam(String(row.id), true, 'boss');
  b.cells.push(mk(b, 2, Number(row.heroId1), 10));
  for (const t of [a, b]) { t.manaBase = t.manaNow = 3; ex(t); }
  bossTeams([a, b], id);
  const e = new Engine('boss', [a, b], { seed, aiEase: 0, ...bossOpts([a, b]) });
  e.start();
  return e;
}
let bad = 0;
const refused: Record<number, number> = {}; // 3: the card is gone (discarded), 4: not enough Mana (Fatigue, ...): the player's doing
const fail = (m: string) => { bad++; console.log('FAIL', m); };
const res: { score: number; turns: number; wiped: boolean; npc: any; lost: number[] }[] = [];
for (let k = 0; k < runs; k++) {
  const npc = npcs[(k * 7919) % npcs.length];
  const e = setup(npc, 1000 + k);
  const acts: Act[] = [];
  const act = (a: Act) => { a.rng = e.rngState; acts.push(a); const r = applyAct(e, {}, a); e.takeEvents(); return r; };
  act({ op: 'startFight' });
  const boss = e.teams[1].cells[0];
  const lost: number[] = [];
  for (let g = 0; !e.over && g < 60; g++) {
    const t = e.turnTeam;
    if (t.isNPC) {
      const hp = () => e.teams[0].cells.reduce((n, c) => n + Math.max(0, c.hpNow), 0);
      const h0 = hp();
      act({ op: 'bossHand', t: 1, skills: bossPlan(e, t, id) });
      for (const c of [...e.bossCards]) if (!e.over) { const r = act({ op: 'useCard', t: 1, uid: c.uid, target: e.bossTarget(c)?.cellid ?? '' }); if (r) refused[r] = (refused[r] ?? 0) + 1; }
      lost.push(h0 - hp());
    } else {
      if (k === 0) e.addState(boss, 3, 1);
      if (boss.states.some((s) => s.cfgId === 3)) fail('the boss is stunned');
      for (let n = 0; n < 25 && !e.over; n++) {
        if (e.pendingChoice?.team === t) { act({ op: 'choose', t: 0, uids: [] }); continue; }
        const p = e.aiPick(t);
        if (!p || act({ op: 'useCard', t: 0, uid: p.card.uid, target: p.target?.cellid ?? '' })) break;
      }
    }
    if (process.env.FROST && !e.over && !t.isNPC) { e.addState(boss, 11, 1); if (!boss.states.some((s) => s.cfgId === 11)) fail('Frost does not stick'); }
    if (!e.over) act({ op: 'endTurn', t: e.teams.indexOf(t) });
    if (boss.hpNow <= 0) fail(`run ${k}: the boss died`);
  }
  if (!e.over) fail(`run ${k}: never ended`);
  const wiped = e.over === e.teams[1];
  if (!wiped && e.roundIdx + 1 !== BOSS_TURNS) fail(`run ${k}: ended in turn ${e.roundIdx + 1}`);
  res.push({ score: bossScore(e), turns: e.roundIdx + 1, wiped, npc, lost });
  if (k < 10 && !process.env.FROST) {
    const r = setup(npc, 1000 + k);
    for (const a of acts) { r.rngState = a.rng!; applyAct(r, {}, a); r.takeEvents(); }
    if (digest(r) !== digest(e) || bossScore(r) !== bossScore(e)) fail(`run ${k}: the replay differs`);
  }
}
const q = (x: number[], p: number) => [...x].sort((a, b) => a - b)[Math.floor((x.length - 1) * p)];
const s = res.map((r) => r.score);
console.log(`${runs} runs, damage: min ${q(s, 0)}, 10% ${q(s, .1)}, median ${q(s, .5)}, 90% ${q(s, .9)}, max ${q(s, 1)}; survived all ${BOSS_TURNS} turns: ${res.filter((r) => !r.wiped).length}; wiped in turn: ` +
  Object.entries(res.filter((r) => r.wiped).reduce((m: any, r) => (m[r.turns] = (m[r.turns] ?? 0) + 1, m), {})).map(([t, n]) => `${t}:${n}`).join(' '));
for (let t = 0; t < 10; t++) { const x = res.map((r) => r.lost[t]).filter((v) => v !== undefined); if (x.length) console.log(`  boss turn ${t + 1}: team HP lost, median ${q(x, .5)} (${x.length} fights)`); }
console.log('  boss cards refused, by reason:', JSON.stringify(refused));
const top = [...res].sort((a, b) => b.score - a.score)[0];
console.log('  best deck', [0, 1, 2, 3].map((i) => top.npc[`heroId${i}`]).join('/'), top.score);
console.log(bad ? 'FAIL' : 'OK');
process.exit(bad ? 1 : 0);
