// Import steps 5a, 5b and 6a3 - 6d2: texture import settings, sprite rectangles, Spine -> KvSkeleton, the global 2.1 layout,
// Chinese texts baked into prefabs, UnityEvent argument assemblies and the InputField event key. See Import.cs.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Revival.Pipeline
{
    public static partial class Import
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // 5a. texture import settings as the original textures were. The rip's .meta files name the original format (top-level
        //     textureFormat) but leave Unity's defaults on, which change the pictures:
        //     - alphaIsTransparency fills the colour of fully transparent pixels from their neighbours. The game draws many
        //       textures premultiplied or additive (Spine KV: Blend One OneMinusSrcAlpha; light effects: Blend One One), where
        //       those pixels then show: fringes on the login characters, hard-edged lighting quads in the lobby. Off.
        //     - every texture compressed: the game shipped some uncompressed (RGBA32/RGB24/Alpha8: the KV, gradients, lights)
        //       on purpose; those stay uncompressed. The rest (ETC/ETC2/ASTC in the original) stay compressed, HQ.
        static readonly HashSet<string> UNCOMPRESSED_FORMATS = new HashSet<string> { "1", "3", "4", "5", "7", "13", "14" };   // Alpha8, RGB24, RGBA32, ARGB32, RGB565, RGBA4444, BGRA32
        static readonly HashSet<string> TEXTURE_EXT = new HashSet<string> { "png", "tga", "jpg", "psd", "exr" };

        static void TextureSettings(string assets)
        {
            int nAlpha = 0, nRaw = 0;
            var fmtRe = new Regex(@"^  textureFormat: (-?\d+)", RegexOptions.Multiline);
            var compRe = new Regex(@"^(    textureCompression: )\d+", RegexOptions.Multiline);
            ImportIo.Par(ImportIo.Rglob(assets, ".meta"), meta =>
            {
                string nm = ImportIo.Name(meta);
                string b = nm.Substring(0, nm.Length - ".meta".Length);
                if (!TEXTURE_EXT.Contains(b.Substring(b.LastIndexOf('.') + 1).ToLowerInvariant())) return;
                string text = ImportIo.Rd(meta);
                if (!text.Contains("TextureImporter:")) return;
                string nw = text.Replace("alphaIsTransparency: 1", "alphaIsTransparency: 0");
                Match fmt = fmtRe.Match(nw);
                if (fmt.Success && UNCOMPRESSED_FORMATS.Contains(fmt.Groups[1].Value))
                {
                    string nw2 = compRe.Replace(nw, "${1}0");
                    if (nw2 != nw) Interlocked.Increment(ref nRaw);
                    nw = nw2;
                }
                if (nw != text)
                {
                    if (text.Contains("alphaIsTransparency: 1")) Interlocked.Increment(ref nAlpha);
                    ImportIo.Wr(meta, nw);
                }
            });
            Pipe.Log($"textures: alphaIsTransparency off on {nAlpha}, uncompressed as in the original: {nRaw}");
        }

        // 5b. sprite rectangles. A picture with several sprites (spriteMode 2) comes from the rip with an empty sprite sheet;
        //     Unity then makes one sprite spanning the whole picture. The original sprites are exported beside it as
        //     <Sprite>.asset (same texture) and cut out a part: card art (SglPic_Card/CharM/CharL/CardBack: the art without its
        //     padding), units, card effects. The game loads the picture's sprite by name, so it got the uncut picture (white
        //     padding around item cards, zoomed-out portraits). The sheet is written from the original sprites: name, rect,
        //     pivot, border (internal IDs derived from the name, stable across imports).
        static readonly Regex SpriteRectRe = new Regex(@"m_Rect:\s*\n\s*serializedVersion: 2\s*\n\s*x: (\S+)\s*\n\s*y: (\S+)\s*\n\s*width: (\S+)\s*\n" +
                                                       @"\s*height: (\S+)");
        static readonly Regex SheetRe = new Regex(@"(\n  spriteSheet:\n    serializedVersion: 2\n    sprites:)(?: \[\]|\n(?:    [- ] .*\n|      .*\n)*?)" +
                                                  @"(?=\n?    outline:)");

        static string SheetEntry(string name, string[] rect, string[] pivot, string[] border, long internalId)
        {
            string h = ImportIo.Md5Hex(name);
            return "    - serializedVersion: 2\n      name: " + name + "\n      rect:\n        serializedVersion: 2\n" +
                   "        x: " + rect[0] + "\n        y: " + rect[1] + "\n        width: " + rect[2] + "\n        height: " + rect[3] + "\n" +
                   "      alignment: 9\n      pivot: {x: " + pivot[0] + ", y: " + pivot[1] + "}\n" +
                   "      border: {x: " + border[0] + ", y: " + border[1] + ", z: " + border[2] + ", w: " + border[3] + "}\n" +
                   "      customData: \n      outline: []\n      physicsShape: []\n      tessellationDetail: -1\n      bones: []\n" +
                   "      spriteID: " + h + "\n      internalID: " + internalId.ToString(Inv) + "\n" +
                   "      vertices: []\n      indices: \n      edges: []\n      weights: []\n";
        }

        static readonly Regex SpriteModeRe = new Regex(@"(\n  spriteMode: )\d");
        static readonly Regex PixelsToUnitsRe = new Regex(@"(\n  spritePixelsToUnits: )\S+");
        static readonly Regex TextureTypeRe = new Regex(@"(\n  textureType: )\d+");
        static readonly Regex NameFileIdTableRe = new Regex(@"    nameFileIdTable:\n(?:      .*\n)*");

        // Unity 6 takes a sprite's fileID from the sheet's nameFileIdTable, and adds one with IDs of its own when it is
        // missing (overriding the entries' internalID): write it with the IDs the repointed references use.
        static string NameFileIdTable(string text, List<KeyValuePair<string, long>> ids)
        {
            var table = new StringBuilder("    nameFileIdTable:\n");
            foreach (var kv in ids) table.Append("      ").Append(kv.Key).Append(": ").Append(kv.Value.ToString(Inv)).Append('\n');
            text = NameFileIdTableRe.Replace(text, "");
            const string find = "\n  spritePackingTag:";
            int i = text.IndexOf(find, StringComparison.Ordinal);
            if (i < 0) return text;
            return text.Substring(0, i) + "\n" + table.ToString().TrimEnd('\n') + find + text.Substring(i + find.Length);
        }

        static string[] Strs(List<object> l) => l.Select(ImportFmt.Num).ToArray();

        static string Sub(Regex re, string text, MatchEvaluator ev, out bool matched)
        {
            bool m = false;
            string r = re.Replace(text, mm => { m = true; return ev(mm); }, 1);
            matched = m;
            return r;
        }

        static void SpriteRects(string assets)
        {
            // Pictures listed in native/SpriteSheets.json (the original bundles' sprites, native_sprites tool): their sheet is
            // the original one: same sprites, same order (the game picks "path.png|i" = LoadAllAssets<Sprite>()[i]), original
            // rect/pivot/border/pixelsPerUnit, internal IDs 21300000 + 2*i. The rip's exported <Sprite>.asset carries the
            // tight-mesh bounds as its rect (portraits came out zoomed into part of the figure): every reference to such an
            // export is repointed to the picture's sub-sprite of that name, and the exports are left out of the bundles.
            string sheetsFile = NATIVE + "/SpriteSheets.json";
            JObj sheets = File.Exists(sheetsFile) ? (JObj)Json.Parse(ImportIo.Rd(sheetsFile)) : new JObj();
            var byTexture = new Dictionary<string, List<KeyValuePair<string, string>>>();   // texture guid -> exported sprite assets cut from it (path, name)
            var texRe = new Regex(@"texture: \{fileID: \d+, guid: ([0-9a-f]{32})");
            var nameRe = new Regex(@"m_Name: (.*)");
            var marker = ImportIo.Ascii("--- !u!213 ");
            var assetFiles = ImportIo.Rglob(assets, ".asset");
            var found = new KeyValuePair<string, string>?[assetFiles.Count];
            ImportIo.Par(Enumerable.Range(0, assetFiles.Count), i =>
            {
                byte[] head = new byte[4096];
                int n = 0, r;
                using (var fs = new FileStream(assetFiles[i], FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    while (n < head.Length && (r = fs.Read(head, n, head.Length - n)) > 0) n += r;
                Array.Resize(ref head, n);
                if (!ImportIo.Has(head, marker)) return;
                string at = ImportIo.Rd(assetFiles[i]);
                Match tex = texRe.Match(at), name = nameRe.Match(at);
                if (tex.Success && name.Success) found[i] = new KeyValuePair<string, string>(tex.Groups[1].Value, name.Groups[1].Value.Trim());
            });
            for (int i = 0; i < assetFiles.Count; i++)
            {
                if (found[i] == null) continue;
                string tg = found[i].Value.Key;
                if (!byTexture.TryGetValue(tg, out var l)) byTexture[tg] = l = new List<KeyValuePair<string, string>>();
                l.Add(new KeyValuePair<string, string>(assetFiles[i], found[i].Value.Value));
            }
            var repoint = new Dictionary<string, KeyValuePair<string, long>>();   // exported sprite guid -> (picture guid, internal id)
            int nPics = 0, nSprites = 0, nFallback = 0;
            foreach (string meta in ImportIo.Rglob(assets, ".png.meta"))
            {
                string text = ImportIo.Rd(meta);
                if (!text.Contains("TextureImporter:")) continue;
                string guid = GuidRe.Match(text).Groups[1].Value;
                string key = "assets/" + ImportIo.Rel(assets, meta).Substring(0, ImportIo.Rel(assets, meta).Length - ".meta".Length).ToLowerInvariant();
                List<object> entries = sheets.Arr(key);
                if (entries != null && entries.Count > 0)
                {
                    var ids = new List<KeyValuePair<string, long>>();
                    var idNames = new HashSet<string>();
                    var body = new StringBuilder();
                    for (int i = 0; i < entries.Count; i++)
                    {
                        var e = (JObj)entries[i];
                        long iid = 21300000 + 2 * i;
                        string nm = e.Str("name");
                        if (idNames.Add(nm)) ids.Add(new KeyValuePair<string, long>(nm, iid));
                        body.Append(SheetEntry(nm, Strs(e.Arr("rect")), Strs(e.Arr("pivot")), Strs(e.Arr("border")), iid));
                    }
                    string ppu = ImportFmt.Num(((JObj)entries[0])["ppu"]);
                    string bodyText = body.ToString().TrimEnd('\n');
                    string nw = SpriteModeRe.Replace(text, "${1}2", 1);
                    nw = PixelsToUnitsRe.Replace(nw, m => m.Groups[1].Value + ppu, 1);
                    nw = TextureTypeRe.Replace(nw, "${1}8", 1);
                    nw = Sub(SheetRe, nw, m => m.Groups[1].Value + "\n" + bodyText, out bool matched);
                    nw = NameFileIdTable(nw, ids);
                    if (matched)
                    {
                        if (nw != text) ImportIo.Wr(meta, nw);
                        nPics++;
                        nSprites += entries.Count;
                        if (byTexture.TryGetValue(guid, out var exports))
                            foreach (var a in exports)
                            {
                                long iid = ids.Where(x => x.Key == a.Value).Select(x => x.Value).DefaultIfEmpty(-1).First();
                                if (iid < 0) continue;
                                repoint[MetaGuid(a.Key + ".meta")] = new KeyValuePair<string, long>(guid, iid);
                                droppedSpriteAssets.Add("Assets/" + ImportIo.Rel(assets, a.Key));
                            }
                    }
                    continue;
                }
                // not in the original bundles' list (e.g. an atlas page): keep the exported sprites' own rects
                if (!text.Contains("spriteMode: 2")) continue;
                var fb = new StringBuilder();
                if (byTexture.TryGetValue(guid, out var own))
                {
                    var sorted = own.OrderBy(x => x.Key, new PathComparer()).ThenBy(x => x.Value, StringComparer.Ordinal).ToList();
                    for (int i = 0; i < sorted.Count; i++)
                    {
                        string at = ImportIo.Rd(sorted[i].Key);
                        Match r = SpriteRectRe.Match(at);
                        if (!r.Success) continue;
                        Match pv = Regex.Match(at, @"m_Pivot: \{x: (\S+), y: (\S+)\}");
                        Match bd = Regex.Match(at, @"m_Border: \{x: (\S+), y: (\S+), z: (\S+), w: (\S+)\}");
                        fb.Append(SheetEntry(sorted[i].Value,
                                             new[] { r.Groups[1].Value, r.Groups[2].Value, r.Groups[3].Value, r.Groups[4].Value },
                                             pv.Success ? new[] { pv.Groups[1].Value, pv.Groups[2].Value } : new[] { "0.5", "0.5" },
                                             bd.Success ? new[] { bd.Groups[1].Value, bd.Groups[2].Value, bd.Groups[3].Value, bd.Groups[4].Value } : new[] { "0", "0", "0", "0" },
                                             21300000 + 2 * i));
                    }
                }
                if (fb.Length > 0)
                {
                    string fbText = fb.ToString().TrimEnd('\n');
                    string nw = Sub(SheetRe, text, m => m.Groups[1].Value + "\n" + fbText, out bool matched);
                    if (matched && nw != text)
                    {
                        ImportIo.Wr(meta, nw);
                        nFallback++;
                    }
                }
            }
            // repoint references (prefabs, scenes, materials, animations, atlases, other assets) to the sub-sprites
            var refRe = new Regex(@"\{fileID: 21300000, guid: ([0-9a-f]{32}), type: 2\}");
            var key21 = ImportIo.Ascii("fileID: 21300000");
            int nRefs = 0;
            if (repoint.Count > 0)
                ImportIo.Par(YamlFiles(assets), f =>
                {
                    byte[] data = File.ReadAllBytes(f);
                    if (!ImportIo.Has(data, key21)) return;
                    string t = ImportIo.RdBytes(data);
                    string nw = refRe.Replace(t, m =>
                    {
                        if (!repoint.TryGetValue(m.Groups[1].Value, out var hit)) return m.Value;
                        Interlocked.Increment(ref nRefs);
                        return "{fileID: " + hit.Value.ToString(Inv) + ", guid: " + hit.Key + ", type: 3}";
                    });
                    if (nw != t) ImportIo.Wr(f, nw);
                });
            Pipe.Log($"sprites: {nSprites} original sprites in {nPics} pictures, {nFallback} other sheets from the exports, " +
                     $"{nRefs} references repointed, {droppedSpriteAssets.Count} exports left out of the bundles");
        }

        sealed class PathComparer : IComparer<string>
        {
            public int Compare(string a, string b)
            {
                string[] x = a.ToLowerInvariant().Split('/'), y = b.ToLowerInvariant().Split('/');
                int n = Math.Min(x.Length, y.Length);
                for (int i = 0; i < n; i++)
                {
                    int c = string.CompareOrdinal(x[i], y[i]);
                    if (c != 0) return c;
                }
                return x.Length.CompareTo(y.Length);
            }
        }

        // ---- 6a3. Spine: SkeletonAnimation -> KvSkeleton (skeleton JSON + atlas TextAssets and material from its SkeletonDataAsset
        //      and atlas asset, scale, animation, loop, time scale, z spacing), SkeletonUtilityBone (follow mode) -> KvBoneFollower
        //      (boneName), SkeletonUtility (only builds and updates those children) removed. The JSON (.json) and atlas (.txt)
        //      are TextAssets already and stay in the bundle they were in. Returns the number of skeletons replaced. ----

        // spine-unity.dll (stub in the rip) and its MonoBehaviours, by the fileID Unity gives a class in a DLL
        const string SPINE_DLL_GUID = "ebe353a9e51fc6708625f16edcb81e06";
        const int SPINE_SKELETON_ANIMATION = 354902358, SPINE_SKELETON_UTILITY = 982883874, SPINE_SKELETON_UTILITY_BONE = 1671444937;

        // our replacements (native/Assets/Game/Revival/Spine/*.cs.meta); read from the .meta (in git): a GUID hard-coded here goes
        // stale if Unity ever regenerates the .meta
        static string ScriptGuid(string name) => MetaGuid(ASSETS + "/Game/Revival/Spine/" + name + ".cs.meta");

        static readonly Regex SpineScriptRe = new Regex(@"^  m_Script: \{fileID: (-?\d+), guid: " + SPINE_DLL_GUID + @", type: 3\}\n", RegexOptions.Multiline);

        /// <summary>The text cut into its "--- !u!" documents (re.split(r'(?m)^(?=--- !u!)')).</summary>
        static List<string> SplitDocs(string txt)
        {
            var res = new List<string>();
            int start = 0;
            for (int i = 0; i < txt.Length; i++)
            {
                if (i > start && txt[i] == '-' && (i == 0 || txt[i - 1] == '\n') && string.CompareOrdinal(txt, i, "--- !u!", 0, 7) == 0)
                {
                    res.Add(txt.Substring(start, i - start));
                    start = i;
                }
            }
            res.Add(txt.Substring(start));
            return res;
        }

        static int SpineToKv(List<string> prefabs, string[] roots)
        {
            Dictionary<string, string> byGuid = null;
            int n = 0;
            var key = ImportIo.Ascii(SPINE_DLL_GUID);
            var hit = new bool[prefabs.Count];
            ImportIo.Par(Enumerable.Range(0, prefabs.Count), i => hit[i] = ImportIo.Has(File.ReadAllBytes(prefabs[i]), key));

            string Asset(string guid)
            {
                if (byGuid == null)
                {
                    byGuid = new Dictionary<string, string>();
                    foreach (string r in roots)
                    {
                        var metas = ImportIo.Rglob(r, ".meta");
                        var gs = new string[metas.Count];
                        ImportIo.Par(Enumerable.Range(0, metas.Count), i => gs[i] = ImportIo.FirstGuid(metas[i]));
                        for (int i = 0; i < metas.Count; i++)
                            if (gs[i] != null) byGuid[gs[i]] = metas[i].Substring(0, metas[i].Length - ".meta".Length);
                    }
                }
                if (!byGuid.TryGetValue(guid, out string p) || !File.Exists(p)) throw new PipelineException($"spine: asset {guid} not imported");
                return ImportIo.Rd(p);
            }

            // `field: {fileID: .., guid: X, type: ..}` or the first entry of a list under `field:`
            string RefGuid(string text, string field)
            {
                Match m = Regex.Match(text, @"^\s*" + Regex.Escape(field) + @":\s*(?:\n\s*-\s*)?\{fileID: -?\d+, guid: ([0-9a-f]{32})", RegexOptions.Multiline);
                if (!m.Success) throw new PipelineException($"spine: no {field} reference");
                return m.Groups[1].Value;
            }

            string Scalar(string text, string field, string dflt)
            {
                Match m = Regex.Match(text, @"^\s*" + Regex.Escape(field) + @": ?(.*)$", RegexOptions.Multiline);
                return m.Success && m.Groups[1].Value.Trim().Length > 0 ? m.Groups[1].Value.Trim() : dflt;
            }

            for (int pi = 0; pi < prefabs.Count; pi++)
            {
                if (!hit[pi]) continue;
                string f = prefabs[pi];
                string fname = ImportIo.Name(f);
                string txt = ImportIo.Rd(f);
                var docs = SplitDocs(txt);
                var o = new StringBuilder();
                var dropped = new HashSet<string>();
                foreach (string d in docs)
                {
                    Match m = SpineScriptRe.Match(d);
                    if (!m.Success)
                    {
                        o.Append(d);
                        continue;
                    }
                    string head = d.Substring(0, m.Index);
                    int kind = int.Parse(m.Groups[1].Value, Inv);
                    if (kind == SPINE_SKELETON_ANIMATION)
                    {
                        string data = Asset(RefGuid(d, "skeletonDataAsset"));
                        string atlas = Asset(RefGuid(data, "atlasAssets"));
                        string anim = Scalar(d, "_animationName", "");
                        o.Append(head +
                                 $"  m_Script: {{fileID: 11500000, guid: {ScriptGuid("KvSkeleton")}, type: 3}}\n" +
                                 "  m_Name: \n  m_EditorClassIdentifier: \n" +
                                 $"  skeletonJson: {{fileID: 4900000, guid: {RefGuid(data, "skeletonJSON")}, type: 3}}\n" +
                                 $"  atlasText: {{fileID: 4900000, guid: {RefGuid(atlas, "atlasFile")}, type: 3}}\n" +
                                 $"  material: {{fileID: 2100000, guid: {RefGuid(atlas, "materials")}, type: 2}}\n" +
                                 $"  scale: {Scalar(data, "scale", "0.01")}\n" +
                                 $"  animationName: {anim}\n" +
                                 $"  loop: {Scalar(d, "loop", "0")}\n" +
                                 $"  timeScale: {Scalar(d, "timeScale", "1")}\n" +
                                 $"  zSpacing: {Scalar(d, "zSpacing", "0")}\n");
                        n++;
                    }
                    else if (kind == SPINE_SKELETON_UTILITY_BONE)
                    {
                        if (Scalar(d, "mode", "0") != "0")
                            Pipe.Log($"  spine: {fname}: SkeletonUtilityBone {Scalar(d, "boneName", "")} not in follow mode, follows anyway");
                        o.Append(head +
                                 $"  m_Script: {{fileID: 11500000, guid: {ScriptGuid("KvBoneFollower")}, type: 3}}\n" +
                                 "  m_Name: \n  m_EditorClassIdentifier: \n" +
                                 $"  boneName: {Scalar(d, "boneName", "")}\n");
                    }
                    else if (kind == SPINE_SKELETON_UTILITY)
                    {
                        dropped.Add(Regex.Match(d, @"--- !u!\d+ &(\d+)").Groups[1].Value);
                    }
                    else
                    {
                        Pipe.Log($"  spine: {fname}: spine-unity component {kind} left as it is (missing script)");
                        o.Append(d);
                    }
                }
                string nw = o.ToString();
                foreach (string fid in dropped) nw = nw.Replace($"  - component: {{fileID: {fid}}}\n", "");
                ImportIo.Wr(f, nw);
            }
            return n;
        }

        // ---- 6a4. Apply native/Global21Layout.json ("<prefab root>/<child>/..." -> RectTransform fields) to the ripped prefabs.
        //      A moved anchoredPosition moves m_LocalPosition by the same amount (both are serialized; they must agree). ----
        static int Global21Layout(string hot)
        {
            string f = NATIVE + "/Global21Layout.json";
            JObj want = File.Exists(f) ? (JObj)Json.Parse(ImportIo.Rd(f)) : new JObj();
            int n = 0;
            var roots = want.Keys.Select(k => k.Split('/')[0]).Distinct().ToList();
            roots.Sort(string.CompareOrdinal);
            Dictionary<string, string> prefabByName = null;
            foreach (string root in roots)
            {
                if (prefabByName == null)
                {
                    prefabByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (string p in ImportIo.Rglob(hot, ".prefab")) { string nm = ImportIo.Name(p); if (!prefabByName.ContainsKey(nm)) prefabByName[nm] = p; }
                }
                if (!prefabByName.TryGetValue(root + ".prefab", out string prefab)) Pipe.Fail($"Global21Layout.json: no prefab {root}");
                string text = ImportIo.Rd(prefab);
                string[] parts = Regex.Split(text, @"(\n--- !u!\d+ &-?\d+[^\n]*)");   // body, header, body, header, body ...
                var docs = new List<(string fid, string cls, int j)>();               // fileID -> (class, index of its body in parts)
                for (int i = 1; i < parts.Length; i += 2)
                {
                    Match m = Regex.Match(parts[i], @"^\n--- !u!(\d+) &(-?\d+)");
                    docs.Add((m.Groups[2].Value, m.Groups[1].Value, i + 1));
                }
                var names = new Dictionary<string, string>();
                foreach (var d in docs)
                    if (d.cls == "1")
                    {
                        Match m = Regex.Match(parts[d.j], @"m_Name: (.*)");
                        if (!m.Success) Pipe.Fail($"Global21Layout.json: no m_Name in {ImportIo.Name(prefab)}");
                        names[d.fid] = m.Groups[1].Value.Trim().Trim('\'', '"');
                    }
                var rts = new Dictionary<string, (string name, string father, int j)>();
                var rtOrder = new List<string>();
                foreach (var d in docs)
                    if (d.cls == "224")
                    {
                        string go = Regex.Match(parts[d.j], @"m_GameObject: \{fileID: (-?\d+)").Groups[1].Value;
                        string father = Regex.Match(parts[d.j], @"m_Father: \{fileID: (-?\d+)").Groups[1].Value;
                        rts[d.fid] = (names.TryGetValue(go, out string gn) ? gn : "?", father, d.j);
                        rtOrder.Add(d.fid);
                    }
                string PathOf(string fid)
                {
                    var r = rts[fid];
                    return rts.ContainsKey(r.father) ? PathOf(r.father) + "/" + r.name : r.name;
                }
                var byPath = new Dictionary<string, int>();
                foreach (string fid in rtOrder) byPath[PathOf(fid)] = rts[fid].j;
                foreach (string key in want.Keys)
                {
                    if (key.Split('/')[0] != root) continue;
                    if (!byPath.TryGetValue(key, out int j)) Pipe.Fail($"Global21Layout.json: {key} not in {ImportIo.Name(prefab)}");
                    string body = parts[j];
                    JObj fields = want.Obj(key);
                    foreach (string field in fields.Keys)
                    {
                        JObj v = fields.Obj(field);
                        Match old = Regex.Match(body, Regex.Escape(field) + @": \{x: (\S+), y: (\S+)\}");
                        if (!old.Success) Pipe.Fail($"Global21Layout.json: no {field} in {key}");
                        double vx = ImportFmt.Dbl(v["x"]), vy = ImportFmt.Dbl(v["y"]);
                        if (field == "m_AnchoredPosition")
                        {
                            double dx = vx - double.Parse(old.Groups[1].Value, Inv), dy = vy - double.Parse(old.Groups[2].Value, Inv);
                            Match lp = Regex.Match(body, @"m_LocalPosition: \{x: (\S+), y: (\S+), z: (\S+)\}");
                            if (!lp.Success) Pipe.Fail($"Global21Layout.json: no m_LocalPosition in {key}");
                            body = body.Replace(lp.Value, "m_LocalPosition: {x: " + ImportFmt.G(double.Parse(lp.Groups[1].Value, Inv) + dx) + ", " +
                                                          "y: " + ImportFmt.G(double.Parse(lp.Groups[2].Value, Inv) + dy) + ", z: " + lp.Groups[3].Value + "}");
                        }
                        body = body.Replace(old.Value, field + ": {x: " + ImportFmt.G(vx) + ", y: " + ImportFmt.G(vy) + "}");
                    }
                    parts[j] = body;
                    n++;
                }
                string nw = string.Concat(parts);
                if (nw != text) ImportIo.Wr(prefab, nw);
            }
            return n;
        }

        // ---- 6b. Chinese text baked into the CN prefabs/scenes -> English, with the map the Android content build uses
        //      (content/ui_text.json over exact Cfg_Language zh->en matches). Single-line m_Text (UGUI) / m_text (TMP) values
        //      only; the game sets most texts from LanguageMgr keys at run time anyway. ----
        static readonly Regex CjkRe = new Regex("[぀-ヿ㐀-鿿]");

        /// <summary>Chinese/Japanese -> English: content/ui_text.json (hand-made) over Cfg_Language zh->en (2.1 table, exact matches).</summary>
        static Dictionary<string, string> TextMap()
        {
            var map = new Dictionary<string, string>();
            // (the Python importer looked for the language table in "<repo>/extracted/2.1/...", a folder that no longer exists, so
            //  only ui_text.json was applied; the table is read from the -cfg folder, as the documentation says)
            string lang = CfgDir + "/Cfg_Language_Json";
            if (File.Exists(lang))
            {
                var rows = (JObj)Json.Parse(ImportIo.Rd(lang));
                foreach (string k in rows.Keys)
                {
                    JObj row = rows[k] as JObj;
                    if (row == null) continue;
                    string z = row["zh"] as string, e = row["en"] as string;
                    if (z != null && z.Trim().Length > 0 && e != null && e.Length > 0 && !map.ContainsKey(z.Trim())) map[z.Trim()] = e;
                }
            }
            string uiText = CONTENT + "/ui_text.json";
            if (File.Exists(uiText))
            {
                var o = (JObj)Json.Parse(ImportIo.Rd(uiText));
                foreach (string k in o.Keys)
                    if (!k.StartsWith("_") && o[k] is string v) map[k] = v;
            }
            return map;
        }

        /// <summary>json.loads of a double-quoted value, or null when it is not valid JSON.</summary>
        static string LoadJsonString(string raw)
        {
            for (int i = 1; i < raw.Length - 1; i++)
            {
                char c = raw[i];
                if (c < 0x20) return null;
                if (c == '\\')
                {
                    char n = raw[++i];
                    if ("\"\\/bfnrt".IndexOf(n) < 0 && n != 'u') return null;
                }
            }
            try { return Json.Parse(raw) as string; }
            catch (Exception) { return null; }
        }

        static void StepUiText()
        {
            var tmap = TextMap();
            var lineRe = new Regex(@"^(\s*m_[Tt]ext: )(.*)$", RegexOptions.Multiline);
            int nFiles = 0, nTexts = 0;
            var files = ImportIo.Rglob(HOT, ".prefab").Concat(ImportIo.Rglob(RIPPED, ".prefab")).Concat(ImportIo.Rglob(RIPPED, ".unity")).ToList();
            ImportIo.Par(files, f =>
            {
                string txt = ImportIo.Rd(f);
                if (!CjkRe.IsMatch(txt)) return;
                int cnt = 0;
                string nw = lineRe.Replace(txt, m =>
                {
                    string raw = m.Groups[2].Value, val;
                    if (raw.StartsWith("\""))
                    {
                        val = LoadJsonString(raw);
                        if (val == null) return m.Value;
                    }
                    else if (raw.StartsWith("'")) val = raw.Substring(1, Math.Max(0, raw.Length - 2)).Replace("''", "'");
                    else val = raw;
                    if (!CjkRe.IsMatch(val)) return m.Value;
                    if (!tmap.TryGetValue(val.Trim(), out string en)) return m.Value;
                    string r = m.Groups[1].Value + ImportFmt.Str(en, false);
                    if (r != m.Value) Interlocked.Increment(ref cnt);
                    return r;
                });
                if (nw != txt)
                {
                    Interlocked.Add(ref nTexts, cnt);
                    Interlocked.Increment(ref nFiles);
                    ImportIo.Wr(f, nw);
                }
            });
            Pipe.Log($"ui text: {nTexts} Chinese texts translated in {nFiles} prefabs/scenes");
        }

        // ---- 6c. UnityEvent arguments name their type assembly-qualified ("Game.UI.Logic.CommonCardItem, Assembly-CSharp").
        //      The game's classes live in the hot-update assembly Game now; Unity resolves the argument type by that name and,
        //      when it fails, drops the call without a word (card taps in the collection / deck editor / reward choices,
        //      ToggleButton tabs: 105 calls in 23 prefabs). Point them at the assembly each type lives in now. ----
        static void StepEventArgs()
        {
            var assemblyOf = new Dictionary<string, string> { { "Assembly-CSharp", "Game" }, { "Assembly-CSharp-firstpass", "Game" } };
            var known = new HashSet<string> { "UnityEngine", "UnityEngine.UI", "UnityEngine.CoreModule", "Unity.TextMeshPro", "Game", "FMODUnity" };
            var argRe = new Regex(@"(m_ObjectArgumentAssemblyTypeName: [^,\n]+, )([A-Za-z0-9_.-]+)");
            var marker = ImportIo.Ascii("m_ObjectArgumentAssemblyTypeName");
            int nArgs = 0, nFiles = 0;
            var files = new List<string>();
            foreach (string r in new[] { HOT, RIPPED })
                foreach (string f in ImportIo.Walk(r))
                {
                    string s = ImportIo.Suffix(ImportIo.Name(f));
                    if (s == ".prefab" || s == ".unity" || s == ".asset") files.Add(f);
                }
            ImportIo.Par(files, f =>
            {
                byte[] data = File.ReadAllBytes(f);
                if (!ImportIo.Has(data, marker)) return;
                string txt = ImportIo.RdBytes(data);
                string nw = argRe.Replace(txt, m =>
                {
                    string asm = m.Groups[2].Value;
                    if (assemblyOf.TryGetValue(asm, out string to))
                    {
                        Interlocked.Increment(ref nArgs);
                        return m.Groups[1].Value + to;
                    }
                    if (!known.Contains(asm)) Pipe.Fail($"{f}: UnityEvent argument type in unknown assembly {asm}: map it in step 6c");
                    return m.Value;
                });
                if (nw != txt)
                {
                    Interlocked.Increment(ref nFiles);
                    ImportIo.Wr(f, nw);
                }
            });
            Pipe.Log($"event arguments: {nArgs} types pointed at their assembly in {nFiles} prefabs/scenes");
        }

        // ---- 6d2. InputField's End Edit event: newer UGUI reads the old key (m_OnEndEdit) as On Submit (Enter / the phone keyboard's
        //      Done only), so on PC leaving the field did nothing and the Circle's reply button stayed grey. Its new key. ----
        static void StepInputFields()
        {
            int nFields = 0;
            byte[] old = ImportIo.Ascii("m_OnEndEdit:"), with = ImportIo.Ascii("m_OnDidEndEdit:");
            var files = ImportIo.Rglob(HOT, ".prefab").Concat(ImportIo.Rglob(RIPPED, ".prefab")).Concat(ImportIo.Rglob(RIPPED, ".unity")).ToList();
            ImportIo.Par(files, f =>
            {
                byte[] data = File.ReadAllBytes(f);
                byte[] nw = ImportIo.ReplaceBytes(data, old, with, out int count);
                if (count > 0)
                {
                    Interlocked.Add(ref nFields, count);
                    File.WriteAllBytes(f, nw);
                }
            });
            Pipe.Log($"input fields: End Edit of {nFields} moved to its new key");
        }
    }
}
