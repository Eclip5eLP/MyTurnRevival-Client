# The Unity port: how it works and how to change it

The port is My Turn 2.1 rebuilt in Unity 6.3 (`native/`), for Android and Windows. It replaces the old patched APK
(`client/`, `cdn/`): same server, same accounts, same package on Android. Server calls: [SERVER_API.md](SERVER_API.md).
Launching a release: [LAUNCH.md](LAUNCH.md). Lua mods: [LUA_MODS.md](LUA_MODS.md). Local server: [TEST_SERVER.md](TEST_SERVER.md).

Rule of thumb: the port is faithful to 2.1. Ported code does what the 2.1 binary does; every deviation is marked `REVIVAL:`
with the reason, and doubtful spots `PORT?:`. Check behaviour against the binary, not against memory (see "Checking against
2.1").

## Starting from scratch (new PC, lost files)

The repository has every source file, but not the game's assets: those are rebuilt from the original APKs by the tools
(`native/Assets/hotres/`, the Lua bindings, HybridCLR's data and TextMesh Pro's essentials are git-ignored and generated).
Nothing is lost when this PC is, **except two things that exist nowhere else. Keep backups of them:**

1. **`C:\Eclip5eDev\keys\`**: the Android release keystore (`myturn-release.jks`) with its `.password` file, plus
   `updater.key` / `manifest_ed25519.key`. Without the release key no new APK installs as an update of the current one:
   players would have to uninstall, which gives them a new device id and so a new save (unless they linked Penumbra). The
   path is read from `MyTurnRevival/client/keys/release_keystore.txt` (or `MT_KEYSTORE`).
2. **`fmodstudio20009.unitypackage`** (FMOD for Unity 2.00.09, the version 2.1 shipped). Its licence does not allow
   republishing it, and fmod.com may stop offering that old version.

The live server's player data lives on the server (its own backups), not here.

Then, in this order:

| Step | Command / action | Gives |
|---|---|---|
| 1. Tools | Unity 6000.3.29f1 with Android Build Support (incl. OpenJDK, SDK/NDK) and Windows Build Support (IL2CPP); Python 3.13 (`python -m venv .venv`, `pip install -r tools/requirements.txt`); Node 24 (`cd server && npm ci`); Visual Studio C++ build tools (IL2CPP on Windows) | |
| 2. Both repositories, side by side | `git clone https://github.com/Eclip5eLP/MyTurnRevival-Client` and the private `https://github.com/Eclip5eLP/MyTurnRevival` into the same parent folder | several tools read `../MyTurnRevival` (older APKs, the 2.1 binary dump) |
| 3. Original APKs | `python -I tools/fetch_apks.py` then `python -I tools/rebuild.py raw extracted` | `original/`, `raw/`, `extracted/2.1` (Lua, configs) |
| 4. The rip | `python -I tools/rip_assets.py` (downloads the pinned AssetRipper) and `python -I tools/native_rip_extra.py` | `work/rip/cn21`, `work/rip/live_extra` |
| 5. protoc | Google.Protobuf.Tools 3.21.12 (NuGet package) unpacked to `tools/bin/protoc/` (`tools/bin/protoc/windows_x64/protoc.exe`) | the protocol classes in the import |
| 6. FMOD | `python -I tools/native_fmod.py <path to fmodstudio20009.unitypackage>` | `native/Assets/Plugins/FMOD/` |
| 7. Unity setup | open `native/` in Unity once (HybridCLR comes from its git URL in `Packages/manifest.json`), then menu Revival -> Setup (`NativeBuild.Setup`: player settings, HybridCLR install, boot scene) | |
| 8. Import + build | `python -I tools/native_build.py --version 3.1.0-<n> --import --shell --dev` | `native/Assets/hotres/`, the Lua bindings, content and apps |

For release builds also see [LAUNCH.md](LAUNCH.md) (the keystore from point 1). Checking against the 2.1 binary needs
Il2CppDumper's output in the other repository ([BUILDING.md](BUILDING.md) step 3). A complete run of these steps on a clean
machine has not been done yet: expect to fix a path or two the first time, and update this list when you do.

## Architecture

```
app (shell, changes rarely)                content (updates in the game, no store release)
+--------------------------------+         +------------------------------------------------+
| Unity player + IL2CPP           |         | Game.dll        game code (HybridCLR, interpreted)|
| HybridCLR runtime               |  loads  | aot/*.dll       AOT metadata for generics          |
| Revival.Shell.Boot (Shell.asmdef)| ------> | assets/hotres/*  asset bundles (UI, art, cfg, Lua)  |
| a content snapshot (StreamingAssets)|      | updateFiles     file list with md5 (the updater)  |
+--------------------------------+         | manifest.json   version, minShell                 |
                                           +------------------------------------------------+
```

- **Shell** (`native/Assets/Shell/`): the only code compiled into the app. `Boot.cs` shows the cover picture, installs the
  content snapshot, reads the CDN's `manifest.json`, loads the AOT metadata and `Game.dll` with HybridCLR and calls
  `Revival.Game.Entry.Start`. `Boot.ShellVersion` (now 6) is the app's version: app version `3.1.<ShellVersion>`, Android
  versionCode `31000 + ShellVersion`.
- **Content** (everything else): the game code (`Game.dll`, built from `native/Assets/Game/`), the Lua scripts, configs and
  every asset, as AssetBundles. Built per platform into `native/Build/cdn/native/<Platform>/`. Players get it through the
  game's own in-app updater, so most changes need no new app.
- **Snapshot**: each app ships the content it was built with that the game needs before the first download (code, Lua,
  configs, login screen, common UI: `snapshot.txt`, about 70 MB). That is why the login screen and its buttons work on a
  fresh install.

## Start-up

1. Unity's splash: the Feiyu and Eclip5e logos (`Assets/Shell/Splash/`, set by `NativeBuild.ApplySplash`; no Unity logo).
2. `Boot`: cover picture (the login background) so there is no grey gap.
3. CDN address: `-cdn <url>` on the command line, else `Resources/shell_cdn.txt` (baked by the build's `--cdn`), else
   `Boot.DefaultCdn` (the local dev CDN). The shell adds `<Platform>/`.
4. Snapshot install: on the first start of a new app build (`PlayerPrefs RevivalSnapshot` = content version + shell
   version differs) the update folder `persistentDataPath/Assetbundles/Android` is emptied and refilled from the app's
   snapshot. This also clears the old Unity 2018 APK's downloads when the port is installed over it.
5. `manifest.json` from the CDN: the current content version and `minShell`. An app older than `minShell` stops with
   "this version of the app is too old". Offline: plays what it has.
6. HybridCLR loads `aot/*.dll` (metadata) and the newest `Game.dll` (downloaded, else the snapshot's); `Entry.Start`.
7. The original boot (`MainScene`, ported): managers, configs, Lua (`LuaManager.Init`), server list, login screen.
8. The login screen's start button runs the original updater (`CheckDownloadMgr`): compares the server's content version,
   downloads changed files listed in `updateFiles`. When `Game.dll` changed the app restarts itself once
   (`Entry.RestartApp`, Windows with the original restart dialog).
9. `loginWeb` (HTTP) gives a save id and session token, then the game socket logs in (1002).

Server address: `-gameServer <url>` on the command line, else `server.txt` in the content (the build's `--server`), else
the local test server (`RevivalConfig`). The game socket goes over WebSocket (`RevivalNet`, `wss://<host>/ws`) like the
old APK, or TCP to a local server.

## Where things are

| Path | What |
|---|---|
| `native/Assets/Shell/` | the shell (Boot, splash pictures, app icons, `Resources/shell_cdn.txt`) |
| `native/Assets/Game/Entry/` | `Entry.cs` (start, test hooks, `GameCodeVersion`), `RevivalConfig.cs` (server address), `RevivalNet.cs` (WebSocket) |
| `native/Assets/Game/Ported/Assembly-CSharp/` | the 2.1 game code, ported method by method from the arm64 binary |
| `native/Assets/Game/Ported/firstpass/` | the 2.1 plugin/firstpass code |
| `native/Assets/Game/Revival/` | revival features in C#: ranked mode, boss mode, name badges, battle maps, lobbies, Circle filter, mail choices, link account, ... (one file each, purpose in its header) |
| `content/native/` | our own hero art, effects, maps, pictures ([its README](../content/native/README.md)) |
| `content/lua/Lobby.lua`, `native/Assets/Game/Revival/BattleRooms.cs` | battle posts and custom lobbies (the server's lobbies.ts; notes in the main repo's docs/SOCIAL.md) |
| `native/Assets/Game/LuaWrap/` | tolua bindings (generated by `NativeBuild.GenLua`) |
| `native/Assets/hotres/` | the imported assets (ripped from the 2.1 APKs, `tools/native_import.py`), incl. `lua/` |
| `native/Assets/Editor/NativeBuild.cs` | the build: content, shell, splash, icons, app identity, Lua wraps |
| `content/lua/` | revival Lua modules (live in unused script slots, `cdn/build.py LUA_SLOTS`) |
| `content/` (rest) | config patches, language texts, English pictures, notices |
| `server/` | copy of the game server |
| `tools/native_*.py` | import, build, fonts, tolua export list |

## Building

```
python -I tools/native_build.py --version 3.1.0-<n>                       content only, both platforms, local server
python -I tools/native_build.py --version 3.1.0-<n> --shell --dev         + development apps (log console)
python -I tools/native_build.py --version 3.1.0-<n> --import              re-import the rip and regenerate Lua wraps first
python -I tools/native_build.py ... --platforms android                   one platform (android, win64)
```

- `--server <url>` / `--cdn <url>`: the server baked into the content / the CDN baked into the apps. Without them they point
  at the local test server and dev CDN. Release builds: see [LAUNCH.md](LAUNCH.md) (`--package com.eclip5e.myturn --sign`).
- Lua / config only: `tools/native_fast_update.py` (seconds, no Unity; LAUNCH.md "Updates").
- A content build takes ~6 minutes per platform, a shell build ~25 (it rebuilds the content and HybridCLR's AOT data).
  Batch changes and build once.
- Bump `Entry.GameCodeVersion` whenever game code changes: the log shows it (`[Game] content ..., code p1-NN`), so you can
  see which code a device runs.
- Logs: `work/logs/build_*.log`, `work/logs/unity_<step>_<platform>.log` (Unity's own; `error CS` lines fail the build).
- Dev CDN for tests: `python -m http.server 10824 --bind 127.0.0.1 --directory native/Build/cdn`.

Shell changes (anything in `Assets/Shell/`, HybridCLR or engine settings, new AOT generic uses the content needs) require a
new app: bump `Boot.ShellVersion`, build with `--shell` and ship the apps; content built afterwards requires that shell.

## Running and testing

- Windows: `native/Build/shell/StandaloneWindows64/MyTurnRevival.exe -gameServer http://127.0.0.1:10819`. Never pass
  `-force-d3d12` / `-vulkan` (Unity pops a dialog). Logs: `%USERPROFILE%\AppData\LocalLow\Eclip5e\My Turn Revival\Player.log`.
- Android emulator: `adb shell "am start -n com.eclip5e.myturn/com.unity3d.player.UnityPlayerGameActivity -e unity \"-gameServer http://10.0.2.2:10819 -cdn http://127.0.0.1:10824/native/\""`
  (`-e unity` is Unity's command line; quote it for the device shell). Logs: `adb logcat -s Unity`.
- The emulator's network corrupts big downloads from `10.0.2.2` now and then (bytes dropped). Use `adb reverse tcp:10824
  tcp:10824` and `-cdn http://127.0.0.1:10824/native/` for the CDN.
- Test hooks (any build): `-luaExec <code>` runs Lua once the lobby is up (Unity's argument parser drops single quotes: use
  `[[...]]` strings or load a file: `loadstring(io.open([[/sdcard/Android/data/<pkg>/files/t.lua]]):read([[*a]]))()`;
  `print` is silent, use `Debugger.Log`), `-luaTrace` logs Lua errors with tracebacks, `-autoLogin`, `-autoClick`, `-shot`
  (see `Entry.cs`).
- Server tests: `cd server && npx tsx tools/test_<area>.ts` (e.g. `test_link_window.ts`).

## How to change things

### Fix or change game code (C#)
1. Find the ported class in `Ported/Assembly-CSharp/` (same namespace and name as 2.1; `dump.cs` lists them).
2. Change it; mark the change `// REVIVAL: <why>` and keep the original behaviour described if it differs.
3. Bump `GameCodeVersion`, content build, test. No new app needed.

### Add a revival feature in C#
Put it in `native/Assets/Game/Revival/` (namespace `Revival.Game`) and call it from the ported code with a one-line
`REVIVAL:` hook. Inside `namespace Revival.Game`, write `global::Game.Manager...` for the game's namespaces. Examples:
`RankedMode.cs` (a mode with its own server messages), `NameBadges.cs` (registry Lua can extend), `PreLink.cs` (HTTP from the
login screen, UI in Lua).

### A new server message (revival ids 9100-9199)
- Server: define the proto inline (`protobuf.parse(PROTO, root)`), `on(91NN, handler)`, `s.send(91NN, body, {uid})`
  (`linkwindow.ts`, `rankedmode.ts`). Document it in [SERVER_API.md](SERVER_API.md).
- Client, Lua: `RevivalUI.Proto(protoText, name, {[91NN] = 'response91NN'})`, `RevivalUI.On('response91NN', fn)`,
  `RevivalUI.Send(91NN, 'Protocol.request91NN', tbl)`.
- Client, C#: encode by hand and send with `PBNetMgr.LuaSendMessage` (`RankedMode.cs`); receive in Lua or register a
  handler.

### Lua
- Revival modules live in `content/lua/` and run as managers (`content/lua/Module.lua`). A new file needs a free slot: an
  unused original script it replaces (`cdn/build.py LUA_SLOTS`), and its `require` name in `Module.lua`.
- The import copies them into `native/Assets/hotres/lua/` (`native_import.py` step 2a). For a quick change without a full
  import, copy the file over its slot (`hotres/lua/socket/http.lua.bytes` for `LinkAccount.lua`, `ftp` RevivalUI, `tp`
  Guild, `url` Lobby, `headers` Boss, `Timeline` HomeHero) and content build. Simplest for Lua and config: `tools/native_fast_update.py` does both
  (the slot in the project and the live bundles) without Unity.
- Screen hooks, name badges, extra types: [LUA_MODS.md](LUA_MODS.md).
- A C# type Lua needs: add it to `REVIVAL` in `tools/native_tolua_settings.py` (and `CustomSettings.cs`), run
  `NativeBuild.GenLua` (or `--import`). tolua cannot export `const char` (use a string property).

### Assets
- Battle maps of our own: `content/native/maps/<Name>/` (an original map's four textures repainted + `map.json` for its props; see
  `tools/native_maps.py`), a `Cfg_BattleScene` row and a map item. Also made by `tools/native_fast_update.py`, without Unity.
- Hero art of our own: `content/native/heroes/<H###_S#>/` (battle poses, their size and hit points, hero page, portrait) for an original
  skin or a new one, see `tools/native_heroes.py`. Also made by the fast update, and put in again by it after a full content build.
- Prefabs fixed in the project: one Unity content build kept aside, then `native_fast_update.py --take <its folder> <bundles>` ships only those.
- New pictures: `content/native/pictures/<folder>/<Name>.png` (any size), then config rows can name
  `Assets/HotRes/SglPic/<folder>/<Name>.png`. `tools/native_fast_update.py` makes their bundles in seconds, without Unity.
- Pictures that replace ripped ones: `content/native/sprites/<Sprite>.png` (same size, inside its atlas),
  `content/images_replace/<bundle>.png`, English versions `content/images_en/`. Then `--import`.
- App icon: `native/Assets/Shell/Icon/` (`app_icon.png` 1024, adaptive `app_icon_foreground/background.png` 432).
- Splash logos: `native/Assets/Shell/Splash/splash_1.png`, `splash_2.png`. Both are shell assets: new app.
- Fonts: the game fonts get zero-width glyphs for the name-badge characters (`tools/native_fonts.py`, import step 6d).

### Voice languages
Settings offers Japanese (default, complete) and English: the recordings of the 2019 English version (0.7.0), 340 lines of 45
heroes. Which lines: [VOICE_EN.md](VOICE_EN.md).

- **Offered languages**: `supportVLangPort` in `content/cfg_patches/Cfg_GlobalConfig_Json.json` (`name,short|name,short`, first =
  default and fallback). Not 2.1's `supportVLang`: the old APK and port code before p1-91 read that one and would offer
  English without the clips or the fallback (e.g. after a fast update from this repository).
- **Clips**: `tools/native_voice_en.py` (import step 6e) copies them from `../MyTurnRevival/extracted/350015/vocal/vocal_en` into
  `native/Assets/hotres/vocal/vocal_en` under their 2.1 names (`content/native/voice_en.json`), one bundle each, like `vocal_ja`.
  They are `.wav` files, so they need no `AssetNames.json` entry.
- **Fallback**: `LanguageMgr.GetLanguageVoice` plays the Japanese clip when the content has no English one
  (`AssetBundleManager.RevivalInContent`, i.e. `assetmap.tsv`).
- **Subtitles**: voice subtitles are ordinary `Cfg_Language` texts (same key as the voice id). The recordings say other words than
  our translation of the Japanese lines, so `content/lang/vlang_en.json` has the official 0.7 wording; `cdn/build.py` adds it as
  rows `<key>_vlang_en`, and `LanguageMgr.GetLanguage` uses it while game and voices are both English. Edit the texts there
  (a fast update ships them); `--data` regenerates the file from the 0.7 tables.

### Login, accounts, linking
- Device key = `uuid || phoneUuid` (`SystemInfo.deviceUniqueIdentifier`, a hash of Android's ANDROID_ID, which depends on
  the signing key: the port must be signed with the live APK's key to keep accounts).
- Link Account: Settings (`UISettingsLayer`, Lua window, messages 9110-9113) and the login screen (`LoginLayer` account
  button -> `PreLink.cs` -> `preLink`/`preLinkState`). Rules: `server/src/link.ts`, `linkwindow.ts`.

## Checking against 2.1

The 2.1 binary and its dump live in the main repo (`MyTurnRevival/`):

```
.venv/Scripts/python.exe -X utf8 tools/il2cpp_disasm.py raw/apk_2.1_unpacked/lib/arm64-v8a/libil2cpp.so work/il2cpp_2.1 <Class$$Method | 0xADDR> [n]
.venv/Scripts/python.exe -X utf8 tools/il2cpp_xref.py   raw/apk_2.1_unpacked/lib/arm64-v8a/libil2cpp.so work/il2cpp_2.1 <0xADDR | name>
```

`work/il2cpp_2.1/dump.cs` has every method's RVA; `stringliteral.json` the string literals (attribute arguments such as
`[EventMethod]` names are C strings in the binary instead: read them at the address the attribute generator loads).
Run these without `-I` (they import each other).

## Things that are easy to trip over

- An app only knows the content it was built with until it updates: features meant for the login screen must be in the
  shipped snapshot, so ship a new app when they change.
- `content build` without `--server` points the content at the local server.
- The original updater keeps a code update pending until the restart; run tests after the restart (the log line
  `[Game] ... code p1-NN` says which code runs).
- Lua errors in a handler are caught (`[RevivalHooks]`, `[LinkAccount]` log lines); tolua's "GetMissMetaReference"
  warnings mean a type without a Lua binding was pushed and are harmless.
- `BinaryFormatter` files written by the Unity 2018 APK cannot be read by the port (other assembly); see
  `NoticeController.LoadNoticeEntity`.

## Tap a player to open the profile

`Revival/ProfileTap.cs`: `Attach(label or picture, userId, row)` lays an invisible area over it, as the last child of `row`; `Open(userId)` from C# and Lua
(`RevivalUI.Profile`, `RevivalUI.ProfileArea`). New views that show a player should use it. Ids below 10000 (computer opponents) never open.

## Effects, choices and extra cards of our own

- `content/native/effects/<Name>/effect.json` (+ pictures): a battle effect made from an original one (`tools/native_effects.py`: textures, tint, ribbon colours, size, life, hidden parts).
  Part of the fast update, no Unity. Additive layers add up quickly: keep tints below about 0.5 or the picture turns white.
- `Revival/ExChoice.cs`: an EX that asks for one of several cards first sends the EX at once, without a target selection; the animation follows the choice (server: `afterChooseEffect`).
- `Revival/ExtraCards.cs`: the "i" of the deck contents shows any number of generated cards up to four; config: `derivedSkill` of the hero and its talents, skill_type 4 or 7.
- `Revival/StateCardText.cs`: a card with `stateSkillTarget` shows the text `<skillDesc_language>_<state id>` (if there is one) while that state is on its hero.
- `AudioMgr.PlayLine(path, words, callback)`: a spoken line with its text; without a recording it lasts as long as it takes to read. Use it wherever a line and its text go together.
- `Revival/MailChoice.cs`: claiming a mail with a choice box or Madust opens the picker. `UISelectAwardLayer`: a list of skins gets 7 x 2 small cards per page, made one per frame.
