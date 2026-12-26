// Bonus audit: plays every pair of cards of every hero (each talent's kit, options and made cards included) and every gear / battle item
// with a hero's cards, plain and with one bonus at a time, and compares every single hit, heal and Shield. A card's number may only
// change by the bonus's factor, at the right moment: the caster's side when the card is played, the receiver's when it lands. Pairs
// matter: a card that sets off another card's stored damage was missed by one-card checks (Astral Blast on Meteor Shower, 2026-12-26).
//   npx tsx tools/audit_bonuses.ts               everything, on 8 processes (~30 s): lists what is not as expected, exit code 1
//   npx tsx tools/audit_bonuses.ts 110039,110051  these heroes only (test_bonuses.ts)
// Run it after every change to card scripts, statuses, gear or the engine's bonuses.
import { spawn } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { table } from '../src/cfg.ts';
import { log as srvLog } from '../src/log.ts';
import { Engine, BTeam, BCell, BCard, BState } from '../src/battle/engine.ts';
for (const k of ['warn', 'info', 'game'] as const) (srvLog as any)[k] = () => {};
const n = (v: unknown) => Number(v) || 0;
const child = process.argv[2] === '--shard';
const [shard, of] = child ? process.argv[3].split('/').map(Number) : [1, 1];
const only = ((child ? process.argv[4] : process.argv[2]) ?? '').split(',').filter(Boolean).map(Number);
const S = table('Cfg_SkillDefine_Json'), H = table('Cfg_Hero_Json'), T = table('Cfg_HeroTalent_Json'), lang = table('Cfg_Language_Json');
const en = (k: unknown) => String((lang[String(k ?? '')] as any)?.en ?? '').replace(/<[^>]+>/g, '').replace(/\s+/g, ' ').trim();
const nm = (id: number) => `${id} ${en(S[id]?.name_language)}`;
const ids = (s: unknown) => String(s ?? '').split(';').map(Number).filter((x) => x && S[x]);

