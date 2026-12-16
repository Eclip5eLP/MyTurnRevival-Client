//! Protobuf layer: schemas from proto/Protocol.proto compiled at startup; messages are converted from/to JSON-like objects
//! with protobufjs semantics (keepCase field names, 64-bit values as strings in decoded objects, unknown keys ignored).
use crate::jx::*;
use base64::Engine;
use prost_reflect::{DescriptorPool, DynamicMessage, FieldDescriptor, Kind, MapKey, MessageDescriptor, ReflectMessage, Value as PV};
use serde_json::Value;
use std::sync::OnceLock;

static POOL: OnceLock<DescriptorPool> = OnceLock::new();
const PROTO_SRC: &str = include_str!("../proto/Protocol.proto");
const REVIVAL_SRC: &str = include_str!("../proto/Revival.proto");

pub fn pool() -> &'static DescriptorPool {
    POOL.get_or_init(|| {
        struct Res;
        impl protox::file::FileResolver for Res {
            fn open_file(&self, name: &str) -> Result<protox::file::File, protox::Error> {
                if name == "Protocol.proto" {
                    protox::file::File::from_source(name, PROTO_SRC)
                } else if name == "Revival.proto" {
                    protox::file::File::from_source(name, REVIVAL_SRC)
                } else {
                    protox::file::GoogleFileResolver::new().open_file(name)
                }
            }
        }
        let mut c = protox::Compiler::with_file_resolver(Res);
        c.include_imports(true);
        c.open_file("Protocol.proto").expect("compile Protocol.proto");
        c.open_file("Revival.proto").expect("compile Revival.proto");
        c.descriptor_pool()
    })
}

pub fn msg_count() -> usize { pool().all_messages().count() }

pub fn lookup(name: &str) -> Option<MessageDescriptor> { pool().get_message_by_name(name) }
/// `Protocol.request1010` / `Protocol.response1010`.
pub fn msg_type(kind: &str, id: i64) -> Option<MessageDescriptor> { lookup(&format!("Protocol.{kind}{id}")) }

// ---- object -> message (protobufjs fromObject)
fn scalar(kind: &Kind, v: &Value) -> Result<PV, String> {
    Ok(match kind {
        Kind::Int32 | Kind::Sint32 | Kind::Sfixed32 => PV::I32(num(v) as i64 as i32),
        Kind::Uint32 | Kind::Fixed32 => PV::U32(num(v) as i64 as u32),
        Kind::Int64 | Kind::Sint64 | Kind::Sfixed64 => PV::I64(parse_i64(v)),
        Kind::Uint64 | Kind::Fixed64 => PV::U64(parse_i64(v) as u64),
        Kind::Float => PV::F32(num(v) as f32),
        Kind::Double => PV::F64(num(v)),
        Kind::Bool => PV::Bool(truthy(v)),
        Kind::String => PV::String(text(v)),
        Kind::Bytes => PV::Bytes(match v {
            Value::String(s) => base64::engine::general_purpose::STANDARD.decode(s).unwrap_or_default().into(),
            Value::Array(a) => a.iter().map(|x| num(x) as u8).collect::<Vec<u8>>().into(),
            _ => Default::default(),
        }),
        Kind::Enum(e) => PV::EnumNumber(match v {
            Value::String(s) => e.get_value_by_name(s).map(|x| x.number()).unwrap_or_else(|| num(v) as i32),
            _ => num(v) as i32,
        }),
        Kind::Message(m) => match v {
            Value::Object(_) => PV::Message(from_object(m, v)?),
            _ => return Err(format!(".{}: object expected", m.name())),
        },
    })
}
fn parse_i64(v: &Value) -> i64 {
    match v {
        Value::String(s) => s.trim().parse::<i64>().unwrap_or_else(|_| s.trim().parse::<f64>().map(|f| f as i64).unwrap_or(0)),
        Value::Number(n) => n.as_i64().unwrap_or_else(|| n.as_f64().unwrap_or(0.0) as i64),
        _ => num(v) as i64,
    }
}

fn field_value(f: &FieldDescriptor, v: &Value) -> Result<PV, String> {
    if f.is_map() {
        let Kind::Message(entry) = f.kind() else { return Err("map".into()) };
        let kf = entry.get_field(1).unwrap();
        let vf = entry.get_field(2).unwrap();
        let o = v.as_object().ok_or_else(|| format!("{}: object expected", f.name()))?;
        let mut m = std::collections::HashMap::new();
        for (k, x) in o {
            let key = match kf.kind() {
                Kind::String => MapKey::String(k.clone()),
                Kind::Bool => MapKey::Bool(k == "true"),
                Kind::Int64 | Kind::Sint64 | Kind::Sfixed64 => MapKey::I64(k.parse().unwrap_or(0)),
                Kind::Uint64 | Kind::Fixed64 => MapKey::U64(k.parse().unwrap_or(0)),
                Kind::Uint32 | Kind::Fixed32 => MapKey::U32(k.parse().unwrap_or(0)),
                _ => MapKey::I32(k.parse::<f64>().unwrap_or(0.0) as i32),
            };
            m.insert(key, scalar(&vf.kind(), x)?);
        }
        Ok(PV::Map(m))
    } else if f.is_list() {
        let a = v.as_array().ok_or_else(|| format!("{}: array expected", f.name()))?;
        let mut out = Vec::with_capacity(a.len());
        for x in a { out.push(scalar(&f.kind(), x)?); }
        Ok(PV::List(out))
    } else {
        scalar(&f.kind(), v)
    }
}

