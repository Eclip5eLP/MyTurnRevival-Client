// Small file / path / text helpers of the import steps (Import*.cs, StubFixes, RemapDll, EventMethods, ProtoGen).
// Paths are plain strings with '/' separators; comparisons of paths are case-insensitive (Windows, like Python's Path there).
// Text is read as Python's text mode did: UTF-8 (bad bytes replaced), CRLF and lone CR become LF; it is written as UTF-8
// without BOM, LF.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

namespace Revival.Pipeline
{
    internal static class ImportIo
    {
        public static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
        static readonly byte[] GuidKey = Encoding.ASCII.GetBytes("guid: ");

        // ---- paths ----
        public static string N(string p) => p.Replace('\\', '/');
        public static string Full(string p) => N(Path.GetFullPath(p)).TrimEnd('/');
        public static string Name(string p) => p.Substring(p.LastIndexOf('/') + 1);
        public static string Dir(string p) { int i = p.LastIndexOf('/'); return i < 0 ? "" : p.Substring(0, i); }

        /// <summary>Python's PurePath.suffix of a file name.</summary>
        public static string Suffix(string name)
        {
            int i = name.LastIndexOf('.');
            return i > 0 && i < name.Length - 1 ? name.Substring(i) : "";
        }

        /// <summary>Python's PurePath.stem of a file name.</summary>
        public static string Stem(string name)
        {
            int i = name.LastIndexOf('.');
            return i > 0 && i < name.Length - 1 ? name.Substring(0, i) : name;
        }

        /// <summary>The part of p below root (p must be under root).</summary>
        public static string Rel(string root, string p)
        {
            if (p.Length > root.Length && p[root.Length] == '/' && p.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return p.Substring(root.Length + 1);
            throw new PipelineException(p + " is not under " + root);
        }

        public static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        /// <summary>First component of a relative path.</summary>
        public static string First(string rel) { int i = rel.IndexOf('/'); return i < 0 ? rel : rel.Substring(0, i); }

        /// <summary>Sorts paths like Python sorts Path objects on Windows: component by component, case-insensitive.</summary>
        public static List<string> SortPaths(IEnumerable<string> paths)
        {
            var items = paths.Select(p => new KeyValuePair<string[], string>(p.ToLowerInvariant().Split('/'), p)).ToList();
            items.Sort((a, b) =>
            {
                string[] x = a.Key, y = b.Key;
                int n = Math.Min(x.Length, y.Length);
                for (int i = 0; i < n; i++)
                {
                    int c = string.CompareOrdinal(x[i], y[i]);
                    if (c != 0) return c;
                }
                return x.Length.CompareTo(y.Length);
            });
            return items.Select(i => i.Value).ToList();
        }

        // ---- listing ----
        /// <summary>Every file below dir (Python's rglob('*') files), '/' separators; nothing when the folder is missing.</summary>
        public static List<string> Walk(string dir)
        {
            var res = new List<string>();
            if (!Directory.Exists(dir)) return res;
            foreach (string f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)) res.Add(N(f));
            return res;
        }

