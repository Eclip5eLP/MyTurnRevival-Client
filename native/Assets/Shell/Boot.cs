// The shell's whole job: start the game from what is installed, the way the original 2.1 client was laid out.
//   - The app ships a snapshot of the content it was built with in StreamingAssets/Assetbundles/Android (the original's
//     "ResRealPath"): game code, AOT metadata, the base bundles the boot and login screen need, the main manifest, and an
//     updateFiles listing them. Bundles are read there in place.
//   - Updates go to persistentDataPath/Assetbundles/Android (the original's "ResAddPath"): the ORIGINAL updater in the game
//     code (CheckDownloadMgr -> update scene -> UgradeResLayer + DownloadMgr) compares updateFiles with the server's and
//     downloads what changed, after login as in 2.1. Bundles found there win over the snapshot (AssetBundleModel.GetResBasePath).
// The shell installs the snapshot's small files (code, lists, server address) into the update folder on the first start
// and whenever the app itself changes, checks the CDN manifest for the content version and the lowest shell it needs, and
// starts the newest game code it has. It downloads nothing itself.
// Keep this file small and stable: a change here means a new APK/exe for every player.
using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.Networking;

namespace Revival.Shell
{
    [Serializable]
    public class HotManifest
    {
        public string version;        // content version shown to players (e.g. 3.1.0-r1)
        public int minShell;          // lowest shell build that can run this content
        public string downloadUrl;    // where players get a new shell when minShell is above theirs
        public string entryAssembly;  // "Game"
        public string entryType;      // "Revival.Game.Entry"
        public string[] aotMetadata;  // IL2CPP: AOT assemblies to load metadata for (paths relative to the content folder)
        public string[] snapshotFiles; // files the app ships besides bundles, installed into the update folder (code, lists)
    }

    public class Boot : MonoBehaviour
    {
        // Bump when this binary changes in a way content depends on (a plugin, an AOT assembly, a native lib): content
        // built afterwards asks for at least this shell (NativeBuild writes it as the manifest's minShell).
        // 2: DOTween 1.3.045 instead of the ripped stubs. 3: SharpZipLib 1.4.2. 4: the original tags, layers, sorting
        // layers (TagManager) and quality level 0. 5: FMOD for Unity 2.00.09 (FMODUnity assembly, fmod native libraries,
        // the original FMODStudioSettings): music and sound effects. 6: content snapshot in the app, the original in-app
        // updater (content layout Assetbundles/Android with updateFiles).
        public const int ShellVersion = 6;
        // Last-resort fallback only: the CDN URL to use is config.json (repo root), baked into shell_cdn.txt by
        // NativeBuild.BuildShell (or passed as -cdn); this constant only serves builds made without either.
        public const string DefaultCdn = "http://127.0.0.1:10824/native/";
        public const string ContentFolder = "Assetbundles/Android";   // the original AssetBundleModel.PlatformPath

        public static string Cdn { get; private set; }
        /// <summary>Update folder: persistentDataPath/Assetbundles/Android (the original's downloaded resources).</summary>
        public static string HotDir => Path.Combine(Application.persistentDataPath, ContentFolder);
        /// <summary>The app's snapshot: StreamingAssets/Assetbundles/Android (inside the APK on Android).</summary>
        public static string SnapshotDir => Application.streamingAssetsPath + "/" + ContentFolder;
        public static string Status = "";

        static string PlatformFolder()
        {
            switch (Application.platform)
            {
                case RuntimePlatform.Android: return "Android";
                case RuntimePlatform.WindowsPlayer:
                case RuntimePlatform.WindowsEditor: return "StandaloneWindows64";
                case RuntimePlatform.OSXPlayer:
                case RuntimePlatform.OSXEditor: return "StandaloneOSX";
                default: return "StandaloneLinux64";
            }
        }

        static string Arg(string name)
        {
            var a = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(a, name);
            return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
        }

