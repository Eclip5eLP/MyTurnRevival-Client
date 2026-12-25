// Custom lobbies: seats and matches, the owner's tools, codes, the Circle post, disconnects, a server restart.
//   npx tsx tools/test_lobbies.ts   (own server, ~1 min)
import { Server, Player, check, failed, sleep, type Frame } from './test_client.ts';

const srv = new Server(12110, { MT_LOBBY_AWAY_SECS: '6' });
await srv.start();
const names = ['Ann', 'Ben', 'Cid', 'Dee'];
const [A, B, C, D] = await Promise.all(names.map((x) => new Player(srv, x).login()));
const err = async (p: Player, cmd: number, body: Record<string, unknown> = {}) => (await p.req(cmd, body)).body.err as string;
const lobby = async (p: Player) => { const l = (await p.req(9160, {})).body.lobby; return l?.code ? l : null; };
const seats = (l: any) => l.tables.map((t: any) => [t.a, t.b, t.state].join()).join(' '); // eslint-disable-line
const free = '0,0,0';
const status = (n: number) => (f: Frame) => f.body.status === n;

// ---- open, codes, members
check(await lobby(A) === null, 'no lobby at first');
check(await err(A, 9161, { name: '  ', mode: 3 }) === 'no_name' && await err(A, 9161, { name: 'x', mode: 11 }) === 'gone', 'no name / a draft mode are refused');
check(await err(A, 9161, { name: 'What the fuck club', mode: 3, open: 0 }) === '', 'A opens a lobby');
let l = await lobby(A);
check(l.name === 'What the **** club' && /^\d{6}$/.test(l.code) && l.tables.length === 6 && l.players[0].owner === 1, `name filtered, code ${l.code}, 6 tables, A owns it`);
const code = l.code;
check(await err(B, 9162, { code: '1' }) === 'wrong_code' && await err(B, 9162, { code }) === '' && await err(C, 9162, { code }) === '', 'B and C join by code');
check((await A.wait(9168, (f) => f.body.lobby?.players.length === 3)).body.lobby.players[2].name === 'Cid', 'A sees them come in');
check(await err(B, 9161, { name: 'x', mode: 3 }) === 'in_lobby', 'one lobby per player');
for (let i = 0; i < 10; i++) await err(D, 9162, { code: '1' });
check(await err(D, 9162, { code }) === 'slow', 'after 10 wrong codes: wait');

// ---- the Circle post
check(await err(B, 9167, { on: 1 }) === 'code_only', 'a code-only lobby cannot be shared');
check(await err(B, 9166, { action: 4 }) === 'not_owner' && await err(A, 9166, { action: 4 }) === '', 'only the owner opens it');
check(await err(B, 9167, { on: 1 }) === '' && await err(C, 9167, { on: 1 }) === 'shared', 'B shares it, once');
const card = async () => (await D.feed()).find((t) => t.battleMsgs?.battleType >= 100);
let c = await card();
check(c?.content === l.name && c.battleMsgs.battleType === 103 && c.battleMsgs.tvid === '3/16', `the post shows name, mode, players (${c?.battleMsgs?.tvid})`);
check(await err(D, 9162, { postId: c!.tweetId }) === '', 'D joins from the post');
check((await card())?.battleMsgs.tvid === '4/16', 'the post counts D');
check((await D.req(1951, { tweetId: c!.tweetId })).err !== 0, 'a lobby post cannot be accepted like a battle post');
check(await err(A, 9166, { action: 5 }) === '' && !(await card()), 'code only: the post is gone');
await A.req(9166, { action: 4 });
await sleep(100);

// ---- chat
check(await err(C, 9165, { text: 'hello shit' }) === '', 'C writes');
check((await A.wait(9169, (f) => f.body.line.kind === 0)).body.line.text === 'hello ****', 'A reads it, filtered');
check(await err(C, 9165, { text: 'again' }) === 'slow', 'one line per second');

