// Welcome-back gift (UIBackAwardLayer): a player away for Cfg_GlobalConfig returnLoginDays days gets the returnLoginReward award
// (100 Crystals), claimable for returnLoginRewardValidDays days. Account.comebackAwardTime = when the offer runs out (0 = none);
// the lobby shows the letter and a countdown icon while it lies ahead. request2510 {} takes it -> response2510 {awards}.
import { on } from './game.ts';
import { globalStr } from './cfg.ts';
import { loadPlayer, savePlayer, type PlayerRecord } from './players.ts';
import { resolveAward, grant } from './awards.ts';
import { nowSec } from './util.ts';

type Comeback = PlayerRecord & { comeback?: { until: number; claimed: boolean } };

/** Called at login before lastLoginDate moves on: a long absence opens the offer. */
export function checkComeback(p: PlayerRecord, prevDate: string, today: string) {
  if (!prevDate) return;
  const days = (Date.parse(today) - Date.parse(prevDate)) / 86400_000;
  if (days >= (Number(globalStr('returnLoginDays')) || 30)) {
    (p as Comeback).comeback = { until: nowSec() + (Number(globalStr('returnLoginRewardValidDays')) || 7) * 86400, claimed: false };
  }
}

/** Account.comebackAwardTime. */
export function comebackTime(p: PlayerRecord): number {
  const c = (p as Comeback).comeback;
  return c && !c.claimed && c.until > nowSec() ? c.until : 0;
}

export function registerComeback() {
  on(2510, (s, _req, hdr) => {
    const p = loadPlayer(s.userId) as Comeback | null;
    if (!p || !comebackTime(p)) return s.send(2510, { awards: [] }, { uid: hdr.uid, errcode: 1 });
    p.comeback!.claimed = true;
    const awards = grant(p, resolveAward(Number(globalStr('returnLoginReward')) || 200));
    savePlayer(p);
    s.send(2510, { awards }, { uid: hdr.uid });
  });
}
