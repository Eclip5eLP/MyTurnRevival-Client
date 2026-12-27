// Christmas: the summon "Winter Carol" (src/shop.ts FESTIVE_POOLS) is one more banner in its season, gives the cards of its rate text and mails three
// skins; the event "Dread Evergreen" (schedule.ts FESTIVE, bossmode.ts) has a ranking, tries and rewards of its own and leaves the weekly boss alone.
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
process.env.MT_DATA_DIR = fs.mkdtempSync(path.join(os.tmpdir(), 'mt-xmas-'));
const { activePools, draw, FESTIVE_POOLS } = await import('../src/shop.ts');
const { table } = await import('../src/cfg.ts');
const { isReleased } = await import('../src/awards.ts');
const { portraitOf } = await import('../src/portraits.ts');
const { schedule, seasonMap } = await import('../src/schedule.ts');
const { bossOfWeek, ranking, runOf, settle } = await import('../src/bossmode.ts');
const { startBattle, battleEndHooks } = await import('../src/battle.ts');
const { openEvents } = await import('../src/events.ts');
const { handlerForTest, sessions } = await import('../src/game.ts');
const { getOrCreatePlayer, loadPlayer } = await import('../src/players.ts');
let ok = true;
const check = (what: string, got: unknown, want: unknown = true) => { const g = JSON.stringify(got), w = JSON.stringify(want); if (g !== w) ok = false; console.log(g === w ? 'ok  ' : 'FAIL', what, g, g === w ? '' : `(want ${w})`); };
const real = Date.now;
const at = (iso: string) => { const t = Date.parse(iso); Date.now = () => t; };
const pools = () => activePools().map((x) => Number(x.row.id));
const F = FESTIVE_POOLS[0], n = (v: unknown) => Number(v) || 0;

check('offered', ['2026-12-14T23:59:59Z', '2026-12-15T00:00:00Z', '2027-01-07T23:59:59Z', '2027-01-08T00:00:00Z', '2027-07-01T00:00:00Z', '2027-12-24T00:00:00Z']
  .map((d) => { at(d); return pools().includes(F.shopId); }), [false, true, true, false, false, true]);
const without = (d: string) => { at(d); return pools().filter((x) => x !== F.shopId); };
check('the weekly banner stays beside it', activePools().filter((x) => n(x.row.cardPoolType) === 4).length, 2);
check('the same other banners a day before the season as on its first day of that week', without('2026-12-14T12:00:00Z').length === without('2026-12-15T12:00:00Z').length);

