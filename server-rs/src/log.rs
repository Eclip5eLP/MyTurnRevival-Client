use chrono::Utc;
fn ts() -> String { Utc::now().format("%H:%M:%S%.3f").to_string() }
pub fn info(m: &str) { println!("{} [info] {}", ts(), m); }
pub fn warn(m: &str) { eprintln!("{} [warn] {}", ts(), m); }
pub fn http(m: &str) { println!("{} [http] {}", ts(), m); }
pub fn game(m: &str) { println!("{} [game] {}", ts(), m); }
#[macro_export]
macro_rules! winfo { ($($a:tt)*) => { $crate::log::info(&format!($($a)*)) } }
#[macro_export]
macro_rules! wwarn { ($($a:tt)*) => { $crate::log::warn(&format!($($a)*)) } }
#[macro_export]
macro_rules! whttp { ($($a:tt)*) => { $crate::log::http(&format!($($a)*)) } }
#[macro_export]
macro_rules! wgame { ($($a:tt)*) => { $crate::log::game(&format!($($a)*)) } }
