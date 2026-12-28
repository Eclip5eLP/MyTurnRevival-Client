# Building the old patched APK (retired)

**Reference only.** Players use the Unity port, built as described in [PORT.md](PORT.md); the live server sends this APK to the download page. Steps 1-3 (tools, original APKs,
Il2CppDumper) are still needed for the port.

Everything below runs on **Windows** (the Android build tools used are the Windows ones). Commands are run from the repository
root.

## 1. Install
| What | Version used | Notes |
|---|---|---|
| Git + Git LFS | any recent | `git lfs install` before cloning; the APKs and images are LFS files |
| Node.js | 22 or newer | only for the local test server (`docs/TEST_SERVER.md`) and the content build's event-date step |
| Python | 3.13 | in a venv: `py -3.13 -m venv .venv`, then `.venv\Scripts\pip install -r tools\requirements.txt` |
| Java JDK | 17 or newer (21 used) | `java` and `javac` on `PATH` (apktool, and compiling the network relay) |
| Apktool | 3.0.3 | https://github.com/iBotPeaches/Apktool/releases → save as `tools\bin\apktool.jar` |
| Android build-tools | r34 (Windows) | https://dl.google.com/android/repository/build-tools_r34-windows.zip → unzip to `tools\bin\android-14\` (contains `zipalign.exe`, `apksigner.bat`, `d8.bat`) |
| Il2CppDumper | 6.7.46 (net6-win) | https://github.com/Perfare/Il2CppDumper/releases → `tools\bin\il2cppdumper\`; set `"RequireAnyKey": false` in its `config.json` |

`tools\requirements.txt` pins exact versions on purpose: other UnityPy / Pillow versions write different bytes, which breaks
byte-identical rebuilds.

Always run Python with `-I` on game data (isolated mode: a file inside an extracted folder can never be imported as code).

