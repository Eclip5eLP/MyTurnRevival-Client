// FastUpdate: ship config changes to the Unity port without Unity building anything (seconds instead of a ~20 minute content build).
// Port of the config part of tools/native_fast_update.py.
//
// The config tables are plain TextAssets in an asset bundle (assets/hotres/cfg.bundle). This takes the content as last built
// (build/native/cdn/<Platform>/, which must be what is live), puts every config table (global 2.1 + content/cfg_patches + content/lang,
// the rules of CfgPatch) that differs from that bundle into it, and updates the content's version, updateFiles, snapshot.txt and both
// manifest.json. Everything else (Game.dll, the other bundles, the bundle index) stays byte for byte, so players download only the
// changed bundle(s). Running games show the update dialog in the lobby within ~2 minutes; after the download the app restarts once
// (Entry.NeedsAppRestart) so the new config is active at once.
//
// The same changes are written into the Unity project (native/Assets/hotres/cfg), so the next full content build contains them too.
//
// Not for: pictures, code (Game.dll), new tables, prefabs. Those need the full content build. (The Python tool could also replace
// pictures, compile Game.dll and upload; none of that is ported.)
//
//   Unity -batchmode -nographics -quit -projectPath native -executeMethod Revival.Pipeline.FastUpdate.Run -version 3.1.0-p1.90 [-dryRun] [-platforms android,win64] [-cdn <content folder>] -logFile -
//   -dryRun only lists what would change.
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Revival.Pipeline
{
    public static class FastUpdate
    {
        const string CfgBundle = "assets/hotres/cfg.bundle";

        static string Hot => Path.Combine(Pipe.Native, "Assets", "hotres");
        static string GlobalCfg => Path.Combine(Pipe.Build, "extracted", "2.1", "cfg", "TextAsset");

        static string Norm(string s) => s.Replace("\r\n", "\n");

        static string Md5(byte[] b)
        {
            using (var m = MD5.Create())
            {
                var sb = new StringBuilder();
                foreach (byte x in m.ComputeHash(b)) sb.Append(x.ToString("x2"));
                return sb.ToString();
            }
        }

        // Python's text-mode read: any line end becomes \n
        static string ReadUniversal(string path)
        {
            return new UTF8Encoding(false).GetString(File.ReadAllBytes(path)).Replace("\r\n", "\n").Replace('\r', '\n');
        }

        /// <summary>{container path: new text} for config tables whose built text differs from the bundle.</summary>
        static JObj CfgChanges(BundleKit bundle, CfgPatch.Sources src)
        {
            var entries = new Dictionary<string, BundleKit.Asset>(StringComparer.Ordinal);
            var order = new List<string>();
            foreach (BundleKit.ContainerEntry e in bundle.Container())
            {
                if (!e.Path.EndsWith(".json", StringComparison.Ordinal) || e.Asset == null) continue;
                if (!entries.ContainsKey(e.Path)) order.Add(e.Path);
                entries[e.Path] = e.Asset;
            }
            var changes = new JObj();
            foreach (string path in order)
            {
                BundleKit.Asset obj = entries[path];
                string name = obj.Name;
                if (!name.StartsWith("Cfg_", StringComparison.Ordinal)) continue;     // e.g. version.json: not a config table (the import only builds Cfg_*.json)
                string g = Path.Combine(GlobalCfg, name);
                if (!File.Exists(g)) continue;                                        // not in global 2.1: the import keeps the CN version
                string text = ReadUniversal(g);
                string patched = CfgPatch.PatchTable(name, text, src);
                string now = patched ?? text;
                if (Norm(obj.Text()) != Norm(now)) changes[path] = now;
            }
            return changes;
        }

        // The Unity project file a bundle asset comes from (container paths are lowercased: match case-insensitively).
        static string HotFile(string containerPath)
        {
            string rel = containerPath.Substring("assets/hotres/".Length);
            string p = Hot;
            foreach (string part in rel.Split('/'))
            {
                string hit = null;
                if (Directory.Exists(p))
                    foreach (string c in Directory.GetFileSystemEntries(p))
                        if (string.Equals(Path.GetFileName(c), part, StringComparison.OrdinalIgnoreCase)) { hit = c; break; }
                if (hit == null) { Pipe.Fail(containerPath + ": not in native/Assets/hotres"); return null; }
                p = hit;
            }
            return p;
        }

        static void SetLine(List<string> lines, string name, byte[] data)
        {
            string m = Md5(data);
            for (int i = 0; i < lines.Count; i++)
                if (lines[i].StartsWith(name + "|", StringComparison.Ordinal))
                {
                    lines[i] = name + "|" + m + "|" + data.Length + "|" + m;
                    return;
                }
            Pipe.Fail("updateFiles has no line for " + name);
        }

        static bool HasLine(List<string> lines, string name)
        {
            foreach (string l in lines) if (l.StartsWith(name + "|", StringComparison.Ordinal)) return true;
            return false;
        }

        static void WriteLf(string path, string text) => File.WriteAllBytes(path, new UTF8Encoding(false).GetBytes(text));

        /// <summary>Patches one platform's content; returns what changed (paths below the platform folder), or what would change on a dry run.</summary>
        static List<string> UpdatePlatform(string cdn, string folder, string version, bool dry, CfgPatch.Sources src)
        {
            string root = Path.Combine(cdn, folder);
            string ab = Path.Combine(root, "Assetbundles", "Android");
            var changed = new List<string>();
            string bundlePath = Path.Combine(ab, CfgBundle);
            if (!File.Exists(bundlePath)) { Pipe.Fail(bundlePath + " not found (build the content first)"); return changed; }

            BundleKit kit = BundleKit.Open(bundlePath);
            JObj ch;
            try
            {
                ch = CfgChanges(kit, src);
                if (ch.Count == 0) { Pipe.Log("  " + folder + ": nothing changed"); return changed; }
                foreach (string p in ch.Keys) Pipe.Log("  " + folder + ": " + CfgBundle + " <- " + p);
                if (dry) { changed.Add(CfgBundle); return changed; }

                var uf = new List<string>(ReadUniversal(Path.Combine(ab, "updateFiles")).Split('\n'));
                var snapFile = Path.Combine(root, "snapshot.txt");
                var snap = new List<string>(ReadUniversal(snapFile).Split('\n'));

                foreach (string path in ch.Keys)
                {
                    BundleKit.Asset a = null;
                    foreach (BundleKit.ContainerEntry e in kit.Container()) if (e.Path == path && e.Asset != null) a = e.Asset;
                    a.SetText((string)ch[path]);
                }
                kit.Save(bundlePath);                                  // LZ4; closes the kit
                byte[] data = File.ReadAllBytes(bundlePath);
                SetLine(uf, CfgBundle, data);
                if (HasLine(snap, CfgBundle)) SetLine(snap, CfgBundle, data);
                changed.Add("Assetbundles/Android/" + CfgBundle);
                foreach (string path in ch.Keys)                      // the Unity project gets the same text (next full build)
                    WriteLf(HotFile(path), (string)ch[path]);

                string manFile = Path.Combine(root, "manifest.json");
                string man = Regex.Replace(ReadUniversal(manFile), "\"version\": \"[^\"]*\"", m => "\"version\": \"" + version + "\"");
                WriteLf(manFile, man);
                WriteLf(Path.Combine(ab, "manifest.json"), man);
                byte[] manBytes = new UTF8Encoding(false).GetBytes(man);
                SetLine(uf, "manifest.json", manBytes);
                if (HasLine(snap, "manifest.json")) SetLine(snap, "manifest.json", manBytes);
                uf[0] = version;
                snap[0] = version;
                WriteLf(Path.Combine(ab, "updateFiles"), string.Join("\n", uf));
                WriteLf(snapFile, string.Join("\n", snap));
                return changed;
            }
            finally { kit.Dispose(); }
        }

        /// <summary>Command line entry: -version &lt;new content version&gt; [-dryRun] [-platforms android,win64] [-cdn &lt;content folder&gt;]</summary>
        public static void Run()
        {
            string version = Pipe.Arg("version");
            if (version == null) Pipe.Fail("FastUpdate needs -version <new content version>, e.g. 3.1.0-p1.90");
            bool dry = Pipe.Flag("dryRun") || Pipe.Flag("dry-run");
            string cdn = Pipe.Arg("cdn") != null ? Path.GetFullPath(Pipe.Arg("cdn")) : Path.Combine(Pipe.Build, "native", "cdn");
            var folders = new List<string>();
            foreach (string p in Pipe.Arg("platforms", "android,win64").Split(','))
            {
                string k = p.Trim();
                if (k == "android") folders.Add("Android");
                else if (k == "win64") folders.Add("StandaloneWindows64");
                else Pipe.Fail("unknown platform '" + k + "' (android, win64)");
            }

            string resVersion = Pipe.ReadText(Path.Combine(Pipe.Content, "res_version.txt")).Trim();
            CfgPatch.Sources src = CfgPatch.Load(resVersion);
            foreach (string folder in folders)
            {
                List<string> changed = UpdatePlatform(cdn, folder, version, dry, src);
                if (changed.Count > 0) Pipe.Log("  " + folder + ": " + (dry ? "would change " : "changed ") + string.Join(", ", changed));
            }
        }
    }
}