        static string ReadCdn()
        {
            string c = Arg("-cdn");
            if (string.IsNullOrEmpty(c))
            {
                var cfg = Resources.Load<TextAsset>("shell_cdn");   // Assets/Shell/Resources/shell_cdn.txt (build-time)
                c = cfg != null ? cfg.text.Trim() : DefaultCdn;
            }
            return c.EndsWith("/") ? c : c + "/";
        }

        // StreamingAssets is inside the APK on Android: read it with UnityWebRequest there, as a file elsewhere
        static IEnumerator ReadSnapshot(string rel, Action<byte[]> done)
        {
            string path = SnapshotDir + "/" + rel;
            if (path.Contains("://"))
            {
                using (var req = UnityWebRequest.Get(path))
                {
                    yield return req.SendWebRequest();
                    done(req.result == UnityWebRequest.Result.Success ? req.downloadHandler.data : null);
                }
            }
            else done(File.Exists(path) ? File.ReadAllBytes(path) : null);
        }

        // The original's first scene (Scene_Main) shows its loading picture right after the boot logos, while the game loads.
        // The shell comes first here (snapshot install, game code), so it shows that same picture, laid out as Scene_Main
        // does (black camera; 1560x720 picture, scaled to the screen height, centred), until the game's first scene is
        // loaded; without it the screen stayed plain gray (the splash background) for that time.
        Texture2D _cover;
        GameObject _coverCamera;

        void ShowCover()
        {
            _cover = Resources.Load<Texture2D>("splash/GameBg");
            _coverCamera = new GameObject("BootCamera");
            DontDestroyOnLoad(_coverCamera);
            var cam = _coverCamera.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.cullingMask = 0;
            UnityEngine.SceneManagement.SceneManager.sceneLoaded += HideCover;
        }

        void HideCover(UnityEngine.SceneManagement.Scene scene, UnityEngine.SceneManagement.LoadSceneMode mode)
        {
            UnityEngine.SceneManagement.SceneManager.sceneLoaded -= HideCover;
            _cover = null;
            if (_coverCamera != null) Destroy(_coverCamera);
        }

