// REVIVAL: Home character. C# port of content/lua/HomeHero.lua (the Lua file stays on disk until the last cut-over step).
// Our own feature (no original build has it): the lobby shows a hero painting next to the tavern UI, and the player picks the
// hero and an owned skin. Stored on the server (server/src/homehero.ts, messages 9101/9102).
//
// A screen hook (RevivalHooks.LayerEnter, UI_Lobby_Main_Prefab) adds the painting to each new lobby instance, so nothing pops in;
// the 0.5 s timer of the Lua version stays as a fallback (it also finds a lobby that was open before the module started). The
// textures come from AssetBundleManager (LuaLoadTexture / LuaLoadSprite).
//
// Messages (revival-only ids 9100-9199; schema as the server's proto text, field numbers by hand):
//   9101 request { reserved = 1 }                -> response { heroId = 1, skinId = 2, heroes = 3 (repeated HomeHeroOwned) }
//        HomeHeroOwned { heroId = 1, nameKey = 2, skins = 3 (repeated HomeHeroSkin) }
//        HomeHeroSkin  { skinId = 1, nameKey = 2, tex = 3 }
//   9102 request { heroId = 1, skinId = 2 }      -> response { heroId = 1, skinId = 2, ok = 3 }
using System;
using System.Collections.Generic;
using Revival.Game.Core;
using UnityEngine;
using UnityEngine.UI;
using AssetBundleManager = global::Game.Manager.AssetBundleManager;
using AudioMgr = global::Game.Manager.AudioMgr;

namespace Revival.Game.Lobby
{
    [RevivalModule(Order = 200)]
    public sealed class HomeHero : RevivalModule
    {
        static readonly string[] LobbyNames = { "UI_Lobby_Main_Prefab(Clone)", "UI_Lobby_Main_Prefab" };
        const string LobbyLayer = "UI_Lobby_Main_Prefab";   // the name RevivalHooks reports (no "(Clone)")
        const string ViewName = "RevivalHomeHero";
        const string PickerName = "RevivalHomeHeroPicker";
        // lobby layout (canvas units; the lobby is 720 high): the painting stands on the floor between the left buttons and the
        // right panel. The texture is the whole 1024x1024 CharL painting (feet at the bottom edge).
        const float HeroSize = 680f;
        const float HeroX = -110f;
        const float HeroY = -8f;
        const float HeroXPicking = -330f;   // moved left while the picker covers the right side
        // idle "squish" like the heroes on the battle board: a slow breathing scale, anchored at the feet (pivot bottom centre)
        const double SquishPeriod = 2.6;    // seconds per breath
        const float SquishY = 0.015f;       // up to 1.5 % taller ...
        const float SquishX = 0.010f;       // ... and 1 % narrower at the top of the breath
        // The game has its own home character: the favourite hero (Profile > set favourite) in the lobby's Portrait image. Our painting
        // and picker are switched off (kept for now); the squish goes onto that native Portrait instead.
        static readonly bool CustomView = false;
        const string NativePortrait = "UICanvas/Middle/Mode/Normal/Portrait";

        const string TitleText = "Home Character";
        const string ButtonText = "Character";
        const string OkText = "OK";

        const string PopupSprite = "Assets/HotRes/UI/UI_Common/UI_Common_Popup01.png";
        const string NewButtonSprite = "Assets/HotRes/UI/UI_Common/UI_Common_Window/UI_Common_NewBTN1.png";
        const string CloseSprite = "Assets/HotRes/UI/UI_Common/UI_Common_Window/UI_Common_NewCloseBTN.png";
        const string YellowButtonSprite = "Assets/HotRes/UI/UI_Common/UI_Common_Window/UI_Common_YellowBTN.png";

        // ---------------------------------------------------------------------------------------------------- data
        sealed class Skin
        {
            public int SkinId;
            public string NameKey;
            public string Tex;
        }

        sealed class Hero
        {
            public int HeroId;
            public string NameKey;
            public List<Skin> Skins = new List<Skin>();
        }

        // response9101: current choice + owned heroes
        sealed class HomeData
        {
            public int HeroId;
            public int SkinId;
            public List<Hero> Heroes = new List<Hero>();
        }

        // {heroId, skinId}
        sealed class Sel
        {
            public int HeroId;
            public int SkinId;

            public Sel(int heroId, int skinId)
            {
                HeroId = heroId;
                SkinId = skinId;
            }
        }