// ---- tables
check(await err(A, 9164, { table: 1, seat: 1 }) === '' && await err(B, 9164, { table: 1, seat: 1 }) === 'taken', 'A sits down; the seat is taken');
await A.req(9164, { table: 2, seat: 2 });
check(seats(await lobby(A)).startsWith(`${free} 0,${A.uid},0`), 'A moves to another table');
await A.req(9164, { table: 2, seat: 2 });
check(!seats(await lobby(A)).includes(String(A.uid)), 'the same seat again: A stands up');
await A.req(9164, { table: 1, seat: 1 });
A.send(1443, { itype: 1, battleType: 5 });
await sleep(150);
check(!seats(await lobby(B)).includes(String(A.uid)), 'looking for a match frees the seat');
A.send(1443, { itype: 2, battleType: 5 });
await A.req(9164, { table: 1, seat: 1 });
await B.req(9164, { table: 1, seat: 2 });
await Promise.all([A, B].map((p) => p.wait(1913, status(7))));
check(seats(await lobby(C)).startsWith(`${A.uid},${B.uid},1`), 'two at a table: both choose a deck');
check(await err(C, 9164, { table: 1, seat: 1 }) === 'taken' && await err(A, 9164, { table: 0 }) === 'playing', 'the table is closed meanwhile');
B.send(1912, { friendID: A.uid, status: 2 });
await A.wait(1913, status(4));
await sleep(100);
check(seats(await lobby(C)).startsWith(`${A.uid},0,0`), 'B backs out: B stands, A still sits');
await B.req(9164, { table: 1, seat: 2 });
await Promise.all([A, B].map((p) => p.wait(1913, status(7))));
await Promise.all([A.deck(), B.deck()]);
const start = await A.wait(1111);
await sleep(300);
check(start.body.battleType === 3 && seats(await lobby(C)).startsWith(`${A.uid},${B.uid},2`), 'the battle starts, the table shows it');
check(await err(A, 9163) === 'playing', 'no leaving during the battle');
C.send(1130, { lookuserid: A.uid, ty: 1 });
check((await C.wait(1111)).body.reconnect === 3, 'C watches the table');
C.send(1130, { lookuserid: A.uid, ty: 2 });

// ---- a server restart in the middle: the lobby and the battle go on
await sleep(800); // the store writes within 500 ms; on Windows a stop is a kill
await srv.stop();
await srv.start();
await Promise.all([A, B, C, D].map((p) => p.login()));
check((await C.wait(9160)).body.lobby.code === code, 'the login brings the lobby');
l = await lobby(C);
check(l?.code === code && l.players.length === 4 && seats(l).startsWith(`${A.uid},${B.uid},2`), 'after a restart: the same lobby, the table still plays');
await Promise.all([A, B].map((p) => p.wait(1111)));
A.send(1113, { op: 1 });
await B.wait(1920, () => true, 12000);
check(seats(await lobby(C)).startsWith(free), 'the battle is over: both stand in the lobby');

// ---- the owner's tools, leaving
check(await err(A, 9166, { action: 3, name: 'Duels', mode: 10 }) === '' && (await lobby(B)).mode === 10, 'name and mode changed');
check(await err(A, 9166, { action: 1, userId: D.uid }) === '' && (await D.wait(9168, (f) => f.body.reason === 'removed')) && await err(D, 9162, { code }) === 'banned', 'D is removed and cannot come back');
check(await err(A, 9166, { action: 2, userId: C.uid }) === '' && (await lobby(B)).players.find((x: any) => x.owner).userId === C.uid, 'C owns it now'); // eslint-disable-line
await err(C, 9163);
check((await lobby(B)).players[0].owner === 1 && (await lobby(B)).players[0].userId === A.uid, 'C leaves: the longest member owns it');
await A.req(9167, { on: 1 });
check(!!(await card()), 'shared again');
await B.req(9164, { table: 3, seat: 1 });
A.logout();
await sleep(1000);
check((await lobby(B)).players.length === 2, 'a short disconnect keeps A in');
check(!!(await B.wait(9168, (f) => f.body.lobby?.players.length === 1, 18000)) && (await lobby(B)).players[0].owner === 1, 'A stays away: removed, B owns it');
await err(B, 9163);
check(await lobby(B) === null && !(await card()) && await err(C, 9162, { code }) === 'wrong_code', 'the last one leaves: lobby, post and code are gone');

// ---- 16 players
await sleep(3000);
await err(B, 9161, { name: 'Full', mode: 3, open: 1 });
const full = (await lobby(B)).code;
const crowd = await Promise.all(Array.from({ length: 16 }, (_, i) => new Player(srv, `P${i}`).login()));
const res = await Promise.all(crowd.map((p) => err(p, 9162, { code: full })));
check(res.filter((r) => r === '').length === 15 && res.filter((r) => r === 'full').length === 1, '16 players at most');

await srv.end();
console.log(failed() ? `${failed()} FAILED` : 'all lobby checks passed');
process.exit(failed() ? 1 : 0);
