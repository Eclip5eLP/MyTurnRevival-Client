// Give the game's fonts empty zero-width glyphs for the name-badge characters. Port of tools/native_fonts.py.
//
// The server marks staff (and other badge) names with U+2063 + one key character (server-rs/src/names.rs; the client side is
// native/Assets/Game/Revival/NameBadges.cs). The game's fonts have none of these characters, so Unity draws them with an OS
// fallback font: on Windows the invisible separator came out as a dashed box. With an empty glyph of advance 0 in the font
// itself, every Text and InputField shows a marked name as the plain name.
//
// Deterministic: the same input font gives the same bytes (no timestamp update), and a font that already maps all the
// characters is left alone, so the import does not touch it again (the import keeps unchanged files' timestamps).
//
// The Python used fontTools; there is no C# counterpart, so this edits the TrueType tables itself, and only the ones the glyph
// touches: cmap (format 4 and 12 Unicode subtables, re-encoded like fontTools does), hmtx + hhea (and vmtx + vhea when the font
// has vertical metrics), maxp, loca (one more offset; the glyph has no outline, so glyf stays as it is) and post (format 2.0 gets
// the glyph name, format 3.0 has none). All other tables are copied byte for byte. The file is written like fontTools writes it:
// tables in its recommended order, 4-byte padded, table checksums and head.checkSumAdjustment recomputed.
// Supported: TrueType outlines ('glyf'; sfnt version 0x00010000 or 'true') with post 2.0/3.0. Anything else (OpenType/CFF, .ttc,
// cmap formats other than 0/4/12/14 in a Unicode subtable, post 1.0/2.5/4.0) is reported with a warning and left unchanged.
//
// Usage (command line): -executeMethod Revival.Pipeline.Fonts.Run [-font <file.ttf>]   (without -font: every game font under native/Assets;
// Import calls PatchFonts(native/Assets)).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;

namespace Revival.Pipeline
{
    public static class Fonts
    {
        // NameBadges.Mark and NameBadges.KeyChars
        static readonly int[] CodePoints = { 0x2063, 0x200B, 0x200C, 0x200D, 0x2060, 0x2061, 0x2062, 0x2064, 0x206A, 0x206B, 0x206C, 0x206D, 0x206E, 0x206F };
        const string GlyphName = "revival.zerowidth";

        [MenuItem("Revival/Pipeline/Fonts: add badge glyphs")]
        public static void Run()
        {
            string one = Pipe.Arg("font");
            if (one != null)
            {
                Pipe.Log(one + (PatchFont(one) ? " patched" : " unchanged"));
                return;
            }
            Pipe.Log("fonts: badge characters added to " + PatchFonts(Path.Combine(Pipe.Native, "Assets")) + " font(s)");
        }

        /// <summary>Every game .ttf/.otf under assets (TextMesh Pro's own fonts excluded); returns how many changed.</summary>
        public static int PatchFonts(string assets)
        {
            var files = Directory.GetFiles(assets, "*", SearchOption.AllDirectories)
                .Where(f => f.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".otf", StringComparison.OrdinalIgnoreCase))
                .Where(f => !f.Split('\\', '/').Contains("TextMesh Pro"))
                .OrderBy(f => f, StringComparer.Ordinal);
            int n = 0;
            foreach (string f in files)
                if (PatchFont(f)) n++;
            return n;
        }

        /// <summary>Adds the glyph and its mappings; returns whether the file changed.</summary>
        public static bool PatchFont(string path)
        {
            byte[] data = File.ReadAllBytes(path);
            byte[] result;
            try { result = Patch(data); }
            catch (UnsupportedFont e)
            {
                Pipe.Warn(path + ": " + e.Message + " - left as it is");
                return false;
            }
            if (result == null || result.AsSpan().SequenceEqual(data)) return false;
            File.WriteAllBytes(path, result);
            return true;
        }

        sealed class UnsupportedFont : Exception { public UnsupportedFont(string m) : base(m) { } }

