// Heroes that were in the game once and are gone (110052 Neuvillette, 110053 Aether). The client has no rows for them any more and
// breaks on a save that still names one, so every save is cleaned when it is read (players.ts loadPlayer).
import { globalInts } from './cfg.ts';
import type { PlayerRecord } from './players.ts';

const HEROES = new Set([110052, 110053]);
/** Their hero cards, talent stones, portraits and the skin item. */
const ITEMS = new Set([120252, 120253, 127252, 127253, 126942, 126943, 120398]);
const NAMED = new RegExp(`(?<!\\d)(${[...HEROES, ...ITEMS].join('|')})(?!\\d)`);

/** Whether a save's text names any of them (cheap: almost none does). */
export const namesRemoved = (text: string) => NAMED.test(text);
export const isRemovedHero = (heroId: number) => HEROES.has(heroId);

/** Takes them out of a save. A deck with one gets the first owned hero that is not in it yet (starting team first); its gear stays. */
export function dropRemoved(p: PlayerRecord): PlayerRecord {
  const r = p as PlayerRecord & { favouriteCardId?: number; cards?: Record<string, unknown>; pstats?: { log?: { lineups: { roleIds: number[] }[] }[] } };
  const gone = new Set((p.roles ?? []).filter((x) => HEROES.has(x.rolecfgid)).map((x) => x.roleuid));
  p.roles = (p.roles ?? []).filter((x) => !HEROES.has(x.rolecfgid));
  p.items = (p.items ?? []).filter((x) => !ITEMS.has(x.itemid));
  const start = globalInts('initTeam');
  const spare = [...p.roles].sort((a, b) => Number(start.includes(b.rolecfgid)) - Number(start.includes(a.rolecfgid)));
  for (const l of p.lineups ?? []) {
    for (const m of l.members) {
      if (!gone.has(m.roleuid)) continue;
      m.roleuid = spare.find((x) => !l.members.some((o) => o.roleuid === x.roleuid))?.roleuid ?? '';
      m.talentId = 0;
    }
  }
  if (ITEMS.has(Number.parseInt(p.avatar, 10))) p.avatar = p.avatar.replace(/^\d+/, String(globalInts('defaultPlayerIcon')[0] || 126085));
  if (HEROES.has(Number(r.favouriteCardId))) delete r.favouriteCardId;
  for (const id of HEROES) delete r.cards?.[id];
  if (r.pstats?.log) r.pstats.log = r.pstats.log.filter((e) => !e.lineups.some((l) => l.roleIds.some((id) => HEROES.has(id)))); // the log shows their portraits
  return p;
}
