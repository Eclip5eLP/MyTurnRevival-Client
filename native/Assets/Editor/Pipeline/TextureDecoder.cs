// TextureDecoder: Unity Texture2D / Sprite assets -> RGBA pixels -> PNG, in plain C# (no GPU, no Unity texture API), so it works in batch mode.
// Used by DumpAssets (what UnityPy's texture2ddecoder / astc-encoder / Pillow did). Formats of the game's bundles (Unity 2018.4):
//   Alpha8, RGB24, RGBA32, ARGB32, BGRA32, RGB565, RGBA4444, ARGB4444, R8, R16, DXT1, DXT5, ETC1 (ETC_RGB4), ETC2 RGB, ETC2 RGBA8,
//   ASTC RGB(A) 4x4 .. 12x12 (LDR).  Not supported (throws NotSupportedException, DumpAssets counts it as an error):
//   PVRTC, ATC, EAC, BC4-BC7, ETC2 punch-through alpha, crunched and float formats, ASTC HDR blocks (decode as magenta, like astcenc's LDR profile).
// Pixels are kept in Unity's storage order (row 0 = bottom of the picture); PixelImage.FlipVertical() makes them top-down for a PNG.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using AssetsTools.NET;

namespace Revival.Pipeline
{
    /// <summary>RGBA8 pixels, row after row.</summary>
    public sealed class PixelImage
    {
        public readonly int Width, Height;
        public readonly byte[] Rgba;

        public PixelImage(int w, int h) { Width = w; Height = h; Rgba = new byte[w * h * 4]; }
        public PixelImage(int w, int h, byte[] rgba) { Width = w; Height = h; Rgba = rgba; }

        public PixelImage Crop(int x, int y, int w, int h)
        {
            if (x < 0 || y < 0 || w < 0 || h < 0 || x + w > Width || y + h > Height)
            {
                // PIL's crop pads outside areas with transparent black; do the same
                var o = new PixelImage(w, h);
                for (int j = 0; j < h; j++)
                    for (int i = 0; i < w; i++)
                    {
                        int sx = x + i, sy = y + j;
                        if (sx < 0 || sy < 0 || sx >= Width || sy >= Height) continue;
                        Buffer.BlockCopy(Rgba, (sy * Width + sx) * 4, o.Rgba, (j * w + i) * 4, 4);
                    }
                return o;
            }
            var r = new PixelImage(w, h);
            for (int j = 0; j < h; j++) Buffer.BlockCopy(Rgba, ((y + j) * Width + x) * 4, r.Rgba, j * w * 4, w * 4);
            return r;
        }

        public PixelImage FlipVertical()
        {
            var r = new PixelImage(Width, Height);
            int row = Width * 4;
            for (int j = 0; j < Height; j++) Buffer.BlockCopy(Rgba, j * row, r.Rgba, (Height - 1 - j) * row, row);
            return r;
        }

        public PixelImage FlipHorizontal()
        {
            var r = new PixelImage(Width, Height);
            for (int j = 0; j < Height; j++)
                for (int i = 0; i < Width; i++)
                    Buffer.BlockCopy(Rgba, (j * Width + i) * 4, r.Rgba, (j * Width + (Width - 1 - i)) * 4, 4);
            return r;
        }

        public PixelImage Rotate180()
        {
            var r = new PixelImage(Width, Height);
            for (int j = 0; j < Height; j++)
                for (int i = 0; i < Width; i++)
                    Buffer.BlockCopy(Rgba, (j * Width + i) * 4, r.Rgba, ((Height - 1 - j) * Width + (Width - 1 - i)) * 4, 4);
            return r;
        }

        /// <summary>Quarter turn clockwise (PIL's ROTATE_270).</summary>
        public PixelImage Rotate90Clockwise()
        {
            var r = new PixelImage(Height, Width);
            for (int j = 0; j < Height; j++)
                for (int i = 0; i < Width; i++)
                {
                    int dx = Height - 1 - j, dy = i;
                    Buffer.BlockCopy(Rgba, (j * Width + i) * 4, r.Rgba, (dy * r.Width + dx) * 4, 4);
                }
            return r;
        }

        // ---- PNG ----

        /// <summary>The image as an RGBA PNG file.</summary>
        public byte[] ToPng()
        {
            if (Width <= 0 || Height <= 0) throw new InvalidOperationException("cannot write an empty image as PNG");
            var raw = new byte[(Width * 4 + 1) * Height];
            for (int j = 0; j < Height; j++)
            {
                raw[j * (Width * 4 + 1)] = 0;                       // filter: none
                Buffer.BlockCopy(Rgba, j * Width * 4, raw, j * (Width * 4 + 1) + 1, Width * 4);
            }
            var z = new MemoryStream();
            z.WriteByte(0x78); z.WriteByte(0x9C);                  // zlib header
            using (var d = new DeflateStream(z, CompressionLevel.Optimal, true)) d.Write(raw, 0, raw.Length);
            uint a = 1, b = 0;                                      // adler32
            foreach (byte x in raw) { a = (a + x) % 65521; b = (b + a) % 65521; }
            uint ad = (b << 16) | a;
            z.WriteByte((byte)(ad >> 24)); z.WriteByte((byte)(ad >> 16)); z.WriteByte((byte)(ad >> 8)); z.WriteByte((byte)ad);

            var o = new MemoryStream();
            o.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, 0, 8);
            var ihdr = new byte[13];
            PutBE(ihdr, 0, Width); PutBE(ihdr, 4, Height);
            ihdr[8] = 8; ihdr[9] = 6;                               // 8 bit, RGBA
            Chunk(o, "IHDR", ihdr);
            Chunk(o, "IDAT", z.ToArray());
            Chunk(o, "IEND", new byte[0]);
            return o.ToArray();
        }

        static void PutBE(byte[] b, int o, int v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }

        static uint[] _crc;
        static uint Crc(byte[] data, int off, int len)
        {
            if (_crc == null)
            {
                _crc = new uint[256];
                for (uint n = 0; n < 256; n++) { uint c = n; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1; _crc[n] = c; }
            }
            uint r = 0xFFFFFFFFu;
            for (int i = 0; i < len; i++) r = _crc[(r ^ data[off + i]) & 0xFF] ^ (r >> 8);
            return r ^ 0xFFFFFFFFu;
        }

