//! Interpreter for the battle script language in Cfg_SkillEffect (para1-3) and Cfg_SkillDefine (AITarget/AIWeight...).
//!
//! stmt := ident '=' expr ';' | expr ';' | 'if' '(' expr ')' block ('elseif' '(' expr ')' block)* | 'for' '(' ident ':' expr ')' block
//! expr := || && (== !=) (< > <= >=) (+ -) (* / %) unary(- !) call | ident | number | "string" | '[' list ']' | '(' expr ')'
//! No else (scripts write `elseif(TRUE)`), no while/return. The value of a script is the value of its last expression statement. An
//! identifier that was never assigned evaluates to its own name as a symbol (attribute names, operators, modifier keys).
//! Division is floating point. Function semantics live in the engine (`Engine::call_builtin`).
use crate::battle_engine::Engine;
use std::cell::RefCell;
use crate::fxhash::FxMap as HashMap;
use std::rc::Rc;

/// A reference to an engine object (arena index).
#[derive(Clone, Copy, PartialEq, Eq, Hash, Debug)]
pub enum Obj { Team(usize), Cell(usize), Card(usize), State(usize) }

#[derive(Clone, Debug)]
pub enum V { Undef, Null, Bool(bool), Num(f64), Str(String), Sym(String), List(Vec<V>), Obj(Obj) }

impl V {
    pub fn is_undef(&self) -> bool { matches!(self, V::Undef) }
    pub fn as_obj(&self) -> Option<Obj> { if let V::Obj(o) = self { Some(*o) } else { None } }
    pub fn cell(&self) -> Option<usize> { if let V::Obj(Obj::Cell(i)) = self { Some(*i) } else { None } }
    pub fn team(&self) -> Option<usize> { if let V::Obj(Obj::Team(i)) = self { Some(*i) } else { None } }
    pub fn card(&self) -> Option<usize> { if let V::Obj(Obj::Card(i)) = self { Some(*i) } else { None } }
    pub fn state(&self) -> Option<usize> { if let V::Obj(Obj::State(i)) = self { Some(*i) } else { None } }
    pub fn is_sym(&self) -> bool { matches!(self, V::Sym(_)) }
}
impl From<f64> for V { fn from(x: f64) -> V { V::Num(x) } }
impl From<i64> for V { fn from(x: i64) -> V { V::Num(x as f64) } }
impl From<usize> for V { fn from(x: usize) -> V { V::Num(x as f64) } }
impl From<i32> for V { fn from(x: i32) -> V { V::Num(x as f64) } }
impl From<bool> for V { fn from(x: bool) -> V { V::Bool(x) } }
impl From<&str> for V { fn from(x: &str) -> V { V::Str(x.to_string()) } }
impl From<String> for V { fn from(x: String) -> V { V::Str(x) } }
impl From<Obj> for V { fn from(x: Obj) -> V { V::Obj(x) } }
impl From<Vec<V>> for V { fn from(x: Vec<V>) -> V { V::List(x) } }

/// Wrap a slice: `x` becomes a list when already one, else a one-element list (`seq` in the engine); undefined / null / symbols are empty.
pub fn seq(v: &V) -> Vec<V> {
    match v { V::List(l) => l.clone(), V::Undef | V::Null | V::Sym(_) => vec![], o => vec![o.clone()] }
}

/// Symbol name, or a string value as-is (`String(v)` for the rest).
pub fn sym_name(v: &V) -> String {
    match v { V::Sym(s) | V::Str(s) => s.clone(), V::Num(n) => crate::jx::fmt_f64(*n), V::Bool(b) => b.to_string(), V::Undef => "undefined".into(), V::Null => "null".into(), _ => "[object]".into() }
}

pub fn truthy(v: &V) -> bool {
    match v { V::List(l) => !l.is_empty(), V::Sym(_) | V::Undef | V::Null => false, V::Bool(b) => *b, V::Num(n) => *n != 0.0 && !n.is_nan(), V::Str(s) => !s.is_empty(), V::Obj(_) => true }
}