        // ---- big-endian helpers ----
        static int U16(byte[] b, int o) => (b[o] << 8) | b[o + 1];
        static uint U32(byte[] b, int o) => ((uint)b[o] << 24) | ((uint)b[o + 1] << 16) | ((uint)b[o + 2] << 8) | b[o + 3];
        static int I16(byte[] b, int o) => (short)U16(b, o);
        static void P16(byte[] b, int o, int v) { b[o] = (byte)(v >> 8); b[o + 1] = (byte)v; }
        static void P32(byte[] b, int o, uint v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }
        static void W16(List<byte> l, int v) { l.Add((byte)(v >> 8)); l.Add((byte)v); }
        static void W32(List<byte> l, uint v) { l.Add((byte)(v >> 24)); l.Add((byte)(v >> 16)); l.Add((byte)(v >> 8)); l.Add((byte)v); }

        static uint Checksum(byte[] d, int off, int len)
        {
            uint sum = 0;
            int end = off + len;
            for (int i = off; i < end; i += 4)
            {
                uint w = 0;
                for (int k = 0; k < 4; k++) w = (w << 8) | (i + k < end ? d[i + k] : (byte)0);   // zero padded to 4 bytes
                sum += w;
            }
            return sum;
        }

        // ---- the sfnt container ----
        sealed class Sfnt
        {
            public uint Version;
            public Dictionary<string, byte[]> Tables = new Dictionary<string, byte[]>();
        }

        static Sfnt ReadSfnt(byte[] d)
        {
            if (d.Length < 12) throw new UnsupportedFont("too short for a font");
            var f = new Sfnt { Version = U32(d, 0) };
            if (f.Version != 0x00010000 && f.Version != 0x74727565)
                throw new UnsupportedFont(f.Version == 0x4F54544F ? "OpenType/CFF outlines are not supported (TrueType 'glyf' only)"
                                        : f.Version == 0x74746366 ? "font collections (.ttc) are not supported" : "not a TrueType font");
            int n = U16(d, 4);
            if (12 + 16 * n > d.Length) throw new UnsupportedFont("truncated table directory");
            for (int i = 0; i < n; i++)
            {
                int r = 12 + 16 * i;
                string tag = Encoding.ASCII.GetString(d, r, 4);
                long off = U32(d, r + 8), len = U32(d, r + 12);
                if (off + len > d.Length) throw new UnsupportedFont("table '" + tag + "' lies beyond the end of the file");
                var t = new byte[len];
                Buffer.BlockCopy(d, (int)off, t, 0, (int)len);
                f.Tables[tag] = t;
            }
            return f;
        }

        // fontTools' TTFTableOrder: the recommended order of the data; the rest follows sorted by tag, DSIG last
        static readonly string[] TtfOrder = { "head", "hhea", "maxp", "OS/2", "hmtx", "LTSH", "VDMX", "hdmx", "cmap", "fpgm", "prep", "cvt ", "loca", "glyf", "kern", "name", "post", "gasp", "PCLT" };

        static byte[] WriteSfnt(Sfnt f)
        {
            var rest = f.Tables.Keys.OrderBy(t => t, StringComparer.Ordinal).ToList();
            bool dsig = rest.Remove("DSIG");
            if (dsig) rest.Add("DSIG");
            var order = new List<string>();
            foreach (string t in TtfOrder) if (rest.Remove(t)) order.Add(t);
            order.AddRange(rest);

            int n = order.Count;
            int exp = 0;
            while ((2 << exp) <= n) exp++;
            int searchRange = (1 << exp) * 16;
            int dirSize = 12 + 16 * n;

            // lay the tables out in `order`, padded to 4 bytes
            var offsets = new Dictionary<string, int>();
            int pos = dirSize;
            foreach (string t in order) { offsets[t] = pos; pos += (f.Tables[t].Length + 3) & ~3; }
            var file = new byte[pos];
            foreach (string t in order) Buffer.BlockCopy(f.Tables[t], 0, file, offsets[t], f.Tables[t].Length);

            // directory sorted by tag; head's checksum is taken with checkSumAdjustment zero
            P32(file, 0, f.Version);
            P16(file, 4, n); P16(file, 6, searchRange); P16(file, 8, exp); P16(file, 10, n * 16 - searchRange);
            int headOff = -1;
            int rec = 12;
            foreach (string t in f.Tables.Keys.OrderBy(x => x, StringComparer.Ordinal))
            {
                int off = offsets[t], len = f.Tables[t].Length;
                uint sum;
                if (t == "head")
                {
                    headOff = off;
                    if (len < 12) throw new UnsupportedFont("head table too short");
                    P32(file, off + 8, 0);
                    sum = Checksum(file, off, len);
                }
                else sum = Checksum(file, off, len);
                byte[] tb = Encoding.ASCII.GetBytes(t);
                Buffer.BlockCopy(tb, 0, file, rec, 4);
                P32(file, rec + 4, sum); P32(file, rec + 8, (uint)off); P32(file, rec + 12, (uint)len);
                rec += 16;
            }
            if (headOff >= 0) P32(file, headOff + 8, 0xB1B0AFBA - Checksum(file, 0, file.Length));
            return file;
        }

