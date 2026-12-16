//! Card comments (hero / card detail page, "Comments" tab). Stored in <dataDir>/comments.json.
//!   4000 publish  4001 edit  4002 delete  4003 my comment  4004 like/unlike  4005 one page of comments, most liked first
use crate::admin::event;
use crate::cards::cards_of;
use crate::config::config;
use crate::game::{on, SendOpts};
use crate::jx::*;
use crate::names::shown_name;
use crate::players::{load_player, save_player};
use crate::tasks::{task_progress, TaskEvent};
use crate::util::*;
use serde_json::{json, Value};
use std::cell::RefCell;
use std::collections::HashMap;

const PAGE: usize = 20;
const MAX_LEN: usize = 200;
const MIN_GAP_MS: i64 = 10_000;

thread_local! {
    static STORE: RefCell<Option<Value>> = RefCell::new(None);
    static LAST_WRITE: RefCell<HashMap<i64, i64>> = RefCell::new(HashMap::new());
}
fn file() -> std::path::PathBuf { config().data_dir.join("comments.json") }
fn with_db<R>(f: impl FnOnce(&mut Value) -> R) -> R {
    STORE.with(|s| {
        let mut s = s.borrow_mut();
        if s.is_none() {
            *s = Some(std::fs::read_to_string(file()).ok().and_then(|t| serde_json::from_str::<Value>(&t).ok()).unwrap_or_else(|| json!({ "nextId": 1, "cards": {} })));
        }
        f(s.as_mut().unwrap())
    })
}
fn save() {
    let text = with_db(|d| d.to_string());
    let f = file();
    let tmp = format!("{}.tmp", f.display());
    if std::fs::write(&tmp, text).is_ok() { let _ = std::fs::rename(&tmp, &f); }
}
/// Profile > Career: likes on the player's card comments, and card-comment likes the player gave.
pub fn comment_stats_of(uid: i64) -> (i64, i64) {
    with_db(|d| {
        let (mut received, mut given) = (0, 0);
        if let Some(cards) = d.g("cards").as_object() {
            for list in cards.values() {
                for c in list.as_array().map(|a| a.as_slice()).unwrap_or(&[]) {
                    if c.gi("userId") == uid { received += c.ga("likes").iter().filter(|x| int(x) != uid).count() as i64; }
                    if c.ga("likes").iter().any(|x| int(x) == uid) { given += 1; }
                }
            }
        }
        (received, given)
    })
}
fn clean(v: &Value) -> String {
    let s: String = text(v).chars().map(|c| if (c as u32) <= 0x1f || c as u32 == 0x7f { ' ' } else { c }).collect();
    let t = s.trim();
    let mut out = String::new();
    let mut n = 0;
    for c in t.chars() { n += c.len_utf16(); if n > MAX_LEN { break; } out.push(c); }
    out
}

fn msg(c: &Value, card_id: i64, viewer: i64) -> Value {
    let p = load_player(c.gi("userId"));
    let (name, avatar, star) = match p { Some(mut p) => (shown_name(p.gi("userId"), &p.gt("nickname"), Some(&p)), p.gt("avatar"), cards_of(&mut p).g(&card_id.to_string()).gi("star")), None => (String::new(), String::new(), 0) };
    json!({ "commentId": c.g("commentId"), "name": name, "avatar": avatar, "star": star, "comment": c.g("comment"), "publishTime": c.g("publishTime"), "editTime": c.g("editTime"),
        "likes": c.ga("likes").len(), "isLike": c.ga("likes").iter().any(|x| int(x) == viewer) })
}
fn list_of(card_id: i64) -> Vec<Value> { with_db(|d| d.g("cards").g(&card_id.to_string()).as_array().cloned().unwrap_or_default()) }

pub fn list_comments(card_id: Option<i64>) -> Vec<Value> {
    with_db(|d| {
        let mut out = vec![];
        if let Some(cards) = d.g("cards").as_object() {
            for (id, list) in cards {
                if card_id.map(|c| c.to_string() != *id).unwrap_or(false) { continue; }
                for c in list.as_array().map(|a| a.as_slice()).unwrap_or(&[]) {
                    let mut c2 = c.clone();
                    c2.put("cardId", num(&Value::from(id.as_str())) as i64);
                    c2.put("likes", c.ga("likes").len());
                    out.push(c2);
                }
            }
        }
        out
    })
}
pub fn remove_comment(comment_id: i64) -> bool {
    let done = with_db(|d| {
        let Some(cards) = d.obj_mut("cards").as_object_mut() else { return false };
        for list in cards.values_mut() {
            if let Some(l) = list.as_array_mut() { if let Some(i) = l.iter().position(|c| c.gi("commentId") == comment_id) { l.remove(i); return true; } }
        }
        false
    });
    if done { save(); }
    done
}

