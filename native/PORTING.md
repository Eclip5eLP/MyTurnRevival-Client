# Porting the game's C# (native/Assets/Game/Ported)

The rip gives every class of the original 2.1 client as a **stub**: names, fields, signatures, empty bodies
(`Assets/Game/Generated/`, not in git). Porting a class means writing its method bodies from the original arm64 code.

## Workflow
1. Move the stub (and its `.meta`) from `Assets/Game/Generated/` to `Assets/Game/Ported/<same path>` by hand. The `.meta` GUID must stay: prefabs reference MonoBehaviours by it. The import (`Revival.Pipeline.Import`) leaves ported classes out of `Generated/` from then on.
2. Read the original code in the 2.1 arm64 binary (`libil2cpp.so`) with a disassembler of your choice; Il2CppDumper's `dump.cs` (`build/work/il2cpp_2.1/`) has field offsets, static fields and method RVAs. The Python disassembly helpers used for the first ports have been removed.
3. Write the bodies in the ported file.

## Rules
- **Keep every name and signature** (namespace, class, members, accessibility, attributes like `[NoToLua]`): other stubs,
  the Lua (through tolua wraps) and prefabs (serialized fields) depend on them. Add private helpers if needed.
- **Static constructors**: stubs drop field initializers. Port the `.cctor` (string literals, constants, `new`).
- **Faithful logic**: same branches, same order of calls, same string literals, same numbers. When the arm64 is unclear,
  write the most plausible C# and mark it `// PORT?: <what is uncertain>`.
- **IL2CPP noise** to skip: the one-time `il2cpp_codegen_initialize_method` guard at the start (`ldrb w8,[..]; tbnz ...;
  bl ...; strb`), class static-constructor checks (`il2cpp_runtime_class_init`), null checks that call
  `ThrowNullReferenceException`, GC write barriers, array bounds checks.
- **Calls into other game classes** stay calls, even when the callee is still a stub. Don't port callees outside the
  assigned classes; list them in your report instead.
- **Do it right, not as a patch.** The Android client changes the game with byte patches, smali redirects and fake SDK
  callbacks because its code could not be changed (`docs/CLIENT_PATCHES.md`). Here the code is source: implement the
  revival behaviour properly where it belongs (a real class or method, the call path the feature should have), never
  by imitating the patch (a redirect, a forced return value, a faked callback, an asset smuggled in under another
  name). The faithful port stays the default for everything else; only where the revival changes behaviour, do it
  cleanly. Example: payments are a `Revival.Game.RevivalSdk` behind the game's `SDKManager` that posts the order to the
  server, not Feiyu's SDK with a redirected Java call. When a quick stand-in is unavoidable, mark it
  `// REVIVAL-TODO:` with what the proper fix is.
- **Revival behaviour** (`docs/CLIENT_PATCHES.md`) is made in source, with a `// REVIVAL:` comment:
  - Login host: the original `Constant.LOGIN_URL_PREFIX` = `"http://" + AppInfo.loginUrl + ":10819"` becomes
    `Revival.Game.RevivalConfig.Server`; the game-server IP from the usercenter goes through
    `Revival.Game.RevivalConfig.MapGameHost(ip)`.
  - SDKs (Feiyu `FYSDK*`, AppsFlyer, Adjust, Bugly, Tracking): `SysPlatform.IsUsingSDK` is false; skip SDK-only paths.
  - FMOD: FMOD for Unity 2.00.09, the version the original shipped (`tools\pipeline.ps1 fmod` installs it from the
    package into Assets/Plugins/FMOD, in the shell). Music and sound effects are FMOD Studio events in banks
    (Cfg_Audio "<bank .bytes>@event:/..."; master bank via Cfg_ResourceCode Fmod_Master*); voices are AudioClips.
  - The old in-app hot update (`CheckDownloadMgr`, `UpgradeScene` downloads, OBB) is replaced by the shell: those
    steps succeed immediately.
- Unity API differences 2018 -> 6: use the current API with the same behaviour (e.g. `UnityWebRequest` result checks).
- Protocol classes (`Protocol.*`) are protoc C# output of `server-rs/proto/Protocol.proto` with Google.Protobuf 3.21
  (same names as the original: `request1002`, `AddField`, enum values without prefix).

## Status
See the ported files themselves (`Assets/Game/Ported/`); each starts with a header naming what is ported and what is not.
