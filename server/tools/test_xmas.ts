// Christmas: the summon "Winter Carol" (src/shop.ts FESTIVE_POOLS) is one more banner in its season, gives the cards of its rate text and mails three
// skins; the event "Dread Evergreen" (schedule.ts FESTIVE, events.ts) counts the damage of the best boss fight and leaves the weekly boss alone.
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
process.env.MT_DATA_DIR = fs.mkdtempSync(path.join(os.tmpdir(), 'mt-xmas-'));
const { activePools, draw, FESTIVE_POOLS } = await import('../src/shop.ts');
const { table } = await import('../src/cfg.ts');
const { isReleased } = await import('../src/awards.ts');
const { portraitOf } = await import('../src/portraits.ts');
const { schedule, seasonMap } = await import('../src/schedule.ts');
const { bossOfWeek } = await import('../src/bossmode.ts');
const { startBattle, battleEndHooks } = await import('../src/battle.ts');
const { registerEvents, claimEventTask, openEvents } = await import('../src/events.ts');
const { handlerForTest, sessions } = await import('../src/game.ts');
const { getOrCreatePlayer, loadPlayer } = await import('../src/players.ts');
let ok = true;
const check = (what: string, got: unknown, want: unknown = true) => { const g = JSON.stringify(got), w = JSON.stringify(want); if (g !== w) ok = false; console.log(g === w ? 'ok  ' : 'FAIL', what, g, g === w ? '' : `(want ${w})`); };
const real = Date.now;
const at = (iso: string) => { const t = Date.parse(iso); Date.now = () => t; };
const pools = () => activePools().map((x) => Number(x.row.id));
const F = FESTIVE_POOLS[0], n = (v: unknown) => Number(v) || 0;

check('offered', ['2026-12-14T23:59:59Z', '2026-12-15T00:00:00Z', '2027-01-05T23:59:59Z', '2027-01-06T00:00:00Z', '2027-07-01T00:00:00Z', '2027-12-24T00:00:00Z']
  .map((d) => { at(d); return pools().includes(F.shopId); }), [false, true, true, false, false, true]);
const without = (d: string) => { at(d); return pools().filter((x) => x !== F.shopId); };
check('the weekly banner stays beside it', activePools().filter((x) => n(x.row.cardPoolType) === 4).length, 2);
check('the same other banners a day before the season as on its first day of that week', without('2026-12-14T12:00:00Z').length === without('2026-12-15T12:00:00Z').length);

at('2026-12-27T12:00:00Z');
const player = () => ({ userId: 1, nickname: 'x', items: [{ itemid: 120608, itemnum: 1e7 }], roles: [], equips: [], lineups: [] }) as any;
const p = player();
const mails = () => (p.mails ?? []).filter((m: any) => m.title.startsWith(F.name)).map((m: any) => m.attachment[0].itemId).reverse();
const steps: number[] = [];
for (let i = 0; i < 12; i++) { const r = draw(p, F.shopId, 2); if (r.err) throw new Error(`draw: ${r.err}`); steps.push(mails().length); }
check('gifts after each ten summons', steps, [0, 0, 1, 1, 1, 2, 2, 2, 3, 3, 3, 3]);
check('the three skins', mails(), F.gifts.map((g) => g.itemId));
for (const id of [125198, 125199, 125200, 125201, 125202, 125203]) {
  const skin = n(table('Cfg_Item_Json')[id]?.para1);
  check(`skin item ${id}: released, its own skin, a portrait of its own`, [isReleased(id), n(table('Cfg_HeroSkin_Json')[skin]?.itemId) === id, isReleased(portraitOf(skin)),
    table('Cfg_Item_Json')[portraitOf(skin)]?.icon === table('Cfg_Item_Json')[id]?.icon], [true, true, true, true]);
}
at('2027-12-20T00:00:00Z');
p.mails = [];
for (let i = 0; i < 3; i++) draw(p, F.shopId, 2);
check('counted anew next year', mails(), [F.gifts[0].itemId]);
at('2026-12-27T12:00:00Z');
const text = String(table('Cfg_Language_Json').cardPoolProDesc_XMAS.en);
const told = new Map([...text.matchAll(/^ ·(.+?) \((?:Gold|Silver|Bronze)\): ([\d.]+)%/gm)].map((m) => [m[1], Number(m[2])]));
const N = 1500, got = new Map<string, number>();
let q = player();
for (let i = 0; i < N; i++) {
  for (const a of (draw(q, F.shopId, 2) as any).awards) {
    const it = table('Cfg_Item_Json')[n(a.award.originAward?.bagitem?.itemid)];
    const lang = JSON.parse(fs.readFileSync('../content/lang/en.json', 'utf8'))[String(it?.itemName_language)] ?? table('Cfg_Language_Json')[String(it?.itemName_language)]?.en;
    got.set(String(lang), (got.get(String(lang)) ?? 0) + 100 / (N * 10));
  }
  if (i % 50 === 0) { const pity = q.shop.pity; q = player(); q.shop = { general: {}, poolDraws: {}, pity, records: [] }; }
}
check('cards the text does not name', [...got.keys()].filter((k) => !told.has(k)), []);
console.log('     told / drawn %', [...told].slice(0, 8).map(([k, v]) => `${k} ${v}/${(got.get(k) ?? 0).toFixed(2)}`).join(', '), 'sum', [...got.values()].reduce((a, b) => a + b, 0).toFixed(1));
// real rates of every featured banner (also pool 60): gold heroes 3.2% (told 2.5%), silver ones 11% (told 14%): the same here
check('featured cards as often as on the weekly banners', [['Dawnsaber', 2, 3.2], ['Chilling Claw', 0.8, 1.7], ['Frostmage', 2.1, 3.6], ['Winter Guard', 2.1, 3.6]]
  .filter(([k, lo, hi]) => !((got.get(String(k)) ?? 0) > Number(lo) && (got.get(String(k)) ?? 0) < Number(hi))), []);

