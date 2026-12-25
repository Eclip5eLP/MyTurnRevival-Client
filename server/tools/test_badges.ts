// Staff badge marks (names.ts): a badge set by id puts the invisible mark on the name, a typed name never keeps one.
import { shownName, cleanName, badgeOf, forgetBadge } from '../src/names.ts';
import type { PlayerRecord } from '../src/players.ts';

let fails = 0;
const check = (what: string, ok: boolean) => { console.log(`${ok ? 'ok  ' : 'FAIL'} ${what}`); if (!ok) fails++; };
const rec = (id: number, extra: Record<string, unknown>) => ({ userId: id, nickname: 'Alice', ...extra }) as unknown as PlayerRecord;
const MARK = '⁣';

check('no badge: name unchanged', shownName(9000001, 'Alice', rec(9000001, {})) === 'Alice');
forgetBadge(9000002);
check('moderator badge: name + mark + U+200C', shownName(9000002, 'Alice', rec(9000002, { badge: 'moderator' })) === `Alice${MARK}‌`);
forgetBadge(9000003);
check('tester badge', badgeOf(9000003, rec(9000003, { badge: 'tester' })) === 'tester');
forgetBadge(9000004);
check("'none' hides it", badgeOf(9000004, rec(9000004, { badge: 'none' })) === null);
check('typed marks are removed', cleanName(`Mod${MARK}‌​‮`) === 'Mod');
check('a normal name is kept', cleanName('名前 Name_1') === '名前 Name_1');
console.log(fails ? `${fails} FAILED` : 'ALL OK');
process.exit(fails ? 1 : 0);
