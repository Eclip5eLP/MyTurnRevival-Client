// Fill the native/ Unity project with what comes from the original game (all of it git-ignored there):
//
//   native/Assets/hotres/<path>          the original asset bundles listed in BUNDLES, at their original asset paths
//                                        (Assets/HotRes/... in the 2.1 project; the rip lowercases folder names), so the
//                                        ported AssetBundleManager finds them under the original names. Config tables = global 2.1
//                                        + content/cfg_patches + content/lang (rules: CfgPatch)
//   native/Assets/Ripped/<path>          everything those assets and SCENES reference that is not in a listed bundle
//   native/BundleMap.json                {bundle name: [asset paths]} for NativeBuild.BuildContent
//   native/Assets/Game/Generated/        the game's C# as stubs (Assembly-CSharp + firstpass), compiled into the hot-update
//                                        assembly `Game`; the game logic is C# (native/Assets/Game/Revival)
//   native/Assets/Plugins/Ripped/        third-party DLLs from the build (stubs), minus the ones replaced by real code
//
// Stubs that have a port in native/Assets/Game/Ported/<same relative path> (in git, same .meta GUID so prefabs still find
// the script) are left out of Generated/.
//
// Then: TMP references -> ugui 2.0 (RemapDll) and the stub fixes (StubFixes).
// Re-running replaces those folders. Input is only read.
//
// Unity -batchmode -nographics -quit -projectPath native -executeMethod Revival.Pipeline.Import.Run
//       [-rip build/work/rip/cn21/ExportedProject] [-cfg build/extracted/2.1/cfg/TextAsset] [-unity <Unity editor dir>]
//
// The code is split over Import.cs (the run and what Unity is shown), ImportAssets.cs (assets, bundles, pictures),
// ImportStubs.cs (stubs, plugins, shaders) and ImportFixes.cs (texture and sprite settings, prefab rewrites).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;

namespace Revival.Pipeline
{
    public static partial class Import
    {
        // Bundles imported so far (grows with the port); names as in lists/manifest_2.1_all_bundles.txt. MainScene loads the first
        // seven at start, the scenes preload ui_active/ui_sdk (login) and ui_lobby (home).
        static readonly string[] BUNDLES =
        {
            "assets/hotres/cfg.bundle", "assets/hotres/shaders.bundle", "assets/hotres/ui/ui_maincommon.bundle",
            "assets/hotres/ui/ui_common.bundle", "assets/hotres/materials.bundle", "assets/hotres/audio.bundle",
            "assets/hotres/ui/ui_active.bundle", "assets/hotres/ui/ui_sdk.bundle",
            "assets/hotres/ui/ui_lobby.bundle",
        };
        // ... and every bundle under these prefixes (one picture per bundle: the game derives the bundle name from the asset path)
        // Every content folder of the 2.1 manifest except fmod (FMOD is not used; all sound goes through AudioMgr). The battle
        // needs battleground/hero/char (scenes, heroes, actors and their fx), music, vocal (hero voices) and uncompressed.
        static readonly string[] BUNDLE_PREFIXES =
        {
            "assets/hotres/sglpic/", "assets/hotres/ui/", "assets/hotres/battleground/", "assets/hotres/hero/",
            "assets/hotres/char/", "assets/hotres/music/", "assets/hotres/vocal/", "assets/hotres/uncompressed/",
            "assets/hotres/fmod/",   // FMOD master bank + strings (FmodMgr loads them before any event)
        };
        // Scenes (in data.unity3d in the original; here in a scene bundle of our own because they use hot-update scripts)
        // The game's scenes, loaded by name from scenes.bundle. Not Scene_Obb (no OBB: the app ships its snapshot instead).
        static readonly string[] SCENES =
        {
            "Assets/Scenes/Scene_Main/Scene_Main.unity", "Assets/Scenes/Scene_Login/Scene_Login.unity",
            "Assets/Scenes/Scene_Home/Scene_Home.unity", "Assets/Scenes/Scene_Loading/Scene_Loading.unity",
            "Assets/Scenes/Scene_Common/Scene_Common.unity", "Assets/Scenes/Scene_PVP/Scene_Pvp.unity",
            "Assets/Scenes/Scene_BattleLoading/Scene_BattleLoading.unity",
            "Assets/Scenes/Scene_ReconnectBsttleLoading/Scene_ReconnectBattleLoading.unity",
            "Assets/Scenes/Scene_VS/Scene_VS.unity",
            "Assets/Scenes/Scene_Upgrade/Scene_Upgrade.unity",   // the original in-app updater's screen
        };
        const string SCENE_BUNDLE = "scenes.bundle";
        const string TMP_DLL_GUID = "67dfb1fdfb2b407222eda8e23ac8b724";   // Unity.TextMeshPro.dll in the rip
        // DLLs from the rip that are not used: TMP is in ugui 2.0; CString/Debugger belonged to the Lua runtime
        static readonly HashSet<string> DROP_DLLS = new HashSet<string>
        {
            "Unity.TextMeshPro.dll", "CString.dll", "Debugger.dll", "System.Runtime.CompilerServices.Unsafe.dll",
            "Google.Protobuf.dll",   // real Google.Protobuf in native/Assets/Plugins/Protobuf
            "DOTween.dll", "DOTween43.dll", "DOTween46.dll",   // real DOTween in native/Assets/Plugins/DOTween
        };
        // stub files of the Lua runtime (gone) or replaced by the shell
        static readonly HashSet<string> DROP_STUB_DIRS = new HashSet<string>
        {
            "LuaInterface", "Properties",   // Properties/AssemblyInfo.cs: two of them would clash in one assembly
            "ICSharpCode",   // SharpZipLib: the real library is in native/Assets/Plugins/SharpZipLib
        };
        static readonly HashSet<string> DROP_STUB_FILES = new HashSet<string>
        {
            "LuaClient.cs", "LuaResLoader.cs", "LuaLooper.cs", "LuaCoroutine.cs", "LuaProfiler.cs", "LuaConst.cs",
            "DelegateFactory.cs", "LuaBinder.cs", "LuaManager.cs", "LuaLoader.cs",
        };
        // firstpass stubs outside FMOD/ and FMODUnity/ that are FMOD for Unity scripts (timeline, resonance addon)
        static readonly HashSet<string> FMOD_STUB_FILES = new HashSet<string>
        {
            "FMODEventMixerBehaviour", "FMODEventPlayable", "FMODEventPlayableBehavior", "FMODEventTrack",
            "FmodResonanceAudio", "FmodResonanceAudioRoom",
        };
        static readonly HashSet<string> YAML_EXT = new HashSet<string>
        {
            ".prefab", ".unity", ".asset", ".mat", ".anim", ".controller", ".overrideController", ".spriteatlas",
            ".playable", ".fontsettings", ".renderTexture", ".cubemap", ".mask",
        };

