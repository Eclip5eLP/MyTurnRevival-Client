# Ripping the game into a Unity project (AssetRipper)

First step of the Unity rebuild (`docs/WINDOWS_PORT.md`): turn the original Android build into an editable Unity project:
textures as PNG, prefabs/scenes/materials/animations as Unity YAML, audio as files, and the C# classes as **stubs** (names,
namespaces, serialized fields, method signatures without bodies), so the prefabs keep their script references.

## How
```
tools\pipeline.ps1 fetch
tools\pipeline.ps1 unpack -raw            # -> build/raw/apk_cn_2.1_unpacked
tools\pipeline.ps1 rip                    # -> build/work/rip/cn21/ExportedProject (not committed)
```
`AssetRipperRun` (native/Assets/Editor/Pipeline) downloads the pinned AssetRipper (2.0.0, GPL-3.0, SHA-256 checked) into `tools/bin/`, runs it headless
(local port only, no window), loads the unpacked **CN 2.1** APK (the most complete 2.1 build: 3,315 bundles + `bin/Data` +
`libil2cpp.so` + `global-metadata.dat`) and exports. The input is only read.

Settings (in the script): one folder per original bundle (`GroupByBundleName`), script content level 2 (fields + stubs),
shaders as dummies (they are rewritten by hand), PNG textures.

## Result (2026-11-30, CN 2.1)
Load 13 s, export 3.2 min, 1.8 GB (`build/work/rip/cn21/ExportedProject`, project version 2018.4.25f1). Cpp2IL read the IL2CPP
metadata (v24.1) without problems; one unreadable object (PlayerSettings in `globalgamemanagers`), which does not matter.

| What | Count | Notes |
|---|---|---|
| Prefabs | 2,465 | Under `Assets/AssetBundles/assets/hotres/<bundle>/...`, original bundle paths kept (e.g. `ui/ui_maincommon/.../UI_Login_LoginLayer_Prefab.prefab`) |
| Textures (PNG) | 6,543 | Decoded from ETC2/ASTC; Windows bundles re-compress them on import |
| Materials | 5,438 | |
| Audio (OGG) | 1,182 | All the game's sound (Unity AudioClips) |
| Animations / controllers | 302 / 267 | |
| Scenes | 11 | Boot scene from `data.unity3d` included |
| Shaders | 63 | **Dummies**: to be rewritten (UI, sprite, particle, the game's custom ones) |
| C# stubs | 2,478 `.cs` | `Assets/Scripts/Assembly-CSharp` (1,536) + `Assets/Plugins/Assembly-CSharp-firstpass`: classes, namespaces, serialized fields, empty method bodies |
| DLLs | 18 | DOTween, TextMeshPro, spine-unity, Google.Protobuf, LZ4, CString, Feiyu SDK DLLs (FY*: to drop) |

**Script references**: of 18,034 `m_Script` references in 11,637 prefabs/scenes/assets, 7,465 resolve to the exported `.cs`
stubs or DLLs (476 distinct scripts). The other 10,569 all point to one GUID, `f5f67c52d1564df4a8936ccd202a3bd8`: Unity 2018's
built-in `UnityEngine.UI.dll` (Image, Text, Button, ...), which Unity remaps to the uGUI package when the project is opened in a
newer editor. So every script reference has a target, and the ripped prefabs keep their components and field values.

Example stub (`Game.UI.Logic.LoginLayer`): all fields (`UserNameField`, `BtnStart`, `TextVer`, `TextStartGame` (TMP),
`ServerListUI`, ...) with the original names and types; method bodies are what the port writes.

## First import in Unity 6.3 (2026-11-30): the login screen renders
Editor: Unity **6000.3.29f1** (`E:\Programs\Unity\Editors`; 2022.3 is no longer offered by the Hub). Test on a subset: the login
prefab and everything it references.
(The subset test used `rip_subset`, `rip_remap_dll` and `rip_fix_stubs`; the last two are now `RemapDll` and `StubFixes` in `native/Assets/Editor/Pipeline`, run by the import.)
(`native/Editor/RipPreview.cs` goes into the project's `Assets/Editor/`.)

Results:
- 79 assets (39 MB); compiles with **0 errors** after the two fixes above. The fileID hash used by `RemapDll` was
  checked against known values (`UnityEngine.UI.Image` = -765806418, `Text` = 708705254, both seen in the rip).
- The 2018 built-in `UnityEngine.UI.dll` references are remapped by Unity itself (Image/Text/Button come out as uGUI components).
- `UI_Login_LoginLayer_Prefab`: 78 objects, **0 missing scripts**; renders with logo, buttons, fonts, dropdown and input field:

![login prefab rendered in Unity 6.3](img/login_rip_preview.png)

  Not shown yet, as expected: the card-fan KV (Spine stub without runtime), particles (dummy shaders), texts set by code.

## Next
1. Same for the whole rip (51k files: a long first import).
2. Move the stubs into asmdefs: `Shell` (AOT: tolua core, bootstrap) and `Game` (hot-update via HybridCLR).
3. Replace the dummy shaders, drop the FY*/AppsFlyer/Bugly SDK stubs, replace FMOD calls with no-ops, rebuild the login KV
   animation without Spine (`docs/WINDOWS_PORT.md`).
