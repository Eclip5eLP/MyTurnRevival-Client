# Game content (source of truth for what we ship)

- `res_version.txt`: content version, `3.0.x` since 2026-11-27 (was `2.1.1-rNN`). Test builds: append `-rN` and keep counting (3.0.1-r1, -r2, ...); a release
  to players gets a clean new version (3.0.2). Shown on the login screen as `v<version>`. Written into `Cfg_GlobalConfig.version` inside the shipped `cfg.bundle` and served by the
  usercenter as `resVersion`. The client wipes its downloads if the two differ (`CheckResVersionError`), and it only checks for updates when
  `resVersion` changes, so **bump this for every content release**.
- `cfg_patches/<TableName>.json`: merge patches for the config tables in `cfg.bundle` (`Cfg_*_Json`). Top-level keys are row ids: an object adds or
  replaces the row, `null` deletes it, and `_comment` is ignored. The base tables come from the 2.1 client (`build/extracted/2.1/cfg/`).

Build: `tools\native_build.ps1 -Version <v> -Import` (imports the content and builds the bundles), or `tools\pipeline.ps1 fastupdate` for config only.
- `cfg_tables.json`: whole-table rules. `empty` lists tables shipped as `{}` (e.g. leaked per-account compensation lists); `minify` strips JSON whitespace.
  r2: config text 34.4 MB → 15.9 MB, cfg.bundle 4.4 → 2.1 MB.
- `images_replace/<bundle>.png`: replaces the picture inside that image bundle (same size), e.g. the light guild emblems
 .
- `notices.json`: in-game notice board (`/usercenter/getNewNotify`), re-read on every request. All values are strings.
- `ui_text.json`: English for CJK text baked into the CN 1.6 UI prefabs that has no exact `Cfg_Language` match (applied in the ui bundle pass).
- `splash/splash_2.png`: the second boot logo (revival notice); the shell build uses it as the
  APK's `data.unity3d` (Texture2D `splash_2`). The Feiyu logo (`splash_1`) is kept. Changing it needs an APK rebuild, not a CDN one.
