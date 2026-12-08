// M4 daily sign-in (Cfg_SignInReward; Base.signData at login, request2505 to claim; behind signInAwardSwitch).
//   Sections 1 and 2 are the first two weeks (7 days each, once); section 3 "Daily Check-in" (content/cfg_patches) then repeats. One claim per calendar day (UTC); the next claim is the next
//   day of the section, without needing consecutive days. SignStats = {signId (today's / next row), isSign (claimed today), section}.
import { on } from './game.ts';
import { battleEndHooks } from './battle.ts';
import { root } from './proto.ts';
import { table } from './cfg.ts';
import { loadPlayer, savePlayer, type PlayerRecord } from './players.ts';
import { resolveAward, selectOption, grant, choiceSelectId } from './awards.ts';
import { commonActivities, claimEventTask, isCommonEvent } from './events.ts';
import { magicLimbecMsg, claimGlowspar, GLOWSPAR_EVENT, GLOWSPAR_TASK } from './glowspar.ts';
import { log } from './log.ts';

const n = (v: unknown) => Number(v) || 0;
const today = () => new Date().toISOString().slice(0, 10);

const LAST_SECTION = 3;

interface SignState {
  section: number;
  day: number; // days claimed in the section
  last: string; // date of the last claim
}

function stateOf(p: PlayerRecord): SignState {
  const r = p as PlayerRecord & { signIn?: SignState };
  r.signIn ??= { section: 1, day: 0, last: '' };
  return r.signIn;
}

const rows = (section: number) => Object.values(table('Cfg_SignInReward_Json')).filter((r) => n(r.section) === section)
  .sort((a, b) => n(a.signInDays) - n(b.signInDays));

/** The row to claim next (or the one claimed today). */
function current(p: PlayerRecord) {
  const st = stateOf(p);
  const signed = st.last === today();
  let section = st.section;
  let day = signed ? st.day : st.day + 1;
  if (!signed && day > rows(section).length) {
    section = Math.min(section + 1, LAST_SECTION); // the next week; the last one starts over
    day = 1;
  }
  return { row: rows(section)[day - 1], section, day, signed };
}

/**
 * One-time repair (login): sign-in days that gave the unopenable choice box itself (claims before the pick fix). When the last
 * claimed day's reward was that box and the player still has it, the box is taken back and the day can be claimed again (the
 * client then shows the picker). Older boxes are left alone (none on the live server).
 */
export function repairSignInBoxes(p: PlayerRecord) {
  const r = p as PlayerRecord & { signInBoxRepair?: number };
  if (r.signInBoxRepair) return;
  r.signInBoxRepair = 1;
  const st = stateOf(p);
  const row = rows(st.section)[st.day - 1];
  if (!row) return;
  const box = resolveAward(n(row.award)).find((g) => choiceSelectId(g.itemId));
  const held = box && p.items.find((i) => i.itemid === box.itemId && i.itemnum >= box.num);
  if (!box || !held) return;
  held.itemnum -= box.num;
  p.items = p.items.filter((i) => i.itemnum > 0);
  Object.assign(st, { day: st.day - 1, last: '' });
  log.info(`user ${p.userId}: sign-in day ${st.day + 1} gave choice box ${box.itemId}; taken back, the day can be claimed again`);
}

/** Base.signData */
export function signDataMsg(p: PlayerRecord) {
  const c = current(p);
  return { signId: n(c.row?.id), isSign: c.signed, section: c.section };
}

/** response2506 {activitys: eventId -> Any}. Keys are Cfg_EventConfig ids (ActivityModel.CreateActivityItem): event 1 "Daily
 *  Greeting" (eventType 1) is the sign-in, SignStats -> ParseSignActivity; event 2 Glowspar Extraction = MagicLimbec (glowspar.ts).
 *  The lobby banner (UIActivityTaskShow) is built only from this response, so it is also pushed at login. */
export function activitiesMsg(p: PlayerRecord) {
  const any = (type: string, body: Record<string, unknown>) => {
    const t = root.lookupType(`Protocol.${type}`);
    return { type_url: `type.googleapis.com/Protocol.${type}`, value: t.encode(t.fromObject(body)).finish() };
  };
  const common = Object.fromEntries(Object.entries(commonActivities(p)).map(([id, body]) => [id, any('CommonActivity', body)]));
  return { activitys: { ...common, 1: any('SignStats', signDataMsg(p)), [GLOWSPAR_EVENT]: any('MagicLimbec', magicLimbecMsg(p)) } };
}

/** When each player's last battle ended (see the 2506 handler). */
const battleEndedAt = new Map<number, number>();

