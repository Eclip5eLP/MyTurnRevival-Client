// A small JSON reader/writer for the pipeline (Unity's JsonUtility cannot do free-form objects; no Newtonsoft in the project).
// Parse gives JObj (ordered object), List<object>, string, double/long, bool, null. Write is Python's json.dumps(ensure_ascii=False)
// with indent=2 (Pretty) or separators (",", ":") (Compact), keys in insertion order, so the output is comparable to what the old tools wrote.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Revival.Pipeline
{
    /// <summary>An object with its keys in file order.</summary>
    public sealed class JObj
    {
        public readonly List<string> Keys = new List<string>();
        readonly Dictionary<string, object> _map = new Dictionary<string, object>();
        public int Count => Keys.Count;
        public bool Has(string k) => _map.ContainsKey(k);
        public object this[string k]
        {
            get { return _map.TryGetValue(k, out object v) ? v : null; }
            set { if (!_map.ContainsKey(k)) Keys.Add(k); _map[k] = value; }
        }
        public bool Remove(string k) { if (!_map.Remove(k)) return false; Keys.Remove(k); return true; }
        public string Str(string k, string d = null) => this[k] as string ?? d;
        public long Long(string k, long d = 0) => this[k] is long l ? l : this[k] is double x ? (long)x : d;
        public bool Bool(string k, bool d = false) => this[k] is bool b ? b : d;
        public JObj Obj(string k) => this[k] as JObj;
        public List<object> Arr(string k) => this[k] as List<object>;
    }

    public static class Json
    {
        public static object Parse(string text)
        {
            int i = 0;
            SkipWs(text, ref i);
            object v = Value(text, ref i);
            SkipWs(text, ref i);
            if (i != text.Length) throw new FormatException("JSON: trailing text at " + i);
            return v;
        }

        public static string Pretty(object v) => Dump(v, 2, false);
        public static string Compact(object v) => Dump(v, -1, false);

        /// <summary>json.dumps(v, indent=indent, ensure_ascii=ensureAscii): indent &lt; 0 = separators (",", ":") without line breaks.</summary>
        public static string Dump(object v, int indent, bool ensureAscii)
        {
            var sb = new StringBuilder();
            Write(sb, v, 0, indent, ensureAscii);
            return sb.ToString();
        }

        static void SkipWs(string s, ref int i) { while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\n' || s[i] == '\r' || s[i] == '\uFEFF')) i++; }

        static object Value(string s, ref int i)
        {
            if (i >= s.Length) throw new FormatException("JSON: unexpected end");
            char c = s[i];
            if (c == '{')
            {
                i++;
                var o = new JObj();
                SkipWs(s, ref i);
                if (s[i] == '}') { i++; return o; }
                while (true)
                {
                    SkipWs(s, ref i);
                    string k = Str(s, ref i);
                    SkipWs(s, ref i);
                    if (s[i++] != ':') throw new FormatException("JSON: ':' expected at " + (i - 1));
                    SkipWs(s, ref i);
                    o[k] = Value(s, ref i);
                    SkipWs(s, ref i);
                    char d = s[i++];
                    if (d == '}') return o;
                    if (d != ',') throw new FormatException("JSON: ',' or '}' expected at " + (i - 1));
                }
            }
            if (c == '[')
            {
                i++;
                var a = new List<object>();
                SkipWs(s, ref i);
                if (s[i] == ']') { i++; return a; }
                while (true)
                {
                    SkipWs(s, ref i);
                    a.Add(Value(s, ref i));
                    SkipWs(s, ref i);
                    char d = s[i++];
                    if (d == ']') return a;
                    if (d != ',') throw new FormatException("JSON: ',' or ']' expected at " + (i - 1));
                }
            }
            if (c == '"') return Str(s, ref i);
            if (string.CompareOrdinal(s, i, "true", 0, 4) == 0) { i += 4; return true; }
            if (string.CompareOrdinal(s, i, "false", 0, 5) == 0) { i += 5; return false; }
            if (string.CompareOrdinal(s, i, "null", 0, 4) == 0) { i += 4; return null; }
            int st = i;
            while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
            string n = s.Substring(st, i - st);
            if (n.Length == 0) throw new FormatException("JSON: unexpected '" + c + "' at " + st);
            if (long.TryParse(n, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long l)) return l;
            if (n.IndexOfAny(new[] { '.', 'e', 'E' }) < 0 && System.Numerics.BigInteger.TryParse(n, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var big)) return big;
            return double.Parse(n, CultureInfo.InvariantCulture);
        }

        static string Str(string s, ref int i)
        {
            if (s[i] != '"') throw new FormatException("JSON: string expected at " + i);
            i++;
            var sb = new StringBuilder();
            while (true)
            {
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                c = s[i++];
                switch (c)
                {
                    case 'n': sb.Append('\n'); break;
                    case 't': sb.Append('\t'); break;
                    case 'r': sb.Append('\r'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u': sb.Append((char)Convert.ToInt32(s.Substring(i, 4), 16)); i += 4; break;
                    default: sb.Append(c); break;   // " \ /
                }
            }
        }

        static void Write(StringBuilder sb, object v, int depth, int indent, bool ascii)
        {
            bool pretty = indent >= 0;
            switch (v)
            {
                case null: sb.Append("null"); break;
                case bool b: sb.Append(b ? "true" : "false"); break;
                case string str: Quote(sb, str, ascii); break;
                case int n: sb.Append(n.ToString(CultureInfo.InvariantCulture)); break;
                case long l: sb.Append(l.ToString(CultureInfo.InvariantCulture)); break;
                case System.Numerics.BigInteger big: sb.Append(big.ToString(CultureInfo.InvariantCulture)); break;
                case double d: sb.Append(PyFloat(d)); break;
                case JObj o:
                    if (o.Count == 0) { sb.Append("{}"); break; }
                    sb.Append('{');
                    for (int k = 0; k < o.Count; k++)
                    {
                        if (k > 0) sb.Append(pretty ? "," : ",");
                        if (pretty) { sb.Append('\n'); sb.Append(' ', (depth + 1) * indent); }
                        Quote(sb, o.Keys[k], ascii);
                        sb.Append(pretty ? ": " : ":");
                        Write(sb, o[o.Keys[k]], depth + 1, indent, ascii);
                    }
                    if (pretty) { sb.Append('\n'); sb.Append(' ', depth * indent); }
                    sb.Append('}');
                    break;
                case System.Collections.IList a:
                    if (a.Count == 0) { sb.Append("[]"); break; }
                    sb.Append('[');
                    for (int k = 0; k < a.Count; k++)
                    {
                        if (k > 0) sb.Append(',');
                        if (pretty) { sb.Append('\n'); sb.Append(' ', (depth + 1) * indent); }
                        Write(sb, a[k], depth + 1, indent, ascii);
                    }
                    if (pretty) { sb.Append('\n'); sb.Append(' ', depth * indent); }
                    sb.Append(']');
                    break;
                default: throw new ArgumentException("JSON: cannot write " + v.GetType());
            }
        }

        /// <summary>Python's repr(float): shortest round-trip digits; exponent form below 1e-4 and from 1e16 ("1e-05", "1.5e+20"), else "123.0" / "0.5".</summary>
        static string PyFloat(double d)
        {
            if (double.IsNaN(d)) return "NaN";
            if (double.IsInfinity(d)) return d > 0 ? "Infinity" : "-Infinity";
            if (d == 0) return 1 / d < 0 ? "-0.0" : "0.0";
            string r = Math.Abs(d).ToString("E16", CultureInfo.InvariantCulture);
            // shortest digits that round-trip: try 1..17 significant digits
            string digits = null; int exp10 = 0;
            for (int p = 1; p <= 17; p++)
            {
                string t = Math.Abs(d).ToString("E" + (p - 1), CultureInfo.InvariantCulture);   // d.ddddE+xxx
                if (double.Parse(t, CultureInfo.InvariantCulture) == Math.Abs(d)) { r = t; break; }
            }
            int e = r.IndexOf('E');
            digits = r.Substring(0, e).Replace(".", "");
            exp10 = int.Parse(r.Substring(e + 1), CultureInfo.InvariantCulture);
            digits = digits.TrimEnd('0');
            if (digits.Length == 0) digits = "0";
            int decpt = exp10 + 1;                                  // value = 0.digits * 10^decpt
            string sign = d < 0 ? "-" : "";
            if (decpt > 16 || decpt <= -4)
            {
                string mant = digits.Length > 1 ? digits[0] + "." + digits.Substring(1) : digits;
                int x = decpt - 1;
                return sign + mant + "e" + (x < 0 ? "-" : "+") + Math.Abs(x).ToString("00", CultureInfo.InvariantCulture);
            }
            if (decpt <= 0) return sign + "0." + new string('0', -decpt) + digits;
            if (digits.Length <= decpt) return sign + digits + new string('0', decpt - digits.Length) + ".0";
            return sign + digits.Substring(0, decpt) + "." + digits.Substring(decpt);
        }

        static void Quote(StringBuilder sb, string s, bool ascii)
        {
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
                        if (c < 0x20 || (ascii && c > 0x7e)) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
        }
    }
}
