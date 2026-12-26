// Point script references that target a precompiled DLL (guid of the .dll + per-class fileID) at source scripts instead.
//
// Unity references a MonoBehaviour class inside a DLL as {fileID: X, guid: <dll guid>}, where X = first 4 bytes (little endian,
// signed) of MD4("s\0\0\0" + namespace + class name). Classes in .cs files are {fileID: 11500000, guid: <.cs.meta guid>}.
// This tool hashes every class found in the given source folders (namespace + class from the .cs text; one public class per file,
// named like the file, as Unity requires for MonoBehaviours) and rewrites matching references in all YAML assets.
//
// Used for: Unity.TextMeshPro.dll -> TMP inside com.unity.ugui 2.0 (Unity 6), and UnityEngine.UI.dll (2018 built-in, guid
// f5f67c52d1564df4a8936ccd202a3bd8) -> com.unity.ugui if the editor does not remap it by itself.
//
// Unity -batchmode -quit -projectPath native -executeMethod Revival.Pipeline.RemapDll.Run
//       -dll <dll guid> -src <source dir>[;<source dir>...] [-project <project, default native>] [-dry-run]
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Revival.Pipeline
{
    public static class RemapDll
    {
        static readonly HashSet<string> YAML_EXT = new HashSet<string>
        {
            ".prefab", ".unity", ".asset", ".mat", ".anim", ".controller", ".overrideController", ".playable",
        };
        static readonly Regex NS_RE = new Regex(@"^\s*namespace\s+([\w.]+)", RegexOptions.Multiline);

        static uint Lrot(uint x, int n) => (x << n) | (x >> (32 - n));

        public static byte[] Md4(byte[] data)
        {
            byte[] msg = new byte[((data.Length + 8) / 64 + 1) * 64];
            Array.Copy(data, msg, data.Length);
            msg[data.Length] = 0x80;
            ulong bits = (ulong)data.Length * 8;
            for (int i = 0; i < 8; i++) msg[msg.Length - 8 + i] = (byte)(bits >> (8 * i));
            uint a = 0x67452301, b = 0xEFCDAB89, c = 0x98BADCFE, d = 0x10325476;
            var X = new uint[16];
            for (int off = 0; off < msg.Length; off += 64)
            {
                for (int i = 0; i < 16; i++) X[i] = BitConverter.ToUInt32(msg, off + 4 * i);
                uint aa = a, bb = b, cc = c, dd = d;
                foreach (int i in new[] { 0, 4, 8, 12 })
                {
                    a = Lrot(a + F(b, c, d) + X[i], 3); d = Lrot(d + F(a, b, c) + X[i + 1], 7);
                    c = Lrot(c + F(d, a, b) + X[i + 2], 11); b = Lrot(b + F(c, d, a) + X[i + 3], 19);
                }
                foreach (int i in new[] { 0, 1, 2, 3 })
                {
                    a = Lrot(a + G(b, c, d) + X[i] + 0x5A827999, 3); d = Lrot(d + G(a, b, c) + X[i + 4] + 0x5A827999, 5);
                    c = Lrot(c + G(d, a, b) + X[i + 8] + 0x5A827999, 9); b = Lrot(b + G(c, d, a) + X[i + 12] + 0x5A827999, 13);
                }
                foreach (int i in new[] { 0, 2, 1, 3 })
                {
                    a = Lrot(a + H(b, c, d) + X[i] + 0x6ED9EBA1, 3); d = Lrot(d + H(a, b, c) + X[i + 8] + 0x6ED9EBA1, 9);
                    c = Lrot(c + H(d, a, b) + X[i + 4] + 0x6ED9EBA1, 11); b = Lrot(b + H(c, d, a) + X[i + 12] + 0x6ED9EBA1, 15);
                }
                a += aa; b += bb; c += cc; d += dd;
            }
            var res = new byte[16];
            Array.Copy(BitConverter.GetBytes(a), 0, res, 0, 4);
            Array.Copy(BitConverter.GetBytes(b), 0, res, 4, 4);
            Array.Copy(BitConverter.GetBytes(c), 0, res, 8, 4);
            Array.Copy(BitConverter.GetBytes(d), 0, res, 12, 4);
            return res;
        }

        static uint F(uint x, uint y, uint z) => (x & y) | (~x & z);
        static uint G(uint x, uint y, uint z) => (x & y) | (x & z) | (y & z);
        static uint H(uint x, uint y, uint z) => x ^ y ^ z;

        /// <summary>The fileID Unity gives a class of a DLL.</summary>
        public static int FileId(string ns, string name)
        {
            byte[] text = Encoding.UTF8.GetBytes(ns + name);
            byte[] data = new byte[4 + text.Length];
            Array.Copy(text, 0, data, 4, text.Length);   // "s\0\0\0" + namespace + class name
            data[0] = (byte)'s';
            return BitConverter.ToInt32(Md4(data), 0);
        }

        public static void Run()
        {
            string dll = Pipe.Arg("dll");
            string src = Pipe.Arg("src");
            if (dll == null || src == null) Pipe.Fail("RemapDll: -dll <dll guid> -src <source dir>[;<source dir>...] [-project <dir>] [-dry-run]");
            Apply(Pipe.Arg("project", Pipe.Native), dll, src.Split(';'), Pipe.Flag("dry-run"));
        }

        public static void Apply(string projectDir, string dllGuid, IEnumerable<string> srcs, bool dry)
        {
            string project = ImportIo.Full(projectDir);
            var table = new Dictionary<int, string>();     // fileID -> guid of the source script
            foreach (string s in srcs)
                foreach (string cs in ImportIo.Rglob(ImportIo.Full(s), ".cs"))
                {
                    if (!File.Exists(cs + ".meta")) continue;
                    string g = ImportIo.FirstGuid(cs + ".meta");
                    Match m = NS_RE.Match(ImportIo.Rd(cs));
                    if (g != null) table[FileId(m.Success ? m.Groups[1].Value : "", ImportIo.Stem(ImportIo.Name(cs)))] = g;
                }
            var refRe = new Regex(@"\{fileID: (-?\d+), guid: " + dllGuid + @", type: 3\}");
            var key = ImportIo.Ascii(dllGuid);
            int changed = 0, missing = 0;
            var unknown = new List<KeyValuePair<long, string>>();
            var seenUnknown = new HashSet<long>();
            var files = ImportIo.Walk(project + "/Assets").Where(f => YAML_EXT.Contains(ImportIo.Suffix(ImportIo.Name(f)))).ToList();
            ImportIo.Par(files, p =>
            {
                byte[] data = File.ReadAllBytes(p);
                if (!ImportIo.Has(data, key)) return;
                string txt = ImportIo.RdBytes(data);
                string nw = refRe.Replace(txt, m =>
                {
                    long fid = long.Parse(m.Groups[1].Value);
                    if (fid >= int.MinValue && fid <= int.MaxValue && table.TryGetValue((int)fid, out string g)) return "{fileID: 11500000, guid: " + g + ", type: 3}";
                    Interlocked.Increment(ref missing);
                    lock (unknown) if (seenUnknown.Add(fid)) unknown.Add(new KeyValuePair<long, string>(fid, p));
                    return m.Value;
                });
                if (nw != txt)
                {
                    Interlocked.Increment(ref changed);
                    if (!dry) ImportIo.Wr(p, nw);
                }
            });
            Pipe.Log($"{table.Count} classes hashed; {changed} files rewritten; {missing} refs without a match");
            foreach (var u in unknown.Take(10)) Pipe.Log($"  no match for fileID {u.Key} e.g. in {u.Value}");
        }
    }
}
