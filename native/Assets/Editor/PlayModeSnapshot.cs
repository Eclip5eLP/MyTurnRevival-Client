// Play mode needs the content snapshot an app ships in StreamingAssets (Boot.SnapshotDir). NativeBuild.BuildShell only
// puts it there while building a player, so this puts it back before Play, from the built content in build/native/cdn.
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

[InitializeOnLoad]
static class PlayModeSnapshot
{
    static PlayModeSnapshot() => EditorApplication.playModeStateChanged += state =>
    {
        if (state == PlayModeStateChange.ExitingEditMode) Install();
    };

    static void Install()
    {
        string platform = Application.platform == RuntimePlatform.OSXEditor ? "StandaloneOSX"
            : Application.platform == RuntimePlatform.LinuxEditor ? "StandaloneLinux64" : "StandaloneWindows64";
        string root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "build", "native", "cdn", platform));
        string list = Path.Combine(root, "snapshot.txt");
        if (!File.Exists(list))
        {
            Debug.LogWarning($"[PlayModeSnapshot] no built content ({list}): run tools\\native_build.ps1 first");
            return;
        }

        string dst = Revival.Shell.Boot.SnapshotDir;
        string installed = Path.Combine(dst, "updateFiles");
        string[] lines = File.ReadAllLines(list);
        if (File.Exists(installed) && File.ReadAllLines(installed).SequenceEqual(lines)) return;

        if (Directory.Exists(dst)) Directory.Delete(dst, true);
        foreach (string line in lines.Skip(1).Where(l => l.Length > 0))
        {
            string rel = line.Substring(0, line.IndexOf('|'));
            string file = Path.Combine(dst, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.Copy(Path.Combine(root, "Assetbundles", "Android", rel), file);
        }
        File.WriteAllLines(installed, lines);   // last: an interrupted copy is redone next time
        Debug.Log($"[PlayModeSnapshot] installed content snapshot {lines[0]}");
    }
}
