// Test helper (server stopped, MT_DATA_DIR = a throwaway folder): puts a player into a new guild with all guild tasks running, so a
// battle of tools/fakeclient.ts shows which ones move.   npx tsx tools/guild_task_setup.ts <userId>
import { loadPlayer, savePlayer } from '../src/players.ts';
import * as G from '../src/guild.ts';

const p = loadPlayer(Number(process.argv[2]))!;
for (const i of p.items) if (i.itemid === 120601) i.itemnum = 5000;
if (!p.items.some((i) => i.itemid === 120601)) p.items.push({ itemid: 120601, itemnum: 5000 });
const g = G.guildOf(p) ?? G.createGuild(p, { name: 'Task Test', desc: '', icon: 1, joinMode: 0, minLevel: 1 } as never).guild!;
const list = (period: string) => G.GUILD_TASKS.filter((x) => x.period === period).map((x) => ({ id: x.id, step: 0, claimed: false }));
(p as unknown as { guild: { tasks: unknown } }).guild.tasks = {
  day: { key: G.dayKey(), guild: g.id, list: list('day') }, week: { key: G.weekKey(), guild: g.id, list: list('week') } };
for (const id of [120637, 120608, 120600]) {
  const it = p.items.find((x) => x.itemid === id);
  if (it) it.itemnum = 5000; else p.items.push({ itemid: id, itemnum: 5000 });
}
savePlayer(p);
G.saveGuilds();
process.exit(0);