        IEnumerator Start()
        {
            DontDestroyOnLoad(gameObject);
            Application.targetFrameRate = 60;
            ShowCover();
            yield return null;   // the picture is on screen before the work below (which can block for a while)
            yield return null;
            Cdn = ReadCdn();
            string contentUrl = Cdn + PlatformFolder() + "/";
            Directory.CreateDirectory(HotDir);
            Log($"shell {ShellVersion}, cdn {contentUrl}");
            // shells up to 5 downloaded the whole content into persistentDataPath/hot: no longer used
            string legacy = Path.Combine(Application.persistentDataPath, "hot");
            if (Directory.Exists(legacy))
            {
                try { Directory.Delete(legacy, true); } catch (Exception e) { Log("old content folder not removed: " + e.Message); }
            }

            // 1. the app's snapshot
            byte[] snapJson = null;
            yield return ReadSnapshot("manifest.json", b => snapJson = b);
            if (snapJson == null) { Fail("the app is incomplete (no content snapshot); reinstall it"); yield break; }
            var snapshot = JsonUtility.FromJson<HotManifest>(System.Text.Encoding.UTF8.GetString(snapJson));

            // 2. first start, or another app build than last time (the original cleared its downloads on an app update too,
            //    CheckDownloadMgr.CheckAndClearAppVersion): start from the snapshot again. Its updateFiles lists only what the
            //    app ships, so the game's updater downloads everything else.
            string installed = PlayerPrefs.GetString("RevivalSnapshot", "");
            if (installed != snapshot.version + "|" + ShellVersion || !File.Exists(Path.Combine(HotDir, "manifest.json")))
            {
                Log($"installing the snapshot {snapshot.version}");
                if (Directory.Exists(HotDir)) Directory.Delete(HotDir, true);
                Directory.CreateDirectory(HotDir);
                foreach (string rel in snapshot.snapshotFiles.Append("manifest.json"))
                {
                    byte[] data = null;
                    yield return ReadSnapshot(rel, b => data = b);
                    if (data == null) { Fail("the app is incomplete (" + rel + "); reinstall it"); yield break; }
                    string dst = Path.Combine(HotDir, rel);
                    Directory.CreateDirectory(Path.GetDirectoryName(dst));
                    File.WriteAllBytes(dst, data);
                }
                // nothing downloaded yet (as the original's ClearDownLoadRes leaves it): the game's updater compares this with
                // the server's content version, finds them different and downloads everything the snapshot does not have
                PlayerPrefs.DeleteKey("ResVersion");
                PlayerPrefs.SetString("RevivalSnapshot", snapshot.version + "|" + ShellVersion);
                PlayerPrefs.Save();
            }

            // 3. the CDN's content version (for the game's updater) and the lowest shell it needs; offline: play what we have
            string serverVersion = null;
            using (var req = UnityWebRequest.Get(contentUrl + "manifest.json?t=" + DateTime.UtcNow.Ticks))
            {
                req.timeout = 10;
                yield return req.SendWebRequest();
                if (req.result == UnityWebRequest.Result.Success)
                {
                    var server = JsonUtility.FromJson<HotManifest>(req.downloadHandler.text);
                    if (server.minShell > ShellVersion)
                    {
                        Fail($"this version of the app is too old (needs {server.minShell}, have {ShellVersion}); get the new one: {server.downloadUrl}");
                        if (!string.IsNullOrEmpty(server.downloadUrl)) Application.OpenURL(server.downloadUrl);
                        yield break;
                    }
                    serverVersion = server.version;
                }
                else Log("content server not reachable: " + req.error);
            }

            // 4. code: the newest installed (an update downloads the new Game.dll and manifest.json next to the old ones)
            var manifest = JsonUtility.FromJson<HotManifest>(File.ReadAllText(Path.Combine(HotDir, "manifest.json")));
#if ENABLE_IL2CPP && !UNITY_EDITOR
            foreach (var aot in manifest.aotMetadata ?? new string[0])
            {
                var err = HybridCLR.RuntimeApi.LoadMetadataForAOTAssembly(File.ReadAllBytes(Path.Combine(HotDir, aot)),
                                                                         HybridCLR.HomologousImageMode.SuperSet);
                if (err != HybridCLR.LoadImageErrorCode.OK) Log($"AOT metadata {aot}: {err}");
            }
#endif
#if UNITY_EDITOR
            Assembly game = AppDomain.CurrentDomain.GetAssemblies().First(a => a.GetName().Name == manifest.entryAssembly);
#else
            Assembly game = Assembly.Load(File.ReadAllBytes(Path.Combine(HotDir, manifest.entryAssembly + ".dll.bytes")));
#endif
            var entry = game.GetType(manifest.entryType, true);
            Log($"starting {manifest.entryType} (content {manifest.version}, server content {serverVersion ?? "unknown"})");
            Status = "";
            entry.GetMethod("Start", BindingFlags.Public | BindingFlags.Static)
                 .Invoke(null, new object[] { HotDir, manifest.version, ShellVersion, serverVersion, contentUrl });
        }

        static void Log(string s) => Debug.Log("[Shell] " + s);
        void Fail(string s) { Status = s; Debug.LogError("[Shell] " + s); }

        void OnGUI()
        {
            if (_cover != null && Event.current.type == EventType.Repaint)
            {
                float h = Screen.height, w = h * 1560f / 720f;
                GUI.DrawTexture(new Rect((Screen.width - w) / 2f, 0f, w, h), _cover, ScaleMode.StretchToFill);
            }
            if (string.IsNullOrEmpty(Status)) return;
            GUI.Label(new Rect(20, Screen.height - 40, Screen.width - 40, 30), Status);
        }
    }
}
