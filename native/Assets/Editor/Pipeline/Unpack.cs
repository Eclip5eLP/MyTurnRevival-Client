// Rebuild every derived folder of the repo from the sources it keeps, so a fresh clone gets back to the same state.
// (Port of tools/rebuild.py.)
//
// Sources:
//   build/original/                   the game APKs (global 2.1, truncated 2020, CN 1.6, CN 2.1; Apks.Fetch downloads the first and last)
//   assets/*.zip, assets/*.pdf        community downloads (build/extracted/community/README.md says where each came from)
//   discord_export/bulk-export.zip    the #ingame-materials Discord export
// Derived (not in git, made here):
//   build/raw/apk_2.1_unpacked, build/raw/apk_cn_2.1_unpacked, build/raw/apk_cn_1.6_unpacked   the APKs unzipped
//   build/raw/apk_2020_salvaged                                                   complete entries of the truncated 2020 APK
//   build/extracted/2.1, build/extracted/2020, build/extracted/cn_2.1, build/extracted/cn_1.6       assets dumped from those bundles (DumpAssets)
//   build/extracted/community/<folder>                                            the community zips unpacked
//   discord_export/ingame_materials_unpacked                                      the Discord export unpacked
//
// Unity -batchmode -nographics -quit -projectPath native -executeMethod Revival.Pipeline.Unpack.Run [-raw] [-extracted] [-community] [-discord] [-root DIR] -logFile -
// No stage flag = all stages. -root DIR writes the derived folders under DIR instead of the repo (sources are still read from the repo).
// Revival.Pipeline.Unpack.Verify -verify DIR compares DIR (a rebuild) with this checkout, file by file.
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;

namespace Revival.Pipeline
{
    public static class Unpack
    {
        static readonly string[][] ApkMap =
        {
            new[] { "build/raw/apk_2.1_unpacked", "build/original/MyTurn_2.1_com.zxhd.projectc2_APKPure.apk" },
            new[] { "build/raw/apk_cn_2.1_unpacked", "build/original/NiZhuanHuiHe_CN_2.1_29917.apk" },
            new[] { "build/raw/apk_cn_1.6_unpacked", "build/original/NiZhuanHuiHe_CN_1.6_oppojia_487652.apk" },
        };
        const string Truncated2020 = "build/original/MyTurn_2020-02_feiyu_oversea_350015_TRUNCATED-121of249MB.apk";
        const string HotRes = "assets/Assetbundles/Android/assets/hotres";

        // build/extracted/<ver>/<tag>/<Type>/<name>: which bundles were dumped (DumpAssets; a file's tag is its name)
        static readonly (string outDir, string[] files)[] Dumps =
        {
            ("build/extracted/2.1", new[]
            {
                "build/raw/apk_2.1_unpacked/" + HotRes + "/cfg.bundle",
                "build/raw/apk_2.1_unpacked/" + HotRes + "/ui/ui_maincommon.bundle",
                "build/raw/apk_2.1_unpacked/" + HotRes + "/fmod/master.bundle",
                "build/raw/apk_2.1_unpacked/" + HotRes + "/fmod/master.strings.bundle",
                "build/raw/apk_2.1_unpacked/assets/bin/Data/data.unity3d",
            }),
            ("build/extracted/cn_2.1", new[] { "build/raw/apk_cn_2.1_unpacked/" + HotRes + "/cfg.bundle" }),
            ("build/extracted/cn_1.6", new[] { "build/raw/apk_cn_1.6_unpacked/" + HotRes + "/cfg.bundle" }),
        };
        // a whole tree: tags keep the relative path
        static readonly (string outDir, string tree)[] DumpDirs =
        {
            ("build/extracted/2020", "build/raw/apk_2020_salvaged/" + HotRes),
        };
        static readonly string[][] Community =
        {
            new[] { "assets/MyTurnAudioClip.zip", "audioclip_mediafire" },
            new[] { "assets/Pics of MyTurn-20261125T203620Z-1-001.zip", "pics_gdrive" },
            new[] { "assets/MyTurnVideoClip.zip", "videoclip_mediafire" },
            new[] { "assets/Simply Illustrations.zip", "illustrations_gdrive" },
            new[] { "assets/Banner Background.zip", "banner_background_gdrive" },
            new[] { "assets/Portrait.zip", "portrait_discord" },
            new[] { "assets/(New 1).zip", "new1_h038_discord" },
            new[] { "assets/Material-20261125T210609Z-1-001.zip", "material_bitly_gdrive" },
        };
        static readonly string[][] CommunityFiles =
        {
            new[] { "assets/V2.0_.pdf", "build/extracted/community/V2.0_.pdf" },
        };
        static readonly string[] Discord = { "discord_export/bulk-export.zip", "discord_export/ingame_materials_unpacked" };
        static readonly string[] StageNames = { "raw", "extracted", "community", "discord" };

        static string Repo => Pipe.Root;
        static string In(string rel) => Path.Combine(Repo, rel);
        static string At(string root, string rel) => Path.Combine(root, rel);