        // ---- cmap ----
        // A subtable; records (platform, encoding) pointing to the same offset share one, so they share the mapping too.
        sealed class CSub
        {
            public int Format;
            public long Language;
            public byte[] Raw;                       // the subtable as stored (kept when it is not touched)
            public SortedDictionary<int, int> Map;   // code -> glyph id (formats 4 and 12 of Unicode subtables, which get the glyph)
        }

        sealed class CRec { public int Plat, Enc; public CSub Sub; }

        static int RawLength(byte[] t, int off, int fmt)
        {
            int len;
            switch (fmt)
            {
                case 0: case 2: case 4: case 6: len = U16(t, off + 2); break;
                case 8: case 10: case 12: case 13: len = (int)U32(t, off + 4); break;
                case 14: len = (int)U32(t, off + 2); break;
                default: throw new UnsupportedFont("cmap subtable format " + fmt + " is not supported");
            }
            if (off + len > t.Length) throw new UnsupportedFont("truncated cmap subtable");
            return len;
        }

        static SortedDictionary<int, int> DecodeFormat4(byte[] sub)
        {
            int segCount = U16(sub, 6) / 2;
            int endO = 14, startO = endO + segCount * 2 + 2, deltaO = startO + segCount * 2, rangeO = deltaO + segCount * 2, gArr = rangeO + segCount * 2;
            if (gArr > sub.Length) throw new UnsupportedFont("truncated cmap format 4 subtable");
            int arrLen = (sub.Length - gArr) / 2;
            var map = new SortedDictionary<int, int>();
            for (int i = 0; i < segCount - 1; i++)    // not the last one (0xFFFF)
            {
                int start = U16(sub, startO + 2 * i), end = U16(sub, endO + 2 * i), delta = U16(sub, deltaO + 2 * i), ro = U16(sub, rangeO + 2 * i);
                int partial = ro / 2 - start + i - segCount;
                for (int c = start; c <= end; c++)
                {
                    int gid;
                    if (ro == 0) gid = (c + delta) & 0xFFFF;
                    else
                    {
                        int idx = c + partial;
                        if (idx < 0 || idx >= arrLen) throw new UnsupportedFont("cmap format 4: glyph index array offset out of range");
                        int g = U16(sub, gArr + 2 * idx);
                        gid = g != 0 ? (g + delta) & 0xFFFF : 0;
                    }
                    if (gid != 0) map[c] = gid;       // a missing glyph does not erase an earlier mapping
                }
            }
            return map;
        }

