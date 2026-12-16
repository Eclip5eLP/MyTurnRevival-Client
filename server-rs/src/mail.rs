//! M4 mail (MailController 1801 read / 1802 take attachments / 1803 delete; push 1804 new mail while online).
//! Mail.status 1 unread / 2 read; attachmentStatus 1 not taken / 2 taken. Stored per player (`mails`).
use crate::awards::{grant, resolve_award, ItemGrant};
use crate::cfg::{row, table};
use crate::economy::economy;
use crate::game::{on, session_of, SendOpts};
use crate::jx::*;
use crate::players::{load_player, save_player};
use crate::util::now_sec;
use rand::Rng;
use serde_json::{json, Value};

const DAY: i64 = 86400;

/// The player's mails (expired ones dropped; the welcome mail is created once).
fn mails_of(p: &mut Value) -> &mut Vec<Value> {
    let now = now_sec();
    let kept: Vec<Value> = p.ga("mails").iter().filter(|m| m.gi("endDate") == 0 || m.gi("endDate") > now).cloned().collect();
    p.put("mails", Value::Array(kept));
    if !p.gb("welcomeMail") {
        p.put("welcomeMail", true);
        let cfg = row("Cfg_SystemMail_Json", 2);
        let text = |key: &str| text(row("Cfg_Language_Json", key).g("en")).replace('\u{a0}', " ");
        let title = { let t = text(&cfg.gt("mailTitle_language")); if t.is_empty() { "Welcome back!".to_string() } else { t } };
        let content = { let t = text(&cfg.gt("mailContent_language")); if t.is_empty() { "Welcome back to My Turn!".to_string() } else { t } };
        let eco = economy();
        let items: Vec<ItemGrant> = match eco.g("welcomeMail").g("items").as_array() {
            Some(a) => a.iter().map(|i| ItemGrant { item_id: i.gi("itemId"), num: i.gi("num") }).collect(),
            None => resolve_award(cfg.gi("awardId")),
        };
        send_mail(p, &title, &content, &items, 30 * DAY);
    }
    p.arr_mut("mails")
}

/// Put a mail into a player's box (caller saves).
pub fn send_mail(p: &mut Value, title: &str, content: &str, attachment: &[ItemGrant], ttl: i64) {
    let now = now_sec();
    let m = json!({ "mailID": format!("m{}{}", now, (rand::thread_rng().gen::<f64>() * 1e6).floor() as i64), "title": title, "content": content, "status": 1,
        "attachment": attachment.iter().map(|a| a.to_value()).collect::<Vec<_>>(), "attachmentStatus": if attachment.is_empty() { 0 } else { 1 },
        "createDate": now, "endDate": if ttl != 0 { now + ttl } else { 0 } });
    p.arr_mut("mails").insert(0, m.clone());
    // online: push it (response1804); otherwise the client only sees mail in Player.mails at its next login
    if let Some(s) = session_of(p.gi("userId")) { s.send(1804, json!({ "mail": [mail_msg(&m)] })); }
}
pub fn send_mail_default(p: &mut Value, title: &str, content: &str, attachment: &[ItemGrant]) { send_mail(p, title, content, attachment, 30 * DAY); }

fn mail_msg(m: &Value) -> Value {
    json!({ "mailID": m.g("mailID"), "title": m.g("title"), "content": m.g("content"), "status": m.g("status"),
        "attachment": m.ga("attachment").iter().map(|a| json!({ "itemid": a.g("itemId"), "itemnum": a.g("num") })).collect::<Vec<_>>(),
        "attachmentStatus": m.g("attachmentStatus"), "createDate": m.g("createDate"), "endDate": m.gi("endDate") * 1000 }) // int64 milliseconds
}

/// Player.mails
pub fn mails_msg(p: &mut Value) -> Vec<Value> { mails_of(p).iter().map(mail_msg).collect() }

pub fn register() {
    on(1801, |s, req, hdr| {
        let Some(mut p) = load_player(s.user_id.get()) else { return s.send_with(1801, json!({}), SendOpts::err(hdr, 1)) };
        let id = req.gs("mailID").to_string();
        let list = mails_of(&mut p);
        let Some(m) = list.iter_mut().find(|x| x.gs("mailID") == id) else { return s.send_with(1801, json!({}), SendOpts::err(hdr, 1)) };
        m.put("status", 2);
        let msg = mail_msg(m);
        save_player(&p);
        s.reply(1801, json!({ "mail": msg }), hdr);
    });
    on(1802, |s, req, hdr| {
        let anim = req.gi("animType");
        let fail = || s.send_with(1802, json!({ "awards": [], "magicDustAwards": [], "animType": anim }), SendOpts::err(hdr, 1));
        let Some(mut p) = load_player(s.user_id.get()) else { return fail() };
        let id = req.gs("mailID").to_string();
        let list = mails_of(&mut p);
        let Some(m) = list.iter_mut().find(|x| x.gs("mailID") == id && x.gi("attachmentStatus") == 1) else { return fail() };
        m.put("status", 2);
        m.put("attachmentStatus", 2);
        let att: Vec<ItemGrant> = m.ga("attachment").iter().map(ItemGrant::from_value).collect();
        let msg = mail_msg(m);
        let awards = grant(&mut p, &att);
        save_player(&p);
        s.reply(1802, json!({ "mail": msg, "awards": awards, "magicDustAwards": [], "animType": anim }), hdr);
    });
    on(1803, |s, req, hdr| {
        let Some(mut p) = load_player(s.user_id.get()) else { return s.send_with(1803, json!({}), SendOpts::err(hdr, 1)) };
        let id = req.gs("mailID").to_string();
        let list = mails_of(&mut p);
        let Some(i) = list.iter().position(|x| x.gs("mailID") == id) else { return s.send_with(1803, json!({}), SendOpts::err(hdr, 1)) };
        let m = list.remove(i);
        save_player(&p);
        s.reply(1803, json!({ "mail": mail_msg(&m) }), hdr);
    });
}
#[allow(dead_code)]
fn _u() { let _ = table("x"); }
