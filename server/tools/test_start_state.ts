// Battle start after the mulligan (live report 2026-12-04: no blue / yellow card glow, back after a reconnect). The mulligan dialog
// opens on the client's reconnect path, which clears the fight and skips InitTurnRound while the exchange is open, so
// PvpSceneModel.halfRoundNum stayed -1 and PvpCardView.CardPowerFull never lit a card. startFight sends each human the battle
// state once more (response1111 reconnect 2, no offer) with the OFFERED hands (own ty 0), and the mulligan swaps still follow as
// RemoveCard / NewCard events: the first version sent the final hand instead and dropped the swaps, which took away the
// exchange animation (report 2026-12-05).
// In-process against a throwaway copy of the local data: a Standard battle vs the AI, the player exchanges two cards.
//   npx tsx tools/test_start_state.ts [userId]
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'mt-start-'));
fs.cpSync(path.resolve('data'), tmp, { recursive: true, filter: (f) => !f.includes(`${path.sep}backups`) && !f.includes(`${path.sep}battles${path.sep}`) });
process.env.MT_DATA_DIR = tmp;
process.env.MT_HUMAN_FIRST = '1';
const { handlerForTest } = await import('../src/game.ts');
const { registerBattle, startBattle, abandonBattle } = await import('../src/battle.ts');
const { root } = await import('../src/proto.ts');
registerBattle();
const uid = Number(process.argv[2]) || 1000015;
const sent: { cmd: number; body: any }[] = [];
const sess = { userId: uid, id: uid, send: (cmd: number, body: any) => sent.push({ cmd, body }) } as any;
const call = (cmd: number, req: unknown) => handlerForTest(cmd)!(sess, req, { cmdid: cmd, uid: '1', errcode: 0 } as any);
const wait = (ms: number) => new Promise((r) => setTimeout(r, ms));
const decode = (list: { type_url: string; value: Uint8Array }[]) => (list ?? []).map((a) => {
  const t = root.lookupType(a.type_url.split('/').pop()!);
  return { type: t.name, body: t.toObject(t.decode(a.value), { defaults: true }) as any };
});
const checks: [string, boolean][] = [];

startBattle([sess], 5);
call(1605, { ty: 1 }); // scene loaded: the mulligan is offered
await wait(600); // begin() runs 300 ms after the scene is up
const offer = sent.filter((x) => x.cmd === 1111 && x.body.reconnect === 2).pop()?.body;
const myOffer = offer?.teams.find((t: any) => String(t.teamid) === String(uid));
const offered: string[] = (myOffer?.initskills ?? []).map((c: any) => String(c.uid));
checks.push([`mulligan offered: ${offered.length} cards`, offered.length === 5]);
const swap = offered.slice(0, 2);
sent.length = 0;
const discard = root.lookupType('Protocol.DiscardEvent');
call(1112, { clntevents: [{ type_url: 'type.googleapis.com/Protocol.DiscardEvent', value: discard.encode(discard.fromObject({ cardids: swap })).finish() }] });
await wait(300);
const state = sent.find((x) => x.cmd === 1111)?.body;
const mine = state?.teams.find((t: any) => String(t.teamid) === String(uid));
const hand: string[] = (mine?.nowskills ?? []).map((c: any) => String(c.uid));
checks.push([`battle state after the mulligan: reconnect ${state?.reconnect}, round ${state?.roundIdx}, turn of ${state?.teamid}`,
  state?.reconnect === 2 && state?.roundIdx === 0 && String(state?.teamid) === String(uid)]);
// manamax is the base (initMana) without the max-mana states: the client adds their LE30 itself (live: 7/11 with a max of 9)
checks.push([`manamax ${mine?.manamax} (the base, initMana 3)`, mine?.manamax === 3]);
const tys = new Set((mine?.nowskills ?? []).map((c: any) => c.ty));
checks.push([`own hand in the state = the offered ${hand.length} cards as ty ${[...tys]} (glow needs ty != 4/5), no offer`,
  hand.length === 5 && offered.every((u) => hand.includes(u)) && (mine?.initskills ?? []).length === 0 && tys.size === 1 && tys.has(0)]);
const foe = state?.teams.find((t: any) => String(t.teamid) !== String(uid));
checks.push([`other side's hand in the state as ty 4 (as the offer had it): ${[...new Set((foe?.nowskills ?? []).map((c: any) => c.ty))]}`,
  (foe?.nowskills ?? []).length === 5 && (foe?.nowskills ?? []).every((c: any) => c.ty === 4)]);
const after = sent.findIndex((x) => x.cmd === 1111);
const evs = sent.slice(after + 1).filter((x) => x.cmd === 1112).flatMap((x) => decode(x.body.srvevents));
const mineEv = evs.filter((e) => e.type === 'CardGroupEvent' && String(e.body.teamid) === String(uid));
const removed = mineEv.filter((e) => e.body.cards.every((c: any) => c.ty === 2)).flatMap((e) => e.body.cards.map((c: any) => String(c.uid)));
const added = mineEv.filter((e) => e.body.cards.every((c: any) => c.ty === 1)).flatMap((e) => e.body.cards.map((c: any) => String(c.uid)));
checks.push([`StartFightEvent follows; the exchange plays as events: removed ${removed.join(',')} / added ${added.length}`,
  evs.some((e) => e.type === 'StartFightEvent') && swap.every((u) => removed.includes(u)) && added.length === swap.length]);
checks.push([`first TurnEvent is the player's`, String(evs.find((e) => e.type === 'TurnEvent')?.body.teamid) === String(uid)]);
abandonBattle(uid);
for (const [x, ok] of checks) console.log(ok ? 'ok  ' : 'FAIL', x);
fs.rmSync(tmp, { recursive: true, force: true });
process.exit(checks.every((c) => c[1]) ? 0 : 1);