        static SortedDictionary<int, int> DecodeFormat12(byte[] sub)
        {
            long nGroups = U32(sub, 12);
            if (16 + nGroups * 12 != sub.Length) throw new UnsupportedFont("cmap format 12 subtable has an inconsistent group count");
            var map = new SortedDictionary<int, int>();
            long lastEnd = 0;
            for (int g = 0; g < nGroups; g++)
            {
                long start = U32(sub, 16 + 12 * g), end = U32(sub, 20 + 12 * g), gid = U32(sub, 24 + 12 * g);
                if (end > 0x10FFFF) end = 0x10FFFF;
                if (start > end || start < lastEnd) continue;     // inverted or overlapping group: skipped (as fontTools does)
                lastEnd = end;
                if (gid == 0) { start++; gid++; }                 // the missing glyph maps nothing: only the first code of a group
                for (long c = start; c <= end; c++, gid++) map[(int)c] = (int)gid;
            }
            return map;
        }

        static void GetSearchRange(int n, int itemSize, out int searchRange, out int entrySelector, out int rangeShift)
        {
            int exp = 0;
            while ((2 << exp) <= n) exp++;
            searchRange = (1 << exp) * itemSize;
            entrySelector = exp;
            rangeShift = Math.Max(0, n * itemSize - searchRange);
        }

        // fontTools' splitRange: splits a run of consecutive codes into segments with consecutive glyph ids where that saves space
        static void SplitRange(int startCode, int endCode, SortedDictionary<int, int> cmap, List<int> startOut, List<int> endOut)
        {
            if (startCode == endCode) { endOut.Add(endCode); return; }
            int lastId = cmap[startCode], lastCode = startCode;
            bool inOrder = false;
            int orderedBegin = 0;
            var sub = new List<int[]>();
            for (int code = startCode + 1; code <= endCode; code++)
            {
                int gid = cmap[code];
                if (gid - 1 == lastId)
                {
                    if (!inOrder) { inOrder = true; orderedBegin = lastCode; }
                }
                else if (inOrder)
                {
                    inOrder = false;
                    sub.Add(new[] { orderedBegin, lastCode });
                }
                lastId = gid;
                lastCode = code;
            }
            if (inOrder) sub.Add(new[] { orderedBegin, lastCode });

            // filter out the new subranges that would only make the data bigger (a new segment costs 8 bytes, 2 per character otherwise)
            var kept = new List<int[]>();
            foreach (int[] r in sub)
            {
                int b = r[0], e = r[1];
                if (b == startCode && e == endCode) break;
                int threshold = (b == startCode || e == endCode) ? 4 : 8;
                if (e - b + 1 > threshold) kept.Add(r);
            }
            sub = kept;
            if (sub.Count == 0) { endOut.Add(endCode); return; }
            if (sub[0][0] != startCode) sub.Insert(0, new[] { startCode, sub[0][0] - 1 });
            if (sub[sub.Count - 1][1] != endCode) sub.Add(new[] { sub[sub.Count - 1][1] + 1, endCode });
            // fill the holes: the segments in which the glyph ids are not consecutive
            int i = 1;
            while (i < sub.Count)
            {
                if (sub[i - 1][1] + 1 != sub[i][0]) { sub.Insert(i, new[] { sub[i - 1][1] + 1, sub[i][0] - 1 }); i++; }
                i++;
            }
            for (int k = 0; k < sub.Count; k++)
            {
                if (k > 0) startOut.Add(sub[k][0]);
                endOut.Add(sub[k][1]);
            }
        }