// ---- the event
check('the season has the Christmas map', seasonMap(Date.now() / 1000), 128002);
const row = schedule(Date.now() / 1000).events[23] as any;
check('event window', [row.startDate, row.endDate], [Date.UTC(2026, 11, 15) / 1000, Date.UTC(2027, 0, 6) / 1000]);
check('the game data has the event (else run tools/schedule_write.ts: the client only gets dates from the server)',
  JSON.stringify(JSON.parse(fs.readFileSync('../content/cfg_patches/Cfg_EventConfig_Json.json', 'utf8'))[23]?.taskID), JSON.stringify(row.taskID));
table('Cfg_EventConfig_Json')[23] = row;
check('it is open', openEvents().some((e) => n(e.eventId) === 23));
check('the weekly boss is never the Evergreen', Array.from({ length: 60 }, (_, i) => bossOfWeek(i)).includes('evergreen'), false);
registerEvents();
const u = 990001, sent: { id: number; body: any }[] = [];
getOrCreatePlayer(u, { uuid: 't', deviceUuid: 't', nickname: 'x' });
const s = { userId: u, ip: '', send: (id: number, body: unknown) => sent.push({ id, body }), socket: {} } as any;
sessions.add(s);
handlerForTest(2509)(s, { activityId: 23, taskId: 83000001 }, { cmdid: 2509, uid: 0, errcode: 0 } as any);
const { listBattles } = await import('../src/battle.ts');
check('the task starts a battle', listBattles().length, 1);
const start = sent.find((x) => x.id === 1111)?.body;
check('on the Christmas (2026) map against the Evergreen', JSON.stringify(start ?? {}).includes('128004') && JSON.stringify(start ?? {}).includes('1100053'));
const end = (taken: number) => { for (const h of battleEndHooks) h({ battleId: 'x', battleType: 15, ranked: false, winnerId: 0, winnerTeam: '990005',
  teams: [{ userId: u, team: { cells: [] } }, { userId: 0, team: { teamid: '990005', isNPC: true, cells: [{ taken }] } }] } as any); };
const state = () => [83000001, 83000002, 83000003].map((t) => (loadPlayer(u) as any).events[23].tasks[t].finishNum);
sent.length = 0;
end(620);
check('620 damage counts for all three', state(), [200, 500, 620]);
check('the result screen gets the damage, no weekly rank', sent.filter((x) => x.id === 9142).map((x) => [x.body.score, x.body.best, x.body.rank]), [[620, 620, 0]]);
end(700);
check('a result without a started fight counts for nothing', state(), [200, 500, 620]);
const me = loadPlayer(u)!;
check('claims: 200 yes, 1,000 no', [!!claimEventTask(me, 23, 83000001)?.length, claimEventTask(me, 23, 83000003)], [true, null]);
Date.now = real;
fs.rmSync(process.env.MT_DATA_DIR!, { recursive: true, force: true });
console.log(ok ? 'OK' : 'FAIL');
process.exit(ok ? 0 : 1);