const HP = 100000, ATK = 100;
const mk = (t: BTeam, pos: number, h: number, talent = 0) => { const c = new BCell(t, `${t.teamid}_${pos}`, pos, h, 1, HP, HP, ATK, 0, 1000, h * 10, `${t.teamid}_${h}`, [], 0); if (talent) (c as any).talent = talent; return c; };
type Mod = { on: 'caster' | 'foes' | 'allies' | 'others' | 'card'; keys: string[]; v: number; when: 'all' | 'cast' | 'land' };
const k8 = (f: string) => [1, 2, 3, 4, 5, 6, 7, 8].map((i) => `${f}_${i}`);
const MODS: Record<string, Mod> = {
  'dealt': { on: 'caster', keys: ['LE5_0'], v: 1, when: 'all' }, 'dealt, only while playing': { on: 'caster', keys: ['LE5_0'], v: 1, when: 'cast' },
  'dealt, only after playing': { on: 'caster', keys: ['LE5_0'], v: 1, when: 'land' }, 'dealt extra': { on: 'caster', keys: ['LE34_0'], v: 1, when: 'all' },
  'dealt by kind': { on: 'caster', keys: k8('LE5'), v: 1, when: 'all' },
  'taken': { on: 'foes', keys: ['LE7_0'], v: 1, when: 'all' }, 'taken, only while playing': { on: 'foes', keys: ['LE7_0'], v: 1, when: 'cast' },
  'taken, only after playing': { on: 'foes', keys: ['LE7_0'], v: 1, when: 'land' },
  'healing given': { on: 'caster', keys: ['LE9_0'], v: 1, when: 'all' }, 'healing given by kind': { on: 'caster', keys: k8('LE9'), v: 1, when: 'all' },
  'healing received': { on: 'allies', keys: ['LE11_0'], v: 1, when: 'all' },
  'Shield given': { on: 'caster', keys: ['LE31_0'], v: 1, when: 'all' }, 'Shield given by kind': { on: 'caster', keys: k8('LE31'), v: 1, when: 'all' },
  'Shield received': { on: 'allies', keys: ['LE32_0'], v: 1, when: 'all' }, 'emblem': { on: 'card', keys: [], v: 0.5, when: 'all' },
  // Rune Pupil / Infinite Helmet style, for every card kind: counts once, also in healing or Shield made from the hit
  'all in one': { on: 'caster', keys: [...k8('LE5'), ...k8('LE9'), ...k8('LE31')], v: 1, when: 'all' },
  // must not matter: the target's and the other allies' own bonuses, what the caster itself receives
  'WRONG foes deal more': { on: 'foes', keys: ['LE5_0', 'LE34_0', ...k8('LE5')], v: 1, when: 'all' },
  'WRONG foes give more': { on: 'foes', keys: ['LE9_0', 'LE31_0', ...k8('LE9'), ...k8('LE31')], v: 1, when: 'all' },
  'WRONG others deal and give more': { on: 'others', keys: ['LE5_0', 'LE34_0', 'LE9_0', 'LE31_0', ...k8('LE5'), ...k8('LE9'), ...k8('LE31')], v: 1, when: 'all' },
  'WRONG caster takes more': { on: 'caster', keys: ['LE7_0', 'LE15'], v: 1, when: 'all' },
  'energy': { on: 'allies', keys: ['LE15'], v: 1, when: 'all' },
};
type Hit = { k: 'D' | 'H' | 'S' | 'E'; cell: string; row: number; v: number; phase: string; by: string; card: number };
let carrier = 0;
function run(hero: number, talent: number, seq: number[], opt: number, mod: Mod | null) {
  const A = new BTeam('A', false, 'A'), B = new BTeam('B', true, 'B');
  [hero, ...[110001, 110002, 110004, 110003].filter((h) => h !== hero)].slice(0, 4).forEach((h, i) => A.cells.push(mk(A, i + 1, h, i ? 0 : talent)));
  [110001, 110003, 110004, 110002].forEach((h, i) => B.cells.push(mk(B, i + 1, h)));
  const e = new Engine('audit', [A, B], { seed: 7 }) as any, hits: Hit[] = [];
  let phase = 'start', chose = 0;
  const rec = (k: Hit['k'], cell: BCell, v: number) => hits.push({ k, cell: cell.cellid, row: e.ctx.effRow, v, phase, by: e.ctx.atkCell?.cellid ?? '', card: e.ctx.nowSkill?.skillId ?? 0 });
  const dmg = e.damage.bind(e), heal = e.applyHeal.bind(e), add = e.addState.bind(e);
  e.damage = (kind: number, t: BCell, ...r: unknown[]) => { const i = hits.length; if (t) rec('D', t, 0); const out = dmg(kind, t, ...r); if (t) hits[i].v = n(out?.[0]); return out; };
  e.applyHeal = (t: BCell, v: number, c: unknown) => { rec('H', t, v); return heal(t, v, c); };
  e.addState = (o: any, id: number, s: number, en2: any[] = []) => { if (id === 19 && o instanceof BCell) rec('S', o, n(en2.find((x) => x.key === 'LE18')?.value)); return add(o, id, s, en2); };
  const ang = e.addAnger.bind(e);
  e.addAnger = (c: BCell, d: number, ...r: unknown[]) => { const was = c.anger; const i = hits.length; rec('E', c, 0); const out = ang(c, d, ...r); hits[i].v = c.anger - was; return out; };
  e.start(); if (e.turnTeam !== A) e.endTurn(B);
  const setHp = () => { for (const c of [...A.cells, ...B.cells]) if (c.hpNow > 0) { c.hpNow = c.team === A ? HP * 0.9 : HP / 2; c.anger = 300; } };
  setHp();
  const on = () => { if (mod && mod.on !== 'card') for (const c of mod.on === 'caster' ? [A.cells[0]] : mod.on === 'foes' ? B.cells : mod.on === 'others' ? A.cells.slice(1) : A.cells) { const st = new BState(`probe${++carrier}`, 999900, {} as any, c, c.cellid, 1, 0); st.seq = mod.keys.map((key) => ({ key, value: mod.v, perStack: false })); c.states.push(st); } };
  const off = () => { for (const c of [...A.cells, ...B.cells]) c.states = c.states.filter((s) => s.cfgId !== 999900); };
  const play = (id: number) => {
    if (e.over) return;
    const type = n(S[id].skill_type), own = n(S[id].owner), item = type === 9 || (type === 8 && !own);
    for (const target of [B.cells[0].cellid, A.cells[1].cellid, A.cells[0].cellid]) {
      const card = new BCard(`c${id}_${carrier++}`, id, A, item && type === 9 ? null : A.cells[0]);
      A.manaNow = 30; A.cells[0].anger = A.cells[0].angerMax;
      if (type === 3) A.bigskills = [card]; else A.cardsNow = [card];
      if (mod?.on === 'card') add(card, 46, 1);
      if (e.useCard(A, card.uid, target) === 0) break;
    }
    for (let i = 0; i < 4 && e.pendingChoice; i++) { const l = e.pendingChoice.team.selectLib1; chose = Math.max(chose, l.length); e.choose(e.pendingChoice.team, l.length ? [l[opt % l.length].uid] : []); }
    A.cardsNow = []; setHp();
  };
  hits.length = 0;
  if (mod && mod.when !== 'land') on();
  seq.forEach((id, i) => { phase = `play ${i + 1}`; play(id); });
  if (mod?.when === 'cast') off();
  if (mod?.when === 'land') on();
  for (const p of ['end of own turn', 'end of their turn', 'end of 2nd own turn', 'end of their 2nd turn']) { if (e.over) break; phase = p; A.cardsNow = []; B.cardsNow = []; e.endTurn(e.turnTeam); setHp(); }
  return { hits, chose };
}