        // ---- entry points ----

        [MenuItem("Revival/Pipeline/Unpack original APKs and dump assets (all stages)")]
        public static void Run()
        {
            string root = Pipe.Arg("root");
            root = root == null ? Repo : Path.GetFullPath(root);
            var stages = StageNames.Where(Pipe.Flag).ToList();
            if (stages.Count == 0) stages = StageNames.ToList();
            foreach (string s in stages)
            {
                switch (s)
                {
                    case "raw": StageRaw(root); break;
                    case "extracted": StageExtracted(root); break;
                    case "community": StageCommunity(root); break;
                    case "discord": StageDiscord(root); break;
                }
            }
            Pipe.Log("done");
        }

        [MenuItem("Revival/Pipeline/Unpack original APKs (raw only)")]
        public static void RunRaw() => StageRaw(Repo);

        [MenuItem("Revival/Pipeline/Dump assets of the unpacked APKs (extracted only)")]
        public static void RunExtracted() => StageExtracted(Repo);

        /// <summary>-verify DIR: compares DIR (a rebuild) with this checkout, file by file; fails when anything differs.</summary>
        public static void Verify()
        {
            string other = Pipe.Arg("verify");
            if (other == null) Pipe.Fail("usage: -verify DIR");
            if (VerifyDir(Path.GetFullPath(other)) != 0) Pipe.Fail("the rebuild differs from this checkout");
        }

        // ---- unzip ----

        /// <summary>Unzips src into dst. Names not marked UTF-8 (zip tools wrote the local code page) are read as UTF-8 when valid, else as cp437.</summary>
        public static void Unzip(string src, string dst)
        {
            string full = Path.GetFullPath(dst);
            string prefix = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            using (var z = ZipFile.OpenRead(src))
            {
                var names = RawNames(src, z.Entries.Count);
                int idx = 0;
                foreach (ZipArchiveEntry e in z.Entries)
                {
                    string name = names != null ? names[idx] : e.FullName;
                    idx++;
                    string target = Path.GetFullPath(Path.Combine(full, name));
                    if (!target.StartsWith(prefix, StringComparison.Ordinal) && target != full)
                        Pipe.Fail(src + ": unsafe path " + name);
                    if (name.EndsWith("/"))
                    {
                        Directory.CreateDirectory(target);
                        continue;
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    using (var s = e.Open())
                    using (var o = new FileStream(target, FileMode.Create, FileAccess.Write))
                        s.CopyTo(o);
                }
            }
        }

        /// <summary>The entry names exactly as Python's zipfile + rebuild.py decode them (needs the central directory's flags); null = use the library's names.</summary>
        static string[] RawNames(string zip, int expected)
        {
            try
            {
                using (var f = File.OpenRead(zip))
                using (var r = new BinaryReader(f))
                {
                    long tail = Math.Min(f.Length, 65536 + 22);
                    f.Seek(f.Length - tail, SeekOrigin.Begin);
                    byte[] t = r.ReadBytes((int)tail);
                    int eocd = -1;
                    for (int i = t.Length - 22; i >= 0; i--)
                        if (t[i] == 0x50 && t[i + 1] == 0x4B && t[i + 2] == 5 && t[i + 3] == 6) { eocd = i; break; }
                    if (eocd < 0) return null;
                    uint count = BitConverter.ToUInt16(t, eocd + 10);
                    uint cdSize = BitConverter.ToUInt32(t, eocd + 12), cdOff = BitConverter.ToUInt32(t, eocd + 16);
                    if (count == 0xFFFF || cdOff == 0xFFFFFFFFu || cdSize == 0xFFFFFFFFu) return null; // zip64: fall back
                    f.Seek(cdOff, SeekOrigin.Begin);
                    byte[] cd = r.ReadBytes((int)cdSize);
                    var names = new List<string>();
                    int p = 0;
                    var strict = new UTF8Encoding(false, true);
                    while (p + 46 <= cd.Length && BitConverter.ToUInt32(cd, p) == 0x02014b50)
                    {
                        int flags = BitConverter.ToUInt16(cd, p + 8);
                        int nlen = BitConverter.ToUInt16(cd, p + 28), xlen = BitConverter.ToUInt16(cd, p + 30), clen = BitConverter.ToUInt16(cd, p + 32);
                        if (p + 46 + nlen > cd.Length) return null;
                        string name;
                        if ((flags & 0x800) != 0) name = Encoding.UTF8.GetString(cd, p + 46, nlen);
                        else
                        {
                            try { name = strict.GetString(cd, p + 46, nlen); }
                            catch (ArgumentException) { name = Cp437(cd, p + 46, nlen); }
                        }
                        names.Add(name);
                        p += 46 + nlen + xlen + clen;
                    }
                    return names.Count == expected ? names.ToArray() : null;
                }
            }
            catch (Exception) { return null; }
        }

        static string Cp437(byte[] b, int off, int len)
        {
            try { return Encoding.GetEncoding(437).GetString(b, off, len); }
            catch (Exception) { return Encoding.GetEncoding("iso-8859-1").GetString(b, off, len); }
        }

        // ---- stages ----

        static void StageRaw(string root)
        {
            foreach (string[] a in ApkMap)
            {
                string dst = a[0], apk = a[1];
                if (!File.Exists(In(apk)))
                {
                    Pipe.Log(dst + ": " + apk + " not present, skipped");
                    continue;
                }
                Pipe.Log(dst + " <- " + apk);
                Unzip(In(apk), At(root, dst));
            }
            if (!File.Exists(In(Truncated2020)))
            {
                Pipe.Log("build/raw/apk_2020_salvaged: " + Truncated2020 + " not present, skipped");
                return;
            }
            Pipe.Log("build/raw/apk_2020_salvaged <- " + Truncated2020);
            TruncatedZip.Salvage(In(Truncated2020), At(root, "build/raw/apk_2020_salvaged"));
        }

        static void StageExtracted(string root)
        {
            foreach (var (outDir, allFiles) in Dumps)
            {
                string[] files = allFiles.Where(f => File.Exists(At(root, f))).ToArray();
                if (files.Length == 0)
                {
                    Pipe.Log(outDir + ": no source bundles (APK not present), skipped");
                    continue;
                }
                Pipe.Log(outDir + " <- " + files.Length + " bundles");
                DumpAssets.Run(At(root, outDir), files.Select(f => At(root, f)).ToList());
            }
            foreach (var (outDir, tree) in DumpDirs)
            {
                if (!Directory.Exists(At(root, tree)))
                {
                    Pipe.Log(outDir + ": " + tree + " not present, skipped");
                    continue;
                }
                Pipe.Log(outDir + " <- " + tree);
                DumpAssets.Run(At(root, outDir), new List<string> { At(root, tree) });
            }
        }

        static void StageCommunity(string root)
        {
            foreach (string[] c in Community)
            {
                if (!File.Exists(In(c[0]))) continue;
                Pipe.Log("build/extracted/community/" + c[1] + " <- " + c[0]);
                Unzip(In(c[0]), At(root, "build/extracted/community/" + c[1]));
            }
            foreach (string[] c in CommunityFiles)
            {
                if (!File.Exists(In(c[0]))) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(At(root, c[1])));
                File.Copy(In(c[0]), At(root, c[1]), true);
            }
        }