        static byte[] CompileFormat4(SortedDictionary<int, int> cmap, long language)
        {
            var codes = cmap.Keys.ToList();
            var startCode = new List<int>();
            var endCode = new List<int>();
            int lastCode = codes[0];
            startCode.Add(lastCode);
            for (int k = 1; k < codes.Count; k++)
            {
                int c = codes[k];
                if (c == lastCode + 1) { lastCode = c; continue; }
                var s = new List<int>(); var e = new List<int>();
                SplitRange(startCode[startCode.Count - 1], lastCode, cmap, s, e);
                startCode.AddRange(s); endCode.AddRange(e);
                startCode.Add(c);
                lastCode = c;
            }
            {
                var s = new List<int>(); var e = new List<int>();
                SplitRange(startCode[startCode.Count - 1], lastCode, cmap, s, e);
                startCode.AddRange(s); endCode.AddRange(e);
            }
            startCode.Add(0xFFFF); endCode.Add(0xFFFF);

            var idDelta = new List<int>();
            var idRangeOffset = new List<int>();
            var glyphIndexArray = new List<int>();
            for (int i = 0; i < endCode.Count - 1; i++)    // skip the closing codes (0xffff)
            {
                var indices = new List<int>();
                for (int c = startCode[i]; c <= endCode[i]; c++) indices.Add(cmap[c]);
                bool consecutive = true;
                for (int k = 1; k < indices.Count; k++) if (indices[k] != indices[0] + k) { consecutive = false; break; }
                if (consecutive)
                {
                    idDelta.Add(((indices[0] - startCode[i]) % 0x10000 + 0x10000) % 0x10000);
                    idRangeOffset.Add(0);
                }
                else
                {
                    idDelta.Add(0);
                    idRangeOffset.Add(2 * (endCode.Count + glyphIndexArray.Count - i));
                    glyphIndexArray.AddRange(indices);
                }
            }
            idDelta.Add(1);   // 0xffff + 1 == 0: this end code maps to .notdef
            idRangeOffset.Add(0);

            int segCount = endCode.Count;
            GetSearchRange(segCount, 2, out int searchRange, out int entrySelector, out int rangeShift);
            var o = new List<byte>();
            int length = 14 + 2 * (segCount * 4 + 1 + glyphIndexArray.Count);
            W16(o, 4); W16(o, length); W16(o, (int)language); W16(o, segCount * 2); W16(o, searchRange); W16(o, entrySelector); W16(o, rangeShift);
            foreach (int v in endCode) W16(o, v);
            W16(o, 0);
            foreach (int v in startCode) W16(o, v);
            foreach (int v in idDelta) W16(o, v);
            foreach (int v in idRangeOffset) W16(o, v);
            foreach (int v in glyphIndexArray) W16(o, v);
            if (length > 0xFFFF) throw new UnsupportedFont("cmap format 4 subtable would be too large");
            return o.ToArray();
        }

        static byte[] CompileFormat12(SortedDictionary<int, int> cmap, long language)
        {
            var groups = new List<uint[]>();
            bool first = true;
            uint startChar = 0, lastChar = 0, startGid = 0, lastGid = 0;
            foreach (var kv in cmap)
            {
                uint c = (uint)kv.Key, g = (uint)kv.Value;
                if (first) { startChar = c; startGid = g; lastGid = g - 1; lastChar = c - 1; first = false; }
                if (!(g == lastGid + 1 && c == lastChar + 1))
                {
                    groups.Add(new[] { startChar, lastChar, startGid });
                    startChar = c; startGid = g;
                }
                lastGid = g; lastChar = c;
            }
            groups.Add(new[] { startChar, lastChar, startGid });
            var o = new List<byte>();
            W16(o, 12); W16(o, 0); W32(o, (uint)(16 + 12 * groups.Count)); W32(o, (uint)language); W32(o, (uint)groups.Count);
            foreach (var g in groups) { W32(o, g[0]); W32(o, g[1]); W32(o, g[2]); }
            return o.ToArray();
        }

        // ---- hmtx / vmtx ----
        sealed class Metrics { public List<int> Adv = new List<int>(), Sb = new List<int>(); }

        static Metrics ReadMetrics(byte[] t, int numLong, int numGlyphs, string what)
        {
            if (numLong < 1 || numLong > numGlyphs || t.Length < numLong * 4 + (numGlyphs - numLong) * 2)
                throw new UnsupportedFont("inconsistent " + what);
            var m = new Metrics();
            for (int i = 0; i < numLong; i++) { m.Adv.Add(U16(t, 4 * i)); m.Sb.Add(I16(t, 4 * i + 2)); }
            int last = m.Adv[numLong - 1];
            for (int i = numLong; i < numGlyphs; i++) { m.Adv.Add(last); m.Sb.Add(I16(t, numLong * 4 + (i - numLong) * 2)); }
            return m;
        }

