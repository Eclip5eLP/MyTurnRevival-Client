# Building the client

Everything below runs on **Windows** (the Android build tools used are the Windows ones). Commands are run from the repository
root.

## 1. Install
| What | Version used | Notes |
|---|---|---|
| Git + Git LFS | any recent | `git lfs install` before cloning; the APKs and images are LFS files |
| Node.js | 22 or newer | only for the local test server (`docs/TEST_SERVER.md`) and the content build's event-date step |
| Java JDK | 17 or newer (21 used) | `java` and `javac` on `PATH` (apktool, and compiling the network relay) |
| Apktool | 3.0.3 | https://github.com/iBotPeaches/Apktool/releases → save as `tools\bin\apktool.jar` |
| Android build-tools | r34 (Windows) | https://dl.google.com/android/repository/build-tools_r34-windows.zip → unzip to `tools\bin\android-14\` (contains `zipalign.exe`, `apksigner.bat`, `d8.bat`) |
| Il2CppDumper | 6.7.46 (net6-win) | https://github.com/Perfare/Il2CppDumper/releases → `tools\bin\il2cppdumper\`; set `"RequireAnyKey": false` in its `config.json` |

The build tools are C# editor code (`native/Assets/Editor/Pipeline/`) and two PowerShell scripts (`tools\pipeline.ps1`, `tools\native_build.ps1`); they start Unity in batch mode, so close the editor first. No Python is needed.

## 2. Get and unpack the APKs
```
tools\pipeline.ps1 fetch
```
downloads the two original APKs (global 2.1, 104 MB; Chinese 2.1, 509 MB) from the revival server's mirror into `original\` and
checks their SHA-256 (an interrupted download resumes when run again). Then:
```
tools\pipeline.ps1 unpack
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
step, including the English UI texts, is skipped with a warning).

## 4. Build the game

The content and the apps are built by the native pipeline: `tools\native_build.ps1 -Version <v> -Import -Shell -Dev` (see [PORT.md](PORT.md)). The old patched-APK build (`client/`, `cdn/`) has been removed.

## 6. Run it
Install the Android app from `build\native\shell\Android\` on an arm64 Android phone, or an Android emulator with ARM translation (Android 11+
x86_64 images). The client is ARM-only. In the emulator `adb logcat -s Unity` shows the game's log (dev builds keep logging on).
