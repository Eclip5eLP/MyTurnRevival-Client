// Portraits that come with heroes and skins: owning a hero gives its standard portrait, owning a skin gives that skin's portrait
// (user decision 2026-11-28). A portrait belongs to a hero / skin through its picture: the hero's base portrait shows
// SglPic_CharM_Multiple_H<art>_S0_X0, a skin's portrait shows the skin item's own icon. Where several portraits share a picture
// (placeholder skins reuse the base art) the name decides: "<Hero> Portrait" for the base, "<...> Skin N Portrait" for skin N.
// Heroes without any portrait (NPC / unreleased heroes) get none.
import { table } from './cfg.ts';
import type { PlayerRecord } from './players.ts';
import { n } from './util.ts';

let map: Map<number, number> | null = null; // skin id (hero base = heroId * 10) -> portrait item id

function portraitMap(): Map<number, number> {
  if (map) return map;
  const items = table('Cfg_Item_Json');
  const lang = table('Cfg_Language_Json');
  const name = (itemId: number) => String(lang[String(items[itemId]?.itemName_language ?? '')]?.en ?? '');
  const icon = (itemId: number) => String(items[itemId]?.icon ?? '').split('|')[0];
  const byIcon = new Map<string, number[]>();
  for (const r of Object.values(table('Cfg_Portrait_Json'))) {
    const it = n(r.activeItem);
    if (!it) continue;
    byIcon.set(icon(it), [...(byIcon.get(icon(it)) ?? []), it]);
  }
  map = new Map();
  for (const s of Object.values(table('Cfg_HeroSkin_Json'))) {
    if (n(s.isActive) !== 1) continue;
    const id = n(s.id);
    const k = id % 10;
    // the base skin has no item: its art code (H044 for the Revenger 110046: not always the hero id) is in its model / art paths
    const art = /_(H\d{3})_S0/.exec(`${s.model ?? ''} ${s.uiem ?? ''}`)?.[1] ?? `H${String(n(s.heroId) - 110000).padStart(3, '0')}`;
    const pic = k === 0 ? `Assets/HotRes/SglPic/SglPic_CharM/SglPic_CharM_Multiple_${art}_S0_X0.png` : icon(n(s.itemId));
    let c = byIcon.get(pic) ?? [];
    if (c.length > 1) {
      const pick = c.filter((it) => (k ? new RegExp(`\\bSkin ${k}\\b`).test(name(it)) : !/\bSkin\b/.test(name(it))));
      if (pick.length) c = pick;
    }
    if (c.length) map.set(id, c[0]);
  }
  return map;
}

/** The portrait item of a hero's base skin (skinId = heroId * 10) or of a skin, if it has one. */
export const portraitOf = (skinId: number) => portraitMap().get(skinId) ?? 0;

/** Portrait items the player should own for their heroes and skins but doesn't (login catch-up). */
export function missingPortraits(p: PlayerRecord): number[] {
  const want = new Set<number>();
  for (const r of p.roles) {
    for (const s of new Set([r.rolecfgid * 10, ...(r.skins ?? [])])) {
      const it = portraitOf(s);
      if (it) want.add(it);
    }
  }
  return [...want].filter((it) => !p.items.some((i) => i.itemid === it && i.itemnum > 0));
}
