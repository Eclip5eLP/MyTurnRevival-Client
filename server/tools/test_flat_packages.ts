// The client freezes when a show package starts inside another one that is not part of a card being played (engine.ts flatPackages);
// battles never send that.
import { flatPackages } from '../src/battle/engine.ts';
import { maskFor } from '../src/battle.ts';
const ev = (type: string, body: Record<string, unknown>) => ({ type, body });
const S = (uid: number, skillid: string) => ev('ShowPkgStartFragment', { uid, skillid });
const E = (uid: number, skillid: string) => ev('ShowPkgEndFragment', { uid, skillid });
const ids = (l: { type: string; body: Record<string, unknown> }[]) => l.map((x) => `${x.type.replace(/ShowPkg|Fragment|Event/g, '')}${x.body.uid ?? ''}`).join(' ');
let ok = true;
const check = (name: string, got: string, want: string) => { const c = got === want; ok &&= c; console.log(`${c ? 'ok  ' : 'FAIL'} ${name}: ${got}`); };
check('a choice\'s damage that sets off a gear', ids(flatPackages([S(1, 'a'), ev('AttributeEvent', {}), S(2, 'a'), ev('AttributeEvent', {}), E(2, 'a'), S(3, 'b'), E(3, 'b'), E(1, 'a'), S(4, 'a'), E(4, 'a')])),
  'Start1 Attribute Attribute End1 Start4 End4');
check('inside a played card packages stay', ids(flatPackages([ev('SkillStartFragment', { skuid: 'a' }), S(1, 'a'), S(2, 'a'), E(2, 'a'), E(1, 'a'), ev('SkillEndFragment', { skuid: 'a' }), S(3, 'a'), S(5, 'a'), E(5, 'a'), E(3, 'a')])),
  'SkillStart Start1 Start2 End2 End1 SkillEnd Start3 End3');
const show = (kind: number) => ev('ShowChooseCardEvent', { teamid: '1', ty: 1, kind, cards: [] });
check('choose: the other player sees kind 2 as played, the chooser keeps ty 1', [maskFor([show(2)], '2')[0].body.ty, maskFor([show(1)], '2')[0].body.ty, maskFor([show(2)], '1')[0].body.ty, maskFor([show(2)], '2', true)[0].body.ty].join(), '2,1,1,2');
process.exit(ok ? 0 : 1);
