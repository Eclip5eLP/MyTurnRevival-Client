// English hero voices: the 0.7.0 English APK's recordings (2019, the only build with English voices) in the Unity port.
// Port of tools/native_voice_en.py.
//
//   -executeMethod Revival.Pipeline.VoiceEn.Run            import the clips into the Unity project (Import calls Install(bundleMap) itself)
//   ... -cfg                                               ... and rebuild the two config tables in native/Assets/hotres/cfg
//   ... -data                                              rewrite content/native/voice_en.json + content/lang/vlang_en.json from the
//                                                          two games' tables (overwrites hand edits), and the report
//   ... -report                                            rewrite docs/VOICE_EN.md only
//
// Sources (../MyTurnRevival/extracted/350015): vocal/vocal_en (420 WAVs: 45 heroes), cfg (the 0.7 tables).
// - content/native/voice_en.json: {0.7 clip: 2.1 file name}. think/hurry/cannot/ready/dead kept their names; D001 (the line
//   before a battle) is 2.1's Talk_Common; D002-D005 are conversations between two heroes, which 2.1 names by the partner
//   (H001_D002, said to H002 -> H001_Talk_H002). Only conversations 2.1 still has are used, both halves or none.
// - content/lang/vlang_en.json: {Cfg_Language key: the official 0.7 English line}, the subtitle while the English clip plays.
//   CfgPatch.Load puts them into Cfg_Language as rows "<key>_vlang_en" (LanguageMgr.cs reads them).
// Lines without a clip play in Japanese (LanguageMgr.GetLanguageVoice).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;

namespace Revival.Pipeline
{
    public static class VoiceEn
    {
        static string Old => Path.GetFullPath(Path.Combine(Pipe.Root, "..", "MyTurnRevival", "extracted", "350015"));
        static string Cfg => Path.Combine(Pipe.Build, "extracted", "2.1", "cfg", "TextAsset");          // the untouched global 2.1 tables
        static string ClipsFile => Path.Combine(Pipe.Content, "native", "voice_en.json");
        static string SubtitlesFile => Path.Combine(Pipe.Content, "lang", "vlang_en.json");
        static string ReportFile => Path.Combine(Pipe.Root, "docs", "VOICE_EN.md");

        // Conversations both games have but that open with the other hero in 2.1, and whose 0.7 lines make no sense that way round.
        static readonly (string A, string B, string Why)[] SkipPairs =
        {
            ("H016", "H017", "\"Let me see the violence of the Holy Light\" / \"Power, not violence!\""),
            ("H007", "H045", "\"What is so fun about flowers?\" / \"Want to have some fruit?\""),
        };

        // Where the recording says something else than its line in the 0.7 table (checked with Windows' offline speech recognizer;
        // the table has this sentence at the unused H056_D003).
        static readonly Dictionary<string, string> Spoken = new Dictionary<string, string>
        {
            { "Vocal_EN_H044_Cannot", "Can you wait a while? I've been waiting long enough!" },
        };

        const string Meta = @"fileFormatVersion: 2
guid: {guid}
AudioImporter:
  externalObjects: {}
  serializedVersion: 7
  defaultSettings:
    serializedVersion: 2
    loadType: 0
    sampleRateSetting: 0
    sampleRateOverride: 44100
    compressionFormat: 1
    quality: 0.5
    conversionMode: 0
    preloadAudioData: 1
  platformSettingOverrides: {}
  forceToMono: 0
  normalize: 0
  loadInBackground: 0
  ambisonic: 0
  3D: 0
  userData:
  assetBundleName:
  assetBundleVariant:
";

        // ---- menu / command line ----
        [MenuItem("Revival/Pipeline/English voices: import clips")]
        public static void Run()
        {
            if (Pipe.Flag("data")) MakeData();
            if (Pipe.Flag("data") || Pipe.Flag("report")) { Report(); return; }
            ImportClips(Pipe.Flag("cfg"));
        }

        [MenuItem("Revival/Pipeline/English voices: import clips + config tables")]
        static void RunWithCfg() => ImportClips(true);