        // fontTools' hmtx.compile: the trailing glyphs with the same advance as the last one only keep their side bearing
        static byte[] WriteMetrics(Metrics m, out int numLong)
        {
            int last = m.Adv[m.Adv.Count - 1];
            int lastIndex = m.Adv.Count;
            while (lastIndex >= 2 && m.Adv[lastIndex - 2] == last)
            {
                lastIndex--;
                if (lastIndex <= 1) { lastIndex = 1; break; }
            }
            numLong = lastIndex;
            var o = new List<byte>();
            for (int i = 0; i < lastIndex; i++) { W16(o, m.Adv[i]); W16(o, m.Sb[i]); }
            for (int i = lastIndex; i < m.Adv.Count; i++) W16(o, m.Sb[i]);
            return o.ToArray();
        }

        // ---- the patch ----
        static byte[] Need(Sfnt f, string tag)
        {
            if (!f.Tables.TryGetValue(tag, out byte[] t)) throw new UnsupportedFont("no '" + tag.Trim() + "' table");
            return t;
        }

        static bool IsUnicode(CRec r) => r.Plat == 0 || (r.Plat == 3 && (r.Enc == 0 || r.Enc == 1 || r.Enc == 10));   // fontTools' isUnicode: Symbol (3,0) counts

        static bool IsEmptyGlyph(int gid, Metrics hm, byte[] glyf, byte[] loca, bool longLoca, int numGlyphs)
        {
            if (gid < 0 || gid >= numGlyphs || hm.Adv[gid] != 0) return false;
            long a = longLoca ? U32(loca, 4 * gid) : U16(loca, 2 * gid) * 2L;
            long b = longLoca ? U32(loca, 4 * gid + 4) : U16(loca, 2 * gid + 2) * 2L;
            if (b <= a) return true;                                   // no outline data
            return a + 2 <= glyf.Length && I16(glyf, (int)a) == 0;     // numberOfContours == 0
        }

