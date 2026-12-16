// Export the original game (assets + script stubs) as a Unity project with AssetRipper, for the Unity rebuild. (Port of tools/rip_assets.py.)
//
// Downloads the pinned AssetRipper release into tools/bin/ (checked by SHA-256), runs it headless (no window, local port only),
// loads the unpacked APK folder (bundles + bin/Data + lib/arm64-v8a/libil2cpp.so + global-metadata.dat, so Cpp2IL can recover
// the script classes) and exports a Unity project. Read-only on the input. See docs/ASSET_RIP.md.
//
// Unity -batchmode -nographics -quit -projectPath native -executeMethod Revival.Pipeline.AssetRipperRun.Run
//       [-input build/raw/apk_cn_2.1_unpacked] [-output build/work/rip/cn21] [-port 8765] -logFile -
// (relative paths are taken from the repo root)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;

namespace Revival.Pipeline
{
    public static class AssetRipperRun
    {
        const string Version = "2.0.0";
        static readonly string Url = "https://github.com/AssetRipper/AssetRipper/releases/download/" + Version + "/AssetRipper_win_x64.zip";
        const string Sha256 = "9a7ef0e7c5c3ea5b90b4e6d855e2d98d5f7ec8c3f9e26fccbc194c6a7b01baf7";
        static string ToolDir => Path.Combine(Pipe.Tools, "bin", "AssetRipper-" + Version);
        static string Exe => Path.Combine(ToolDir, "AssetRipper.GUI.Free.exe");

        // Export settings (AssetRipper's /Settings/Update form). Checkboxes: present = on.
        static readonly KeyValuePair<string, string>[] Settings =
        {
            new KeyValuePair<string, string>("BundledAssetsExportMode", "GroupByBundleName"), // keep one folder per original bundle: makes rebuilding the same names easy
            new KeyValuePair<string, string>("ScriptContentLevel", "Level2"),                 // classes + serialized fields + method stubs (bodies are not recoverable)
            new KeyValuePair<string, string>("AudioExportFormat", "Default"),
            new KeyValuePair<string, string>("ImageExportFormat", "Png"),
            new KeyValuePair<string, string>("LightmapTextureExportFormat", "Yaml"),
            new KeyValuePair<string, string>("SpriteExportMode", "Yaml"),
            new KeyValuePair<string, string>("ShaderExportMode", "Dummy"),                    // shaders are rewritten by hand; dummies keep material references
            new KeyValuePair<string, string>("TextExportMode", "Parse"),
            new KeyValuePair<string, string>("ScriptLanguageVersion", "AutoSafe"),
            new KeyValuePair<string, string>("ScriptExportMode", "Hybrid"),
            new KeyValuePair<string, string>("DefaultVersion", "0.0.0a0"),
            new KeyValuePair<string, string>("TargetVersion", "0.0.0a0"),
            new KeyValuePair<string, string>("PreferOriginalTextureExtension", "on"),
        };

        [MenuItem("Revival/Pipeline/Rip assets with AssetRipper (CN 2.1)")]
        public static void Run()
        {
            string input = Pipe.Arg("input", Path.Combine(Pipe.Build, "raw", "apk_cn_2.1_unpacked"));
            string output = Pipe.Arg("output", Path.Combine(Pipe.Build, "work", "rip", "cn21"));
            int port = int.Parse(Pipe.Arg("port", "8765"));
            Run(input, output, port);
        }

