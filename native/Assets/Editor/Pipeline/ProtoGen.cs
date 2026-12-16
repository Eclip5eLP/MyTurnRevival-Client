// The client's view of server-rs/proto/Protocol.proto, for protoc's C# output in the native port, and the protoc run.
//
// Protocol.proto (generated for the server) flattens enums nested in a message: the original C# has
// `CallUpAward.Types.AwardState`, the .proto has a top-level `enum CallUpAward_AwardState`, and the field that uses it may be
// plain `int32`. Both encode the same on the wire. Prepare writes a copy with those enums nested back into their message and
// the fields typed with them where the original class (the ripped stub) has the enum type, so protoc produces the
// original names. The server's .proto is not changed.
//
// Generate = Prepare + protoc (official Google.Protobuf.Tools 3.21.12, unpacked to tools/bin/protoc) -> Protocol.cs.
//
// Unity -batchmode -quit -projectPath native -executeMethod Revival.Pipeline.ProtoGen.Run
//       [-rip build/work/rip/cn21/ExportedProject] [-out native/Assets/Game/Generated/Protocol]
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Revival.Pipeline
{
    public static class ProtoGen
    {
        public static void Run()
        {
            string root = ImportIo.Full(Pipe.Root);
            string rip = ImportIo.Full(Pipe.Arg("rip", root + "/build/work/rip/cn21/ExportedProject"));
            string outDir = ImportIo.Full(Pipe.Arg("out", root + "/native/Assets/Game/Generated/Protocol"));
            Directory.CreateDirectory(outDir);
            Generate(root + "/server-rs/proto/Protocol.proto", rip + "/Assets/Plugins/Assembly-CSharp-firstpass/Protocol",
                     root + "/build/work/proto/Protocol.proto", outDir);
        }

        /// <summary>Prepares the client .proto (clientProto) from the server's and runs protoc on it, C# output into csOutDir.</summary>
        public static void Generate(string srcProto, string stubsDir, string clientProto, string csOutDir)
        {
            string root = ImportIo.Full(Pipe.Root);
            string protoc = root + "/tools/bin/protoc/windows_x64/protoc.exe";
            if (Application.platform == RuntimePlatform.OSXEditor) protoc = root + "/tools/bin/protoc/macosx_x64/protoc";
            else if (Application.platform == RuntimePlatform.LinuxEditor) protoc = root + "/tools/bin/protoc/linux_x64/protoc";
            if (!File.Exists(protoc)) Pipe.Fail("protoc missing: " + protoc);
            Directory.CreateDirectory(ImportIo.Dir(ImportIo.Full(clientProto)));
            Prepare(srcProto, stubsDir, clientProto);
            Pipe.Run(protoc, new[]
            {
                "-I", ImportIo.Dir(ImportIo.Full(clientProto)), "-I", ImportIo.Dir(ImportIo.Dir(ImportIo.Full(protoc))),
                "--csharp_out=" + ImportIo.Full(csOutDir), ImportIo.Full(clientProto),
            });
        }

        static (string head, string tail) Rpartition(string s)
        {
            int i = s.LastIndexOf('_');
            return i < 0 ? ("", s) : (s.Substring(0, i), s.Substring(i + 1));
        }

        static string ReplaceFirst(string s, string find, string with)
        {
            int i = s.IndexOf(find, StringComparison.Ordinal);
            return i < 0 ? s : s.Substring(0, i) + with + s.Substring(i + find.Length);
        }

        public static void Prepare(string srcPath, string stubsPath, string outPath)
        {
            string src = ImportIo.Full(srcPath), stubs = ImportIo.Full(stubsPath), outp = ImportIo.Full(outPath);
            string text = ImportIo.Rd(src);
            var messages = new HashSet<string>();
            foreach (Match m in Regex.Matches(text, @"^message (\w+) \{", RegexOptions.Multiline)) messages.Add(m.Groups[1].Value);
            var enums = new List<KeyValuePair<string, string>>();            // name -> block
            foreach (Match m in Regex.Matches(text, @"^enum (\w+) \{.*?^\}\n", RegexOptions.Multiline | RegexOptions.Singleline))
                enums.Add(new KeyValuePair<string, string>(m.Groups[1].Value, m.Value));
            var nested = new List<KeyValuePair<string, List<(string shortName, string name, string body)>>>();   // message -> enums, in order
            var nestedIdx = new Dictionary<string, int>();
            foreach (var en in enums)
            {
                string name = en.Key, block = en.Value;
                var (msg, shortName) = Rpartition(name);
                while (msg.Length > 0 && !messages.Contains(msg))        // enum names may contain '_' themselves
                {
                    var (m2, rest) = Rpartition(msg);
                    msg = m2;
                    shortName = rest + "_" + shortName;
                }
                if (msg.Length == 0) continue;
                // values "<Msg>_<Short>_X" -> "<Short>_X": protoc's C# strips the enum-name prefix -> "X"
                string body = block.Replace($"enum {name} {{", $"enum {shortName} {{").Replace($"{name}_", $"{shortName}_");
                if (!nestedIdx.TryGetValue(msg, out int ni))
                {
                    nestedIdx[msg] = ni = nested.Count;
                    nested.Add(new KeyValuePair<string, List<(string, string, string)>>(msg, new List<(string, string, string)>()));
                }
                nested[ni].Value.Add((shortName, name, body));
                text = text.Replace(block, "");
            }
            foreach (var kv in nested)
            {
                string msg = kv.Key;
                var items = kv.Value;
                Match m = Regex.Match(text, $@"^message {Regex.Escape(msg)} \{{\n(.*?)^\}}\n", RegexOptions.Multiline | RegexOptions.Singleline);
                string fields = m.Groups[1].Value;
                // fields typed with the enum in the original class: "public Types.<Short> <Prop>"
                string stub = stubs + "/" + msg + ".cs";
                var typed = new Dictionary<string, string>();
                if (File.Exists(stub))
                    foreach (Match tm in Regex.Matches(ImportIo.Rd(stub), @"public Types\.(\w+) (\w+)\s*\{"))
                        typed[tm.Groups[2].Value.ToLowerInvariant()] = tm.Groups[1].Value;
                foreach (var it in items)
                {
                    string sh = it.shortName;
                    fields = Regex.Replace(fields, @"\b" + Regex.Escape(it.name) + @"\b", mm => sh);
                }
                fields = Regex.Replace(fields, @"^  (\w+) (\w+) =", f =>
                {
                    string t = f.Groups[1].Value, n = f.Groups[2].Value;
                    return t == "int32" || t == "uint32"
                        ? "  " + (typed.TryGetValue(n.ToLowerInvariant(), out string ty) ? ty : t) + " " + n + " ="
                        : f.Value;
                }, RegexOptions.Multiline);
                var enumText = new StringBuilder();
                foreach (var it in items) enumText.Append("  " + it.body.Replace("\n", "\n  ").TrimEnd(' '));
                text = text.Substring(0, m.Index) + $"message {msg} {{\n" + enumText + fields + "}\n" + text.Substring(m.Index + m.Length);
            }
            // other messages that used the flattened name refer to it as <Msg>.<Short>
            foreach (var kv in nested)
                foreach (var it in kv.Value)
                {
                    string repl = kv.Key + "." + it.shortName;
                    text = Regex.Replace(text, @"\b" + Regex.Escape(it.name) + @"\b", mm => repl);
                }
            // fields the original class types with a top-level enum (e.g. request3000.RankType: EnumRankType) but the .proto has
            // as int32 (same wire encoding): give them the enum type, so the generated class matches the original
            var topEnums = new HashSet<string>();
            foreach (Match m in Regex.Matches(text, @"^enum (\w+) \{", RegexOptions.Multiline)) topEnums.Add(m.Groups[1].Value);
            int nRetyped = 0;
            foreach (Match m in Regex.Matches(text, @"^message (\w+) \{\n(.*?)^\}\n", RegexOptions.Multiline | RegexOptions.Singleline).Cast<Match>().ToList())
            {
                string stub = stubs + "/" + m.Groups[1].Value + ".cs";
                if (!File.Exists(stub)) continue;
                var props = new Dictionary<string, string>();
                foreach (Match pm in Regex.Matches(ImportIo.Rd(stub), @"public (\w+) (\w+)\s*\{"))
                    if (topEnums.Contains(pm.Groups[1].Value)) props[pm.Groups[2].Value.ToLowerInvariant()] = pm.Groups[1].Value;
                if (props.Count == 0) continue;
                string old = m.Groups[2].Value;
                string body = Regex.Replace(old, @"^  (\w+) (\w+) =", f =>
                {
                    string t = f.Groups[1].Value, n = f.Groups[2].Value;
                    if ((t == "int32" || t == "uint32") && props.TryGetValue(n.ToLowerInvariant(), out string ty))
                    {
                        nRetyped++;
                        return "  " + ty + " " + n + " =";
                    }
                    return f.Value;
                }, RegexOptions.Multiline);
                if (body != old) text = ReplaceFirst(text, m.Value, $"message {m.Groups[1].Value} {{\n{body}}}\n");
            }
            Directory.CreateDirectory(ImportIo.Dir(outp));
            ImportIo.Wr(outp, text);
            Pipe.Log($"proto: {nested.Sum(kv => kv.Value.Count)} enums nested back into {nested.Count} messages, {nRetyped} fields typed with their enum");
        }
    }
}
