// Season Pass level 20 (activeLv 21): the free reward is 100 Crystals, claiming the Limited one grants Glowspar days + 50 Crystals.
import { table } from '../src/cfg.ts';
import { currentSeason, ITEM_CHEESE } from '../src/active.ts';
import { glowsparActive, claimGlowspar } from '../src/glowspar.ts';
import type { PlayerRecord } from '../src/players.ts';
const active = await import('../src/active.ts');
const need = Number(Object.values(table('Cfg_ActiveLevel_Json')).find((r) => Number(r.activeLv) === 21)!.needActiveExp);
const p = { userId: 1, roles: [], equips: [], lineups: [], items: [{ itemid: ITEM_CHEESE, itemnum: need }] } as unknown as PlayerRecord;
const claim = (active as unknown as { claimForTest: (p: PlayerRecord, lv: number, t: number) => unknown }).claimForTest;
const crystals = () => p.items.find((i) => i.itemid === 120601)?.itemnum ?? 0;
const checks: [string, boolean][] = [];

claim(p, 21, 1);
checks.push([`free lv20 = 100 crystals (season ${currentSeason()})`, crystals() === 100]);
checks.push(['no glowspar yet', !glowsparActive(p)]);
claim(p, 21, 2);
checks.push(['limited lv20 = glowspar + 50 crystals', glowsparActive(p) && crystals() === 150]);
checks.push(['daily claim pays, again: nothing, no error', claimGlowspar(p)?.length === 1 && claimGlowspar(p)?.length === 0 && crystals() === 170]);
for (const [x, ok] of checks) console.log(ok ? 'ok  ' : 'FAIL', x);
process.exit(checks.every((c) => c[1]) ? 0 : 1);
