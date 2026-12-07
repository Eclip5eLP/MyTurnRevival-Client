// response1616 (Cfg_FunctionSwitch states, economy.ts functionSwitches): a push, the client never asks. Sent at login, and again as
// soon as a save changes it: a feature that unlocks during play (Draft at Chronicles chapter 5) used to stay locked until the next
// login (2026-12-07). The client refreshes its screens on every 1616 (PlayerController.RefreshUnlockFunc).
import { functionSwitches } from './economy.ts';
import { sessionOf, type Session } from './game.ts';
import { saveHooks, type PlayerRecord } from './players.ts';

const lastSent = new WeakMap<Session, string>();

/** Send the switches if this session has not got them like this yet. Saves before the login's own push send nothing. */
export function pushSwitches(p: PlayerRecord, s = sessionOf(p.userId), login = false) {
  if (!s || (!login && !lastSent.has(s))) return;
  const unlocks = functionSwitches(p);
  const key = JSON.stringify(unlocks);
  if (!login && lastSent.get(s) === key) return;
  lastSent.set(s, key);
  s.send(1616, { unlocks });
}
saveHooks.push((p) => pushSwitches(p));