        // ---------------------------------------------------------------------------------------------------- state
        GameObject _lobby;
        GameObject _view;
        RectTransform _viewRT;       // the squished object: our painting, or (CustomView off) the lobby's own Portrait
        Vector3 _viewBase = Vector3.one;
        bool _hasViewBase;
        RawImage _raw;
        GameObject _hit;
        GameObject _button;
        GameObject _picker;
        Font _font;
        HomeData _data;              // response9101
        Sel _saved;                  // as stored on the server
        Sel _shown;                  // on screen (differs from _saved while picking)
        Text _pickName;
        RectTransform _heroStrip;
        RectTransform _skinStrip;
        int _pickLayer;

        double _t0;
        bool _squishLogged;
        bool _squishErr;

        public override string Name
        {
            get { return "HomeHero"; }
        }

        static void Log(string msg)
        {
            RevivalUI.Log("HomeHero", msg);
        }

        static string Lang(string key, string fallback)
        {
            if (string.IsNullOrEmpty(key))
            {
                return fallback ?? "";
            }
            string s = RevivalUI.LangText(key);
            if (s != null)
            {
                return s;
            }
            return fallback ?? key;
        }

        static Texture2D LoadTexture(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }
            string err = null;
            try
            {
                Texture2D tex = AssetBundleManager.Instance.LuaLoadTexture(path);
                if (tex != null)
                {
                    return tex;
                }
            }
            catch (Exception e)
            {
                err = e.Message;
            }
            Log("no texture " + path + " " + err);
            return null;
        }

        static Sprite LoadSprite(string path)
        {
            try
            {
                Sprite spr = AssetBundleManager.Instance.LuaLoadSprite(path);
                if (spr != null)
                {
                    return spr;
                }
            }
            catch (Exception)
            {
            }
            return null;
        }

        // CharM bust (256x256) of the same skin, for the picker thumbnails
        static string IconPath(string tex)
        {
            return (tex ?? "").Replace("SglPic_CharL/SglPic_CharL_Multiple", "SglPic_CharM/SglPic_CharM_Multiple");
        }

        // ---------------------------------------------------------------------------------------- UI building helpers
        static RectTransform NewRect(string name, Transform parent, int layer, out GameObject go)
        {
            go = new GameObject(name, typeof(RectTransform));
            go.layer = layer;
            RectTransform rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.localScale = Vector3.one;
            return rt;
        }

        static void Place(RectTransform rt, float ax, float ay, float px, float py, float x, float y, float w, float h)
        {
            rt.anchorMin = new Vector2(ax, ay);
            rt.anchorMax = new Vector2(ax, ay);
            rt.pivot = new Vector2(px, py);
            rt.anchoredPosition = new Vector2(x, y);
            rt.sizeDelta = new Vector2(w, h);
        }

        static void StretchRect(RectTransform rt)
        {
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = new Vector2(0f, 0f);
            rt.offsetMax = new Vector2(0f, 0f);
        }

        static Image AddImage(GameObject go, Sprite sprite, Color? color)
        {
            Image img = go.AddComponent<Image>();
            if (sprite != null)
            {
                img.sprite = sprite;
            }
            if (color.HasValue)
            {
                img.color = color.Value;
            }
            return img;
        }

        static Button AddButton(GameObject go, Graphic graphic, Action fn)
        {
            Button btn = go.AddComponent<Button>();
            btn.targetGraphic = graphic;
            btn.onClick.AddListener(delegate
            {
                try
                {
                    AudioMgr.PlayEffect(MapDefine.CommonSound.Btn003);
                }
                catch (Exception)
                {
                }
                try
                {
                    fn();
                }
                catch (Exception e)
                {
                    Log("click: " + e);
                }
            });
            return btn;
        }

        Text AddText(Transform parent, int layer, string str, int size, Color? color, float ax, float ay, float x, float y, float w, float h, TextAnchor anchor = TextAnchor.MiddleCenter)
        {
            GameObject go;
            RectTransform rt = NewRect("Text", parent, layer, out go);
            Place(rt, ax, ay, 0.5f, 0.5f, x, y, w, h);
            Text t = go.AddComponent<Text>();
            if (_font != null)
            {
                t.font = _font;
            }
            t.fontSize = size;
            t.color = color.HasValue ? color.Value : new Color(1f, 1f, 1f, 1f);
            t.alignment = anchor;
            t.raycastTarget = false;
            t.text = str;
            return t;
        }

