// Staff badges next to player names, without a client (APK) change.
// The server decides by account id whether a player wears a badge and appends an invisible mark to that player's name in
// everything it sends (MARK + one role character, all zero-width). content/lua/StaffBadge.lua finds Texts with the mark,
// removes it and switches on the name label's own Official icon (UI_Common_PlayerName_Prefab/OfficialIcon), tinted per role.
// A name a player picks never keeps these characters (cleanName), so the mark can only come from here.
//
// Which badge (badgeOf): PlayerRecord.badge set on the admin page ('none' hides it), else the game staff role of the linked
// Penumbra account (owner/admin -> developer, moderator -> moderator).
import { loadPlayer, type PlayerRecord } from './players.ts';

export const BADGES = ['developer', 'moderator', 'tester', 'official'] as const;
export type Badge = (typeof BADGES)[number];
const MARK = '⁣'; // INVISIBLE SEPARATOR
const ROLE_CHAR: Record<Badge, string> = { developer: '​', moderator: '‌', tester: '‍', official: '⁠' };
const INVISIBLE = /[​-‏‪-‮⁠-⁯﻿]/g;

/** A name as a player typed it, without zero-width / direction characters (they could fake a badge mark). */
export function cleanName(s: string): string {
  return s.replace(INVISIBLE, '');
}

let staffBadge: (userId: number) => Badge | null = () => null;
/** admin.ts registers the staff lookup (staff roles live there). */
export function setStaffBadgeLookup(f: (userId: number) => Badge | null) {
  staffBadge = f;
  cache.clear();
}

const cache = new Map<number, { b: Badge | null; until: number }>();
export function badgeOf(userId: number, rec?: PlayerRecord | null): Badge | null {
  const c = cache.get(userId);
  if (c && c.until > Date.now()) return c.b;
  const p = rec ?? loadPlayer(userId);
  const own = (p as (PlayerRecord & { badge?: string }) | null);
  let b: Badge | null = null;
  if (own?.badge === 'none') b = null;
  else if (own?.badge && (BADGES as readonly string[]).includes(own.badge)) b = own.badge as Badge;
  else b = staffBadge(userId);
  cache.set(userId, { b, until: Date.now() + 30_000 });
  return b;
}
export function forgetBadge(userId: number) {
  cache.delete(userId);
}

/** The name as the client should show it: the stored name plus the badge mark, if any. */
export function shownName(userId: number, nickname: string | undefined, rec?: PlayerRecord | null): string {
  const name = nickname ?? '';
  if (!name || !userId) return name;
  const b = badgeOf(userId, rec);
  return b ? name + MARK + ROLE_CHAR[b] : name;
}
