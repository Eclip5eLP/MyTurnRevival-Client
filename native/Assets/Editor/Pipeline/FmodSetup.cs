// Install FMOD for Unity (2.02 from the Unity Asset Store, "FMOD for Unity 202.unitypackage", or any 2.0x package with the same
// Assets/Plugins/FMOD layout) into the native project: native/Assets/Plugins/FMOD (gitignored: FMOD's EULA allows shipping it in
// the game, not republishing the SDK, so each checkout installs it from the package). Port of tools/native_fmod.py.
//
//   tools\pipeline.ps1 fmod -package <path to the .unitypackage>
//   (Asset Store: Package Manager -> My Assets -> "FMOD for Unity" -> Download; the file lands in
//    %APPDATA%\Unity\Asset Store-5.x\FMOD\Editor ExtensionsAudio\FMOD for Unity 202.unitypackage. fmod.com offers the same)
//
// What goes in: the whole package (runtime, editor integration, Timeline, Resonance addon) with its own FMODUnity.asmdef (Game
// references it), but only the Windows and Android native libraries (the other platforms' libs and staging/ are left out, except the
// logging fmodstudioL.dll the Editor itself needs). The FMOD runtime is in the player/shell, not in the
// hot-update assembly: HybridCLR does not run P/Invoke from hot-update code.
// Added: Resources/FMODStudioSettings.asset = the original's settings (decoded from the 2.1 player data: project "MytrunFmod",
// BankLoadType None: the game loads its banks itself from the bundles). They are written in the legacy lists of FMOD 2.00; FMOD for
// Unity 2.02 migrates them into its platform objects when the Editor first loads the asset.
// Patched: RuntimeUtils.EnforceLibraryOrder loads the libraries through native/Assets/Plugins/Android/NativeLibs.java first (Unity 6
// runs the player on a native thread: java.lang.System.loadLibrary from JNI there searches the system namespace, see NativeLibs.java).
// Import drops the rip's FMOD stubs and points scene references at these scripts.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ICSharpCode.SharpZipLib.GZip;
using ICSharpCode.SharpZipLib.Tar;
using UnityEditor;
using UnityEngine;

namespace Revival.Pipeline
{
    public static class FmodSetup
    {
        static string Dest => Path.Combine(Pipe.Native, "Assets", "Plugins", "FMOD");

        const string Prefix = "Assets/Plugins/FMOD/";
        // not installed: native libraries of other platforms (the Windows and Android ones stay), the integration's staging/ folder
        // (except the one file below), old libs
        static readonly string[] Skip =
        {
            "platforms/mac/lib/", "platforms/ios/lib/", "platforms/html5/lib/", "platforms/tvos/lib/", "platforms/visionos/lib/",
            "platforms/uwp/lib/", "platforms/linux/lib/", "staging/", "obsolete/lib", "obsolete/fmodplugins.cpp",
            "obsolete/fmod_static_plugin_support.h", "platform_ios.mm",
        };
        // Settings.cs of FMOD for Unity 2.00 and 2.02; the installed package's own .meta is read first
        const string DefaultSettingsGuid = "eef8d824ea7b63742966aaa0e94ac383";

        // The original FMODStudioSettings (2.1 player data, resources: "fmodstudiosettings"), platform ids = Settings.FMODPlatform.
        // Values: int, string, (platform, value)[] or string[].
        static (int Platform, object Value)[] Pv(params (int, object)[] a) => a.Select(x => (x.Item1, x.Item2)).ToArray();

