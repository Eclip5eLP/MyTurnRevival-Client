// Rip the pictures the live CDN serves from the older APKs, which the CN 2.1 rip (build/work/rip/cn21) does not have.
// (Port of tools/native_rip_extra.py.)
//
// The live CDN build takes every bundle from the first of: global 2.1, CN 2.1, CN 1.6, the salvaged 2020
// APK. 612 bundles exist only in CN 1.6 / 2020. 565 are sglpic pictures the 2.1 client still loads, e.g. the English
// rule pages (sglpic_rule/gamerules_en_0N: their names are built in code, so no config lists them) and backgrounds such
// as sglpic_bg/ui_lobby_signin_bg. The other 47 (char/char_hNNN, hero/hero_com) are the 2020 hero layout that 2.1 never
// loads (it uses char_hNNN_sN), so they are left out.
//
// Unity -batchmode -nographics -quit -projectPath native -executeMethod Revival.Pipeline.RipExtra.Run [-stage-only] [-port 8765] -logFile -
//   stages the bundles in build/work/rip_input/live_extra, lists them in lists/live_extra_bundles.txt, rips them to build/work/rip/live_extra
// The import step copies them like the CN 2.1 bundles.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;

namespace Revival.Pipeline
{
    public static class RipExtra
    {
        const string AB = "assets/Assetbundles/Android";

        [MenuItem("Revival/Pipeline/Rip extra bundles of the older APKs (live_extra)")]
        public static void Run()
        {
            // the CDN build's order; the first source holding a bundle wins
            var sources = new[]
            {
                ("2.1", Path.Combine(Pipe.Build, "raw", "apk_2.1_unpacked", AB)),
                ("cn2.1", Path.Combine(Pipe.Build, "raw", "apk_cn_2.1_unpacked", AB)),
                ("cn1.6", Path.Combine(Pipe.Build, "raw", "apk_cn_1.6_unpacked", AB)),
                ("2020", Path.Combine(Pipe.Build, "raw", "apk_2020_salvaged", AB)),
            };
            string stage = Path.Combine(Pipe.Build, "work", "rip_input", "live_extra");
            string outDir = Path.Combine(Pipe.Build, "work", "rip", "live_extra");
            string list = Path.Combine(Pipe.Root, "lists", "live_extra_bundles.txt");

            var chosen = new Dictionary<string, (string name, string path)>();
            foreach (var (name, root) in sources)
            {
                if (!Directory.Exists(root)) continue;
                foreach (string p in Directory.EnumerateFiles(root, "*.bundle", SearchOption.AllDirectories))
                {
                    string rel = p.Substring(root.Length).TrimStart('\\', '/').Replace('\\', '/').ToLowerInvariant();
                    if (!chosen.ContainsKey(rel)) chosen[rel] = (name, p);
                }
            }
            var extra = chosen.Where(kv => (kv.Value.name == "cn1.6" || kv.Value.name == "2020") && kv.Key.StartsWith("assets/hotres/sglpic/", StringComparison.Ordinal))
                              .OrderBy(kv => kv.Key, StringComparer.Ordinal).ToList();
            if (Directory.Exists(stage)) Directory.Delete(stage, true);
            foreach (var kv in extra)
            {
                string dst = Path.Combine(stage, AB, kv.Key);
                Directory.CreateDirectory(Path.GetDirectoryName(dst));
                File.Copy(kv.Value.path, dst, true);
            }
            var sb = new StringBuilder();
            foreach (var kv in extra) sb.Append(kv.Key).Append('\t').Append(kv.Value.name).Append('\n');
            Pipe.WriteText(list, sb.ToString());
            Pipe.Log(extra.Count + " bundles staged (" + extra.Count(kv => kv.Value.name == "2020") + " from 2020, "
                     + extra.Count(kv => kv.Value.name == "cn1.6") + " from CN 1.6) -> lists/live_extra_bundles.txt");
            if (Pipe.Flag("stage-only")) return;
            AssetRipperRun.Run(stage, outDir, int.Parse(Pipe.Arg("port", "8765")));
        }
    }
}