        /// <summary>Files below dir whose name ends with the given text (rglob('*' + suffix)), case-insensitive.</summary>
        public static List<string> Rglob(string dir, string endsWith)
        {
            return Walk(dir).Where(f => f.EndsWith(endsWith, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        /// <summary>Files directly in dir (Python's glob) whose name ends with the given text.</summary>
        public static List<string> Glob(string dir, string endsWith)
        {
            var res = new List<string>();
            if (!Directory.Exists(dir)) return res;
            foreach (string f in Directory.EnumerateFiles(dir)) if (f.EndsWith(endsWith, StringComparison.OrdinalIgnoreCase)) res.Add(N(f));
            return res;
        }

        // ---- text ----
        public static string Rd(string path)
        {
            string s = Utf8.GetString(File.ReadAllBytes(path));
            return Norm(s);
        }

        /// <summary>CRLF and lone CR to LF (what Python's text mode reads).</summary>
        public static string Norm(string s)
        {
            if (s.IndexOf('\r') >= 0) s = s.Replace("\r\n", "\n").Replace('\r', '\n');
            return s;
        }

        public static string RdBytes(byte[] b) => Norm(Utf8.GetString(b));

        public static void Wr(string path, string text) => File.WriteAllText(path, text, Utf8);

        // ---- copying ----
        public static void Copy(string src, string dst)
        {
            Directory.CreateDirectory(Dir(dst));
            try { File.Copy(src, dst, true); }
            catch (UnauthorizedAccessException)
            {
                if (!File.Exists(dst)) throw;
                File.SetAttributes(dst, FileAttributes.Normal);
                File.Copy(src, dst, true);
            }
        }

        public static void CopyWithMeta(string f, string dst)
        {
            Copy(f, dst);
            if (File.Exists(f + ".meta")) Copy(f + ".meta", dst + ".meta");
        }

        // ---- running over many files ----
        public static void Par<T>(IEnumerable<T> items, Action<T> body)
        {
            try
            {
                Parallel.ForEach(items, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount) }, body);
            }
            catch (AggregateException e)
            {
                ExceptionDispatchInfo.Capture(e.Flatten().InnerExceptions[0]).Throw();
            }
        }

        // ---- bytes ----
        public static byte[] Ascii(string s) => Encoding.ASCII.GetBytes(s);

        public static bool Has(byte[] b, byte[] key) => new ReadOnlySpan<byte>(b).IndexOf(key) >= 0;

        static bool IsHex32(byte[] b, int s)
        {
            for (int i = 0; i < 32; i++)
            {
                byte c = b[s + i];
                if (!((c >= (byte)'0' && c <= (byte)'9') || (c >= (byte)'a' && c <= (byte)'f'))) return false;
            }
            return true;
        }

        /// <summary>Calls on(guid) for every "guid: &lt;32 hex&gt;" in the bytes (GUID_RE.findall).</summary>
        public static void ScanGuids(byte[] b, Action<string> on)
        {
            var span = new ReadOnlySpan<byte>(b);
            int i = 0;
            while (i < b.Length)
            {
                int k = span.Slice(i).IndexOf(GuidKey);
                if (k < 0) break;
                int s = i + k + GuidKey.Length;
                if (s + 32 <= b.Length && IsHex32(b, s))
                {
                    on(Encoding.ASCII.GetString(b, s, 32));
                    i = s + 32;
                }
                else i = i + k + 1;
            }
        }

        /// <summary>The first guid in a .meta (GUID_RE.search), or null. Reads only the head of the file when that is enough.</summary>
        public static string FirstGuid(string metaPath)
        {
            byte[] data = null;
            string found = null;
            using (var fs = new FileStream(metaPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                byte[] head = new byte[512];
                int n = 0, r;
                while (n < head.Length && (r = fs.Read(head, n, head.Length - n)) > 0) n += r;
                if (n < head.Length) { Array.Resize(ref head, n); data = head; }   // the whole file
                else
                {
                    ScanGuids(head, g => { if (found == null) found = g; });
                    if (found != null) return found;
                }
            }
            if (data == null) data = File.ReadAllBytes(metaPath);
            ScanGuids(data, g => { if (found == null) found = g; });
            return found;
        }

        /// <summary>data.replace(old, new) for bytes; returns the same array when old is not in it.</summary>
        public static byte[] ReplaceBytes(byte[] data, byte[] old, byte[] with, out int count)
        {
            count = 0;
            var span = new ReadOnlySpan<byte>(data);
            if (span.IndexOf(old) < 0) return data;
            var ms = new MemoryStream(data.Length + 16);
            int i = 0;
            while (true)
            {
                int k = span.Slice(i).IndexOf(old);
                if (k < 0) break;
                ms.Write(data, i, k);
                ms.Write(with, 0, with.Length);
                i += k + old.Length;
                count++;
            }
            ms.Write(data, i, data.Length - i);
            return ms.ToArray();
        }

        // ---- hashes ----
        public static string Hex(byte[] b)
        {
            var sb = new StringBuilder(b.Length * 2);
            foreach (byte x in b) sb.Append(x.ToString("x2"));
            return sb.ToString();
        }

        public static string Md5Hex(string s)
        {
            using (var md5 = MD5.Create()) return Hex(md5.ComputeHash(Encoding.UTF8.GetBytes(s)));
        }

        public static string Md5File(string path)
        {
            using (var md5 = MD5.Create())
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16, FileOptions.SequentialScan))
            {
                var buf = new byte[1 << 20];
                int r;
                while ((r = fs.Read(buf, 0, buf.Length)) > 0) md5.TransformBlock(buf, 0, r, null, 0);
                md5.TransformFinalBlock(buf, 0, 0);
                return Hex(md5.Hash);
            }
        }
    }

    /// <summary>Python-compatible number and JSON text (str(float), format(x, 'g'), json.dumps).</summary>
    internal static class ImportFmt
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>str() of a number read from JSON (long or double).</summary>
        public static string Num(object v)
        {
            switch (v)
            {
                case long l: return l.ToString(Inv);
                case int i: return i.ToString(Inv);
                case double d: return Repr(d);
                default: return Convert.ToString(v, Inv);
            }
        }

        public static double Dbl(object v) => v is double d ? d : Convert.ToDouble(v, Inv);

        static void Digits(double d, int precision, out string mant, out int exp)
        {
            string e = d.ToString("E" + (precision - 1), Inv);
            int ei = e.IndexOf('E');
            mant = e.Substring(0, ei).Replace(".", "");
            exp = int.Parse(e.Substring(ei + 1), NumberStyles.AllowLeadingSign, Inv);
        }