        // ---------------------------------------------------------------------------------------------------- module
        public override void OnInit()
        {
            _lobby = null;
            _view = null;
            _data = null;
            _saved = null;
            _shown = null;
            _picker = null;
            RevivalMsgs.On(9101, OnGet);
            RevivalMsgs.On(9102, OnSet);
            RevivalHooks.On(RevivalHooks.LayerEnter, LobbyLayer, OnLobbyEnter);
            RevivalLoop.Every(0.5f, TickSafe);
            // every frame (the Lua timer ran every 0.02 s, real time): the idle squish, one scale write on one RectTransform. A
            // failure is logged once and does not stop the beat.
            _t0 = Time.realtimeSinceStartup;
            RevivalLoop.Tick += Squish;
            Log("ready");
        }

        public override void Reset()
        {
            _data = null;
            _saved = null;
        }

        void TickSafe()
        {
            try
            {
                TickLobby();
            }
            catch (Exception e)
            {
                Log("tick: " + e);
            }
        }

        void Squish()
        {
            try
            {
                RectTransform rt = _viewRT;
                if (rt == null)
                {
                    return;
                }
                double s = Math.Sin((Time.realtimeSinceStartup - _t0) * (2.0 * Math.PI / SquishPeriod));
                Vector3 b = _hasViewBase ? _viewBase : Vector3.one;
                rt.localScale = new Vector3(b.x * (1f - SquishX * (float)s), b.y * (1f + SquishY * (float)s), b.z);
                if (!_squishLogged)
                {
                    _squishLogged = true;
                    Log("squish running");
                }
            }
            catch (Exception e)
            {
                if (!_squishErr)
                {
                    _squishErr = true;
                    Log("squish: " + e);
                }
            }
        }

        static void Send(int id, PbWriter body)
        {
            // no loading overlay: the lobby must not flicker for this (RevivalMsgs.Send shows none by default)
            RevivalMsgs.Send(id, body);
        }

        static GameObject FindLobby()
        {
            return RevivalUI.Find(LobbyNames);
        }

        // a lobby instance became the current one (found by the timer, or reported by the hook)
        void Found(GameObject lobby)
        {
            _lobby = lobby;
            _view = null;
            _picker = null;
            _viewRT = null;
            _hasViewBase = false;
            Log("lobby found: " + lobby.name);
            if (CustomView)
            {
                Send(9101, new PbWriter());   // every new lobby instance asks again (relogin, other account)
            }
        }

        void OnLobbyEnter(string name, GameObject go)
        {
            if (go == null)
            {
                return;
            }
            if (_lobby == null || _lobby != go)
            {
                Found(go);
            }
            Step();
        }

        void TickLobby()
        {
            if (_lobby == null)   // none yet, or its GameObject was destroyed: the picker and painting went with it
            {
                _view = null;
                _picker = null;
                GameObject lobby = FindLobby();
                if (lobby == null)
                {
                    return;
                }
                Found(lobby);
            }
            Step();
        }

        void Step()
        {
            if (!CustomView)
            {
                if (_viewRT == null)
                {
                    AttachNative();
                }
                return;
            }
            if (_view == null)
            {
                BuildView();
            }
        }

        // the lobby's own favourite-hero Portrait gets the squish: pivot moved to the bottom centre (the feet) without moving the picture
        void AttachNative()
        {
            Transform t = _lobby.transform.Find(NativePortrait);
            if (t == null)
            {
                return;
            }
            RectTransform rt = t.GetComponent<RectTransform>();
            if (rt == null)
            {
                return;
            }
            Vector2 size = rt.rect.size;
            Vector2 old = rt.pivot;
            Vector2 np = new Vector2(0.5f, 0f);
            Vector3 sc = rt.localScale;
            Vector2 d = new Vector2((np.x - old.x) * size.x * sc.x, (np.y - old.y) * size.y * sc.y);
            rt.pivot = np;
            rt.anchoredPosition = new Vector2(rt.anchoredPosition.x + d.x, rt.anchoredPosition.y + d.y);
            _viewBase = rt.localScale;
            _hasViewBase = true;
            _viewRT = rt;
            Log("squish on the lobby Portrait");
        }

