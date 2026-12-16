// REVIVAL core: shared helpers for screens the revival builds in code. C# port of content/lua/RevivalUI.lua (the Lua file also
// holds RevivalHooks: RevivalHooks.cs here; and the Lua dev console, which is not ported: it ran Lua code sent by the server).
//
// Our screens are built from parts of the game's own prefabs: Template(path) loads a prefab (AssetBundleManager.LuaLoadPrefabNotPool),
// switches it off, parks it under a hidden holder and removes its C# screen logic, so only the look is left; Clone(part, parent)
// copies a part. Layer(name, dim, onBack) makes a full-screen layer of our own on top of everything.
//
// Names changed for C# only where a method would hide a UnityEngine type used in the same class: RevivalUI.Text(key) is LangText(key);
// Lua's Proto / Enum / TypeOf have no C# counterpart (messages are PbWriter / PbMsg, enums and types are plain C#).
//
// Note: inside namespace Revival.Game, "Game" means Revival.Game, so the game's classes come in through the aliases below.
using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using AssetBundleManager = global::Game.Manager.AssetBundleManager;
using AudioMgr = global::Game.Manager.AudioMgr;
using LanguageMgr = global::Game.Manager.LanguageMgr;
using LayerManager = global::Game.UI.UIMgr.LayerManager;
using ToastManage = global::Tools.ToastManage;

namespace Revival.Game.Core
{
    public static class RevivalUI
    {
        // ------------------------------------------------------------------------------------------------------- log, text
        public static void Log(string tag, string msg)
        {
            Debug.Log("[" + tag + "] " + msg);
        }

        static void Log(string msg)
        {
            Log("RevivalUI", msg);
        }

        const string ProbeKey = "UI_Battle_ResultInfoLayer_Prefab_5";   // "Ranked" in the four Cfg_Language columns

        /// <summary>Cfg_Language text in the client language; null when the key is missing (Lua: RevivalUI.Text).</summary>
        public static string LangText(string key)
        {
            try
            {
                string s = LanguageMgr.Language(key);
                if (!string.IsNullOrEmpty(s) && s != key)
                {
                    return s;
                }
            }
            catch (Exception)
            {
            }
            return null;
        }

        /// <summary>"zh" | "zht" | "ja" | "en" (| whatever Cfg_Language row RevivalLang names): the client's text language.</summary>
        public static string Lang()
        {
            string own = LangText("RevivalLang");
            if (own != null)
            {
                return own;
            }
            string probe = LangText(ProbeKey);
            if (probe == "排位赛")
            {
                return "zh";
            }
            if (probe == "排位賽")
            {
                return "zht";
            }
            if (probe == "ランク戦")
            {
                return "ja";
            }
            return "en";
        }

        /// <summary>A text from a { lang: { name: text } } table in the client language, English as the fallback, the name last.</summary>
        public static string Pick(Dictionary<string, Dictionary<string, string>> texts, string name)
        {
            Dictionary<string, string> en;
            texts.TryGetValue("en", out en);
            Dictionary<string, string> t;
            if (!texts.TryGetValue(Lang(), out t))
            {
                t = en;
            }
            string s;
            if (t != null && t.TryGetValue(name, out s))
            {
                return s;
            }
            if (en != null && en.TryGetValue(name, out s))
            {
                return s;
            }
            return name;
        }

        // --------------------------------------------------------------------------------------------------------- objects
        /// <summary>The first active GameObject found by one of the names (GameObject.Find).</summary>
        public static GameObject Find(params string[] names)
        {
            for (int i = 0; i < names.Length; i++)
            {
                GameObject go = GameObject.Find(names[i]);
                if (go != null)
                {
                    return go;
                }
            }
            return null;
        }