        [MenuItem("Revival/Pipeline/English voices: rewrite data + report")]
        static void RunData() { MakeData(); Report(); }

        [MenuItem("Revival/Pipeline/English voices: report")]
        static void RunReport() => Report();

        static void ImportClips(bool cfg)
        {
            string f = Path.Combine(Pipe.Native, "BundleMap.json");
            var m = (JObj)Json.Parse(Pipe.ReadText(f));
            Install(m);
            Pipe.WriteText(f, Json.Dump(m, 1, true));          // json.dumps(m, indent=1)
            if (cfg)
            {
                CfgPatch.Sources s = CfgPatch.Load(Pipe.ReadText(Path.Combine(Pipe.Content, "res_version.txt")).Trim());
                foreach (string n in new[] { "Cfg_Language_Json", "Cfg_GlobalConfig_Json" })
                {
                    string text = CfgPatch.PatchTable(n, Pipe.ReadText(Path.Combine(Cfg, n)), s)
                                  ?? throw new PipelineException(n + ": the patch rules leave the table unchanged");
                    Pipe.WriteText(Path.Combine(Pipe.Native, "Assets", "hotres", "cfg", n + ".json"), text);
                }
            }
        }

        // ---- sources ----
        static JObj Table(string path) => Json.Parse(File.ReadAllText(path)) as JObj ?? throw new PipelineException(path + ": not a JSON object");

        static string Get(JObj r, string key) => r.Has(key) ? (r[key] as string ?? "") : throw new PipelineException("missing field " + key);

        static bool Truthy(string s) => !string.IsNullOrEmpty(s);

        // {clip name: path}, in path order
        static List<KeyValuePair<string, string>> Wavs()
        {
            string dir = Path.Combine(Old, "vocal", "vocal_en");
            if (!Directory.Exists(dir)) return new List<KeyValuePair<string, string>>();
            return Directory.GetFiles(dir, "*.wav", SearchOption.AllDirectories)
                .Where(p => p.EndsWith(".wav", StringComparison.OrdinalIgnoreCase))
                .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                .Select(p => new KeyValuePair<string, string>(Path.GetFileNameWithoutExtension(p), p)).ToList();
        }

        static string Hero(string name)
        {
            Match m = Regex.Match(name, @"_(H\d+)_");
            if (!m.Success) throw new PipelineException("no hero id in " + name);
            return m.Groups[1].Value;
        }

        sealed class VoiceFiles
        {
            public List<string> Order = new List<string>();                              // voice file names (with {0} for the language) in table order
            public Dictionary<string, List<string>> Ids = new Dictionary<string, List<string>>();   // -> [Cfg_LanguageVoice ids]
            public Dictionary<string, string> Folder = new Dictionary<string, string>();            // -> folder it lies in
        }

        /// <summary>2.1: {voice file without language: [Cfg_LanguageVoice ids]}, and the folder each lies in</summary>
        static VoiceFiles ReadVoiceFiles()
        {
            var v = new VoiceFiles();
            JObj t = Table(Path.Combine(Cfg, "Cfg_LanguageVoice_Json"));
            foreach (string k in t.Keys)
            {
                string[] parts = Get((JObj)t[k], "voice_path").Split('/');
                string last = parts[parts.Length - 1];
                int dot = last.LastIndexOf('.');
                string name = dot >= 0 ? last.Substring(0, dot) : last;
                if (!v.Ids.TryGetValue(name, out List<string> l)) { v.Ids[name] = l = new List<string>(); v.Order.Add(name); }
                l.Add(k);
                v.Folder[name] = string.Join("/", parts.Skip(1).Take(parts.Length - 2));
            }
            return v;
        }

        static string Stem(string path)
        {
            string s = path.Substring(path.LastIndexOf('/') + 1);
            int dot = s.LastIndexOf('.');
            return dot >= 0 ? s.Substring(0, dot) : s;
        }

