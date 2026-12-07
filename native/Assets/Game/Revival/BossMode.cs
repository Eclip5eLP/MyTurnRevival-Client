// REVIVAL: boss battles (server/src/bossmode.ts): this week's boss on the lobby's banner and on a card of the mode panel. Both open the
// boss window (content/lua/Boss.lua). The pictures are put together from the event art (a hero cut-out over a scene) with a text in
// the client's language, so a new week needs no new files.
//
//   request9143 {} -> response9143 {1 nameKey, 2 role, 3 floor, 4 color}     asked for at every lobby; no answer (older server): no boss
using System.IO;
using Game.Manager;
using Game.Manager.Net;
using Game.Model;
using Google.Protobuf;
using Protocol;
using Tools;
using UnityEngine;
using UnityEngine.UI;

namespace Revival.Game
{
    public static class BossMode
    {
        /// <summary>The banner's entry in ActivityModel.ActivityLobbyIcons (the other entries are picture paths).</summary>
        public const string BannerKey = "revival:boss";

        const int Pid = 9143;
        const string Art = "Assets/HotRes/SglPic/SglPic_Event/SglPic_Event_";

        static PBNetMgr _registered;
        static string _nameKey = "", _role = "", _floor = "";
        static Color _color = Color.white;

        public static bool Active => _nameKey != "";

        /// <summary>Changes with the boss and the language: what a banner or card shows.</summary>
        public static string Look => _nameKey + "/" + Singleton<LanguageMgr>.Ref().GetLanguage();

        public static string BossName => LanguageMgr.LanguageUI(_nameKey);

        // weekly boss, boss battle, this week, two lines of description
        static readonly string[] En = { "Weekly Boss", "Boss Battle", "This week: {0}", "Deal as much damage as you can\nWeekly ranking with rewards" };
        static readonly string[] De = { "Wochenboss", "Bosskampf", "Diese Woche: {0}", "Richte so viel Schaden an wie möglich\nWöchentliche Bestenliste" };
        static readonly string[] Ja = { "今週のボス", "ボスバトル", "今週：{0}", "できるだけ多くのダメージを与えよう\n週間ランキング報酬あり" };
        static readonly string[] Zh = { "每周首领", "首领战", "本周：{0}", "尽可能造成更多伤害\n每周排行奖励" };
        static readonly string[] Zht = { "每週首領", "首領戰", "本週：{0}", "盡可能造成更多傷害\n每週排行獎勵" };

        static string[] Texts()
        {
            LanguageMgr mgr = Singleton<LanguageMgr>.Ref();
            switch (mgr.GetLanguageShort(mgr.GetLanguage()))
            {
            case "de": return De;
            case "ja": return Ja;
            case "zh": return Zh;
            case "zht": return Zht;
            default: return En;
            }
        }

        public static string CardTitle => Texts()[1];
        public static string CardTips => string.Format(Texts()[2], BossName) + "\n" + Texts()[3];

        public static void Query()
        {
            PBNetMgr net = Singleton<PBNetMgr>.Ref();
            if (_registered != net)
            {
                _registered = net;
                net.RegMessage(Pid, OnBoss);
            }
            net.LuaSendMessage(Pid, new byte[0], null, false);
        }

        static bool OnBoss(AddField ext, Stream stream)
        {
            if (ext.Errcode != 0) return false;
            string name = "", role = "", floor = "", color = "";
            var input = new CodedInputStream(stream);
            uint tag;
            while ((tag = input.ReadTag()) != 0)
            {
                switch (WireFormat.GetTagFieldNumber(tag))
                {
                case 1: name = input.ReadString(); break;
                case 2: role = input.ReadString(); break;
                case 3: floor = input.ReadString(); break;
                case 4: color = input.ReadString(); break;
                default: input.SkipLastField(); break;
                }
            }
            bool changed = name != _nameKey || role != _role || floor != _floor;
            _nameKey = name;
            _role = role;
            _floor = floor;
            if (!ColorUtility.TryParseHtmlString(color, out _color)) _color = Color.white;
            if (changed)
            {
                Singleton<ActivityModel>.Ref().InitActiviyConfig();
                UITools.DispatchMessage("ActiveTaskController.RefreshActivity");
            }
            return true;
        }

