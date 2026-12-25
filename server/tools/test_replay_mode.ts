// The mode of a battle shared in the Circle and of its replay: a Ranked battle is Ranked (7), a casual one Standard (5) (player report
// 2026-12-21: Ranked replays said "Standard Mode"). The replay is preceded by 9104, which titles its result screen.
import fs from 'node:fs'; import os from 'node:os'; import path from 'node:path';
const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'mt-rmode-'));
fs.cpSync('data/players', path.join(tmp, 'players'), { recursive: true });
process.env.MT_DATA_DIR = tmp; process.env.MT_FAST = '1';
const { handlerForTest } = await import('../src/game.ts');
const { registerBattle, startBattle, listBattles } = await import('../src/battle.ts');
const { registerCircle } = await import('../src/circle.ts');
const { loadPlayer } = await import('../src/players.ts');
registerBattle(); registerCircle();
let ok = true;
const check = (w: string, c: unknown) => { console.log(`${c ? 'ok  ' : 'FAIL'} ${w}`); ok &&= !!c; };
const uid = fs.readdirSync(path.join(tmp, 'players')).map((f) => Number(f.replace('.json', ''))).find((id) => id && loadPlayer(id)?.lineups?.find((l) => l.used === 1 && l.itype === 1)?.members.length === 4)!;
const sent: { cmd: number; body: any; err: number }[] = [];
const s = { userId: uid, id: 1, socket: { destroyed: false }, send: (cmd: number, body: any, h: any) => sent.push({ cmd, body, err: h?.errcode ?? 0 }) } as any;
const call = (cmd: number, req: object) => { sent.length = 0; handlerForTest(cmd)!(s, req, { cmdid: cmd, uid: '1', errcode: 0 } as any); };
for (const ranked of [true, false]) {
  startBattle([s], 5, undefined, { ranked });
  const id = listBattles()[0].battleId;
  call(1113, { op: 1 });
  call(1938, { userId: uid, tvId: id, battleId: id, tvid: id });
  const shown = JSON.stringify(sent.at(-1)?.body ?? {});
  const type = Number(/"battleType":(\d+)/.exec(shown)?.[1]);
  check(`${ranked ? 'Ranked' : 'casual'}: the Circle says ${type}`, type === (ranked ? 7 : 5));
  call(1140, { battleId: `1_${uid}_${id}` });
  check(`${ranked ? 'Ranked' : 'casual'}: 9104 before the replay`, sent[0]?.cmd === 9104 && sent[0].body.ranked === (ranked ? 1 : 0) && sent[1]?.cmd === 1140 && !sent[1].err);
}
console.log(ok ? 'OK' : 'FAILED');
fs.rmSync(tmp, { recursive: true, force: true });
process.exit(ok ? 0 : 1);