/** row|modifier|kind of hit -> factor -> [count, example] */
const seen = new Map<string, Map<string, [number, string]>>();
let runs = 0, flows = 0; const errs = new Map<string, number>(), flowEx = new Map<string, string>();
function compare(hero: number, talent: number, seq: number[]) {
  for (let opt = 0, opts = 1; opt < opts; opt++) {
    let base;
    try { base = run(hero, talent, seq, opt, null); } catch (x) { errs.set(`${seq.map(nm)}: ${(x as Error).message}`, 1); return; }
    opts = Math.min(4, Math.max(opts, base.chose));
    for (const [name, mod] of Object.entries(MODS)) {
      runs++;
      const kinds = /Shield/.test(name) ? 'S' : /healing/.test(name) ? 'H' : name === 'energy' ? 'E' : /emblem|all in one|WRONG/.test(name) ? 'DHS' : 'D';
      if (!base.hits.some((h) => kinds.includes(h.k))) continue;
      const m = run(hero, talent, seq, opt, mod).hits;
      const where = `${hero}${talent ? ` t${talent % 1000}` : ''} [${seq.map(nm).join(' > ')}]${opt ? ` option ${opt + 1}` : ''}`;
      if (m.length !== base.hits.length || m.some((h, i) => h.row !== base.hits[i].row || h.cell !== base.hits[i].cell || h.k !== base.hits[i].k)) { flows++; if (!flowEx.has(name)) flowEx.set(name, where); continue; }
      base.hits.forEach((h, i) => {
        if (!kinds.includes(h.k) || h.v <= 0) return;
        const f = m[i].v / h.v, r = Math.abs(f - Math.round(f * 2) / 2) < 0.06 ? String(Math.round(f * 2) / 2) : f.toFixed(2);
        const side = h.cell.startsWith('B') ? 'foe' : 'own', late = h.phase.startsWith('play') ? 'now' : 'later';
        const key = `${name}|${h.k}|${h.row}|${late}|${side}`;
        const t = seen.get(key) ?? seen.set(key, new Map()).get(key)!;
        const c = t.get(r) ?? t.set(r, [0, `${where} ${h.phase}, ${h.v} -> ${m[i].v}, runs as ${h.by || 'team'}`]).get(r)!; c[0]++;
      });
    }
  }
}
const jobs: (() => void)[] = [];
for (const h of Object.values(H)) {
  const id = n(h.id ?? h.hero_id); if (!ids(h.skills).length || (only.length && !only.includes(id))) continue;
  const kits: [number, number[]][] = [[0, [...ids(h.skills), ...ids(h.derivedSkill)]]];
  for (const t of Object.values(T)) if (n(t.heroId) === id) kits.push([n(t.id), [...ids(t.skill), ...ids(t.derivedSkill)]]);
  const done = new Set<string>();
  for (const [t, kit] of kits) for (const a of new Set(kit)) for (const b of new Set(kit)) { const key = `${t && 1}|${a}|${b}`; if (!t && done.has(key)) continue; done.add(key); jobs.push(() => compare(id, t, [a, b])); }
}
if (!only.length) for (const g of Object.values(S)) if ([8, 9].includes(n(g.skill_type)) && !n(g.owner) && en(g.skillDesc_language)) {
  for (const [h, k] of [[110003, ids(H[110003].skills)], [110004, ids(H[110004].skills)], [110001, ids(H[110001].skills)]] as [number, number[]][]) for (const c of k.slice(0, 5)) jobs.push(() => compare(h, 0, [n(g.skill_id), c]));
}
type Out = { runs: number; flows: number; errs: string[]; seen: [string, [string, [number, string]][]][] };
if (child) {
  jobs.forEach((j, i) => { if (i % of === shard - 1) j(); });
  fs.writeFileSync(process.argv[5], JSON.stringify({ runs, flows, errs: [...errs.keys()], seen: [...seen].map(([k, v]) => [k, [...v]]) } satisfies Out));
  process.exit(0);
}