pub fn num(v: &V) -> f64 {
    match v {
        V::Num(n) => *n,
        V::Bool(b) => if *b { 1.0 } else { 0.0 },
        V::Str(s) => { let n = js_number(s); if n.is_nan() { 0.0 } else { n } }
        _ => 0.0,
    }
}
/// JS `Number(str)`.
pub fn js_number(s: &str) -> f64 {
    let t = s.trim();
    if t.is_empty() { return 0.0; }
    if let Some(h) = t.strip_prefix("0x").or_else(|| t.strip_prefix("0X")) { return i64::from_str_radix(h, 16).map(|x| x as f64).unwrap_or(f64::NAN); }
    match t { "Infinity" | "+Infinity" => return f64::INFINITY, "-Infinity" => return f64::NEG_INFINITY, _ => {} }
    if t.chars().any(|c| c.is_alphabetic() && c != 'e' && c != 'E') { return f64::NAN; }
    t.parse::<f64>().unwrap_or(f64::NAN)
}
/// `Number(x) || 0` on a JSON-ish text.
pub fn n0(s: &str) -> f64 { let n = js_number(s); if n.is_nan() { 0.0 } else { n } }

fn eq(a: &V, b: &V) -> bool {
    if let (V::Sym(x), V::Sym(y)) = (a, b) { return x == y; }
    if a.is_sym() || b.is_sym() { return false; } // an unset variable never equals a value
    if matches!(a, V::Bool(_) | V::Num(_)) || matches!(b, V::Bool(_) | V::Num(_)) { return num(a) == num(b); }
    match (a, b) {
        (V::Str(x), V::Str(y)) => x == y,
        (V::Obj(x), V::Obj(y)) => x == y,
        (V::Undef, V::Undef) | (V::Null, V::Null) => true,
        _ => false,
    }
}

