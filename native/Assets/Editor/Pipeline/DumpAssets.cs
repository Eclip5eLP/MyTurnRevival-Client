// DumpAssets: dumps the assets of Unity asset bundles / serialized files into a folder (port of tools/dump_unity_assets.py).
// Output layout: <out>/<tag>/<Type>/<name>, where tag is the bundle's file name without ".bundle" (with its folder relative to the
// first input when that is a folder):
//   TextAsset  -> <name> (the raw bytes, no extension)      Font      -> <name>.ttf
//   Texture2D / Sprite -> <name>.png                         AudioClip -> its audio data (<name>.ogg / .wav / .m4a, see Audio)
// Everything else is counted as skipped. Prints a count per type like the Python did.
//   Unity -batchmode -nographics -quit -projectPath native -executeMethod Revival.Pipeline.DumpAssets.Dump -out <dir> -in <file or folder;file or folder;...>
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using AssetsTools.NET;
using UnityEditor;

namespace Revival.Pipeline
{
    public static class DumpAssets
    {
        [MenuItem("Revival/Pipeline/Dump assets of bundles...")]
        static void Menu()
        {
            string src = EditorUtility.OpenFolderPanel("Folder with the bundles to dump", Pipe.Build, "");
            if (string.IsNullOrEmpty(src)) return;
            string dst = EditorUtility.OpenFolderPanel("Dump into", Pipe.Build, "");
            if (string.IsNullOrEmpty(dst)) return;
            Run(dst, new List<string> { src });
        }

        /// <summary>Command line entry: -out &lt;folder&gt; -in &lt;file or folder&gt;[;...]</summary>
        public static void Dump()
        {
            string o = Pipe.Arg("out"), i = Pipe.Arg("in");
            if (o == null || i == null) Pipe.Fail("DumpAssets needs -out <folder> and -in <bundle file or folder>[;...]");
            Run(o, i.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries));
        }

        /// <summary>Dumps the assets of every input (a bundle / serialized file, or a folder searched for *.bundle) into outDir.</summary>
        public static void Run(string outDir, IEnumerable<string> inputs)
        {
            var args = new List<string>(inputs);
            var stats = new SortedDictionary<string, int>(StringComparer.Ordinal);
            var errors = new Dictionary<string, int>();
            var srcs = new List<string>();
            foreach (string a in args)
            {
                if (Directory.Exists(a))
                {
                    var found = new List<string>();
                    foreach (string f in Directory.EnumerateFiles(a, "*.bundle", SearchOption.AllDirectories)) found.Add(f);
                    found.Sort(StringComparer.OrdinalIgnoreCase);
                    srcs.AddRange(found);
                }
                else srcs.Add(a);
            }
            string first = args.Count > 0 ? args[0] : null;
            bool firstIsDir = first != null && Directory.Exists(first);

            foreach (string src in srcs)
            {
                BundleKit b;
                try { b = BundleKit.Open(src); }
                catch (Exception e)
                {
                    Count(stats, "bundle (load error)");
                    Pipe.Warn(src + ": " + e.Message);
                    continue;
                }
                using (b)
                {
                    string tag = Path.GetFileName(src).Replace(".bundle", "");
                    if (firstIsDir)
                    {
                        string rel = Path.GetRelativePath(first, Path.GetDirectoryName(Path.GetFullPath(src)));
                        tag = Path.Combine(rel, tag);
                    }
                    foreach (BundleKit.Asset obj in b.Assets)
                    {
                        string t = obj.TypeName;
                        try
                        {
                            switch (t)
                            {
                                case "Texture2D":
                                case "Sprite":
                                    {
                                        PixelImage img = t == "Texture2D" ? TextureDecoder.Texture(obj).FlipVertical() : TextureDecoder.Sprite(obj);
                                        Write(Path.Combine(outDir, tag, t, NameOf(obj) + ".png"), img.ToPng());
                                        break;
                                    }
                                case "TextAsset":
                                    Write(Path.Combine(outDir, tag, t, NameOf(obj)), obj.TextBytes());
                                    break;
                                case "AudioClip":
                                    DumpAudio(b, obj, Path.Combine(outDir, tag, t));
                                    break;
                                case "Font":
                                    {
                                        AssetTypeValueField f = obj.Fields();
                                        byte[] data = BundleKit.Asset.Bytes(f["m_FontData"]);
                                        if (data != null && data.Length > 0)
                                            Write(Path.Combine(outDir, tag, t, f["m_Name"].AsString + ".ttf"), data);
                                        break;
                                    }
                                default:
                                    Count(stats, t + " (skipped)");
                                    continue;
                            }
                            Count(stats, t);
                        }
                        catch (Exception e)
                        {
                            Count(stats, t + " (error)");
                            errors.TryGetValue(t, out int n);
                            errors[t] = n + 1;
                            if (n < 3) Pipe.Warn(src + ": " + t + " " + obj.PathId + " '" + obj.Name + "': " + e.Message);
                        }
                    }
                }
            }
            var sb = new StringBuilder("DumpAssets:");
            foreach (var kv in stats) sb.Append('\n').Append(kv.Value.ToString().PadLeft(6)).Append(' ').Append(kv.Key);
            Pipe.Log(sb.ToString());
        }

        static void Count(IDictionary<string, int> stats, string key)
        {
            stats.TryGetValue(key, out int n);
            stats[key] = n + 1;
        }

        // m_Name, or the path id when empty
        static string NameOf(BundleKit.Asset a) => string.IsNullOrEmpty(a.Name) ? a.PathId.ToString() : a.Name;

        static void Write(string path, byte[] data)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, data);
        }

        static bool _fsbWarned;

        // The clip's audio data as the file it is: Ogg / WAV / M4A streams as they are. UnityPy decoded FMOD sound banks (FSB5, what Unity
        // 2018 stores Vorbis clips in) to WAV with FMOD; that decoding is not ported, the bank is written as <name>.fsb.
        static void DumpAudio(BundleKit b, BundleKit.Asset obj, string dir)
        {
            AssetTypeValueField f = obj.Fields();
            string name = f["m_Name"].AsString;
            byte[] data = f["m_AudioData"].IsDummy ? null : BundleKit.Asset.Bytes(f["m_AudioData"]);
            if (data == null || data.Length == 0)
            {
                AssetTypeValueField r = f["m_Resource"];
                if (r.IsDummy) throw new InvalidOperationException("AudioClip with neither m_AudioData nor m_Resource");
                data = b.ReadStream(r["m_Source"].AsString, Convert.ToInt64(r["m_Offset"].AsObject), Convert.ToInt64(r["m_Size"].AsObject));
            }
            string ext;
            if (data.Length >= 4 && data[0] == 'O' && data[1] == 'g' && data[2] == 'g' && data[3] == 'S') ext = ".ogg";
            else if (data.Length >= 4 && data[0] == 'R' && data[1] == 'I' && data[2] == 'F' && data[3] == 'F') ext = ".wav";
            else if (data.Length >= 8 && data[4] == 'f' && data[5] == 't' && data[6] == 'y' && data[7] == 'p') ext = ".m4a";
            else
            {
                ext = ".fsb";
                if (!_fsbWarned) { _fsbWarned = true; Pipe.Warn("AudioClips in FMOD sound banks are written as .fsb (not decoded to WAV)"); }
            }
            Write(Path.Combine(dir, name + ext), data);
        }
    }
}
