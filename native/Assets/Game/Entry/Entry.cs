// Entry point of the hot-update assembly. The shell (Revival.Shell.Boot) calls Entry.Start with the newest installed
// Game.dll (the app's snapshot, or what the original in-app updater downloaded into the update folder).
// Starts the original game: loads our scene bundle and opens Scene_Main, whose MainScene (ported) does the original boot:
// managers, main manifest + base bundles, configs, Lua, server list, then Scene_Login.
// Test hooks: -autoLogin <s> presses the login button after <s> seconds (guest login, as a player would);
// -autoClick <Method> then calls that button handler on the lobby's UI (e.g. OnClickEnterShop, OnClickSetting);
// -shot <png> [-shotDelay <s>] [-quitAfterShot] [-dumpUI] saves a screenshot (and logs the canvases and layers).
// -autoClick steps: <Method>, <Type>.<Method>[:int][@n], ~<s> (wait), ?<Type> (wait for it), #<n> (save the next n frames).
using System;
using System.Collections;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Revival.Game
{
    public static class Entry
    {
        public const string GameCodeVersion = "p1-101";   // changes with this DLL; logged at start

        public const string SceneBundle = "scenes.bundle";
        public const string FirstScene = "Scene_Main";

        /// <summary>Update folder (persistentDataPath/Assetbundles/Android, the original's downloaded resources): code,
        /// lists and downloaded bundles. Bundles not downloaded are read from the app's snapshot (StreamingAssets).</summary>
        public static string HotDir { get; private set; }
        public static string ContentVersion { get; private set; }
        public static int ShellVersion { get; private set; }
        /// <summary>The CDN's content version (null when it was not reachable): what the original updater compares the
        /// installed ResVersion with (it took the server's resVersion, which belongs to the APK clients' CDN).</summary>
        public static string ServerContentVersion { get; internal set; }
        /// <summary>This platform's content on the CDN (".../native/StandaloneWindows64/"): the updater's resUrl.</summary>
        public static string ContentUrl { get; private set; }

        public static void Start(string hotDir, string contentVersion, int shellVersion, string serverContentVersion, string contentUrl)
        {
            // REVIVAL: the 2.1 code parses config numbers with the current culture (float.Parse("0.8") in the card texts,
            // SkillDescExpression). The 2018 player ran with the invariant culture; Unity 6 follows the device, so on a
            // German or French phone "0.8" read as 8 and Multi-Shot showed 10x its damage (live 2026-12-06). Invariant, as before.
            var invariant = System.Globalization.CultureInfo.InvariantCulture;
            System.Globalization.CultureInfo.DefaultThreadCurrentCulture = invariant;
            System.Globalization.CultureInfo.DefaultThreadCurrentUICulture = invariant;
            System.Globalization.CultureInfo.CurrentCulture = invariant;
            System.Globalization.CultureInfo.CurrentUICulture = invariant;
            HotDir = hotDir;
            ContentVersion = contentVersion;
            ShellVersion = shellVersion;
            ServerContentVersion = serverContentVersion;
            ContentUrl = contentUrl;
            Debug.Log($"[Game] content {contentVersion} (server {serverContentVersion ?? "-"}), code {GameCodeVersion}, shell {shellVersion}, server {RevivalConfig.Server}");
            var go = new GameObject("RevivalEntry");
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.AddComponent<GameRunner>();
            go.AddComponent<TextFit>();        // letters the fonts lack; words wider than their box
            go.AddComponent<ScreenAspect>();   // desktop: keep 16:9 across resizes and fullscreen
        }

        // a downloaded copy wins over the app's snapshot (as AssetBundleModel.GetResBasePath does for the game's bundles)
        public static AssetBundle LoadBundle(string name)
        {
            string path = Path.Combine(HotDir, name);
            return AssetBundle.LoadFromFile(File.Exists(path) ? path : Application.streamingAssetsPath + "/Assetbundles/Android/" + name);
        }

        /// <summary>Files whose update needs a new start of the app: the code is loaded once (HybridCLR cannot unload it),
        /// the scenes bundle stays loaded for the session, and the Lua scripts and config tables are read once at start
        /// (REVIVAL: an update of only those used to apply at the player's next start, so an in-game update changed nothing).</summary>
        public static bool NeedsAppRestart(string updatedFile) =>
            updatedFile == "Game.dll.bytes" || updatedFile.StartsWith("aot/") || updatedFile == SceneBundle
            || updatedFile == "assets/hotres/lua.bundle" || updatedFile == "assets/hotres/cfg.bundle";

        /// <summary>Start the app again (after the original updater downloaded new code): Windows starts the exe again
        /// with the same arguments, Android restarts the activity in a fresh process.</summary>
        /// <summary>Whether <see cref="RestartApp"/> can start the app again (Android); Windows players cannot: IL2CPP does
        /// not implement Process.Start (CreateProcess_internal / ShellExecuteEx_internal are IL2CPP_NOT_IMPLEMENTED_ICALL).</summary>
        public static bool CanRestartApp => Application.platform == RuntimePlatform.Android;

        public static void RestartApp()
        {
            Debug.Log("[Game] restarting the app for the updated code");
            PlayerPrefs.Save();
#if UNITY_ANDROID && !UNITY_EDITOR
            using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
            {
                string package = activity.Call<string>("getPackageName");
                // PlayerPrefs.Save leaves the write to Android (SharedPreferences.apply, written in the background) and the
                // process is killed below: commit() writes the preferences now (e.g. the updater's ResVersion; without it
                // the restarted app offered the finished update again)
                using (var prefs = activity.Call<AndroidJavaObject>("getSharedPreferences", package + ".v2.playerprefs", 0))
                using (var editor = prefs.Call<AndroidJavaObject>("edit"))
                {
                    editor.Call<bool>("commit");
                }
                using (var pm = activity.Call<AndroidJavaObject>("getPackageManager"))
                using (var intent = pm.Call<AndroidJavaObject>("getLaunchIntentForPackage", package))
                {
                    intent.Call<AndroidJavaObject>("addFlags", 0x10000000 | 0x00008000);   // NEW_TASK | CLEAR_TASK
                    activity.Call("startActivity", intent);
                }
            }
            using (var process = new AndroidJavaClass("android.os.Process"))
                process.CallStatic("killProcess", process.CallStatic<int>("myPid"));
#endif
        }
    }

    public class GameRunner : MonoBehaviour
    {
        IEnumerator Start()
        {
            // scenes use hot-update scripts, so they come from a bundle loaded after Game.dll (kept loaded for the session)
            var scenes = Entry.LoadBundle(Entry.SceneBundle);
            if (scenes == null) Debug.LogError("[Game] no " + Entry.SceneBundle);
            SceneManager.LoadScene(Entry.FirstScene);

            if (float.TryParse(Arg("-autoLogin"), out var loginAfter)) StartCoroutine(AutoLogin(loginAfter));
            StartCoroutine(WatchContent());
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-noHDR") >= 0) StartCoroutine(NoHdr());

            string shot = Arg("-shot");
            if (shot != null)
            {
                float delay = float.TryParse(Arg("-shotDelay"), out var d) ? d : 10f;
                yield return new WaitForSecondsRealtime(delay);
                // -hideFx <name>[,<name>...]: switch those particle renderers off before the shots (which effect draws what)
                string hide = Arg("-hideFx");
                if (hide != null)
                    foreach (var r in FindObjectsByType<ParticleSystemRenderer>(FindObjectsSortMode.None))
                        if (Array.IndexOf(hide.Split(','), r.name) >= 0) r.enabled = false;
                // -matFloat <material>:<property>=<value>: set a float on every renderer material of that name (shader tests)
                string mf = Arg("-matFloat");
                if (mf != null && mf.Contains(":") && mf.Contains("="))
                {
                    string matName = mf.Substring(0, mf.IndexOf(':')), prop = mf.Substring(mf.IndexOf(':') + 1, mf.IndexOf('=') - mf.IndexOf(':') - 1);
                    float value = float.Parse(mf.Substring(mf.IndexOf('=') + 1), System.Globalization.CultureInfo.InvariantCulture);
                    foreach (var r in FindObjectsByType<Renderer>(FindObjectsSortMode.None))
                        foreach (var m in r.sharedMaterials)
                            if (m && m.name == matName)
                            {
                                // a property starting with "_USE"/"UNITY_" and ending in "_ON" is a keyword: 0 = off, 1 = on
                                if (prop.EndsWith("_ON")) { if (value != 0) m.EnableKeyword(prop); else m.DisableKeyword(prop); }
                                else m.SetFloat(prop, value);
                                Debug.Log($"[Game] matFloat {matName}.{prop} = {value}");
                            }
                }
                // -shotEvery <s> -shotCount <n>: n shots <shot>_1.png .. _n.png, <s> seconds apart (follow a whole battle)
                int count = int.TryParse(Arg("-shotCount"), out var c0) ? c0 : 1;
                float every = float.TryParse(Arg("-shotEvery"), out var e0) ? e0 : 0f;
                for (int i = 1; i <= count; i++)
                {
                    if (i > 1) yield return new WaitForSecondsRealtime(every);
                    yield return new WaitForEndOfFrame();
                    string file = count > 1 ? Path.Combine(Path.GetDirectoryName(shot) ?? "", Path.GetFileNameWithoutExtension(shot) + "_" + i + Path.GetExtension(shot)) : shot;
                    // -batchmode (no window, for tests): there is no screen to read, so render the cameras into a texture
                    // the size the game lays itself out for (batch mode defaults to 1721x720: pass -screen-width/-screen-height)
                    var tex = Application.isBatchMode ? RenderCameras(Screen.width, Screen.height) : ScreenCapture.CaptureScreenshotAsTexture();
                    File.WriteAllBytes(file, tex.EncodeToPNG());
                    Destroy(tex);
                    Debug.Log($"[Game] screenshot {file} (screen {Screen.width}x{Screen.height}, cameras: {string.Join(", ", Array.ConvertAll(Camera.allCameras, c => c.name + " aspect " + c.aspect.ToString("0.00")))})");
                }
                if (Array.IndexOf(Environment.GetCommandLineArgs(), "-dumpUI") >= 0) DumpUI();
                if (Array.IndexOf(Environment.GetCommandLineArgs(), "-dumpFx") >= 0) DumpFx();
                if (Array.IndexOf(Environment.GetCommandLineArgs(), "-quitAfterShot") >= 0)
                    Application.Quit();
            }
        }

        /// <summary>REVIVAL: new content while the game runs. The old APK learned of it when it reconnected after a server
        /// restart (loginWeb's resVersion -> the original updater's "Game update" dialog); the port's content version is the
        /// CDN's, read once at start, and content can change without a server restart. Every 2 minutes this reads the CDN's
        /// manifest.json; a newer version (that this shell can run) is offered with that same dialog once the player is in the
        /// lobby (never in a battle or on another scene). A reconnect then also sees the new version (LoginModel takes it from
        /// Entry.ServerContentVersion).</summary>
        IEnumerator WatchContent()
        {
            if (string.IsNullOrEmpty(Entry.ContentUrl)) yield break;
            var version = new System.Text.RegularExpressions.Regex(@"""version""\s*:\s*""([^""]+)""");
            var minShell = new System.Text.RegularExpressions.Regex(@"""minShell""\s*:\s*(\d+)");
            string offered = null;
            while (true)
            {
                yield return new WaitForSecondsRealtime(120f);
                using (var req = UnityEngine.Networking.UnityWebRequest.Get(Entry.ContentUrl + "manifest.json?t=" + DateTime.UtcNow.Ticks))
                {
                    req.timeout = 15;
                    yield return req.SendWebRequest();
                    if (req.result != UnityEngine.Networking.UnityWebRequest.Result.Success) continue;
                    var v = version.Match(req.downloadHandler.text);
                    var ms = minShell.Match(req.downloadHandler.text);
                    if (!v.Success || (ms.Success && int.Parse(ms.Groups[1].Value) > Entry.ShellVersion)) continue;
                    Entry.ServerContentVersion = v.Groups[1].Value;
                }
                string latest = Entry.ServerContentVersion;
                if (latest == offered || PlayerPrefs.GetString("ResVersion") == latest) continue;
                var scenes = global::Game.UI.UIMgr.GameSceneManager.Instance;
                if (scenes == null || scenes.CurSceneType() != global::Game.UI.UIMgr.SceneType.HomeScene) continue;
                offered = latest;
                Debug.Log($"[Game] new content {latest} on the CDN: offering the update");
                global::Tools.Singleton<global::Game.Model.LoginModel>.Ref().resVersion = latest;
                new global::Game.Manager.Net.CheckDownloadMgr().Start(this);
            }
        }

        IEnumerator AutoLogin(float seconds)
        {
            yield return new WaitForSecondsRealtime(seconds);
            var layer = FindFirstObjectByType<global::Game.UI.Logic.LoginLayer>();
            Debug.Log("[Game] autoLogin: " + (layer != null ? "pressing start" : "no login layer"));
            if (layer != null) layer.OnClickStart();

            // -autoClick <Method>[,<Method>...]: once the lobby is up, call those button handlers one after another,
            // 3 s apart, each on the first active component that has it (as taps would). A parameter of the
            // component's own type gets the component (CommonCardItem.OnClick(CommonCardItem)); others get defaults.
            string clicks = Arg("-autoClick");
            if (clicks == null) yield break;
            global::Game.UI.Logic.UILobbyMainUILayer lobby = null;
            for (float t = 0; t < 60 && lobby == null; t += 0.5f)
            {
                yield return new WaitForSecondsRealtime(0.5f);
                lobby = FindFirstObjectByType<global::Game.UI.Logic.UILobbyMainUILayer>();
            }
            yield return new WaitForSecondsRealtime(2f);
            string[] steps = clicks.Split(',');
            for (int si = 0; si < steps.Length; si++)
            {
                string click = steps[si];
                // "~<s>": wait that many seconds before the next step (e.g. for a battle to end)
                if (click.StartsWith("~") && float.TryParse(click.Substring(1), out var wait)) { yield return new WaitForSecondsRealtime(wait); continue; }
                // "#<n>": save the next n frames as <-shot>_f<k>.png (to see what a step shows frame by frame, e.g. a pop-in)
                if (click.StartsWith("#") && int.TryParse(click.Substring(1), out var frames))
                {
                    string shotBase = Arg("-shot") ?? "burst.png";
                    for (int k = 1; k <= frames; k++)
                    {
                        yield return new WaitForEndOfFrame();
                        var tex = Application.isBatchMode ? RenderCameras(Screen.width, Screen.height) : ScreenCapture.CaptureScreenshotAsTexture();
                        File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(shotBase) ?? "", Path.GetFileNameWithoutExtension(shotBase) + "_f" + k + ".png"), tex.EncodeToPNG());
                        Destroy(tex);
                    }
                    continue;
                }
                // "?<Type>": wait (up to 10 min) until an active component of that type exists (e.g. ?UxBattleResultLayer)
                if (click.StartsWith("?"))
                {
                    string type = click.Substring(1);
                    for (float t = 0; t < 600 && !HasActive(type); t += 1f) yield return new WaitForSecondsRealtime(1f);
                    Debug.Log($"[Game] autoClick waited for {type}: {(HasActive(type) ? "there" : "timed out")}");
                    continue;
                }
                // "tap=<x>x<y>": a real tap at that screen point (fractions 0..1 from bottom-left): EventSystem raycast,
                // then pointer down / up / click on what is hit, as a mouse or finger would (logs every hit, top first)
                if (click.StartsWith("tap="))
                {
                    string[] xy = click.Substring(4).Split('x');
                    var ci = System.Globalization.CultureInfo.InvariantCulture;
                    Tap(new Vector2(float.Parse(xy[0], ci) * Screen.width, float.Parse(xy[1], ci) * Screen.height));
                    yield return new WaitForSecondsRealtime(3f);
                    continue;
                }
                if (!Click(click)) Debug.Log($"[Game] autoClick {click}: no active component has it");
                if (si + 1 < steps.Length && steps[si + 1].StartsWith("#")) continue;   // a frame burst starts right away
                yield return new WaitForSecondsRealtime(3f);
            }
        }

        // -noHDR (test): every camera renders LDR
        IEnumerator NoHdr()
        {
            while (true)
            {
                foreach (var c in Camera.allCameras) c.allowHDR = false;
                yield return null;
            }
        }

        static void Tap(Vector2 screenPos)
        {
            var es = UnityEngine.EventSystems.EventSystem.current;
            var sb = new System.Text.StringBuilder($"[Game] tap {screenPos} eventSystem={(es ? es.name + (es.isActiveAndEnabled ? "" : " (disabled)") + " module=" + (es.currentInputModule ? es.currentInputModule.GetType().Name : "none") : "none")}\n");
            if (es == null) { Debug.Log(sb.ToString()); return; }
            var data = new UnityEngine.EventSystems.PointerEventData(es) { position = screenPos, button = UnityEngine.EventSystems.PointerEventData.InputButton.Left };
            var hits = new System.Collections.Generic.List<UnityEngine.EventSystems.RaycastResult>();
            es.RaycastAll(data, hits);
            foreach (var h in hits)
            {
                var cv = h.gameObject.GetComponentInParent<Canvas>();
                sb.Append($"  hit {PathOf(h.gameObject.transform)} module={h.module?.GetType().Name} canvas={(cv ? cv.rootCanvas.name + " order " + cv.sortingOrder : "-")} depth={h.depth} sortLayer={h.sortingLayer} order={h.sortingOrder}").AppendLine();
            }
            // every graphic under the point and why a GraphicRaycaster would skip it
            foreach (var g in FindObjectsByType<UnityEngine.UI.Graphic>(FindObjectsSortMode.None))
            {
                if (!g.isActiveAndEnabled) continue;
                var cam = g.canvas ? (g.canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : g.canvas.worldCamera) : null;
                if (!RectTransformUtility.RectangleContainsScreenPoint(g.rectTransform, screenPos, cam)) continue;
                bool registered = g.canvas && UnityEngine.UI.GraphicRegistry.GetRaycastableGraphicsForCanvas(g.canvas).Contains(g);
                float groupAlpha = 1f; bool blocks = true, ignoreParent = false;
                for (var t = g.transform; t && !ignoreParent; t = t.parent)
                    foreach (var cg in t.GetComponents<CanvasGroup>()) { groupAlpha *= cg.alpha; blocks &= cg.blocksRaycasts; ignoreParent |= cg.ignoreParentGroups; }
                bool facing = cam == null || Vector3.Dot(cam.transform.forward, g.transform.forward) > 0;
                bool valid = g.Raycast(screenPos, cam);
                sb.Append($"  graphic {PathOf(g.transform)} {g.GetType().Name} raycastTarget={g.raycastTarget} depth={g.depth} cull={g.canvasRenderer.cull} canvas={(g.canvas ? g.canvas.name : "-")} registered={registered} blocksRaycasts={blocks} groupAlpha={groupAlpha:0.##} facingCam={facing} locationValid={valid} rot={g.transform.eulerAngles} lossyScale={g.transform.lossyScale}").AppendLine();
            }
            // what raycasters exist (a canvas without a GraphicRaycaster cannot be clicked at all)
            foreach (var c in FindObjectsByType<Canvas>(FindObjectsSortMode.None))
                if (c.isRootCanvas && c.isActiveAndEnabled)
                    sb.Append($"  canvas {c.name} mode={c.renderMode} cam={(c.worldCamera ? c.worldCamera.name : "-")} raycaster={(c.GetComponent<UnityEngine.UI.GraphicRaycaster>() ? "yes" : "NO")} order={c.sortingOrder}").AppendLine();
            Debug.Log(sb.ToString());
            if (hits.Count == 0) return;
            data.pointerCurrentRaycast = data.pointerPressRaycast = hits[0];
            GameObject target = hits[0].gameObject;
            data.pointerEnter = target;
            GameObject down = UnityEngine.EventSystems.ExecuteEvents.ExecuteHierarchy(target, data, UnityEngine.EventSystems.ExecuteEvents.pointerDownHandler);
            GameObject clickTarget = UnityEngine.EventSystems.ExecuteEvents.GetEventHandler<UnityEngine.EventSystems.IPointerClickHandler>(target);
            data.pointerPress = down ?? clickTarget; data.rawPointerPress = target; data.eligibleForClick = true;
            UnityEngine.EventSystems.ExecuteEvents.Execute(data.pointerPress, data, UnityEngine.EventSystems.ExecuteEvents.pointerUpHandler);
            if (clickTarget != null && clickTarget == data.pointerPress)
                UnityEngine.EventSystems.ExecuteEvents.Execute(clickTarget, data, UnityEngine.EventSystems.ExecuteEvents.pointerClickHandler);
            Debug.Log($"[Game] tap: down -> {(down ? PathOf(down.transform) : "-")}, click -> {(clickTarget ? PathOf(clickTarget.transform) : "-")}");
        }

        static string PathOf(Transform t) => t.parent ? PathOf(t.parent) + "/" + t.name : t.name;

        static bool HasActive(string type)
        {
            foreach (var mb in FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
                if (mb.isActiveAndEnabled && mb.GetType().Name == type) return true;
            return false;
        }

        // <Method> or <Type>.<Method> (e.g. CommonCardItem.OnClick); among several, the one highest up, then leftmost
        // on screen (the first card of a list)
        static bool Click(string step)
        {
            const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            // <...>:<int> passes that number as the first int parameter (UITabGroup.SelectTabIndex:2)
            // <...>@<n>: the n-th match on screen (0-based), e.g. CommonCardItem.OnClick@3
            int at = step.IndexOf('@');
            int nth = at > 0 && int.TryParse(step.Substring(at + 1), out var nv2) ? nv2 : 0;
            if (at > 0) step = step.Substring(0, at);
            int colon = step.IndexOf(':');
            int? number = colon > 0 && int.TryParse(step.Substring(colon + 1), out var nv) ? nv : (int?)null;
            if (colon > 0) step = step.Substring(0, colon);
            int dot = step.LastIndexOf('.');
            string type = dot > 0 ? step.Substring(0, dot) : null, method = dot > 0 ? step.Substring(dot + 1) : step;
            var all = FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None);
            Array.Sort(all, (a, b) =>
            {
                Vector3 pa = a.transform.position, pb = b.transform.position;
                return pa.y != pb.y ? pb.y.CompareTo(pa.y) : pa.x.CompareTo(pb.x);
            });
            foreach (var mb in all)
            {
                if (!mb.isActiveAndEnabled || (type != null && mb.GetType().Name != type)) continue;
                var m = Array.Find(mb.GetType().GetMethods(F), x => x.Name == method);
                if (m == null) continue;
                if (nth-- > 0) continue;
                var ps = m.GetParameters();
                var args = new object[ps.Length];
                for (int i = 0; i < ps.Length; i++)
                {
                    if (number != null && ps[i].ParameterType == typeof(int)) { args[i] = number.Value; number = null; continue; }
                    args[i] = ps[i].ParameterType.IsInstanceOfType(mb) ? mb
                        : ps[i].ParameterType.IsValueType ? Activator.CreateInstance(ps[i].ParameterType) : null;
                }
                Debug.Log($"[Game] autoClick {method} on {mb.GetType().Name} ({mb.name})");
                m.Invoke(mb, args);
                return true;
            }
            return false;
        }

        // -dumpFx: log every live particle system (count, scale, bounds, material, shader, enabled keywords)
        static void DumpFx()
        {
            var sb = new System.Text.StringBuilder("[Game] FX dump\n");
            foreach (var c in Camera.allCameras)
                sb.Append($"camera {c.name} ortho={c.orthographic} size={c.orthographicSize} fov={c.fieldOfView} near={c.nearClipPlane} far={c.farClipPlane} pos={c.transform.position} rot={c.transform.eulerAngles} depth={c.depth} hdr={c.allowHDR} mask={c.cullingMask}").AppendLine();
            foreach (var ps in FindObjectsByType<ParticleSystem>(FindObjectsSortMode.None))
            {
                var r = ps.GetComponent<ParticleSystemRenderer>();
                var m = r ? r.sharedMaterial : null;
                sb.Append($"{ps.name} alive={ps.particleCount} active={ps.gameObject.activeInHierarchy} lossyScale={ps.transform.lossyScale} ")
                  .Append(r ? $"renderer={r.enabled} bounds={r.bounds.size} layer={r.sortingLayerName}/{r.sortingOrder} " : "no renderer ")
                  .Append(m ? $"mat={m.name} shader={m.shader.name} supported={m.shader.isSupported} queue={m.renderQueue} keywords=[{string.Join(" ", Array.ConvertAll(m.enabledKeywords, k => k.name))}]" : "mat=-")
                  .AppendLine();
                if (r)
                {
                    var streams = new System.Collections.Generic.List<ParticleSystemVertexStream>();
                    r.GetActiveVertexStreams(streams);
                    var custom = new System.Collections.Generic.List<Vector4>();
                    int n = ps.GetCustomParticleData(custom, ParticleSystemCustomData.Custom1);
                    var parts = new ParticleSystem.Particle[ps.particleCount];
                    int pn = ps.GetParticles(parts);
                    var tf = ps.main.simulationSpace == ParticleSystemSimulationSpace.World ? null : ps.transform;
                    for (int pi = 0; pi < pn && pi < 6; pi++)
                    {
                        Vector3 w = tf ? tf.TransformPoint(parts[pi].position) : parts[pi].position;
                        sb.Append($"    particle world={w} size={parts[pi].GetCurrentSize(ps):0.00} age={parts[pi].startLifetime - parts[pi].remainingLifetime:0.0}/{parts[pi].startLifetime:0.0} custom1={(pi < n ? custom[pi].ToString("0.00") : "-")}").AppendLine();
                    }
                    sb.Append($"    streams=[{string.Join(" ", streams)}] custom1({n})=[{string.Join(" ", custom.ConvertAll(v => v.ToString("0.00")))}]").AppendLine();
                    if (m) sb.Append($"    shader instance {m.shader.GetInstanceID()} keywords in space {m.shader.keywordSpace.keywordCount}").AppendLine();
                    if (m)
                    {
                        sb.Append("    material");
                        foreach (string f in m.GetPropertyNames(MaterialPropertyType.Float)) sb.Append($" {f}={m.GetFloat(f):0.###}");
                        foreach (string t in m.GetTexturePropertyNames())
                        {
                            var tx = m.GetTexture(t);
                            if (tx) sb.Append($" {t}={tx.name}({tx.width}x{tx.height} {(tx as Texture2D)?.format} wrap={tx.wrapMode} filter={tx.filterMode} mips={tx.mipmapCount}) st={m.GetTextureScale(t)}");
                        }
                        sb.AppendLine();
                    }
                }
            }
            // every loaded shader object per name that occurs more than once (a stale copy can shadow the bundle's)
            var byName = new System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<Shader>>();
            foreach (var s in Resources.FindObjectsOfTypeAll<Shader>())
            {
                if (!byName.TryGetValue(s.name, out var l)) byName[s.name] = l = new System.Collections.Generic.List<Shader>();
                l.Add(s);
            }
            foreach (var kv in byName)
                if (kv.Value.Count > 1)
                    sb.Append($"shader {kv.Key}: {string.Join(", ", kv.Value.ConvertAll(s => s.GetInstanceID() + "(" + s.keywordSpace.keywordCount + " kw)"))}; Find -> {Shader.Find(kv.Key)?.GetInstanceID()}").AppendLine();
            Debug.Log(sb.ToString());
        }

        // -dumpUI: log every canvas and its direct children (active, scale, alpha), to see what a shot should contain
        static void DumpUI()
        {
            var sb = new System.Text.StringBuilder("[Game] UI dump\n");
            foreach (var c in FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (!c.isRootCanvas) continue;
                sb.Append($"canvas {c.name} active={c.gameObject.activeInHierarchy} mode={c.renderMode} cam={(c.worldCamera ? c.worldCamera.name : "-")} order={c.sortingOrder}\n");
                foreach (Transform t in c.transform)
                    DumpNode(sb, t, 1, t.name.StartsWith("UI_Lobby_Main") ? 2 : 14);
            }
            Debug.Log(sb.ToString());
        }

        static void DumpNode(System.Text.StringBuilder sb, Transform t, int depth, int maxDepth)
        {
            var g = t.GetComponent<CanvasGroup>();
            var cv = t.GetComponent<Canvas>();
            var gr = t.GetComponent<UnityEngine.UI.Graphic>();
            sb.Append(new string(' ', depth * 2)).Append($"{t.name} active={t.gameObject.activeSelf} layer={t.gameObject.layer} scale={t.localScale} pos={t.localPosition}")
              .Append(g ? $" groupAlpha={g.alpha}" : "").Append(cv ? $" canvas(override={cv.overrideSorting} order={cv.sortingOrder} layer={cv.sortingLayerName})" : "")
              .Append(gr ? $" {gr.GetType().Name}(color={gr.color} enabled={gr.enabled} mat={(gr.material ? gr.material.name + "/" + gr.material.shader.name : "-")}" +
                    (gr is UnityEngine.UI.Image im ? $" sprite={(im.sprite ? im.sprite.name + "[" + (im.sprite.texture ? im.sprite.texture.name + " " + im.sprite.texture.format + " " + im.sprite.textureRect : "no texture") + "]" : "-")}" : "") + ")" : "").AppendLine();
            if (depth >= maxDepth) return;
            foreach (Transform c in t) DumpNode(sb, c, depth + 1, maxDepth);
        }

        static Texture2D RenderCameras(int w, int h)
        {
            var rt = RenderTexture.GetTemporary(w, h, 24, RenderTextureFormat.ARGB32);
            var cams = Camera.allCameras;
            Array.Sort(cams, (a, b) => a.depth.CompareTo(b.depth));
            foreach (var cam in cams)
            {
                var prev = cam.targetTexture;
                cam.targetTexture = rt;
                cam.Render();
                cam.targetTexture = prev;
            }
            var old = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            RenderTexture.active = old;
            RenderTexture.ReleaseTemporary(rt);
            return tex;
        }

        static string Arg(string name)
        {
            var a = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(a, name);
            return i >= 0 && i + 1 < a.Length && !a[i + 1].StartsWith("-") ? a[i + 1] : null;
        }
    }
}
