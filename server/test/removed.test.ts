// Saves from when Neuvillette (110052) and Aether (110053) were in the game load without them.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';

process.env.MT_DATA_DIR = fs.mkdtempSync(path.join(os.tmpdir(), 'mt-removed-'));
const { getOrCreatePlayer, loadPlayer } = await import('../src/players.ts');
const { table } = await import('../src/cfg.ts');
const { namesRemoved } = await import('../src/removed.ts');
const { homeHeroOf } = await import('../src/homehero.ts');

test('the removed heroes leave a save', () => {
  const p = getOrCreatePlayer(77, { uuid: 'u', deviceUuid: 'd', nickname: 'Old' });
  const before = p.lineups[0].members.map((m) => ({ ...m }));
  assert.ok(before[0].roleuid);
  for (const id of [110052, 110053]) p.roles.push({ roleuid: `77_${id}`, rolecfgid: id, rolelv: 5, skin: id * 10, skins: [id * 10, id * 10 + 1] });
  p.items.push({ itemid: 120253, itemnum: 3 }, { itemid: 126943, itemnum: 1 }, { itemid: 120398, itemnum: 1 });
  p.lineups[0].members[0].roleuid = '77_110053';
  p.lineups[0].members[1].roleuid = '77_110052';
  p.avatar = '126943_0';
  Object.assign(p, { favouriteCardId: 110053, homeHero: { heroId: 110053, skinId: 1100531 }, cards: { 110053: { star: 4 }, 110001: { star: 1 } },
    pstats: { log: [{ lineups: [{ roleIds: [110053], skins: [1100531] }] }, { lineups: [{ roleIds: [110001], skins: [1100010] }] }] } });
  fs.writeFileSync(path.join(process.env.MT_DATA_DIR!, 'players', '77.json'), JSON.stringify(p));

  const q = loadPlayer(77)! as typeof p & { pstats: { log: unknown[] }; cards: object };
  const heroes = table('Cfg_Hero_Json');
  assert.ok(q.roles.length && q.roles.every((r) => heroes[r.rolecfgid]));
  assert.ok(!q.items.some((i) => [120253, 126943, 120398].includes(i.itemid)));
  assert.deepEqual(q.items.filter((i) => i.itemid === p.items[0].itemid), [p.items[0]]);
  const team = q.lineups[0].members.map((m) => m.roleuid);
  assert.equal(new Set(team).size, before.length, 'every place filled, nobody twice');
  assert.ok(team.every((id) => q.roles.some((r) => r.roleuid === id)));
  assert.equal(q.lineups[0].members[0].equipId, before[0].equipId);
  assert.match(q.avatar, /^126085_0$/);
  assert.deepEqual(Object.keys(q.cards), ['110001']);
  assert.equal(q.pstats.log.length, 1);
  assert.notEqual(homeHeroOf(q).heroId, 110053);
  delete (q as { homeHero?: unknown }).homeHero;
  assert.ok(!namesRemoved(JSON.stringify(q)));
});

test('no config row is left of them', () => {
  const gone = (r: object) => /(?<!\d)(11005[23]|1100520|110053[01]|12025[23]|12725[23]|12694[23]|120398)(?!\d)|H05[23](?!\d)/.test(JSON.stringify(r));
  for (const t of ['Hero', 'HeroSkin', 'HeroStory', 'HeroLvUp', 'Award', 'Item', 'Portrait', 'Drop', 'SkillDefine', 'SkillEffect', 'SkillState'])
    assert.ok(!Object.values(table(`Cfg_${t}_Json`)).some((r) => gone(t === 'Drop' ? { ...r, id: 0 } : r)), t); // Cfg_Drop has rows of its own with these numbers
  assert.ok(!Object.keys(table('Cfg_Language_Json')).some((k) => /H05[23](?!\d)/.test(k)));
});
