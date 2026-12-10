// M4 hero / gear level-up (request1301 {roleuid}, request1303 {equipId}).
//   Cfg_HeroLvUp row heroId*100+lv: consumeNum1 x consumeId1 (the hero's card copies) + consumeNum2 x consumeId2 (gold) to go
//   from lv to lv+1; -1 = max level. levelUpAward is paid on reaching the next level. Cfg_EquipLvUp (equipId*100+lv) likewise.
import { on } from './game.ts';
import { table } from './cfg.ts';
import { loadPlayer, savePlayer, addItem, rolesOf, equipsOf, type PlayerRecord } from './players.ts';
import { resolveAward, grant } from './awards.ts';
import { taskProgress } from './tasks.ts';
import { n } from './util.ts';


/** Pay a level-up row's costs; null when not affordable or at max level. */
function pay(p: PlayerRecord, row: Record<string, unknown> | undefined) {
  if (!row || n(row.consumeNum1) < 0 || n(row.consumeNum2) < 0) return null;
  const costs: [number, number][] = [[n(row.consumeId1), n(row.consumeNum1)], [n(row.consumeId2), n(row.consumeNum2)]];
  const have = (id: number) => p.items.find((i) => i.itemid === id)?.itemnum ?? 0;
  if (costs.some(([id, num]) => num > 0 && have(id) < num)) return null;
  return costs.filter(([id, num]) => id && num > 0).map(([id, num]) => ({
    originAward: { bagitem: { itemid: id, itemnum: num, flashCard: 0 } },
    realAward: { bagitem: { itemid: id, itemnum: addItem(p, id, -num), flashCard: 0 } },
  }));
}

export function registerUpgrade() {
  // request1304 {roleuid, skin}: wear an owned skin (0 = the base skin); response1304 {role}
  on(1304, (s, req, hdr) => {
    const r = req as { roleuid?: string; skin?: number };
    const p = loadPlayer(s.userId);
    const role = p?.roles.find((x) => x.roleuid === String(r.roleuid ?? ''));
    if (!p || !role) return s.send(1304, {}, { uid: hdr.uid, errcode: 1 });
    const skin = Number(r.skin) || role.rolecfgid * 10;
    if (skin !== role.rolecfgid * 10 && !role.skins.includes(skin)) return s.send(1304, {}, { uid: hdr.uid, errcode: 1 });
    role.skin = skin;
    savePlayer(p);
    s.send(1304, { role: rolesOf(p).find((x) => x.roleuid === role.roleuid) }, { uid: hdr.uid });
  });

  on(1301, (s, req, hdr) => {
    const p = loadPlayer(s.userId);
    const role = p?.roles.find((r) => r.roleuid === (req as { roleuid?: string }).roleuid);
    const row = role ? table('Cfg_HeroLvUp_Json')[role.rolecfgid * 100 + role.rolelv] : undefined;
    const cost = p && row ? pay(p, row) : null;
    if (!p || !role || !cost) return s.send(1301, {}, { uid: hdr.uid, errcode: 1 });
    role.rolelv++;
    taskProgress(p, 21, 1); // upgrade cards N times
    const awards = grant(p, resolveAward(n(row!.levelUpAward)));
    savePlayer(p);
    s.send(1301, { role: rolesOf(p).find((r) => r.roleuid === role.roleuid), awards, cost }, { uid: hdr.uid });
  });
  on(1303, (s, req, hdr) => {
    const p = loadPlayer(s.userId);
    const eq = p?.equips.find((e) => e.equipId === n((req as { equipId?: number }).equipId));
    const max = eq ? n(table('Cfg_Equip_Json')[eq.equipId]?.maxLevel) || 15 : 0;
    const row = eq && eq.equipLv < max ? table('Cfg_EquipLvUp_Json')[eq.equipId * 100 + eq.equipLv] : undefined;
    const cost = p && row ? pay(p, row) : null;
    if (!p || !eq || !cost) return s.send(1303, {}, { uid: hdr.uid, errcode: 1 });
    eq.equipLv++;
    taskProgress(p, 21, 1);
    savePlayer(p);
    s.send(1303, { equip: equipsOf(p).find((e) => e.equipId === eq.equipId), awards: cost }, { uid: hdr.uid });
  });

  // request1305 {itemId}: hero / gear details "overflow convert" (only offered at max level): the whole stack of the card's copies
  // (consumeId1 of its level row) turns into floor(num * Cfg_Item.overflowChangeItemNum) of overflowChangeItem (gold).
  on(1305, (s, req, hdr) => {
    const p = loadPlayer(s.userId);
    const itemId = n((req as { itemId?: number }).itemId);
    const res = p ? convertOverflow(p, itemId) : null;
    if (!res) return s.send(1305, {}, { uid: hdr.uid, errcode: 1 });
    savePlayer(p!);
    s.send(1305, { convertMsg: res }, { uid: hdr.uid });
  });

  // Unused by the 2.1 client (no caller): per-hero leaderboard (1306) and per-card star rewards (1307, Cfg_ArenaStarLvUp is empty).
  // 1306 is acknowledged; 1307 is refused, because its response crashes on an empty award list (CardController.ShowAward).
  on(1306, (s, req, hdr) => s.send(1306, { ranks: [], months: [String((req as { month?: string }).month ?? '')], nextRefreshTime: 0 }, { uid: hdr.uid }));
  on(1307, (s, _req, hdr) => s.send(1307, {}, { uid: hdr.uid, errcode: 1 }));
}

/** Convert a max-level hero's / gear's spare copies; null when not allowed. */
export function convertOverflow(p: PlayerRecord, itemId: number) {
  const it = table('Cfg_Item_Json')[itemId];
  const have = p.items.find((i) => i.itemid === itemId)?.itemnum ?? 0;
  const to = n(it?.overflowChangeItem);
  const rate = Number(it?.overflowChangeItemNum) || 0;
  if (!it || !to || rate <= 0 || have <= 0) return null;
  const type = n(it.itemType), para = n(it.para1);
  const atMax = (row: Record<string, unknown> | undefined) => !row || n(row.consumeNum1) < 0;
  if (type === 3) {
    const role = p.roles.find((r) => r.rolecfgid === para);
    if (!role || !atMax(table('Cfg_HeroLvUp_Json')[para * 100 + role.rolelv])) return null;
  } else if (type === 5) {
    const eq = p.equips.find((e) => e.equipId === para);
    if (!eq || !atMax(table('Cfg_EquipLvUp_Json')[para * 100 + eq.equipLv])) return null;
  } else return null;
  const gain = Math.floor(have * rate);
  const left = addItem(p, itemId, -have);
  const total = addItem(p, to, gain);
  const bag = (itemid: number, itemnum: number) => ({ bagitem: { itemid, itemnum, flashCard: 0 } });
  return { originAward: bag(itemId, have), realAward: bag(itemId, left), toOriginAward: bag(to, gain), toRealAward: bag(to, total) };
}