        // ---- run state ----
        static string ROOT, NATIVE, ASSETS, CONTENT, HOT, RIPPED;
        static string RipDir, SrcAssets, AbRoot, CfgDir, UnityDir;

        [MenuItem("Revival/Pipeline/Import")]
        public static void Run()
        {
            DateTime t0 = DateTime.UtcNow;
            ROOT = ImportIo.Full(Pipe.Root);
            NATIVE = ROOT + "/native";
            ASSETS = NATIVE + "/Assets";
            CONTENT = ROOT + "/content";
            HOT = ASSETS + "/hotres";
            RIPPED = ASSETS + "/Ripped";
            RipDir = ImportIo.Full(Pipe.Arg("rip", ROOT + "/build/work/rip/cn21/ExportedProject"));
            CfgDir = ImportIo.Full(Pipe.Arg("cfg", ROOT + "/build/extracted/2.1/cfg/TextAsset"));
            UnityDir = ImportIo.Full(Pipe.Arg("unity", Path.GetDirectoryName(EditorApplication.applicationContentsPath)));
            SrcAssets = RipDir + "/Assets";
            AbRoot = SrcAssets + "/AssetBundles";
            RunImport(t0);
        }

        // ----------------------------------------------------------------------------------------------------------------
        // The import rebuilds native/Assets from the rip (deleting and rewriting whole folders keeps it simple and leaves
        // nothing stale), but Unity is shown only what really changed:
        //   - a file whose content comes out the same gets its old timestamp back;
        //   - a file Unity rewrote after the last import (the build re-saves the rip's materials in its own format, an import
        //     upgrades an old .meta) keeps Unity's version, as long as the import writes the same as last time: otherwise
        //     every build would put the rip's version back and Unity would import thousands of assets again.
        // build/work/import_index.json: rel path -> [size, mtime_ns, hash on disk, hash of what the import wrote].
        // ----------------------------------------------------------------------------------------------------------------
        sealed class Ent
        {
            public long Size, Mtime;      // Mtime: ns since 1970, as Python's st_mtime_ns
            public string Hash;           // of the file on disk
            public string Out;            // of what the import wrote
        }

        const long TicksAt1970 = 621355968000000000L;

