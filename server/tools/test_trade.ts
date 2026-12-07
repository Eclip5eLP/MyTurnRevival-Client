// Card trades (live report 2026-12-05: "goldA 1/2 for goldB 1/2 -> I end up goldA 0/2 goldB 1/2, the other player goldA 2/2
// goldB 0/2"). The publisher is paid through 1942 "collect", which the 2.1 client never sends (UICircleLayer.CheckUncollectedCard
// has no caller), so the server settles by itself: a push to an online publisher on accept, when the Circle opens, at login.
// Expired offers are refunded the same way. In-process against a throwaway copy of the local data:
//   npx tsx tools/test_trade.ts
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'mt-trade-'));
fs.cpSync(path.resolve('data'), tmp, { recursive: true, filter: (f) => !f.includes(`${path.sep}backups`) && !f.includes(`${path.sep}battles${path.sep}`) });
process.env.MT_DATA_DIR = tmp;
const { handlerForTest, sessions } = await import('../src/game.ts');
const { loadPlayer, savePlayer, addItem } = await import('../src/players.ts');
const { settleSwapsAtLogin, registerCircle } = await import('../src/circle.ts');
registerCircle();

const A = 1000006, B = 1000007; // publisher, accepter
const GOLD_A = 120248, GOLD_B = 120237; // two gold hero cards (1 copy per side)
const have = (uid: number, id: number) => loadPlayer(uid)!.items.find((i) => i.itemid === id)?.itemnum ?? 0;
const setItem = (uid: number, id: number, num: number) => { const p = loadPlayer(uid)!; addItem(p, id, num - have(uid, id)); savePlayer(p); };
const mk = (uid: number) => {
  const sent: { cmd: number; body: any; hdr?: any }[] = [];
  const s = { userId: uid, id: uid, send: (cmd: number, body: any, hdr?: any) => sent.push({ cmd, body, hdr }) } as any;
  return { s, sent };
};
const call = (who: { s: any }, cmd: number, req: unknown) => handlerForTest(cmd)!(who.s, req, { cmdid: cmd, uid: '1', errcode: 0 } as any);
const checks: [string, boolean][] = [];

for (const [u, a, b] of [[A, 1, 1], [B, 1, 1]] as const) { setItem(u, GOLD_A, a); setItem(u, GOLD_B, b); }
const a = mk(A), b = mk(B);
sessions.add(a.s); sessions.add(b.s);

// 1. both online: A offers GOLD_A for GOLD_B, B accepts -> A is paid at once by a pushed response1942
call(a, 1940, { swapOutItemId: GOLD_A, swapInItemId: GOLD_B });
const offer = a.sent.find((x) => x.cmd === 1940)?.body?.info;
checks.push([`offer posted (tweet ${offer?.tweetId}), A holds GOLD_A ${have(A, GOLD_A)}`, !!offer?.tweetId && have(A, GOLD_A) === 0]);
call(b, 1941, { tweetId: offer.tweetId });
checks.push([`B after accepting: GOLD_A ${have(B, GOLD_A)}, GOLD_B ${have(B, GOLD_B)}`, have(B, GOLD_A) === 2 && have(B, GOLD_B) === 0]);
const push = a.sent.find((x) => x.cmd === 1942);
checks.push([`A gets response1942 pushed: tweetId ${push?.body.tweetId}, items ${JSON.stringify(push?.body.items?.map((i: any) => i.realAward.bagitem))}`,
  push?.body.tweetId === offer.tweetId && push.body.items.some((i: any) => i.realAward.bagitem.itemid === GOLD_B && i.realAward.bagitem.itemnum === 2)]);
checks.push([`A after the trade: GOLD_A ${have(A, GOLD_A)}, GOLD_B ${have(A, GOLD_B)}`, have(A, GOLD_A) === 0 && have(A, GOLD_B) === 2]);
a.sent.length = 0;
call(a, 1933, { page: 0, cricleType: 4 });
checks.push([`no second payout when the Circle opens`, !a.sent.some((x) => x.cmd === 1942) && have(A, GOLD_B) === 2]);

// 2. publisher offline: paid at the next login
setItem(A, GOLD_A, 1); setItem(A, GOLD_B, 1); setItem(B, GOLD_A, 1); setItem(B, GOLD_B, 1);
sessions.delete(a.s);
// this time B publishes (A used today's gold offer) and goes offline before A accepts
const b2 = mk(B); sessions.delete(b.s); sessions.add(b2.s);
call(b2, 1940, { swapOutItemId: GOLD_B, swapInItemId: GOLD_A });
const offer2 = b2.sent.find((x) => x.cmd === 1940)?.body?.info;
sessions.delete(b2.s); // B goes offline
sessions.add(a.s);
call(a, 1941, { tweetId: offer2?.tweetId });
checks.push([`offline publisher: nothing paid yet (B GOLD_A ${have(B, GOLD_A)})`, !!offer2?.tweetId && have(B, GOLD_A) === 1 && have(B, GOLD_B) === 0]);
const pb = loadPlayer(B)!;
settleSwapsAtLogin(pb);
checks.push([`paid at login: B GOLD_A ${have(B, GOLD_A)}, GOLD_B ${have(B, GOLD_B)}`, have(B, GOLD_A) === 2 && have(B, GOLD_B) === 0]);
settleSwapsAtLogin(pb);
checks.push([`second login pays nothing more`, have(B, GOLD_A) === 2]);

// 3. cancel then post again the same day (live report 2026-12-06: "cancel post -> error 2, can't post any change")
const C = 1000008;
setItem(C, GOLD_A, 1);
const c = mk(C);
sessions.add(c);
call(c, 1940, { swapOutItemId: GOLD_A, swapInItemId: GOLD_B });
const offer3 = c.sent.find((x) => x.cmd === 1940 && !x.hdr?.errcode)?.body?.info;
call(c, 1943, { tweetId: offer3?.tweetId });
checks.push([`cancel refunds the card: C GOLD_A ${have(C, GOLD_A)}`, !!offer3 && have(C, GOLD_A) === 1]);
c.sent.length = 0;
call(c, 1940, { swapOutItemId: GOLD_A, swapInItemId: GOLD_B });
const again = c.sent.find((x) => x.cmd === 1940);
checks.push([`posting again after a cancel works (errcode ${again?.hdr?.errcode ?? 0})`, !!again && !again.hdr?.errcode && !!again.body?.info?.tweetId]);
c.sent.length = 0;
setItem(C, GOLD_A, 1);
call(c, 1940, { swapOutItemId: GOLD_A, swapInItemId: GOLD_B });
checks.push([`a second open offer is still refused`, c.sent.find((x) => x.cmd === 1940)?.hdr?.errcode === 160498]);

for (const [x, ok] of checks) console.log(ok ? 'ok  ' : 'FAIL', x);
fs.rmSync(tmp, { recursive: true, force: true });
process.exit(checks.every((c) => c[1]) ? 0 : 1);
