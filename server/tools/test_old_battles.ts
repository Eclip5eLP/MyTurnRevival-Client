// Battles from before hero levels gave stats (no BattleRec.lvStats) are rebuilt with the stats they were played with; new ones get
// the level's HP / Attack. Usage: npx tsx tools/test_old_battles.ts
import { table } from '../src/cfg.ts';
import { rebuild } from '../src/battle.ts';
const hero = 110001, lv = 10, T = table('Cfg_HeroLvUp_Json');
const role = (h: number) => ({ roleuid: `1_${h}`, rolecfgid: h, rolelv: lv, skin: h * 10, skins: [h * 10] });
const hs = [hero, 110002, 110003, 110004];
const human = (userId: number) => ({ human: { userId, nickname: 'x', avatar: 0, playerLv: 1, roles: hs.map(role), equips: [],
  lineups: [{ itype: 1, lineupId: 0, used: 1, name: '', members: hs.map((h) => ({ roleuid: `1_${h}`, equipId: 0, talentId: 0 })), itemsid: [] }] } });
const cell = (lvStats: boolean) => {
  const b = rebuild({ battleId: 'bt_1', battleType: 5, seed: 1, teams: [human(1), human(2)], mulligan: false, drawInit: 5, actions: [], ...(lvStats ? { lvStats: true } : {}) } as never);
  const c = b.engine.teams[0].cells.find((x) => x.heroId === hero)!;
  return c ? `${c.hpBase}/${c.atkBase}` : 'no hero';
};
const at = (l: number) => `${T[hero * 100 + l].hpMax}/${T[hero * 100 + l].attack}`;
const old = cell(false), now = cell(true), again = cell(false);
const ok = at(1) !== at(lv) && old === at(1) && now === at(lv) && again === at(1);
console.log(`${ok ? 'ok  ' : 'FAIL'} Squire level ${lv}: old battle ${old} (want ${at(1)}), new battle ${now} (want ${at(lv)}), old again ${again}`);
process.exit(ok ? 0 : 1);
