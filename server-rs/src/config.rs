//! Runtime configuration. Precedence: MT_* environment variables > config.json in the repo root > the defaults here.
use serde_json::Value;
use std::path::{Path, PathBuf};
use std::sync::OnceLock;

pub struct Config {
    pub repo_root: PathBuf,
    pub data_dir: PathBuf,
    pub content_dir: PathBuf,
    pub economy_file: PathBuf,
    pub penumbra_url: String,
    pub penumbra_app_id: String,
    pub admin_penumbra_ids: Vec<i64>,
    pub admin_port: u16,
    pub session_ttl_hours: f64,
    pub usercenter_port: u16,
    pub game_port: u16,
    pub ws_port: u16,
    pub ws_host: String,
    pub ws_path: String,
    pub public_game_host: String,
    pub public_game_port: i64,
    pub res_url: String,
    pub obb_url: String,
    pub res_version: String,
    pub native_cdn_root: PathBuf,
    pub app_url: String,
    pub maintain_url: String,
    pub server_id: i64,
    pub server_name: String,
    pub server_status: i64,
    pub skip_tutorial: bool,
    pub autoplay: bool,
    pub log_frames: bool,
    pub max_frame: usize,
}

fn env(k: &str, d: &str) -> String { std::env::var(k).unwrap_or_else(|_| d.to_string()) }
fn envn<T: std::str::FromStr>(k: &str, d: T) -> T { std::env::var(k).ok().and_then(|v| v.parse().ok()).unwrap_or(d) }

fn find_root() -> PathBuf {
    if let Ok(r) = std::env::var("MT_REPO_ROOT") { return PathBuf::from(r); }
    let mut cur = std::env::current_dir().unwrap_or_default();
    loop {
        if cur.join("config.json").exists() && cur.join("content").exists() { return cur; }
        if !cur.pop() { break; }
    }
    Path::new(env!("CARGO_MANIFEST_DIR")).parent().map(|p| p.to_path_buf()).unwrap_or_default()
}

fn cfg_path<'a>(v: &'a Value, keys: &[&str]) -> Option<&'a Value> {
    let mut cur = v;
    for k in keys { cur = cur.get(*k)?; }
    Some(cur)
}

/// Where players and battles live unless MT_DATA_DIR says otherwise. Unit tests get a throwaway folder per process.
fn default_data_dir(root: &Path) -> String {
    #[cfg(test)]
    { let _ = root; return std::env::temp_dir().join(format!("mt-unit-rs-{}", std::process::id())).to_string_lossy().to_string(); }
    #[cfg(not(test))]
    { root.join("build").join("server-data").to_string_lossy().to_string() }
}

static CONFIG: OnceLock<Config> = OnceLock::new();
pub fn config() -> &'static Config { CONFIG.get_or_init(load) }

fn load() -> Config {
    let root = find_root();
    let file: Value = std::fs::read_to_string(root.join("config.json")).ok().and_then(|t| serde_json::from_str(&t).ok()).unwrap_or(Value::Null);
    let cs = |keys: &[&str]| cfg_path(&file, keys).and_then(|v| v.as_str()).map(|s| s.to_string());
    let built = std::fs::read_to_string(root.join("content").join("res_version.txt")).map(|s| s.trim().to_string()).unwrap_or_else(|_| "3.1.0".into());
    let native_root = std::env::var("MT_NATIVE_CDN_ROOT").map(PathBuf::from)
        .unwrap_or_else(|_| root.join(cs(&["nativeCdn", "root"]).unwrap_or_else(|| "build/native/cdn".into())));
    let download = cs(&["server", "downloadUrl"]).unwrap_or_else(|| "https://myturn.eclip5e.com/".into());
    let manifest = Path::new(env!("CARGO_MANIFEST_DIR"));
    Config {
        data_dir: PathBuf::from(env("MT_DATA_DIR", &default_data_dir(&root))),
        content_dir: PathBuf::from(env("MT_CONTENT_DIR", &root.join("content").to_string_lossy())),
        economy_file: PathBuf::from(env("MT_ECONOMY_FILE", &manifest.join("economy.json").to_string_lossy())),
        penumbra_url: env("MT_PENUMBRA_URL", if cfg!(test) { "http://127.0.0.1:18795" } else { "https://accounts.eclip5e.com" }),
        penumbra_app_id: env("MT_PENUMBRA_APP_ID", "000016"),
        admin_penumbra_ids: env("MT_ADMIN_PENUMBRA_IDS", "").split(',').filter_map(|x| x.trim().parse::<i64>().ok()).filter(|x| *x != 0).collect(),
        admin_port: envn("MT_ADMIN_PORT", 10823),
        session_ttl_hours: envn("MT_SESSION_TTL_HOURS", 24.0 * 7.0),
        usercenter_port: envn("MT_USERCENTER_PORT", 10819),
        game_port: envn("MT_GAME_PORT", 10820),
        ws_port: envn("MT_WS_PORT", cfg_path(&file, &["server", "wsPort"]).and_then(|v| v.as_u64()).unwrap_or(10822) as u16),
        ws_host: env("MT_WS_HOST", "0.0.0.0"),
        ws_path: env("MT_WS_PATH", "/ws"),
        public_game_host: env("MT_PUBLIC_GAME_HOST", "10.0.2.2"),
        public_game_port: envn("MT_PUBLIC_GAME_PORT", 10820),
        res_url: env("MT_RES_URL", &cs(&["cdn", "nativeUrl"]).unwrap_or_else(|| "http://127.0.0.1:10824/native/".into())),
        obb_url: env("MT_OBB_URL", ""),
        res_version: env("MT_RES_VERSION", &built),
        native_cdn_root: native_root,
        app_url: env("MT_APP_URL", &download),
        maintain_url: env("MT_MAINTAIN_URL", &download),
        server_id: envn("MT_SERVER_ID", 1),
        server_name: env("MT_SERVER_NAME", "Revival"),
        server_status: envn("MT_SERVER_STATUS", 1),
        skip_tutorial: env("MT_SKIP_TUTORIAL", "1") == "1",
        autoplay: env("MT_AUTOPLAY", "0") == "1",
        log_frames: env("MT_LOG_FRAMES", "1") == "1",
        max_frame: envn("MT_MAX_FRAME", 1024 * 1024),
        repo_root: root,
    }
}
