// Config-table patching shared by the pipeline steps (Import, FastUpdate, VoiceEn). Port of tools/cfgpatch.py.
//
// What the config tables get on top of the global 2.1 originals: content/cfg_patches (an object adds/replaces a row, null
// deletes it), content/lang (translations), content/cfg_tables.json (rules). Formerly part of cdn/build.py (legacy APK build, gone).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;

namespace Revival.Pipeline
{
    public static class CfgPatch
    {
        public sealed class Sources
        {
            /// <summary>{table name: {row key: row object, or null = delete the row}}</summary>
            public JObj Patches;
            /// <summary>{language column: {key: text}}</summary>
            public JObj Lang;
            /// <summary>content/cfg_tables.json: "empty" (tables shipped as {}) and "minify"</summary>
            public JObj Rules;
        }

        static readonly string[] LangColumns = { "en", "zh", "zht", "ja", "de", "fr", "es", "ru", "pt", "it", "idn", "vi" };

        static string[] SortedJson(string dir) =>
            Directory.Exists(dir)
                ? Directory.GetFiles(dir).Where(f => f.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                           .OrderBy(f => Path.GetFileName(f), StringComparer.Ordinal).ToArray()
                : new string[0];

        static JObj ReadObj(string file) => Json.Parse(Pipe.ReadText(file)) as JObj ?? throw new PipelineException(file + ": not a JSON object");

        /// <summary>What the config tables get on top of the 2.1 originals: content/cfg_patches, content/lang, content/cfg_tables.json.
        /// Shared with Import (the Unity port builds its cfg bundle from the same data).</summary>
        public static Sources Load(string version)
        {
            string content = Pipe.Content;
            var patches = new JObj();
            foreach (string f in SortedJson(Path.Combine(content, "cfg_patches"))) patches[Path.GetFileNameWithoutExtension(f)] = ReadObj(f);
            JObj gc = patches.Obj("Cfg_GlobalConfig_Json");
            if (gc == null) patches["Cfg_GlobalConfig_Json"] = gc = new JObj();
            var ver = new JObj(); ver["id"] = "version"; ver["value"] = version;
            gc["version"] = ver;

            // content/lang/<column>.json: {key: text} translations (tools/lang_export.py / lang_check.py), applied after the patches
            var lang = new JObj();
            foreach (string f in SortedJson(Path.Combine(content, "lang")))
            {
                string stem = Path.GetFileNameWithoutExtension(f);
                if (Array.IndexOf(LangColumns, stem) >= 0) lang[stem] = ReadObj(f);
            }

            // content/lang/vlang_en.json: subtitles of the English voice recordings, as rows of their own "<key>_vlang_en" (the Unity
            // port's LanguageMgr shows them while the voices are English; the old APK never asks for them)
            string vlang = Path.Combine(content, "lang", "vlang_en.json");
            if (File.Exists(vlang))
            {
                JObj rows = patches.Obj("Cfg_Language_Json");
                if (rows == null) patches["Cfg_Language_Json"] = rows = new JObj();
                JObj v = ReadObj(vlang);
                foreach (string key in v.Keys.ToArray())
                {
                    var row = new JObj();
                    row["id"] = key + "_vlang_en"; row["zh"] = ""; row["zht"] = ""; row["en"] = v[key]; row["ja"] = "";
                    rows[key + "_vlang_en"] = row;
                }
            }

            return new Sources { Patches = patches, Lang = lang, Rules = ReadObj(Path.Combine(content, "cfg_tables.json")) };
        }

        // Python truthiness of a JSON value (for the "minify" rule)
        static bool Truthy(object v)
        {
            switch (v)
            {
                case null: return false;
                case bool b: return b;
                case string s: return s.Length > 0;
                case long l: return l != 0;
                case double d: return d != 0;
                case JObj o: return o.Count > 0;
                case System.Collections.IList a: return a.Count > 0;
                default: return true;
            }
        }

        /// <summary>The new text of config table <paramref name="name"/>, or null when it stays as it is.</summary>
        public static string PatchTable(string name, string text, Sources s)
        {
            var emptyRule = s.Rules.Arr("empty");
            bool isEmpty = emptyRule != null && emptyRule.Any(x => x as string == name);
            bool minify = Truthy(s.Rules["minify"]);
            JObj patch = s.Patches.Obj(name);
            if (!((patch != null && patch.Count > 0) || minify || isEmpty)) return null;
            JObj table = isEmpty ? new JObj() : (Json.Parse(text) as JObj ?? throw new PipelineException(name + ": not a JSON object"));
            if (patch != null)
                foreach (string key in patch.Keys.ToArray())
                {
                    if (key.StartsWith("_")) continue;
                    object row = patch[key];
                    if (row == null) table.Remove(key);
                    else table[key] = row;
                }
            if (name == "Cfg_Language_Json")
            {
                int nLang = 0;
                foreach (string col in s.Lang.Keys)
                {
                    JObj texts = (JObj)s.Lang[col];
                    foreach (string key in texts.Keys)
                    {
                        if (key.StartsWith("_") || !table.Has(key)) continue;
                        // {**table[key], col: t}: a copy of the row with the column set (appended when new)
                        var old = (JObj)table[key];
                        var copy = new JObj();
                        foreach (string k in old.Keys) copy[k] = old[k];
                        copy[col] = texts[key];
                        table[key] = copy;
                        nLang++;
                    }
                }
                Pipe.Log("language: " + nLang + " translated strings from content/lang");
            }
            return minify ? Json.Compact(table) : Json.Pretty(table);
        }

        /// <summary>Dry run over the untouched 2.1 tables (build/extracted/2.1/cfg/TextAsset): which tables the patches change. Writes nothing.</summary>
        [MenuItem("Revival/Pipeline/Config patch: check")]
        public static void Check()
        {
            string version = Pipe.ReadText(Path.Combine(Pipe.Content, "res_version.txt")).Trim();
            Sources s = Load(version);
            string dir = Path.Combine(Pipe.Build, "extracted", "2.1", "cfg", "TextAsset");
            int changed = 0;
            foreach (string f in Directory.GetFiles(dir).OrderBy(x => x, StringComparer.Ordinal))
            {
                string n = Path.GetFileName(f);
                if (PatchTable(n, Pipe.ReadText(f), s) != null) changed++;
            }
            Pipe.Log("config patch check: " + changed + " tables would change (" + s.Patches.Count + " patch files, " + s.Lang.Count + " languages)");
        }
    }
}
