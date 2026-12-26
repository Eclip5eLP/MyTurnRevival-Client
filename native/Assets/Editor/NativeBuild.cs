// Batch-mode build steps for the native client (see native/README.md). Each step is a static method for -executeMethod.
//   NativeBuild.Setup         player settings, HybridCLR install + settings, boot scene        (once / after Unity upgrades)
//   NativeBuild.BuildContent  Game.dll + AOT metadata + bundles (native/BundleMap.json) + manifest.json -> Build/cdn/native/<Platform>/
//   NativeBuild.BuildShell    HybridCLR generate + player build -> Build/shell/<Platform>/
// Common args: -buildTarget Win64|Android (Unity's own switch), -contentVersion <v>, -out <dir>, -gameServer <usercenter url>
// (CDN/server/download URLs default to config.json in the repo root; -cdn/-gameServer override it)
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using HybridCLR.Commands;
using HybridCLR.Settings;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEditorInternal;
using UnityEngine;

public static class NativeBuild
{
    const string BootScene = "Assets/Shell/Boot.unity";
    const string GameAsmdef = "Assets/Game/Game.asmdef";
    const string Company = "Eclip5e", Product = "My Turn Revival";

    // bundle name -> asset paths: written by the editor import (Revival.Pipeline.Import) (the original bundles at their original asset paths +
    // our scene bundle). The main manifest bundle must be called "Android" on every platform: AssetBundleModel loads
    // <hot>/bundles/Android (the original's name for it).
    const string BundleMapFile = "BundleMap.json";
    const string ManifestName = "Android";

    internal static string Arg(string name, string def = null)
    {
        var a = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(a, name);
        return i >= 0 && i + 1 < a.Length ? a[i + 1] : def;
    }

    static string PlatformFolder(BuildTarget t) =>
        t == BuildTarget.Android ? "Android" : t == BuildTarget.StandaloneWindows64 ? "StandaloneWindows64" : t.ToString();

