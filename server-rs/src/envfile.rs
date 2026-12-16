//! `.env` file support: settings (MT_*) can live in a file instead of the process environment.
//! The file is `MT_ENV_FILE` if set, else `.env` in the working directory (a missing file is fine). A variable that is already set in the
//! real environment wins over the file. Format: `KEY=value` per line, `#` comments, optional `export `, values may be "quoted" or 'quoted'.

pub fn parse(text: &str) -> Vec<(String, String)> {
    let mut out = vec![];
    for line in text.lines() {
        let line = line.trim().trim_start_matches('\u{feff}');
        if line.is_empty() || line.starts_with('#') { continue; }
        let line = line.strip_prefix("export ").unwrap_or(line);
        let Some((k, v)) = line.split_once('=') else { continue };
        let k = k.trim();
        if k.is_empty() || !k.chars().all(|c| c.is_ascii_alphanumeric() || c == '_') { continue; }
        let v = v.trim();
        let v = match v.chars().next() {
            Some(q @ ('"' | '\'')) => match v[1..].find(q) { Some(end) => v[1..1 + end].to_string(), None => v[1..].to_string() },
            // unquoted: an inline ` # comment` ends the value
            _ => v.split(" #").next().unwrap_or("").trim().to_string(),
        };
        out.push((k.to_string(), v));
    }
    out
}

/// Loads the file into the process environment (call before anything reads it, from the main thread). Returns the file used and how many
/// variables it set.
pub fn load() -> Option<(String, usize)> {
    let path = std::env::var("MT_ENV_FILE").ok().filter(|p| !p.is_empty()).unwrap_or_else(|| ".env".to_string());
    let text = std::fs::read_to_string(&path).ok()?;
    let mut n = 0;
    for (k, v) in parse(&text) {
        if std::env::var_os(&k).is_none() { std::env::set_var(&k, v); n += 1; }
    }
    Some((path, n))
}

#[cfg(test)]
mod tests {
    use super::parse;
    #[test]
    fn parses_env_lines() {
        let t = "# c\nMT_A=1\nexport MT_B = two words # note\nMT_C=\"q # kept\"\n  MT_D='x'\nbad line\nMT_E=\n=\n";
        let v = parse(t);
        let get = |k: &str| v.iter().find(|x| x.0 == k).map(|x| x.1.clone());
        assert_eq!(get("MT_A").as_deref(), Some("1"));
        assert_eq!(get("MT_B").as_deref(), Some("two words"));
        assert_eq!(get("MT_C").as_deref(), Some("q # kept"));
        assert_eq!(get("MT_D").as_deref(), Some("x"));
        assert_eq!(get("MT_E").as_deref(), Some(""));
        assert_eq!(v.len(), 5);
    }
}
