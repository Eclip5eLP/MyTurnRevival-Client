// M4 mail (MailController 1801 read / 1802 take attachments / 1803 delete; Player.mails at login; push 1804 new mail while online).
//   Mail.status 1 unread / 2 read; attachmentStatus 1 not taken / 2 taken (MailModel.EnumMailStatus / EnumAttachmentStatus).
//   Mails are stored per player (PlayerRecord.mails). sendMail() is the server-side way to give players something (events,
//   compensation, the welcome mail); attachments are Cfg_Item ids, granted through awards.ts.
//   Every account gets one welcome mail: Cfg_SystemMail 2 text ("Gifts for old friends"), attachments from economy.json
//   welcomeMail (its award 253 no longer exists in 2.1).
import { on, sessionOf } from './game.ts';
import { table } from './cfg.ts';
import { loadPlayer, savePlayer, type PlayerRecord } from './players.ts';
import { resolveAward, grant, type ItemGrant } from './awards.ts';
import { economy } from './economy.ts';
import { n } from './util.ts';

const DAY = 86400;

interface MailRecord {
  mailID: string;
  title: string;
  content: string;
  status: number;
  attachment: ItemGrant[];
  attachmentStatus: number;
  createDate: number;
  endDate: number;
}

function mailsOf(p: PlayerRecord): MailRecord[] {
  const r = p as PlayerRecord & { mails?: MailRecord[]; welcomeMail?: boolean };
  r.mails ??= [];
  const now = Math.floor(Date.now() / 1000);
  r.mails = r.mails.filter((m) => !m.endDate || m.endDate > now);
  if (!r.welcomeMail) {
    r.welcomeMail = true;
    const cfg = table('Cfg_SystemMail_Json')[2] ?? {};
    const text = (key: unknown) => String(table('Cfg_Language_Json')[String(key)]?.en ?? '').replace(/ /g, ' ');
    sendMail(p, text(cfg.mailTitle_language) || 'Welcome back!', text(cfg.mailContent_language) || 'Welcome back to My Turn!',
      economy().welcomeMail?.items ?? resolveAward(n(cfg.awardId)), 30 * DAY);
  }
  return r.mails;
}

/** Put a mail into a player's box (caller saves). */
export function sendMail(p: PlayerRecord, title: string, content: string, attachment: ItemGrant[] = [], ttl = 30 * DAY) {
  const r = p as PlayerRecord & { mails?: MailRecord[] };
  r.mails ??= [];
  const now = Math.floor(Date.now() / 1000);
  const m: MailRecord = { mailID: `m${now}${Math.floor(Math.random() * 1e6)}`, title, content, status: 1, attachment,
    attachmentStatus: attachment.length ? 1 : 0, createDate: now, endDate: ttl ? now + ttl : 0 };
  r.mails.unshift(m);
  // online: push it (response1804 = MailModel.ParseMails, which adds to the client's list, + the mail UI refresh "Rsp1804");
  // otherwise the client only sees mail in Player.mails at its next login
  sessionOf(p.userId)?.send(1804, { mail: [mailMsg(m)] });
}

const mailMsg = (m: MailRecord) => ({ mailID: m.mailID, title: m.title, content: m.content, status: m.status,
  attachment: m.attachment.map((a) => ({ itemid: a.itemId, itemnum: a.num })), attachmentStatus: m.attachmentStatus,
  createDate: m.createDate, endDate: m.endDate * 1000 }); // endDate is int64 milliseconds (seconds showed "Expired")

/** Player.mails */
export function mailsMsg(p: PlayerRecord) {
  return mailsOf(p).map(mailMsg);
}

export function registerMail() {
  on(1801, (s, req, hdr) => {
    const p = loadPlayer(s.userId);
    const m = p && mailsOf(p).find((x) => x.mailID === (req as { mailID?: string }).mailID);
    if (!p || !m) return s.send(1801, {}, { uid: hdr.uid, errcode: 1 });
    m.status = 2;
    savePlayer(p);
    s.send(1801, { mail: mailMsg(m) }, { uid: hdr.uid });
  });
  on(1802, (s, req, hdr) => {
    const r = req as { mailID?: string; animType?: number };
    const p = loadPlayer(s.userId);
    const m = p && mailsOf(p).find((x) => x.mailID === r.mailID);
    if (!p || !m || m.attachmentStatus !== 1) return s.send(1802, { awards: [], magicDustAwards: [], animType: n(r.animType) }, { uid: hdr.uid, errcode: 1 });
    m.status = 2;
    m.attachmentStatus = 2;
    const awards = grant(p, m.attachment);
    savePlayer(p);
    s.send(1802, { mail: mailMsg(m), awards, magicDustAwards: [], animType: n(r.animType) }, { uid: hdr.uid });
  });
  on(1803, (s, req, hdr) => {
    const p = loadPlayer(s.userId);
    const list = p ? mailsOf(p) : [];
    const i = list.findIndex((x) => x.mailID === (req as { mailID?: string }).mailID);
    if (!p || i < 0) return s.send(1803, {}, { uid: hdr.uid, errcode: 1 });
    const [m] = list.splice(i, 1);
    savePlayer(p);
    s.send(1803, { mail: mailMsg(m) }, { uid: hdr.uid });
  });
}
