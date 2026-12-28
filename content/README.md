# Game content

What the port ships; `tools/native_fast_update.py` puts it into the game (docs/LAUNCH.md "Updates"). Most of it is synced from the main repository; de / ja texts, some Lua and `native/` are kept here.
Parts marked "old APK" only matter for the retired patched client.

- `res_version.txt` (old APK; the port has its own version, `3.1.0-p1.<n>`): content version, `3.0.x` since 2026-11-27 (was `2.1.1-rNN`). Test builds: append `-rN` and keep counting (3.0.1-r1, -r2, ...); a release
  to players gets a clean new version (3.0.2). Shown on the login screen as `v<version>`. Written into `Cfg_GlobalConfig.version` inside the shipped `cfg.bundle` and served by the
  usercenter as `resVersion`. The client wipes its downloads if the two differ (`CheckResVersionError`), and it only checks for updates when
  `resVersion` changes, so **bump this for every content release**.
- `cfg_patches/<TableName>.json`: merge patches for the config tables in `cfg.bundle` (`Cfg_*_Json`). Top-level keys are row ids: an object adds or
  replaces the row, `null` deletes it, and `_comment` is ignored. The base tables come from the 2.1 client (`extracted/2.1/cfg/`).

- `cfg_tables.json`: whole-table rules. `empty` lists tables shipped as `{}` (e.g. leaked per-account compensation lists); `minify` strips JSON whitespace.
  r2: config text 34.4 MB → 15.9 MB, cfg.bundle 4.4 → 2.1 MB.
- `lua/<Name>.lua`: whole-file replacements for scripts in `lua.bundle` (2.1 Lua + our fixes). Start from `extracted/2.1/lua/TextAsset/<Name>.lua`
  and mark changes with `-- revival:`. Current: `NoticeUIPanel.lua` (CN 1.6 notice prefab has no unread dot), `Module.lua` (adds the revival managers).
  New scripts take the slot of an unused 2.1 script (`LUA_SLOTS` in cdn/build.py): `HomeHero.lua` -> `Timeline.lua`
  (lobby home character; required as `Utility/Timeline`), `RankedMode.lua` -> `mbox.lua` (socket/mbox.lua, required as
  `Socket/mbox`; Ranked card + scrolling mode panel), `StaffBadge.lua` -> `smtp.lua` (socket/smtp.lua, required as
  `Socket/smtp`; staff badges next to player names, see server/src/names.ts), `RevivalUI.lua` -> `ftp.lua` (`Socket/ftp`; shared
  helpers for Lua-built screens + the dev Lua console), `LinkAccount.lua` -> `http.lua` (`Socket/http`; Settings -> Link Account,
  server/src/linkwindow.ts), `Guild.lua` -> `tp.lua` (`Socket/tp`; guilds, server/src/guild.ts), `Lobby.lua` -> `url.lua` (battle posts, custom lobbies), `Boss.lua` -> `headers.lua` (Boss Battles).
- `images_replace/<bundle>.png`: replaces the picture inside that image bundle (same size), e.g. the light guild emblems
  (tools/make_guild_emblems.py).
- `notices.json`: in-game notice board (`/usercenter/getNewNotify`), re-read on every request. All values are strings.
- `ui_text.json` (old APK): English for CJK text baked into the CN 1.6 UI prefabs that has no exact `Cfg_Language` match (applied in the ui bundle pass).
- `ui_field_defaults.json` (old APK): array sizes for `tools/ui_fill_fields.py` (see docs/LOG.md "UI field gap").
- `splash/splash_2.png` (old APK): the second boot logo (revival notice, drawn by `tools/make_splash.py`); `client/build.py` swaps it into the
  APK's `data.unity3d` (Texture2D `splash_2`). The Feiyu logo (`splash_1`) is kept. Changing it needs an APK rebuild, not a CDN one.
- `native/`: our own hero art, effects, battle maps and pictures ([README](native/README.md)).
