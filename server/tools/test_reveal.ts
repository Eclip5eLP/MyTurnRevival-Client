// PvP masking (live report 2026-12-05: every card the opponent played showed as Tear of Bonds). The opponent's hand reaches a
// player face down (MASK_CARD), and the client's RemoveCard ignores the card it carries: the played-card flip shows the hand's
// own card object. A card leaving the other hand is now revealed first with ReplaceCard (ty 3, same uid, the real card).
//   npx tsx tools/test_reveal.ts
const { maskFor } = await import('../src/battle.ts');
const checks: [string, boolean][] = [];
const card = (uid: string, cardid: number, ty: number) => ({ uid, cardid, ty, mp: 1, cellid: 'B_1', level: 1, revol: 0, states: [] });
const evs = [
  { type: 'CardGroupEvent', body: { teamid: 'B', skuid: '', cards: [card('skill9', 100110, 2)] } }, // B plays a card
  { type: 'CardGroupEvent', body: { teamid: 'B', skuid: '', cards: [card('skill10', 100120, 1)] } }, // B draws
  { type: 'CardGroupEvent', body: { teamid: 'A', skuid: '', cards: [card('skill3', 100130, 2)] } }, // A plays (own view)
] as any[];
const out = maskFor(evs, 'A') as any[];
const types = out.map((e) => `${e.body.teamid}:${e.body.cards.map((c: any) => `${c.cardid}/${c.ty}`).join(' ')}`);
checks.push([`stream for A: ${types.join(', ')}`, out.length === 4]);
checks.push(['the other side\'s played card is revealed (ty 3, real id) before its RemoveCard',
  out[0].body.cards[0].ty === 3 && out[0].body.cards[0].cardid === 100110 && out[0].body.cards[0].uid === 'skill9' && out[1].body.cards[0].ty === 2]);
checks.push(['the other side\'s draw stays face down', out[2].body.cards[0].cardid === 1000]);
checks.push(['the own play is untouched (no reveal)', out[3].body.cards[0].ty === 2 && out[3].body.cards[0].cardid === 100130]);
// Several cards leaving at once (exchanged starting cards, Thunder Fist's EX): the client's queue hangs on a ReplaceCard that is not
// the last card of its event, so every reveal is an event of its own (live report 2026-12-07: frozen battles).
const many = maskFor([{ type: 'CardGroupEvent', body: { teamid: 'B', skuid: 'x', cards: [card('skill1', 100110, 2), card('skill2', 100120, 2), card('skill3', 100130, 1)] } }] as any[], 'A') as any[];
checks.push(['several cards leaving: one reveal event each, then the group', many.length === 3 && many.slice(0, 2).every((e) => e.body.cards.length === 1 && e.body.cards[0].ty === 3)
  && many[2].body.cards.map((c: any) => `${c.cardid}/${c.ty}`).join(' ') === '100110/2 100120/2 1000/1']);
for (const [x, ok] of checks) console.log(ok ? 'ok  ' : 'FAIL', x);
process.exit(checks.every((c) => c[1]) ? 0 : 1);
