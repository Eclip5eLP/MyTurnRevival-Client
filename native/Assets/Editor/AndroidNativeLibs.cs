// Android: native libraries are extracted at install (android:extractNativeLibs="true"), like the original 2.1 APK (Unity
// 2018's default). Unity 6 / AGP 8 keep them inside the APK instead, and FMOD for Unity loads its libraries with
// java.lang.System.loadLibrary through JNI (its Java init; RuntimeUtils.EnforceLibraryOrder is patched to go through
// NativeLibs.java first), which otherwise fails with
// "dlopen failed: library libfmod.so not found" and leaves the game without sound.
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor.Android;
using UnityEngine;

public class AndroidNativeLibs : IPostGenerateGradleAndroidProject
{
    public int callbackOrder => 0;

    public void OnPostGenerateGradleAndroidProject(string unityLibraryPath)
    {
        // the launcher module builds the APK; unityLibrary is a library module next to it
        string launcher = Path.Combine(Path.GetDirectoryName(unityLibraryPath.TrimEnd('/', '\\')), "launcher", "build.gradle");
        if (!File.Exists(launcher))
        {
            Debug.LogError("[AndroidNativeLibs] no launcher/build.gradle at " + launcher);
            return;
        }
        string text = File.ReadAllText(launcher);
        if (text.Contains("useLegacyPackaging"))
            return;
        // first "android {" block: add packaging { jniLibs { useLegacyPackaging true } }
        var m = Regex.Match(text, @"(^|\n)android\s*\{");
        if (!m.Success)
        {
            Debug.LogError("[AndroidNativeLibs] no android { } block in " + launcher);
            return;
        }
        int at = m.Index + m.Length;
        text = text.Insert(at, "\n    packaging {\n        jniLibs {\n            useLegacyPackaging true\n        }\n    }\n");
        File.WriteAllText(launcher, text);
        Debug.Log("[AndroidNativeLibs] native libraries extracted at install (useLegacyPackaging)");
    }
}