        static void StageDiscord(string root)
        {
            if (!File.Exists(In(Discord[0]))) return;
            Pipe.Log(Discord[1] + " <- " + Discord[0]);
            Unzip(In(Discord[0]), At(root, Discord[1]));
        }

        // ---- verify ----

        static IEnumerable<string> Derived()
        {
            yield return "build/raw";
            yield return "build/extracted/2.1";
            yield return "build/extracted/2020";
            yield return "build/extracted/cn_2.1";
            yield return "build/extracted/cn_1.6";
            foreach (string[] c in Community) yield return "build/extracted/community/" + c[1];
            yield return "build/extracted/community/V2.0_.pdf";
            yield return Discord[1];
        }

        static IEnumerable<string> FilesUnder(string baseDir, string rel)
        {
            string top = Path.Combine(baseDir, rel);
            if (File.Exists(top)) { yield return rel; yield break; }
            if (!Directory.Exists(top)) yield break;
            foreach (string f in Directory.EnumerateFiles(top, "*", SearchOption.AllDirectories))
                yield return f.Substring(baseDir.Length).TrimStart('\\', '/').Replace('\\', '/');
        }

        static string Sha(string path)
        {
            using (var h = SHA256.Create())
            using (var f = File.OpenRead(path))
                return BitConverter.ToString(h.ComputeHash(f));
        }

        /// <summary>Every file of the derived folders, here and in other: same names, same bytes. Returns the number of folders that differ.</summary>
        static int VerifyDir(string other)
        {
            int bad = 0;
            foreach (string rel in Derived())
            {
                var a = new SortedSet<string>(FilesUnder(Repo, rel), StringComparer.Ordinal);
                var b = new SortedSet<string>(FilesUnder(other, rel), StringComparer.Ordinal);
                var onlyA = a.Except(b).ToList();
                var onlyB = b.Except(a).ToList();
                var diff = a.Intersect(b).Where(f => new FileInfo(Path.Combine(Repo, f)).Length != new FileInfo(Path.Combine(other, f)).Length
                                                      || Sha(Path.Combine(Repo, f)) != Sha(Path.Combine(other, f))).ToList();
                bool ok = onlyA.Count == 0 && onlyB.Count == 0 && diff.Count == 0;
                if (!ok) bad++;
                Pipe.Log((ok ? "ok   " : "DIFF ") + rel + ": " + a.Count + " files here, " + b.Count + " rebuilt; missing " + onlyA.Count
                         + ", extra " + onlyB.Count + ", different " + diff.Count);
                foreach (var (label, items) in new[] { ("missing", onlyA), ("extra", onlyB), ("different", diff) })
                    foreach (string f in items.Take(5)) Pipe.Log("       " + label + ": " + f);
            }
            return bad;
        }
    }
}
