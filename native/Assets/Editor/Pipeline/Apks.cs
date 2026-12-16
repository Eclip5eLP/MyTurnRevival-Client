// Download the original APKs the builds need into build/original/ (from the revival server's download mirror) and check them.
// (Port of tools/fetch_apks.py.)
//
// The APKs are not kept in the public client repository; this fetches them. Interrupted downloads resume. Files already present
// with the right SHA-256 are left alone.
//
// Unity -batchmode -nographics -quit -projectPath native -executeMethod Revival.Pipeline.Apks.Fetch [-mirror URL] -logFile -
// (default mirror: config.json apkMirrorUrl in the repo root, else https://myturn.eclip5e.com/usercenter/download/)
using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using UnityEditor;

namespace Revival.Pipeline
{
    public static class Apks
    {
        const string DefaultMirror = "https://myturn.eclip5e.com/usercenter/download/";

        // local name (what Unpack and the client build expect) -> (file on the mirror, size, SHA-256)
        static readonly (string local, string remote, long size, string sha256)[] ApkList =
        {
            ("MyTurn_2.1_com.zxhd.projectc2_APKPure.apk",
                "MyTurn-original-2.1-global.apk", 103559467L, "22570da370eb956167c560cb4e9f67911ec41becdcf9e78617a044e46ae84817"),
            ("NiZhuanHuiHe_CN_2.1_29917.apk",
                "MyTurn-original-2.1-cn.apk", 508932576L, "d23fa7114c5c5ab20d58dab6c6623215c8e59f34d27af962f184515c365294d9"),
        };

        /// <summary>config.json apkMirrorUrl (repo root); "" when missing/unreadable, so the fallback applies.</summary>
        static string ConfigMirror()
        {
            try { return Pipe.Config?.Str("apkMirrorUrl") ?? ""; }
            catch (Exception) { return ""; }
        }

        [MenuItem("Revival/Pipeline/Fetch original APKs")]
        public static void Fetch()
        {
            string mirror = Pipe.Arg("mirror");
            if (string.IsNullOrEmpty(mirror)) mirror = ConfigMirror();
            if (string.IsNullOrEmpty(mirror)) mirror = DefaultMirror;
            if (!mirror.EndsWith("/")) mirror += "/";
            string outDir = Path.Combine(Pipe.Build, "original");
            Directory.CreateDirectory(outDir);
            int bad = 0;
            foreach (var (local, remote, size, digest) in ApkList)
            {
                string dst = Path.Combine(outDir, local);
                if (File.Exists(dst) && new FileInfo(dst).Length == size && Sha256(dst) == digest)
                {
                    Pipe.Log(local + ": present, checksum ok");
                    continue;
                }
                Pipe.Log(local + " <- " + mirror + remote);
                string part = Download(mirror + remote, dst, size);
                if (new FileInfo(part).Length != size || Sha256(part) != digest)
                {
                    Pipe.Log(local + ": checksum mismatch, deleting the download; run again");
                    File.Delete(part);
                    bad++;
                    continue;
                }
                if (File.Exists(dst)) File.Delete(dst);
                File.Move(part, dst);
                Pipe.Log(local + ": ok");
            }
            if (bad > 0) Pipe.Fail(bad + " download(s) failed the checksum");
        }

        public static string Sha256(string path)
        {
            using (var h = SHA256.Create())
            using (var f = File.OpenRead(path))
            {
                byte[] hash = h.ComputeHash(f);
                var sb = new StringBuilder(hash.Length * 2);
                foreach (byte b in hash) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        /// <summary>Downloads to dst + ".part" (resuming an earlier one) and returns that path.</summary>
        static string Download(string url, string dst, long size)
        {
            string part = dst + ".part";
            long have = File.Exists(part) ? new FileInfo(part).Length : 0;
            if (have >= size) return part;
            // Blocking on the editor thread: do the HTTP work on the thread pool so no synchronization context can deadlock it.
            Task.Run(async () =>
            {
                using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) })
                {
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("myturn-client-build");
                    var req = new HttpRequestMessage(HttpMethod.Get, url);
                    if (have > 0) req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(have, null);
                    using (var r = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
                    {
                        r.EnsureSuccessStatusCode();
                        if (have > 0 && (int)r.StatusCode != 206) have = 0; // no resume support: start over
                        using (var src = await r.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using (var f = new FileStream(part, have > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write))
                        {
                            var buf = new byte[1 << 20];
                            long done = have;
                            DateTime last = DateTime.MinValue;
                            int n;
                            while ((n = await src.ReadAsync(buf, 0, buf.Length).ConfigureAwait(false)) > 0)
                            {
                                f.Write(buf, 0, n);
                                done += n;
                                if ((DateTime.Now - last).TotalSeconds >= 5)
                                {
                                    last = DateTime.Now;
                                    Pipe.Log(string.Format("  {0,7:F1} / {1:F1} MB", done / 1e6, size / 1e6));
                                }
                            }
                            Pipe.Log(string.Format("  {0,7:F1} / {1:F1} MB", done / 1e6, size / 1e6));
                        }
                    }
                }
            }).GetAwaiter().GetResult();
            return part;
        }
    }
}
