// Import steps 1 - 2b and 6a - 6a2b, 7, 7a: the assets themselves (bundles, scenes, closure), config tables, English pictures,
// replaced pictures and videos, the bundle map and the asset names. See Import.cs.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Revival.Pipeline
{
    public static partial class Import
    {
        static Dictionary<string, string> bundleDirs;                       // rip folder of a bundle -> bundle name, for every bundle in the rip
        static Dictionary<string, string> renamed;                          // rip file -> target, for files whose path another bundle already uses
        static Dictionary<string, List<string>> bundleFilesCache;
        static JObj bundleMap;                                              // bundle name -> List<string> asset paths (ordered)
        static HashSet<string> droppedSpriteAssets;                         // exported sprites replaced by their picture's sub-sprite: left out of the bundles

        static void ImportAll()
        {
            bundleDirs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            renamed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            bundleFilesCache = new Dictionary<string, List<string>>();
            droppedSpriteAssets = new HashSet<string>();
            bundleMap = new JObj();

            StepAssets();
            StepConfigTables();
            string gen = StepStubs();
            StepPlugins();
            StepFixes(gen);
            StepTmpEssentials();
            StepShaders();
            StepEnglishImages();
            StepSpriteReplace();
            StepReplaced();

            // 6a3. Spine: the port has no spine-unity runtime (licence); the one skeleton the game uses (the login KV) is played
            //      by our KvSkeleton (native/Assets/Game/Revival/Spine). Prefabs get it in place of SkeletonAnimation.
            int nSpine = SpineToKv(ImportIo.Rglob(HOT, ".prefab").Concat(ImportIo.Rglob(RIPPED, ".prefab")).ToList(), new[] { HOT, RIPPED });
            Pipe.Log($"spine: {nSpine} SkeletonAnimation -> KvSkeleton");

            // 6a4. the global 2.1 layout where its copy of a bundle differs from the CN rip (native/Global21Layout.json,
            //      Global21Layout tool): the live client runs global 2.1's ui_maincommon (login buttons 142 units lower)
            int nLayout = Global21Layout(HOT);
            Pipe.Log($"global 2.1 layout: {nLayout} RectTransforms");

            StepUiText();
            StepEventArgs();
            StepInputFields();

            // 6d. fonts: empty zero-width glyphs for the name-badge mark and keys (Revival.Game.NameBadges),
            //     so marked names print as plain names instead of the OS fallback font's dashed boxes
            Pipe.Log($"fonts: badge characters added to {Fonts.PatchFonts(ASSETS)} font(s)");

            // 6f. heroes of our own (content/native/heroes): files + bundles
            StepContentHeroes();

            // 6g. pictures of our own (content/native/pictures): files + bundles
            StepContentPictures();

            // 6e. English hero voices (the 0.7 English APK's recordings): clips + their bundles
            VoiceEn.Install(bundleMap);

            StepBundleMap();
            StepAssetNames();
        }

        // ---- helpers of step 1 ----
        static void FreshDir(string d)
        {
            if (Directory.Exists(d)) Directory.Delete(d, true);
            if (File.Exists(d + ".meta")) File.Delete(d + ".meta");
            Directory.CreateDirectory(d);
        }

        /// <summary>The bundle name of the nearest bundle folder above f (or null).</summary>
        static string BundleOf(string f)
        {
            for (string parent = ImportIo.Dir(f); parent.Length > 0; parent = ImportIo.Dir(parent))
                if (bundleDirs.TryGetValue(parent, out string name)) return name;
            return null;
        }

        static string Target(string f)
        {
            // .../AssetBundles/<bundle folder>/hotres/... -> native/Assets/hotres/... ; anything else -> Assets/Ripped/<rel>
            if (renamed.TryGetValue(f, out string r)) return r;
            for (string parent = ImportIo.Dir(f); parent.Length > 0; parent = ImportIo.Dir(parent))
            {
                if (bundleDirs.TryGetValue(parent, out string bname))
                {
                    string rel = ImportIo.Rel(parent, f);
                    if (ImportIo.First(rel) == "hotres") return ASSETS + "/" + rel;     // has its original path (Assets/HotRes/...)
                    // no original path (AssetRipper's type folders: Font/, Sprite/, ...): not loaded by name
                    return RIPPED + "/Bundled/" + bname.Substring(0, bname.Length - ".bundle".Length) + "/" + rel;
                }
                if (ImportIo.Same(parent, SrcAssets)) break;
            }
            return RIPPED + "/" + ImportIo.Rel(SrcAssets, f);
        }

        static string AssetPath(string f) => "Assets/" + ImportIo.Rel(ASSETS, Target(f));

        static List<string> BundleFiles(string b)
        {
            if (bundleFilesCache.TryGetValue(b, out var cached)) return cached;
            string d = AbRoot + "/" + b.Substring(0, b.Length - ".bundle".Length);
            if (!Directory.Exists(d)) Pipe.Fail($"{b}: not in the rip");
            var res = ImportIo.Walk(d).Where(f => ImportIo.Suffix(ImportIo.Name(f)) != ".meta").ToList();
            bundleFilesCache[b] = res;
            return res;
        }

        /// <summary>The files the roots reference (GUIDs in the YAML assets), roots included; scripts and plugins are not followed.</summary>
        static HashSet<string> Closure(IEnumerable<string> roots)
        {
            var metas = ImportIo.Rglob(SrcAssets, ".meta");
            var guids = new string[metas.Count];
            ImportIo.Par(Enumerable.Range(0, metas.Count), i => guids[i] = ImportIo.FirstGuid(metas[i]));
            var guidToPath = new Dictionary<string, string>();
            for (int i = 0; i < metas.Count; i++)
                if (guids[i] != null) guidToPath[guids[i]] = metas[i].Substring(0, metas[i].Length - ".meta".Length);
            var want = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var frontier = new List<string>(roots);
            while (frontier.Count > 0)
            {
                var cur = new List<string>();
                foreach (string p in frontier)
                {
                    if (want.Contains(p) || !File.Exists(p)) continue;
                    want.Add(p);
                    cur.Add(p);
                }
                var found = new List<string>[cur.Count];
                ImportIo.Par(Enumerable.Range(0, cur.Count), i =>
                {
                    if (!YAML_EXT.Contains(ImportIo.Suffix(ImportIo.Name(cur[i])))) return;
                    var seen = new HashSet<string>();
                    var l = new List<string>();
                    ImportIo.ScanGuids(File.ReadAllBytes(cur[i]), g =>
                    {
                        if (!seen.Add(g) || !guidToPath.TryGetValue(g, out string t)) return;
                        string first = ImportIo.First(ImportIo.Rel(SrcAssets, t));
                        if (first != "Scripts" && first != "Plugins") l.Add(t);
                    });
                    found[i] = l;
                });
                frontier = new List<string>();
                foreach (var l in found) if (l != null) frontier.AddRange(l);
            }
            return want;
        }

        // ---- 1. assets: the listed bundles at their original paths, the scenes, and the closure of both ----
        static void StepAssets()
        {
            FreshDir(HOT);
            FreshDir(RIPPED);
            foreach (string line in ImportIo.Rd(ROOT + "/lists/manifest_2.1_all_bundles.txt").Split((char[])null, StringSplitOptions.RemoveEmptyEntries))
                if (line.EndsWith(".bundle") && Directory.Exists(AbRoot + "/" + line.Substring(0, line.Length - ".bundle".Length)))
                    bundleDirs[AbRoot + "/" + line.Substring(0, line.Length - ".bundle".Length)] = line;

            var bundles = new List<string>(BUNDLES);
            var more = bundleDirs.Values.Where(b => !BUNDLES.Contains(b) && BUNDLE_PREFIXES.Any(p => b.StartsWith(p, StringComparison.Ordinal))).ToList();
            more.Sort(string.CompareOrdinal);
            bundles.AddRange(more);
            var roots = new List<string>();
            foreach (string b in bundles) roots.AddRange(BundleFiles(b));
            foreach (string sc in SCENES) roots.Add(SrcAssets + "/" + sc.Substring("Assets/".Length));
            var files = Closure(roots);
            var owner = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var jobs = new List<KeyValuePair<string, string>>();
            foreach (string f in ImportIo.SortPaths(files))
            {
                string t = Target(f);
                if (owner.TryGetValue(t, out string o) && !ImportIo.Same(o, f))   // two bundles with an asset at the same path (different GUIDs): keep both
                {
                    string bn = BundleOf(f) ?? "x";
                    bn = bn.Substring(bn.LastIndexOf('/') + 1);
                    bn = bn.Length >= 7 ? bn.Substring(0, bn.Length - 7) : "";
                    string tn = ImportIo.Name(t);
                    renamed[f] = ImportIo.Dir(t) + "/" + $"{ImportIo.Stem(tn)}__{bn}{ImportIo.Suffix(tn)}";
                    t = renamed[f];
                }
                owner[t] = f;
                jobs.Add(new KeyValuePair<string, string>(f, t));
            }
            ImportIo.Par(jobs, j => ImportIo.CopyWithMeta(j.Key, j.Value));

            // 1a. a bundle holding both <X>.fbx and <X>.prefab: the rip writes the model as <X>.prefab and the real prefab as
            //     <X>_0.prefab, so the game loaded the bare model (battlegrounds without "Location", the turn button without its
            //     scripts). native/FbxPrefabSwaps.json lists them (found from the original bundles' containers); swap the two
            //     files with their .meta, so GUID references follow the content.
            foreach (object ro in (List<object>)Json.Parse(ImportIo.Rd(NATIVE + "/FbxPrefabSwaps.json")))
            {
                string model = NATIVE + "/" + (string)ro;
                string stem = ImportIo.Stem(ImportIo.Name(model));
                string real = ImportIo.Dir(model) + "/" + stem + "_0.prefab";
                if (File.Exists(model) && File.Exists(real))
                {
                    string tmp = ImportIo.Dir(model) + "/" + stem + "__swap.prefab";
                    foreach (string suffix in new[] { "", ".meta" })
                    {
                        File.Move(model + suffix, tmp + suffix);
                        File.Move(real + suffix, model + suffix);
                        File.Move(tmp + suffix, real + suffix);
                    }
                }
            }
            foreach (string b in bundles)
            {
                var l = BundleFiles(b).Select(AssetPath).ToList();
                l.Sort(string.CompareOrdinal);
                bundleMap[b] = l;
            }
            bundleMap[SCENE_BUNDLE] = SCENES.Select(sc => AssetPath(SrcAssets + "/" + sc.Substring("Assets/".Length))).ToList();

            // 1b. pictures the live CDN serves from CN 1.6 / the 2020 APK, which CN 2.1 has not (English rule pages, a few
            //     backgrounds): the live-extra rip (build/work/rip/live_extra, same layout)
            string extraList = ROOT + "/lists/live_extra_bundles.txt";
            string extraRoot = ROOT + "/build/work/rip/live_extra/ExportedProject/Assets/AssetBundles";
            int nExtra = 0;
            if (File.Exists(extraList))
                foreach (string line in ImportIo.Rd(extraList).Split('\n'))
                {
                    string b = line.TrimEnd('\r').Split('\t')[0];
                    if (b.Length == 0 || bundleMap.Has(b)) continue;
                    string d = extraRoot + "/" + b.Substring(0, b.Length - ".bundle".Length);
                    if (!Directory.Exists(d)) Pipe.Fail($"{b}: not in build/work/rip/live_extra (rip the live extra bundles first)");
                    var paths = new List<string>();
                    foreach (string f in ImportIo.SortPaths(ImportIo.Walk(d).Where(p => ImportIo.Suffix(ImportIo.Name(p)) != ".meta")))
                    {
                        string rel = ImportIo.Rel(d, f);
                        string t = ImportIo.First(rel) == "hotres" ? ASSETS + "/" + rel : RIPPED + "/Bundled/" + b.Substring(0, b.Length - ".bundle".Length) + "/" + rel;
                        ImportIo.CopyWithMeta(f, t);
                        paths.Add("Assets/" + ImportIo.Rel(ASSETS, t));
                    }
                    bundleMap[b] = paths;
                    nExtra++;
                }
            Pipe.Log($"live extra: {nExtra} bundles from build/work/rip/live_extra");
            Pipe.Log($"assets: {files.Count} files");
        }

        // ---- 2b. config tables: global 2.1 + content/cfg_patches + content/lang (CfgPatch's rules) ----
        static void StepConfigTables()
        {
            string version = ImportIo.Rd(ROOT + "/content/res_version.txt").Trim();
            CfgPatch.Sources src = CfgPatch.Load(version);
            int nCfg = 0, nPat = 0;
            foreach (string f in ImportIo.Walk(HOT + "/cfg"))
            {
                string name = ImportIo.Name(f);
                if (!name.StartsWith("Cfg_", StringComparison.OrdinalIgnoreCase) || !name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) continue;
                string stem = ImportIo.Stem(name);
                string g = CfgDir + "/" + stem;
                if (!File.Exists(g))
                {
                    Pipe.Log($"  cfg {stem}: not in global 2.1, CN version kept");
                    continue;
                }
                string text = ImportIo.Rd(g);
                string nw = CfgPatch.PatchTable(stem, text, src);
                if (nw != null) nPat++;
                ImportIo.Wr(f, nw ?? text);
                nCfg++;
            }
            Pipe.Log($"cfg: {nCfg} tables from global 2.1, {nPat} patched");
        }

        // ---- 6a. English images (content/images_en/<Asset>_en.png): Cfg_Language's en column points at <Asset>_en.png next to
        //      the Chinese <Asset>.png; the game loads it from <path>/<asset>_en.bundle. Each becomes that asset (the Chinese
        //      picture's import settings, a new GUID) in that bundle. image_translations.json "carriers": the English picture
        //      replaces an unused picture in place; "bundle_sources": the Chinese picture to copy from has another name.
        static void StepEnglishImages()
        {
            var spec = (JObj)Json.Parse(ImportIo.Rd(CONTENT + "/image_translations.json"));
            var carriers = LowerMap(spec.Obj("carriers"));
            var sources = LowerMap(spec.Obj("bundle_sources"));
            var pngs = new Dictionary<string, string>();
            foreach (string p in ImportIo.Rglob(HOT, ".png")) pngs[ImportIo.Stem(ImportIo.Name(p)).ToLowerInvariant()] = p;
            int nEn = 0, nCarried = 0;
            var missing = new List<string>();
            foreach (string png in ImportIo.SortPaths(ImportIo.Glob(CONTENT + "/images_en", "_en.png")))
            {
                string pname = ImportIo.Name(png);
                string stem = ImportIo.Stem(pname).ToLowerInvariant();   // e.g. sglpic_event_mainad0001_en
                string bs = stem.Substring(0, stem.Length - "_en".Length);
                if (carriers.TryGetValue(bs, out string car))
                {
                    if (!pngs.TryGetValue(car, out string target)) { missing.Add(pname); continue; }
                    ImportIo.Copy(png, target);   // keeps the carrier's .meta / GUID: Cfg_Language points at its path
                    nCarried++;
                    continue;
                }
                if (!pngs.TryGetValue(sources.TryGetValue(stem, out string srcKey) ? srcKey : bs, out string src)) { missing.Add(pname); continue; }
                // next to the Chinese picture; bundle_sources: in the source's folder under the English image's own name
                string sname = ImportIo.Name(src);
                string dst = ImportIo.Dir(src) + "/" + (ImportIo.Stem(sname).ToLowerInvariant() != bs ? pname : ImportIo.Stem(sname) + "_en.png");
                ImportIo.Copy(png, dst);
                string meta = ImportIo.Rd(src + ".meta");
                string newGuid = ImportIo.Md5Hex("revival-en:" + ImportIo.Name(dst).ToLowerInvariant());
                ImportIo.Wr(dst + ".meta", GuidRe.Replace(meta, "guid: " + newGuid, 1));
                string rel = "Assets/" + ImportIo.Rel(ASSETS, dst);
                string noExt = ImportIo.Rel(ASSETS, dst);
                noExt = noExt.Substring(0, noExt.Length - ImportIo.Suffix(ImportIo.Name(noExt)).Length);
                bundleMap["assets/" + noExt.ToLowerInvariant() + ".bundle"] = new List<string> { rel };
                nEn++;
            }
            Pipe.Log($"english images: {nEn} new _en bundles, {nCarried} carried" +
                     (missing.Count > 0 ? $", not found: {string.Join(" ", missing)}" : ""));
        }

        static readonly Regex GuidRe = new Regex(@"guid: ([0-9a-f]{32})");

        static Dictionary<string, string> LowerMap(JObj o)
        {
            var res = new Dictionary<string, string>();
            if (o == null) return res;
            foreach (string k in o.Keys)
                if (!k.StartsWith("_") && o[k] is string v) res[k.ToLowerInvariant()] = v.ToLowerInvariant();
            return res;
        }

        // ---- 6a2. content/native/sprites/<Sprite>.png: replace a sprite's picture inside its atlas (same size), e.g. the login logo ----
        static void StepSpriteReplace()
        {
            var files = ImportIo.SortPaths(ImportIo.Glob(CONTENT + "/native/sprites", ".png"));
            if (files.Count == 0) return;
            var spriteFiles = new Dictionary<string, string>();
            foreach (string p in ImportIo.Rglob(HOT, ".asset").Concat(ImportIo.Rglob(RIPPED, ".asset")))
                spriteFiles[ImportIo.Stem(ImportIo.Name(p)).ToLowerInvariant()] = p;
            var texByGuid = new Dictionary<string, string>();
            foreach (string meta in ImportIo.Rglob(HOT, ".png.meta").Concat(ImportIo.Rglob(RIPPED, ".png.meta")))
            {
                string g = ImportIo.FirstGuid(meta);
                if (g != null) texByGuid[g] = meta.Substring(0, meta.Length - ".meta".Length);
            }
            var rectRe = new Regex(@"m_Rect:\s*serializedVersion: \d+\s*x: ([\d.]+)\s*y: ([\d.]+)\s*width: ([\d.]+)\s*height: ([\d.]+)");
            var texRe = new Regex(@"texture: \{fileID: \d+, guid: (\w+)");
            foreach (string png in files)
            {
                string pname = ImportIo.Stem(ImportIo.Name(png));
                if (!spriteFiles.TryGetValue(pname.ToLowerInvariant(), out string sp))
                {
                    Pipe.Log($"  sprite {pname}: not in the import");
                    continue;
                }
                string y = ImportIo.Rd(sp);
                Match rect = rectRe.Match(y);
                Match tm = texRe.Match(y);
                if (!rect.Success || !tm.Success) Pipe.Fail($"sprite {pname}: no m_Rect / texture in {sp}");
                texByGuid.TryGetValue(tm.Groups[1].Value, out string tex);
                int x0 = (int)double.Parse(rect.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
                int y0 = (int)double.Parse(rect.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
                int w = (int)double.Parse(rect.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture);
                int h = (int)double.Parse(rect.Groups[4].Value, System.Globalization.CultureInfo.InvariantCulture);
                var nt = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                try
                {
                    if (!ImageConversion.LoadImage(nt, File.ReadAllBytes(png))) Pipe.Fail($"sprite {pname}: cannot read {png}");
                    if (tex == null || nt.width != w || nt.height != h)
                    {
                        Pipe.Log($"  sprite {pname}: atlas not found or size ({nt.width}, {nt.height}) != ({w}, {h})");
                        continue;
                    }
                    var at = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    try
                    {
                        if (!ImageConversion.LoadImage(at, File.ReadAllBytes(tex))) Pipe.Fail($"sprite {pname}: cannot read {tex}");
                        int aw = at.width, ah = at.height;
                        Color32[] atlas = at.GetPixels32();
                        Color32[] nw = nt.GetPixels32();
                        // Unity's sprite rect is bottom-up, as are Texture2D rows: the rect's (x, y) is the region's corner as it is.
                        // The new picture replaces the region as it is (PIL's paste without a mask), cropped at the atlas edge.
                        for (int ry = 0; ry < h; ry++)
                        {
                            int ay = y0 + ry;
                            if (ay < 0 || ay >= ah) continue;
                            for (int rx = 0; rx < w; rx++)
                            {
                                int ax = x0 + rx;
                                if (ax < 0 || ax >= aw) continue;
                                atlas[ay * aw + ax] = nw[ry * w + rx];
                            }
                        }
                        var outTex = new Texture2D(aw, ah, TextureFormat.RGBA32, false);
                        try
                        {
                            outTex.SetPixels32(atlas);
                            File.WriteAllBytes(tex, ImageConversion.EncodeToPNG(outTex));
                        }
                        finally { UnityEngine.Object.DestroyImmediate(outTex); }
                    }
                    finally { UnityEngine.Object.DestroyImmediate(at); }
                    Pipe.Log($"  sprite {pname}: replaced in {ImportIo.Name(tex)}");
                }
                finally { UnityEngine.Object.DestroyImmediate(nt); }
            }
        }

        // ---- 6a2b. what the APK's CDN build swaps inside bundles: content/images_replace/<bundle name>.png replaces the picture
        //       of that bundle (same size; the guild emblems), content/video_en/cinematics_N.m4v the tutorial cinematic N (English
        //       signs). Here they are plain files: the picture/video asset is overwritten, .meta kept. ----
        static void StepReplaced()
        {
            int nImg = 0, nVid = 0;
            var pngsByStem = new Dictionary<string, List<string>>();
            foreach (string p in ImportIo.Rglob(HOT, ".png"))
            {
                string k = ImportIo.Stem(ImportIo.Name(p)).ToLowerInvariant();
                if (!pngsByStem.TryGetValue(k, out var l)) pngsByStem[k] = l = new List<string>();
                l.Add(p);
            }
            foreach (string png in ImportIo.SortPaths(ImportIo.Glob(CONTENT + "/images_replace", ".png")))
            {
                string name = ImportIo.Name(png);
                pngsByStem.TryGetValue(ImportIo.Stem(name).ToLowerInvariant(), out var hits);
                if (hits == null || hits.Count != 1)
                {
                    Pipe.Warn($"images_replace/{name}: {(hits == null ? 0 : hits.Count)} pictures named so");
                    continue;
                }
                ImportIo.Copy(png, hits[0]);
                nImg++;
            }
            foreach (string video in ImportIo.SortPaths(ImportIo.Glob(CONTENT + "/video_en", ".m4v")))
            {
                string vname = ImportIo.Name(video);
                if (!vname.StartsWith("cinematics_", StringComparison.OrdinalIgnoreCase)) continue;
                string stem = ImportIo.Stem(vname);
                string dst = HOT + "/uncompressed/UI_Tutorial_Cinematics_" + stem.Substring(stem.LastIndexOf('_') + 1) + ".m4v";
                if (File.Exists(dst))
                {
                    ImportIo.Copy(video, dst);
                    nVid++;
                }
                else Pipe.Warn($"video_en/{vname}: no {ImportIo.Name(dst)}");
            }
            Pipe.Log($"replaced: {nImg} pictures (content/images_replace), {nVid} videos (content/video_en)");
        }

        /// <summary>The asset paths of a bundle (the map's lists are List&lt;string&gt; here and List&lt;object&gt; from VoiceEn).</summary>
        static List<string> BundleAssets(string b) => ((System.Collections.IList)bundleMap[b]).Cast<string>().ToList();

        // ---- 7. bundle map for NativeBuild: only files that are still there (package shaders replace some), each asset in one
        //      bundle (bundles of the original share a few assets, e.g. TMP shaders; Unity allows one bundle per asset) ----
        static void StepBundleMap()
        {
            var seen = new HashSet<string>();
            foreach (string b in bundleMap.Keys.ToList())
            {
                var kept = new List<string>();
                foreach (string p in BundleAssets(b))
                    if (File.Exists(NATIVE + "/" + p) && !droppedSpriteAssets.Contains(p) && seen.Add(p)) kept.Add(p);
                bundleMap[b] = kept;
            }
            ImportIo.Wr(NATIVE + "/BundleMap.json", ImportFmt.Dump(bundleMap, 1, true, false));
            Pipe.Log($"bundles: {bundleMap.Count} ({bundleMap.Keys.Sum(k => BundleAssets(k).Count)} assets) -> native/BundleMap.json");
        }

        // ---- 7a. each asset's name in its bundle = the path the original bundle listed it under (native/OriginalAssetPaths.json,
        //      native_containers tool), which is what the game loads it by. The rip changed some extensions (audio .wav -> .ogg,
        //      atlas sprites .png -> a Sprite .asset, video .mp4 -> .m4v): matched by bundle, folder and file name.
        //      NativeBuild names the assets so (addressable names) and keys assetmap.tsv by them. ----
        static void StepAssetNames()
        {
            var originals = (JObj)Json.Parse(ImportIo.Rd(NATIVE + "/OriginalAssetPaths.json"));
            var names = new Dictionary<string, string>();
            int nRenamed = 0;
            var unmatched = new List<string>();
            var ambiguous = new List<string>();
            foreach (string b in bundleMap.Keys)
            {
                var assets = BundleAssets(b);
                var orig = originals.Arr(b);
                if (orig == null || orig.Count == 0) continue;           // a bundle of our own: assets keep their paths
                var origSet = new HashSet<string>(orig.Cast<string>());
                var byStem = new Dictionary<string, List<string>>();
                foreach (string o in orig.Cast<string>())               // some originals: "name .prefab"
                {
                    string k = RsplitFirst(o).Trim();
                    if (!byStem.TryGetValue(k, out var l)) byStem[k] = l = new List<string>();
                    l.Add(o);
                }
                var lower = new HashSet<string>(assets.Select(a => a.ToLowerInvariant()));
                foreach (string p in assets)
                {
                    string low = p.ToLowerInvariant();
                    if (origSet.Contains(low)) continue;
                    byStem.TryGetValue(RsplitFirst(low).Trim(), out var cands);
                    var c = cands == null ? new List<string>() : cands.Where(x => !lower.Contains(x)).ToList();
                    if (c.Count == 1) { names[low] = c[0]; nRenamed++; }
                    else if (c.Count > 1) ambiguous.Add($"{p}: [{string.Join(", ", c.Select(x => "'" + x + "'"))}]");
                    else if (low.StartsWith("assets/hotres/", StringComparison.Ordinal)) unmatched.Add(p);
                }
            }
            ImportIo.Wr(NATIVE + "/AssetNames.json", ImportFmt.Dump(names, 0, true, true) + "\n");
            Pipe.Log($"asset names: {nRenamed} assets named by their original path (other extension), " +
                     $"{unmatched.Count} hotres assets without an original path, {ambiguous.Count} ambiguous -> native/AssetNames.json");
            foreach (string a in ambiguous.Take(10)) Pipe.Log("  ambiguous: " + a);
        }

        /// <summary>s.rsplit('.', 1)[0]</summary>
        static string RsplitFirst(string s)
        {
            int i = s.LastIndexOf('.');
            return i < 0 ? s : s.Substring(0, i);
        }
    }
}
