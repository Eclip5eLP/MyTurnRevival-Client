// [EventMethod("Event.Name", ...)] attributes: the rip's stubs (and Il2CppDumper's dump.cs) show the attribute without its
// arguments, but the event names are what wires a method to MessageCenter events (LayerManager/UIView scan them). They are
// string literals in each attribute's generator function (the RVA dump.cs prints after `[EventMethodAttribute]`).
//
//   native/EventMethods.json  {"Namespace.Class": {"Method": ["Event", ...]}}
//   native/UIViewPaths.json   {"Namespace.Class": "prefab url"}: class attribute of the UIView<T>s
//
// apply: add the attribute to methods in .cs files under a folder that have none yet (stubs and ported classes).
// (The python tool also had an "extract" mode that read the two files out of libil2cpp.so with a disassembler; it is not part of
// the editor pipeline: the two files are in git.)
//
// Unity -batchmode -quit -projectPath native -executeMethod Revival.Pipeline.EventMethods.Run -dir <folder>[;<folder>...]
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Revival.Pipeline
{
    public static class EventMethods
    {
        static readonly Regex ClassRe = new Regex(@"\b(?:class|struct) (\w+)");
        static readonly Regex ViewClassRe = new Regex(@"^(\s*)(?:public|internal)[\w ]* class (\w+)\b");
        static readonly Regex MethodRe = new Regex(@"^(\s*)(?:public|private|protected|internal)[\w <>,\[\]]* (\w+)\((?:params )?object\[\] \w+\)");

        public static void Run()
        {
            string dir = Pipe.Arg("dir", Pipe.Native + "/Assets/Game/Generated");
            Apply(dir.Split(';'));
        }

        public static void Apply(IEnumerable<string> folders)
        {
            var data = (JObj)Json.Parse(ImportIo.Rd(Pipe.Native + "/EventMethods.json"));
            string viewFile = Pipe.Native + "/UIViewPaths.json";
            var viewShort = new Dictionary<string, string>();
            if (File.Exists(viewFile))
            {
                var views = (JObj)Json.Parse(ImportIo.Rd(viewFile));
                foreach (string k in views.Keys) viewShort[k.Substring(k.LastIndexOf('.') + 1)] = (string)views[k];
            }
            // nested classes are listed as Outer.Inner without namespace; match by the last class name in a file
            var byShort = new Dictionary<string, Dictionary<string, List<string>>>();
            foreach (string cls in data.Keys)
            {
                string s = cls.Substring(cls.LastIndexOf('.') + 1);
                if (!byShort.TryGetValue(s, out var d)) byShort[s] = d = new Dictionary<string, List<string>>();
                JObj ms = data.Obj(cls);
                foreach (string method in ms.Keys) d[method] = ms.Arr(method).Cast<string>().ToList();
            }
            int nFiles = 0, nAttr = 0;
            foreach (string folder in folders)
            {
                ImportIo.Par(ImportIo.Rglob(ImportIo.Full(folder), ".cs"), f =>
                {
                    string text = ImportIo.Utf8.GetString(File.ReadAllBytes(f));
                    if (text.Length > 0 && text[0] == '﻿') text = text.Substring(1);   // utf-8-sig
                    text = ImportIo.Norm(text);
                    var classes = new HashSet<string>();
                    foreach (Match m in ClassRe.Matches(text)) classes.Add(m.Groups[1].Value);
                    var want = new Dictionary<string, List<string>>();
                    foreach (string c in classes)
                        if (byShort.TryGetValue(c, out var ms))
                            foreach (var kv in ms) want[kv.Key] = kv.Value;
                    if (want.Count == 0 && !classes.Overlaps(viewShort.Keys)) return;
                    var lines = new List<string>(text.Split('\n'));
                    bool changed = false;
                    int added = 0;
                    for (int idx = lines.Count - 1; idx >= 0; idx--)
                    {
                        Match m = ViewClassRe.Match(lines[idx]);
                        if (m.Success && viewShort.TryGetValue(m.Groups[2].Value, out string url) && !HasWord(lines, Math.Max(0, idx - 3), idx, "UIViewPath"))
                        {
                            lines.Insert(idx, m.Groups[1].Value + "[UIViewPath(" + ImportFmt.Str(url, false) + ")]");
                            changed = true;
                            added++;
                        }
                    }
                    for (int idx = 0; idx < lines.Count; idx++)
                    {
                        Match m = MethodRe.Match(lines[idx]);
                        if (!m.Success || !want.TryGetValue(m.Groups[2].Value, out List<string> events)) continue;
                        int k = idx - 1;
                        while (k >= 0 && lines[k].Trim().StartsWith("[", StringComparison.Ordinal)) k--;
                        if (HasWord(lines, k + 1, idx, "EventMethod")) continue;
                        string args = string.Join(", ", events.Select(s => ImportFmt.Str(s, false)));
                        lines.Insert(idx, m.Groups[1].Value + "[EventMethod(" + args + ")]");
                        idx++;   // (the python loop met the method line again after the insert and skipped it as already attributed)
                        changed = true;
                        added++;
                    }
                    if (changed)
                    {
                        string nw = string.Join("\n", lines);
                        if (nw.Contains("EventMethod(") && !nw.Contains("using Tools;") && !nw.Contains("namespace Tools")) nw = "using Tools;\n" + nw;
                        if (nw.Contains("UIViewPath(") && !nw.Contains("using Game.UI.Logic;") && !nw.Contains("namespace Game.UI.Logic")) nw = "using Game.UI.Logic;\n" + nw;
                        ImportIo.Wr(f, nw);
                        Interlocked.Increment(ref nFiles);
                        Interlocked.Add(ref nAttr, added);
                    }
                });
            }
            Pipe.Log($"[EventMethod]/[UIViewPath] added: {nAttr} in {nFiles} files");
        }

        /// <summary>any('word' in line for line in lines[from:to])</summary>
        static bool HasWord(List<string> lines, int from, int to, string word)
        {
            for (int i = from; i < to && i < lines.Count; i++)
                if (lines[i].Contains(word)) return true;
            return false;
        }
    }
}
