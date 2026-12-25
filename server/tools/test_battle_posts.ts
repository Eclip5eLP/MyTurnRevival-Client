// Battle posts in the Circle: every way a post ends, accepting, backing out.   npx tsx tools/test_battle_posts.ts   (own server, ~1 min)
import { Server, Player, check, failed, sleep } from './test_client.ts';

const srv = new Server(12100, { MT_POST_SECS: '14', MT_POST_AWAY_SECS: '3' });
await srv.start();
const [A, B, C] = await Promise.all(['Ann', 'Ben', 'Cid'].map((x) => new Player(srv, x).login()));
const inFeed = async (id: string) => (await C.feed()).find((t) => t.tweetId === id);
let lastPost = 0;
async function post(p: Player, batteType = 3) {
  await sleep(Math.max(0, 5100 - (Date.now() - lastPost))); // one post per 5 s
  lastPost = Date.now();
  const f = await p.req(1950, { status: 1, batteType, content: 'Anyone?' });
  return { err: f.err, id: String(f.body.tweetId) };
}
const gone = (id: string) => C.wait(1936, (f) => f.body.tweetId === id, 9000).then(() => true, () => false);

check((await post(A, 11)).err !== 0, 'a draft post is refused');
lastPost = 0;
let p = await post(A);
check(p.err === 0 && (await inFeed(p.id))?.battleMsgs?.status === 1, 'the post is in a stranger\'s World tab');
const st = await A.wait(9160, (f) => f.body.postId === p.id);
check(st.body.postSecs > 5 && st.body.postSecs <= 14, `the poster gets the waiting state (${st.body.postSecs} s)`);
check((await A.req(1950, { status: 1, batteType: 3 })).err !== 0, 'a second post is refused');
check((await A.req(1951, { tweetId: p.id })).err !== 0, 'nobody accepts their own post');
A.send(1950, { status: 2, tweetId: p.id });
check(await gone(p.id) && !(await inFeed(p.id)), 'cancelled: gone for everybody');
check(!!(await A.wait(9160, (f) => !f.body.postId)), 'the poster\'s waiting state ends');

p = await post(A, 10);
A.send(1443, { itype: 1, battleType: 5 });
check(await gone(p.id), 'the poster looks for a match: gone');
A.send(1443, { itype: 2, battleType: 5 });

p = await post(A);
A.logout();
await sleep(1000);
check(!!(await inFeed(p.id)), 'a short disconnect keeps the post');
check(await gone(p.id), 'the poster stays offline: gone');
await A.login();

p = await post(A);
B.send(1951, { tweetId: p.id }); C.send(1951, { tweetId: p.id });
const [b, c] = await Promise.all([B.wait(1951), C.wait(1951)]);
check((b.err === 0) !== (c.err === 0) && Math.max(b.err, c.err) === 160521, 'two accept at once: one gets it, the other one is told that the post is gone');
const W = b.err === 0 ? B : C;
await Promise.all([A, W].map((x) => x.wait(1913, (f) => f.body.status === 7)));
check((await inFeed(p.id))?.battleMsgs?.status === 2, 'the post says getting ready');
W.send(1912, { friendID: A.uid, status: 2 });
await A.wait(1913, (f) => f.body.status === 4);
await sleep(200);
check((await inFeed(p.id))?.battleMsgs?.status === 1, 'the accepter backs out: the post waits again');
await W.req(1951, { tweetId: p.id });
await Promise.all([A, W].map((x) => x.wait(1913, (f) => f.body.status === 7)));
A.send(1912, { friendID: W.uid, status: 2 });
check(await gone(p.id), 'the poster backs out: gone');

p = await post(A);
check(await gone(p.id) === false && await gone(p.id), 'the time is over: gone');

p = await post(A, 10);
await B.req(1951, { tweetId: p.id });
await Promise.all([A, B].map((x) => x.wait(1913, (f) => f.body.status === 7)));
await Promise.all([A.deck(), B.deck()]);
const [x, y] = await Promise.all([A.wait(1111), B.wait(1111)]);
check(x.body.battleType === 10 && x.body.battleId === y.body.battleId, 'both chose decks: a Duel Decks battle starts');
check(await gone(p.id) && !(await inFeed(p.id)), 'the battle started: gone');
await sleep(500);
A.send(1113, { op: 1 });
await B.wait(1920, () => true, 12000);
check(!(await inFeed(p.id)) && !(await C.feed()).some((t) => t.tweetType === 3), 'no result post appears');
check(srv.save(B.uid).pstats?.tweetWin === 1, 'the win counts as a Circle win in the profile');

await srv.end();
console.log(failed() ? `${failed()} FAILED` : 'all battle post checks passed');
process.exit(failed() ? 1 : 0);
