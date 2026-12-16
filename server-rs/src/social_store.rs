//! Social data shared by friends / circle / follows: one JSON store per subject in <dataDir>/social/, written atomically.
use crate::config::config;
use crate::jx::*;
use serde_json::Value;
use std::cell::RefCell;
use std::collections::HashMap;
use std::rc::Rc;

thread_local! {
    static STORES: RefCell<HashMap<String, Rc<RefCell<Value>>>> = RefCell::new(HashMap::new());
    static LAST_USE: RefCell<HashMap<String, i64>> = RefCell::new(HashMap::new());
}

fn file_of(name: &str) -> std::path::PathBuf { config().data_dir.join("social").join(format!("{name}.json")) }

/// A lazily loaded JSON document (`{...init(), ...file}`); changes are kept until `save_store`.
pub fn store(name: &str, init: fn() -> Value) -> Rc<RefCell<Value>> {
    if let Some(s) = STORES.with(|m| m.borrow().get(name).cloned()) { return s; }
    let mut data = init();
    if let Some(Value::Object(file)) = std::fs::read_to_string(file_of(name)).ok().and_then(|t| serde_json::from_str::<Value>(&t).ok()).map(deep_js_order) {
        for (k, v) in file { data.put(&k, v); }
    }
    let rc = Rc::new(RefCell::new(data));
    STORES.with(|m| m.borrow_mut().insert(name.to_string(), rc.clone()));
    rc
}

fn write_store(name: &str) -> bool {
    let Some(s) = STORES.with(|m| m.borrow().get(name).cloned()) else { return true };
    let f = file_of(name);
    if let Some(d) = f.parent() { let _ = std::fs::create_dir_all(d); }
    let tmp = format!("{}.tmp", f.display());
    std::fs::write(&tmp, s.borrow().to_string()).is_ok() && std::fs::rename(&tmp, &f).is_ok()
}

// Coalesced: circle.json alone is MBs (a week of battles) and was rewritten at every battle end, post and like. Once the server runs
// `start_flusher`, changes within WRITE_DELAY_MS go out as one write; `flush_stores` writes at once (shutdown, tests). Without the flusher
// (unit tests) every save_store writes at once.
const WRITE_DELAY_MS: u64 = 500;
thread_local! {
    static PENDING: RefCell<std::collections::BTreeSet<String>> = RefCell::new(std::collections::BTreeSet::new());
    static FLUSHER: std::cell::Cell<bool> = const { std::cell::Cell::new(false) };
}
pub fn save_store(name: &str) {
    if FLUSHER.with(|f| f.get()) { PENDING.with(|p| p.borrow_mut().insert(name.to_string())); } else { write_store(name); }
}
/// Tests: coalesce the writes without the server's timer (flush_stores writes them).
#[cfg(test)]
pub fn coalesce_for_test() { FLUSHER.with(|f| f.set(true)); }
/// Write every store with unsaved changes now.
pub fn flush_stores() {
    let names: Vec<String> = PENDING.with(|p| std::mem::take(&mut *p.borrow_mut())).into_iter().collect();
    for n in names {
        if !write_store(&n) { crate::wwarn!("store write failed: {n}"); PENDING.with(|p| p.borrow_mut().insert(n)); } // kept: tried again with the next tick or at shutdown
    }
}
/// The server's timer for the coalesced writes, and the stop on SIGTERM / SIGINT (docker stop / deploy): write the pending stores and exit.
/// Player saves and battle records are written at once anyway.
pub fn start_flusher() {
    FLUSHER.with(|f| f.set(true));
    crate::util::spawn(async {
        let mut tick = tokio::time::interval(std::time::Duration::from_millis(WRITE_DELAY_MS));
        loop { tick.tick().await; flush_stores(); }
    });
    crate::util::spawn(async {
        #[cfg(unix)]
        {
            use tokio::signal::unix::{signal, SignalKind};
            if let (Ok(mut term), Ok(mut int)) = (signal(SignalKind::terminate()), signal(SignalKind::interrupt())) {
                tokio::select! { _ = term.recv() => {}, _ = int.recv() => {} }
            } else { return; }
        }
        #[cfg(not(unix))]
        { if tokio::signal::ctrl_c().await.is_err() { return; } }
        crate::winfo!("signal: saving and stopping");
        flush_stores();
        std::process::exit(0);
    });
}

/// Trim, drop control characters, cap the length (in UTF-16 units like JS). Empty = rejected by callers.
pub fn clean_text(s: &str, max: usize) -> String {
    let replaced: String = s.chars().map(|c| if (c as u32) <= 0x1f || c as u32 == 0x7f { ' ' } else { c }).collect();
    let t = replaced.trim();
    let mut out = String::new();
    let mut n = 0;
    for c in t.chars() { n += c.len_utf16(); if n > max { break; } out.push(c); }
    out
}
pub fn clean_value(v: &Value, max: usize) -> String { clean_text(&text(v), max) }

/// True when `key` was used less than `gap_ms` ago (and records the use otherwise).
pub fn too_soon(user_id: i64, key: &str, gap_ms: i64) -> bool {
    let k = format!("{user_id}:{key}");
    let t = crate::util::now_ms();
    LAST_USE.with(|m| {
        let mut m = m.borrow_mut();
        if t - m.get(&k).copied().unwrap_or(0) < gap_ms { return true; }
        m.insert(k, t);
        false
    })
}
