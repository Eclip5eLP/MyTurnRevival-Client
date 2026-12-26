// Make AssetRipper's IL2CPP C# stubs compile in a current Unity (6000.x). Mechanical fixes only; the stubs have no method
// bodies anyway (the port writes them).
//
// - `[In][IsReadOnly] ref T x`         -> `in T x`            (CS8335: compiler-reserved attribute)
// - `[IsReadOnly]` elsewhere            -> removed             (readonly structs/members: semantics not needed in stubs)
// - `[SerializeField]` before a type    -> removed             (CS0592: Il2Cpp metadata quirk)
// - explicit `IList.get_Item`/`set_Item` (and IDictionary) accessor methods -> explicit indexers (CS0683/CS0535)
// - `BlendWeights` (removed engine enum) -> `SkinWeights` (CS0619)
//
// Unity -batchmode -quit -projectPath native -executeMethod Revival.Pipeline.StubFixes.Run -root <project or folder of .cs files>
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace Revival.Pipeline
{
    public static class StubFixes
    {
        static readonly KeyValuePair<Regex, string>[] RULES =
        {
            new KeyValuePair<Regex, string>(new Regex(@"\[In\]\s*\[IsReadOnly\]\s*ref\s+"), "in "),
            new KeyValuePair<Regex, string>(new Regex(@"\[IsReadOnly\]\s*"), ""),
            new KeyValuePair<Regex, string>(new Regex(@"\[SerializeField\]\s*(?=(?:public|internal|private|protected)?\s*(?:sealed\s+|abstract\s+|static\s+)*(?:enum|class|struct|interface)\b)"), ""),
            new KeyValuePair<Regex, string>(new Regex(@"\bUnityEngine\.BlendWeights\b"), "UnityEngine.SkinWeights"),
            new KeyValuePair<Regex, string>(new Regex(@"(?<![\w.])BlendWeights(?=\W)(?!Wrap)"), "SkinWeights"),
        };
        static readonly Regex ACCESSOR = new Regex(
            @"^(\s*)(\w[\w<>\[\], ]*?)\s+(I\w+(?:<[^>]*>)?)\.(get|set)_Item\(([^)]*)\)\s*\{.*?^\1\}\s*\n",
            RegexOptions.Multiline | RegexOptions.Singleline);

        sealed class Accessor
        {
            public string Indent, Type;
            public HashSet<string> Kinds = new HashSet<string>();
        }

        static string FixAccessors(string txt)
        {
            var found = new Dictionary<(string, string), Accessor>();
            var order = new List<(string, string)>();
            txt = ACCESSOR.Replace(txt, m =>
            {
                string indent = m.Groups[1].Value, ret = m.Groups[2].Value, iface = m.Groups[3].Value, kind = m.Groups[4].Value, prms = m.Groups[5].Value;
                (string, string) key;
                string typ;
                if (kind == "get")
                {
                    key = (iface, prms.Trim());
                    typ = ret;
                }
                else
                {
                    var ps = prms.Split(',').Select(p => p.Trim()).ToList();
                    key = (iface, string.Join(", ", ps.Take(ps.Count - 1)));
                    string last = ps[ps.Count - 1];
                    int sp = last.LastIndexOf(' ');
                    typ = sp < 0 ? last : last.Substring(0, sp);
                }
                if (!found.TryGetValue(key, out Accessor acc))
                {
                    found[key] = acc = new Accessor { Indent = indent, Type = typ };
                    order.Add(key);
                }
                acc.Kinds.Add(kind);
                return acc.Kinds.Count == 1 ? "\0IDX" + order.IndexOf(key) + "\0" : "";
            });
            for (int i = 0; i < order.Count; i++)
            {
                (string, string) key = order[i];
                Accessor f = found[key];
                var parts = new List<string>();
                if (f.Kinds.Contains("get")) parts.Add("get { return default; }");
                if (f.Kinds.Contains("set")) parts.Add("set { }");
                string line = f.Indent + f.Type + " " + key.Item1 + ".this[" + key.Item2 + "] { " + string.Join(" ", parts) + " }\n";
                txt = txt.Replace("\0IDX" + i + "\0", line);
            }
            return txt;
        }

        public static void Run()
        {
            string root = Pipe.Arg("root");
            if (root == null) Pipe.Fail("StubFixes: -root <project or folder of .cs files> missing");
            Apply(root);
        }

        /// <summary>Fixes every .cs under root (or root/Assets when there is one); returns after logging "N files fixed".</summary>
        public static void Apply(string rootArg)
        {
            string root = ImportIo.Full(rootArg);
            if (Directory.Exists(root + "/Assets")) root += "/Assets";
            int n = 0;
            var files = ImportIo.Rglob(root, ".cs").Where(f => !f.Split('/').Contains("PackageCache")).ToList();
            ImportIo.Par(files, cs =>
            {
                string txt = ImportIo.Rd(cs);
                string nw = txt;
                foreach (var rule in RULES) nw = rule.Key.Replace(nw, rule.Value);
                if (nw.Contains("_Item(")) nw = FixAccessors(nw);
                if (nw != txt)
                {
                    ImportIo.Wr(cs, nw);
                    Interlocked.Increment(ref n);
                }
            });
            Pipe.Log($"{n} files fixed");
        }
    }
}
