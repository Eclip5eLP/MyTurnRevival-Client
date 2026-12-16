// AssetContainers: native/OriginalAssetPaths.json, the asset paths each original bundle lists (AssetBundle m_Container), per bundle
// (port of tools/native_containers.py).
//
// The game loads assets by these paths ("assets/hotres/vocal/.../vocal_ja_h002_bound1.wav"). The rip exports some assets in another
// format, so the port's file has another extension: audio .wav -> .ogg, atlas sprites .png -> a Sprite .asset, video .mp4 -> .m4v.
// The import step matches every port asset to its original path (same bundle, same folder and name) and NativeBuild names it so in the
// bundle, so lookups by the original path work.
//
// Bundles are taken from the sources in this order (global 2.1, CN 2.1, CN 1.6, 2020), as the live CDN serves them; a bundle found in
// an earlier source wins. The sources are <raw>/apk_*_unpacked/assets/Assetbundles/Android, raw = build/raw (-raw <dir> to change).
//   Unity -batchmode -nographics -quit -projectPath native -executeMethod Revival.Pipeline.AssetContainers.Run
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;

namespace Revival.Pipeline
{
    public static class AssetContainers
    {
        const string AB = "assets/Assetbundles/Android";

        [MenuItem("Revival/Pipeline/Write OriginalAssetPaths.json")]
        public static void Run()
        {
            string raw = Pipe.Arg("raw", Path.Combine(Pipe.Build, "raw"));
            string[] sources =
            {
                Path.Combine(raw, "apk_2.1_unpacked", AB), Path.Combine(raw, "apk_cn_2.1_unpacked", AB),
                Path.Combine(raw, "apk_cn_1.6_unpacked", AB), Path.Combine(raw, "apk_2020_salvaged", AB),
            };

            string mapFile = Path.Combine(Pipe.Native, "BundleMap.json");
            if (!File.Exists(mapFile)) Pipe.Fail(mapFile + " is missing (the import step writes it)");
            var wanted = new HashSet<string>(StringComparer.Ordinal);
            if (!(Json.Parse(Pipe.ReadText(mapFile)) is JObj map)) { Pipe.Fail(mapFile + " is not a JSON object"); return; }
            foreach (string k in map.Keys) wanted.Add(k);
            string extra = Path.Combine(Pipe.Root, "lists", "live_extra_bundles.txt");
            if (File.Exists(extra))
                foreach (string l in Pipe.ReadText(extra).Split('\n'))
                {
                    string line = l.TrimEnd('\r');
                    if (line.Length > 0) wanted.Add(line.Split('\t')[0]);
                }

            var names = new List<string>(wanted);
            names.Sort(StringComparer.Ordinal);
            var result = new JObj();
            var missing = new List<string>();
            int paths = 0;
            foreach (string b in names)
            {
                string src = null;
                foreach (string s in sources)
                {
                    string p = Path.Combine(s, b);
                    if (File.Exists(p)) { src = p; break; }
                }
                if (src == null) { missing.Add(b); continue; }            // bundles of our own (scenes, English images)
                var set = new SortedSet<string>(StringComparer.Ordinal);
                using (BundleKit kit = BundleKit.Open(src))
                    foreach (string path in kit.ContainerPaths()) set.Add(path.ToLowerInvariant());
                var list = new List<object>();
                foreach (string s in set) list.Add(s);
                result[b] = list;
                paths += list.Count;
            }

            string f = Path.Combine(Pipe.Native, "OriginalAssetPaths.json");
            Pipe.WriteText(f, PyJson.Dump(result, 0, true) + "\n");
            Pipe.Log(result.Count + " bundles, " + paths + " original asset paths -> " + f + "; " + missing.Count + " bundles without an original (ours)");
        }
    }
}