        // HasSourceProject 0 and no project/bank paths here (the original: project "MytrunFmod"): the port has no FMOD Studio project,
        // and with the paths set the Editor watches the missing build folder and logs errors.
        static readonly (string Key, object Value)[] OriginalSettings =
        {
            ("HasSourceProject", 0), ("HasPlatforms", 1), ("sourceProjectPath", ""),
            ("sourceBankPath", ""), ("SourceBankPathUnformatted", ""), ("AutomaticEventLoading", 0),
            ("BankLoadType", 2), ("AutomaticSampleLoading", 0), ("EncryptionKey", ""), ("ImportType", 0), ("TargetAssetPath", "FmodAudio"),
            ("LoggingLevel", 2),
            ("SpeakerModeSettings", Pv((2, 3), (20, 3))),
            ("SampleRateSettings", Pv((1, 48000), (2, 0), (20, 0))),
            ("LiveUpdateSettings", Pv((1, 0), (2, 0), (20, 0), (3, 0))),
            ("OverlaySettings", Pv((1, 0), (2, 0), (20, 0), (3, 0))),
            ("LoggingSettings", Pv((1, 1), (2, 0), (20, 0))),
            ("BankDirectorySettings", Pv((2, "Desktop"))),
            ("VirtualChannelSettings", Pv((1, 1024), (2, 128), (20, 128))),
            ("RealChannelSettings", Pv((1, 256), (2, 32), (20, 32))),
            ("Plugins", new string[0]), ("MasterBanks", new[] { "Master" }),
            ("Banks", new[]
            {
                "Bnk_H001", "Bnk_H002", "Bnk_H003", "Bnk_H004", "Bnk_H006", "Bnk_H007", "Bnk_H008", "Bnk_H010", "Bnk_H014",
                "Bnk_H015", "Bnk_H016", "Bnk_H020", "Bnk_H021", "Bnk_H022", "Bnk_H023", "Bnk_H024", "Bnk_H025", "Bnk_H026",
                "Bnk_H028", "Bnk_H029", "Bnk_H030", "Bnk_H031", "Bnk_H032", "Bnk_H033", "Bnk_H036", "Bnk_H040", "Bnk_H041",
                "Bnk_H042", "Bnk_H043", "Bnk_H044", "Bnk_H050", "Bnk_H056", "Main", "Music", "Ui",
            }),
            ("BanksToLoad", new string[0]), ("LiveUpdatePort", 9264),
        };

        /// <summary>Second step of "pipeline.ps1 fmod", in its own Unity run (FMODUnity is only compiled after Install): loading
        /// the settings asset in the Editor migrates the legacy lists into FMOD 2.02's platform objects (and their properties,
        /// e.g. the output type); this saves that. Unsaved, Play Mode reads the asset again without them and FMOD fails to
        /// initialise (ArgumentNullException in Platform.GetOutputType).</summary>
        [MenuItem("Revival/Pipeline/FMOD: save migrated settings")]
        public static void Finish()
        {
            Type t = Type.GetType("FMODUnity.Settings, FMODUnity");
            if (t == null) { Pipe.Fail("FMODUnity.Settings not found: run the fmod step first, and let Unity compile it"); return; }
            var inst = t.GetProperty("Instance", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)?.GetValue(null) as UnityEngine.Object;
            if (inst == null) { Pipe.Fail("FMODUnity.Settings.Instance is null"); return; }
            EditorUtility.SetDirty(inst);
            AssetDatabase.SaveAssets();
            var platforms = t.GetField("Platforms")?.GetValue(inst) as System.Collections.ICollection;
            Pipe.Log("FMOD: settings saved (" + AssetDatabase.GetAssetPath(inst) + ", " + (platforms?.Count ?? 0) + " platforms)");
        }

        static string YamlStr(string s)
        {
            if (s == "") return "''";
            return s.IndexOfAny(":#\\{}[],&*?|<>=!%@`".ToCharArray()) >= 0 ? "'" + s.Replace("'", "''") + "'" : s;
        }

        static string SettingsAsset(string settingsGuid)
        {
            var lines = new List<string>
            {
                "%YAML 1.1", "%TAG !u! tag:unity3d.com,2011:", "--- !u!114 &11400000", "MonoBehaviour:",
                "  m_ObjectHideFlags: 0", "  m_CorrespondingSourceObject: {fileID: 0}", "  m_PrefabInstance: {fileID: 0}",
                "  m_PrefabAsset: {fileID: 0}", "  m_GameObject: {fileID: 0}", "  m_Enabled: 1", "  m_EditorHideFlags: 0",
                "  m_Script: {fileID: 11500000, guid: " + settingsGuid + ", type: 3}", "  m_Name: FMODStudioSettings",
                "  m_EditorClassIdentifier: ", "  SwitchSettingsMigration: 1",
            };
            foreach (var (k, v) in OriginalSettings)
            {
                switch (v)
                {
                    case (int Platform, object Value)[] pv:
                        if (pv.Length == 0) { lines.Add("  " + k + ": []"); break; }
                        lines.Add("  " + k + ":");
                        foreach (var item in pv)
                        {
                            lines.Add("  - Platform: " + item.Platform);
                            lines.Add("    Value: " + (item.Value is string sv ? YamlStr(sv) : Convert.ToString(item.Value, System.Globalization.CultureInfo.InvariantCulture)));
                        }
                        break;
                    case string[] sa:
                        if (sa.Length == 0) { lines.Add("  " + k + ": []"); break; }
                        lines.Add("  " + k + ":");
                        foreach (string s in sa) lines.Add("  - " + YamlStr(s));
                        break;
                    case string s1: lines.Add("  " + k + ": " + YamlStr(s1)); break;
                    default: lines.Add("  " + k + ": " + Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture)); break;
                }
            }
            return string.Join("\n", lines) + "\n";
        }