        static void RunImport(DateTime t0)
        {
            string assets = ASSETS;
            string indexFile = ROOT + "/build/work/import_index.json";
            var prev = LoadIndex(indexFile);
            var before = Index(assets, prev);
            // files Unity changed since the last import: their current content, to put back if the import writes the same again
            var keep = new Dictionary<string, byte[]>();
            foreach (var kv in before)
            {
                string o = prev.TryGetValue(kv.Key, out Ent pe) ? pe.Out : null;
                if (o != null && o != kv.Value.Hash && kv.Value.Size < (8 << 20))
                    keep[kv.Key] = File.ReadAllBytes(assets + "/" + kv.Key);
            }
            Pipe.Log($"index: {before.Count} files, {keep.Count} changed by Unity since the last import ({Secs(t0)} s)");
            ImportAll();
            var after = Index(assets, before);   // untouched files keep their hash; rewritten ones are hashed again
            int restored = 0, kept = 0, changed = 0, nw = 0;
            var index = new Dictionary<string, Ent>();
            foreach (var kv in after)
            {
                string rel = kv.Key;
                Ent cur = kv.Value;
                before.TryGetValue(rel, out Ent old);
                string path = assets + "/" + rel;
                if (old == null) nw++;
                else if (keep.TryGetValue(rel, out byte[] unity) && prev.TryGetValue(rel, out Ent pe2) && pe2.Out == cur.Hash)
                {
                    File.WriteAllBytes(path, unity);   // the import wrote what it wrote last time: Unity's version stays
                    SetMtime(path, old.Mtime);
                    index[rel] = new Ent { Size = old.Size, Mtime = old.Mtime, Hash = old.Hash, Out = cur.Hash };
                    kept++;
                    continue;
                }
                else if (old.Hash == cur.Hash)
                {
                    if (old.Mtime != cur.Mtime)
                    {
                        SetMtime(path, old.Mtime);
                        cur.Mtime = old.Mtime;
                        restored++;
                    }
                }
                else changed++;
                index[rel] = new Ent { Size = cur.Size, Mtime = cur.Mtime, Hash = cur.Hash, Out = cur.Hash };
            }
            int gone = before.Keys.Count(rel => !after.ContainsKey(rel));
            SaveIndex(indexFile, index);
            Pipe.Log($"unchanged for Unity: {restored} rewritten files kept their timestamp, {kept} kept the version Unity saved; " +
                     $"{changed} changed, {nw} new, {gone} gone ({Secs(t0)} s in all)");
        }

        static string Secs(DateTime t0) => ((int)Math.Round((DateTime.UtcNow - t0).TotalSeconds)).ToString();

        static void SetMtime(string path, long ns)
        {
            File.SetLastWriteTimeUtc(path, new DateTime(ns / 100 + TicksAt1970, DateTimeKind.Utc));
        }

        static Dictionary<string, Ent> LoadIndex(string file)
        {
            var res = new Dictionary<string, Ent>();
            if (!File.Exists(file)) return res;
            // the index of the Python importer (rel path -> [..]) used another hash: it is not read
            if (!(Json.Parse(File.ReadAllText(file)) is JObj root) || !(root.Obj("files") is JObj files)) return res;
            foreach (string rel in files.Keys)
            {
                if (!(files[rel] is List<object> e) || e.Count < 4) continue;
                res[rel] = new Ent { Size = Convert.ToInt64(e[0]), Mtime = Convert.ToInt64(e[1]), Hash = (string)e[2], Out = (string)e[3] };
            }
            return res;
        }

        static void SaveIndex(string file, Dictionary<string, Ent> index)
        {
            var files = new JObj();
            foreach (var kv in index)
                files[kv.Key] = new List<object> { kv.Value.Size, kv.Value.Mtime, kv.Value.Hash, kv.Value.Out };
            var root = new JObj();
            root["hash"] = "md5";
            root["files"] = files;
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            ImportIo.Wr(file, Json.Compact(root));
        }

        /// <summary>rel path -> size, mtime, hash for every file under root; the hash is taken from prev when size and mtime
        /// still match (the file was not touched since), so an unchanged tree is not read again.</summary>
        static Dictionary<string, Ent> Index(string root, Dictionary<string, Ent> prev)
        {
            var res = new Dictionary<string, Ent>();
            if (!Directory.Exists(root)) return res;
            var rels = new List<string>();
            var ents = new List<Ent>();
            foreach (FileInfo fi in new DirectoryInfo(root).EnumerateFiles("*", SearchOption.AllDirectories))
            {
                rels.Add(ImportIo.Rel(root, ImportIo.N(fi.FullName)));
                ents.Add(new Ent { Size = fi.Length, Mtime = (fi.LastWriteTimeUtc.Ticks - TicksAt1970) * 100 });
            }
            ImportIo.Par(Enumerable.Range(0, rels.Count), i =>
            {
                Ent e = ents[i];
                e.Hash = prev.TryGetValue(rels[i], out Ent old) && old.Size == e.Size && old.Mtime == e.Mtime
                    ? old.Hash : ImportIo.Md5File(root + "/" + rels[i]);
            });
            for (int i = 0; i < rels.Count; i++) res[rels[i]] = ents[i];
            return res;
        }
    }
}
