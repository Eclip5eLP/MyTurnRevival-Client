//! Dynamic JSON helpers: the game data (players, config rows, protocol bodies) are loosely typed JSON documents.
//! `num`/`int` mirror JS `Number(x) || 0`, the `Jx` accessors return neutral defaults for missing keys.
use serde_json::{Map, Value};

pub type Obj = Map<String, Value>;
pub static NULL: Value = Value::Null;
static EMPTY: Vec<Value> = Vec::new();

/// JS `Number(v) || 0` (NaN -> 0).
pub fn num(v: &Value) -> f64 {
    let x = match v {
        Value::Number(x) => x.as_f64().unwrap_or(0.0),
        Value::String(s) => {
            let t = s.trim();
            if t.is_empty() { 0.0 } else { t.parse::<f64>().unwrap_or(0.0) }
        }
        Value::Bool(b) => *b as i64 as f64,
        _ => 0.0,
    };
    if x.is_nan() { 0.0 } else { x }
}
pub fn int(v: &Value) -> i64 { num(v) as i64 }
/// JS `String(v)` for the value kinds seen in game data.
pub fn text(v: &Value) -> String {
    match v {
        Value::String(s) => s.clone(),
        Value::Null => String::new(),
        Value::Number(x) => {
            if let Some(i) = x.as_i64() { i.to_string() } else { let f = x.as_f64().unwrap_or(0.0); fmt_f64(f) }
        }
        Value::Bool(b) => b.to_string(),
        other => other.to_string(),
    }
}
pub fn fmt_f64(f: f64) -> String {
    if f.fract() == 0.0 && f.abs() < 1e15 { format!("{}", f as i64) } else { format!("{}", f) }
}
/// JS truthiness.
pub fn truthy(v: &Value) -> bool {
    match v {
        Value::Null => false,
        Value::Bool(b) => *b,
        Value::Number(x) => x.as_f64().map(|f| f != 0.0 && !f.is_nan()).unwrap_or(true),
        Value::String(s) => !s.is_empty(),
        _ => true,
    }
}
/// A number as a JSON value: an integer when it is one.
pub fn jn(f: f64) -> Value {
    if f.fract() == 0.0 && f.abs() < 9e15 { Value::from(f as i64) } else { serde_json::Number::from_f64(f).map(Value::Number).unwrap_or(Value::Null) }
}

pub trait Jx {
    fn g(&self, k: &str) -> &Value;
    fn gi(&self, k: &str) -> i64 { int(self.g(k)) }
    fn gf(&self, k: &str) -> f64 { num(self.g(k)) }
    fn gs(&self, k: &str) -> &str { self.g(k).as_str().unwrap_or("") }
    fn gt(&self, k: &str) -> String { text(self.g(k)) }
    fn gb(&self, k: &str) -> bool { truthy(self.g(k)) }
    fn ga(&self, k: &str) -> &[Value] { self.g(k).as_array().map(|a| a.as_slice()).unwrap_or(&EMPTY) }
    fn go(&self, k: &str) -> Option<&Obj> { self.g(k).as_object() }
    fn has(&self, k: &str) -> bool { !self.g(k).is_null() }
}
impl Jx for Value {
    fn g(&self, k: &str) -> &Value { self.get(k).unwrap_or(&NULL) }
}
impl Jx for Obj {
    fn g(&self, k: &str) -> &Value { self.get(k).unwrap_or(&NULL) }
}

pub trait JxMut {
    fn put<T: Into<Value>>(&mut self, k: &str, v: T);
    /// `x[k] ??= []` and return it.
    fn arr_mut(&mut self, k: &str) -> &mut Vec<Value>;
    /// `x[k] ??= {}` and return it.
    fn obj_mut(&mut self, k: &str) -> &mut Value;
    fn gm(&mut self, k: &str) -> &mut Value;
}
impl JxMut for Value {
    fn put<T: Into<Value>>(&mut self, k: &str, v: T) {
        if !self.is_object() { *self = Value::Object(Obj::new()); }
        self.as_object_mut().unwrap().insert(k.to_string(), v.into());
    }
    fn arr_mut(&mut self, k: &str) -> &mut Vec<Value> {
        if !self.is_object() { *self = Value::Object(Obj::new()); }
        let m = self.as_object_mut().unwrap();
        let e = m.entry(k.to_string()).or_insert_with(|| Value::Array(vec![]));
        if !e.is_array() { *e = Value::Array(vec![]); }
        e.as_array_mut().unwrap()
    }
    fn obj_mut(&mut self, k: &str) -> &mut Value {
        if !self.is_object() { *self = Value::Object(Obj::new()); }
        let m = self.as_object_mut().unwrap();
        let e = m.entry(k.to_string()).or_insert_with(|| Value::Object(Obj::new()));
        if !e.is_object() { *e = Value::Object(Obj::new()); }
        e
    }
    fn gm(&mut self, k: &str) -> &mut Value {
        if !self.is_object() { *self = Value::Object(Obj::new()); }
        self.as_object_mut().unwrap().entry(k.to_string()).or_insert(Value::Null)
    }
}

/// JS object key order: canonical array-index keys ascending first, then the others in insertion order.
pub fn js_order(m: Obj) -> Obj {
    fn idx(k: &str) -> Option<u64> {
        if k.is_empty() || (k.len() > 1 && k.starts_with('0')) { return None; }
        if !k.bytes().all(|b| b.is_ascii_digit()) { return None; }
        let v: u64 = k.parse().ok()?;
        if v < 4294967295 { Some(v) } else { None }
    }
    let mut ints: Vec<(u64, String, Value)> = vec![];
    let mut rest: Vec<(String, Value)> = vec![];
    for (k, v) in m { match idx(&k) { Some(i) => ints.push((i, k, v)), None => rest.push((k, v)) } }
    ints.sort_by_key(|x| x.0);
    let mut out = Obj::new();
    for (_, k, v) in ints { out.insert(k, v); }
    for (k, v) in rest { out.insert(k, v); }
    out
}

/// `JSON.parse` key order for a whole document (integer-like keys ascending first, at every depth).
pub fn deep_js_order(v: Value) -> Value {
    match v {
        Value::Object(m) => Value::Object(js_order(m.into_iter().map(|(k, v)| (k, deep_js_order(v))).collect())),
        Value::Array(a) => Value::Array(a.into_iter().map(deep_js_order).collect()),
        o => o,
    }
}

#[macro_export]
macro_rules! obj {
    ($($k:expr => $v:expr),* $(,)?) => {{
        let mut m = $crate::jx::Obj::new();
        $( m.insert($k.to_string(), serde_json::Value::from($v)); )*
        serde_json::Value::Object(m)
    }};
}

pub trait JxNum {
    /// `x[k] = (x[k] || 0) + d`; returns the new value.
    fn inc(&mut self, k: &str, d: f64) -> f64;
}
impl JxNum for Value {
    fn inc(&mut self, k: &str, d: f64) -> f64 {
        let cur = num(self.g(k));
        let nv = cur + d;
        self.put(k, jn(nv));
        nv
    }
}

/// `v.arr()`: the elements when `v` is an array, else none.
pub trait JxArr { fn arr(&self) -> &[Value]; }
impl JxArr for Value { fn arr(&self) -> &[Value] { self.as_array().map(|a| a.as_slice()).unwrap_or(&EMPTY) } }