    static string ProjectDir => Path.GetDirectoryName(Application.dataPath);
    /// <summary>All build outputs (both platforms) live in one folder outside the Unity project: <repo>/build/native/{cdn,shell,bundles}/&lt;Platform&gt;.</summary>
    static string BuildRoot => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(ProjectDir), "build", "native"));

    // Repo-root config.json: the one place deployment URLs are set (CDN, game server, download page). The player
    // never reads the repo file; builds bake the values in (shell_cdn.txt, server.txt, manifest.json downloadUrl).
    // -cdn / -gameServer args win over it; a missing/unreadable file yields null (previous behaviour/fallbacks).
    static Dictionary<string, object> RepoConfig()
    {
        try
        {
            string path = Path.Combine(Path.GetDirectoryName(ProjectDir), "config.json");
            if (!File.Exists(path)) return null;
            return MiniJson(File.ReadAllText(path)) as Dictionary<string, object>;
        }
        catch (Exception e)
        {
            Debug.LogWarning("[NativeBuild] config.json not read (" + e.Message + ")");
            return null;
        }
    }

    static string ConfigString(params string[] keys)
    {
        object cur = RepoConfig();
        foreach (string k in keys)
        {
            Dictionary<string, object> d = cur as Dictionary<string, object>;
            if (d == null || !d.TryGetValue(k, out cur)) return null;
        }
        return cur as string;
    }

    static string ConfigCdnUrl(BuildTarget t) =>
        ConfigString("cdn", t == BuildTarget.Android ? "androidNativeUrl" : "nativeUrl");

    static string ConfigServerUrl(BuildTarget t) =>
        ConfigString("server", t == BuildTarget.Android ? "androidNativeUrl" : "nativeUrl");

    [MenuItem("Revival/Setup")]
    public static void Setup()
    {
        PlayerSettings.companyName = Company;
        PlayerSettings.productName = Product;
        PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, "com.eclip5e.myturn.port");
        PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Standalone, "com.eclip5e.myturn.port");
        foreach (var t in new[] { NamedBuildTarget.Standalone, NamedBuildTarget.Android })
        {
            PlayerSettings.SetScriptingBackend(t, ScriptingImplementation.IL2CPP);
            PlayerSettings.SetApiCompatibilityLevel(t, ApiCompatibilityLevel.NET_Unity_4_8);
            PlayerSettings.SetManagedStrippingLevel(t, ManagedStrippingLevel.Minimal);
        }
        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
        PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel26;
        PlayerSettings.stripEngineCode = false;          // hot code may use any engine API
        PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
        PlayerSettings.allowedAutorotateToPortrait = false;
        PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
        PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
        PlayerSettings.defaultScreenWidth = 1280;
        PlayerSettings.defaultScreenHeight = 720;
        PlayerSettings.resizableWindow = true;
        PlayerSettings.runInBackground = true;
        PlayerSettings.insecureHttpOption = InsecureHttpOption.AlwaysAllowed;   // dev CDN is plain http; release uses https
        ApplySplash();
        ApplyIcons();

        // HybridCLR: Game is the hot-update assembly
        var settings = HybridCLRSettings.instance;
        settings.enable = true;
        settings.hotUpdateAssemblyDefinitions = new[] { AssetDatabase.LoadAssetAtPath<AssemblyDefinitionAsset>(GameAsmdef) };
        HybridCLRSettings.Save();
        var installer = new HybridCLR.Installer.InstallerController();
        if (!installer.HasInstalledHybridCLR())
        {
            Debug.Log("[NativeBuild] installing HybridCLR (il2cpp_plus + hybridclr sources)");
            installer.InstallDefaultHybridCLR();
        }

        // (TextMesh Pro essentials: unpacked by the editor import (Revival.Pipeline.Import); AssetDatabase.ImportPackage is async in batch mode)

        // boot scene: one GameObject with the shell's Boot component
        if (!File.Exists(BootScene))
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            new GameObject("Boot").AddComponent<Revival.Shell.Boot>();
            EditorSceneManager.SaveScene(scene, BootScene);
        }
        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(BootScene, true) };
        AssetDatabase.SaveAssets();
        Debug.Log("[NativeBuild] setup done");
    }

    // Boot logos as in the 2.1 player settings (read from its globalgamemanagers): Unity's splash screen without the Unity
    // logo, two logos of 2 s each in sequence (splash_1 = Feiyu, the original's; splash_2 = the live APK's revival notice,
    // content/splash/), light-on-dark on gray (34, 34, 34), custom animation (background zoom 1, logo zoom 0).
    const string SplashDir = "Assets/Shell/Splash";

    static void ApplySplash()
    {
        var logos = new List<PlayerSettings.SplashScreenLogo>();
        foreach (string name in new[] { "splash_1", "splash_2" })
        {
            string path = SplashDir + "/" + name + ".png";
            var imp = (TextureImporter)AssetImporter.GetAtPath(path);
            if (imp.textureType != TextureImporterType.Sprite || imp.spriteImportMode != SpriteImportMode.Single
                || imp.mipmapEnabled || imp.textureCompression != TextureImporterCompression.Uncompressed)
            {
                imp.textureType = TextureImporterType.Sprite;
                imp.spriteImportMode = SpriteImportMode.Single;
                imp.mipmapEnabled = false;
                imp.textureCompression = TextureImporterCompression.Uncompressed;
                imp.SaveAndReimport();
            }
            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            if (sprite == null) throw new Exception("[NativeBuild] splash logo missing: " + path);
            logos.Add(PlayerSettings.SplashScreenLogo.Create(2f, sprite));
        }
        PlayerSettings.SplashScreen.show = true;
        PlayerSettings.SplashScreen.showUnityLogo = false;
        PlayerSettings.SplashScreen.backgroundColor = new Color(0.13333334f, 0.13333334f, 0.13333334f, 1f);
        PlayerSettings.SplashScreen.overlayOpacity = 1f;
        PlayerSettings.SplashScreen.animationMode = PlayerSettings.SplashScreen.AnimationMode.Custom;
        PlayerSettings.SplashScreen.animationBackgroundZoom = 1f;
        PlayerSettings.SplashScreen.animationLogoZoom = 0f;
        PlayerSettings.SplashScreen.unityLogoStyle = PlayerSettings.SplashScreen.UnityLogoStyle.LightOnDark;
        PlayerSettings.SplashScreen.drawMode = PlayerSettings.SplashScreen.DrawMode.AllSequential;
        PlayerSettings.SplashScreen.logos = logos.ToArray();
        AssetDatabase.SaveAssets();
        Debug.Log("[NativeBuild] splash: " + logos.Count + " logos, Unity logo " + PlayerSettings.SplashScreen.showUnityLogo);
    }

    // App icon as the original's: app_icon.png = its 1024x1024 player-settings icon (data.unity3d icon_1024), for the exe and
    // Android's classic / round icon; Android 8+ launchers get the original APK's adaptive layers (res/mipmap-xxxhdpi
    // ic_launcher_foreground / _background, 432x432), which the live APK shows too.
    const string IconDir = "Assets/Shell/Icon";

    static Texture2D IconTexture(string name)
    {
        string path = IconDir + "/" + name + ".png";
        var imp = (TextureImporter)AssetImporter.GetAtPath(path);
        if (imp == null) throw new Exception("[NativeBuild] icon missing: " + path);
        if (imp.textureType != TextureImporterType.Default || imp.mipmapEnabled || imp.npotScale != TextureImporterNPOTScale.None
            || imp.textureCompression != TextureImporterCompression.Uncompressed || imp.maxTextureSize < 1024)
        {
            imp.textureType = TextureImporterType.Default;
            imp.mipmapEnabled = false;
            imp.npotScale = TextureImporterNPOTScale.None;
            imp.textureCompression = TextureImporterCompression.Uncompressed;
            imp.maxTextureSize = 2048;
            imp.SaveAndReimport();
        }
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }

    // The app's identity. -package com.eclip5e.myturn makes the APK an update of the live APK (same package; it must also be
    // signed with the live APK's key, which tools/native_build.ps1 -Sign does after the build): same Android data folder,
    // PlayerPrefs and device id (Android's ANDROID_ID depends on the signing key; Unity 2018 and 6 both hash it the same
    // way, checked on the emulator). Without -package the test identity com.eclip5e.myturn.port installs beside it.
    // versionCode 31000 + the shell version: above the live APK's 30105, and growing with every new app.
    static void ApplyIdentity()
    {
        string package = Arg("-package", "com.eclip5e.myturn.port");
        PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, package);
        PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Standalone, package);
        PlayerSettings.bundleVersion = "3.1." + Revival.Shell.Boot.ShellVersion;
        PlayerSettings.Android.bundleVersionCode = 31000 + Revival.Shell.Boot.ShellVersion;
        Debug.Log($"[NativeBuild] identity: {package} {PlayerSettings.bundleVersion} ({PlayerSettings.Android.bundleVersionCode})");
    }

    static void ApplyIcons()
    {
        Texture2D icon = IconTexture("app_icon"), fg = IconTexture("app_icon_foreground"), bg = IconTexture("app_icon_background");
        PlayerSettings.SetIcons(NamedBuildTarget.Unknown, new[] { icon }, IconKind.Any);              // default: exe, all sizes
        var android = NamedBuildTarget.Android;
        foreach (var kind in new[] { UnityEditor.Android.AndroidPlatformIconKind.Legacy, UnityEditor.Android.AndroidPlatformIconKind.Round,
                                     UnityEditor.Android.AndroidPlatformIconKind.Adaptive })
        {
            var icons = PlayerSettings.GetPlatformIcons(android, kind);
            foreach (var pi in icons)
            {
                if (kind == UnityEditor.Android.AndroidPlatformIconKind.Adaptive) pi.SetTextures(bg, fg);   // layer 0 background, 1 foreground
                else pi.SetTextures(icon);
            }
            PlayerSettings.SetPlatformIcons(android, kind, icons);
        }
        AssetDatabase.SaveAssets();
        Debug.Log("[NativeBuild] icons: " + icon.width + "x" + icon.height + " + adaptive " + fg.width + "x" + fg.height);
    }

    [MenuItem("Revival/Build Content (active target)")]
    // Material keywords = what each .mat file lists (the rip's m_ShaderKeywords, or m_ValidKeywords/m_InvalidKeywords once
    // Unity has re-saved it), checked against the shader the material uses now. A material imported while its shader was
    // still AssetRipper's dummy (or an older rewrite without those keywords) keeps them as "invalid" in memory, and replacing
    // the shader file does not reimport the material: e.g. the login dust (Effect/Additive, _USEMASK_ON _USEDISSOLVE_ON)
    // then rendered with neither mask nor dissolve.
    static void SyncMaterialKeywords()
    {
        int changed = 0;
        var legacyFiles = new List<string>();
        foreach (string guid in AssetDatabase.FindAssets("t:Material", new[] { "Assets" }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (!path.EndsWith(".mat")) continue;
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null || mat.shader == null) continue;
            string text = File.ReadAllText(Path.Combine(ProjectDir, path));
            var want = new HashSet<string>();
            var legacy = Regex.Match(text, @"\n  m_ShaderKeywords: ?([^\n]*)");
            if (legacy.Success) foreach (string k in legacy.Groups[1].Value.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries)) want.Add(k);
            foreach (Match list in Regex.Matches(text, @"\n  m_(?:Valid|Invalid)Keywords:((?:\n  - [^\n]+)*)"))
                foreach (Match k in Regex.Matches(list.Groups[1].Value, @"\n  - ([^\n]+)")) want.Add(k.Groups[1].Value.Trim());
            bool dirty = false;
            foreach (var kw in mat.shader.keywordSpace.keywords)
            {
                bool on = want.Contains(kw.name);
                if (mat.IsKeywordEnabled(kw) != on) { mat.SetKeyword(kw, on); dirty = true; }
            }
            if (dirty) { EditorUtility.SetDirty(mat); changed++; }
            else if (!text.Contains("m_ValidKeywords")) legacyFiles.Add(path);
        }
        if (changed > 0) AssetDatabase.SaveAssets();
        // the bundle build takes shader variants from the materials' serialized keyword state: files still in the rip's
        // format (m_ShaderKeywords only) are rewritten in this Unity's format, or their keyword variants are left out
        if (legacyFiles.Count > 0) AssetDatabase.ForceReserializeAssets(legacyFiles);
        Debug.Log($"[NativeBuild] material keywords: {legacyFiles.Count} materials re-serialized");
        Debug.Log($"[NativeBuild] material keywords: {changed} materials updated from their files");
    }

    // Only textures, audio clips and models have the importers this pass changes. Asking every one of hotres' 28k assets for its importer
    // (prefabs, animations, ...) took most of the pass's time even when nothing changed (50-80 s); a type search takes 0.06 s and finds the same
    // assets (checked: every asset with a texture, audio or model importer is in it).
    static IEnumerable<string> CompressionCandidates(string root) =>
        new[] { "t:Texture", "t:AudioClip", "t:Model" }.SelectMany(f => AssetDatabase.FindAssets(f, new[] { root })).Distinct();

    // Disk-size pass over the imported hotres assets, run at the start of every content build (idempotent: assets
    // already carrying these settings are not reimported). Quality-preserving by design:
    // - textures: crunch compression on both platforms (lossless - the same decoded texels/GPU memory, stored
    //   zlib-crunched inside the bundle; bundle files shrink, load-time CPU rises slightly). Windows additionally
    //   puts opaque (no-alpha, non-normal-map) textures on DXT1/BC1 (4bpp vs BC7's 8bpp; alpha textures keep BC7,
    //   so gradients-with-alpha avoid 5-6-5 banding). Android keeps its imported format (ETC/ASTC), crunch only.
    // - vocal audio: force mono Vorbis at 22050 Hz (voice bandwidth is far below the shipped 44.1 kHz; roughly
    //   halves the vocal bundles). Music/SFX/FMOD are untouched.
    // - models with a ModelImporter: mesh compression Medium (ripped .asset meshes have no importer, skipped).
    // Measure the size of build/native/cdn before/after a rebuild.
    [MenuItem("Revival/Apply Compression Settings")]
    public static void ApplyCompressionSettings()
    {
        int textures = 0, bc1 = 0, audios = 0, models = 0;
        // -compressionRoot <Assets/...> limits the pass to a folder (tests); default: all hotres assets
        string root = Arg("-compressionRoot", "Assets/hotres");
        // one asset database refresh for the whole pass: SaveAndReimport() inside the loop refreshed the database (about 2.4 s with the
        // 32k assets of hotres) after every single asset
        AssetDatabase.StartAssetEditing();
        try
        {
            foreach (string guid in CompressionCandidates(root))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                AssetImporter imp = AssetImporter.GetAtPath(path);
                if (imp is TextureImporter tex)
                {
                    if (tex.textureType == TextureImporterType.NormalMap || tex.textureCompression == TextureImporterCompression.Uncompressed) continue;
                    bool changed = false;
                    var android = tex.GetPlatformTextureSettings("Android");
                    if (!android.overridden || !android.crunchedCompression)
                    {
                        android.overridden = true;
                        android.crunchedCompression = true;
                        android.compressionQuality = 50;
                        tex.SetPlatformTextureSettings(android);
                        changed = true;
                    }
                    var win = tex.GetPlatformTextureSettings("Standalone");
                    bool hasAlpha = tex.DoesSourceTextureHaveAlpha();
                    TextureImporterFormat winFormat = hasAlpha ? win.format : TextureImporterFormat.DXT1;
                    if (!win.overridden || !win.crunchedCompression || win.format != winFormat)
                    {
                        win.overridden = true;
                        win.crunchedCompression = true;
                        win.compressionQuality = 50;
                        win.format = winFormat;
                        tex.SetPlatformTextureSettings(win);
                        changed = true;
                        if (!hasAlpha) bc1++;
                    }
                    if (changed) { tex.SaveAndReimport(); textures++; }
                }
                else if (imp is AudioImporter aud && path.ToLowerInvariant().Contains("/vocal/"))
                {
                    var s = aud.defaultSampleSettings;
                    if (s.sampleRateSetting != AudioSampleRateSetting.OverrideSampleRate || s.sampleRateOverride != 22050)
                    {
                        s.compressionFormat = AudioCompressionFormat.Vorbis;
                        s.sampleRateSetting = AudioSampleRateSetting.OverrideSampleRate;
                        s.sampleRateOverride = 22050;
                        aud.defaultSampleSettings = s;
                        aud.forceToMono = true;
                        aud.SaveAndReimport();
                        audios++;
                    }
                }
                else if (imp is ModelImporter model && model.meshCompression == ModelImporterMeshCompression.Off)
                {
                    model.meshCompression = ModelImporterMeshCompression.Medium;
                    model.SaveAndReimport();
                    models++;
                }
            }
        }
        finally { AssetDatabase.StopAssetEditing(); }
        Debug.Log($"[NativeBuild] compression settings: {textures} textures crunched ({bc1} of them DXT1 on Windows), {audios} vocal clips resampled to 22050 Hz, {models} models mesh-compressed");
    }

    // Bundles the app ships (with their dependencies): what the original boot loads (MainScene / RestartGame base bundles),
    // the login screen's preloads, the scenes and the FMOD master bank. Everything else comes from the in-app updater.
    static readonly string[] SnapshotBundles =
    {
        "assets/hotres/cfg.bundle", "assets/hotres/shaders.bundle", "assets/hotres/ui/ui_maincommon.bundle",
        "assets/hotres/ui/ui_common.bundle", "assets/hotres/materials.bundle", "assets/hotres/audio.bundle",
        "assets/hotres/ui/ui_active.bundle", "assets/hotres/ui/ui_sdk.bundle",
        "assets/hotres/fmod/master.bundle", "assets/hotres/fmod/master.strings.bundle", "scenes.bundle",
        // the login screen before the update check: its music bank and the sign-in background (from a run's log)
        "assets/hotres/music/music_login.bundle", "assets/hotres/sglpic/sglpic_bg/ui_lobby_signin_bg.bundle",
    };

    public static void BuildContent() => BuildContent(Arg("-contentVersion", DateTime.UtcNow.ToString("yyyyMMdd.HHmm")),
                                                      Arg("-gameServer"));

    // Content in the original 2.1 layout: <out>/<Platform>/Assetbundles/Android/ holds every file (bundles at their names,
    // the main manifest "Android", Game.dll.bytes, aot/, assetmap.tsv, server.txt, manifest.json) and updateFiles, the
    // original version list (line 0 = version, then path|md5|size|md5) that CheckDownloadMgr / DownloadMgr update from.
    // <out>/<Platform>/manifest.json is the shell's copy (version, minShell); <out>/<Platform>/snapshot.txt lists what an
    // app built from this content ships (BuildShell).
    static void BuildContent(string version, string server)
    {
        var target = EditorUserBuildSettings.activeBuildTarget;
        if (string.IsNullOrEmpty(server)) server = ConfigServerUrl(target);   // -gameServer > config.json > none (the client's own fallback)
        string outDir = Path.GetFullPath(Arg("-out", Path.Combine(BuildRoot, "cdn")));
        string root = Path.Combine(outDir, PlatformFolder(target));
        string dir = Path.Combine(root, "Assetbundles", "Android");
        if (Directory.Exists(root)) Directory.Delete(root, true);
        Directory.CreateDirectory(dir);

        // 1. hot-update code
        using (BuildTimer.Step("compile Game.dll")) CompileDllCommand.CompileDll(target);
        string dllDir = HybridCLR.SettingsUtil.GetHotUpdateDllsOutputDirByTarget(target);
        File.Copy(Path.Combine(dllDir, "Game.dll"), Path.Combine(dir, "Game.dll.bytes"));

        // 2. AOT metadata for generics used by hot code (IL2CPP); comes from the last shell build of this target
        var aot = new List<string>();
        using (BuildTimer.Step("aot metadata"))
        {
            string stripDir = HybridCLR.SettingsUtil.GetAssembliesPostIl2CppStripDir(target);
            string refs = "Assets/" + HybridCLRSettings.instance.outputAOTGenericReferenceFile;
            if (File.Exists(refs) && Directory.Exists(stripDir))
            {
                Directory.CreateDirectory(Path.Combine(dir, "aot"));
                foreach (Match m in Regex.Matches(File.ReadAllText(refs), "\"([\\w.]+\\.dll)\""))
                {
                    string src = Path.Combine(stripDir, m.Groups[1].Value);
                    if (!File.Exists(src)) continue;
                    string name = "aot/" + m.Groups[1].Value + ".bytes";
                    File.Copy(src, Path.Combine(dir, name), true);
                    aot.Add(name);
                }
            }
            else Debug.LogWarning("[NativeBuild] no AOT metadata yet (build the shell for this target first)");
        }

        // 3. bundles
        using (BuildTimer.Step("material keywords")) SyncMaterialKeywords();
        using (BuildTimer.Step("compression settings")) ApplyCompressionSettings();
        var map = (Dictionary<string, object>)MiniJson(File.ReadAllText(Path.Combine(ProjectDir, BundleMapFile)));
        // every asset is named by the lowercased path the original bundle listed it under (native/AssetNames.json where
        // the rip changed its extension: .wav -> .ogg, sprite .png -> .asset, .mp4 -> .m4v), which the game loads it by
        string namesFile = Path.Combine(ProjectDir, "AssetNames.json");
        var originalNames = File.Exists(namesFile)
            ? ((Dictionary<string, object>)MiniJson(File.ReadAllText(namesFile))).ToDictionary(kv => kv.Key, kv => (string)kv.Value)
            : new Dictionary<string, string>();
        var builds = map.Select(kv =>
        {
            string[] assets = ((List<object>)kv.Value).Cast<string>().ToArray();
            return new AssetBundleBuild
            {
                assetBundleName = kv.Key,
                assetNames = assets,
                // (not the scene bundle: scenes are loaded by name through SceneManager)
                addressableNames = assets.All(a => a.EndsWith(".unity")) ? null
                    : assets.Select(a => originalNames.TryGetValue(a.ToLowerInvariant(), out var o) ? o : a.ToLowerInvariant()).ToArray(),
            };
        }).ToArray();
        var tmp = Path.Combine(BuildRoot, "bundles", PlatformFolder(target) + "-out", ManifestName);
        Directory.CreateDirectory(tmp);
        AssetBundleManifest manifest;
        using (BuildTimer.Step("bundles (BuildAssetBundles)"))
            manifest = BuildPipeline.BuildAssetBundles(tmp, builds, BuildAssetBundleOptions.ChunkBasedCompression, target);
        if (manifest == null) throw new Exception("bundle build failed");
        using (BuildTimer.Step("copy bundles"))
            foreach (var b in manifest.GetAllAssetBundles().Append(ManifestName))
            {
                string dst = Path.Combine(dir, b);
                Directory.CreateDirectory(Path.GetDirectoryName(dst));
                File.Copy(Path.Combine(tmp, b), dst, true);
            }

        // 3a. asset -> bundle index (lowercased asset path, tab, bundle name) for AssetBundleManager: the game learns an
        //     asset's bundle only once that bundle is loaded, so an asset whose bundle no earlier step loaded was not found
        using (BuildTimer.Step("assetmap"))
            File.WriteAllLines(Path.Combine(dir, "assetmap.tsv"), builds.SelectMany(b => (b.addressableNames ?? b.assetNames.Select(a => a.ToLowerInvariant()).ToArray()).Select(a =>
                a + "\t" + b.assetBundleName)));

        // 3b. server address for the hot code (Revival.Game.RevivalConfig): -gameServer http://host:port
        if (server != null) File.WriteAllText(Path.Combine(dir, "server.txt"), server);

        // 4. what an app built from this content ships: the snapshot bundles with their dependencies, the main manifest,
        //    and the small files the shell installs into the update folder (code, AOT metadata, lists, server address)
        var snapBundles = new HashSet<string>();
        var stack = new Stack<string>(SnapshotBundles);
        while (stack.Count > 0)
        {
            string b = stack.Pop();
            if (!snapBundles.Add(b)) continue;
            foreach (string d in manifest.GetAllDependencies(b)) stack.Push(d);
        }
        var installFiles = new List<string> { "Game.dll.bytes", "assetmap.tsv", "updateFiles" };
        installFiles.AddRange(aot);
        if (server != null) installFiles.Add("server.txt");

        // 5. manifest.json (the shell's: version, lowest shell, code to start, files to install from the app)
        string downloadUrl = ConfigString("server", "downloadUrl") ?? "https://myturn.eclip5e.com/";
        string json = "{\n  \"version\": \"" + version + "\",\n  \"minShell\": " + Revival.Shell.Boot.ShellVersion + ",\n  \"downloadUrl\": \"" + downloadUrl + "\",\n" +
                      "  \"entryAssembly\": \"Game\",\n  \"entryType\": \"Revival.Game.Entry\",\n" +
                      "  \"aotMetadata\": [" + string.Join(", ", aot.Select(a => "\"" + a + "\"")) + "],\n" +
                      "  \"snapshotFiles\": [" + string.Join(", ", installFiles.Select(a => "\"" + a + "\"")) + "]\n}\n";
        File.WriteAllText(Path.Combine(dir, "manifest.json"), json);
        File.WriteAllText(Path.Combine(root, "manifest.json"), json);

        // 6. updateFiles: every file of the content (the in-app updater's list); the app's copy lists only what it ships
        List<string> lines;
        using (BuildTimer.Step("updateFiles + md5"))
        {
            lines = Directory.GetFiles(dir, "*", SearchOption.AllDirectories)
                .Select(p => p.Substring(dir.Length + 1).Replace('\\', '/'))
                .Where(n => n != "updateFiles").OrderBy(n => n, StringComparer.Ordinal)
                .Select(n => { string m = Md5(Path.Combine(dir, n)); return n + "|" + m + "|" + new FileInfo(Path.Combine(dir, n)).Length + "|" + m; })
                .ToList();
            File.WriteAllText(Path.Combine(dir, "updateFiles"), version + "\n" + string.Join("\n", lines) + "\n");
        }
        var snapshot = new HashSet<string>(snapBundles) { ManifestName, "manifest.json" };
        foreach (string f in installFiles) snapshot.Add(f);
        snapshot.Remove("updateFiles");
        File.WriteAllText(Path.Combine(root, "snapshot.txt"), version + "\n" +
            string.Join("\n", lines.Where(l => snapshot.Contains(l.Substring(0, l.IndexOf('|'))))) + "\n");
        long snapSize = lines.Where(l => snapshot.Contains(l.Substring(0, l.IndexOf('|')))).Sum(l => long.Parse(l.Split('|')[2]));
        Debug.Log($"[NativeBuild] content {version} for {target}: {lines.Count} files -> {dir}; the app ships {snapshot.Count} ({snapSize / 1048576} MB)");
    }

    [MenuItem("Revival/Build Shell (active target)")]
    public static void BuildShell()
    {
        var target = EditorUserBuildSettings.activeBuildTarget;
        string outDir = Path.GetFullPath(Arg("-out", Path.Combine(BuildRoot, "shell", PlatformFolder(target))));
        // CDN baked into the shell (Android has no command line): -cdn <url> > config.json (cdn.*Url) > Boot.DefaultCdn
        const string cdnFile = "Assets/Shell/Resources/shell_cdn.txt";
        string cdn = Arg("-cdn") ?? ConfigCdnUrl(target);
        if (cdn != null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(cdnFile));
            File.WriteAllText(cdnFile, cdn);
            AssetDatabase.ImportAsset(cdnFile);
        }
        else if (File.Exists(cdnFile)) AssetDatabase.DeleteAsset(cdnFile);
        ApplySplash();
        ApplyIcons();
        ApplyIdentity();
        // HybridCLR: AOT-stripped assemblies (for the content's AOT metadata), link.xml, bridges
        using (BuildTimer.Step("hybridclr generate")) PrebuildCommand.GenerateAll();

        // the content this app ships a snapshot of (built here, against this shell's AOT assemblies), into
        // StreamingAssets/Assetbundles/Android: the snapshot bundles + main manifest as they are, plus the files the shell
        // installs into the update folder; the app's updateFiles lists only these, so the in-app updater fetches the rest
        string version = Arg("-contentVersion", DateTime.UtcNow.ToString("yyyyMMdd.HHmm"));
        using (BuildTimer.Step("content")) BuildContent(version, Arg("-gameServer"));
        string contentRoot = Path.Combine(Path.GetFullPath(Arg("-out-content", Path.Combine(BuildRoot, "cdn"))), PlatformFolder(target));
        string contentDir = Path.Combine(contentRoot, "Assetbundles", "Android");
        string[] snapshot = File.ReadAllLines(Path.Combine(contentRoot, "snapshot.txt"));
        string streaming = Path.Combine(ProjectDir, "Assets", "StreamingAssets");
        string snapDir = Path.Combine(streaming, "Assetbundles", "Android");
        using (BuildTimer.Step("snapshot copy"))
        {
            if (Directory.Exists(streaming)) Directory.Delete(streaming, true);
            Directory.CreateDirectory(snapDir);
            foreach (string line in snapshot.Skip(1).Where(l => l.Length > 0))
            {
                string rel = line.Substring(0, line.IndexOf('|'));
                string dst = Path.Combine(snapDir, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dst));
                File.Copy(Path.Combine(contentDir, rel), dst, true);
            }
            File.WriteAllLines(Path.Combine(snapDir, "updateFiles"), snapshot);
            AssetDatabase.Refresh();
        }
