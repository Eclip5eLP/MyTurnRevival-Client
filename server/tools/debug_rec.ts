// Replay a battle record (data/battles/<id>.json or a path) up to action N and print each hand's cards: cost the server
// charges (cardMp), states on the card and on its owner. Usage: npx tsx tools/debug_rec.ts <record.json> [stop before action N]
import fs from 'node:fs';
import { rebuild } from '../src/battle.ts';
import { applyAct } from '../src/battle/replay.ts';
const [file, stop] = process.argv.slice(2);
const rec = JSON.parse(fs.readFileSync(file, 'utf-8'));
const b = rebuild(rec);
const e = b.engine;
const n = stop ? Number(stop) : rec.actions.length;
const show = (i: number) => {
  for (const t of e.teams) {
    console.log(`  team ${t.teamid} mana ${t.manaNow}: ` + t.cardsNow.map((c) => `${c.uid}=${c.skillId} mp ${e.cardMp(c)}`
      + (c.states.length ? ` [${c.states.map((s) => `${s.cfg.state_id}x${s.nowStack}`).join(',')}]` : '')).join('; '));
  }
  for (const c of e.teams.flatMap((t) => t.cells)) console.log(`  ${c.cellid} states ${c.states.map((s) => s.cfg.state_id).join(',')}`);
};
rec.actions.slice(0, n).forEach((a: any, i: number) => {
  e.rngState = a.rng ?? e.rngState;
  if (a.op === 'startFight') b.inits = undefined;
  applyAct(e, b, a);
  e.takeEvents();
  if (i >= n - 6) { console.log(`after #${i} ${JSON.stringify(a)}`); show(i); }
});
process.exit(0);