        static void Chunk(Stream s, string type, byte[] data)
        {
            var buf = new byte[4 + data.Length];
            Encoding.ASCII.GetBytes(type, 0, 4, buf, 0);
            Buffer.BlockCopy(data, 0, buf, 4, data.Length);
            var len = new byte[4]; PutBE(len, 0, data.Length);
            s.Write(len, 0, 4);
            s.Write(buf, 0, buf.Length);
            uint c = Crc(buf, 0, buf.Length);
            var cb = new byte[4]; PutBE(cb, 0, (int)c);
            s.Write(cb, 0, 4);
        }
    }

    public static class TextureDecoder
    {
        // ---- assets ----

        /// <summary>A Texture2D asset as an image in storage order (flip it for a normal picture). Throws for unsupported formats / empty textures.</summary>
        public static PixelImage Texture(BundleKit.Asset tex)
        {
            AssetTypeValueField f = tex.Fields();
            int w = f["m_Width"].AsInt, h = f["m_Height"].AsInt, fmt = f["m_TextureFormat"].AsInt;
            if (w <= 0 || h <= 0) throw new InvalidOperationException("empty texture " + tex);
            byte[] data = BundleKit.Asset.Bytes(f["image data"]);
            if (data == null || data.Length == 0)
            {
                AssetTypeValueField sd = f["m_StreamData"];
                long size = sd.IsDummy ? 0 : ToLong(sd["size"]);
                if (size <= 0) throw new InvalidOperationException("texture without pixel data " + tex);
                data = tex.Bundle.ReadStream(sd["path"].AsString, ToLong(sd["offset"]), size);
            }
            return Decode(fmt, w, h, data);
        }

        static long ToLong(AssetTypeValueField f) => Convert.ToInt64(f.AsObject);

        // SpritePackingRotation: None, FlipHorizontal, FlipVertical, Rotate180, Rotate90
        /// <summary>
        /// A Sprite asset as a picture (top-down): its rectangle cut out of its texture (own or its SpriteAtlas's), flipped/rotated as packed,
        /// and for tight packing masked to the sprite's mesh. Not ported from UnityPy: re-assembling a tight sprite from the atlas by its UVs
        /// (it keeps the rectangle's pixels inside the mesh instead).
        /// </summary>
        public static PixelImage Sprite(BundleKit.Asset sprite)
        {
            AssetTypeValueField f = sprite.Fields();
            AssetTypeValueField rd = f["m_RD"];
            AssetTypeValueField data = rd;
            AssetTypeValueField atlasPtr = f["m_SpriteAtlas"];
            if (!atlasPtr.IsDummy && ToLong(atlasPtr["m_PathID"]) != 0)
            {
                BundleKit.Asset atlas = sprite.Bundle.Deref(sprite, atlasPtr);
                if (atlas != null)
                {
                    AssetTypeValueField map = atlas.Fields()["m_RenderDataMap"]["Array"];
                    AssetTypeValueField key = f["m_RenderDataKey"];
                    foreach (AssetTypeValueField e in map.Children)
                        if (SameKey(e["first"], key)) { data = e["second"]; break; }
                }
            }
            BundleKit.Asset texA = sprite.Bundle.Deref(sprite, data["texture"]);
            if (texA == null) throw new InvalidOperationException("sprite without texture " + sprite);
            PixelImage img = Texture(texA);
            BundleKit.Asset alphaA = data["alphaTexture"].IsDummy ? null : sprite.Bundle.Deref(sprite, data["alphaTexture"]);
            if (alphaA != null)
            {
                PixelImage al = Texture(alphaA);
                if (al.Width == img.Width && al.Height == img.Height)
                    for (int i = 0; i < img.Width * img.Height; i++) img.Rgba[i * 4 + 3] = al.Rgba[i * 4];
            }
            AssetTypeValueField tr = data["textureRect"];
            int x = (int)Math.Round(tr["x"].AsFloat), y = (int)Math.Round(tr["y"].AsFloat);
            int w = (int)Math.Round(tr["width"].AsFloat), h = (int)Math.Round(tr["height"].AsFloat);
            PixelImage s = img.Crop(x, y, w, h);
            uint settings = Convert.ToUInt32(data["settingsRaw"].AsObject);
            bool packed = (settings & 1) != 0;
            int mode = (int)((settings >> 1) & 1), rot = (int)((settings >> 2) & 0xF);   // mode 0 = tight, 1 = rectangle
            if (packed)
            {
                if (rot == 1) s = s.FlipHorizontal();
                else if (rot == 2) s = s.FlipVertical();
                else if (rot == 3) s = s.Rotate180();
                else if (rot == 4) s = s.Rotate90Clockwise();
            }
            if (mode == 0) MaskToMesh(s, rd, f["m_PixelsToUnits"].AsFloat);
            return s.FlipVertical();
        }

        // a SpriteAtlas render data key (pair<GUID, int64>) against the sprite's m_RenderDataKey
        static bool SameKey(AssetTypeValueField a, AssetTypeValueField b)
        {
            if (ToLong(a["second"]) != ToLong(b["second"])) return false;
            for (int i = 0; i < 4; i++)
                if (Convert.ToUInt32(a["first"]["data[" + i + "]"].AsObject) != Convert.ToUInt32(b["first"]["data[" + i + "]"].AsObject)) return false;
            return true;
        }

        // makes the pixels outside the sprite's mesh (m_RD vertex positions + indices) transparent
        static void MaskToMesh(PixelImage s, AssetTypeValueField rd, float ppu)
        {
            List<float[]> pos = Positions(rd["m_VertexData"]);
            AssetTypeValueField subs = rd["m_SubMeshes"]["Array"];
            byte[] ib = BundleKit.Asset.Bytes(rd["m_IndexBuffer"]);
            if (pos == null || pos.Count == 0 || ib == null || subs.IsDummy) return;
            float minX = float.MaxValue, minY = float.MaxValue;
            foreach (float[] p in pos) { minX = Math.Min(minX, p[0]); minY = Math.Min(minY, p[1]); }
            var mask = new bool[s.Width * s.Height];
            foreach (AssetTypeValueField sm in subs.Children)
            {
                int first = (int)ToLong(sm["firstByte"]), count = (int)ToLong(sm["indexCount"]), baseV = (int)ToLong(sm["baseVertex"]);
                for (int i = 0; i + 2 < count; i += 3)
                {
                    var t = new float[6];
                    bool ok = true;
                    for (int k = 0; k < 3; k++)
                    {
                        int o = first + (i + k) * 2;
                        if (o + 2 > ib.Length) { ok = false; break; }
                        int vi = (ib[o] | (ib[o + 1] << 8)) + baseV;
                        if (vi < 0 || vi >= pos.Count) { ok = false; break; }
                        t[k * 2] = (pos[vi][0] - minX) * ppu;
                        t[k * 2 + 1] = (pos[vi][1] - minY) * ppu;
                    }
                    if (ok) Fill(mask, s.Width, s.Height, t);
                }
            }
            for (int i = 0; i < mask.Length; i++) if (!mask[i]) { s.Rgba[i * 4] = 0; s.Rgba[i * 4 + 1] = 0; s.Rgba[i * 4 + 2] = 0; s.Rgba[i * 4 + 3] = 0; }
        }

        static void Fill(bool[] mask, int w, int h, float[] t)
        {
            int x0 = Math.Max(0, (int)Math.Floor(Math.Min(t[0], Math.Min(t[2], t[4])))), x1 = Math.Min(w - 1, (int)Math.Ceiling(Math.Max(t[0], Math.Max(t[2], t[4]))));
            int y0 = Math.Max(0, (int)Math.Floor(Math.Min(t[1], Math.Min(t[3], t[5])))), y1 = Math.Min(h - 1, (int)Math.Ceiling(Math.Max(t[1], Math.Max(t[3], t[5]))));
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                {
                    float px = x + 0.5f, py = y + 0.5f;
                    float e0 = Edge(t[0], t[1], t[2], t[3], px, py), e1 = Edge(t[2], t[3], t[4], t[5], px, py), e2 = Edge(t[4], t[5], t[0], t[1], px, py);
                    const float tol = -0.75f;      // like PIL's polygon fill, the pixels touching an edge belong to it
                    bool allPos = e0 >= tol && e1 >= tol && e2 >= tol, allNeg = e0 <= -tol && e1 <= -tol && e2 <= -tol;
                    if (allPos || allNeg) mask[y * w + x] = true;
                }
        }

        // signed distance (times edge length) of p from the edge a->b
        static float Edge(float ax, float ay, float bx, float by, float px, float py)
        {
            float cross = (bx - ax) * (py - ay) - (by - ay) * (px - ax);
            float len = (float)Math.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay));
            return len < 1e-6f ? 0f : cross / len;
        }

        // vertex positions (channel 0) of a SpriteRenderData / Mesh VertexData; null when they are not plain floats
        static List<float[]> Positions(AssetTypeValueField vd)
        {
            if (vd.IsDummy) return null;
            int count = (int)ToLong(vd["m_VertexCount"]);
            var ch = vd["m_Channels"]["Array"].Children;
            byte[] data = BundleKit.Asset.Bytes(vd["m_DataSize"]);
            if (ch == null || ch.Count == 0 || data == null) return null;
            int stream = ch[0]["stream"].AsByte, offset = ch[0]["offset"].AsByte, format = ch[0]["format"].AsByte, dim = ch[0]["dimension"].AsByte & 0xF;
            if (format != 0 || dim < 2) return null;
            int stride = 0;
            foreach (AssetTypeValueField c in ch) if (c["stream"].AsByte == stream) stride += (c["dimension"].AsByte & 0xF) * FormatSize(c["format"].AsByte);
            int streamStart = 0;
            for (int s = 0; s < stream; s++)
            {
                int st = 0;
                foreach (AssetTypeValueField c in ch) if (c["stream"].AsByte == s) st += (c["dimension"].AsByte & 0xF) * FormatSize(c["format"].AsByte);
                streamStart += (count * st + 15) & ~15;
            }
            var res = new List<float[]>();
            for (int i = 0; i < count; i++)
            {
                int o = streamStart + i * stride + offset;
                if (o + dim * 4 > data.Length) return null;
                res.Add(new[] { BitConverter.ToSingle(data, o), BitConverter.ToSingle(data, o + 4), dim > 2 ? BitConverter.ToSingle(data, o + 8) : 0f });
            }
            return res;
        }

        static int FormatSize(int format) => format == 0 ? 4 : format == 1 ? 2 : format == 2 || format == 3 || format == 4 ? 1 : format == 5 || format == 6 || format == 7 || format == 8 ? 1 : 4;

        // ---- formats (UnityEngine.TextureFormat numbers of Unity 2018.4) ----

        /// <summary>Decodes the first mip level of pixel data into RGBA (storage order).</summary>
        public static PixelImage Decode(int fmt, int w, int h, byte[] d)
        {
            var img = new PixelImage(w, h);
            byte[] o = img.Rgba;
            switch (fmt)
            {
                case 1:  // Alpha8: UnityPy shows it as black with alpha
                    Need(d, w * h, fmt);
                    for (int i = 0; i < w * h; i++) { o[i * 4 + 3] = d[i]; }
                    break;
                case 2:  // ARGB4444 (16 bit little endian: A R G B)
                    Need(d, w * h * 2, fmt);
                    for (int i = 0; i < w * h; i++) { int v = d[i * 2] | (d[i * 2 + 1] << 8); o[i * 4] = N4(v >> 8); o[i * 4 + 1] = N4(v >> 4); o[i * 4 + 2] = N4(v); o[i * 4 + 3] = N4(v >> 12); }
                    break;
                case 3:  // RGB24
                    Need(d, w * h * 3, fmt);
                    for (int i = 0; i < w * h; i++) { o[i * 4] = d[i * 3]; o[i * 4 + 1] = d[i * 3 + 1]; o[i * 4 + 2] = d[i * 3 + 2]; o[i * 4 + 3] = 255; }
                    break;
                case 4:  // RGBA32
                    Need(d, w * h * 4, fmt);
                    Buffer.BlockCopy(d, 0, o, 0, w * h * 4);
                    break;
                case 5:  // ARGB32
                    Need(d, w * h * 4, fmt);
                    for (int i = 0; i < w * h; i++) { o[i * 4] = d[i * 4 + 1]; o[i * 4 + 1] = d[i * 4 + 2]; o[i * 4 + 2] = d[i * 4 + 3]; o[i * 4 + 3] = d[i * 4]; }
                    break;
                case 7:  // RGB565
                    Need(d, w * h * 2, fmt);
                    for (int i = 0; i < w * h; i++)
                    {
                        int v = d[i * 2] | (d[i * 2 + 1] << 8);
                        int r = (v >> 11) & 31, g = (v >> 5) & 63, b = v & 31;
                        o[i * 4] = (byte)((r << 3) | (r >> 2)); o[i * 4 + 1] = (byte)((g << 2) | (g >> 4)); o[i * 4 + 2] = (byte)((b << 3) | (b >> 2)); o[i * 4 + 3] = 255;
                    }
                    break;
                case 9:  // R16 (as UnityPy: red channel from the high byte)
                    Need(d, w * h * 2, fmt);
                    for (int i = 0; i < w * h; i++) { o[i * 4] = d[i * 2 + 1]; o[i * 4 + 3] = 255; }
                    break;
                case 13: // RGBA4444
                    Need(d, w * h * 2, fmt);
                    for (int i = 0; i < w * h; i++) { int v = d[i * 2] | (d[i * 2 + 1] << 8); o[i * 4] = N4(v >> 12); o[i * 4 + 1] = N4(v >> 8); o[i * 4 + 2] = N4(v >> 4); o[i * 4 + 3] = N4(v); }
                    break;
                case 14: // BGRA32
                    Need(d, w * h * 4, fmt);
                    for (int i = 0; i < w * h; i++) { o[i * 4] = d[i * 4 + 2]; o[i * 4 + 1] = d[i * 4 + 1]; o[i * 4 + 2] = d[i * 4]; o[i * 4 + 3] = d[i * 4 + 3]; }
                    break;
                case 63: // R8
                    Need(d, w * h, fmt);
                    for (int i = 0; i < w * h; i++) { o[i * 4] = d[i]; o[i * 4 + 3] = 255; }
                    break;
                case 10: Dxt(d, w, h, o, false); break;
                case 12: Dxt(d, w, h, o, true); break;
                case 34: case 45: Etc2(d, w, h, o, false); break;       // ETC1 blocks are valid ETC2 blocks
                case 47: Etc2(d, w, h, o, true); break;
                case 48: Astc.Decode(d, w, h, 4, 4, o); break;
                case 49: Astc.Decode(d, w, h, 5, 5, o); break;
                case 50: Astc.Decode(d, w, h, 6, 6, o); break;
                case 51: Astc.Decode(d, w, h, 8, 8, o); break;
                case 52: Astc.Decode(d, w, h, 10, 10, o); break;
                case 53: Astc.Decode(d, w, h, 12, 12, o); break;
                case 54: Astc.Decode(d, w, h, 4, 4, o); break;
                case 55: Astc.Decode(d, w, h, 5, 5, o); break;
                case 56: Astc.Decode(d, w, h, 6, 6, o); break;
                case 57: Astc.Decode(d, w, h, 8, 8, o); break;
                case 58: Astc.Decode(d, w, h, 10, 10, o); break;
                case 59: Astc.Decode(d, w, h, 12, 12, o); break;
                default: throw new NotSupportedException("texture format " + fmt + " is not supported");
            }
            return img;
        }

        static void Need(byte[] d, int n, int fmt)
        {
            if (d.Length < n) throw new InvalidOperationException("texture format " + fmt + ": " + d.Length + " bytes of pixels, need " + n);
        }

        static byte N4(int v) { v &= 15; return (byte)(v * 17); }

        // ---- DXT1 / DXT5 ----

        static void Dxt(byte[] d, int w, int h, byte[] o, bool dxt5)
        {
            int bx = (w + 3) / 4, by = (h + 3) / 4, bs = dxt5 ? 16 : 8;
            Need(d, bx * by * bs, dxt5 ? 12 : 10);
            var col = new int[16];
            var alpha = new int[16];
            for (int y = 0; y < by; y++)
                for (int x = 0; x < bx; x++)
                {
                    int p = (y * bx + x) * bs;
                    int cp = dxt5 ? p + 8 : p;
                    if (dxt5)
                    {
                        int a0 = d[p], a1 = d[p + 1];
                        var tab = new int[8];
                        tab[0] = a0; tab[1] = a1;
                        if (a0 > a1) for (int i = 1; i < 7; i++) tab[i + 1] = ((7 - i) * a0 + i * a1) / 7;
                        else { for (int i = 1; i < 5; i++) tab[i + 1] = ((5 - i) * a0 + i * a1) / 5; tab[6] = 0; tab[7] = 255; }
                        ulong bits = 0;
                        for (int i = 0; i < 6; i++) bits |= (ulong)d[p + 2 + i] << (8 * i);
                        for (int i = 0; i < 16; i++) alpha[i] = tab[(int)((bits >> (3 * i)) & 7)];
                    }
                    int c0 = d[cp] | (d[cp + 1] << 8), c1 = d[cp + 2] | (d[cp + 3] << 8);
                    int[] r = new int[4], g = new int[4], b = new int[4], a = { 255, 255, 255, 255 };
                    Rgb565(c0, out r[0], out g[0], out b[0]);
                    Rgb565(c1, out r[1], out g[1], out b[1]);
                    if (c0 > c1 || dxt5)
                    {
                        r[2] = (2 * r[0] + r[1]) / 3; g[2] = (2 * g[0] + g[1]) / 3; b[2] = (2 * b[0] + b[1]) / 3;
                        r[3] = (r[0] + 2 * r[1]) / 3; g[3] = (g[0] + 2 * g[1]) / 3; b[3] = (b[0] + 2 * b[1]) / 3;
                    }
                    else
                    {
                        r[2] = (r[0] + r[1]) / 2; g[2] = (g[0] + g[1]) / 2; b[2] = (b[0] + b[1]) / 2;
                        r[3] = g[3] = b[3] = 0; a[3] = 0;
                    }
                    uint idx = (uint)(d[cp + 4] | (d[cp + 5] << 8) | (d[cp + 6] << 16) | (d[cp + 7] << 24));
                    for (int i = 0; i < 16; i++)
                    {
                        int px = x * 4 + (i & 3), py = y * 4 + (i >> 2);
                        if (px >= w || py >= h) continue;
                        int c = (int)((idx >> (2 * i)) & 3);
                        int q = (py * w + px) * 4;
                        o[q] = (byte)r[c]; o[q + 1] = (byte)g[c]; o[q + 2] = (byte)b[c]; o[q + 3] = (byte)(dxt5 ? alpha[i] : a[c]);
                    }
                }
        }

        static void Rgb565(int v, out int r, out int g, out int b)
        {
            r = (v >> 11) & 31; g = (v >> 5) & 63; b = v & 31;
            r = (r << 3) | (r >> 2); g = (g << 2) | (g >> 4); b = (b << 3) | (b >> 2);
        }

        // ---- ETC1 / ETC2 ----

        static readonly int[][] EtcMod =
        {
            new[] { 2, 8, -2, -8 }, new[] { 5, 17, -5, -17 }, new[] { 9, 29, -9, -29 }, new[] { 13, 42, -13, -42 },
            new[] { 18, 60, -18, -60 }, new[] { 24, 80, -24, -80 }, new[] { 33, 106, -33, -106 }, new[] { 47, 183, -47, -183 },
        };
        static readonly int[] EtcDist = { 3, 6, 11, 16, 23, 32, 41, 64 };
        static readonly int[][] EacMod =
        {
            new[] { -3, -6, -9, -15, 2, 5, 8, 14 }, new[] { -3, -7, -10, -13, 2, 6, 9, 12 }, new[] { -2, -5, -8, -13, 1, 4, 7, 12 }, new[] { -2, -4, -6, -13, 1, 3, 5, 12 },
            new[] { -3, -6, -8, -12, 2, 5, 7, 11 }, new[] { -3, -7, -9, -11, 2, 6, 8, 10 }, new[] { -4, -7, -8, -11, 3, 6, 7, 10 }, new[] { -3, -5, -8, -11, 2, 4, 7, 10 },
            new[] { -2, -6, -8, -10, 1, 5, 7, 9 }, new[] { -2, -5, -8, -10, 1, 4, 7, 9 }, new[] { -2, -4, -8, -10, 1, 3, 7, 9 }, new[] { -2, -5, -7, -10, 1, 4, 6, 9 },
            new[] { -3, -4, -7, -10, 2, 3, 6, 9 }, new[] { -1, -2, -3, -10, 0, 1, 2, 9 }, new[] { -4, -6, -8, -9, 3, 5, 7, 8 }, new[] { -3, -5, -7, -9, 2, 4, 6, 8 },
        };

        static int Clamp255(int v) => v < 0 ? 0 : v > 255 ? 255 : v;
        static int Ext4(int v) => (v << 4) | v;
        static int Ext5(int v) => (v << 3) | (v >> 2);
        static int Ext6(int v) => (v << 2) | (v >> 4);
        static int Ext7(int v) => (v << 1) | (v >> 6);

        static void Etc2(byte[] d, int w, int h, byte[] o, bool alpha)
        {
            int bx = (w + 3) / 4, by = (h + 3) / 4, bs = alpha ? 16 : 8;
            Need(d, bx * by * bs, alpha ? 47 : 45);
            var px = new int[16 * 3];
            for (int y = 0; y < by; y++)
                for (int x = 0; x < bx; x++)
                {
                    int p = (y * bx + x) * bs;
                    int cp = alpha ? p + 8 : p;
                    EtcColorBlock(d, cp, px);
                    int[] al = null;
                    if (alpha) al = EacBlock(d, p);
                    for (int i = 0; i < 16; i++)
                    {
                        // pixel i = column i/4, row i%4
                        int ix = x * 4 + (i >> 2), iy = y * 4 + (i & 3);
                        if (ix >= w || iy >= h) continue;
                        int q = (iy * w + ix) * 4;
                        o[q] = (byte)px[i * 3]; o[q + 1] = (byte)px[i * 3 + 1]; o[q + 2] = (byte)px[i * 3 + 2];
                        o[q + 3] = (byte)(alpha ? al[i] : 255);
                    }
                }
        }

        static int[] EacBlock(byte[] d, int p)
        {
            int baseV = d[p], mul = d[p + 1] >> 4, table = d[p + 1] & 15;
            ulong bits = 0;
            for (int i = 0; i < 6; i++) bits = (bits << 8) | d[p + 2 + i];
            var res = new int[16];
            for (int i = 0; i < 16; i++)
            {
                int idx = (int)((bits >> (45 - 3 * i)) & 7);
                res[i] = Clamp255(baseV + EacMod[table][idx] * mul);
            }
            return res;
        }

        // decodes one 8-byte ETC1/ETC2 color block into px[16*3] (pixel i: column i/4, row i%4)
        static void EtcColorBlock(byte[] d, int p, int[] px)
        {
            int b0 = d[p], b1 = d[p + 1], b2 = d[p + 2], b3 = d[p + 3], b4 = d[p + 4], b5 = d[p + 5], b6 = d[p + 6], b7 = d[p + 7];
            uint hi = (uint)((b4 << 8) | b5), lo = (uint)((b6 << 8) | b7);
            bool diff = (b3 & 2) != 0, flip = (b3 & 1) != 0;
            int r1, g1, bl1, r2, g2, bl2;
            if (!diff)
            {
                r1 = (b0 >> 4) * 17; r2 = (b0 & 15) * 17; g1 = (b1 >> 4) * 17; g2 = (b1 & 15) * 17; bl1 = (b2 >> 4) * 17; bl2 = (b2 & 15) * 17;
            }
            else
            {
                int R = b0 >> 3, G = b1 >> 3, B = b2 >> 3;
                int dr = b0 & 7, dg = b1 & 7, db = b2 & 7;
                if (dr > 3) dr -= 8; if (dg > 3) dg -= 8; if (db > 3) db -= 8;
                int R2 = R + dr, G2 = G + dg, B2 = B + db;
                if (R2 < 0 || R2 > 31) { EtcT(b0, b1, b2, b3, hi, lo, px); return; }
                if (G2 < 0 || G2 > 31) { EtcH(b0, b1, b2, b3, hi, lo, px); return; }
                if (B2 < 0 || B2 > 31) { EtcPlanar(b0, b1, b2, b3, b4, b5, b6, b7, px); return; }
                r1 = Ext5(R); g1 = Ext5(G); bl1 = Ext5(B); r2 = Ext5(R2); g2 = Ext5(G2); bl2 = Ext5(B2);
            }
            int cw1 = (b3 >> 5) & 7, cw2 = (b3 >> 2) & 7;
            for (int i = 0; i < 16; i++)
            {
                int cx = i >> 2, cy = i & 3;
                bool second = flip ? cy >= 2 : cx >= 2;
                int idx = (int)((((hi >> i) & 1) << 1) | ((lo >> i) & 1));
                int m = EtcMod[second ? cw2 : cw1][idx];
                px[i * 3] = Clamp255((second ? r2 : r1) + m);
                px[i * 3 + 1] = Clamp255((second ? g2 : g1) + m);
                px[i * 3 + 2] = Clamp255((second ? bl2 : bl1) + m);
            }
        }

        static void EtcPaint(int[] c0, int[] c1, int[] c2, int[] c3, uint hi, uint lo, int[] px)
        {
            int[][] pal = { c0, c1, c2, c3 };
            for (int i = 0; i < 16; i++)
            {
                int idx = (int)((((hi >> i) & 1) << 1) | ((lo >> i) & 1));
                px[i * 3] = pal[idx][0]; px[i * 3 + 1] = pal[idx][1]; px[i * 3 + 2] = pal[idx][2];
            }
        }

        static int[] Add(int r, int g, int b, int d) => new[] { Clamp255(r + d), Clamp255(g + d), Clamp255(b + d) };

        static void EtcT(int b0, int b1, int b2, int b3, uint hi, uint lo, int[] px)
        {
            int r1 = Ext4(((b0 >> 3) & 3) << 2 | (b0 & 3)), g1 = Ext4(b1 >> 4), bl1 = Ext4(b1 & 15);
            int r2 = Ext4(b2 >> 4), g2 = Ext4(b2 & 15), bl2 = Ext4(b3 >> 4);
            int dist = EtcDist[(((b3 >> 2) & 3) << 1) | (b3 & 1)];
            EtcPaint(new[] { r1, g1, bl1 }, Add(r2, g2, bl2, dist), new[] { r2, g2, bl2 }, Add(r2, g2, bl2, -dist), hi, lo, px);
        }

        static void EtcH(int b0, int b1, int b2, int b3, uint hi, uint lo, int[] px)
        {
            int R1 = (b0 >> 3) & 15, G1 = ((b0 & 7) << 1) | ((b1 >> 4) & 1), B1 = (b1 & 8) | ((b1 & 3) << 1) | ((b2 >> 7) & 1);
            int R2 = (b2 >> 3) & 15, G2 = ((b2 & 7) << 1) | (b3 >> 7), B2 = (b3 >> 3) & 15;
            int v1 = (R1 << 8) | (G1 << 4) | B1, v2 = (R2 << 8) | (G2 << 4) | B2;
            int di = (b3 & 4) | ((b3 & 1) << 1) | (v1 >= v2 ? 1 : 0);
            int dist = EtcDist[di];
            int r1 = Ext4(R1), g1 = Ext4(G1), bl1 = Ext4(B1), r2 = Ext4(R2), g2 = Ext4(G2), bl2 = Ext4(B2);
            EtcPaint(Add(r1, g1, bl1, dist), Add(r1, g1, bl1, -dist), Add(r2, g2, bl2, dist), Add(r2, g2, bl2, -dist), hi, lo, px);
        }

        static void EtcPlanar(int b0, int b1, int b2, int b3, int b4, int b5, int b6, int b7, int[] px)
        {
            int RO = (b0 >> 1) & 0x3F, GO = ((b0 & 1) << 6) | ((b1 >> 1) & 0x3F), BO = ((b1 & 1) << 5) | (b2 & 0x18) | ((b2 & 3) << 1) | ((b3 >> 7) & 1);
            int RH = ((b3 & 0x7C) >> 1) | (b3 & 1), GH = b4 >> 1, BH = ((b4 & 1) << 5) | (b5 >> 3);
            int RV = ((b5 & 7) << 3) | (b6 >> 5), GV = ((b6 & 0x1F) << 2) | (b7 >> 6), BV = b7 & 0x3F;
            RO = Ext6(RO); GO = Ext7(GO); BO = Ext6(BO); RH = Ext6(RH); GH = Ext7(GH); BH = Ext6(BH); RV = Ext6(RV); GV = Ext7(GV); BV = Ext6(BV);
            for (int i = 0; i < 16; i++)
            {
                int x = i >> 2, y = i & 3;
                px[i * 3] = Clamp255((x * (RH - RO) + y * (RV - RO) + 4 * RO + 2) >> 2);
                px[i * 3 + 1] = Clamp255((x * (GH - GO) + y * (GV - GO) + 4 * GO + 2) >> 2);
                px[i * 3 + 2] = Clamp255((x * (BH - BO) + y * (BV - BO) + 4 * BO + 2) >> 2);
            }
        }

        // ---- ASTC (LDR) ----

        static class Astc
        {
            // quantization methods: 0..20 = 2,3,4,5,6,8,10,12,16,20,24,32,40,48,64,80,96,128,160,192,256 values
            static readonly int[] QBits = { 1, 0, 2, 0, 1, 3, 1, 2, 4, 2, 3, 5, 3, 4, 6, 4, 5, 7, 5, 6, 8 };
            static readonly int[] QTrit = { 0, 1, 0, 0, 1, 0, 0, 1, 0, 0, 1, 0, 0, 1, 0, 0, 1, 0, 0, 1, 0 };
            static readonly int[] QQuint = { 0, 0, 0, 1, 0, 0, 1, 0, 0, 1, 0, 0, 1, 0, 0, 1, 0, 0, 1, 0, 0 };

            // unquantized values: [method][value]; weights 0..64, colors 0..255
            static readonly int[][] WeightUnq = new int[12][];
            static readonly int[][] ColorUnq = new int[21][];

            // B patterns of the trit/quint unquantization (letters a=bit0, b=bit1, ...) and the multipliers C
            static readonly string[] CB = { null, null, null, null, "000000000", null, "000000000", "b000b0bb0", null, "b0000bb00", "cb000cbcb", null, "cb0000cbc", "dcb000dcb", null, "dcb0000dc", "edcb000ed", null, "edcb0000e", "fedcb000f", null };
            static readonly int[] CC = { 0, 0, 0, 0, 204, 0, 113, 93, 0, 54, 44, 0, 26, 22, 0, 13, 11, 0, 6, 5, 0 };
            static readonly string[] WB = { null, null, null, null, "0000000", null, "0000000", "b000b0b", null, "b0000b0", "cb000cb", null };
            static readonly int[] WC = { 0, 0, 0, 0, 50, 0, 28, 23, 0, 13, 11, 0 };

            static int Pattern(string pat, int v)
            {
                int r = 0;
                foreach (char c in pat) r = (r << 1) | (c == '0' ? 0 : (v >> (c - 'a')) & 1);
                return r;
            }

            static Astc()
            {
                for (int m = 0; m < 12; m++)
                {
                    int levels = new[] { 2, 3, 4, 5, 6, 8, 10, 12, 16, 20, 24, 32 }[m], n = QBits[m];
                    var t = new int[levels];
                    for (int v = 0; v < levels; v++)
                    {
                        int r;
                        if (n == 0) { t[v] = QTrit[m] != 0 ? v * 32 : v * 16; continue; }     // 3 / 5 levels: 0, 32, 64 / 0, 16, .., 64
                        if (QTrit[m] == 0 && QQuint[m] == 0)
                        {
                            // bits only: replicate to 6 bits
                            r = Replicate(v, n, 6);
                        }
                        else
                        {
                            int a = v & 1, D = v >> n;
                            int A = a != 0 ? 0x7F : 0;
                            int T = D * WC[m] + Pattern(WB[m], v);
                            T ^= A;
                            r = (A & 0x20) | (T >> 2);
                        }
                        if (r > 32) r++;
                        t[v] = r;
                    }
                    WeightUnq[m] = t;
                }
                for (int m = 0; m < 21; m++)
                {
                    int levels = new[] { 2, 3, 4, 5, 6, 8, 10, 12, 16, 20, 24, 32, 40, 48, 64, 80, 96, 128, 160, 192, 256 }[m], n = QBits[m];
                    var t = new int[levels];
                    for (int v = 0; v < levels; v++)
                    {
                        if (QTrit[m] == 0 && QQuint[m] == 0) t[v] = Replicate(v, n, 8);
                        else if (n == 0) t[v] = QTrit[m] != 0 ? v * 127 : v * 63;     // not used for colors (ranges below 6 levels are invalid)
                        else
                        {
                            int a = v & 1, D = v >> n;
                            int A = a != 0 ? 0x1FF : 0;
                            int T = D * CC[m] + Pattern(CB[m], v);
                            T ^= A;
                            t[v] = (A & 0x80) | (T >> 2);
                        }
                    }
                    ColorUnq[m] = t;
                }
            }

            static int Replicate(int v, int n, int to)
            {
                int r = 0;
                for (int pos = to - n; pos > -n; pos -= n) r |= pos >= 0 ? v << pos : v >> -pos;
                return r;
            }

            static int IseBits(int count, int m)
            {
                int bits = count * QBits[m];
                if (QTrit[m] != 0) bits += (8 * count + 4) / 5;
                if (QQuint[m] != 0) bits += (7 * count + 2) / 3;
                return bits;
            }

            // reads count values of quantization method m starting at bit pos of buf (little endian bit order)
            static void IseDecode(byte[] buf, int pos, int count, int m, int[] outv)
            {
                int n = QBits[m];
                if (QTrit[m] == 0 && QQuint[m] == 0)
                {
                    for (int i = 0; i < count; i++) { outv[i] = Bits(buf, pos, n); pos += n; }
                    return;
                }
                if (QTrit[m] != 0)
                {
                    int[] t = new int[5], mb = new int[5];
                    for (int blk = 0; blk * 5 < count; blk++)
                    {
                        int T = 0, tp = 0;
                        int[] tw = { 2, 2, 1, 2, 1 };
                        int vals = Math.Min(5, count - blk * 5);
                        for (int i = 0; i < vals; i++)
                        {
                            mb[i] = Bits(buf, pos, n); pos += n;
                            T |= Bits(buf, pos, tw[i]) << tp; pos += tw[i]; tp += tw[i];
                        }
                        DecodeTrits(T, t);
                        for (int i = 0; i < vals; i++) outv[blk * 5 + i] = (t[i] << n) | mb[i];
                    }
                }
                else
                {
                    int[] q = new int[3], mb = new int[3];
                    for (int blk = 0; blk * 3 < count; blk++)
                    {
                        int Q = 0, qp = 0;
                        int[] qw = { 3, 2, 2 };
                        int vals = Math.Min(3, count - blk * 3);
                        for (int i = 0; i < vals; i++)
                        {
                            mb[i] = Bits(buf, pos, n); pos += n;
                            Q |= Bits(buf, pos, qw[i]) << qp; pos += qw[i]; qp += qw[i];
                        }
                        DecodeQuints(Q, q);
                        for (int i = 0; i < vals; i++) outv[blk * 3 + i] = (q[i] << n) | mb[i];
                    }
                }
            }

            static void DecodeTrits(int T, int[] t)
            {
                int C;
                if (((T >> 2) & 7) == 7) { C = (((T >> 5) & 7) << 2) | (T & 3); t[4] = 2; t[3] = 2; }
                else
                {
                    C = T & 0x1F;
                    if (((T >> 5) & 3) == 3) { t[4] = 2; t[3] = (T >> 7) & 1; }
                    else { t[4] = (T >> 7) & 1; t[3] = (T >> 5) & 3; }
                }
                if ((C & 3) == 3) { t[2] = 2; t[1] = (C >> 4) & 1; int c3 = (C >> 3) & 1; t[0] = (c3 << 1) | (((C >> 2) & 1) & (c3 ^ 1)); }
                else if (((C >> 2) & 3) == 3) { t[2] = 2; t[1] = 2; t[0] = C & 3; }
                else { t[2] = (C >> 4) & 1; t[1] = (C >> 2) & 3; int c1 = (C >> 1) & 1; t[0] = (c1 << 1) | ((C & 1) & (c1 ^ 1)); }
            }

            static void DecodeQuints(int Q, int[] q)
            {
                if (((Q >> 1) & 3) == 3 && ((Q >> 5) & 3) == 0)
                {
                    int q0b = Q & 1;
                    q[2] = (q0b << 2) | ((((Q >> 4) & 1) & (q0b ^ 1)) << 1) | (((Q >> 3) & 1) & (q0b ^ 1));
                    q[1] = 4; q[0] = 4;
                }
                else
                {
                    int C;
                    if (((Q >> 1) & 3) == 3) { q[2] = 4; C = (((Q >> 3) & 3) << 3) | ((~(Q >> 5) & 3) << 1) | (Q & 1); }
                    else { q[2] = (Q >> 5) & 3; C = Q & 0x1F; }
                    if ((C & 7) == 5) { q[1] = 4; q[0] = (C >> 3) & 3; }
                    else { q[1] = (C >> 3) & 3; q[0] = C & 7; }
                }
            }

            static int Bits(byte[] b, int pos, int count)
            {
                int r = 0;
                for (int i = 0; i < count; i++)
                {
                    int p = pos + i;
                    if (p >= b.Length * 8) break;
                    r |= ((b[p >> 3] >> (p & 7)) & 1) << i;
                }
                return r;
            }

            static uint Hash52(uint p)
            {
                p ^= p >> 15; p *= 0xEEDE0891u;
                p ^= p >> 5; p += p << 16;
                p ^= p >> 7; p ^= p >> 3;
                p ^= p << 6; p ^= p >> 17;
                return p;
            }

            static int Partition(int seed, int x, int y, int count, bool small)
            {
                if (small) { x <<= 1; y <<= 1; }
                seed += (count - 1) * 1024;
                uint rnum = Hash52((uint)seed);
                int s1 = (int)(rnum & 0xF), s2 = (int)((rnum >> 4) & 0xF), s3 = (int)((rnum >> 8) & 0xF), s4 = (int)((rnum >> 12) & 0xF);
                int s5 = (int)((rnum >> 16) & 0xF), s6 = (int)((rnum >> 20) & 0xF), s7 = (int)((rnum >> 24) & 0xF), s8 = (int)((rnum >> 28) & 0xF);
                s1 *= s1; s2 *= s2; s3 *= s3; s4 *= s4; s5 *= s5; s6 *= s6; s7 *= s7; s8 *= s8;
                int sh1, sh2;
                if ((seed & 1) != 0) { sh1 = (seed & 2) != 0 ? 4 : 5; sh2 = count == 3 ? 6 : 5; }
                else { sh1 = count == 3 ? 6 : 5; sh2 = (seed & 2) != 0 ? 4 : 5; }
                s1 >>= sh1; s2 >>= sh2; s3 >>= sh1; s4 >>= sh2; s5 >>= sh1; s6 >>= sh2; s7 >>= sh1; s8 >>= sh2;
                int a = (s1 * x + s2 * y + (int)(rnum >> 14)) & 0x3F;
                int b = (s3 * x + s4 * y + (int)(rnum >> 10)) & 0x3F;
                int c = (s5 * x + s6 * y + (int)(rnum >> 6)) & 0x3F;
                int d = (s7 * x + s8 * y + (int)(rnum >> 2)) & 0x3F;
                if (count < 4) d = 0;
                if (count < 3) c = 0;
                if (a >= b && a >= c && a >= d) return 0;
                if (b >= c && b >= d) return 1;
                if (c >= d) return 2;
                return 3;
            }

            // block mode -> grid size, dual plane, weight quant method; false when reserved
            static bool BlockMode(int mode, out int wx, out int wy, out bool dual, out int wm)
            {
                wx = wy = 0; dual = false; wm = 0;
                int baseQ = (mode >> 4) & 1, H = (mode >> 9) & 1, D = (mode >> 10) & 1, A = (mode >> 5) & 3;
                if ((mode & 3) != 0)
                {
                    baseQ |= (mode & 3) << 1;
                    int B = (mode >> 7) & 3;
                    switch ((mode >> 2) & 3)
                    {
                        case 0: wx = B + 4; wy = A + 2; break;
                        case 1: wx = B + 8; wy = A + 2; break;
                        case 2: wx = A + 2; wy = B + 8; break;
                        default:
                            B &= 1;
                            if ((mode & 0x100) != 0) { wx = B + 2; wy = A + 2; }
                            else { wx = A + 2; wy = B + 6; }
                            break;
                    }
                }
                else
                {
                    baseQ |= ((mode >> 2) & 3) << 1;
                    if (((mode >> 2) & 3) == 0) return false;
                    int B = (mode >> 9) & 3;
                    switch ((mode >> 7) & 3)
                    {
                        case 0: wx = 12; wy = A + 2; break;
                        case 1: wx = A + 2; wy = 12; break;
                        case 2: wx = A + 6; wy = B + 6; D = 0; H = 0; break;
                        default:
                            if (((mode >> 5) & 3) == 0) { wx = 6; wy = 10; }
                            else if (((mode >> 5) & 3) == 1) { wx = 10; wy = 6; }
                            else return false;
                            break;
                    }
                }
                wm = (baseQ - 2) + 6 * H;
                dual = D != 0;
                return wm >= 0 && wm < 12;
            }

            static readonly byte[] Magenta = { 255, 0, 255, 255 };

            public static void Decode(byte[] data, int w, int h, int bw, int bh, byte[] outRgba)
            {
                int bxn = (w + bw - 1) / bw, byn = (h + bh - 1) / bh;
                if (data.Length < bxn * byn * 16) throw new InvalidOperationException("ASTC data too short: " + data.Length + " < " + bxn * byn * 16);
                var blk = new byte[16];
                var px = new byte[bw * bh * 4];
                for (int by = 0; by < byn; by++)
                    for (int bx = 0; bx < bxn; bx++)
                    {
                        Buffer.BlockCopy(data, (by * bxn + bx) * 16, blk, 0, 16);
                        DecodeBlock(blk, bw, bh, px);
                        for (int y = 0; y < bh; y++)
                        {
                            int oy = by * bh + y;
                            if (oy >= h) break;
                            for (int x = 0; x < bw; x++)
                            {
                                int ox = bx * bw + x;
                                if (ox >= w) break;
                                Buffer.BlockCopy(px, (y * bw + x) * 4, outRgba, (oy * w + ox) * 4, 4);
                            }
                        }
                    }
            }

            static void Fill(byte[] px, byte[] c)
            {
                for (int i = 0; i < px.Length; i += 4) { px[i] = c[0]; px[i + 1] = c[1]; px[i + 2] = c[2]; px[i + 3] = c[3]; }
            }

            static void DecodeBlock(byte[] blk, int bw, int bh, byte[] px)
            {
                int mode = Bits(blk, 0, 11);
                if ((mode & 0x1FF) == 0x1FC)
                {
                    if ((mode & 0x200) != 0) { Fill(px, Magenta); return; }                  // HDR void extent
                    var c = new byte[4];
                    for (int i = 0; i < 4; i++) { int v = Bits(blk, 64 + 16 * i, 16); c[i] = (byte)((v * 255 + 32767) / 65535); }
                    Fill(px, c);
                    return;
                }
                if (!BlockMode(mode, out int wx, out int wy, out bool dual, out int wm)) { Fill(px, Magenta); return; }
                int planes = dual ? 2 : 1;
                int wcount = wx * wy * planes;
                int wbits = IseBits(wcount, wm);
                if (wcount > 64 || wbits < 24 || wbits > 96) { Fill(px, Magenta); return; }
                int parts = Bits(blk, 11, 2) + 1;
                if (dual && parts == 4) { Fill(px, Magenta); return; }

                int belowWeights = 128 - wbits;
                int pos, partSeed = 0;
                var cem = new int[4];
                if (parts == 1) { cem[0] = Bits(blk, 13, 4); pos = 17; }
                else
                {
                    partSeed = Bits(blk, 13, 10);
                    int high = 3 * parts - 4;
                    belowWeights -= high;
                    int enc = Bits(blk, 23, 6) | (Bits(blk, belowWeights, high) << 6);
                    int cls = enc & 3;
                    if (cls == 0) { for (int i = 0; i < parts; i++) cem[i] = (enc >> 2) & 0xF; belowWeights += high; }
                    else
                    {
                        int bp = 2;
                        cls--;
                        for (int i = 0; i < parts; i++) { cem[i] = (((enc >> bp) & 1) + cls) << 2; bp++; }
                        for (int i = 0; i < parts; i++) { cem[i] |= (enc >> bp) & 3; bp += 2; }
                    }
                    pos = 29;
                }
                int ccs = 0;
                if (dual) { belowWeights -= 2; ccs = Bits(blk, belowWeights, 2); }

                int ncolors = 0;
                for (int i = 0; i < parts; i++) ncolors += ((cem[i] >> 2) + 1) * 2;
                if (ncolors > 18) { Fill(px, Magenta); return; }
                int avail = belowWeights - pos;
                int cm = -1;
                for (int m = 20; m >= 0; m--) if (IseBits(ncolors, m) <= avail) { cm = m; break; }
                if (cm < 4) { Fill(px, Magenta); return; }

                var cv = new int[18];
                IseDecode(blk, pos, ncolors, cm, cv);
                int[] unq = ColorUnq[cm];
                for (int i = 0; i < ncolors; i++) cv[i] = unq[cv[i]];

                // weights: stored reversed from the end of the block
                var rev = new byte[16];
                for (int i = 0; i < 128; i++) if (((blk[(127 - i) >> 3] >> ((127 - i) & 7)) & 1) != 0) rev[i >> 3] |= (byte)(1 << (i & 7));
                var wv = new int[64 + 8];
                IseDecode(rev, 0, wcount, wm, wv);
                int[] wu = WeightUnq[wm];
                var w1 = new int[wx * wy];
                var w2 = new int[wx * wy];
                for (int i = 0; i < wx * wy; i++)
                {
                    if (dual) { w1[i] = wu[wv[2 * i]]; w2[i] = wu[wv[2 * i + 1]]; }
                    else w1[i] = wu[wv[i]];
                }

                // endpoints per partition
                var e0 = new int[4][]; var e1 = new int[4][];
                int ci = 0;
                for (int i = 0; i < parts; i++)
                {
                    int n = ((cem[i] >> 2) + 1) * 2;
                    var v = new int[8];
                    Array.Copy(cv, ci, v, 0, n);
                    ci += n;
                    if (!Endpoints(cem[i], v, out e0[i], out e1[i])) { Fill(px, Magenta); return; }
                }

                int ds = bw > 1 ? (1024 + bw / 2) / (bw - 1) : 0, dt = bh > 1 ? (1024 + bh / 2) / (bh - 1) : 0;
                bool small = bw * bh < 31;
                for (int y = 0; y < bh; y++)
                    for (int x = 0; x < bw; x++)
                    {
                        int gs = ((ds * x) * (wx - 1) + 32) >> 6, gt = ((dt * y) * (wy - 1) + 32) >> 6;
                        int js = gs >> 4, fs = gs & 15, jt = gt >> 4, ft = gt & 15;
                        int v0 = js + jt * wx;
                        int ww11 = (fs * ft + 8) >> 4, ww10 = ft - ww11, ww01 = fs - ww11, ww00 = 16 - fs - ft + ww11;
                        int i00 = Math.Min(v0, wx * wy - 1), i01 = Math.Min(v0 + 1, wx * wy - 1), i10 = Math.Min(v0 + wx, wx * wy - 1), i11 = Math.Min(v0 + wx + 1, wx * wy - 1);
                        int wA = (w1[i00] * ww00 + w1[i01] * ww01 + w1[i10] * ww10 + w1[i11] * ww11 + 8) >> 4;
                        int wB = wA;
                        if (dual) wB = (w2[i00] * ww00 + w2[i01] * ww01 + w2[i10] * ww10 + w2[i11] * ww11 + 8) >> 4;
                        int part = parts == 1 ? 0 : Partition(partSeed, x, y, parts, small);
                        int q = (y * bw + x) * 4;
                        for (int c = 0; c < 4; c++)
                        {
                            int wt = dual && c == ccs ? wB : wA;
                            int a = e0[part][c], b = e1[part][c];
                            px[q + c] = (byte)Lerp(a, b, wt);
                        }
                    }
            }

            // endpoint colors are 8-bit; the interpolation runs on their 16-bit expansion (c * 257), the top 8 bits are kept
            // (what astcenc's unorm8 decode gives, the reference of UnityPy)
            static int Lerp(int a, int b, int w)
            {
                return (((a * 257) * (64 - w) + (b * 257) * w + 32) >> 6) >> 8;
            }

            static int Clamp(int v) => v < 0 ? 0 : v > 255 ? 255 : v;

            static void BlueContract(ref int r, ref int g, ref int b) { r = (r + b) >> 1; g = (g + b) >> 1; }

            static void TransferSigned(ref int a, ref int b)
            {
                b = (b >> 1) | (a & 0x80);
                a = (a >> 1) & 0x3F;
                if ((a & 0x20) != 0) a -= 0x40;
            }

            static bool Endpoints(int cem, int[] v, out int[] e0, out int[] e1)
            {
                e0 = new int[4]; e1 = new int[4];
                switch (cem)
                {
                    case 0:
                        e0 = new[] { v[0], v[0], v[0], 255 }; e1 = new[] { v[1], v[1], v[1], 255 };
                        return true;
                    case 1:
                        {
                            int l0 = (v[0] >> 2) | (v[1] & 0xC0), l1 = Math.Min(255, l0 + (v[1] & 0x3F));
                            e0 = new[] { l0, l0, l0, 255 }; e1 = new[] { l1, l1, l1, 255 };
                            return true;
                        }
                    case 4:
                        e0 = new[] { v[0], v[0], v[0], v[2] }; e1 = new[] { v[1], v[1], v[1], v[3] };
                        return true;
                    case 5:
                        {
                            int a0 = v[0], a1 = v[1], a2 = v[2], a3 = v[3];
                            TransferSigned(ref a1, ref a0); TransferSigned(ref a3, ref a2);
                            e0 = new[] { a0, a0, a0, a2 };
                            e1 = new[] { Clamp(a0 + a1), Clamp(a0 + a1), Clamp(a0 + a1), Clamp(a2 + a3) };
                            e0[0] = Clamp(e0[0]); e0[1] = e0[0]; e0[2] = e0[0]; e0[3] = Clamp(e0[3]);
                            return true;
                        }
                    case 6:
                        e0 = new[] { (v[0] * v[3]) >> 8, (v[1] * v[3]) >> 8, (v[2] * v[3]) >> 8, 255 }; e1 = new[] { v[0], v[1], v[2], 255 };
                        return true;
                    case 8:
                    case 12:
                        {
                            int a = cem == 12 ? v[6] : 255, a2 = cem == 12 ? v[7] : 255;
                            if (v[1] + v[3] + v[5] >= v[0] + v[2] + v[4])
                            {
                                e0 = new[] { v[0], v[2], v[4], a }; e1 = new[] { v[1], v[3], v[5], a2 };
                            }
                            else
                            {
                                int r0 = v[1], g0 = v[3], b0 = v[5], r1 = v[0], g1 = v[2], b1 = v[4];
                                BlueContract(ref r0, ref g0, ref b0); BlueContract(ref r1, ref g1, ref b1);
                                e0 = new[] { r0, g0, b0, a2 }; e1 = new[] { r1, g1, b1, a };
                            }
                            return true;
                        }
                    case 9:
                    case 13:
                        {
                            int r0 = v[0], r1 = v[1], g0 = v[2], g1 = v[3], b0 = v[4], b1 = v[5];
                            int a0 = 255, a1 = 0;
                            if (cem == 13) { a0 = v[6]; a1 = v[7]; TransferSigned(ref a1, ref a0); }
                            TransferSigned(ref r1, ref r0); TransferSigned(ref g1, ref g0); TransferSigned(ref b1, ref b0);
                            int er0 = r0, eg0 = g0, eb0 = b0, ea0 = a0, er1 = r0 + r1, eg1 = g0 + g1, eb1 = b0 + b1, ea1 = cem == 13 ? a0 + a1 : 255;
                            if (r1 + g1 + b1 < 0)
                            {
                                BlueContract(ref er0, ref eg0, ref eb0); BlueContract(ref er1, ref eg1, ref eb1);
                                int t;
                                t = er0; er0 = er1; er1 = t; t = eg0; eg0 = eg1; eg1 = t; t = eb0; eb0 = eb1; eb1 = t; t = ea0; ea0 = ea1; ea1 = t;
                            }
                            e0 = new[] { Clamp(er0), Clamp(eg0), Clamp(eb0), Clamp(ea0) }; e1 = new[] { Clamp(er1), Clamp(eg1), Clamp(eb1), Clamp(ea1) };
                            return true;
                        }
                    case 10:
                        e0 = new[] { (v[0] * v[3]) >> 8, (v[1] * v[3]) >> 8, (v[2] * v[3]) >> 8, v[4] }; e1 = new[] { v[0], v[1], v[2], v[5] };
                        return true;
                    default:
                        return false;           // HDR endpoint modes (2, 3, 7, 11, 14, 15)
                }
            }
        }
    }
}
