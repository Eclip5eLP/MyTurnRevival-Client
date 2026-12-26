# native/: the Unity rebuild of the client

One Unity 6.3 project (6000.3.29f1) that builds the **shell** for Windows and Android (later macOS/Linux). The game itself
(C#, assets) is downloaded by the shell from the CDN and updated in-game, so a new APK/exe is rarely needed.
Plan and background: `docs/WINDOWS_PORT.md`; how the original assets were ripped: `docs/ASSET_RIP.md`.

## Layout
| Path | What | In git |
|---|---|---|
| `Assets/Shell/` | Shell (AOT, in the binary): `Boot.cs` = manifest -> download changed files -> AOT metadata -> load `Game.dll` -> `Revival.Game.Entry.Start`. `link.xml` keeps engine APIs for future hot code | yes |
| `Assets/Game/` | Hot-update assembly `Game` (HybridCLR). `Entry/` = our code (start, `RevivalConfig`) | yes |
| `Assets/Game/Ported/` | The original game's C#, ported from the arm64 code (`PORTING.md`), same paths and GUIDs as the stubs | yes |
| `Assets/Game/Generated/` | The not-yet-ported classes as stubs (from the rip) + `Protocol/` (protoc output) | no (generated) |
| `Assets/hotres/` | The original bundles' assets at their original paths (`Assets/HotRes/...`), global 2.1 cfg + `content/` | no (generated) |
| `Assets/Ripped/` | Everything those assets and the scenes reference that has no bundle path | no (generated) |
| `BundleMap.json` | Bundle name -> asset paths, read by `BuildContent` | no (generated) |
| `Assets/Plugins/Protobuf/` | Google.Protobuf 3.21.12 + System.Runtime.CompilerServices.Unsafe 4.5.3 (nuget.org; BSD-3 / MIT) | yes |
| `Assets/Plugins/Ripped/` | Third-party DLL stubs from the original build (DOTween, spine-unity, ...) | no (generated) |
| `Assets/Editor/` | `NativeBuild.cs` (build steps), `RipPreview.cs` (render a ripped prefab) | yes |
| `Build/` | Output: `shell/<Platform>/`, `cdn/native/<Platform>/` | no |

## Build
Prerequisites: Unity 6000.3.29f1 with Windows IL2CPP + Android modules, Visual Studio Build Tools with C++ (IL2CPP Windows),
the AssetRipper export (`tools\pipeline.ps1 rip`), the extracted 2.1 cfg (`tools\pipeline.ps1 unpack` -> `build/extracted/2.1/`)
and protoc (`tools/bin/protoc/`: the official Google.Protobuf.Tools 3.21.12 package from nuget.org, unpacked).

One project, one source: every platform is built from the same code and assets; only the outputs are per platform (the app,
and the bundles, whose textures/shaders Unity compiles per platform). One command builds all of them:
```
tools\native_build.ps1 -Version 3.1.0-r1                                 # content for every platform (the normal update)
tools\native_build.ps1 -Version 3.1.0-r1 -Shell -Dev                    # + the apps (exe/apk), only when the shell changed
tools\native_build.ps1 -Import -Version 3.1.0-r1                        # after changing what is imported from the rip
(any static file server on build/native/cdn)                             # dev CDN (10822 is the test server's WebSocket port)
build/native/shell/StandaloneWindows64/MyTurnRevival.exe [-cdn ...] [-gameServer http://host:port] [-autoLogin 8] [-shot x.png -shotDelay 30 -quitAfterShot]
```
Per-platform settings (server/CDN address as each platform sees them: the Android emulator reaches this PC as 10.0.2.2) are
in `tools/native_build.ps1`. Once per machine: `Unity ... -executeMethod NativeBuild.Setup`. Dev package id: `com.eclip5e.myturn.port`.

## Updates
- **Content** (`BuildContent`): `Game.dll` (all game C#), bundles, AOT metadata, `manifest.json` (md5 per file). The shell
  downloads only changed files on start, 8 at a time; files the last complete update wrote are not re-hashed. First start on
  Windows from the local CDN: ~10 s for all 350 MB / 1,973 files; a start with nothing to download: ~4 s.
- **Shell** (`BuildShell`): only for engine upgrades, new native plugins, store requirements, or changes to `Assets/Shell`. Bump `Boot.ShellVersion`; content that needs the new shell sets `minShell` and players get `downloadUrl`.
- Hot code can only call engine APIs the shell kept: `Assets/Shell/link.xml` keeps whole modules for that reason.

## Status
P0 done (2026-11-30): shell + hot update on Windows and Android.
P1 (2026-12-01): login to the lobby on **Windows and Android** from the same build (`docs/img/native_windows_lobby.png`,
`native_android_lobby.png`), ported C# in `Assets/Game/Ported` (~380 classes), the revival modules in C# (the Lua is gone, 2026-12-13), CN prefab texts translated at import. Open:
- (done: English images `content/images_en` -> `_en` bundles; login logo from `content/native/sprites`)
- (done 2026-12-03: login KV characters animate (`Assets/Game/Revival/Spine`, own player for the one Spine skeleton);
  lobby screens checked headless: shop, summon, collection, Chronicles, tasks, modes, settings, profile, mail,
  friends, Circle, leaderboard, news)
- (done 2026-12-03: battle (P3) and the rest of the game's own classes: ~930 classes ported; the 458 stubs left are SDKs
  (Feiyu/AppsFlyer/Adjust/Bugly/TianTi/UniWebView), FMOD, the old downloader and enums/data-only types. All 46 dummy
  shaders rewritten from the original GLES3 programs. Long methods ported before the disassembler fix were audited.
  `tools/native_screens.sh` runs 19 screens + a battle headless: no exceptions (docs/img/native_windows_screens_all.png))
- Open: Android run of this build; playing a full battle to the result screen; ranked/peak/draft modes untested.

Test hooks (hot-update `Entry.cs`): `-batchmode -autoLogin 6 -autoClick <steps> -shot x.png -shotDelay 26
-quitAfterShot [-dumpUI]` runs the game without a window, logs in, taps through `<steps>` and saves a camera-rendered
shot. `<steps>` is a comma list, 3 s apart, each `Method`, `Type.Method` or `...:<int>` (an int argument), called on
the active component highest up and leftmost on screen, e.g.
`OnClickEnterCard,CommonCardItem.OnClick,OnSkinClicked` (collection, first card, skins) or
`...,UITabGroup.SelectTabIndex:2`. `-dumpUI` logs canvases and layers (active, sorting, colours, sprite/texture/rect).
Test server: `server/` here is a copy of the main repo's server (`npx tsx src/index.ts` in `server/`, data in
`server/data`); sync it from there when the server changes.

Shell versions: `Boot.ShellVersion` goes up when the binary changes in a way content depends on (a plugin, an AOT
assembly, a native lib); content records it as the manifest's `minShell`, so an older app asks for an update instead
of crashing. 2 = DOTween 1.3.045, 3 = SharpZipLib 1.4.2.