        // ---- the unitypackage: a .tar.gz of <guid>/pathname, <guid>/asset, <guid>/asset.meta ----
        static TarInputStream OpenPackage(string pkg)
        {
            var fs = File.OpenRead(pkg);
            return new TarInputStream(new GZipInputStream(fs), Encoding.UTF8);
        }

        // The Editor loads the logging library (fmodstudioL.dll). The package ships it in staging/, disabled everywhere; the editor
        // integration moves it next to fmodstudio.dll in a multi-step update that does not run in batch mode. It is put there here:
        // platforms/win/lib/x86_64/fmodstudioL.dll, for the Editor only (the Windows player uses fmodstudio.dll).
        const string StagedWinLib = "staging/win/lib/x86_64/fmodstudioL.dll";
        const string WinLib = "platforms/win/lib/x86_64/fmodstudioL.dll";

        static string MetaGuid(string metaFile)
        {
            foreach (string line in File.ReadLines(metaFile))
                if (line.StartsWith("guid:", StringComparison.Ordinal)) return line.Substring(5).Trim();
            return DefaultSettingsGuid;
        }

        static bool WantedPath(string path) => path.StartsWith(Prefix, StringComparison.Ordinal) && (path.Substring(Prefix.Length) == StagedWinLib || !Skip.Any(k => path.Substring(Prefix.Length).StartsWith(k, StringComparison.Ordinal)));

        // "<guid>/asset.meta" -> (guid, "asset.meta"); null for anything else
        static bool Split(string entryName, out string guid, out string file)
        {
            string n = entryName.Replace('\\', '/');
            while (n.StartsWith("./")) n = n.Substring(2);
            int slash = n.IndexOf('/');
            guid = slash > 0 ? n.Substring(0, slash) : null;
            file = slash > 0 ? n.Substring(slash + 1) : null;
            return guid != null && file != null && file.Length > 0;
        }

        [MenuItem("Revival/Pipeline/FMOD: install from package...")]
        public static void Run()
        {
            string pkg = Pipe.Arg("package");
            if (pkg == null && !Application.isBatchMode)
                pkg = EditorUtility.OpenFilePanel("FMOD for Unity package (FMOD for Unity 202.unitypackage)", "", "unitypackage");
            if (string.IsNullOrEmpty(pkg))
            {
                if (Application.isBatchMode) Pipe.Fail("usage: -executeMethod Revival.Pipeline.FmodSetup.Run -package <path to the FMOD for Unity .unitypackage>   (Asset Store or fmod.com)");
                return;
            }
            Install(pkg);
            if (!Application.isBatchMode) AssetDatabase.Refresh();
        }

