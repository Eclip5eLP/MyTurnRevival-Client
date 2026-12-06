// Chronicles tasks counted from battle / Circle events (live report 2026-12-04: "Play 1 Peak battle", chapter 5, stayed 0/1):
// conType 13 (Cfg_Task.mods 6;7 = the Draft modes), 25 share a battle, 20 post a card comment had no counter in career.ts.
// In-process against a throwaway copy of the local data.
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'mt-career-'));
fs.cpSync(path.resolve('data'), tmp, { recursive: true, filter: (f) => !f.includes(`${path.sep}backups`) });
process.env.MT_DATA_DIR = tmp;
const { loadPlayer } = await import('../src/players.ts');
const { registerCareer } = await import('../src/career.ts');
const { taskProgress, battleEndProgress } = await import('../src/tasks.ts');
registerCareer();
const p = loadPlayer(Number(process.argv[2]) || 1000015)! as any;
p.career = { claimed: [], counters: {} };
const c = () => p.career.counters;
const end = (battleType: number, won: boolean) => battleEndProgress(p, { battleType, won, heroes: [], skillTypes: new Map(), mana: 0, turns: 1, emoted: false });
end(5, true); // Standard: not a Peak battle
const afterStandard = c().t70000025 ?? 0;
end(6, false); // a lost Draft battle still counts ("play")
const afterDraft = c().t70000025 ?? 0;
taskProgress(p, 25, 1); taskProgress(p, 20, 1);
console.log(`Peak task after a Standard battle ${afterStandard}, after a Draft battle ${afterDraft}; share ${c().t70000030}, card comment ${c().t70000035}`);
const ok = afterStandard === 0 && afterDraft === 1 && c().t70000030 === 1 && c().t70000035 === 1;
fs.rmSync(tmp, { recursive: true, force: true });
console.log(ok ? 'OK' : 'FAIL');
process.exit(ok ? 0 : 1);
