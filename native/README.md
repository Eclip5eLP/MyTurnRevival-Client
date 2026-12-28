# native/: the Unity rebuild of the client

One Unity 6.3 project (6000.3.29f1) that builds the **shell** for Windows and Android (later macOS/Linux). The game itself
(C#, Lua, assets) is downloaded by the shell from the CDN and updated in-game, so a new APK/exe is rarely needed.
How it works: `docs/PORT.md`; how the original assets were ripped: `docs/ASSET_RIP.md`.

## Layout
| Path | What | In git |
|---|---|---|
| `Assets/Shell/` | Shell (AOT, in the binary): `Boot.cs` = manifest -> download changed files -> AOT metadata -> load `Game.dll` -> `Revival.Game.Entry.Start`. `link.xml` keeps engine APIs for future hot code | yes |
| `Assets/ToLua/` | tolua# runtime + `Editor/` wrap generator (MIT, upstream `topameng/tolua`). Native libs: Win64 `tolua.dll` from `tools/build_tolua.py` (tolua_runtime + lua-protobuf 0.3.2, as the game had), Android arm64 = the game's own `libtolua.so`. `DelegateFactory.dict` is filled by the game's generated `GameDelegateFactory` | yes |
| `ToLuaTypes.txt` | The 351 types the original exported to Lua; `tools/native_tolua_settings.py` turns it into tolua's `CustomSettings.cs` | yes |
| `Assets/Game/LuaWrap/` | Generated tolua wraps, `LuaBinder`, `GameDelegateFactory` (`NativeBuild.GenLua`) | no (generated) |
| `Assets/Game/` | Hot-update assembly `Game` (HybridCLR). `Entry/` = our code (start, `RevivalConfig`) | yes |
| `Assets/Game/Ported/` | The original game's C#, ported from the arm64 code (`PORTING.md`), same paths and GUIDs as the stubs | yes |
| `Assets/Game/Generated/` | The not-yet-ported classes as stubs (from the rip) + `Protocol/` (protoc output) | no (generated) |
| `Assets/hotres/` | The original bundles' assets at their original paths (`Assets/HotRes/...`), global 2.1 Lua/cfg + `content/` | no (generated) |
| `Assets/Ripped/` | Everything those assets and the scenes reference that has no bundle path | no (generated) |
| `BundleMap.json` | Bundle name -> asset paths, read by `BuildContent` | no (generated) |
| `Assets/Plugins/Protobuf/` | Google.Protobuf 3.21.12 + System.Runtime.CompilerServices.Unsafe 4.5.3 (nuget.org; BSD-3 / MIT) | yes |
| `Assets/Plugins/Ripped/` | Third-party DLL stubs from the original build (DOTween, spine-unity, ...) | no (generated) |
| `Assets/Editor/` | `NativeBuild.cs` (build steps), `RipPreview.cs` (render a ripped prefab) | yes |
| `Build/` | Output: `shell/<Platform>/`, `cdn/native/<Platform>/` | no |

## Build
Prerequisites: Unity 6000.3.29f1 with Windows IL2CPP + Android modules, Visual Studio Build Tools with C++ (IL2CPP Windows),
the AssetRipper export (`tools/rip_assets.py`), the extracted 2.1 Lua and cfg (`tools/rebuild.py extracted` -> `extracted/2.1/`)
and protoc (`tools/bin/protoc/`: the official Google.Protobuf.Tools 3.21.12 package from nuget.org, unpacked).

One project, one source: every platform is built from the same code and assets; only the outputs are per platform (the app,
and the bundles, whose textures/shaders Unity compiles per platform). One command builds all of them:
```
python -I tools/native_build.py --version 3.1.0-r1                        # content for every platform (the normal update)
python -I tools/native_build.py --version 3.1.0-r1 --shell --dev          # + the apps (exe/apk), only when the shell changed
python -I tools/native_build.py --import --version 3.1.0-r1               # after changing what is imported from the rip
python -m http.server 10824 --bind 127.0.0.1 --directory native/Build/cdn # dev CDN (10822 is the test server's WebSocket port)
native/Build/shell/StandaloneWindows64/MyTurnRevival.exe [-cdn ...] [-gameServer http://host:port] [-autoLogin 8] [-shot x.png -shotDelay 30 -quitAfterShot]
```
Per-platform settings (server/CDN address as each platform sees them: the Android emulator reaches this PC as 10.0.2.2) are
in `tools/native_build.py`. Once per machine: `python -I tools/build_tolua.py` (Windows tolua.dll; Android uses the game's own
libtolua.so) and `Unity ... -executeMethod NativeBuild.Setup`. Dev package id: `com.eclip5e.myturn.port`.

## Updates
- **Content** (`BuildContent`): `Game.dll` (all game C#), Lua, bundles, AOT metadata, `manifest.json` (md5 per file). The shell
  downloads only changed files on start, 8 at a time; files the last complete update wrote are not re-hashed. First start on
  Windows from the local CDN: ~10 s for all 350 MB / 1,973 files; a start with nothing to download: ~4 s.
- **Shell** (`BuildShell`): only for engine upgrades, new native plugins, store requirements, or changes to `Assets/Shell`,
  `Assets/ToLua`. Bump `Boot.ShellVersion`; content that needs the new shell sets `minShell` and players get `downloadUrl`.
- Hot code can only call engine APIs the shell kept: `Assets/Shell/link.xml` keeps whole modules for that reason.

## Status
Live on Android and Windows since 6 December 2026. The game's own classes are ported (`Assets/Game/Ported`); the stubs left in `Generated/` are dead SDKs (Feiyu, AppsFlyer, Adjust, Bugly, UniWebView),
the old downloader and data-only types. Our own features are in `Assets/Game/Revival/`.

Test hooks (hot-update `Entry.cs`): `-batchmode -autoLogin 6 -autoClick <steps> -shot x.png -shotDelay 26
-quitAfterShot [-dumpUI]` runs the game without a window, logs in, taps through `<steps>` and saves a camera-rendered
shot. `<steps>` is a comma list, 3 s apart, each `Method`, `Type.Method` or `...:<int>` (an int argument), called on
the active component highest up and leftmost on screen, e.g.
`OnClickEnterCard,CommonCardItem.OnClick,OnSkinClicked` (collection, first card, skins) or
`...,UITabGroup.SelectTabIndex:2`. `-dumpUI` logs canvases and layers (active, sorting, colours, sprite/texture/rect).
Test server: `docs/TEST_SERVER.md`.

Shell versions: `Boot.ShellVersion` goes up when the binary changes in a way content depends on (a plugin, an AOT
assembly, a native lib); content records it as the manifest's `minShell`, so an older app asks for an update instead
of crashing. 2 = DOTween 1.3.045, 3 = SharpZipLib 1.4.2; now 6.