        /// <summary>The patched font file, or null when nothing changes.</summary>
        static byte[] Patch(byte[] data)
        {
            Sfnt font = ReadSfnt(data);
            byte[] cmapT = Need(font, "cmap"), hmtxT = Need(font, "hmtx"), hheaT = Need(font, "hhea"), glyfT = Need(font, "glyf"),
                   locaT = Need(font, "loca"), maxpT = Need(font, "maxp"), headT = Need(font, "head");
            if (maxpT.Length < 6 || hheaT.Length < 36 || headT.Length < 54 || cmapT.Length < 4) throw new UnsupportedFont("truncated tables");
            int numGlyphs = U16(maxpT, 4);
            if (numGlyphs >= 0xFFFF) throw new UnsupportedFont("no room for another glyph");
            bool longLoca = I16(headT, 50) != 0;
            if (locaT.Length != (numGlyphs + 1) * (longLoca ? 4 : 2)) throw new UnsupportedFont("loca table does not match the glyph count");

            // cmap: all subtables; the Unicode ones (not format 0, which cannot hold the code points) get the glyph
            int nRec = U16(cmapT, 2);
            if (4 + 8 * nRec > cmapT.Length) throw new UnsupportedFont("truncated cmap");
            var byOffset = new Dictionary<long, CSub>();
            var recs = new List<CRec>();
            for (int i = 0; i < nRec; i++)
            {
                long off = U32(cmapT, 8 + 8 * i);
                if (!byOffset.TryGetValue(off, out CSub sub))
                {
                    if (off + 4 > cmapT.Length) throw new UnsupportedFont("truncated cmap");
                    int fmt = U16(cmapT, (int)off);
                    int len = RawLength(cmapT, (int)off, fmt);
                    sub = new CSub { Format = fmt, Raw = new byte[len] };
                    Buffer.BlockCopy(cmapT, (int)off, sub.Raw, 0, len);
                    sub.Language = fmt == 4 ? U16(sub.Raw, 4) : fmt == 12 ? U32(sub.Raw, 8) : 0;
                    byOffset[off] = sub;
                }
                recs.Add(new CRec { Plat = U16(cmapT, 4 + 8 * i), Enc = U16(cmapT, 6 + 8 * i), Sub = sub });
            }
            // format 14 (variation sequences) holds no plain mappings
            var targets = recs.Where(r => IsUnicode(r) && r.Sub.Format != 0 && r.Sub.Format != 14).ToList();
            if (targets.Count == 0) return null;
            foreach (CRec r in targets)
            {
                if (r.Sub.Map != null) continue;
                if (r.Sub.Format == 4) r.Sub.Map = DecodeFormat4(r.Sub.Raw);
                else if (r.Sub.Format == 12) r.Sub.Map = DecodeFormat12(r.Sub.Raw);
                else throw new UnsupportedFont("cmap subtable format " + r.Sub.Format + " is not supported");
            }

            int nHm = U16(hheaT, 34);
            Metrics hm = ReadMetrics(hmtxT, nHm, numGlyphs, "hmtx");

            // already done: every code point maps to an empty glyph of advance 0 (fonts whose post table keeps no glyph names give
            // it another name when read back, e.g. uni200B, so the glyph is recognised by what it is)
            bool done = true;
            foreach (CRec r in targets)
                foreach (int cp in CodePoints)
                    if (!r.Sub.Map.TryGetValue(cp, out int g) || !IsEmptyGlyph(g, hm, glyfT, locaT, longLoca, numGlyphs)) { done = false; break; }
            if (done) return null;

            // post: only format 2.0 (names) and 3.0 (none) can take another glyph
            byte[] postT = font.Tables.TryGetValue("post", out byte[] pt) ? pt : null;
            byte[] newPost = null;
            if (postT != null)
            {
                if (postT.Length < 32) throw new UnsupportedFont("truncated post table");
                uint pv = U32(postT, 0);
                if (pv == 0x00020000) newPost = AddPostName(postT, numGlyphs);
                else if (pv != 0x00030000) throw new UnsupportedFont("post table format " + (pv >> 16) + "." + ((pv & 0xFFFF) >> 12) + " is not supported");
            }

            int newGid = numGlyphs;
            // vertical metrics (vmtx + vhea): same treatment as the horizontal ones
            Metrics vm = null;
            byte[] vheaT = null;
            if (font.Tables.TryGetValue("vmtx", out byte[] vmtxT))
            {
                vheaT = Need(font, "vhea");
                if (vheaT.Length < 36) throw new UnsupportedFont("truncated vhea table");
                vm = ReadMetrics(vmtxT, U16(vheaT, 34), numGlyphs, "vmtx");
            }

            // cmap
            foreach (CSub sub in targets.Select(r => r.Sub).Distinct())
                foreach (int cp in CodePoints) sub.Map[cp] = newGid;
            font.Tables["cmap"] = CompileCmap(cmapT, recs);

            // glyph: no outline (glyf stays), advance 0, lsb 0
            font.Tables["maxp"] = (byte[])maxpT.Clone();
            P16(font.Tables["maxp"], 4, numGlyphs + 1);
            font.Tables["loca"] = NewLoca(locaT, longLoca, numGlyphs, out bool newLong);
            if (newLong != longLoca) { font.Tables["head"] = (byte[])headT.Clone(); P16(font.Tables["head"], 50, newLong ? 1 : 0); }
            hm.Adv.Add(0); hm.Sb.Add(0);
            font.Tables["hmtx"] = WriteMetrics(hm, out int numLongH);
            font.Tables["hhea"] = (byte[])hheaT.Clone();
            P16(font.Tables["hhea"], 34, numLongH);
            if (vm != null)
            {
                vm.Adv.Add(0); vm.Sb.Add(0);
                font.Tables["vmtx"] = WriteMetrics(vm, out int numLongV);
                font.Tables["vhea"] = (byte[])vheaT.Clone();
                P16(font.Tables["vhea"], 34, numLongV);
            }
            if (newPost != null) font.Tables["post"] = newPost;
            return WriteSfnt(font);
        }