pub fn register() {
    on(4005, |s, req, hdr| {
        let card_id = req.gi("cardId");
        let page = req.gi("pageIndex").max(0) as usize;
        let mut list = list_of(card_id);
        list.sort_by(|a, b| b.ga("likes").len().cmp(&a.ga("likes").len()).then(b.gi("publishTime").cmp(&a.gi("publishTime"))));
        let items: Vec<Value> = list.iter().skip(page * PAGE).take(PAGE).map(|c| msg(c, card_id, s.user_id.get())).collect();
        s.reply(4005, json!({ "cardId": card_id, "cardType": req.gi("cardType"), "pageIndex": page, "count": list.len(), "cardComments": items }), hdr);
    });
    on(4003, |s, req, hdr| {
        let card_id = req.gi("cardId");
        let uid = s.user_id.get();
        let mut body = json!({ "cardId": card_id });
        if let Some(mine) = list_of(card_id).iter().find(|c| c.gi("userId") == uid) { body.put("cardComment", msg(mine, card_id, uid)); }
        s.reply(4003, body, hdr);
    });
    for pid in [4000i64, 4001] {
        on(pid, move |s, req, hdr| {
            let uid = s.user_id.get();
            let card_id = req.gi("cardId");
            let text = clean(req.g("comment"));
            let t = now_ms();
            let fail = || s.send_with(pid, json!({ "cardId": card_id }), SendOpts::err(hdr, 1));
            if card_id == 0 || text.is_empty() || t - LAST_WRITE.with(|m| m.borrow().get(&uid).copied().unwrap_or(0)) < MIN_GAP_MS { return fail(); }
            let key = card_id.to_string();
            let (mine, created) = with_db(|d| {
                let id = d.gi("nextId");
                let list = d.obj_mut("cards").arr_mut(&key);
                if let Some(c) = list.iter_mut().find(|c| c.gi("userId") == uid) {
                    c.put("comment", text.as_str());
                    c.put("editTime", now_sec());
                    (c.clone(), false)
                } else {
                    let c = json!({ "commentId": id, "userId": uid, "comment": text, "publishTime": now_sec(), "editTime": 0, "likes": [] });
                    list.push(c.clone());
                    d.put("nextId", id + 1);
                    (c, true)
                }
            });
            if created {
                if let Some(mut p) = load_player(uid) { task_progress(&mut p, 20, 1, &TaskEvent::default()); save_player(&p); } // post N card comments
            }
            LAST_WRITE.with(|m| m.borrow_mut().insert(uid, t));
            save();
            event("comment", uid, json!({ "cardId": card_id, "commentId": mine.g("commentId"), "text": text }));
            s.reply(pid, json!({ "cardId": card_id, "cardComment": msg(&mine, card_id, uid) }), hdr);
        });
    }
    on(4002, |s, req, hdr| {
        let card_id = req.gi("cardId");
        let uid = s.user_id.get();
        let removed = with_db(|d| { let l = d.obj_mut("cards").arr_mut(&card_id.to_string()); match l.iter().position(|c| c.gi("userId") == uid) { Some(i) => { l.remove(i); true } None => false } });
        if removed { save(); }
        s.reply(4002, json!({ "cardId": card_id }), hdr);
    });
    on(4004, |s, req, hdr| {
        let uid = s.user_id.get();
        let card_id = req.gi("cardId");
        let comment_id = req.gi("commentId");
        let op = req.gb("operation");
        let found = with_db(|d| {
            let l = d.obj_mut("cards").arr_mut(&card_id.to_string());
            let c = l.iter_mut().find(|x| x.gi("commentId") == comment_id)?;
            let fresh = op && !c.ga("likes").iter().any(|x| int(x) == uid);
            let owner = c.gi("userId");
            let likes = c.arr_mut("likes");
            likes.retain(|u| int(u) != uid);
            if op { likes.push(json!(uid)); }
            Some((fresh, owner))
        });
        if let Some((fresh, owner)) = found {
            save();
            if fresh && owner != uid {
                if let Some(mut me) = load_player(uid) { task_progress(&mut me, 24, 1, &TaskEvent::default()); save_player(&me); } // "give N likes"
            }
        }
        s.send_with(4004, json!({ "cardId": card_id, "commentId": comment_id, "operation": op }), SendOpts { uid: Some(hdr.uid.clone()), errcode: if found.is_some() { 0 } else { 1 } });
    });
}