        void BuildView()
        {
            GameObject lobby = _lobby;
            int layer = lobby.layer;
            Transform tr = lobby.transform;
            Transform old = tr.Find(ViewName);
            if (old != null)
            {
                UnityEngine.Object.Destroy(old.gameObject);
            }
            // font: borrow the one the lobby's own texts use
            if (_font == null)
            {
                try
                {
                    Text t = lobby.GetComponentInChildren<Text>(true);
                    if (t != null)
                    {
                        _font = t.font;
                    }
                }
                catch (Exception)
                {
                }
            }

            GameObject go;
            RectTransform rt = NewRect(ViewName, tr, layer, out go);
            rt.SetSiblingIndex(1);   // right above Background, below the effects and the UI canvas
            Place(rt, 0.5f, 0f, 0.5f, 0f, HeroX, HeroY, HeroSize, HeroSize);
            RawImage raw = go.AddComponent<RawImage>();
            raw.raycastTarget = false;
            raw.color = new Color(1f, 1f, 1f, 0f);   // invisible until the texture is set
            _view = go;
            _viewRT = rt;
            _hasViewBase = false;
            _raw = raw;

            Transform ui = tr.Find("UICanvas");
            if (ui != null)
            {
                string[] stale = { ViewName + "Btn", ViewName + "Hit" };
                for (int i = 0; i < stale.Length; i++)
                {
                    Transform o = ui.Find(stale[i]);
                    if (o != null)
                    {
                        UnityEngine.Object.Destroy(o.gameObject);
                    }
                }
                // tapping the hero's body opens the picker. Only UICanvas takes taps (the lobby root has no raycaster), so the
                // transparent tap area lives there, right after Content/Middle (full-screen, they would cover it) and below the
                // Left/Right/Top buttons.
                GameObject hit;
                RectTransform hrt = NewRect(ViewName + "Hit", ui, layer, out hit);
                Transform middle = ui.Find("Middle");
                if (middle != null)
                {
                    hrt.SetSiblingIndex(middle.GetSiblingIndex() + 1);
                }
                else
                {
                    hrt.SetAsFirstSibling();
                }
                Place(hrt, 0.5f, 0f, 0.5f, 0f, HeroX, HeroY + 20f, 260f, 500f);
                AddButton(hit, AddImage(hit, null, new Color(1f, 1f, 1f, 0f)), OpenPicker);
                _hit = hit;

                // explicit button, on the floor between the task button and the battle buttons
                GameObject b;
                RectTransform brt = NewRect(ViewName + "Btn", ui, layer, out b);
                Place(brt, 0.5f, 0f, 0.5f, 0f, -40f, 14f, 156f, 56f);
                Image img = AddImage(b, LoadSprite(NewButtonSprite), null);
                AddButton(b, img, OpenPicker);
                AddText(brt, layer, ButtonText, 22, new Color(1f, 0.95f, 0.85f, 1f), 0.5f, 0.5f, 0f, 2f, 150f, 50f);
                _button = b;
            }
            Show(_shown);
        }

        // shows {heroId, skinId}; null = hide
        void Show(Sel sel)
        {
            _shown = sel;
            if (_raw == null)
            {
                return;
            }
            Skin skin = sel != null ? FindSkin(sel.HeroId, sel.SkinId) : null;
            Texture2D tex = skin != null ? LoadTexture(skin.Tex) : null;
            if (tex == null)
            {
                _raw.color = new Color(1f, 1f, 1f, 0f);
                return;
            }
            _raw.texture = tex;
            _raw.color = new Color(1f, 1f, 1f, 1f);
        }

        Hero FindHero(int heroId)
        {
            if (_data == null)
            {
                return null;
            }
            for (int i = 0; i < _data.Heroes.Count; i++)
            {
                if (_data.Heroes[i].HeroId == heroId)
                {
                    return _data.Heroes[i];
                }
            }
            return null;
        }

        Skin FindSkin(int heroId, int skinId)
        {
            Hero h = FindHero(heroId);
            if (h == null)
            {
                return null;
            }
            for (int i = 0; i < h.Skins.Count; i++)
            {
                if (h.Skins[i].SkinId == skinId)
                {
                    return h.Skins[i];
                }
            }
            return null;
        }

        // ------------------------------------------------------------------------------------------------- messages
        void OnGet(int retCode, PbMsg msg)
        {
            if (retCode != 0 || msg == null)
            {
                return;
            }
            HomeData d = new HomeData();
            d.HeroId = msg.Int(1);
            d.SkinId = msg.Int(2);
            List<PbMsg> heroes = msg.Msgs(3);
            for (int i = 0; i < heroes.Count; i++)
            {
                Hero h = new Hero();
                h.HeroId = heroes[i].Int(1);
                h.NameKey = heroes[i].Str(2);
                List<PbMsg> skins = heroes[i].Msgs(3);
                for (int k = 0; k < skins.Count; k++)
                {
                    Skin s = new Skin();
                    s.SkinId = skins[k].Int(1);
                    s.NameKey = skins[k].Str(2);
                    s.Tex = skins[k].Str(3);
                    h.Skins.Add(s);
                }
                d.Heroes.Add(h);
            }
            _data = d;
            _saved = new Sel(d.HeroId, d.SkinId);
            Log("home hero " + _saved.HeroId + "/" + _saved.SkinId + ", " + d.Heroes.Count + " heroes");
            if (_picker == null)
            {
                Show(_saved);
            }
        }

