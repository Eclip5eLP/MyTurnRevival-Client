// The skin selector "Star Pick: Skin" (item 120640, tools/content_skin_selector.py): its list is every released skin, a pick must be a skin the
// player lacks of a hero they own, Plumes only when nothing is left; and choice boxes in mails (request1802 selectId, one box per mail).
import { table } from '../src/cfg.ts';
import { selectOption, shapeDust, grant } from '../src/awards.ts';
import { sendMail } from '../src/mail.ts';
import type { PlayerRecord } from '../src/players.ts';

const n = (v: unknown) => Number(v) || 0;
const BOX = 120640, SELECT = 119, items = table('Cfg_Item_Json');
let ok = true;
const check = (what: string, good: unknown) => { ok &&= !!good; console.log(good ? 'ok  ' : 'FAIL', what); };
const rows = Object.values(table('Cfg_SelectAward_Json')).filter((r) => n(r.selectId) === SELECT);
const listed = new Set(rows.filter((r) => n(r.needOwnItem) > 0).map((r) => n(r.itemId)));
const card = (hero: number) => Object.values(items).find((i) => n(i.itemType) === 3 && n(i.para1) === hero);
const out = (r?: Record<string, unknown>) => !!r && n(r.beginDate) <= Date.now() / 1000;
const released = Object.values(table('Cfg_HeroSkin_Json')).filter((s) => {
  const it = items[n(s.itemId)], hero = table('Cfg_Hero_Json')[n(s.heroId)];
  return it && n(it.itemType) === 8 && n(it.para1) === n(s.id) && out(it) && out(hero) && out(card(n(s.heroId)));
});
check(`the list (${listed.size}) is every released skin (${released.length}); else run tools/content_skin_selector.py`,
  listed.size === released.length && released.every((s) => listed.has(n(s.itemId))));
check('each skin asks for its own hero', rows.every((r) => n(r.needOwnItem) < 0 || n(items[n(r.needOwnItem)].para1) === n(table('Cfg_HeroSkin_Json')[n(items[n(r.itemId)].para1)].heroId)));
check('the box is a choice box over this list', n(items[BOX].itemType) === 24 && n(items[BOX].para1) === SELECT);

const mk = (heroes: number[]) => ({ userId: 1, roles: heroes.map((h) => ({ roleuid: `1_${h}`, rolecfgid: h, rolelv: 1, skin: h * 10, skins: [h * 10] })), equips: [], lineups: [], items: [], mails: [], welcomeMail: true }) as unknown as PlayerRecord;
const row = (skin: number) => rows.find((r) => n(items[n(r.itemId)].para1) === skin)!;
const p = mk([110001]), box = [{ itemId: BOX, num: 1 }], falcon = row(1100011), other = row(1100021), plumes = rows.find((r) => n(r.needOwnItem) < 0)!;
check('no pick: still a box', shapeDust(p, box, 0)!.items[0].itemId === BOX);
check('a skin of a hero not owned is refused', shapeDust(p, box, n(other.id)) === null);
check('Plumes are refused while skins are left', shapeDust(p, box, n(plumes.id)) === null);
const got = shapeDust(p, box, n(falcon.id))!;
grant(p, got.items);
check('a skin of an owned hero is given to the hero', p.roles[0].skins.includes(1100011) && !p.items.some((i) => i.itemid === BOX));
check('the same skin again is refused', selectOption(SELECT, n(falcon.id), p) === null);
p.items = p.items.filter((i) => i.itemid !== n(falcon.itemId));
check('also when only the hero knows it', selectOption(SELECT, n(falcon.id), p) === null);
for (const r of rows) if (n(r.needOwnItem) === n(falcon.needOwnItem)) p.roles[0].skins.push(n(items[n(r.itemId)].para1));
const left = shapeDust(p, box, n(plumes.id));
check(`everything owned: ${left?.items[0].num} Plumes`, left?.items[0].itemId === 120607 && left.items[0].num === 1500);
check('the Silver hero box as before (an owned hero may be picked)', selectOption(101, 101001, mk([110001])) && selectOption(101, 101001, mk([n(items[120209].para1)])));

const q = mk([110001]), mails = () => (q as unknown as { mails: { attachment: { itemId: number; num: number }[] }[] }).mails;
sendMail(q, 'Gift', 'x', [{ itemId: 120601, num: 5 }, { itemId: BOX, num: 2 }, { itemId: 120630, num: 1 }]);
check(`one box per mail (${JSON.stringify(mails().map((m) => m.attachment))})`, mails().length === 3 && mails()[0].attachment.length === 2
  && mails().every((m) => m.attachment.filter((a) => n(items[a.itemId].itemType) === 24).length === 1 && m.attachment.every((a) => a.itemId === 120601 || a.num === 1)));
console.log(ok ? 'OK' : 'FAILED');
process.exit(ok ? 0 : 1);