/** Rows that are right although the factor is not the plain one. */
const KNOWN: Record<string, string> = Object.fromEntries(([
  ['self-damage and HP costs are fixed amounts', '2453004 2453104 2454003 2454104 2465103 2485002 2486005 2486105 2487007 2487107 2488005 2488105 2996403'],
  ['recoil: a share of the hit, whose target took more', '2001052 2034016 2083002 2084002 2084102 2085002 2085102'],
  ['items have no caster', '2994001 2994201 2994401 2995302 2995701 5043001'],
  ['a status or gear of the hero, not a card: general bonuses only', '911002 915001 5023001 5024001 5026001 5051001'],
  ['stored at the end of the own turn, not when the card was played', '5033001'],
  ['Shield turned into healing by the hero who has it', '5010001'],
  ['copies the hit (Burn, "the same amount as delayed damage"): the hit had the target\'s side', '5039001 5042001 5045001'],
  ['the attacker takes the Counter', '1061007'],
  ['grows with the Shield, which the bonus raised', '2422001 2422101'],
  ['counts as a Skill and an Attack card: both kinds', '2034017 2225119 2426011 2426111 3990801'],
  ['up to the energy limit', '1020010 5027001'],
] as [string, string][]).flatMap(([why, rows]) => rows.split(' ').map((r) => [r, why])));
/** Bonuses of the same kind add up: +100% on top of Vulnerable's +25% is 2.25 / 1.25. */
const ADDS_UP = [1.8, 1.67, 3, 1.83, 1.5, 2.67, 1.4, 1.33, 2.5];
const near = (f: number, l: number[]) => l.some((x) => Math.abs(f - x) < 0.015);
function expected(name: string, late: string, side: string): number {
  if (name.startsWith('WRONG') || name === 'dealt, only after playing') return 1;
  if (name === 'taken, only while playing') return late === 'now' && side === 'foe' ? 2 : 1;
  if (name === 'taken, only after playing') return late === 'later' && side === 'foe' ? 2 : 1;
  if (name === 'taken' && side === 'own' || ['healing received', 'Shield received', 'energy'].includes(name) && side === 'foe') return 1;
  return 2;
}
const t0 = Date.now(), n8 = only.length ? Math.min(4, only.length) : 8, dir = fs.mkdtempSync(path.join(os.tmpdir(), 'bonuses-'));
const outs = await Promise.all(Array.from({ length: n8 }, (_, i) => new Promise<Out>((done, fail) => {
  const f = path.join(dir, `${i}.json`);
  spawn(process.execPath, [...process.execArgv, fileURLToPath(import.meta.url), '--shard', `${i + 1}/${n8}`, only.join(','), f], { stdio: ['ignore', 'ignore', 'inherit'] })
    .on('exit', (code) => (code ? fail(new Error(`part ${i + 1} ended with ${code}`)) : done(JSON.parse(fs.readFileSync(f, 'utf8')))));
})));
fs.rmSync(dir, { recursive: true });
const all = new Map<string, Map<string, [number, string]>>();
for (const o of outs) for (const [k, v] of o.seen) { const t = all.get(k) ?? all.set(k, new Map()).get(k)!; for (const [r, [c, ex]] of v) t.set(r, [(t.get(r)?.[0] ?? 0) + c, t.get(r)?.[1] ?? ex]); }
const bad: string[] = [];
for (const [key, v] of all) {
  const [name, kind, row, late, side] = key.split('|');
  for (const [r, [c, ex]] of v) {
    const f = Number(r), want = expected(name, late, side);
    if (KNOWN[row] && f <= 4) continue; // (4: two card kinds at once)
    // the emblem is on Skill cards only: 1.5, less where a plain part is added, never twice (2.25)
    if (name === 'emblem' ? f >= 1 && f <= 1.68 : f === want || want === 2 && near(f, ADDS_UP)) continue;
    bad.push(`${name}: ${ { D: 'damage', H: 'healing', S: 'Shield', E: 'energy' }[kind] } x${r} instead of x${name === 'emblem' ? 1.5 : want}, row ${row} (${c}x), e.g. ${ex}`);
  }
}
const errors = outs.flatMap((o) => o.errs);
for (const x of [...errors.map((x) => `error: ${x}`), ...bad]) console.log(`FAIL ${x}`);
console.log(`${outs.reduce((x, o) => x + o.runs, 0)} battles, ${new Set([...all.keys()].map((k) => k.split('|')[2])).size} script rows, ${bad.length + errors.length} not as expected, ${Math.round((Date.now() - t0) / 1000)} s`);
process.exit(bad.length || errors.length ? 1 : 0);