        /// <summary>Rips the unpacked APK folder input into the (empty or missing) output folder.</summary>
        public static void Run(string input, string output, int port = 8765)
        {
            string src = Path.GetFullPath(Path.Combine(Pipe.Root, input));
            string outDir = Path.GetFullPath(Path.Combine(Pipe.Root, output));
            if (!Directory.Exists(Path.Combine(src, "assets")))
                Pipe.Fail(src + " is not an unpacked APK (run Revival.Pipeline.Unpack.Run -raw first)");
            if (Directory.Exists(outDir) && Directory.GetFileSystemEntries(outDir).Length > 0)
                Pipe.Fail(outDir + " is not empty");
            EnsureTool();
            string logs = Path.Combine(Pipe.Build, "work", "logs");
            Directory.CreateDirectory(logs);
            if (PortInUse(port)) Pipe.Fail("port " + port + " is in use (another AssetRipper?)");

            // The headless AssetRipper is a web server we talk to while it runs, so it is started directly (Pipe.Run waits for exit).
            var psi = new ProcessStartInfo(Exe)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = Pipe.Root,
            };
            foreach (string a in new[] { "--headless", "--port", port.ToString(), "--log-path", Path.Combine(logs, "assetripper.log") })
                psi.ArgumentList.Add(a);
            using (var proc = Process.Start(psi))
            using (var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan })
            {
                string bas = "http://127.0.0.1:" + port;
                try
                {
                    for (int i = 0; i < 60; i++)
                    {
                        try
                        {
                            Send(http, HttpMethod.Get, bas + "/", null, 2);
                            break;
                        }
                        catch (Exception) { Thread.Sleep(500); }
                    }
                    Post(http, bas, "/Settings/Update", Settings, 60);
                    var t = Stopwatch.StartNew();
                    Post(http, bas, "/LoadFolder", new[] { new KeyValuePair<string, string>("Path", src) }, 3600);
                    Pipe.Log("loaded " + src + " in " + (int)Math.Round(t.Elapsed.TotalSeconds) + " s");
                    t.Restart();
                    Post(http, bas, "/Export/UnityProject", new[] { new KeyValuePair<string, string>("Path", outDir) }, 4 * 3600);
                    Pipe.Log("exported to " + outDir + " in " + (int)Math.Round(t.Elapsed.TotalSeconds) + " s (log: " + Path.Combine(logs, "assetripper.log") + ")");
                }
                finally
                {
                    try { if (!proc.HasExited) proc.Kill(); } catch (Exception) { }
                }
            }
        }

        static void EnsureTool()
        {
            if (File.Exists(Exe)) return;
            Pipe.Log("downloading AssetRipper " + Version + " ...");
            byte[] data = Task.Run(async () =>
            {
                using (var http = new HttpClient { Timeout = TimeSpan.FromSeconds(300) })
                    return await http.GetByteArrayAsync(Url).ConfigureAwait(false);
            }).GetAwaiter().GetResult();
            string got;
            using (var h = SHA256.Create())
            {
                var sb = new StringBuilder();
                foreach (byte b in h.ComputeHash(data)) sb.Append(b.ToString("x2"));
                got = sb.ToString();
            }
            if (got != Sha256) Pipe.Fail("AssetRipper download: SHA-256 " + got + " != " + Sha256);
            Directory.CreateDirectory(ToolDir);
            using (var z = new ZipArchive(new MemoryStream(data)))
            {
                string root = Path.GetFullPath(ToolDir).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
                foreach (ZipArchiveEntry e in z.Entries)
                {
                    string target = Path.GetFullPath(Path.Combine(ToolDir, e.FullName));
                    if (!target.StartsWith(root, StringComparison.Ordinal)) Pipe.Fail("AssetRipper zip: unsafe path " + e.FullName);
                    if (e.FullName.EndsWith("/")) { Directory.CreateDirectory(target); continue; }
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    using (var s = e.Open())
                    using (var o = new FileStream(target, FileMode.Create, FileAccess.Write))
                        s.CopyTo(o);
                }
            }
        }

        static bool PortInUse(int port)
        {
            try
            {
                using (var c = new TcpClient())
                {
                    c.Connect("127.0.0.1", port);
                    return true;
                }
            }
            catch (SocketException) { return false; }
        }

        static void Post(HttpClient http, string bas, string path, IEnumerable<KeyValuePair<string, string>> fields, int timeoutSeconds)
        {
            Send(http, HttpMethod.Post, bas + path, new FormUrlEncodedContent(fields), timeoutSeconds);
        }

        // Blocking request on the thread pool (no synchronization context to deadlock); throws on a failed status like urllib does.
        static void Send(HttpClient http, HttpMethod method, string url, HttpContent body, int timeoutSeconds)
        {
            Task.Run(async () =>
            {
                using (var cts = new CancellationTokenSource(TimeSpan.FromSeconds(timeoutSeconds)))
                using (var req = new HttpRequestMessage(method, url) { Content = body })
                using (var r = await http.SendAsync(req, cts.Token).ConfigureAwait(false))
                    r.EnsureSuccessStatusCode();
            }).GetAwaiter().GetResult();
        }
    }
}
