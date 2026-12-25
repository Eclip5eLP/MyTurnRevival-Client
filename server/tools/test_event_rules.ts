// Event opponents (conType 18 challenges): every special rule they get is visible (mark 7, icon under the HP bar), and the shown copy of
// Thunder Fist's Warm-Up (242) changes nothing in the fight. Also the word filter list the client gets.
import { table } from '../src/cfg.ts';
let ok = true;
const check = (w: string, c: unknown) => { console.log(`${c ? 'ok  ' : 'FAIL'} ${w}`); ok &&= !!c; };
const states = table('Cfg_SkillState_Json'), effects = Object.values(table('Cfg_SkillEffect_Json'));
// Hidden on purpose: plain stats (104724 / 104725), Unyielding Will (208: everybody has it), scripts' own helpers, 225 / 229 (shown as 242).
const HIDDEN = new Set([103, 26, 49, 208, 222, 225, 229, 104724, 104725]);
const seen = new Set<number>(), bad = new Set<number>();
for (const t of Object.values(table('Cfg_Task_Json')).filter((r) => Number(r.conType) === 18)) {
  const npc = table('Cfg_ArenaNPC_Json')[String(t.conPara2).split(';')[2]];
  for (const e of effects.filter((r) => npc && Number(npc.triggerevent) && r.effect_id === npc.triggerevent)) {
    for (const [, id] of String(e.para3).matchAll(/addState\(\w+,\s*(\d+)/g)) {
      if (HIDDEN.has(Number(id))) continue;
      seen.add(Number(id));
      const s = states[id];
      if (!s || s.mark !== 7 || s.hide || s.hidestatusbar) bad.add(Number(id));
    }
  }
}
check(`${seen.size} rules of event opponents, all shown (not shown: ${[...bad].join(', ') || 'none'})`, seen.size > 25 && !bad.size);
const w = states[242];
check('Warm-Up copy: same text, no script of its own', w.desc_language === states[225].desc_language && !w.trigger && !w.trig_effect && !w.dur_effect);
check('146 and 147 (Thunder Fist Lv. 8 and 10) show it', [146, 147].every((id) => effects.some((e) => e.effect_id === id && /addState\(c,225,1\);\s*addState\(c,242,1\)/.test(String(e.para3)))));
check('Thunder Fist 2 does not', !effects.some((e) => e.effect_id === 913 && /242/.test(String(e.para3))));
const words = Object.values(table('Cfg_NameFilter_Json')).map((r) => String(r.filter));
check(`${words.length} filter words, lower case, none of the original list`, words.length > 100 && words.length < 1000 && words.every((x) => x === x.toLowerCase()) && !words.includes('youtube') && !words.includes('gm'));
if (!ok) process.exit(1);
console.log('event rules: all checks passed');
process.exit(0);
