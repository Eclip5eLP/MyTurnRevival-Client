//! Read-only access to the game config tables (base 2.1 client tables + content/cfg_patches merged on top, like cdn/build.py).
use crate::config::config;
use crate::jx::*;
use serde_json::Value;
use std::cell::RefCell;
use std::collections::HashMap;
use std::path::PathBuf;
use std::rc::Rc;

pub type Table = Rc<Value>; // an object: row id -> row

thread_local! {
    static CACHE: RefCell<HashMap<String, Table>> = RefCell::new(HashMap::new());
    static OVERRIDES: RefCell<HashMap<String, Obj>> = RefCell::new(HashMap::new());
    static EMPTY: Table = Rc::new(Value::Object(Obj::new()));
    static ROWS: RefCell<HashMap<(String, String), Rc<Value>>> = RefCell::new(HashMap::new());
    static NULLROW: Rc<Value> = Rc::new(Value::Null);
}

pub fn base_dir() -> PathBuf {
    std::env::var("MT_CFG_DIR").map(PathBuf::from).unwrap_or_else(|_| config().repo_root.join("build/extracted/2.1/cfg/TextAsset"))
}
fn patch_dir() -> PathBuf { config().content_dir.join("cfg_patches") }

fn read_json(p: &std::path::Path) -> Option<Value> { std::fs::read_to_string(p).ok().and_then(|t| serde_json::from_str(&t).ok()) }

/// Replace rows of a table at runtime; the next `table()` call sees them.
pub fn set_override(name: &str, rows: Obj) {
    OVERRIDES.with(|o| o.borrow_mut().insert(name.to_string(), rows));
    CACHE.with(|c| c.borrow_mut().remove(name));
    ROWLISTS.with(|c| c.borrow_mut().remove(name));
    ROWS.with(|r| r.borrow_mut().retain(|k, _| k.0 != name));
}

/// The unpatched 2.1 table.
pub fn base_table(name: &str) -> Value { read_json(&base_dir().join(name)).unwrap_or(Value::Object(Obj::new())) }

pub fn table(name: &str) -> Table {
    if let Some(t) = CACHE.with(|c| c.borrow().get(name).cloned()) { return t; }
    let mut t: Obj = match read_json(&base_dir().join(name)) { Some(Value::Object(m)) => m, _ => Obj::new() };
    let pf = patch_dir().join(format!("{name}.json"));
    if let Some(Value::Object(patch)) = read_json(&pf) {
        for (k, v) in patch {
            if k.starts_with('_') { continue; }
            if v.is_null() { t.shift_remove(&k); } else { t.insert(k, v); }
        }
    }
    if name == "Cfg_Language_Json" {
        let lang_dir = patch_dir().parent().map(|p| p.join("lang")).unwrap_or_default();
        for col in ["en", "zh", "zht", "ja"] {
            if let Some(Value::Object(tr)) = read_json(&lang_dir.join(format!("{col}.json"))) {
                for (k, text) in tr {
                    if k.starts_with('_') { continue; }
                    if let Some(row) = t.get_mut(&k) { row.put(col, text); }
                }
            }
        }
    }
    OVERRIDES.with(|o| { if let Some(ov) = o.borrow().get(name) { for (k, v) in ov { t.insert(k.clone(), v.clone()); } } });
    let rc = Rc::new(Value::Object(js_order(t)));
    CACHE.with(|c| c.borrow_mut().insert(name.to_string(), rc.clone()));
    rc
}

/// Rows of a table in JS `Object.values` order.
/// `rows()` copies every row; hot paths that only look rows up use `rows_shared` and get them without copying: iterating hands out `Rc<Value>`, which derefs to the row.
#[derive(Clone)]
pub struct Rows(Rc<Vec<Rc<Value>>>);
pub fn rows(name: &str) -> Vec<Value> {
    table(name).as_object().map(|m| m.values().cloned().collect()).unwrap_or_default()
}
impl Rows {
    pub fn iter(&self) -> std::slice::Iter<'_, Rc<Value>> { self.0.iter() }
    pub fn len(&self) -> usize { self.0.len() }
    pub fn is_empty(&self) -> bool { self.0.is_empty() }
}
pub struct RowsIter { rows: Rows, i: usize }
impl Iterator for RowsIter {
    type Item = Rc<Value>;
    fn next(&mut self) -> Option<Rc<Value>> { let r = self.rows.0.get(self.i).cloned(); self.i += 1; r }
}
impl IntoIterator for Rows { type Item = Rc<Value>; type IntoIter = RowsIter; fn into_iter(self) -> RowsIter { RowsIter { rows: self, i: 0 } } }
impl<'a> IntoIterator for &'a Rows { type Item = &'a Rc<Value>; type IntoIter = std::slice::Iter<'a, Rc<Value>>; fn into_iter(self) -> Self::IntoIter { self.0.iter() } }
thread_local! { static ROWLISTS: RefCell<HashMap<String, Rows>> = RefCell::new(HashMap::new()); }
pub fn rows_shared(name: &str) -> Rows {
    if let Some(r) = ROWLISTS.with(|c| c.borrow().get(name).cloned()) { return r; }
    let v: Vec<Rc<Value>> = table(name).as_object().map(|m| m.values().map(|r| Rc::new(r.clone())).collect()).unwrap_or_default();
    let r = Rows(Rc::new(v));
    ROWLISTS.with(|c| c.borrow_mut().insert(name.to_string(), r.clone()));
    r
}
/// One row by id (Null when missing).
pub fn row(name: &str, id: impl ToString) -> Value {
    table(name).get(id.to_string().as_str()).cloned().unwrap_or(Value::Null)
}

/// Cfg_GlobalConfig value as string ('' if missing).
pub fn global_str(id: &str) -> String { text(row("Cfg_GlobalConfig_Json", id).g("value")) }
/// Cfg_GlobalConfig ';'-separated int list (zeros kept).
pub fn global_ints(id: &str) -> Vec<i64> {
    let s = global_str(id);
    if s.is_empty() { vec![] } else { s.split(';').map(|x| num(&Value::from(x)) as i64).collect() }
}

/// One row as a shared handle (Null when missing): cheap to hold and clone, for hot paths like the battle engine.
pub fn row_rc(name: &str, id: impl ToString) -> Rc<Value> {
    let key = (name.to_string(), id.to_string());
    if let Some(r) = ROWS.with(|r| r.borrow().get(&key).cloned()) { return r; }
    let v = table(name).get(key.1.as_str()).cloned();
    let rc = match v { Some(v) => Rc::new(v), None => NULLROW.with(|n| n.clone()) };
    ROWS.with(|r| r.borrow_mut().insert(key, rc.clone()));
    rc
}
