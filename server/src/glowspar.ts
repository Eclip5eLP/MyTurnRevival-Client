// Glowspar Extraction (Cfg_EventConfig event 2, MagicLimbec; originally a $2.99 / 30-day subscription, Cfg_Recharge 12).
// Revival rule (user decision 2026-11-26): earned, never bought. It is the Limited reward of Season Pass level
// economy.glowspar.passLevel (20 as the pass shows it; Cfg_ActiveReward activeLv 21, award 9900001 = 1x item 129901 + 50 Crystals):
// granting the item (awards.ts) adds `days` days. While active:
//   - the daily claim (task 306002, award 7 = 20 crystals) on the event page, request2507 {activityId 2, taskId 306002};
//   - Madust (itemType 20) costs distillerMagicDustDiscount % in the Card Shop (client: Account.subExpires in ms, shop.ts).
// The buy button stays off: crystalExtractPurchaseSwitch 0 (economy.json functionSwitches) and pay.ts refuses recharge 12.
import { economy } from './economy.ts';
import { resolveAward, grant } from './awards.ts';
import type { PlayerRecord } from './players.ts';

export const GLOWSPAR_EVENT = 2;
/** Cfg_Item 129901 (content/cfg_patches): Glowspar Extraction as a reward; awards.ts grant() turns it into days. */
export const GLOWSPAR_ITEM = 129901;
export const GLOWSPAR_TASK = 306002;
const DAY = 86_400_000;
const nextMidnight = () => Math.floor(new Date().setUTCHours(24, 0, 0, 0) / 1000);
const today = () => new Date().toISOString().slice(0, 10);
const monthKey = (d = new Date()) => `${d.getUTCFullYear()}${String(d.getUTCMonth() + 1).padStart(2, '0')}`;

interface GlowsparState {
  expires: number; // ms
  granted: string[]; // season keys (YYYYMM) already rewarded
  lastClaim: string; // date of the last daily claim
}
function stateOf(p: PlayerRecord): GlowsparState {
  const r = p as PlayerRecord & { glowspar?: GlowsparState };
  r.glowspar ??= { expires: 0, granted: [], lastClaim: '' };
  return r.glowspar;
}

export const glowsparActive = (p: PlayerRecord) => stateOf(p).expires > Date.now();
/** Account.subExpires (ms): the client's "Glowspar active" check (Madust discount). */
export const glowsparExpires = (p: PlayerRecord) => stateOf(p).expires;

/** One Glowspar Extraction (item GLOWSPAR_ITEM granted, awards.ts): `days` more days, up to maxDays. */
export function grantGlowspar(p: PlayerRecord) {
  const cfg = economy().glowspar;
  if (!cfg?.days) return;
  const st = stateOf(p);
  st.granted.push(monthKey());
  const now = Date.now();
  st.expires = Math.min(Math.max(now, st.expires) + cfg.days * DAY, now + (cfg.maxDays || 180) * DAY);
}

/** Protocol.MagicLimbec for response2506. Task state = AwardState (-1 running, 0 can claim, 1 claimed). */
export function magicLimbecMsg(p: PlayerRecord) {
  const st = stateOf(p);
  const active = glowsparActive(p);
  const claimed = st.lastClaim === today();
  return {
    isTrial: false, isSubscribe: active, subExpires: String(st.expires), autoResume: '0',
    // time: when the claim comes back (next UTC midnight, s), shown as "Under CD... reset after {0} hour(s) {1}min(s)".
    tasks: [{ taskId: GLOWSPAR_TASK, finishNum: active ? 1 : 0, state: claimed ? 1 : active ? 0 : -1, time: nextMidnight(),
      taskState: active }],
  };
}

/** The daily claim; null when not active, [] when already claimed today: a second tap before the answer arrives (the client does not
 *  block the button; slow connections) sends it twice, and an error answer showed "Unknown error" over the reward. */
export function claimGlowspar(p: PlayerRecord) {
  const st = stateOf(p);
  if (!glowsparActive(p)) return null;
  if (st.lastClaim === today()) return [];
  st.lastClaim = today();
  return grant(p, resolveAward(7));
}