        void OnSet(int retCode, PbMsg msg)
        {
            if (retCode != 0 || msg == null)
            {
                return;
            }
            // the reply always carries what the server has stored (the old choice when it refused the new one)
            if (msg.Int(3) != 1)
            {
                Log("choice refused");
            }
            _saved = new Sel(msg.Int(1), msg.Int(2));
            if (_picker == null)
            {
                Show(_saved);
            }
        }

        // ---------------------------------------------------------------------------------------------------- picker
        void ClosePicker(bool save)
        {
            if (_picker != null)
            {
                UnityEngine.Object.Destroy(_picker);
            }
            _picker = null;
            if (_viewRT != null)
            {
                _viewRT.anchoredPosition = new Vector2(HeroX, HeroY);
            }
            if (save && _shown != null && (_saved == null || _shown.HeroId != _saved.HeroId || _shown.SkinId != _saved.SkinId))
            {
                Send(9102, new PbWriter().Int(1, _shown.HeroId).Int(2, _shown.SkinId));
                _saved = new Sel(_shown.HeroId, _shown.SkinId);   // the reply corrects it if refused
            }
            else
            {
                Show(_saved);
            }
        }

        // horizontal scrolling strip of thumbnails; returns the content transform
        static RectTransform Strip(Transform parent, int layer, float y)
        {
            GameObject vp;
            RectTransform vrt = NewRect("Strip", parent, layer, out vp);
            Place(vrt, 0.5f, 1f, 0.5f, 1f, 0f, y, 680f, 112f);
            AddImage(vp, null, new Color(0.35f, 0.2f, 0.1f, 0.25f));
            Mask mask = vp.AddComponent<Mask>();
            mask.showMaskGraphic = true;
            GameObject content;
            RectTransform crt = NewRect("Content", vrt, layer, out content);
            crt.anchorMin = new Vector2(0f, 0f);
            crt.anchorMax = new Vector2(0f, 1f);
            crt.pivot = new Vector2(0f, 0.5f);
            crt.anchoredPosition = new Vector2(0f, 0f);
            crt.sizeDelta = new Vector2(680f, 0f);
            ScrollRect sr = vp.AddComponent<ScrollRect>();
            sr.content = crt;
            sr.viewport = vrt;
            sr.horizontal = true;
            sr.vertical = false;
            return crt;
        }

        static void Thumb(RectTransform content, int layer, int index, Texture tex, bool selected, Action fn)
        {
            float x = 6f + index * 106f;
            GameObject frame;
            RectTransform frt = NewRect("Item" + index, content, layer, out frame);
            Place(frt, 0f, 0.5f, 0f, 0.5f, x, 0f, 100f, 100f);
            Image fimg = AddImage(frame, null, selected ? new Color(1f, 0.78f, 0.2f, 1f) : new Color(0.45f, 0.28f, 0.15f, 1f));
            AddButton(frame, fimg, fn);
            GameObject pic;
            RectTransform prt = NewRect("Pic", frt, layer, out pic);
            Place(prt, 0.5f, 0.5f, 0.5f, 0.5f, 0f, 0f, 92f, 92f);
            RawImage raw = pic.AddComponent<RawImage>();
            raw.raycastTarget = false;
            if (tex != null)
            {
                raw.texture = tex;
            }
            else
            {
                raw.color = new Color(0f, 0f, 0f, 0.3f);
            }
            content.sizeDelta = new Vector2(Mathf.Max(680f, x + 106f), 0f);
        }

