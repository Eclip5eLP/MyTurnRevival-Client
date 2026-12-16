//! Portraits that come with heroes and skins: owning a hero gives its standard portrait, owning a skin gives that skin's portrait.
use crate::cfg::{rows, table, rows_shared};
use crate::jx::*;
use serde_json::Value;
use std::cell::RefCell;
use std::collections::{HashMap, HashSet};

thread_local! { static MAP: RefCell<Option<HashMap<i64, i64>>> = RefCell::new(None); }

fn word_skin(name: &str, k: i64) -> bool {
    // /\bSkin N\b/
    let pat = format!("Skin {k}");
    let b = name.as_bytes();
    let mut from = 0;
    while let Some(i) = name[from..].find(&pat) {
        let s = from + i;
        let e = s + pat.len();
        let before_ok = s == 0 || !(b[s - 1].is_ascii_alphanumeric() || b[s - 1] == b'_');
        let after_ok = e >= b.len() || !(b[e].is_ascii_alphanumeric() || b[e] == b'_');
        if before_ok && after_ok { return true; }
        from = s + 1;
    }
    false
}
fn has_word_skin(name: &str) -> bool {
    let b = name.as_bytes();
    let mut from = 0;
    while let Some(i) = name[from..].find("Skin") {
        let s = from + i;
        let e = s + 4;
        let before_ok = s == 0 || !(b[s - 1].is_ascii_alphanumeric() || b[s - 1] == b'_');
        let after_ok = e >= b.len() || !(b[e].is_ascii_alphanumeric() || b[e] == b'_');
        if before_ok && after_ok { return true; }
        from = s + 1;
    }
    false
}

fn build() -> HashMap<i64, i64> {
    let items = table("Cfg_Item_Json");
    let lang = table("Cfg_Language_Json");
    let name = |item: i64| -> String { text(lang.g(&text(items.g(&item.to_string()).g("itemName_language"))).g("en")) };
    let icon = |item: i64| -> String { text(items.g(&item.to_string()).g("icon")).split('|').next().unwrap_or("").to_string() };
    let mut by_icon: HashMap<String, Vec<i64>> = HashMap::new();
    for r in rows_shared("Cfg_Portrait_Json") {
        let it = r.gi("activeItem");
        if it == 0 { continue; }
        by_icon.entry(icon(it)).or_default().push(it);
    }
    let mut map = HashMap::new();
    for s in rows_shared("Cfg_HeroSkin_Json") {
        if s.gi("isActive") != 1 { continue; }
        let id = s.gi("id");
        let k = id % 10;
        // the art code (H044 for the Revenger 110046: not always the hero id) is in its model / art paths
        let src = format!("{} {}", s.gt("model"), s.gt("uiem"));
        let art = find_art(&src).unwrap_or_else(|| format!("H{:03}", s.gi("heroId") - 110000));
        let pic = if k == 0 { format!("Assets/HotRes/SglPic/SglPic_CharM/SglPic_CharM_Multiple_{art}_S0_X0.png") } else { icon(s.gi("itemId")) };
        let mut c = by_icon.get(&pic).cloned().unwrap_or_default();
        if c.len() > 1 {
            let pick: Vec<i64> = c.iter().copied().filter(|it| if k != 0 { word_skin(&name(*it), k) } else { !has_word_skin(&name(*it)) }).collect();
            if !pick.is_empty() { c = pick; }
        }
        if let Some(first) = c.first() { map.insert(id, *first); }
    }
    map
}
/// /_(H\d{3})_S0/
fn find_art(s: &str) -> Option<String> {
    let b = s.as_bytes();
    for i in 0..b.len().saturating_sub(7) {
        if b[i] == b'_' && b[i + 1] == b'H' && b[i + 2..i + 5].iter().all(|c| c.is_ascii_digit()) && &s[i + 5..i + 8] == "_S0" {
            return Some(s[i + 1..i + 5].to_string());
        }
    }
    None
}

/// The portrait item of a hero's base skin (skinId = heroId * 10) or of a skin, if it has one.
pub fn portrait_of(skin_id: i64) -> i64 {
    MAP.with(|m| {
        let mut m = m.borrow_mut();
        if m.is_none() { *m = Some(build()); }
        m.as_ref().unwrap().get(&skin_id).copied().unwrap_or(0)
    })
}

/// Portrait items the player should own for their heroes and skins but doesn't (login catch-up).
pub fn missing_portraits(p: &Value) -> Vec<i64> {
    let mut want: Vec<i64> = vec![];
    let mut seen = HashSet::new();
    for r in p.ga("roles") {
        let mut ids: Vec<i64> = vec![r.gi("rolecfgid") * 10];
        for s in r.ga("skins") { ids.push(int(s)); }
        let mut local = HashSet::new();
        for s in ids {
            if !local.insert(s) { continue; }
            let it = portrait_of(s);
            if it != 0 && seen.insert(it) { want.push(it); }
        }
    }
    want.into_iter().filter(|it| !p.ga("items").iter().any(|i| i.gi("itemid") == *it && i.gi("itemnum") > 0)).collect()
}