        public static void Open()
        {
            LuaInterface.LuaFunction open = LuaManager.HasLua ? LuaManager.Instance.GetFunctionQuiet("Boss.OpenWindow") : null;
            open?.Call();
        }

        /// <summary>The boss over its scene, filling `frame`. roleWidth: the hero's width as a part of the frame's; roleX: its middle (0..1).</summary>
        public static RectTransform Picture(Transform frame, float w, float h, float roleWidth, float roleX)
        {
            Clear(frame);
            var go = new GameObject("RevivalBoss", typeof(RectTransform), typeof(RectMask2D));
            var root = (RectTransform)go.transform;
            root.SetParent(frame, false);
            root.anchorMin = root.anchorMax = new Vector2(0.5f, 0.5f);
            root.sizeDelta = new Vector2(w, h);
            Image floor = Part(root, Art + "Floor_" + _floor + ".png");
            if (floor != null)
            {
                Vector2 s = floor.sprite.rect.size;
                float k = Mathf.Max(w / s.x, h / s.y) * 1.06f;   // a little over: the scene's thin frame stays outside
                floor.rectTransform.sizeDelta = s * k;
                floor.color = new Color(0.75f, 0.75f, 0.75f, 1f);
            }
            Image role = Part(root, Art + "Role_" + _role + ".png");
            if (role != null)
            {
                Vector2 s = role.sprite.rect.size;
                float k = w * roleWidth / s.x;
                RectTransform rt = role.rectTransform;
                rt.sizeDelta = s * k;
                rt.anchorMin = rt.anchorMax = new Vector2(roleX, 1f);   // from the top: the head always shows
                rt.pivot = new Vector2(0.5f, 1f);
                rt.anchoredPosition = Vector2.zero;
            }
            return root;
        }

        /// <summary>The lobby banner: the picture, "Weekly Boss" and the boss's name.</summary>
        public static void Banner(Image image, Font font)
        {
            image.sprite = null;
            image.color = new Color(0.1f, 0.06f, 0.06f, 1f);
            RectTransform root = Picture(image.transform, 320f, 92f, 0.62f, 0.31f);
            Label(root, font, Texts()[0], 15, new Color(1f, 0.92f, 0.78f), new Vector2(72f, 17f), new Vector2(160f, 24f));
            Label(root, font, BossName, 25, _color, new Vector2(72f, -10f), new Vector2(156f, 34f));
        }

        public static void Clear(Transform frame)
        {
            Transform old = frame.Find("RevivalBoss");
            if (old != null)
            {
                old.name = "gone";
                Object.Destroy(old.gameObject);
            }
        }

        static Image Part(Transform parent, string path)
        {
            Sprite sprite = AssetBundleManager.Instance.LoadAsset<Sprite>(path);
            if (sprite == null) return null;
            var img = new GameObject("Part", typeof(RectTransform)).AddComponent<Image>();
            img.transform.SetParent(parent, false);
            img.sprite = sprite;
            img.raycastTarget = false;
            return img;
        }

        static void Label(Transform parent, Font font, string text, int size, Color color, Vector2 pos, Vector2 box)
        {
            var t = new GameObject("Label", typeof(RectTransform)).AddComponent<Text>();
            t.transform.SetParent(parent, false);
            t.rectTransform.anchoredPosition = pos;
            t.rectTransform.sizeDelta = box;
            t.font = font;
            t.text = text;
            t.alignment = TextAnchor.MiddleCenter;
            t.fontStyle = FontStyle.Bold;
            t.color = color;
            t.raycastTarget = false;
            t.resizeTextForBestFit = true;
            t.resizeTextMinSize = 10;
            t.resizeTextMaxSize = size;
            var o = t.gameObject.AddComponent<Outline>();
            o.effectColor = new Color(0.08f, 0.03f, 0.05f, 1f);
            o.effectDistance = new Vector2(1.5f, -1.5f);
        }
    }
}
