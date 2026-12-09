// Tracking Shot (103230): "All Tracking Shots deal +X damage" counts every Tracking Shot the team played, so a copy the
// Detective plays (EX: recall the last Skill cards) gets the Sniper's bonus too (player report 2026-12-09).
// Usage: npx tsx tools/test_tracking_shot.ts
import { table } from '../src/cfg.ts';
import { Engine, BTeam, BCell, BCard } from '../src/battle/engine.ts';
const lv = (h: number) => table('Cfg_HeroLvUp_Json')[h * 100 + 1] ?? {};
const mk = (t: BTeam, pos: number, h: number, hp = 0) => new BCell(t, `${t.teamid}_${pos}`, pos, h, 1, hp || Number(lv(h).hpMax), hp || Number(lv(h).hpMax), 10, 0, 100, h * 10, `${t.teamid}_${h}`, [], 0);
const a = new BTeam('A', false, 'A'), b = new BTeam('B', true, 'B');
const sniper = mk(a, 1, 110032), detective = mk(a, 2, 110023);
a.cells.push(sniper, detective);
const foe = mk(b, 1, 110001, 5000);
b.cells.push(foe);
const e = new Engine('ts', [a, b], { seed: 1 });
e.start();
const shot = (by: BCell) => {
  const before = foe.hpNow;
  const card = new BCard('t' + Math.random(), 103230, a, by);
  e.withCtx({ atkTeam: a, atkCell: by, nowSkill: card, skillTarget: foe, nowState: null, effRow: 0 }, () => e.runEffect(103230, {}, { target: foe }));
  return before - foe.hpNow;
};
const s1 = shot(sniper), s2 = shot(sniper), d1 = shot(detective), s3 = shot(sniper);
// attack 10: base 12, +3 per earlier Tracking Shot of the team
console.log(`Sniper ${s1}, Sniper ${s2}, Detective's copy ${d1}, Sniper ${s3}`);
const ok = s1 === 12 && s2 === 15 && d1 === 18 && s3 === 21;
console.log(ok ? 'OK' : 'FAIL');
process.exit(ok ? 0 : 1);