#if UNITY_EDITOR_WIN
        // HybridCLR's AOT-strip step builds with "create Visual Studio solution" on; make sure the real build is an exe
        UnityEditor.WindowsStandalone.UserBuildSettings.createSolution = false;
#endif
        EditorUserBuildSettings.buildScriptsOnly = false;
        EditorUserBuildSettings.exportAsGoogleAndroidProject = false;
        string path = target == BuildTarget.Android ? Path.Combine(outDir, "MyTurnRevival.apk") : Path.Combine(outDir, "MyTurnRevival.exe");
        var opts = new BuildPlayerOptions
        {
            scenes = new[] { BootScene },
            locationPathName = path,
            target = target,
            options = Arg("-development") != null || Environment.GetCommandLineArgs().Contains("-development") ? BuildOptions.Development : BuildOptions.None,
        };
        UnityEditor.Build.Reporting.BuildReport report;
        try { using (BuildTimer.Step("player build")) report = BuildPipeline.BuildPlayer(opts); }
        finally
        {
            // the snapshot is in the app now; keep it out of the project
            Directory.Delete(streaming, true);
            if (File.Exists(streaming + ".meta")) File.Delete(streaming + ".meta");
            AssetDatabase.Refresh();
        }
        if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
            throw new Exception("shell build failed: " + report.summary.result);
        // what players get: the APK, or the player folder without IL2CPP's debug-symbol backup (report.summary.totalSize
        // counts neither correctly)
        long shipped = File.Exists(path) && path.EndsWith(".apk") ? new FileInfo(path).Length
            : new DirectoryInfo(Path.GetDirectoryName(path)).EnumerateFiles("*", SearchOption.AllDirectories)
                .Where(f => !f.FullName.Contains("_BackUpThisFolder_ButDontShipItWithYourGame")).Sum(f => f.Length);
        Debug.Log($"[NativeBuild] shell -> {path} ({shipped / 1048576} MB shipped) with the content {version} snapshot ({snapshot.Length - 1} files)");
    }

    // Minimal JSON reader for BundleMap.json (objects, arrays, strings).
    static object MiniJson(string s)
    {
        int i = 0;
        return Value(s, ref i);
    }

    static object Value(string s, ref int i)
    {
        while (char.IsWhiteSpace(s[i])) i++;
        if (s[i] == '{')
        {
            var d = new Dictionary<string, object>();
            i++;
            while (true)
            {
                while (char.IsWhiteSpace(s[i]) || s[i] == ',') i++;
                if (s[i] == '}') { i++; return d; }
                string k = (string)Value(s, ref i);
                while (char.IsWhiteSpace(s[i]) || s[i] == ':') i++;
                d[k] = Value(s, ref i);
            }
        }
        if (s[i] == '[')
        {
            var l = new List<object>();
            i++;
            while (true)
            {
                while (char.IsWhiteSpace(s[i]) || s[i] == ',') i++;
                if (s[i] == ']') { i++; return l; }
                l.Add(Value(s, ref i));
            }
        }
        if (s[i] == '"')
        {
            var sb = new System.Text.StringBuilder();
            i++;
            while (s[i] != '"')
            {
                if (s[i] == '\\') { i++; sb.Append(s[i] == 'n' ? '\n' : s[i] == 't' ? '\t' : s[i]); }
                else sb.Append(s[i]);
                i++;
            }
            i++;
            return sb.ToString();
        }
        // numbers / true / false / null (config.json): returned as the raw token text
        if (s[i] == '-' || (s[i] >= '0' && s[i] <= '9') || s[i] == 't' || s[i] == 'f' || s[i] == 'n')
        {
            int start = i;
            while (i < s.Length && (char.IsLetterOrDigit(s[i]) || s[i] == '-' || s[i] == '+' || s[i] == '.')) i++;
            return s.Substring(start, i - start);
        }
        throw new Exception("MiniJson: unexpected '" + s[i] + "' at " + i);
    }

    static string Md5(string path)
    {
        using (var s = File.OpenRead(path)) return string.Concat(MD5.Create().ComputeHash(s).Select(b => b.ToString("x2")));
    }
}