        // sorted(..., key=...) of the table rows: numbers by value, strings by code point (stable)
        sealed class ValueComparer : IComparer<object>
        {
            public int Compare(object x, object y)
            {
                if ((x is long || x is double) && (y is long || y is double)) return Convert.ToDouble(x).CompareTo(Convert.ToDouble(y));
                return string.CompareOrdinal(Convert.ToString(x), Convert.ToString(y));
            }
        }

        static List<JObj> SortedRows(JObj table, string key) =>
            table.Keys.Select(k => (JObj)table[k]).OrderBy(r => r[key], new ValueComparer()).ToList();

        static string PairKey(string a, string b) => string.CompareOrdinal(a, b) <= 0 ? a + "|" + b : b + "|" + a;

        // ---- -data ----
        public static void MakeData()
        {
            var have = Wavs();
            var haveNames = new HashSet<string>(have.Select(h => h.Key));
            VoiceFiles vf = ReadVoiceFiles();
            Func<string, JObj> old = n => Table(Path.Combine(Old, "cfg", "Cfg_" + n + "_Json"));
            var text = new Dictionary<string, string>();                 // clip -> official English (the hero's own skin first)
            var pairs = new Dictionary<string, string[]>();              // speakers -> clips
            foreach (JObj r in SortedRows(old("HeroSkin"), "id"))
                foreach (string f in r.Keys)
                {
                    const string suffix = "Voice_vlang_en";
                    if (!f.EndsWith(suffix) || !Truthy(r[f] as string)) continue;
                    string key = Stem((string)r[f]);
                    if (!text.ContainsKey(key)) text[key] = Get(r, f.Substring(0, f.Length - suffix.Length) + "Words_lang_en").Trim();
                }
            foreach (JObj r in SortedRows(old("BattleChat"), "skinID1"))
            {
                foreach (char i in "12")
                    if (Truthy(Get(r, "voice" + i + "_vlang_en")))
                    {
                        string key = Stem(Get(r, "voice" + i + "_vlang_en"));
                        if (!text.ContainsKey(key)) text[key] = Get(r, "content" + i + "_lang_en").Trim();
                    }
                if (Truthy(Get(r, "voice1_vlang_en")) && Truthy(Get(r, "voice2_vlang_en")))
                {
                    string a = Stem(Get(r, "voice1_vlang_en")), b = Stem(Get(r, "voice2_vlang_en"));
                    pairs[PairKey(Hero(a), Hero(b))] = new[] { a, b };
                }
            }
            foreach (var kv in Spoken) text[kv.Key] = kv.Value;

            var target = new Dictionary<string, string>();               // 0.7 clip -> 2.1 file (with {0} for the language)
            foreach (var h in have)
            {
                string c = h.Key;
                string[] parts = c.Split('_');
                if (parts.Length < 4) throw new PipelineException("unexpected clip name " + c);
                string hero = parts[2], line = parts[3];
                if (!Regex.IsMatch(line, @"^D\d")) target[c] = "Vocal_{0}_" + hero + "_" + line;
                else if (line == "D001") target[c] = "Vocal_{0}_" + hero + "_Talk_Common";
            }
            JObj chat = Table(Path.Combine(Cfg, "Cfg_BattleChat_Json"));
            foreach (string ck in chat.Keys)
            {
                var r = (JObj)chat[ck];
                string a = Get(r, "voice1_vlanguage"), b = Get(r, "voice2_vlanguage");
                if (!Truthy(b)) continue;
                string ha = Hero(a), hb = Hero(b);
                string key = PairKey(ha, hb);
                if (!pairs.ContainsKey(key) || SkipPairs.Any(p => PairKey(p.A, p.B) == key)) continue;
                string[] k2 = key.Split('|');
                foreach (string c in pairs[key])
                {
                    string other = Hero(c) == k2[0] ? k2[1] : k2[0];
                    target[c] = "Vocal_{0}_" + Hero(c) + "_Talk_" + other;
                }
            }
            var bad = target.Where(kv => !vf.Ids.ContainsKey(kv.Value) || !haveNames.Contains(kv.Key)).OrderBy(kv => kv.Key, StringComparer.Ordinal)
                            .Select(kv => "(" + kv.Key + ", " + kv.Value + ")").ToList();
            if (bad.Count > 0) throw new PipelineException("clips without a 2.1 voice file or recording: " + string.Join(", ", bad));
            if (target.Values.Distinct().Count() != target.Count) throw new PipelineException("two clips map to the same 2.1 voice file");

            var subtitles = new JObj();
            foreach (var kv in target.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                foreach (string k in vf.Ids[kv.Value])
                    subtitles[k] = text.TryGetValue(kv.Key, out string tx) ? tx : throw new PipelineException("no English text for " + kv.Key);
            var clips = new JObj();
            foreach (var kv in target.OrderBy(kv => kv.Key, StringComparer.Ordinal)) clips[kv.Key] = kv.Value.Replace("{0}", "EN");
            Pipe.WriteText(ClipsFile, Json.Dump(clips, 1, true) + "\n");
            Pipe.WriteText(SubtitlesFile, Json.Dump(subtitles, 1, false) + "\n");
            Pipe.Log(clips.Count + " of " + have.Count + " clips used, " + subtitles.Count + " subtitles");
        }

        // ---- import ----
        /// <summary>Copy the mapped clips into Assets/hotres/vocal/vocal_en and add their bundles (one per clip, like vocal_ja) to
        /// bundleMap (bundle name -> asset paths). Meta GUIDs come from the asset path, so a re-import changes nothing.</summary>
        public static void Install(JObj bundleMap)
        {
            var have = Wavs();
            VoiceFiles vf = ReadVoiceFiles();
            JObj clips = Table(ClipsFile);
            if (have.Count == 0)
            {
                Pipe.Warn("no English voices: " + Old + " is missing (the main repository)");
                return;
            }
            var paths = new Dictionary<string, string>();
            foreach (var h in have) paths[h.Key] = h.Value;
            string hot = Path.Combine(Pipe.Native, "Assets", "hotres");
            string vocalEn = Path.Combine(hot, "vocal", "vocal_en");
            if (Directory.Exists(vocalEn))
                try { Directory.Delete(vocalEn, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }   // ignore_errors
            foreach (string b in bundleMap.Keys.Where(b => b.StartsWith("assets/hotres/vocal/vocal_en/")).ToList()) bundleMap.Remove(b);
            using (MD5 md5 = MD5.Create())
                foreach (string clip in clips.Keys)
                {
                    string name = (string)clips[clip];
                    // the path the game asks for ("Assets/HotRes/Vocal/Vocal_EN/Vocal_EN_H001/..."), folders in the project's lower case
                    string sub = vf.Folder[name.Replace("_EN_", "_{0}_")].Replace("{0}", "EN").ToLowerInvariant().Substring("hotres/".Length);
                    string dst = Path.Combine(hot, sub, name + ".wav");
                    Directory.CreateDirectory(Path.GetDirectoryName(dst));
                    File.Copy(paths[clip], dst, true);
                    string rel = Path.GetRelativePath(Pipe.Native, dst).Replace('\\', '/');
                    string guid = string.Concat(md5.ComputeHash(Encoding.UTF8.GetBytes("revival voice " + rel)).Select(x => x.ToString("x2")));
                    Pipe.WriteText(dst + ".meta", Meta.Replace("{guid}", guid).Replace("\r\n", "\n"));
                    bundleMap[rel.Substring(0, rel.LastIndexOf('.')).ToLowerInvariant() + ".bundle"] = new List<object> { rel };
                }
            Pipe.Log("English voices: " + clips.Count + " clips in vocal_en");
        }

        // ---- docs/VOICE_EN.md ----
        public static void Report()
        {
            var have = Wavs();
            VoiceFiles vf = ReadVoiceFiles();
            JObj clips = Table(ClipsFile), subs = Table(SubtitlesFile);
            var en = new HashSet<string>(clips.Keys.Select(k => ((string)clips[k]).Replace("_EN_", "_{0}_")));
            JObj lang = Table(Path.Combine(Cfg, "Cfg_Language_Json"));
            var names = new Dictionary<string, string>();
            JObj heroes = Table(Path.Combine(Cfg, "Cfg_Hero_Json"));
            foreach (string k in heroes.Keys)
            {
                string nl = Get((JObj)heroes[k], "hero_name_language");
                Match m = Regex.Match(nl, @"H\d+$");
                if (m.Success && !names.ContainsKey(m.Value))
                    names[m.Value] = lang.Obj(nl)?.Str("en", "") ?? "";
            }
            JObj ours = Table(Path.Combine(Pipe.Content, "lang", "en.json"));
            foreach (string k in ours.Keys)
            {
                Match m = Regex.Match(k, @"^itemName_(H\d+)$");
                if (m.Success) names[m.Groups[1].Value] = ours[k] as string ?? "";
            }
            var rows = new Dictionary<string, List<string>>();
            var none = new Dictionary<string, List<string>>();
            foreach (string f in vf.Order)
            {
                Match m = Regex.Match(f, @"^Vocal_\{0\}_(H\d+)_(.+)");
                if (!m.Success) continue;
                var d = en.Contains(f) ? rows : none;
                if (!d.TryGetValue(m.Groups[1].Value, out List<string> l)) d[m.Groups[1].Value] = l = new List<string>();
                l.Add(m.Groups[2].Value);
            }
            Func<string, string> Name = h => names.TryGetValue(h, out string n) ? n : "";
            Func<string, string> talk = l => l.Replace("Talk_Common", "battle start").Replace("Talk_", "to ");
            Func<IEnumerable<string>, string> sortedTalk = ls => string.Join(", ", ls.OrderBy(x => x, StringComparer.Ordinal).Select(talk));
            var o = new List<string>
            {
                "# English hero voices: which lines", "",
                "Generated by `Revival.Pipeline.VoiceEn` (menu Revival/Pipeline, or `-executeMethod Revival.Pipeline.VoiceEn.Run -report`); how it works: [PORT.md](PORT.md) \"Voice languages\".", "",
                "- " + clips.Count + " of the " + have.Count + " English recordings of the 2019 English version (0.7.0) are used, for " + rows.Count +
                    " heroes; 2.1 has " + vf.Order.Count + " voice files, the others play in Japanese.",
                "- Subtitles: " + subs.Count + " lines with the official 0.7 wording (`content/lang/vlang_en.json`), shown with the game in English and the voices in English.", "",
                "| Hero | In English | Only in Japanese |", "|---|---|---|",
            };
            foreach (string h in rows.Keys.OrderBy(x => x, StringComparer.Ordinal))
                o.Add("| " + h + " " + Name(h) + " | " + sortedTalk(rows[h]) + " | " + sortedTalk(none.TryGetValue(h, out List<string> nl2) ? nl2 : new List<string>()) + " |");
            var rest = none.Keys.Where(h => !rows.ContainsKey(h)).OrderBy(x => x, StringComparer.Ordinal);
            o.Add("");
            o.Add("Heroes (and special voices) with no English recording: " + string.Join(", ", rest.Select(h => (h + " " + Name(h)).Trim())) + ".");
            o.Add("");
            o.Add("## Recordings not used");
            o.Add("");
            o.Add("Conversations between two heroes that 2.1 no longer has, except:");
            o.Add("");
            foreach (var p in SkipPairs)
                o.Add("- " + p.A + " and " + p.B + ": 2.1 has the conversation, but the other hero opens it and the lines make no sense that way round (" + p.Why + ").");
            o.Add("- H005_D004 and H011_D002: never used in 0.7 either (no text).");
            o.Add("");
            o.Add(string.Join(", ", have.Select(h => h.Key).Where(c => !clips.Has(c)).Select(c => c.Substring("Vocal_EN_".Length)).OrderBy(x => x, StringComparer.Ordinal)) + ".");
            o.Add("");
            Pipe.WriteText(ReportFile, string.Join("\n", o));
            Pipe.Log("report -> " + ReportFile);
        }
    }
}