        public static void Install(string pkg)
        {
            pkg = Path.GetFullPath(pkg);
            string dest = Dest;

            // pass 1: which package entries (guid -> project path) are wanted
            var paths = new Dictionary<string, string>();   // guid -> pathname
            var hasAsset = new HashSet<string>();
            using (TarInputStream tar = OpenPackage(pkg))
            {
                TarEntry e;
                while ((e = tar.GetNextEntry()) != null)
                {
                    if (e.IsDirectory || !Split(e.Name, out string guid, out string file)) continue;
                    if (file == "asset") hasAsset.Add(guid);
                    else if (file == "pathname")
                    {
                        using (var ms = new MemoryStream())
                        {
                            tar.CopyEntryContents(ms);
                            string[] lines = new UTF8Encoding(false).GetString(ms.ToArray()).Split('\n');
                            if (lines.Length > 0) paths[guid] = lines[0].Trim();
                        }
                    }
                }
            }
            var wanted = new Dictionary<string, string>();   // guid -> destination file
            foreach (var kv in paths)
            {
                if (!hasAsset.Contains(kv.Key) || !WantedPath(kv.Value)) continue;
                string rel = kv.Value.Substring(Prefix.Length);
                if (rel == StagedWinLib) rel = WinLib;
                if (rel.Split('/').Contains("..")) Pipe.Fail(pkg + ": unsafe path " + kv.Value);
                wanted[kv.Key] = Path.Combine(dest, rel.Replace('/', Path.DirectorySeparatorChar));
            }
            int n = wanted.Count;
            if (n < 20) Pipe.Fail(pkg + ": only " + n + " files matched; is this the FMOD for Unity package?");

            // pass 2: copy them (asset and asset.meta) into the project
            if (Directory.Exists(dest)) Directory.Delete(dest, true);
            using (TarInputStream tar = OpenPackage(pkg))
            {
                TarEntry e;
                while ((e = tar.GetNextEntry()) != null)
                {
                    if (e.IsDirectory || !Split(e.Name, out string guid, out string file)) continue;
                    if (!wanted.TryGetValue(guid, out string dst) || (file != "asset" && file != "asset.meta")) continue;
                    if (file == "asset.meta") dst += ".meta";
                    Directory.CreateDirectory(Path.GetDirectoryName(dst));
                    using (var fs = File.Create(dst)) tar.CopyEntryContents(fs);
                }
            }

            // the Editor's fmodstudioL.dll: importer settings of fmodstudio.dll (Editor on), minus the Windows player
            string lib = Path.Combine(dest, WinLib.Replace('/', Path.DirectorySeparatorChar));
            string plain = Path.Combine(Path.GetDirectoryName(lib), "fmodstudio.dll.meta");
            if (File.Exists(lib) && File.Exists(plain))
            {
                string meta = File.ReadAllText(plain);
                meta = System.Text.RegularExpressions.Regex.Replace(meta, @"^guid: .*$", "guid: a5b20e5cddf68ce4f8061b9269db1090", System.Text.RegularExpressions.RegexOptions.Multiline);
                meta = System.Text.RegularExpressions.Regex.Replace(meta, @"(    Win64:\r?\n      enabled: )1", "${1}0");
                File.WriteAllText(lib + ".meta", meta);
            }
            else Pipe.Fail(lib + ": fmodstudioL.dll or fmodstudio.dll.meta missing (FMOD for Unity package)");

            // Android: RuntimeUtils.EnforceLibraryOrder gets a first step that loads libfmod/libfmodstudio through
            // native/Assets/Plugins/Android/NativeLibs.java. FMOD's own Java init and JNI side load libraries with
            // System.loadLibrary; from Unity 6's main thread (a native thread under GameActivity) that searches the system
            // namespace and fails; from an app class the app's libraries are found (see NativeLibs.java).
            string ru = Path.Combine(dest, "src", "RuntimeUtils.cs");
            if (!File.Exists(ru)) Pipe.Fail(ru + ": missing (FMOD for Unity package)");
            var utf8 = new UTF8Encoding(false);
            string src = utf8.GetString(File.ReadAllBytes(ru));   // keeps a BOM and the line ends as they are
            const string sig = "public static void EnforceLibraryOrder()";
            int at = src.IndexOf(sig, StringComparison.Ordinal);
            if (at < 0 || src.IndexOf(sig, at + sig.Length, StringComparison.Ordinal) >= 0)
                Pipe.Fail(ru + ": expected exactly one " + sig + " (FMOD for Unity package)");
            int brace = src.IndexOf('{', at) + 1;
            string nl = src.Contains("\r\n") ? "\r\n" : "\n";
            string patch = string.Join(nl, new[]
            {
                "",
                "#if UNITY_ANDROID && !UNITY_EDITOR",
                "            // REVIVAL: Revival.Pipeline.FmodSetup (load the libraries from an app class, see Plugins/Android/NativeLibs.java)",
                "            try",
                "            {",
                "                using (var nativeLibs = new AndroidJavaClass(\"com.eclip5e.revival.NativeLibs\"))",
                "                {",
                "                    nativeLibs.CallStatic(\"loadLibrary\", FMOD.VERSION.dll);",
                "                    nativeLibs.CallStatic(\"loadLibrary\", FMOD.Studio.STUDIO_VERSION.dll);",
                "                }",
                "            }",
                "            catch (Exception e)",
                "            {",
                "                Debug.LogWarning(\"[FMOD] NativeLibs.loadLibrary failed: \" + e.Message);",
                "            }",
                "#endif",
            }) + nl;
            File.WriteAllBytes(ru, utf8.GetBytes(src.Insert(brace, patch)));

            string guidMeta = Path.Combine(dest, "src", "Settings.cs.meta");
            string settingsGuid = File.Exists(guidMeta) ? MetaGuid(guidMeta) : DefaultSettingsGuid;
            string res = Path.Combine(dest, "Resources");
            Pipe.WriteText(Path.Combine(res, "FMODStudioSettings.asset"), SettingsAsset(settingsGuid));
            Pipe.WriteText(Path.Combine(res, "FMODStudioSettings.asset.meta"),
                "fileFormatVersion: 2\nguid: 6b1c1f0d1a2e4b3c9d8e7f6a5b4c3d21\nNativeFormatImporter:\n  externalObjects: {}\n" +
                "  mainObjectFileID: 11400000\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n");
            Pipe.Log("FMOD: " + n + " files -> " + Path.GetRelativePath(Pipe.Root, dest).Replace('\\', '/') +
                     " (+ Resources/FMODStudioSettings.asset, RuntimeUtils Android patch)");
        }
    }
}
