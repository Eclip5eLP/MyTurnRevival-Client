# The Unity port: how it works and how to change it

The port is My Turn 2.1 rebuilt in Unity 6.3 (`native/`), for Android and Windows. It replaces the old patched APK
(`client/`, `cdn/`): same server, same accounts, same package on Android. Server calls: [SERVER_API.md](SERVER_API.md).
Launching a release: [LAUNCH.md](LAUNCH.md). Revival modules: [MODULES.md](MODULES.md). Local server: [TEST_SERVER.md](TEST_SERVER.md).

Rule of thumb: the port is faithful to 2.1. Ported code does what the 2.1 binary does; every deviation is marked `REVIVAL:`
with the reason, and doubtful spots `PORT?:`. Check behaviour against the binary, not against memory (see "Checking against
2.1").

## Starting from scratch (new PC, lost files)

The repository has every source file, but not the game's assets: those are rebuilt from the original APKs by the tools
(`native/Assets/hotres/`, HybridCLR's data and TextMesh Pro's essentials are git-ignored and generated).
Nothing is lost when this PC is, **except two things that exist nowhere else. Keep backups of them:**

1. **`C:\Eclip5eDev\keys\`**: the Android release keystore (`myturn-release.jks`) with its `.password` file, plus
   `updater.key` / `manifest_ed25519.key`. Without the release key no new APK installs as an update of the current one:
   players would have to uninstall, which gives them a new device id and so a new save (unless they linked Penumbra). The
   path is read from `MyTurnRevival/client/keys/release_keystore.txt` (or `MT_KEYSTORE`).
2. **The FMOD for Unity package** (`FMOD for Unity 202.unitypackage`: Asset Store -> Package Manager -> My Assets -> download;
   it lands in `%APPDATA%\Unity\Asset Store-5.x\FMOD\`; the same package is on fmod.com). 2.1 shipped FMOD 2.00.09; the port runs
   2.02, which loads the 2.00 banks and migrates the original settings. Its licence does not allow republishing it.

The live server's player data lives on the server (its own backups), not here.

Then, in this order:

| Step | Command / action | Gives |
|---|---|---|
| 1. Tools | Unity 6000.3.29f1 with Android Build Support (incl. OpenJDK, SDK/NDK) and Windows Build Support (IL2CPP); Node.js 22 or newer (`cd server && npm ci`); Visual Studio C++ build tools (IL2CPP on Windows) | |
| 2. Both repositories, side by side | `git clone https://github.com/Eclip5eLP/MyTurnRevival-Client` and the private `https://github.com/Eclip5eLP/MyTurnRevival` into the same parent folder | several tools read `../MyTurnRevival` (older APKs, the 2.1 binary dump) |
| 3. Original APKs | `tools\pipeline.ps1 fetch` then `tools\pipeline.ps1 unpack` | `original/`, `raw/`, `build/extracted/2.1` (configs) |
| 4. The rip | `tools\pipeline.ps1 rip` (downloads the pinned AssetRipper) and `tools\pipeline.ps1 ripextra` | `build/work/rip/cn21`, `build/work/rip/live_extra` |
| 5. protoc | Google.Protobuf.Tools 3.21.12 (NuGet package) unpacked to `tools/bin/protoc/` (`tools/bin/protoc/windows_x64/protoc.exe`) | the protocol classes in the import |
| 6. FMOD | `tools\pipeline.ps1 fmod -package <path to the FMOD for Unity .unitypackage>` | `native/Assets/Plugins/FMOD/` |
| 7. Unity setup | open `native/` in Unity once (HybridCLR comes from its git URL in `Packages/manifest.json`), then menu Revival -> Setup (`NativeBuild.Setup`: player settings, HybridCLR install, boot scene) | |
| 8. Import + build | `tools\native_build.ps1 -Version 3.1.0-<n> -Import -Shell -Dev` | `native/Assets/hotres/`, content and apps |

Two things about these steps: (1) `pipeline.ps1 fmod` / `import` switch `Game.asmdef` off while they run (a define constraint that is never
set) and restore it afterwards, because Unity batch mode does not run a step while `Game` has compile errors and these two steps
create the code `Game` needs (FMOD, `Game/Generated`). (2) Unity's Mono ignores Windows long-path support and the rip has paths of
about 220 characters below its root: keep the repository at a short path (or map it, `subst R: "<repo>"`, and run the tools from
`R:\`), or the import stops with a DirectoryNotFoundException.

For release builds also see [LAUNCH.md](LAUNCH.md) (the keystore from point 1). Checking against the 2.1 binary needs
Il2CppDumper's output in the other repository ([BUILDING.md](BUILDING.md) step 3). A complete run of these steps on a clean
machine has not been done yet: expect to fix a path or two the first time, and update this list when you do.

## Architecture

```
app (shell, changes rarely)                content (updates in the game, no store release)
+--------------------------------+         +------------------------------------------------+
| Unity player + IL2CPP           |         | Game.dll        game code (HybridCLR, interpreted)|
| HybridCLR runtime               |  loads  | aot/*.dll       AOT metadata for generics          |
| Revival.Shell.Boot (Shell.asmdef)| ------> | assets/hotres/*  asset bundles (UI, art, cfg)  |
| a content snapshot (StreamingAssets)|      | updateFiles     file list with md5 (the updater)  |
+--------------------------------+         | manifest.json   version, minShell                 |
                                           +------------------------------------------------+
```

- **Shell** (`native/Assets/Shell/`): the only code compiled into the app. `Boot.cs` shows the cover picture, installs the
  content snapshot, reads the CDN's `manifest.json`, loads the AOT metadata and `Game.dll` with HybridCLR and calls
  `Revival.Game.Entry.Start`. `Boot.ShellVersion` (now 6) is the app's version: app version `3.1.<ShellVersion>`, Android
  versionCode `31000 + ShellVersion`.
- **Content** (everything else): the game code (`Game.dll`, built from `native/Assets/Game/`), configs and
  every asset, as AssetBundles. Built per platform into `build/native/cdn/<Platform>/`. Players get it through the
  game's own in-app updater, so most changes need no new app.
- **Snapshot**: each app ships the content it was built with that the game needs before the first download (code,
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
7. The original boot (`MainScene`, ported): managers, configs, the revival modules (`RevivalModules.Boot`), server list, login screen.
8. The login screen's start button runs the original updater (`CheckDownloadMgr`): compares the server's content version,
   downloads changed files listed in `updateFiles`. When `Game.dll` changed the app restarts itself once
   (`Entry.RestartApp`, Windows with the original restart dialog).
9. `loginWeb` (HTTP) gives a save id and session token, then the game socket logs in (1002).

Server address: `-gameServer <url>` on the command line, else `server.txt` in the content (the build's `--server`), else
the local test server (`RevivalConfig`). The game socket goes over WebSocket (`RevivalNet`, `wss://<host>/ws`) like the
live APK, or TCP to a local server.

## Where things are

| Path | What |
|---|---|
| `native/Assets/Shell/` | the shell (Boot, splash pictures, app icons, `Resources/shell_cdn.txt`) |
| `native/Assets/Game/Entry/` | `Entry.cs` (start, test hooks, `GameCodeVersion`), `RevivalConfig.cs` (server address), `RevivalNet.cs` (WebSocket) |
| `native/Assets/Game/Ported/Assembly-CSharp/` | the 2.1 game code, ported method by method from the arm64 binary |
| `native/Assets/Game/Ported/firstpass/` | the 2.1 plugin/firstpass code |
| `native/Assets/Game/Revival/` | the revival modules in C# (`Core/`, `Guild/`, `Notice/`, `Boss*`, `HomeHero`, `LinkAccount`, `RankedMode`, `StaffBadges`, `NameBadges`, `PreLink`, `DropdownFit`) |
| `native/Assets/hotres/` | the imported assets (ripped from the 2.1 APKs, `Revival.Pipeline.Import`) |
| `native/Assets/Editor/NativeBuild.cs` | the build: content, shell, splash, icons, app identity |
| `config.json` (repo root) | CDN/server/download URLs: defaults for `tools/native_build.ps1` and `NativeBuild` (baked into the shell/content); `-Cdn`/`-Server` override |
| `content/` (rest) | config patches, language texts, English pictures, notices |
| `server/` | the game server (Node.js/TypeScript; shared with the old APK) |
| `native/Assets/Editor/Pipeline/` | the import and content tools (C#, run by `tools/pipeline.ps1`); `tools/native_build.ps1` drives the builds |

## Building

```
tools\native_build.ps1 -Version 3.1.0-<n>                                content only, both platforms, local server
tools\native_build.ps1 -Version 3.1.0-<n> -Shell -Dev                    + development apps (log console)
tools\native_build.ps1 -Version 3.1.0-<n> -Import                         re-import the rip first
tools\native_build.ps1 ... -Platforms android                            one platform (android, win64)
```

- `--server <url>` / `--cdn <url>`: the server baked into the content / the CDN baked into the apps. Without them they point
  at the local test server and dev CDN. Release builds: see [LAUNCH.md](LAUNCH.md) (`--package com.eclip5e.myturn --sign`).
- Config only: `tools\pipeline.ps1 fastupdate` (seconds, no Unity; LAUNCH.md "Later updates").
- A content build takes about 2.5 minutes per platform when little changed (147 s measured on Windows; 4-6 minutes with cold caches, e.g. after a
  Game.dll change or an Unity restart), a shell build ~25 (it rebuilds the content and HybridCLR's AOT data; not re-measured). Each step logs
  `[NativeBuild][time] <step>: <s>`, and `tools\native_build.ps1` prints them. After a fresh checkout or a big re-import the compression pass reimports the
  changed assets in one batch (before it refreshed Unity's database once per asset, hours for all of hotres). To prove a build change left the
  output alone, compare `updateFiles` before and after with `tools\compare_lists.ps1 -SkipFirstLine`.
  Batch changes and build once.
- Bump `Entry.GameCodeVersion` whenever game code changes: the log shows it (`[Game] content ..., code p1-NN`), so you can
  see which code a device runs.
- Logs: `build/work/logs/build_*.log`, `build/work/logs/unity_<step>_<platform>.log` (Unity's own; `error CS` lines fail the build).
- Dev CDN for tests: any static file server on `build/native/cdn` (the test server's `nativeCdn` setting can serve it, see TEST_SERVER.md).

Shell changes (anything in `Assets/Shell/`, HybridCLR or engine settings, new AOT generic uses the content needs) require a
new app: bump `Boot.ShellVersion`, build with `--shell` and ship the apps; content built afterwards requires that shell.

## Running and testing

- Windows: `build/native/shell/StandaloneWindows64/MyTurnRevival.exe -gameServer http://127.0.0.1:10819`. Never pass
  `-force-d3d12` / `-vulkan` (Unity pops a dialog). Logs: `%USERPROFILE%\AppData\LocalLow\Eclip5e\My Turn Revival\Player.log`.
- Android emulator: `adb shell "am start -n com.eclip5e.myturn/com.unity3d.player.UnityPlayerGameActivity -e unity \"-gameServer http://10.0.2.2:10819 -cdn http://127.0.0.1:10824/native/\""`
  (`-e unity` is Unity's command line; quote it for the device shell). Logs: `adb logcat -s Unity`.
- The emulator's network corrupts big downloads from `10.0.2.2` now and then (bytes dropped). Use `adb reverse tcp:10824
  tcp:10824` and `-cdn http://127.0.0.1:10824/native/` for the CDN.
- Test hooks (any build): `-autoLogin`, `-autoClick`, `-shot` (see `Entry.cs`).
- Server tests: `cd server && npm test`.

## How to change things

### Fix or change game code (C#)
1. Find the ported class in `Ported/Assembly-CSharp/` (same namespace and name as 2.1; `dump.cs` lists them).
2. Change it; mark the change `// REVIVAL: <why>` and keep the original behaviour described if it differs.
3. Bump `GameCodeVersion`, content build, test. No new app needed.

### Add a revival feature in C#
Put it in `native/Assets/Game/Revival/` (namespace `Revival.Game`) and call it from the ported code with a one-line
`REVIVAL:` hook. Inside `namespace Revival.Game`, write `global::Game.Manager...` for the game's namespaces. Examples:
`RankedMode.cs` (a mode with its own server messages), `NameBadges.cs` (a registry other modules can extend), `PreLink.cs` (HTTP from the
login screen). A module is a `[RevivalModule]` class, see [MODULES.md](MODULES.md).

### A new server message (revival ids 9100-9199)
- Server: define the proto inline (`protobuf.parse(PROTO, root)`), `on(91NN, handler)`, `s.send(91NN, body, {uid})`
  (`linkwindow.ts`, `rankedmode.ts`). Document it in [SERVER_API.md](SERVER_API.md).
- Client: encode with `PbWriter` and send with `RevivalMsgs.Send(91NN, body, ...)`; receive with a `[RevivalMsg(91NN)]` method
  that reads a `PbMsg` (`RankedMode.cs`).

### Assets
- Battle maps of our own: `content/native/maps/<Name>/` (an original map's four textures repainted + `map.json` for its props; see
  `tools/native_maps.py`), a `Cfg_BattleScene` row and a map item. Also made by `tools/native_fast_update.py`, without Unity.
- Prefabs fixed in the project: one Unity content build kept aside, then `native_fast_update.py --take <its folder> <bundles>` ships only those.
- New pictures: `content/native/pictures/<folder>/<Name>.png` (any size), then config rows can name
  `Assets/HotRes/SglPic/<folder>/<Name>.png`. `tools/native_fast_update.py` makes their bundles in seconds, without Unity.
- Pictures that replace ripped ones: `content/native/sprites/<Sprite>.png` (same size, inside its atlas),
  `content/images_replace/<bundle>.png`, English versions `content/images_en/`. Then `--import`.
- App icon: `native/Assets/Shell/Icon/` (`app_icon.png` 1024, adaptive `app_icon_foreground/background.png` 432).
- Splash logos: `native/Assets/Shell/Splash/splash_1.png`, `splash_2.png`. Both are shell assets: new app.
- Fonts: the game fonts get zero-width glyphs for the name-badge characters (`Fonts`, import step 6d).

### Voice languages
Settings offers Japanese (default, complete) and English: the recordings of the 2019 English version (0.7.0), 340 lines of 45
heroes. Which lines: [VOICE_EN.md](VOICE_EN.md).

- **Offered languages**: `supportVLangPort` in `content/cfg_patches/Cfg_GlobalConfig_Json.json` (`name,short|name,short`, first =
  default and fallback). Not 2.1's `supportVLang`: the old APK and port code before p1-91 read that one and would offer
  English without the clips or the fallback (e.g. after a fast update from this repository).
- **Clips**: `VoiceEn` (import step 6e) copies them from `../MyTurnRevival/extracted/350015/vocal/vocal_en` into
  `native/Assets/hotres/vocal/vocal_en` under their 2.1 names (`content/native/voice_en.json`), one bundle each, like `vocal_ja`.
  They are `.wav` files, so they need no `AssetNames.json` entry.
- **Fallback**: `LanguageMgr.GetLanguageVoice` plays the Japanese clip when the content has no English one
  (`AssetBundleManager.RevivalInContent`, i.e. `assetmap.tsv`).
- **Subtitles**: voice subtitles are ordinary `Cfg_Language` texts (same key as the voice id). The recordings say other words than
  our translation of the Japanese lines, so `content/lang/vlang_en.json` has the official 0.7 wording; the native import adds it as
  rows `<key>_vlang_en`, and `LanguageMgr.GetLanguage` uses it while game and voices are both English. Edit the texts there
  (a fast update ships them); `--data` regenerates the file from the 0.7 tables.

### Login, accounts, linking
- Device key = `uuid || phoneUuid` (`SystemInfo.deviceUniqueIdentifier`, a hash of Android's ANDROID_ID, which depends on
  the signing key: the port must be signed with the live APK's key to keep accounts).
- Link Account: Settings (`UISettingsLayer`, `LinkAccount.cs`, messages 9110-9113) and the login screen (`LoginLayer` account
  button -> `PreLink.cs` -> `preLink`/`preLinkState`). Rules: `server/src/link.ts`, `linkwindow.ts`.

## Checking against 2.1

The 2.1 binary and its dump live in the main repo (`MyTurnRevival/`):

(The disassembly helpers used while porting are gone; Il2CppDumper's `dump.cs` below still lists every method.)

`build/work/il2cpp_2.1/dump.cs` has every method's RVA; `stringliteral.json` the string literals (attribute arguments such as
`[EventMethod]` names are C strings in the binary instead: read them at the address the attribute generator loads).
Run these without `-I` (they import each other).

## Things that are easy to trip over

- An app only knows the content it was built with until it updates: features meant for the login screen must be in the
  shipped snapshot, so ship a new app when they change.
- `content build` without `--server` points the content at the local server.
- The original updater keeps a code update pending until the restart; run tests after the restart (the log line
  `[Game] ... code p1-NN` says which code runs).
- Errors in a hook or message handler are caught and logged (`[RevivalHooks]`, `[LinkAccount]` log lines).
- `BinaryFormatter` files written by the Unity 2018 APK cannot be read by the port (other assembly); see
  `NoticeController.LoadNoticeEntity`.
