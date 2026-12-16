// Recover entries from a truncated zip by walking local file headers. (Port of tools/salvage_truncated_zip.py.)
// Unity -batchmode -nographics -quit -projectPath native -executeMethod Revival.Pipeline.TruncatedZip.Run -zip <file> -out <dir> -logFile -
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using UnityEditor;

namespace Revival.Pipeline
{
    public static class TruncatedZip
    {
        [MenuItem("Revival/Pipeline/Salvage truncated zip (-zip, -out)")]
        public static void Run()
        {
            string zip = Pipe.Arg("zip"), outDir = Pipe.Arg("out");
            if (zip == null || outDir == null) Pipe.Fail("usage: -zip <file> -out <dir>");
            Salvage(Path.GetFullPath(zip), Path.GetFullPath(outDir));
        }

        /// <summary>Writes every complete entry of the zip into outDir; returns how many files were recovered.</summary>
        public static int Salvage(string zipPath, string outDir)
        {
            byte[] data = File.ReadAllBytes(zipPath);
            int pos = 0, ok = 0;
            var bad = new List<KeyValuePair<string, uint>>();
            while (true)
            {
                int i = IndexOfLocalHeader(data, pos);
                if (i < 0) break;
                if (i + 30 > data.Length) break; // header itself cut off (Python: struct.error)
                int flag = U16(data, i + 6), method = U16(data, i + 8);
                uint csize = U32(data, i + 18), usize = U32(data, i + 22);
                int nlen = U16(data, i + 26), xlen = U16(data, i + 28);
                int nameEnd = Math.Min(i + 30 + nlen, data.Length);
                string name = Encoding.UTF8.GetString(data, i + 30, nameEnd - (i + 30));
                long startL = (long)i + 30 + nlen + xlen;
                bool complete;
                byte[] raw = new byte[0];
                long end;
                if ((flag & 0x08) != 0 && csize == 0)
                {
                    // sizes in data descriptor: inflate until stream end
                    if (startL > data.Length) { complete = false; end = data.Length; }
                    else
                    {
                        int start = (int)startL;
                        raw = Inflate(data, start, data.Length - start, out bool error);
                        if (error) { raw = new byte[0]; complete = false; end = start + 1; }
                        else
                        {
                            // the stream's end is where the data descriptor (crc, compressed size, size) matches the result
                            int d = FindDescriptor(data, start, Crc32(raw), raw.Length);
                            complete = d >= 0;
                            end = complete ? d + 12 : data.Length;
                        }
                    }
                }
                else
                {
                    end = startL + csize;
                    complete = end <= data.Length;
                    if (complete)
                    {
                        try
                        {
                            if (method == 0)
                            {
                                raw = new byte[csize];
                                Buffer.BlockCopy(data, (int)startL, raw, 0, (int)csize);
                            }
                            else
                            {
                                raw = Inflate(data, (int)startL, (int)csize, out bool error);
                                if (error) { complete = false; raw = new byte[0]; }
                            }
                        }
                        catch (Exception) { complete = false; raw = new byte[0]; }
                    }
                }
                if (complete && !name.EndsWith("/"))
                {
                    string p = Path.Combine(outDir, name.Replace("..", "_").TrimStart('/', '\\'));
                    Directory.CreateDirectory(Path.GetDirectoryName(p) ?? outDir);
                    File.WriteAllBytes(p, raw);
                    ok++;
                }
                else if (!complete)
                {
                    bad.Add(new KeyValuePair<string, uint>(name, usize));
                }
                pos = (int)Math.Max(Math.Min(end, int.MaxValue), i + 4);
            }
            Pipe.Log("recovered " + ok + " files");
            foreach (var b in bad) Pipe.Log("INCOMPLETE: " + b.Key + " (" + b.Value + " bytes)");
            return ok;
        }

        static int U16(byte[] d, int o) => d[o] | (d[o + 1] << 8);
        static uint U32(byte[] d, int o) => (uint)(d[o] | (d[o + 1] << 8) | (d[o + 2] << 16) | (d[o + 3] << 24));

        static int IndexOfLocalHeader(byte[] d, int from)
        {
            for (int i = from; i + 4 <= d.Length; i++)
                if (d[i] == 0x50 && d[i + 1] == 0x4B && d[i + 2] == 0x03 && d[i + 3] == 0x04) return i;
            return -1;
        }

        /// <summary>Raw-inflates data[start, start+len). error = the stream is corrupt (zlib.error in the Python).</summary>
        static byte[] Inflate(byte[] data, int start, int len, out bool error)
        {
            error = false;
            try
            {
                using (var ms = new MemoryStream(data, start, len))
                using (var ds = new DeflateStream(ms, CompressionMode.Decompress))
                using (var o = new MemoryStream())
                {
                    ds.CopyTo(o);
                    return o.ToArray();
                }
            }
            catch (Exception) { error = true; return new byte[0]; }
        }

        /// <summary>Position of the data descriptor "crc, csize, usize" that follows a deflate stream starting at start, or -1.</summary>
        static int FindDescriptor(byte[] d, int start, uint crc, int usize)
        {
            for (int p = start; p + 12 <= d.Length; p++)
            {
                if (U32(d, p + 8) != (uint)usize) continue;
                if (U32(d, p + 4) != (uint)(p - start)) continue;
                if (U32(d, p) != crc) continue;
                return p;
            }
            return -1;
        }

        static uint[] _crcTable;

        static uint Crc32(byte[] data)
        {
            if (_crcTable == null)
            {
                var t = new uint[256];
                for (uint n = 0; n < 256; n++)
                {
                    uint c = n;
                    for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                    t[n] = c;
                }
                _crcTable = t;
            }
            uint crc = 0xFFFFFFFFu;
            foreach (byte b in data) crc = _crcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
            return crc ^ 0xFFFFFFFFu;
        }
    }
}