        /// <summary>A direct child by name; the client renames some objects at runtime ("Text" -> "Text_AutoReSize"), so name + "_*" counts too.</summary>
        public static Transform Child(Transform tr, string name)
        {
            if (tr == null)
            {
                return null;
            }
            Transform c = tr.Find(name);
            if (c != null)
            {
                return c;
            }
            string prefix = name + "_";
            for (int k = 0; k < tr.childCount; k++)
            {
                Transform x = tr.GetChild(k);
                if (x.name.StartsWith(prefix, StringComparison.Ordinal))
                {
                    return x;
                }
            }
            return null;
        }

        /// <summary>A path of Child steps ("Panel/Bg/Text"); null when a step is missing.</summary>
        public static Transform Path(Transform tr, string path)
        {
            string[] parts = path.Split(new char[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                tr = Child(tr, parts[i]);
                if (tr == null)
                {
                    return null;
                }
            }
            return tr;
        }

        /// <summary>Sets the Text of tr (or of its child `name`, a Path); nothing when it is missing or already shows str.</summary>
        public static void SetText(Transform tr, string name, string str)
        {
            Transform t = string.IsNullOrEmpty(name) ? tr : Path(tr, name);
            if (t == null)
            {
                return;
            }
            Text txt = t.GetComponent<Text>();
            if (txt != null && txt.text != str)
            {
                txt.text = str;
            }
        }

        /// <summary>LanguageTextTools writes its language text into the Text again and again: removes it from tr and its children.</summary>
        public static void StripLang(Transform tr)
        {
            LanguageTextTools[] comps = tr.gameObject.GetComponentsInChildren<LanguageTextTools>(true);
            for (int i = 0; i < comps.Length; i++)
            {
                if (comps[i] != null)
                {
                    UnityEngine.Object.Destroy(comps[i]);
                }
            }
        }

        /// <summary>Replaces the whole click event of a Button: persistent (inspector) listeners go too. Errors in fn are logged.</summary>
        public static void OnClick(Component btn, Action fn)
        {
            if (btn == null)
            {
                return;
            }
            Button b = btn.GetComponent<Button>();   // a Transform, any component of the object, or the Button itself
            if (b == null)
            {
                return;
            }
            b.onClick = new Button.ButtonClickedEvent();
            b.onClick.AddListener(delegate
            {
                try
                {
                    fn();
                }
                catch (Exception e)
                {
                    Log("click: " + e);
                }
            });
        }

        public static void OnClick(GameObject btn, Action fn)
        {
            if (btn != null)
            {
                OnClick(btn.transform, fn);
            }
        }

        /// <summary>The game's toast; its panel is a root canvas of its own at order 0, under our screens: lifted above them.</summary>
        public static void Toast(string s)
        {
            try
            {
                ToastManage.MakeUIText(s);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[RevivalUI] toast: " + e.Message);
            }
            try
            {
                GameObject go = GameObject.Find("UI_Common_Toast_ToastPanel_Prefab(Clone)");
                if (go == null)
                {
                    return;
                }
                Canvas cv = go.GetComponent<Canvas>();
                if (cv != null && cv.sortingOrder < 30000)
                {
                    cv.sortingOrder = 30000;
                }
            }
            catch (Exception)
            {
            }
        }

        public static void OpenURL(string url)
        {
            try
            {
                Application.OpenURL(url);
            }
            catch (Exception e)
            {
                Debug.LogWarning("[RevivalUI] OpenURL: " + e.Message);
            }
        }

        /// <summary>The game's button click sound (AudioMgr.PlayEffect("Btn001")).</summary>
        public static void PlayClick()
        {
            try
            {
                AudioMgr.PlayEffect(MapDefine.CommonSound.Btn001);
            }
            catch (Exception)
            {
            }
        }

        // ------------------------------------------------------------------------------------------------------- messages
        /// <summary>RevivalUI.Send(id, ...): see RevivalMsgs.Send (no loading icon).</summary>
        public static void Send(int id, PbWriter body)
        {
            RevivalMsgs.Send(id, body);
        }

        public static void Send(int id)
        {
            RevivalMsgs.Send(id);
        }

        /// <summary>RevivalUI.On(response, fn): see RevivalMsgs.On.</summary>
        public static void On(int id, PbHandler fn)
        {
            RevivalMsgs.On(id, fn);
        }

        // ------------------------------------------------------------------------------------------------------ building UI
        static GameObject _holder;
        static readonly Dictionary<string, GameObject> Templates = new Dictionary<string, GameObject>();

        /// <summary>The hidden object the loaded template prefabs are parked under.</summary>
        public static GameObject Holder()
        {
            if (_holder != null)
            {
                return _holder;
            }
            GameObject go = new GameObject("RevivalUI_Templates");
            go.SetActive(false);
            UnityEngine.Object.DontDestroyOnLoad(go);
            _holder = go;
            return go;
        }

        /// <summary>Removes the C# screen logic of a (switched off) copy: Game.* / Tools.* behaviours except the layout helpers
        /// Tools.UIResolutionAdapt and Tools.AutoScaleText; UnityEngine ones (Button, Text, ScrollRect...) stay.</summary>
        public static void StripCS(GameObject go)
        {
            MonoBehaviour[] comps = go.GetComponentsInChildren<MonoBehaviour>(true);
            for (int i = 0; i < comps.Length; i++)
            {
                MonoBehaviour c = comps[i];
                if (c == null)
                {
                    continue;
                }
                string tn = c.GetType().FullName;
                if (tn.StartsWith("UnityEngine", StringComparison.Ordinal) || tn == "Tools.UIResolutionAdapt" || tn == "Tools.AutoScaleText")
                {
                    continue;
                }
                UnityEngine.Object.DestroyImmediate(c);
            }
        }

        /// <summary>A prefab path ("Assets/HotRes/UI/...prefab") as a switched-off, logic-free template; null when it cannot be loaded.</summary>
        public static GameObject Template(string path)
        {
            GameObject t;
            if (Templates.TryGetValue(path, out t) && t != null)
            {
                return t;
            }
            GameObject go = null;
            try
            {
                go = AssetBundleManager.Instance.LuaLoadPrefabNotPool(path);
            }
            catch (Exception e)
            {
                Log("template " + path + ": " + e.Message);
                return null;
            }
            if (go == null)
            {
                Log("template " + path + ": not found");
                return null;
            }
            go.SetActive(false);
            go.transform.SetParent(Holder().transform, false);
            StripCS(go);
            Templates[path] = go;
            return go;
        }

        /// <summary>A copy of `tr` (any transform, e.g. a template part) under `parent`, keeping its local layout; switched on.</summary>
        public static Transform Clone(Transform tr, Transform parent, string name = null)
        {
            GameObject go = UnityEngine.Object.Instantiate(tr.gameObject);
            go.transform.SetParent(parent, false);
            if (name != null)
            {
                go.name = name;
            }
            go.SetActive(true);
            return go.transform;
        }

        public static RectTransform RT(Transform tr)
        {
            return tr.GetComponent<RectTransform>();
        }

        /// <summary>Centre anchors, position x, y, and the size w x h.</summary>
        public static void Place(Transform tr, float x, float y, float w, float h)
        {
            Place(tr, x, y);
            RT(tr).sizeDelta = new Vector2(w, h);
        }

        /// <summary>Centre anchors and position x, y (the size stays).</summary>
        public static void Place(Transform tr, float x, float y)
        {
            RectTransform rt = RT(tr);
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(x, y);
        }

        /// <summary>Fill the parent.</summary>
        public static void Stretch(Transform tr)
        {
            RectTransform rt = RT(tr);
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.offsetMin = new Vector2(0f, 0f);
            rt.offsetMax = new Vector2(0f, 0f);
        }

        /// <summary>A Text copy styled from `tmpl` (a Text part): new text, size (0 = the template's), alignment. Its children are removed.
        /// Returns the Text (.rectTransform is its transform).</summary>
        public static Text Label(Transform tmpl, Transform parent, string str, float x, float y, float w, float h, int size = 0, TextAnchor align = TextAnchor.MiddleCenter)
        {
            Transform tr = Clone(tmpl, parent, "Label");
            for (int k = tr.childCount - 1; k >= 0; k--)
            {
                UnityEngine.Object.Destroy(tr.GetChild(k).gameObject);
            }
            Place(tr, x, y, w, h);
            Text t = tr.GetComponent<Text>();
            t.text = str;
            if (size != 0)
            {
                t.fontSize = size;
            }
            t.alignment = align;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            return t;
        }

        /// <summary>The same with a colour.</summary>
        public static Text Label(Transform tmpl, Transform parent, string str, float x, float y, float w, float h, int size, TextAnchor align, Color color)
        {
            Text t = Label(tmpl, parent, str, x, y, w, h, size, align);
            t.color = color;
            return t;
        }

        /// <summary>A plain rectangle (Image without sprite) in a colour: bars, plates, dividers. Default colour: 30% black.</summary>
        public static Image Rect(Transform parent, string name, float x, float y, float w, float h)
        {
            return Rect(parent, name, x, y, w, h, new Color(0f, 0f, 0f, 0.3f));
        }

        public static Image Rect(Transform parent, string name, float x, float y, float w, float h, Color color)
        {
            GameObject go = new GameObject(name ?? "Rect", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            Place(go.transform, x, y, w, h);
            Image img = go.AddComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
            return img;
        }

        /// <summary>An empty RectTransform box.</summary>
        public static RectTransform Box(Transform parent, string name, float x, float y, float w, float h)
        {
            GameObject go = new GameObject(name ?? "Box", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            Place(go.transform, x, y, w, h);
            return (RectTransform)go.transform;
        }

        /// <summary>A progress bar: dark track and a fill from the left (value 0..1). Returns the track; fill = its fill Image.</summary>
        public static RectTransform Bar(Transform parent, float x, float y, float w, float h, float value, Color fillColor, out Image fill)
        {
            Image track = Rect(parent, "Bar", x, y, w, h, new Color(0.16f, 0.08f, 0.03f, 0.85f));
            fill = Rect(track.transform, "Fill", 0f, 0f, w, h, fillColor);
            RectTransform rt = fill.rectTransform;
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(Mathf.Clamp01(value), 1f);
            rt.offsetMin = new Vector2(0f, 0f);
            rt.offsetMax = new Vector2(0f, 0f);
            return track.rectTransform;
        }

        /// <summary>The same with the gold fill the Lua default used.</summary>
        public static RectTransform Bar(Transform parent, float x, float y, float w, float h, float value)
        {
            Image fill;
            return Bar(parent, x, y, w, h, value, new Color(0.95f, 0.72f, 0.25f, 1f), out fill);
        }

        /// <summary>A vertical scrolling list at x, y (w x h); returns the content transform to fill (children laid out top to bottom with
        /// `spacing`; each child needs a LayoutElement height or its own size). Mask + ScrollRect are wrapped; the layout parts too.</summary>
        public static RectTransform ScrollList(Transform parent, float x, float y, float w, float h, float spacing, out ScrollRect scroll)
        {
            RectTransform view = Box(parent, "Scroll", x, y, w, h);
            Image vimg = view.gameObject.AddComponent<Image>();
            vimg.color = new Color(1f, 1f, 1f, 0.004f);   // catches drags; the Mask needs a graphic
            Mask mask = view.gameObject.AddComponent<Mask>();
            mask.showMaskGraphic = false;
            RectTransform content = Box(view, "Content", 0f, 0f, w, h);
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.anchoredPosition = new Vector2(0f, 0f);
            content.sizeDelta = new Vector2(0f, 0f);
            VerticalLayoutGroup vl = content.gameObject.AddComponent<VerticalLayoutGroup>();
            vl.spacing = spacing;
            vl.childAlignment = TextAnchor.UpperCenter;
            vl.childControlHeight = false;
            vl.childControlWidth = false;
            vl.childForceExpandHeight = false;
            vl.childForceExpandWidth = false;
            ContentSizeFitter fit = content.gameObject.AddComponent<ContentSizeFitter>();
            fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            ScrollRect sr = view.gameObject.AddComponent<ScrollRect>();
            sr.content = content;
            sr.horizontal = false;
            sr.vertical = true;
            sr.movementType = ScrollRect.MovementType.Elastic;
            sr.scrollSensitivity = 30f;
            scroll = sr;
            return content;
        }

        public static RectTransform ScrollList(Transform parent, float x, float y, float w, float h)
        {
            ScrollRect sr;
            return ScrollList(parent, x, y, w, h, 8f, out sr);
        }

        /// <summary>A list item of height h for a ScrollList; width = the list's (its view's width) unless given.</summary>
        public static RectTransform Item(Transform content, float h)
        {
            return Item(content, h, RT(content.parent).sizeDelta.x);
        }

        public static RectTransform Item(Transform content, float h, float w)
        {
            RectTransform tr = Box(content, "Item", 0f, 0f, w, h);
            LayoutElement le = tr.gameObject.AddComponent<LayoutElement>();
            le.preferredHeight = h;
            le.minHeight = h;
            return tr;
        }

        static Transform RootCanvas()
        {
            LayerManager lm = LayerManager.GetInstance();
            return lm != null ? lm.GetRootCanvas() : null;
        }

        /// <summary>The top sorting order among the open screens (each screen is a Canvas child of the root canvas, 10 apart);
        /// ours (names starting with "Revival") do not count.</summary>
        public static int TopOrder()
        {
            Transform root = RootCanvas();
            int top = 0;
            if (root == null)
            {
                return top;
            }
            for (int k = 0; k < root.childCount; k++)
            {
                Transform c = root.GetChild(k);
                Canvas cv = c.GetComponent<Canvas>();
                if (cv != null && cv.overrideSorting && cv.sortingOrder > top && !c.name.StartsWith("Revival", StringComparison.Ordinal))
                {
                    top = cv.sortingOrder;
                }
            }
            return top;
        }

        /// <summary>A new screen of our own on top of everything: full-screen dim (taps on it call onBack, if given) with its own Canvas
        /// and GraphicRaycaster, like the game's layers. Name it "Revival..." so TopOrder skips it. Null when the UI is not up yet.</summary>
        public static GameObject Layer(string name, float dim = 0.6f, Action onBack = null)
        {
            Transform root = RootCanvas();
            if (root == null)
            {
                Log("layer " + name + ": no root canvas");
                return null;
            }
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.layer = root.gameObject.layer;
            go.transform.SetParent(root, false);
            Stretch(go.transform);
            Canvas cv = go.AddComponent<Canvas>();
            cv.overrideSorting = true;
            // +5, not +10: a screen the game opens later (the award popup, a dialog) gets the next step of 10 and lands on top of ours;
            // and above our own open layers (a dialog over our screen: the same order let taps through to the screen below)
            int order = TopOrder() + 5;
            for (int k = 0; k < root.childCount; k++)
            {
                Transform c = root.GetChild(k);
                Canvas ocv = c.GetComponent<Canvas>();
                if (ocv != null && c.gameObject != go && c.name.StartsWith("Revival", StringComparison.Ordinal) && ocv.sortingOrder >= order)
                {
                    order = ocv.sortingOrder + 1;
                }
            }
            cv.sortingOrder = order;
            go.AddComponent<GraphicRaycaster>();
            Image img = go.AddComponent<Image>();
            img.color = new Color(0f, 0f, 0f, dim);
            if (onBack != null)
            {
                Button b = go.AddComponent<Button>();
                b.transition = Selectable.Transition.None;
                OnClick(b, onBack);
            }
            return go;
        }

        /// <summary>The tree under a transform as text, for logs: Log("x", RevivalUI.Tree(go.transform, 3)).</summary>
        public static string Tree(Transform tr, int depth = 2)
        {
            StringBuilder sb = new StringBuilder();
            AppendTree(sb, tr, depth, "");
            return sb.ToString();
        }

        static void AppendTree(StringBuilder sb, Transform tr, int depth, string indent)
        {
            if (sb.Length > 0)
            {
                sb.Append('\n');
            }
            sb.Append(indent).Append(tr.name);
            if (!tr.gameObject.activeSelf)
            {
                sb.Append(" (off)");
            }
            if (depth > 0)
            {
                for (int k = 0; k < tr.childCount; k++)
                {
                    AppendTree(sb, tr.GetChild(k), depth - 1, indent + "  ");
                }
            }
        }

        // ---------------------------------------------------------------------------------------------- small UI fixes
        // Long English names in labels the layout sized for short Chinese ones. FitWidth scales a label down to `room` (its own
        // units) and shifts it so the edge it hangs from stays put (keepRight: the right edge, else the left one); back to full size
        // when it fits.
        sealed class FitBase
        {
            public float X;
            public float Y;
        }

        static readonly Dictionary<Transform, FitBase> FitBases = new Dictionary<Transform, FitBase>();

        static FitBase BaseOf(Transform tr, RectTransform rt)
        {
            FitBase b;
            if (!FitBases.TryGetValue(tr, out b))
            {
                b = new FitBase();
                b.X = rt.anchoredPosition.x;
                b.Y = rt.anchoredPosition.y;
                FitBases[tr] = b;
            }
            return b;
        }

        public static void FitWidth(Transform tr, float room, bool keepRight)
        {
            RectTransform rt = RT(tr);
            float w = rt.sizeDelta.x;
            float s = (w > room && room > 40f) ? room / w : 1f;
            if (Mathf.Abs(tr.localScale.x - s) <= 0.001f)
            {
                return;
            }
            FitBase b = BaseOf(tr, rt);
            tr.localScale = new Vector3(s, s, 1f);
            float shift = keepRight ? (1f - rt.pivot.x) * w * (1f - s) : -rt.pivot.x * w * (1f - s);
            rt.anchoredPosition = new Vector2(b.X + shift, b.Y);
        }

        // left and right edge (world x) of a label
        static void Edges(Transform tr, out float left, out float right)
        {
            RectTransform rt = RT(tr);
            float w = rt.sizeDelta.x * tr.lossyScale.x;
            left = tr.position.x - rt.pivot.x * w;
            right = left + w;
        }

        // Profile > Battle log / Recent: the opponent's name (a PlayerName label under PlayerNameRoot, right-aligned, growing to the
        // left) ran into the time ("8h agBack-End Dev Turned Street Racer"): fit between the time and the row's right edge.
        static readonly string[] ProfileNames = { "UI_Lobby_MainProfileLayer_Prefab", "UI_Lobby_MainProfileLayer_Prefab(Clone)", "UI_NewProfileLayer_Prefab", "UI_NewProfileLayer_Prefab(Clone)" };

        static void FitNames(Transform t)
        {
            if (!t.gameObject.activeInHierarchy)
            {
                return;
            }
            Transform time = t.Find("Time_AutoReSize");
            Transform root = t.Find("PlayerNameRoot");
            if (time != null && root != null)
            {
                Transform pn = root.childCount > 0 ? root.GetChild(0) : null;
                if (pn != null)
                {
                    FitWidth(pn, (root.position.x - time.position.x) / root.lossyScale.x - 12f, true);
                }
                return;
            }
            for (int k = 0; k < t.childCount; k++)
            {
                FitNames(t.GetChild(k));
            }
        }

        public static void FixBattleLogNames()
        {
            GameObject layer = Find(ProfileNames);
            if (layer != null)
            {
                FitNames(layer.transform);
            }
        }

        // The battle result screen: (1) the players' names in the header ran into the WIN / DEFEAT emblem (long AI names): fit into
        // their Name box, the left one hangs from its left edge, the right one from its right edge; (2) Continue covered the Follow
        // button (Respect / Follow sit at a fixed spot right of the middle): the pair moves left until it clears Continue.
        static readonly string[] ResultNames = { "UI_Battle_ResultInfoLayer_Prefab", "UI_Battle_ResultInfoLayer_Prefab(Clone)" };

        public static void FixResultScreen()
        {
            GameObject layer = Find(ResultNames);
            if (layer == null)
            {
                return;
            }
            Transform panel = layer.transform.Find("Panel");
            if (panel == null)
            {
                return;
            }
            string[] sides = { "PanelLeft", "PanelRight" };
            for (int i = 0; i < sides.Length; i++)
            {
                Transform box = panel.Find(sides[i] + "/PanelHeroInfo/Name");
                Transform root = box != null ? box.Find("PlayerNameRoot") : null;
                Transform pn = (root != null && root.childCount > 0) ? root.GetChild(0) : null;
                if (pn != null)
                {
                    float l, r;
                    Edges(box, out l, out r);
                    FitWidth(pn, (r - l) / root.lossyScale.x - 40f, i == 1);   // 40: clear of the emblem's points
                }
            }
            Transform social = panel.Find("PanelBottom/Social");
            Transform exit = panel.Find("BtnExit");
            if (social != null && exit != null && social.gameObject.activeInHierarchy)
            {
                RectTransform rt = RT(social);
                FitBase b = BaseOf(social, rt);
                rt.anchoredPosition = new Vector2(b.X, b.Y);
                float sl, sr, el, er;
                Edges(social, out sl, out sr);
                Edges(exit, out el, out er);
                float over = (sr - el) / social.lossyScale.x + 16f;
                if (over > 0f)
                {
                    rt.anchoredPosition = new Vector2(b.X - over, b.Y);
                }
            }
        }

        static readonly List<Action> Fixes = new List<Action>();
        static bool _fixError;

        /// <summary>Adds a fix to the list RunFixes runs every 0.5 s (once the Lua side is gone, see RevivalUiModule).</summary>
        public static void AddFix(Action fix)
        {
            if (fix != null)
            {
                Fixes.Add(fix);
            }
        }

        /// <summary>Runs every fix; one that throws does not stop the others (logged once).</summary>
        public static void RunFixes()
        {
            for (int i = 0; i < Fixes.Count; i++)
            {
                try
                {
                    Fixes[i]();
                }
                catch (Exception e)
                {
                    if (!_fixError)
                    {
                        _fixError = true;
                        Log("fix: " + e);
                    }
                }
            }
            if (FitBases.Count > 64)
            {
                List<Transform> gone = new List<Transform>();
                foreach (KeyValuePair<Transform, FitBase> kv in FitBases)
                {
                    if (kv.Key == null)
                    {
                        gone.Add(kv.Key);
                    }
                }
                for (int i = 0; i < gone.Count; i++)
                {
                    FitBases.Remove(gone[i]);
                }
            }
        }

        static RevivalUI()
        {
            Fixes.Add(FixBattleLogNames);
            Fixes.Add(FixResultScreen);
        }

        /// <summary>Starts the 0.5 s fix timer (RevivalUiModule, once the Lua RevivalUI is gone: two copies would both shift a label).</summary>
        internal static void StartFixes()
        {
            RevivalLoop.Every(0.5f, RunFixes);
        }
    }

    /// <summary>RevivalUI.OnInit: the screen fixes. They run only when the Lua RevivalUI is not running: it keeps its own copy of each
    /// label's original position, so two copies working on one label would add their shifts.</summary>
    [RevivalModule(Order = -1000)]
    sealed class RevivalUiModule : RevivalModule
    {
        public override string Name
        {
            get { return "RevivalUI"; }
        }

        public override void OnInit()
        {
            RevivalUI.StartFixes();
            RevivalUI.Log("RevivalUI", "ready");
        }
    }
}