        /// <summary>repr(float): the shortest text that reads back as the same number.</summary>
        public static string Repr(double d)
        {
            if (double.IsNaN(d)) return "nan";
            if (double.IsInfinity(d)) return d > 0 ? "inf" : "-inf";
            if (d == 0) return 1 / d < 0 ? "-0.0" : "0.0";
            string sign = d < 0 ? "-" : "";
            d = Math.Abs(d);
            string mant = null;
            int exp = 0;
            for (int p = 1; p <= 17; p++)
            {
                string e = d.ToString("E" + (p - 1), Inv);
                if (double.Parse(e, Inv) != d && p < 17) continue;
                Digits(d, p, out mant, out exp);
                break;
            }
            mant = mant.TrimEnd('0');
            if (mant.Length == 0) mant = "0";
            int decpt = exp + 1;
            string s;
            if (-4 <= exp && exp < 16)
            {
                if (decpt <= 0) s = "0." + new string('0', -decpt) + mant;
                else if (decpt >= mant.Length) s = mant + new string('0', decpt - mant.Length) + ".0";
                else s = mant.Substring(0, decpt) + "." + mant.Substring(decpt);
            }
            else s = mant.Substring(0, 1) + (mant.Length > 1 ? "." + mant.Substring(1) : "") + "e" + (exp < 0 ? "-" : "+") + Math.Abs(exp).ToString("00", Inv);
            return sign + s;
        }

        /// <summary>format(x, 'g') (six significant digits, trailing zeros dropped).</summary>
        public static string G(double d)
        {
            if (double.IsNaN(d)) return "nan";
            if (double.IsInfinity(d)) return d > 0 ? "inf" : "-inf";
            if (d == 0) return 1 / d < 0 ? "-0" : "0";
            string sign = d < 0 ? "-" : "";
            d = Math.Abs(d);
            Digits(d, 6, out string mant, out int exp);
            mant = mant.TrimEnd('0');
            if (mant.Length == 0) mant = "0";
            int decpt = exp + 1;
            string s;
            if (-4 <= exp && exp < 6)
            {
                if (decpt <= 0) s = "0." + new string('0', -decpt) + mant;
                else if (decpt >= mant.Length) s = mant + new string('0', decpt - mant.Length);
                else s = mant.Substring(0, decpt) + "." + mant.Substring(decpt);
            }
            else s = mant.Substring(0, 1) + (mant.Length > 1 ? "." + mant.Substring(1) : "") + "e" + (exp < 0 ? "-" : "+") + Math.Abs(exp).ToString("00", Inv);
            return sign + s;
        }

        /// <summary>json.dumps of a string.</summary>
        public static string Str(string s, bool ensureAscii)
        {
            var sb = new StringBuilder(s.Length + 2);
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    default:
                        if (c < 0x20 || (ensureAscii && c > 0x7f)) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }

        /// <summary>json.dumps(v, indent=indent, ensure_ascii=ensureAscii, sort_keys=sortKeys) for JObj, string dictionaries, lists and strings.</summary>
        public static string Dump(object v, int indent, bool ensureAscii, bool sortKeys)
        {
            var sb = new StringBuilder();
            Write(sb, v, indent, 0, ensureAscii, sortKeys);
            return sb.ToString();
        }

        static void Write(StringBuilder sb, object v, int indent, int depth, bool ascii, bool sort)
        {
            switch (v)
            {
                case null: sb.Append("null"); break;
                case string s: sb.Append(Str(s, ascii)); break;
                case long l: sb.Append(l.ToString(Inv)); break;
                case int i: sb.Append(i.ToString(Inv)); break;
                case double d: sb.Append(Repr(d)); break;
                case JObj o:
                    {
                        var keys = new List<string>(o.Keys);
                        if (sort) keys.Sort(string.CompareOrdinal);
                        Items(sb, keys.Count, indent, depth, '{', '}', k =>
                        {
                            sb.Append(Str(keys[k], ascii)).Append(": ");
                            Write(sb, o[keys[k]], indent, depth + 1, ascii, sort);
                        });
                        break;
                    }
                case IDictionary<string, string> m:
                    {
                        var keys = new List<string>(m.Keys);
                        if (sort) keys.Sort(string.CompareOrdinal);
                        Items(sb, keys.Count, indent, depth, '{', '}', k =>
                        {
                            sb.Append(Str(keys[k], ascii)).Append(": ").Append(Str(m[keys[k]], ascii));
                        });
                        break;
                    }
                case System.Collections.IList a:
                    Items(sb, a.Count, indent, depth, '[', ']', k => Write(sb, a[k], indent, depth + 1, ascii, sort));
                    break;
                default: throw new ArgumentException("cannot write " + v.GetType());
            }
        }

        static void Items(StringBuilder sb, int n, int indent, int depth, char open, char close, Action<int> item)
        {
            if (n == 0) { sb.Append(open).Append(close); return; }
            sb.Append(open);
            for (int k = 0; k < n; k++)
            {
                if (k > 0) sb.Append(',');
                sb.Append('\n').Append(' ', indent * (depth + 1));
                item(k);
            }
            sb.Append('\n').Append(' ', indent * depth).Append(close);
        }
    }
}
