// Talent audit: plays the cards a talent changes next to the originals in the same prepared battle and prints what each did, to be read
// against the talent's text.   npx tsx tools/audit_talents.ts [talentId ...]
import { table } from '../src/cfg.ts';
import { Engine, BTeam, BCell, BCard } from '../src/battle/engine.ts';
const n = (v: unknown) => Number(v) || 0;
const T = table('Cfg_HeroTalent_Json'), H = table('Cfg_Hero_Json'), S = table('Cfg_SkillDefine_Json'), ST = table('Cfg_SkillState_Json');
const lang = table('Cfg_Language_Json');
const en = (k: unknown) => String(lang[String(k ?? '')]?.en ?? '').replace(/<[^>]+>/g, '').replace(/\s+/g, ' ').trim();
const lv = (h: number) => table('Cfg_HeroLvUp_Json')[h * 100 + 1] ?? {};
export const mk = (t: BTeam, pos: number, h: number, hp = 0, talent = 0) => new BCell(t, `${t.teamid}_${pos}`, pos, h, 1, hp || n(lv(h).hpMax), hp || n(lv(h).hpMax), n(lv(h).attack), 0, 100, h * 10, `${t.teamid}_${h}`, [], talent);
export function battle(hero: number, talent: number, prep: boolean) {
  const A = new BTeam('A', false, 'A'), B = new BTeam('B', true, 'B');
  [hero, 110001, 110002, 110003].map((h, i) => (i && h === hero ? 110011 : h)).forEach((h, i) => A.cells.push(mk(A, i + 1, h, 200, i ? 0 : talent)));
  [110006, 110008, 110014, 110024].map((h) => (h === hero ? 110012 : h)).forEach((h, i) => B.cells.push(mk(B, i + 1, h, 200)));
  const e = new Engine(`t${hero}`, [A, B], { seed: 7 });
  e.start();
  e.startTurn(A);
  A.cardsNow = [];
  for (const c of A.cells) { c.hpNow = 100; c.anger = 20; }
  for (const c of B.cells) c.anger = 50;
  A.manaNow = 10;
  if (prep) {
    e.addState(A.cells[0], 8, 2);
    e.addState(A.cells[0], 19, 1, [{ key: 'LE18', value: 30, perStack: false }]);
    e.addState(A.cells[0], 56, 2);
    e.addState(A.cells[1], 12, 1);
    e.addState(A.cells[0], 28, 1);
    B.cells[1].hpNow = 4;
    for (const [i, id, st] of [[0, 11, 1], [0, 28, 2], [0, 7, 1], [0, 2, 1], [2, 104651, 1], [2, 22, 1]]) e.addState(B.cells[i], id, st);
    e.addState(B.cells[0], 15, 1, [{ key: 'LEX', value: 5, perStack: false }]);
    B.cardsNow = [new BCard('skb1', 100630, B, B.cells[0]), new BCard('skb2', 100610, B, B.cells[0])];
  }
  return { e, A, B };
}
export function snap(e: Engine, A: BTeam, B: BTeam) {
  const cell = (c: BCell) => `hp${c.hpNow}${e.hpMax(c) !== 200 ? '/' + e.hpMax(c) : ''} en${c.anger} atk${e.atkNow(c)} [${c.states.filter((s) => !n(s.cfg.hide) || [43].includes(s.cfgId) === false && n(s.cfg.hide) === 0).map((s) => `${en(s.cfg.name_language) || '?'}#${s.cfgId}x${s.nowStack}${s.disable ? 'OFF' : ''}${s.seq.filter((q) => ['LE18', 'LEX'].includes(q.key)).map((q) => '=' + q.value).join('')}`).join(' ')}]`;
  const o: Record<string, string> = {};
  for (const c of [...A.cells, ...B.cells]) o[c.cellid] = cell(c);
  o.mana = `${A.manaNow}/${e.manaMax(A)}`;
  o.hand = A.cardsNow.map((c) => `${c.skillId}:${en(c.cfg.name_language)}(${e.cardMp(c)})${c.ownerCell ? '' : '?'}${c.states.filter((s) => [44, 39].includes(s.cfgId)).map((s) => `{${s.cfgId}x${s.nowStack}}`).join('')}`).join(', ');
  o.lib = String(A.cardsLib.length);
  o.foehand = B.cardsNow.length + '';
  return o;
}
export const diff = (a: Record<string, string>, b: Record<string, string>) => Object.keys(b).filter((k) => a[k] !== b[k]).map((k) => `${k}: ${a[k]} -> ${b[k]}`);
let LOG: string[] = [];
const out = (...s: string[]) => LOG.push(s.join(' '));
function run(hero: number, talent: number, skill: number, prep: boolean, side: number) {
  const { e, A, B } = battle(hero, talent, prep);
  const card = new BCard('skillT', skill, A, A.cells[0]);
  const isEx = n(card.cfg.skill_type) === 3;
  const own = [1, 2, 3].flatMap((i) => [new BCard('skillx' + i, n(String(H[hero].skills).split(';')[i + 1] ?? 0) || 100110, A, A.cells[0])]);
  A.cardsNow = [...own, new BCard('skilly', 100110, A, A.cells[1])];
  if (isEx) { A.bigskills = [card]; A.cells[0].anger = 100; } else A.cardsNow.push(card);
  e.takeEvents();
  const s0 = snap(e, A, B);
  const st = n(card.cfg.skillTarget);
  const tgt = side ? A.cells[1] : st === 2 || st === 3 ? A.cells[1] : B.cells[0];
  const r = e.useCard(A, card.uid, tgt.cellid);
  const ch = e.pendingChoice ? A.selectLib1.map((c) => c.skillId).join('/') : '';
  if (e.pendingChoice) e.choose(A, [A.selectLib1[0].uid]);
  const s1 = snap(e, A, B);
  out(`   ${skill} cost ${s0.mana.split('/')[0]}->${s1.mana}${r ? ' REFUSED ' + r : ''}${ch ? ' choice ' + ch : ''}`);
  for (const l of diff(s0, s1)) out('      ', l);
  if (e.over) return out('       OVER');
  e.endTurn(A);
  const s2 = snap(e, A, B);
  if (!e.over) e.endTurn(B);
  const s3 = snap(e, A, B);
  for (const l of diff(s1, s2)) if (!/^(mana|lib|foehand)/.test(l)) out('        end:', l);
  for (const l of diff(s2, s3)) if (!/^(lib|foehand|hand)/.test(l)) out('        next:', l);
}
const only = process.argv.slice(2).map(Number).filter(Boolean);
for (const t of Object.values(T)) {
  const id = n(t.id), hero = n(t.heroId);
  if (only.length && !only.includes(id) && !only.includes(hero)) continue;
  console.log(`\n=== ${id} ${en(H[hero].hero_name_language)} T${t.sort}: ${en(t.desc_language)}  {A=${t.A} B=${t.B}} atk ${lv(hero).attack}`);
  const base = String(H[hero].skills).split(';').map(Number), kit = String(t.skill).split(';').map(Number);
  for (let i = 0; i < kit.length; i++) {
    if (kit[i] === base[i]) continue;
    for (const prep of [false, true]) for (const side of [7, 8].includes(n(S[kit[i]].skillTarget)) ? [0, 1] : [0]) {
      console.log(`  -- ${en(S[kit[i]].name_language)}${prep ? ' (prepared)' : ''}${side ? ' on ally' : ''}: ${prep ? '' : en(S[kit[i]].skillDesc_language)}`);
      const logs = [[0, base[i]], [id, kit[i]]].map(([tal, sk]) => { LOG = []; try { run(hero, tal, sk, prep, side); } catch (err) { out('   ERROR ' + sk + String((err as Error).stack).slice(0, 300)); } return LOG; });
      logs.forEach((l, j) => l.filter((x) => /^   \S/.test(x) || !logs[1 - j].includes(x)).forEach((x) => console.log((j ? ' +' : ' -') + x)));
    }
  }
}
process.exit(0);