// ---- syntax
#[derive(Debug)]
enum Node { Num(f64), Str(String), Id(String), List(Vec<Node>), Call(String, Vec<Node>), Un(char, Box<Node>), Bin(&'static str, Box<Node>, Box<Node>) }
#[derive(Debug)]
enum Stmt { Set(String, Node), Expr(Node), If(Vec<(Node, Vec<Stmt>)>), For(String, Node, Vec<Stmt>) }

#[derive(Clone, Debug, PartialEq)]
enum TokT { Num, Str, Id, Op, Eof }
#[derive(Clone, Debug)]
struct Tok { t: TokT, v: String, pos: usize }

fn is_cjk(c: char) -> bool { let u = c as u32; (0x3000..=0x9fff).contains(&u) || (0xff00..=0xffef).contains(&u) }

fn lex(src: &str) -> Vec<Tok> {
    // `//` comments, then lines with CJK text and no code punctuation (a few scripts have comment lines without '//')
    let mut cleaned = String::with_capacity(src.len());
    for line in src.split('\n') {
        let line = match line.find("//") { Some(i) => &line[..i], None => line };
        cleaned.push_str(line);
        cleaned.push('\n');
    }
    let cleaned: String = cleaned.split('\n').map(|l| {
        if !l.chars().any(|c| matches!(c, ';' | '=' | '{' | '}')) && l.chars().any(is_cjk) { "" } else { l }
    }).collect::<Vec<_>>().join("\n");
    let ch: Vec<char> = cleaned.chars().collect();
    let n = ch.len();
    let mut out = vec![];
    let mut i = 0;
    while i < n {
        let c = ch[i];
        if c.is_whitespace() { i += 1; continue; }
        let next_digit = ch.get(i + 1).map(|d| d.is_ascii_digit()).unwrap_or(false);
        if c.is_ascii_digit() || (c == '.' && next_digit) {
            // /^[0-9]*\.?[0-9]+(?:[eE][-+]?[0-9]+)?|^[0-9]+/
            let mut j = i;
            while j < n && ch[j].is_ascii_digit() { j += 1; }
            let int_end = j;
            let mut ok = false;
            if j < n && ch[j] == '.' && ch.get(j + 1).map(|d| d.is_ascii_digit()).unwrap_or(false) {
                j += 1;
                while j < n && ch[j].is_ascii_digit() { j += 1; }
                ok = true;
            } else if int_end > i { j = int_end; ok = true; }
            if !ok { i += 1; continue; }
            if j < n && (ch[j] == 'e' || ch[j] == 'E') {
                let mut k = j + 1;
                if k < n && (ch[k] == '-' || ch[k] == '+') { k += 1; }
                if k < n && ch[k].is_ascii_digit() { while k < n && ch[k].is_ascii_digit() { k += 1; } j = k; }
            }
            out.push(Tok { t: TokT::Num, v: ch[i..j].iter().collect(), pos: i });
            i = j;
            continue;
        }
        if c.is_ascii_alphabetic() || c == '_' {
            let mut j = i;
            while j < n && (ch[j].is_ascii_alphanumeric() || ch[j] == '_') { j += 1; }
            out.push(Tok { t: TokT::Id, v: ch[i..j].iter().collect(), pos: i });
            i = j;
            continue;
        }
        if c == '"' {
            let j = ch[i + 1..].iter().position(|x| *x == '"').map(|p| p + i + 1);
            out.push(Tok { t: TokT::Str, v: ch[i + 1..j.unwrap_or(n)].iter().collect(), pos: i });
            i = j.map(|j| j + 1).unwrap_or(n);
            continue;
        }
        if i + 1 < n {
            let two: String = ch[i..i + 2].iter().collect();
            if ["==", "!=", "<=", ">=", "&&", "||"].contains(&two.as_str()) { out.push(Tok { t: TokT::Op, v: two, pos: i }); i += 2; continue; }
        }
        if "+-*/%<>=!(){}[];:,".contains(c) { out.push(Tok { t: TokT::Op, v: c.to_string(), pos: i }); i += 1; continue; }
        i += 1; // stray characters: skipped like the original parser
    }
    out.push(Tok { t: TokT::Eof, v: String::new(), pos: n });
    out
}

struct Parser { toks: Vec<Tok>, p: usize }
type PResult<T> = Result<T, String>;
const LEVELS: [&[&str]; 6] = [&["||"], &["&&"], &["==", "!="], &["<", ">", "<=", ">="], &["+", "-"], &["*", "/", "%"]];
impl Parser {
    fn peek(&self, o: usize) -> &Tok { &self.toks[(self.p + o).min(self.toks.len() - 1)] }
    fn next(&mut self) -> Tok { let t = self.peek(0).clone(); if self.p < self.toks.len() { self.p += 1; } t }
    fn is(&self, v: &str) -> bool { let t = self.peek(0); t.t == TokT::Op && t.v == v }
    fn eat(&mut self, v: &str) -> PResult<()> {
        let t = self.next();
        if t.t != TokT::Op || t.v != v { return Err(format!("expected '{v}' at {}, got '{}'", t.pos, t.v)); }
        Ok(())
    }
    fn program(&mut self) -> PResult<Vec<Stmt>> {
        let mut out = vec![];
        while self.peek(0).t != TokT::Eof {
            if self.is(";") || self.is("}") || self.is(")") { self.next(); continue; } // empty statements and stray closing brackets
            out.push(self.stmt()?);
        }
        Ok(out)
    }
    fn block(&mut self) -> PResult<Vec<Stmt>> {
        self.eat("{")?;
        let mut out = vec![];
        while !self.is("}") {
            if self.peek(0).t == TokT::Eof { return Err("unterminated block".into()); }
            if self.is(";") || self.is(")") { self.next(); continue; }
            out.push(self.stmt()?);
        }
        self.eat("}")?;
        Ok(out)
    }
    fn stmt(&mut self) -> PResult<Stmt> {
        let t = self.peek(0).clone();
        if t.t == TokT::Id && t.v == "if" {
            self.next();
            let mut arms = vec![];
            self.eat("(")?;
            let cond = self.expr()?;
            self.eat(")")?;
            arms.push((cond, self.block()?));
            while self.peek(0).t == TokT::Id && self.peek(0).v == "elseif" {
                self.next();
                self.eat("(")?;
                let c2 = self.expr()?;
                self.eat(")")?;
                arms.push((c2, self.block()?));
            }
            return Ok(Stmt::If(arms));
        }
        if t.t == TokT::Id && t.v == "for" {
            self.next();
            self.eat("(")?;
            let v = self.next();
            if v.t != TokT::Id { return Err(format!("for: expected variable at {}", v.pos)); }
            self.eat(":")?;
            let e = self.expr()?;
            self.eat(")")?;
            return Ok(Stmt::For(v.v, e, self.block()?));
        }
        if t.t == TokT::Id && self.peek(1).t == TokT::Op && self.peek(1).v == "=" {
            self.next();
            self.next();
            let e = self.expr()?;
            self.end_stmt();
            return Ok(Stmt::Set(t.v, e));
        }
        let e = self.expr()?;
        self.end_stmt();
        Ok(Stmt::Expr(e))
    }
    fn end_stmt(&mut self) { if self.is(";") { self.next(); } } // a missing ';' before '}' or EOF is tolerated
    fn expr(&mut self) -> PResult<Node> { self.binary(0) }
    fn binary(&mut self, level: usize) -> PResult<Node> {
        if level >= LEVELS.len() { return self.unary(); }
        let mut a = self.binary(level + 1)?;
        loop {
            let t = self.peek(0).clone();
            if t.t == TokT::Op {
                if let Some(op) = LEVELS[level].iter().find(|o| **o == t.v) {
                    self.next();
                    let b = self.binary(level + 1)?;
                    a = Node::Bin(op, Box::new(a), Box::new(b));
                    continue;
                }
            }
            return Ok(a);
        }
    }
    fn unary(&mut self) -> PResult<Node> {
        if self.is("-") || self.is("!") {
            let op = self.next().v.chars().next().unwrap();
            return Ok(Node::Un(op, Box::new(self.unary()?)));
        }
        if self.is("+") { self.next(); return self.unary(); }
        self.primary()
    }
    fn primary(&mut self) -> PResult<Node> {
        let t = self.next();
        match t.t {
            TokT::Num => return Ok(Node::Num(js_number(&t.v))),
            TokT::Str => return Ok(Node::Str(t.v)),
            TokT::Op if t.v == "(" => { let e = self.expr()?; self.eat(")")?; return Ok(e); }
            TokT::Op if t.v == "[" => {
                let mut items = vec![];
                while !self.is("]") {
                    items.push(self.expr()?);
                    if self.is(",") { self.next(); } else { break; }
                }
                self.eat("]")?;
                return Ok(Node::List(items));
            }
            TokT::Id => {
                if self.is("(") {
                    self.next();
                    let mut args = vec![];
                    while !self.is(")") {
                        args.push(self.expr()?);
                        if self.is(",") { self.next(); } else { break; }
                    }
                    self.eat(")")?;
                    return Ok(Node::Call(t.v, args));
                }
                return Ok(Node::Id(t.v));
            }
            _ => {}
        }
        Err(format!("unexpected '{}' at {}", t.v, t.pos))
    }
}

thread_local! { static CACHE: RefCell<HashMap<String, Rc<Vec<Stmt>>>> = RefCell::new(HashMap::default()); }

fn compile(src: &str) -> Result<Rc<Vec<Stmt>>, String> {
    if let Some(p) = CACHE.with(|c| c.borrow().get(src).cloned()) { return Ok(p); }
    let mut parser = Parser { toks: lex(src), p: 0 };
    let prog = Rc::new(parser.program()?);
    CACHE.with(|c| c.borrow_mut().insert(src.to_string(), prog.clone()));
    Ok(prog)
}

/// Why a script stopped: `abort` is a ScriptAbort thrown by a builtin (e.g. too many nested effects).
#[derive(Debug, Clone)]
pub struct ScriptErr { pub abort: bool, pub msg: String }
impl ScriptErr {
    pub fn abort(m: &str) -> ScriptErr { ScriptErr { abort: true, msg: m.to_string() } }
    pub fn msg(m: impl Into<String>) -> ScriptErr { ScriptErr { abort: false, msg: m.into() } }
}
pub type SResult<T> = Result<T, ScriptErr>;

pub struct ScopeData { pub vars: HashMap<String, V>, pub parent: Option<Scope> }
pub type Scope = Rc<RefCell<ScopeData>>;
pub fn new_scope(parent: Option<&Scope>) -> Scope { Rc::new(RefCell::new(ScopeData { vars: HashMap::default(), parent: parent.cloned() })) }
pub fn scope_get(s: &Scope, name: &str) -> V {
    let sb = s.borrow();
    if let Some(v) = sb.vars.get(name) { return v.clone(); }
    if let Some(p) = &sb.parent { return scope_get(p, name); }
    match name { "TRUE" => V::Bool(true), "FALSE" => V::Bool(false), _ => V::Sym(name.to_string()) }
}
pub fn scope_set(s: &Scope, name: &str, v: V) { s.borrow_mut().vars.insert(name.to_string(), v); }
/// A scope's own variable (without the parents), if assigned.
pub fn scope_own(s: &Scope, name: &str) -> Option<V> { s.borrow().vars.get(name).cloned() }
pub fn scope_has(s: &Scope, name: &str) -> bool {
    let sb = s.borrow();
    sb.vars.contains_key(name) || sb.parent.as_ref().map(|p| scope_has(p, name)).unwrap_or(false)
}

/// Argument positions that take a *name* (attribute, filter field/operator, modifier key, damage flags); -1 = addState's key positions.
fn name_args(name: &str) -> &'static [i32] {
    match name {
        "getCellAttr" | "getTeamAttr" | "getCardAttr" | "getStateAttr" | "getEquipAttr" | "setCellAttr" | "setTeamAttr" | "setCardAttr" | "setStateAttr" => &[1],
        "getBattleAttr" | "getGlobalConfig" => &[0],
        "getConfigValue" => &[0, 2],
        "stateFilter" | "stateFilterNot" | "cardFilter" | "cardFilterNot" | "cellFilter" | "cellSort" | "cardSort" => &[1, 2],
        "getStateSum" | "getStateMulti" | "lastingEffect" => &[1],
        "damageCal" => &[3, 4],
        "healCal" => &[3],
        "judgeDamage" | "judgeTaken" | "judgeHealing" | "judgeReceived" => &[2, 3, 4, 5],
        "addState" => &[-1],
        _ => &[],
    }
}

fn eval(eng: &mut Engine, n: &Node, s: &Scope) -> SResult<V> {
    Ok(match n {
        Node::Num(v) => V::Num(*v),
        Node::Str(v) => V::Str(v.clone()),
        Node::Id(name) => scope_get(s, name),
        Node::List(items) => { let mut out = Vec::with_capacity(items.len()); for x in items { out.push(eval(eng, x, s)?); } V::List(out) }
        Node::Un(op, e) => { let v = eval(eng, e, s)?; if *op == '-' { V::Num(-num(&v)) } else { V::Bool(!truthy(&v)) } }
        Node::Bin(op, a, b) => {
            if *op == "&&" { return Ok(V::Bool(truthy(&eval(eng, a, s)?) && truthy(&eval(eng, b, s)?))); }
            if *op == "||" { return Ok(V::Bool(truthy(&eval(eng, a, s)?) || truthy(&eval(eng, b, s)?))); }
            let a = eval(eng, a, s)?;
            let b = eval(eng, b, s)?;
            match *op {
                "==" => V::Bool(eq(&a, &b)),
                "!=" => V::Bool(!eq(&a, &b)),
                "<" => V::Bool(num(&a) < num(&b)),
                ">" => V::Bool(num(&a) > num(&b)),
                "<=" => V::Bool(num(&a) <= num(&b)),
                ">=" => V::Bool(num(&a) >= num(&b)),
                "+" => V::Num(num(&a) + num(&b)),
                "-" => V::Num(num(&a) - num(&b)),
                "*" => V::Num(num(&a) * num(&b)),
                "/" => V::Num(if num(&b) == 0.0 { 0.0 } else { num(&a) / num(&b) }),
                "%" => V::Num(if num(&b) == 0.0 { 0.0 } else { num(&a) % num(&b) }),
                _ => V::Num(0.0),
            }
        }
        Node::Call(name, args) => {
            let names = name_args(name);
            let mut vals = Vec::with_capacity(args.len());
            for (i, x) in args.iter().enumerate() {
                let by_name = matches!(x, Node::Id(_)) && (names.contains(&(i as i32)) || (names.contains(&-1) && i >= 3 && i % 2 == 1));
                if by_name { if let Node::Id(nm) = x { vals.push(V::Sym(nm.clone())); } } else { vals.push(eval(eng, x, s)?); }
            }
            eng.call_builtin(name, vals, s)?
        }
    })
}

const MAX_LOOP: usize = 10_000;

fn run(eng: &mut Engine, stmts: &[Stmt], s: &Scope) -> SResult<V> {
    let mut last = V::Undef;
    for st in stmts {
        match st {
            Stmt::Set(name, e) => { let v = eval(eng, e, s)?; scope_set(s, name, v); }
            Stmt::Expr(e) => { last = eval(eng, e, s)?; }
            Stmt::If(arms) => {
                for (cond, body) in arms {
                    if truthy(&eval(eng, cond, s)?) {
                        let v = run(eng, body, s)?;
                        if !v.is_undef() { last = v; }
                        break;
                    }
                }
            }
            Stmt::For(var, e, body) => {
                let sq = eval(eng, e, s)?;
                let items = match sq { V::List(l) => l, V::Undef | V::Sym(_) => vec![], o => vec![o] };
                let mut i = 0;
                for it in items {
                    i += 1;
                    if i > MAX_LOOP { return Err(ScriptErr::abort("loop limit")); }
                    scope_set(s, var, it);
                    let v = run(eng, body, s)?;
                    if !v.is_undef() { last = v; }
                }
            }
        }
    }
    Ok(last)
}

/// Run a script in scope s (variables persist in s). Returns the last expression statement's value.
pub fn exec(eng: &mut Engine, src: &str, s: &Scope) -> SResult<V> {
    if src.trim().is_empty() { return Ok(V::Undef); }
    let prog = compile(src).map_err(ScriptErr::msg)?;
    run(eng, &prog, s)
}
