// Shared helpers of the editor pipeline (Revival.Pipeline): paths, command line, logging, running programs.
// Every pipeline step is a public static method usable from the menu (Revival/Pipeline/...) and from the command line:
//   Unity -batchmode -nographics -quit -projectPath native -executeMethod Revival.Pipeline.<Class>.<Method> -<arg> <value> ... -logFile -
// Arguments are read with Pipe.Arg / Pipe.Flag; a step fails by throwing (Pipe.Fail), which batch mode turns into exit code 1.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace Revival.Pipeline
{
    public static class Pipe
    {
        /// <summary>The repository root (the folder that holds native/, server-rs/, content/, build/).</summary>
        public static string Root { get; } = Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".."));
        /// <summary>The Unity project: &lt;Root&gt;/native.</summary>
        public static string Native => Path.Combine(Root, "native");
        /// <summary>Everything the pipeline generates (git-ignored): &lt;Root&gt;/build.</summary>
        public static string Build => Path.Combine(Root, "build");
        public static string Content => Path.Combine(Root, "content");
        public static string Tools => Path.Combine(Root, "tools");
        /// <summary>The repository's config.json as a parsed object (null when missing).</summary>
        public static JObj Config
        {
            get
            {
                string f = Path.Combine(Root, "config.json");
                return File.Exists(f) ? Json.Parse(File.ReadAllText(f)) as JObj : null;
            }
        }

        public static string P(params string[] parts) => Path.GetFullPath(Path.Combine(parts));

        // ---- command line: -name value / -flag ----
        public static string Arg(string name, string fallback = null)
        {
            string[] a = Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++)
                if (string.Equals(a[i], "-" + name, StringComparison.OrdinalIgnoreCase) && !a[i + 1].StartsWith("-")) return a[i + 1];
            return fallback;
        }

        public static bool Flag(string name)
        {
            foreach (string s in Environment.GetCommandLineArgs())
                if (string.Equals(s, "-" + name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        // ---- logging ----
        public static void Log(string msg) => Debug.Log("[Pipeline " + DateTime.Now.ToString("HH:mm:ss") + "] " + msg);
        public static void Warn(string msg) => Debug.LogWarning("[Pipeline] WARNING: " + msg);
        public static void Fail(string msg) => throw new PipelineException(msg);

        // ---- files ----
        /// <summary>Deletes and recreates a folder.</summary>
        public static void Fresh(string dir)
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(dir);
        }

        public static void CopyDir(string src, string dst, bool overwrite = true)
        {
            Directory.CreateDirectory(dst);
            foreach (string f in Directory.GetFiles(src)) File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), overwrite);
            foreach (string d in Directory.GetDirectories(src)) CopyDir(d, Path.Combine(dst, Path.GetFileName(d)), overwrite);
        }

        public static string ReadText(string path) => File.ReadAllText(path, new UTF8Encoding(false));

        /// <summary>UTF-8 without BOM, LF line ends as given.</summary>
        public static void WriteText(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text, new UTF8Encoding(false));
        }

        // ---- running programs ----
        /// <summary>Runs a program, streams its output into the log, returns its exit code (throws on a non-zero one when check).</summary>
        public static int Run(string exe, IEnumerable<string> args, string cwd = null, bool check = true, IDictionary<string, string> env = null)
        {
            var psi = new ProcessStartInfo(exe)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                WorkingDirectory = cwd ?? Root,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            foreach (string a in args) psi.ArgumentList.Add(a);
            if (env != null) foreach (var kv in env) psi.Environment[kv.Key] = kv.Value;
            using (var p = new Process { StartInfo = psi })
            {
                p.OutputDataReceived += (s, e) => { if (e.Data != null) Debug.Log(e.Data); };
                p.ErrorDataReceived += (s, e) => { if (e.Data != null) Debug.Log(e.Data); };
                p.Start();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                p.WaitForExit();
                if (check && p.ExitCode != 0) Fail(Path.GetFileName(exe) + " exited with " + p.ExitCode);
                return p.ExitCode;
            }
        }
    }

    public sealed class PipelineException : Exception
    {
        public PipelineException(string m) : base(m) { }
    }
}
