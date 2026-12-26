// Import step 6f: heroes of our own. content/native/heroes/<hero>/Assets/** (Unity files with their .meta, made by
// tools/make_xmas_skins.py) are copied into native/Assets, and their bundles are added to the bundle map. The import wipes
// native/Assets/hotres first, so these cannot live there. Bundles follow the rip's naming: one bundle for the character
// folder (assets/hotres/char/char_h012_s2), one per picture under sglpic.
// Battleground boards of our own (content/native/battlegrounds/<stage>/Assets/**, made by StageBoards) come in the same way,
// one bundle per board folder.
// Step 6g: pictures the game never had. content/native/pictures/<folder>/<Name>.png becomes Assets/HotRes/SglPic/<folder>/<Name>.png in
// a bundle of its own, as every SglPic picture (the same as tools/native_pictures.py).
// ImportOwn (tools\pipeline.ps1 own) runs only these two steps and the config tables (2b) on the project as it is: new skins, pictures and rows
// without a whole import.
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;

namespace Revival.Pipeline
{
    public static partial class Import
    {
        static void StepContentHeroes()
        {
            int nFiles = 0, nBundles = 0;
            var owners = new[] { CONTENT + "/native/heroes", CONTENT + "/native/battlegrounds" }
                .Where(Directory.Exists)
                .SelectMany(d => ImportIo.SortPaths(Directory.GetDirectories(d).Select(x => x.Replace('\\', '/')).ToList()));
            foreach (string hero in owners)
            {
                string root = hero + "/Assets";
                if (!Directory.Exists(root)) continue;
                var byBundle = new SortedDictionary<string, List<object>>(System.StringComparer.Ordinal);
                foreach (string f in ImportIo.SortPaths(ImportIo.Walk(root)))
                {
                    string rel = ImportIo.Rel(root, f);                         // hotres/char/char_h012_s2/X.png(.meta)
                    ImportIo.Copy(f, ASSETS + "/" + rel);
                    nFiles++;
                    if (rel.EndsWith(".meta")) continue;
                    string[] parts = rel.Split('/');                            // hotres, char, char_h012_s2, file
                    string bundle = parts.Length >= 4 && (parts[1] == "char" || parts[1] == "battleground")
                        ? string.Join("/", parts.Take(3)).ToLowerInvariant() + ".bundle"
                        : rel.Substring(0, rel.LastIndexOf('.')).ToLowerInvariant() + ".bundle";
                    if (!byBundle.TryGetValue("assets/" + bundle, out var list)) byBundle["assets/" + bundle] = list = new List<object>();
                    list.Add("Assets/" + rel);
                }
                foreach (var kv in byBundle) { bundleMap[kv.Key] = kv.Value; nBundles++; }
            }
            Pipe.Log($"heroes and boards of our own: {nFiles} files, {nBundles} bundles (content/native/heroes, content/native/battlegrounds)");
        }

        static void StepContentPictures()
        {
            string src = CONTENT + "/native/pictures", sgl = HOT + "/sglpic";
            if (!Directory.Exists(src)) return;
            string template = ImportIo.Rd(sgl + "/sglpic_event/SglPic_Event_Title0016_en.png.meta")   // a plain single sprite's import settings
                .Replace("spriteMode: 2", "spriteMode: 1");                       // the whole picture is the sprite, whatever its size
            var pictures = ImportIo.SortPaths(ImportIo.Walk(src).Where(f => f.EndsWith(".png")));
            foreach (string png in pictures)
            {
                string rel = ImportIo.Rel(src, png);                             // SglPic_Event/SglPic_Event_Floor_0021.png
                string dst = sgl + "/" + ImportIo.Dir(rel).ToLowerInvariant() + "/" + ImportIo.Name(rel);
                ImportIo.Copy(png, dst);
                string guid = ImportIo.Md5Hex("revival-picture:" + rel.ToLowerInvariant());
                ImportIo.Wr(dst + ".meta", new Regex(@"guid: \w+").Replace(template, "guid: " + guid, 1));
                string asset = "Assets/" + ImportIo.Rel(ASSETS, dst);
                bundleMap[ImportIo.Dir(asset).ToLowerInvariant() + "/" + ImportIo.Stem(ImportIo.Name(asset)).ToLowerInvariant() + ".bundle"] = new List<object> { asset };
            }
            Pipe.Log($"pictures of our own: {pictures.Count} (content/native/pictures)");
        }

        [MenuItem("Revival/Pipeline/Import own skins, pictures and config")]
        public static void ImportOwn()
        {
            ROOT = ImportIo.Full(Pipe.Root);
            NATIVE = ROOT + "/native";
            ASSETS = NATIVE + "/Assets";
            CONTENT = ROOT + "/content";
            HOT = ASSETS + "/hotres";
            CfgDir = ImportIo.Full(Pipe.Arg("cfg", ROOT + "/build/extracted/2.1/cfg/TextAsset"));
            bundleMap = (JObj)Json.Parse(ImportIo.Rd(NATIVE + "/BundleMap.json"));
            StepContentHeroes();
            StepContentPictures();
            StepConfigTables();
            ImportIo.Wr(NATIVE + "/BundleMap.json", ImportFmt.Dump(bundleMap, 1, true, false));
            AssetDatabase.Refresh();
        }
    }
}