        void OpenPicker()
        {
            if (_data == null)
            {
                Send(9101, new PbWriter());
                return;
            }
            if (_picker != null)
            {
                return;
            }
            Transform ui = _lobby != null ? _lobby.transform.Find("UICanvas") : null;
            if (ui == null)
            {
                return;
            }
            int layer = _lobby.layer;
            Sel sel = _shown ?? _saved ?? new Sel(0, 0);
            if (FindSkin(sel.HeroId, sel.SkinId) == null)
            {
                Hero h = _data.Heroes.Count > 0 ? _data.Heroes[0] : null;
                if (h == null)
                {
                    return;
                }
                sel = new Sel(h.HeroId, h.Skins[0].SkinId);
            }

            GameObject root;
            RectTransform rrt = NewRect(PickerName, ui, layer, out root);
            StretchRect(rrt);
            rrt.SetAsLastSibling();
            _picker = root;
            // dim background: a tap outside the panel cancels
            Image dim = AddImage(root, null, new Color(0f, 0f, 0f, 0.45f));
            AddButton(root, dim, delegate { ClosePicker(false); });

            GameObject panel;
            RectTransform prt = NewRect("Panel", rrt, layer, out panel);
            Place(prt, 1f, 0.5f, 1f, 0.5f, -24f, -10f, 748f, 448f);
            AddImage(panel, LoadSprite(PopupSprite), null);
            // the panel itself swallows taps (its Image is a raycast target), so they don't reach the dim layer

            Color brown = new Color(0.42f, 0.24f, 0.12f, 1f);
            AddText(prt, layer, TitleText, 30, brown, 0.5f, 1f, 0f, -40f, 600f, 64f);
            _pickName = AddText(prt, layer, "", 24, brown, 0.5f, 1f, 0f, -340f, 680f, 52f);

            GameObject close;
            RectTransform crt = NewRect("Close", prt, layer, out close);
            Place(crt, 1f, 1f, 0.5f, 0.5f, -16f, -16f, 74f, 63f);
            AddButton(close, AddImage(close, LoadSprite(CloseSprite), null), delegate { ClosePicker(false); });

            GameObject ok;
            RectTransform ort = NewRect("OK", prt, layer, out ok);
            Place(ort, 0.5f, 0f, 0.5f, 0f, 0f, 18f, 213f, 70f);
            AddButton(ok, AddImage(ok, LoadSprite(YellowButtonSprite), null), delegate { ClosePicker(true); });
            AddText(ort, layer, OkText, 28, new Color(0.45f, 0.2f, 0.05f, 1f), 0.5f, 0.5f, 0f, 3f, 200f, 60f);

            _heroStrip = Strip(prt, layer, -72f);
            _skinStrip = Strip(prt, layer, -200f);
            _pickLayer = layer;
            if (_viewRT != null)
            {
                _viewRT.anchoredPosition = new Vector2(HeroXPicking, HeroY);
            }
            Pick(sel.HeroId, sel.SkinId);
        }

        static void Clear(RectTransform content)
        {
            for (int i = content.childCount - 1; i >= 0; i--)
            {
                UnityEngine.Object.Destroy(content.GetChild(i).gameObject);
            }
        }

        // selects hero + skin in the picker and previews it on the lobby
        void Pick(int heroId, int skinId)
        {
            Hero hero = FindHero(heroId);
            if (hero == null)
            {
                return;
            }
            if (FindSkin(heroId, skinId) == null)
            {
                skinId = hero.Skins[0].SkinId;
            }
            Show(new Sel(heroId, skinId));
            int layer = _pickLayer;
            int pickedSkin = skinId;
            Clear(_heroStrip);
            for (int i = 0; i < _data.Heroes.Count; i++)
            {
                Hero h = _data.Heroes[i];
                Skin first = h.Skins[0];
                // a hero's thumbnail shows the skin it would wear: the current one for the selected hero, else its first skin
                Skin s = (h.HeroId == heroId) ? FindSkin(heroId, pickedSkin) : first;
                Thumb(_heroStrip, layer, i, LoadTexture(IconPath(s.Tex)), h.HeroId == heroId, delegate
                {
                    if (h.HeroId != heroId)
                    {
                        Pick(h.HeroId, first.SkinId);
                    }
                });
            }
            Clear(_skinStrip);
            for (int i = 0; i < hero.Skins.Count; i++)
            {
                Skin s = hero.Skins[i];
                Thumb(_skinStrip, layer, i, LoadTexture(IconPath(s.Tex)), s.SkinId == pickedSkin, delegate
                {
                    Pick(heroId, s.SkinId);
                });
            }
            Skin skin = FindSkin(heroId, pickedSkin);
            string name = Lang(hero.NameKey, "");
            string sname = skin != null ? Lang(skin.NameKey, "") : "";
            if (sname != "" && sname != name)
            {
                name = name + "  -  " + sname;
            }
            _pickName.text = name;
        }
    }
}