        // loca with one more offset (the new glyph starts and ends where the last one ends). Like fontTools it takes the short format
        // (offsets / 2 in 16 bits) whenever every offset is even and below 0x20000, else the long one; head.indexToLocFormat follows.
        static byte[] NewLoca(byte[] loca, bool longLoca, int numGlyphs, out bool newLong)
        {
            var offs = new long[numGlyphs + 2];
            for (int i = 0; i <= numGlyphs; i++) offs[i] = longLoca ? U32(loca, 4 * i) : U16(loca, 2 * i) * 2L;
            offs[numGlyphs + 1] = offs[numGlyphs];
            newLong = offs.Max() >= 0x20000 || offs.Any(o => o % 2 != 0);
            var r = new byte[offs.Length * (newLong ? 4 : 2)];
            for (int i = 0; i < offs.Length; i++)
            {
                if (newLong) P32(r, 4 * i, (uint)offs[i]); else P16(r, 2 * i, (int)(offs[i] / 2));
            }
            return r;
        }

        // post 2.0: numberOfGlyphs, glyphNameIndex[numberOfGlyphs], Pascal strings for the names with an index of 258 and up
        static byte[] AddPostName(byte[] post, int numGlyphs)
        {
            int n = U16(post, 32);
            if (n > numGlyphs) n = numGlyphs;                  // a bogus count: synced with maxp (as fontTools does)
            if (34 + 2 * n > post.Length) throw new UnsupportedFont("truncated post table");
            int maxIndex = 0;
            for (int i = 0; i < n; i++) maxIndex = Math.Max(maxIndex, U16(post, 34 + 2 * i));
            int nExtra = Math.Max(0, maxIndex - 257);          // the names actually used
            int p = 34 + 2 * n, namesStart = p;
            for (int i = 0; i < nExtra; i++)
            {
                if (p >= post.Length) throw new UnsupportedFont("post table lacks glyph names");
                p += 1 + post[p];
                if (p > post.Length) throw new UnsupportedFont("post table lacks glyph names");
            }
            var o = new List<byte>();
            o.AddRange(post.Take(32));
            W16(o, numGlyphs + 1);
            for (int i = 0; i < n; i++) W16(o, U16(post, 34 + 2 * i));
            for (int i = n; i < numGlyphs; i++) W16(o, 0);
            W16(o, 258 + nExtra);
            for (int i = namesStart; i < p; i++) o.Add(post[i]);
            byte[] name = Encoding.ASCII.GetBytes(GlyphName);
            o.Add((byte)name.Length);
            o.AddRange(name);
            return o.ToArray();
        }

        // fontTools' cmap.compile: records sorted, a subtable shared by several records (or compiling to the same bytes) is stored once
        static byte[] CompileCmap(byte[] oldCmap, List<CRec> recs)
        {
            var sorted = recs.Select((r, i) => new { r, i }).OrderBy(x => x.r.Plat).ThenBy(x => x.r.Enc).ThenBy(x => x.r.Sub.Language).ThenBy(x => x.i).Select(x => x.r).ToList();
            var body = new List<byte>();
            var head = new List<byte>();
            W16(head, U16(oldCmap, 0)); W16(head, sorted.Count);
            int total = 4 + 8 * sorted.Count;
            var seen = new Dictionary<CSub, int>();
            var chunks = new Dictionary<string, int>();
            foreach (CRec r in sorted)
            {
                if (!seen.TryGetValue(r.Sub, out int offset))
                {
                    byte[] chunk = r.Sub.Map == null ? r.Sub.Raw
                                 : r.Sub.Format == 4 ? CompileFormat4(r.Sub.Map, r.Sub.Language) : CompileFormat12(r.Sub.Map, r.Sub.Language);
                    string key = Convert.ToBase64String(chunk);
                    if (!chunks.TryGetValue(key, out offset))
                    {
                        offset = total + body.Count;
                        chunks[key] = offset;
                        body.AddRange(chunk);
                    }
                    seen[r.Sub] = offset;
                }
                W16(head, r.Plat); W16(head, r.Enc); W32(head, (uint)offset);
            }
            head.AddRange(body);
            return head.ToArray();
        }
    }
}