pub fn from_object(d: &MessageDescriptor, o: &Value) -> Result<DynamicMessage, String> {
    let mut m = DynamicMessage::new(d.clone());
    if let Some(obj) = o.as_object() {
        for (k, v) in obj {
            if v.is_null() { continue; }
            let Some(f) = d.get_field_by_name(k) else { continue };
            let pv = field_value(&f, v)?;
            m.set_field(&f, pv);
        }
    }
    Ok(m)
}

pub fn encode(d: &MessageDescriptor, o: &Value) -> Result<Vec<u8>, String> {
    use prost::Message;
    Ok(from_object(d, o)?.encode_to_vec())
}

// ---- message -> object (protobufjs toObject, longs: String)
fn pv_to_json(f: &FieldDescriptor, v: &PV) -> Value {
    match v {
        PV::I32(x) => Value::from(*x),
        PV::U32(x) => Value::from(*x),
        PV::I64(x) => Value::String(x.to_string()),
        PV::U64(x) => Value::String(x.to_string()),
        PV::F32(x) => jn(*x as f64),
        PV::F64(x) => jn(*x),
        PV::Bool(b) => Value::Bool(*b),
        PV::String(s) => Value::String(s.clone()),
        PV::Bytes(b) => Value::String(base64::engine::general_purpose::STANDARD.encode(b)),
        PV::EnumNumber(n) => Value::from(*n),
        PV::Message(m) => to_object(m, false),
        PV::List(l) => Value::Array(l.iter().map(|x| pv_to_json(f, x)).collect()),
        PV::Map(m) => {
            let mut o = Obj::new();
            let mut keys: Vec<_> = m.keys().cloned().collect();
            keys.sort_by(|a, b| format!("{a:?}").cmp(&format!("{b:?}")));
            for k in keys {
                let ks = match &k { MapKey::String(s) => s.clone(), MapKey::I32(x) => x.to_string(), MapKey::I64(x) => x.to_string(), MapKey::U32(x) => x.to_string(), MapKey::U64(x) => x.to_string(), MapKey::Bool(b) => b.to_string() };
                o.insert(ks, pv_to_json(f, &m[&k]));
            }
            Value::Object(o)
        }
    }
}

/// `defaults` = protobufjs `defaults: true` (every field present, scalars at their default).
pub fn to_object(m: &DynamicMessage, defaults: bool) -> Value {
    let mut o = Obj::new();
    let d = m.descriptor();
    if defaults {
        for f in d.fields() {
            let v = m.get_field(&f);
            o.insert(f.name().to_string(), pv_to_json(&f, &v));
        }
    } else {
        for (f, v) in m.fields() { o.insert(f.name().to_string(), pv_to_json(&f, v)); }
    }
    Value::Object(o)
}

pub fn decode(d: &MessageDescriptor, buf: &[u8], defaults: bool) -> Result<Value, String> {
    let m = DynamicMessage::decode(d.clone(), buf).map_err(|e| e.to_string())?;
    Ok(to_object(&m, defaults))
}

/// Deep defaults for a message: every singular sub-message field is filled (recursively, to `depth` levels) so the C# client
/// never sees a null object where it expects one. Repeated fields stay empty, scalars are left to proto3 defaults.
pub fn with_defaults(type_name: &str, over: Value, depth: i32) -> Value {
    let Some(d) = lookup(type_name) else { return over };
    let mut out = Obj::new();
    for f in d.fields() {
        if f.is_list() || f.is_map() { continue; }
        if let Kind::Message(sub) = f.kind() {
            if depth > 0 {
                let sv = over.get(f.name()).cloned().unwrap_or(Value::Object(Obj::new()));
                let sv = if sv.is_object() { sv } else { Value::Object(Obj::new()) };
                out.insert(f.name().to_string(), with_defaults(sub.full_name(), sv, depth - 1));
            }
        }
    }
    if let Value::Object(oo) = over {
        for (k, v) in oo {
            if !out.contains_key(&k) || !v.is_object() { out.insert(k, v); }
            // an object override of a defaulted sub-message was merged above
        }
    }
    Value::Object(out)
}

/// Encode a body as the named message (`Protocol.<name>`); used for google.protobuf.Any payloads.
pub fn encode_named(name: &str, body: &Value) -> Result<Vec<u8>, String> {
    let d = lookup(&format!("Protocol.{name}")).ok_or_else(|| format!("no message {name}"))?;
    encode(&d, body)
}
pub fn any_of(name: &str, body: &Value) -> Value {
    use base64::Engine;
    let bytes = encode_named(name, body).unwrap_or_default();
    serde_json::json!({ "type_url": format!("type.googleapis.com/Protocol.{name}"), "value": base64::engine::general_purpose::STANDARD.encode(bytes) })
}
