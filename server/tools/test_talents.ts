// What the passive and conditional Cosmic Talents do, one scenario each (the card swaps: tools/audit_talents.ts).   npx tsx tools/test_talents.ts
import { table } from '../src/cfg.ts';
import { Engine, BTeam, BCell, BCard } from '../src/battle/engine.ts';
const n = (v: unknown) => Number(v) || 0;
const lv = (h: number) => table('Cfg_HeroLvUp_Json')[h * 100 + 1] ?? {};
const mk = (t: BTeam, pos: number, h: number, hp: number, talent = 0) => new BCell(t, `${t.teamid}_${pos}`, pos, h, 1, hp, hp, n(lv(h).attack), 0, 100, h * 10, `${t.teamid}_${h}`, [], talent);
let bad = 0;
const check = (what: string, got: unknown, want: unknown) => { const good = String(got) === String(want); if (!good) bad++; console.log(good ? 'ok  ' : 'FAIL', what, String(got), good ? '' : `(want ${want})`); };
let seq = 0;
function fight(talent: number, o: { items?: number[]; noTurn?: boolean } = {}) {
  const hero = Math.floor(talent / 1000);
  const A = new BTeam('A', false, 'A'), B = new BTeam('B', true, 'B');
  [hero, 110001, 110002, 110003].map((h, i) => (i && h === hero ? 110011 : h)).forEach((h, i) => A.cells.push(mk(A, i + 1, h, 200, i ? 0 : talent)));
  [110006, 110008, 110014, 110024].map((h) => (h === hero ? 110012 : h)).forEach((h, i) => B.cells.push(mk(B, i + 1, h, 200)));
  if (o.items) B.initItems = o.items;
  const e = new Engine(`t${talent}`, [A, B], { seed: 7 });
  e.start();
  const me = A.cells[0], foe = B.cells;
  const st = (c: { states: { cfgId: number; nowStack: number; seq: { value: number }[] }[] }, id: number) => c.states.find((s) => s.cfgId === id);
  if (!o.noTurn) { e.startTurn(A); A.manaNow = 10; }
  const give = (id: number, owner: BCell | null = me, t = A) => { const c = new BCard('skill_t' + seq++, id, t, owner); t.cardsNow.push(c); return c; };
  const play = (id: number, target: BCell = foe[0], owner: BCell = me) => {
    const t = owner.team, ex = n(table('Cfg_SkillDefine_Json')[id].skill_type) === 3;
    if (t.cardsNow.length > 7) t.cardsNow = t.cardsNow.slice(0, 4);
    const c = ex ? new BCard('skill_t' + seq++, id, t, owner) : give(id, owner, t);
    if (ex) { t.bigskills = [c]; owner.anger = 100; }
    t.manaNow = 10;
    const r = e.useCard(t, c.uid, target.cellid);
    if (r) console.log(`     (card ${id} refused: ${r})`);
    if (e.pendingChoice) e.choose(t, [t.selectLib1[0].uid]);
    return c;
  };
  const full = () => { e.endTurn(A); e.endTurn(B); };
  const has = (id: number) => A.cardsNow.filter((c) => c.skillId === id).length;
  return { e, A, B, me, foe, st, give, play, full, has };
}
const T: Record<string, () => void> = {
  '110001001 Squire Max HP +30'() { const f = fight(110001001); check('max HP', f.e.hpMax(f.me), 230); check('HP', f.me.hpNow, 230); },
  '110002002 Priest Cleansing Touch Pierce'() { const f = fight(110002002); f.e.addState(f.foe[0], 22, 1); f.e.addState(f.foe[1], 22, 1); f.play(100241); check('enemy buffs left', [f.st(f.foe[0], 22), f.st(f.foe[1], 22)].filter(Boolean).length, 0);
    f.e.addState(f.A.cells[1], 12, 1); f.e.addState(f.A.cells[2], 12, 1); f.play(100241, f.A.cells[1]); check('ally debuffs left', [f.st(f.A.cells[1], 12), f.st(f.A.cells[2], 12)].filter(Boolean).length, 0); },
  '110003001 Markswoman Frostfire: 4 + Burn 4 at once'() { const f = fight(110003001); f.play(100331); check('HP lost', 200 - f.foe[0].hpNow, 8); check('Burn left', f.st(f.foe[0], 15)?.seq[0].value, 4); },
  '110004001 Apprentice Blank Scroll'() { const f = fight(110004001); const all = [...f.A.cardsLib, ...f.A.cardsNow]; check('no elemental scrolls', all.filter((c) => [100430, 100440, 100450].includes(c.skillId)).length, 0); check('Blank Scrolls (3 + 1)', all.filter((c) => c.skillId === 100460).length, 4); },
  '110004003 Apprentice Skill -> Shield'() { const f = fight(110004003); f.play(100430); check('front Shield', f.st(f.A.cells[0], 19)?.seq[0].value, 10); },
  '110005001 Forestwarden heal + Shield to heal'() { const f = fight(110005001); f.me.hpNow = 100; f.e.addState(f.me, 19, 1, [{ key: 'LE18', value: 30, perStack: false }]); f.full(); check('HP', f.me.hpNow, 133); check('Shield', f.st(f.me, 19), undefined); },
  '110005002 Forestwarden Wild Vine hold'() { const f = fight(110005002); f.A.cardsNow = []; f.give(100551); f.e.endTurn(f.A); check('vines', f.has(100551), 2); },
  '110006001 Samurai 10 Charge next turn'() { const f = fight(110006001); f.play(100641); f.full(); check('Charge', f.st(f.me, 56)?.nowStack, 10); },
  '110007002 Adventurer Tactical Research at start'() { const f = fight(110007002); check('in hand', f.has(100731) >= 1, true); },
  '110007003 Adventurer super chant'() { const f = fight(110007003); f.A.cardsNow = []; const c = f.give(100751); f.e.endTurn(f.A); check('cost', f.e.cardMp(f.A.cardsNow.find((x) => x === c)!), 0); },
  '110008003 Berserker gear -2'() { const f = fight(110008003); f.A.cardsNow = []; const c = f.give(109901); const c2 = f.give(109901, f.A.cells[1]); check('cost (own / ally gear)', f.e.cardMp(c) + '/' + f.e.cardMp(c2), `${Math.max(0, n(c.cfg.mp) - 2)}/${n(c.cfg.mp)}`); },
  '110009003 Winter Guard hammer upgrade'() { const f = fight(110009003); f.A.cardsNow = []; f.give(100959); f.e.endTurn(f.A); check('Glacial', f.has(100960), 1); f.e.endTurn(f.B); f.e.endTurn(f.A); check('Wrath', f.has(100970), 1); },
  '110010001 Druid second heal'() { const f = fight(110010001); for (const c of f.A.cells) c.hpNow = 100; f.play(101051); f.full(); const a = f.me.hpNow; f.full(); const b = f.me.hpNow; f.full(); check('HP turn by turn', [a, b, f.me.hpNow], '112,124,124'); },
  '110010002 Druid fruit triggers delayed heals'() { const f = fight(110010002); for (const c of f.A.cells) c.hpNow = 100; f.play(101050); f.play(101041); check('HP', f.A.cells.map((c) => c.hpNow), '118,118,118,118'); },
  '110011001 Craftswoman vulnerable first'() { const f = fight(110011001); f.play(101131); check('HP lost', 200 - f.foe[0].hpNow, 15); },
  '110011003 Craftswoman hold'() { const f = fight(110011003); f.A.cardsNow = []; f.give(101151); const k = f.A.cardsLib.length; f.e.endTurn(f.A); check('library +', f.A.cardsLib.length - k, 1); },
  '110012001 Shaman overflow'() { const f = fight(110012001); f.foe[0].hpNow = 20; f.play(101221); check('HP', [f.foe[0].hpNow, f.foe[1].hpNow, f.foe[2].hpNow], '0,170,200'); },
  '110013002 Guardian use back'() { const f = fight(110013002); f.A.cardsNow = []; f.play(101341, f.A.cells[1]); const c = f.A.cardsNow.find((x) => x.skillId === 101341)!; const used = (x: BCard) => f.st(x, 44)?.nowStack ?? 0; const a = used(c); f.e.endTurn(f.A); const c2 = f.A.cardsNow.find((x) => x.skillId === 101341)!; check('used before/after hold', a + '/' + used(c2), '1/0');
    f.e.endTurn(f.B); let uses = 0; for (let i = 0; i < 9; i++) { const x = f.A.cardsNow.find((y) => y.skillId === 101341 && y.ownerCell === f.me && (y === c2 || used(y) > 0)); if (!x) break; f.A.manaNow = 10; if (f.e.useCard(f.A, x.uid, f.A.cells[1].cellid)) break; uses++; } check('uses after', uses, n(c.cfg.B)); },
  '110015003 Gunner mark'() { const f = fight(110015003); f.play(101552, f.foe[2]); const h = f.foe.map((c) => c.hpNow); f.play(101530); f.play(101540); check('only the marked one hit', f.foe.map((c, i) => (c.hpNow < h[i] ? 1 : 0)), '0,0,1,0'); },
  '110017003 Firemage burn counter'() { const f = fight(110017003); f.e.endTurn(f.A); check('Burn counter', f.st(f.me, 59)?.seq[0].value, 2); f.play(100610, f.me, f.foe[0]); check('attacker Burn', !!f.st(f.foe[0], 15), true); },
  '110018001 Magic Breaker skills -1, burn 2'() { const f = fight(110018001); f.A.cardsNow = []; const c = f.give(101840); check('cost', f.e.cardMp(c), n(c.cfg.mp) - 1); check('HP after turn start', f.me.hpNow, 198); check('Burn', f.st(f.me, 15)?.seq[0].value, 2); },
  '110018003 Magic Breaker -30 HP, +50% attack'() { const f = fight(110018003); check('max', f.e.hpMax(f.me), 170); check('HP', f.me.hpNow, 170); f.play(101810); check('attack', 200 - f.foe[0].hpNow, 15); },
  '110019001 Thunder Fist -30'() { const f = fight(110019001); check('max', f.e.hpMax(f.me), 170); },
  '110019002 Thunder Fist charge from attacks'() { const f = fight(110019002); f.play(101910); const a = 200 - f.foe[0].hpNow; f.play(101910); const b = 200 - f.foe[0].hpNow - a; check('damage', [a, b], '10,10'); check('Charge', f.st(f.me, 56)?.nowStack, 2); },
  '110019002 Thunder Fist charge from an ally'() { const f = fight(110019002); f.e.addState(f.me, 56, 2); f.play(101910); check('damage', 200 - f.foe[0].hpNow, 10); check('Charge', f.st(f.me, 56)?.nowStack, 3); },
  '110019003 Thunder Fist shield'() { const f = fight(110019003); f.e.addState(f.me, 56, 2); f.e.endTurn(f.A); check('Shield 4 + 2x4', f.st(f.me, 19)?.seq[0].value, 12); },
  '110020001 Stormbringer resolves lightning'() { const f = fight(110020001); f.play(102050); const d = f.foe[0].states.map((s) => s.cfgId).join(); const v = f.foe[0].states.find((s) => s.seq.some((q) => q.key === 'LEX'))?.seq[0].value ?? 0; const h = f.foe[0].hpNow; f.play(102011); check(`states ${d}: attack + lightning ${v}`, h - f.foe[0].hpNow, 10 + v); },
  '110020001 Stormbringer resolves EX lightning'() { const f = fight(110020001); f.play(102020); const v = f.foe[0].states.map((s) => s.cfgId + '=' + s.seq[0]?.value).join(); const h = f.foe[0].hpNow; f.play(102011); console.log('     states', v, 'hit', h - f.foe[0].hpNow); f.play(102040); console.log('     Lightning Storm states', f.foe[0].states.map((s) => s.cfgId + '=' + s.seq[0]?.value).join()); },
  '110020003 Stormbringer 0-cost Overload'() { const f = fight(110020003); f.A.cardsNow = []; f.play(102031); const st = f.give(102040); const c0 = f.e.cardMp(st); f.full(); const x = f.A.cardsNow.find((c) => c.skillId === 102061)!; const h = f.foe.reduce((s, c) => s + c.hpNow, 0); f.A.manaNow = 10; f.e.useCard(f.A, x.uid, ''); check('damage 3 x 8', h - f.foe.reduce((s, c) => s + c.hpNow, 0), 24); check('Storm cost', c0 - f.e.cardMp(st), 1); },
  '110021002 Chef hand limit, uses'() { const f = fight(110021002); check('limit', f.e.handLimit(f.A), 11); f.A.cardsNow = []; f.play(102150, f.A.cells[1]); f.play(102141); const c = f.A.cardsNow.find((x) => x.skillId === 102150)!; check('used', f.st(c, 44)?.nowStack ?? 0, 0); },
  '110022003 Gladiator max HP'() { const f = fight(110022003); f.play(102210); check('attack', f.e.hpMax(f.me), 210); f.play(102250); check('Chain Dance counts', f.e.hpMax(f.me), 220); },
  '110023003 Detective EX swap'() { const f = fight(110023003); f.A.bigskills = [new BCard('skill_ex', 102320, f.A, f.me)]; f.play(102331); check('EX', f.A.bigskills.map((c) => c.skillId).join() !== '102320', true); },
  '110024001 Nurse revive cards'() { const f = fight(110024001); f.A.cells[2].hpNow = 0; f.A.cells[3].hpNow = 0; f.A.cardsNow = []; f.play(102421); check('cards', f.A.cardsNow.length, 2); check('owners', f.A.cardsNow.map((c) => c.ownerCell?.cellid).sort(), 'A_3,A_4'); },
  '110025001 Blackmage fatigue counter'() { const f = fight(110025001); f.play(102541, f.A.cells[1]); f.e.endTurn(f.A); f.e.addState(f.A.cells[1], 2, 1); f.play(100610, f.A.cells[1], f.foe[0]); check('attacker Fatigue', (f.st(f.foe[0], 28)?.nowStack ?? 0) >= 1, true); },
  '110026001 Sword Dancer blocks'() { const f = fight(110026001); check('start', f.st(f.me, 8)?.nowStack, 1); f.e.endTurn(f.A); f.me.hpNow = 200; for (let i = 0; i < 5; i++) f.play(100610, f.me, f.foe[0]); check('after 5 hits', f.st(f.me, 8)?.nowStack, 1); },
  '110027002 Arcane Source Shield per Mana'() { const f = fight(110027002); f.play(102721); check('10 mana', f.st(f.me, 19)?.seq[0].value, 10 * n(lv(110027).attack)); },
  '110040001 Rune Whisper next rune only'() { const f = fight(110040001); f.A.cardsNow = []; const a = f.give(104030), b = f.give(104040); f.play(104021); check('cost', [a, b].map((c) => f.e.cardMp(c)), '0,0'); f.A.manaNow = 10; f.e.useCard(f.A, a.uid, f.foe[0].cellid); check('the other', f.e.cardMp(b), n(b.cfg.mp)); },
  '110028001 Alchemist'() { const f = fight(110028001); check('Fatigue', f.st(f.me, 28)?.nowStack, 3); check('Extraction', f.has(102830) >= 1, true); },
  '110030002 Executioner rush'() { const f = fight(110030002); f.A.cardsNow = f.A.cardsNow.filter((c) => c.ownerCell !== f.me); f.A.cardsLib.unshift(new BCard('skill_r1', 103011, f.A, f.me), new BCard('skill_r2', 103011, f.A, f.me)); f.full(); const cs = f.A.cardsNow.filter((c) => c.skillId === 103011); const hit = (c: BCard) => { const h = f.foe[0].hpNow; f.A.manaNow = 10; f.e.useCard(f.A, c.uid, f.foe[0].cellid); return h - f.foe[0].hpNow; }; check('first, second', [hit(cs[0]), hit(cs[1])], '24,12'); },
  '110031002 Pirate items'() { const f = fight(110031002, { items: [109957, 109944] }); const k = f.A.cardsLib.length; f.play(103131); check('library +', f.A.cardsLib.length - k, 2); check('them', f.A.cardsLib.filter((c) => [109957, 109944].includes(c.skillId)).length, 2); },
  '110032001 Sniper lockdown hurts'() { const f = fight(110032001); f.play(103241); f.e.endTurn(f.A); const h = f.foe[0].hpNow; f.play(100610, f.me, f.foe[0]); check('damage per card', h - f.foe[0].hpNow, 9); },
  '110032002 Sniper tracking bonus on EX'() { const f = fight(110032002); f.play(103231); f.play(103231); const h = f.foe.reduce((s, c) => s + c.hpNow, 0); f.play(103220); check('EX 36 + 2x4', h - f.foe.reduce((s, c) => s + c.hpNow, 0), 44); },
  '110033002 Iron Lion 100 energy'() { const f = fight(110033002); f.me.anger = 100; f.e.addState(f.foe[0], 13, 1); f.play(103341); check('60 after dispel', 200 - f.foe[0].hpNow, 60); },
  '110033003 Iron Lion hold'() { const f = fight(110033003); f.A.cardsNow = []; f.give(103331); for (const c of f.A.cells) c.anger = 0; f.e.endTurn(f.A); check('energy (10 + max mana for the others)', f.A.cells.map((c) => c.anger), '10,13,13,13'); },
  '110034003 Navigator'() { const f = fight(110034003); f.e.endTurn(f.A); check('atk', f.e.atkNow(f.me), n(lv(110034).attack) + 2); f.e.endTurn(f.B); f.e.endTurn(f.A); check('atk', f.e.atkNow(f.me), n(lv(110034).attack) + 4); f.play(100610, f.me, f.foe[0]); check('after a hit', f.e.atkNow(f.me), n(lv(110034).attack) + 2); },
  '110035001 Tavern Keeper draw 3'() { const f = fight(110035001); f.play(103521); f.A.cardsNow = []; f.full(); check('cards', f.A.cardsNow.length, 8); },
  '110035003 Tavern Keeper pierce at 100'() { const f = fight(110035003); f.me.anger = 100; f.play(103531); check('HP', f.foe.map((c) => c.hpNow), '180,180,200,200'); },
  '110037001 Whitemage at 0'() { const f = fight(110037001); f.A.cardsNow = []; const c = f.give(103751); f.e.addState(c, 23, 2); f.A.manaNow = 10; f.e.useCard(f.A, c.uid, ''); check('ally atk +', f.A.cells.map((x) => f.e.atkNow(x) - n(lv(x.heroId).attack)), '0,1,1,1'); },
  '110038002 Warlord own Taunt enemy dies'() { const f = fight(110038002); f.e.withCtx({ atkTeam: f.B, atkCell: f.foe[0] } as never, () => f.e.addState(f.foe[0], 2, 1)); f.foe[0].hpNow = 5; f.A.cardsNow = []; f.play(103810); check('Pinpoint', f.has(103841), 1); },
  '110038002 Warlord pinpointed enemy dies'() { const f = fight(110038002); f.A.cardsNow = []; f.play(103841); console.log('     states', f.foe[0].states.map((s) => s.cfgId).join()); f.foe[0].hpNow = 5; f.play(103810); check('Pinpoint', f.has(103841), 1); },
  '110039001 Astral EX detonates meteor'() { const f = fight(110039001); f.play(103941); const v = f.foe[0].states.find((s) => s.cfgId === 103941)?.seq[0].value; f.play(103921); check(`meteor ${v} gone`, f.st(f.foe[0], 103941), undefined); console.log('     HP', f.foe.map((c) => c.hpNow).join()); },
  '110039002 Astral block'() { const f = fight(110039002); f.A.manaNow = 1; f.e.endTurn(f.A); check('Block', f.st(f.me, 8)?.nowStack, 1); f.e.endTurn(f.B); f.A.manaNow = 0; f.e.endTurn(f.A); check('Block (no mana)', f.st(f.me, 8)?.nowStack, 1); },
  '110039003 Astral radiation'() { const f = fight(110039003); f.A.cardsNow = []; const c = f.give(103931); f.full(); f.full(); const x = f.A.cardsNow.find((y) => y === c)!; f.A.manaNow = 5; const cost = f.e.cardMp(x); f.e.useCard(f.A, x.uid, f.foe[0].cellid); check('mana', f.A.manaNow, 5 - cost + 2); },
  '110040002 Rune'() { const f = fight(110040002); const a = n(lv(110040).attack); f.play(104040); check('atk', f.e.atkNow(f.me), a + 3); f.e.endTurn(f.A); check('later', f.e.atkNow(f.me), a + 1); },
  '110041001 Soul Reaper spreads'() { const f = fight(110041001); f.play(104151, f.foe[0]); f.foe[2].hpNow = 250; f.full(); check('damage', 200 - f.foe[0].hpNow, 20); check('on whom', [...f.A.cells, ...f.B.cells].filter((c) => f.st(c, 104152)).map((c) => c.cellid), 'B_3'); },
  '110041001 Soul Reaper spreads on death'() { const f = fight(110041001); f.play(104151, f.foe[0]); f.foe[0].hpNow = 3; f.foe[2].hpNow = 250; f.play(104110); check('on whom', [...f.A.cells, ...f.B.cells].filter((c) => f.st(c, 104152)).map((c) => c.cellid), 'B_3'); },
  '110041003 Soul Reaper card of the dead'() { const f = fight(110041003); for (const c of f.foe) c.hpNow = 30; f.A.cardsNow = []; f.play(104121); check('card', f.A.cardsNow.length, 1); },
  '110042001 Dawnsaber keeps half'() { const f = fight(110042001); f.e.addState(f.me, 19, 1, [{ key: 'LE18', value: 30, perStack: false }]); f.full(); check('Shield', f.st(f.me, 19)?.seq[0].value, 15); f.full(); check('Shield', f.st(f.me, 19)?.seq[0].value, 8); },
  '110043002 Illusionist attack cards'() { const f = fight(110043002); f.play(104331, f.A.cells[1]); f.A.cardsNow = []; f.full(); check('Squire attacks', f.has(100110) >= 3, true); },
  '110043003 Illusionist seal'() { const f = fight(110043003); f.play(104341); f.e.endTurn(f.A); f.play(100620, f.foe[0], f.foe[0]); check('HP lost', 200 - f.foe[0].hpNow, Math.ceil(4.5 * n(lv(110043).attack))); },
  '110044001 Archbishop permanent'() { const f = fight(110044001); f.A.cells[1].hpNow = 100; f.play(104431); f.full(); f.full(); check('there', f.st(f.foe[0], 104431) ? 1 : f.foe[0].states.some((s) => s.seq.some((q) => q.value === 4)) ? 1 : 0, 1); f.play(104410); check('heal 4', f.A.cells[1].hpNow, 104); },
  '110045001 Blood Witch permanent curse'() { const f = fight(110045001); f.play(104531); f.full(); f.full(); f.full(); check('Curse', !!f.st(f.foe[0], 104651), true); },
  '110046001 Revenger counter 33%'() { const f = fight(110046001); f.e.addState(f.me, 52, 1, [{ key: 'LEX', value: 30, perStack: false }]); f.full(); check('Counter', f.st(f.me, 52)?.seq[0].value, 10); },
  '110047002 Succubus steals 3'() { const f = fight(110047002); f.e.endTurn(f.A); f.me.anger = 0; f.foe[0].anger = 50; f.play(100630, f.me, f.foe[0]); check('foe energy', f.foe[0].anger, 47); },
  '110048002 Fallen Wings Tyrfing reset'() { const f = fight(110048002); f.A.cardsNow = []; f.play(104840); const c = f.A.cardsNow.find((x) => x.skillId === 104840)!; const a = f.st(c, 44)?.nowStack; f.play(104811); check('used', a + '/' + (f.st(c, 44)?.nowStack ?? 0), '1/0'); let uses = 0; for (let i = 0; i < 9; i++) { const x = f.A.cardsNow.find((y) => y.skillId === 104840); if (!x) break; f.A.manaNow = 10; if (f.e.useCard(f.A, x.uid, f.foe[0].cellid)) break; uses++; } check('uses', uses, 3); },
  '110048003 Fallen Wings harvest'() { const f = fight(110048003); f.me.hpNow = 50; f.play(104840); f.play(104840); console.log('     marks', f.foe.map((c) => c.states.map((s) => s.cfgId + '=' + s.nowStack + '/' + s.seq[0]?.value).join()).join(' | ')); const h = f.foe.map((c) => c.hpNow); const m = f.me.hpNow; f.play(104831); console.log('     dmg', f.foe.map((c, i) => h[i] - c.hpNow).join(), 'heal', f.me.hpNow - m); },
  '110049001 Dark Moon 3 Charge'() { const f = fight(110049001); f.play(104941); check('Charge', f.st(f.me, 56)?.nowStack, 3); },
  '110049002 Dark Moon reflection -2'() { const f = fight(110049002); f.A.cardsNow = []; f.give(104951); f.e.endTurn(f.A); f.B.cardsNow = []; f.play(100640, f.foe[0], f.foe[0]); check('100640 cost', f.A.cardsNow.map((c) => c.skillId + ':' + f.e.cardMp(c)), '100640:2'); f.play(100650, f.foe[0], f.foe[0]); f.play(100640, f.foe[0], f.foe[0]); check('again', f.A.cardsNow.map((c) => c.skillId + ':' + f.e.cardMp(c)), '100640:2'); },
  '110049003 Dark Moon charge = attack'() { const f = fight(110049003); const a = n(lv(110049).attack); f.play(104940); check('atk', f.e.atkNow(f.me), a + 3); },
};
for (const [k, fn] of Object.entries(T)) { if (process.argv[2] && !k.includes(process.argv[2])) continue; console.log(k); try { fn(); } catch (err) { bad++; console.log('ERROR', String((err as Error).stack).slice(0, 400)); } }
console.log(bad ? `FAIL (${bad})` : 'OK');
process.exit(bad ? 1 : 0);
