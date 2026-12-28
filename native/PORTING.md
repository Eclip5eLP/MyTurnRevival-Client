# Porting the game's C# (native/Assets/Game/Ported)

The rip gives every class of the original 2.1 client as a **stub**: names, fields, signatures, empty bodies
(`Assets/Game/Generated/`, not in git). Porting a class means writing its method bodies from the original arm64 code.

## Workflow
1. `python -I tools/native_port.py <Class>.cs ...` moves the stub (and its `.meta`) to `Assets/Game/Ported/<same path>`.
   The `.meta` GUID must stay: prefabs reference MonoBehaviours by it. `tools/native_import.py` leaves ported classes out
   of `Generated/` from then on.
2. Read the original code: `work/disasm/<Namespace.Class>.txt` (all methods of the class, incl. nested/compiler-generated
   classes), or make it:
   ```
   <venv python> -I -X utf8 tools/il2cpp_disasm.py <libil2cpp.so> <il2cppdumper dir> "Game.Manager.PBNetMgr" 4000 --all
   ```
   (main repo: `.venv/Scripts/python.exe`, `raw/apk_2.1_unpacked/lib/arm64-v8a/libil2cpp.so`, `work/il2cpp_2.1`).
   It prints each method whole (to the next method's start). Until 2026-12-03 it stopped after 400 instructions
   unless a limit was given, silently: ports made before then may miss the tail of a long method. A limit still works
   (`... "<Class>$$<Method>" 400`) and then prints a `# CUT SHORT` line.
   A name matches by substring and without --all prints only the first match: for an overloaded method (or one whose
   name is a prefix of another, e.g. DrawPoint/DrawPointAndLine) use --all or the method's address (`0x<RVA>`).
   Audited 2026-12-03: all 137 ported methods longer than 400 instructions from before that date are complete.
   Field offsets (`[x0, #0x18]`) are in `work/il2cpp_2.1/dump.cs` of the main repo (`// 0x18` after each field), as are
   static fields (offsets into the class's static data) and method RVAs. `tools/il2cpp_callgraph.py` lists what a method
   reaches; `tools/il2cpp_xref.py` finds who uses a string or method.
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
  - FMOD: FMOD for Unity 2.00.09, the version the original shipped (`tools/native_fmod.py` installs it from the
    package into Assets/Plugins/FMOD, in the shell). Music and sound effects are FMOD Studio events in banks
    (Cfg_Audio "<bank .bytes>@event:/..."; master bank via Cfg_ResourceCode Fmod_Master*); voices are AudioClips.
  - The in-app update is the original's (`CheckDownloadMgr`), pointed at the port's content; only the OBB step is skipped. The shell installs the content the app was
    shipped with (docs/PORT.md "Start-up").
- Unity API differences 2018 -> 6: use the current API with the same behaviour (e.g. `UnityWebRequest` result checks).
- Protocol classes (`Protocol.*`) are protoc C# output of `server/proto_cs/Protocol.proto` with Google.Protobuf 3.21
  (same names as the original: `request1002`, `AddField`, enum values without prefix).

## Status
See the ported files themselves (`Assets/Game/Ported/`); each starts with a header naming what is ported and what is not.