## 2. Get and unpack the APKs
```
.venv\Scripts\python -I tools\fetch_apks.py
```
downloads the two original APKs (global 2.1, 104 MB; Chinese 2.1, 509 MB) from the revival server's mirror into `original\` and
checks their SHA-256 (an interrupted download resumes when run again). Then:
```
.venv\Scripts\python -I tools\rebuild.py raw extracted
```
- `raw`: unzips `original\*.apk` into `raw\apk_2.1_unpacked\` (global 2.1) and `raw\apk_cn_2.1_unpacked\` (Chinese 2.1).
- `extracted`: dumps the config tables and Lua scripts (and a few UI/audio bundles) to readable files in `extracted\2.1\` and
  `extracted\cn_2.1\`. The content build reads the 2.1 language table from there; they are also the easiest way to read the
  game's data (`extracted\2.1\cfg\TextAsset\Cfg_*_Json`, `extracted\2.1\lua\TextAsset\*.lua`).

The script also knows about older APKs (Chinese 1.6, a 2020 build) that the main project uses as fallbacks for a handful of
bundles; they are not in this repository and are skipped.

`raw\` and `extracted\` are derived data only: delete them and rerun this step at any time.

## 3. Il2CppDumper (once)
The game's C# is compiled to native ARM code (IL2CPP). Il2CppDumper recovers the type, field and method list from it:
```
mkdir work\il2cpp_2.1
tools\bin\il2cppdumper\Il2CppDumper.exe raw\apk_2.1_unpacked\lib\arm64-v8a\libil2cpp.so raw\apk_2.1_unpacked\assets\bin\Data\Managed\Metadata\global-metadata.dat work\il2cpp_2.1
```
The output folder must exist first, or Il2CppDumper writes into its own folder instead. Output in `work\il2cpp_2.1\`: `dump.cs` (all classes with field offsets and method addresses), `script.json`,
`stringliteral.json`, `DummyDll\`. The content build needs `dump.cs` to check the UI prefabs against the code (without it the UI
step, including the English UI texts, is skipped with a warning). `tools\il2cpp_disasm.py` uses it to disassemble any method:
```
.venv\Scripts\python -I tools\il2cpp_disasm.py raw\apk_2.1_unpacked\lib\arm64-v8a\libil2cpp.so work\il2cpp_2.1 "LoginLayer$$CheckName"
```

## 4. Content build
```
.venv\Scripts\python -I cdn\build.py
```
Builds `dist\res\`, the hot-update tree the client downloads:
- every bundle of the 2.1 bundle list (`lists\manifest_2.1_all_bundles.txt`), taken from the global 2.1 APK where it has one and
  otherwise from the Chinese 2.1 APK (that release shipped all its bundles inside the APK; the global one downloaded them from a
  server that no longer exists), plus the 13 English / traditional Chinese game-rule pages in `content\bundles\` (they survive
  only in a 2020 build),
- `cfg.bundle` with `content\cfg_patches\` and `content\lang\` applied, `lua.bundle` with `content\lua\` applied,
- the UI bundles with baked-in Chinese text translated (`content\ui_text.json`), English versions of Chinese-only images
  (`content\images_en\`), and the shop's real-money tiles hidden,
- `updateFiles_full.txt` / `resversion.txt`: the file list (name, MD5, size) and content version the client checks.

With Node.js installed, the build first re-dates the endless event and Season Pass rotation for today
(`server/tools/schedule_write.ts` → `content/cfg_patches/Cfg_EventConfig_Json.json`, `Cfg_ActiveSeason_Json.json`), so those two
files show as changed afterwards; there is no need to commit that.

About 3,300 bundles, ~430 MB. Some bundles of the 2.1 list exist in neither APK (the build reports them as missing); the game copes
without them.

## 5. Client build
```
.venv\Scripts\python -I client\build.py release
```
→ `dist\client\MyTurn-release.apk`. Steps (details in `docs\CLIENT_PATCHES.md`):
1. apktool decodes the global 2.1 APK into `work\client_build\release\src\`.
2. The login host in `global-metadata.dat` is rewritten (string-literal patch) and the arm64 byte patches are applied to
   `libil2cpp.so` / `libunity.so`.
3. The dead Feiyu SDK parts are redirected: payments, user center / support links, and a small network relay
   (`client\java\…\RevivalNet.java`, compiled with `javac` + `d8`) that carries the game connection over a secure WebSocket.
4. Unused third-party SDKs (Facebook, Firebase, Bugly, Google billing) are removed; target SDK is raised to 35.
5. All bundles from step 4 are embedded (the APK is ~500 MB), so the game starts without downloading anything; later content
   updates come from the server as small hot updates.
6. The package is renamed (`com.eclip5e.myturn`), rebuilt, zipaligned and signed.

### Profiles
| Profile | Package | Server |
|---|---|---|
| `release` | `com.eclip5e.myturn` | `https://<MT_SERVER_HOST>` (default `myturn.eclip5e.com`), game socket over `wss://<host>/ws` |
| `dev` | `com.eclip5e.myturn.dev` | `10.0.2.2` = the PC from inside an Android emulator, where the local test server runs (`docs/TEST_SERVER.md`) |

### Signing
- `dev` creates its own key (`client\keys\dev.jks`, gitignored).
- `release` needs a keystore: set `MT_KEYSTORE` (path to a `.jks`), `MT_KEY_ALIAS` (default `myturn`) and put its password in
  `<keystore>.password` (or `MT_KEYSTORE_PASS_FILE`). Create one with
  `keytool -genkeypair -keystore my.jks -alias myturn -keyalg RSA -keysize 2048 -validity 10000`.
  An APK signed with your key installs side by side only if no official build is installed (same package name).

## 6. Run it
Install `dist\client\MyTurn-release.apk` on an arm64 Android phone, or an Android emulator with ARM translation (Android 11+
x86_64 images). The client is ARM-only. In the emulator `adb logcat -s Unity` shows the game's log (dev builds keep logging on).