export function registerSignIn() {
  battleEndHooks.push((info) => { for (const t of info.teams) battleEndedAt.set(t.userId, Date.now()); });
  // request2506 (UIMainActiveDialog on enter): the open activities.
  on(2506, (s, _req, hdr) => {
    const p = loadPlayer(s.userId);
    const msg = p ? activitiesMsg(p) : { activitys: {} };
    // Back from an event battle the client reopens the Events screen and asks at once; an answer that arrives before the
    // screen's page list is set up throws in the client (ActiveTaskController.OnRsp2506 -> ScrollPageAnimation.Refresh ->
    // LoopListView.SetListItemCount, NullReferenceException) and the screen stays empty. Right after a battle, answer a bit later.
    const recent = Date.now() - (battleEndedAt.get(s.userId) ?? 0) < 60_000;
    const send = () => s.send(2506, msg, { uid: hdr.uid, errcode: p ? 0 : 1 });
    if (recent) setTimeout(send, 600); else send();
    if (p) savePlayer(p);
  });
  // request2505 {signId, itemId}: claim today's reward (itemId = the pick for a choice reward).
  on(2505, (s, req, hdr) => {
    const r = req as { signId?: number; itemId?: number };
    const p = loadPlayer(s.userId);
    const awards = p ? claim(p, n(r.signId), n(r.itemId)) : null;
    if (!p || !awards) return s.send(2505, { signData: p ? signDataMsg(p) : {}, awards: [] }, { uid: hdr.uid, errcode: 1 });
    s.send(2505, { signData: signDataMsg(p), awards, magicItemId: 0, showAwards: [] }, { uid: hdr.uid });
  });
  // request2507 {activityId, taskId, selectId}: what the Daily Greeting page (UISignItem.OnClickAward, taskId 0) sends. OnRsp2507
  // only works for task activities: it looks the task up in the activity's task list (ActivityModel.GetActivityTaskAwardId /
  // ParseActivityAwardState), which the sign-in activity does not have -> NullReferenceException. So the sign-in claim is answered
  // with a response2505 push (OnRsp2505: ShowSignAward + sign data refresh) and a fresh 2506 for the page and lobby banner.
  on(2507, (s, req, hdr) => {
    const r = req as { activityId?: number; taskId?: number; selectId?: number };
    const p = loadPlayer(s.userId);
    if (p && n(r.activityId) === GLOWSPAR_EVENT) {
      // Glowspar's daily claim is a real task activity: OnRsp2507 finds task 306002 and marks it claimed.
      const awards = claimGlowspar(p);
      if (!awards) return s.send(2507, { activityId: GLOWSPAR_EVENT, taskId: GLOWSPAR_TASK }, { uid: hdr.uid, errcode: 1 });
      savePlayer(p);
      s.send(2507, { activityId: GLOWSPAR_EVENT, taskId: GLOWSPAR_TASK, awardsResult: { awards } }, { uid: hdr.uid });
      return s.send(2506, activitiesMsg(p));
    }
    if (p && isCommonEvent(n(r.activityId))) {
      const awards = claimEventTask(p, n(r.activityId), n(r.taskId), n(r.selectId));
      if (!awards) return s.send(2507, { activityId: n(r.activityId), taskId: n(r.taskId) }, { uid: hdr.uid, errcode: 1 });
      savePlayer(p);
      s.send(2507, { activityId: n(r.activityId), taskId: n(r.taskId), awardsResult: { awards } }, { uid: hdr.uid });
      return s.send(2506, activitiesMsg(p));
    }
    if (!p || n(r.activityId) !== 1) return s.send(2507, { activityId: n(r.activityId), taskId: n(r.taskId) }, { uid: hdr.uid, errcode: 1 });
    if (current(p).signed) return s.send(2506, activitiesMsg(p)); // a second tap on a slow connection: no error
    const awards = claim(p, 0, n(r.selectId));
    s.send(2505, { signData: signDataMsg(p), awards: awards ?? [], magicItemId: 0, showAwards: [] }, { errcode: awards ? 0 : 1 });
    s.send(2506, activitiesMsg(p));
  });
}

/**
 * Claim today's sign-in row; null when already claimed (or signId is not today's). A day whose reward is a choice box (week 1
 * days 2 and 7) opens the client's picker (UISignItem.OnClickOptionalItem) and the claim carries the picked option as itemId:
 * the box is replaced by the picked hero. The box itself can't be opened anywhere, so a claim without a valid pick is refused.
 */
export function claim(p: PlayerRecord, signId: number, pickId: number) {
  const c = current(p);
  if (!c.row || c.signed || (signId && signId !== n(c.row.id))) return null;
  let items = resolveAward(n(c.row.award));
  const box = items.find((g) => choiceSelectId(g.itemId));
  if (box) {
    const pick = selectOption(choiceSelectId(box.itemId), pickId, p);
    if (!pick) return null;
    items = items.filter((g) => g !== box).concat({ itemId: pick.itemId, num: pick.num * box.num });
  } else {
    const pick = pickId ? selectOption(n(c.row.award), pickId) : null;
    if (pick) items.push(pick);
  }
  Object.assign(stateOf(p), { section: c.section, day: c.day, last: today() });
  const awards = grant(p, items);
  savePlayer(p);
  return awards;
}
