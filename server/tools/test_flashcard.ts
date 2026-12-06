// Card frames (1612 useFlashCard; live report 2026-12-06: "equipping card frames shows Unknown Error", 1000017). Battle-item
// frames name the item's card (Cfg_FlashCard cardId 109801), the player holds the bag item (120471, para1 109801): accepted with
// either id as the target and stored under the bag item. Hero and gear frames as before; a frame for a card not owned is refused.
//   npx tsx tools/test_flashcard.ts
const { useFlashCard } = await import('../src/collects.ts');
const mk = () => ({
  roles: [{ roleuid: 'r1', rolecfgid: 110007, rolelv: 1, skin: 0, skins: [] }],
  equips: [{ equipId: 109970, equipLv: 1 }],
  items: [{ itemid: 122007, itemnum: 1 }, { itemid: 122092, itemnum: 1 }, { itemid: 122148, itemnum: 1 }, { itemid: 120471, itemnum: 22 }],
}) as any;
const checks: [string, boolean][] = [];
let p = mk();
checks.push(['hero frame (110007, 122007)', useFlashCard(p, 110007, 122007, 1) && p.roles[0].flashCard === 122007]);
checks.push(['gear frame (109970, 122092)', useFlashCard(p, 109970, 122092, 2) && p.equips[0].flashCard === 122092]);
checks.push(['item frame by card id (109801, 122148) -> stored under 120471', useFlashCard(p, 109801, 122148, 3) && p.flashCards?.[120471] === 122148]);
p = mk();
checks.push(['item frame by bag item id (120471, 122148)', useFlashCard(p, 120471, 122148, 3) && p.flashCards?.[120471] === 122148]);
checks.push(['item frame off again (120471, 0)', useFlashCard(p, 120471, 0, 3) && p.flashCards?.[120471] === 0]);
p = mk(); p.items = p.items.filter((i: any) => i.itemid !== 120471);
checks.push(['item frame refused without the item', !useFlashCard(p, 109801, 122148, 3)]);
checks.push(['frame for another card refused (gear frame on a hero)', !useFlashCard(mk(), 110007, 122092, 1)]);
for (const [x, ok] of checks) console.log(ok ? 'ok  ' : 'FAIL', x);
process.exit(checks.every((c) => c[1]) ? 0 : 1);
