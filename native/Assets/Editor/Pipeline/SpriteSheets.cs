// SpriteSheets: reads every sprite of the original 2.1 Android bundles into native/SpriteSheets.json, for the import step
// (port of tools/native_sprites.py).
//
// The rip's sprite exports (<Sprite>.asset) carry the tight-mesh bounds as m_Rect, not the sprite's rect (portrait cut-outs come out as a
// zoomed part of the figure), and the game picks sprites of a picture by index (LoadAllAssets<Sprite>()[i], "path.png|i" in the configs),
// so the order matters too. This takes both from the original bundles: per picture (container path, lowercased), its sprites in container
// order with name, rect, pivot (normalized), border, pixelsPerUnit.
//
// Default bundle folders: the CN 2.1 bundles (<raw>/apk_cn_2.1_unpacked/assets/Assetbundles/Android, raw = build/raw), then the
// live-only pictures staged by the RipExtra step (build/work/rip_input/live_extra/assets/Assetbundles/Android); a picture found in an
// earlier folder wins. Override with -bundleDirs <dir;dir;...> (and -raw <dir>).
//   Unity -batchmode -nographics -quit -projectPath native -executeMethod Revival.Pipeline.SpriteSheets.Run
using System;
using System.Collections.Generic;
using System.IO;
using AssetsTools.NET;
using UnityEditor;

namespace Revival.Pipeline
{
    public static class SpriteSheets
    {
        [MenuItem("Revival/Pipeline/Write SpriteSheets.json")]
        public static void Run()
        {
            var srcs = new List<string>();
            string dirs = Pipe.Arg("bundleDirs");
            if (dirs != null) srcs.AddRange(dirs.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries));
            else
            {
                string raw = Pipe.Arg("raw", Path.Combine(Pipe.Build, "raw"));
                srcs.Add(Path.Combine(raw, "apk_cn_2.1_unpacked", "assets", "Assetbundles", "Android"));
                srcs.Add(Path.Combine(Pipe.Build, "work", "rip_input", "live_extra", "assets", "Assetbundles", "Android"));
            }

            var sheets = new JObj();
            var bundles = new List<string>();
            foreach (string src in srcs)
            {
                if (!Directory.Exists(src)) continue;
                var found = new List<string>(Directory.GetFiles(src, "*.bundle", SearchOption.AllDirectories));
                found.Sort(StringComparer.OrdinalIgnoreCase);
                bundles.AddRange(found);
            }
            var done = new HashSet<string>(StringComparer.Ordinal);
            for (int n = 0; n < bundles.Count; n++)
            {
                string b = bundles[n];
                BundleKit kit;
                try { kit = BundleKit.Open(b); }
                catch (Exception e) { Pipe.Warn(b + ": " + e.Message); continue; }
                using (kit)
                {
                    var seenHere = new HashSet<string>(StringComparer.Ordinal);
                    foreach (BundleKit.ContainerEntry c in kit.Container())
                    {
                        if (c.Asset == null || c.Asset.TypeName != "Sprite" || done.Contains(c.Path)) continue;
                        seenHere.Add(c.Path);
                        try
                        {
                            AssetTypeValueField s = c.Asset.Fields();
                            AssetTypeValueField r = s["m_Rect"], p = s["m_Pivot"], bd = s["m_Border"];
                            var e = new JObj();
                            e["name"] = s["m_Name"].AsString;
                            e["rect"] = new List<object> { (double)r["x"].AsFloat, (double)r["y"].AsFloat, (double)r["width"].AsFloat, (double)r["height"].AsFloat };
                            e["pivot"] = new List<object> { (double)p["x"].AsFloat, (double)p["y"].AsFloat };
                            e["border"] = new List<object> { (double)bd["x"].AsFloat, (double)bd["y"].AsFloat, (double)bd["z"].AsFloat, (double)bd["w"].AsFloat };
                            e["ppu"] = (double)s["m_PixelsToUnits"].AsFloat;
                            if (!(sheets[c.Path] is List<object> list)) sheets[c.Path] = list = new List<object>();
                            list.Add(e);
                        }
                        catch (Exception ex) { Pipe.Warn(c.Path + ": " + ex.Message); }
                    }
                    done.UnionWith(seenHere);
                }
                if (n % 200 == 0) Pipe.Log(n + "/" + bundles.Count);
            }

            int sprites = 0;
            foreach (string k in sheets.Keys) sprites += ((List<object>)sheets[k]).Count;
            string f = Path.Combine(Pipe.Native, "SpriteSheets.json");
            Pipe.WriteText(f, PyJson.Dump(sheets, 0, true));
            Pipe.Log(sprites + " sprites in " + sheets.Count + " pictures -> " + f);
        }
    }
}