at('2026-12-27T12:00:00Z');
const player = () => ({ userId: 1, nickname: 'x', items: [{ itemid: 120608, itemnum: 1e7 }], roles: [], equips: [], lineups: [] }) as any;
const p = player();
const mails = () => (p.mails ?? []).filter((m: any) => m.title === 'Christmas Summon Skin').map((m: any) => m.attachment[0].itemId).reverse();
const steps: number[] = [];
for (let i = 0; i < 12; i++) { const r = draw(p, F.shopId, 2); if (r.err) throw new Error(`draw: ${r.err}`); steps.push(mails().length); }
check('gifts after each ten summons', steps, [0, 0, 1, 1, 1, 2, 2, 2, 3, 3, 3, 3]);
check('the three skins', mails(), F.gifts.map((g) => g.itemId));
for (const id of [125198, 125199, 125200, 125201, 125202, 125203]) {
  const skin = n(table('Cfg_Item_Json')[id]?.para1);
  check(`skin item ${id}: released, its own skin, a portrait of its own`, [isReleased(id), n(table('Cfg_HeroSkin_Json')[skin]?.itemId) === id, isReleased(portraitOf(skin)),
    table('Cfg_Item_Json')[portraitOf(skin)]?.icon === table('Cfg_Item_Json')[id]?.icon], [true, true, true, true]);
}
check('the mail', p.mails[0].content ?? p.mails[0].text ?? p.mails[0].body, 'Merry Christmas! Please take the Dread Evergreen skin for free.');
at('2027-12-20T00:00:00Z');
p.mails = [];
for (let i = 0; i < 3; i++) draw(p, F.shopId, 2);
check('counted anew next year', mails(), [F.gifts[0].itemId]);
at('2026-12-27T12:00:00Z');
const text = String(table('Cfg_Language_Json').cardPoolProDesc_XMAS.en);
const told = new Map([...text.matchAll(/^ ·(.+?) \((?:Gold|Silver|Bronze)\): ([\d.]+)%/gm)].map((m) => [m[1], Number(m[2])]));
const english = JSON.parse(fs.readFileSync('../content/lang/en.json', 'utf8'));
const N = 1500, got = new Map<string, number>();
let q = player();
for (let i = 0; i < N; i++) {
  for (const a of (draw(q, F.shopId, 2) as any).awards) {
    const it = table('Cfg_Item_Json')[n(a.award.originAward?.bagitem?.itemid)];
    const lang = english[String(it?.itemName_language)] ?? table('Cfg_Language_Json')[String(it?.itemName_language)]?.en;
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
check('event window', [row.startDate, row.endDate], [Date.UTC(2026, 11, 15) / 1000, Date.UTC(2027, 0, 8) / 1000]);
check('the game data has the event (else run tools/schedule_write.ts: the client only gets dates from the server)',
  JSON.stringify(JSON.parse(fs.readFileSync('../content/cfg_patches/Cfg_EventConfig_Json.json', 'utf8'))[23]?.taskID), JSON.stringify(row.taskID));
table('Cfg_EventConfig_Json')[23] = row;
check('it is open', openEvents().some((e) => n(e.eventId) === 23));
check('the weekly boss is never the Evergreen', Array.from({ length: 60 }, (_, i) => bossOfWeek(i)).includes('evergreen'), false);
const B = await import('../src/bossmode.ts');
B.registerBossMode();
const { listBattles, abandonBattle } = await import('../src/battle.ts');
const users = [990001, 990002], sent: { id: number; body: any }[] = [];
for (const u of users) getOrCreatePlayer(u, { uuid: `t${u}`, deviceUuid: `t${u}`, nickname: `x${u}` });
const sess = (u: number) => ({ userId: u, ip: '', send: (id: number, body: unknown, h: any) => sent.push({ id, body: { ...(body as object), errcode: h?.errcode ?? 0 } }), socket: {} }) as any;
const s = sess(users[0]);
sessions.add(s);
const call = (id: number, event: number) => { sent.length = 0; handlerForTest(id)!(s, { event }, { cmdid: id, uid: 0, errcode: 0 } as any); return sent.find((x) => x.id === id)?.body; };
const weekly = () => { const w = call(9140, 0); return [w.boss === bossOfWeek(B.weekOf()), w.tries, w.players, w.event]; };
check('the event window', ((w) => [w.boss, w.tries, w.players, w.event, w.endTime, w.rewards.length])(call(9140, 23)), ['evergreen', 3, 0, 23, Date.UTC(2027, 0, 8) / 1000, 4]);
check('the weekly window', weekly(), [true, 3, 0, 0]);
check('no such event', call(9140, 99).errcode, 1);
check('the fight starts', call(9141, 23).err, '');
check('one battle', listBattles().length, 1);
const start = sent.find((x) => x.id === 1111)?.body;
check('on the Christmas (2026) map against the Evergreen', JSON.stringify(start ?? {}).includes('128004') && JSON.stringify(start ?? {}).includes('1100053'));
abandonBattle(users[0]);
const end = (u: number, taken: number) => { sent.length = 0; for (const h of battleEndHooks) h({ battleId: 'x', battleType: 15, ranked: false, winnerId: 0, winnerTeam: '990005',
  teams: [{ userId: u, team: { cells: [] } }, { userId: 0, team: { teamid: '990005', isNPC: true, cells: [{ taken }] } }] } as any); };
end(users[0], 620);
check('the result screen: damage, rank, tries', sent.filter((x) => x.id === 9142).map(({ body: b }) => [b.score, b.best, b.record, b.rank, b.tries, b.event]), [[620, 620, 1, 1, 2, 23]]);
end(users[1], 700);
end(users[0], 500);
const key = runOf(23)!.key;
check('ranking of the event', ranking(key).map((r) => [r.userId, r.score]), [[users[1], 700], [users[0], 620]]);
check('the weekly boss has its own ranking and tries', weekly(), [true, 3, 0, 0]);
const rewards = (u: number) => ((loadPlayer(u) as any).mails ?? []).filter((m: any) => m.title === 'Dread Evergreen rewards').map((m: any) => m.attachment.map((a: any) => a.num));
at('2027-01-08T00:30:00Z');
check('over: no more window or fight', [call(9140, 23).errcode, call(9141, 23).err], [1, 'over']);
end(users[0], 800);
check('a fight that ends just after the event counts', [ranking(key)[0].userId, ranking(key)[0].score], [users[0], 800]);
settle();
check('no rewards in the first hour', users.map(rewards), [[], []]);
at('2027-01-08T01:30:00Z');
settle();
settle();
check('then one mail each', users.map(rewards), [[[120, 5, 4]], [[90, 5, 2]]]);
end(users[1], 9999);
check('later fights count for nothing', ranking(key).length === 2 && ranking(key)[0].score === 800);
at('2027-12-20T00:00:00Z');
check('empty again next year', [runOf(23)!.key !== key, ranking(runOf(23)!.key).length], [true, 0]);
Date.now = real;
fs.rmSync(process.env.MT_DATA_DIR!, { recursive: true, force: true });
console.log(ok ? 'OK' : 'FAIL');
process.exit(ok ? 0 : 1);
