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

        // weekly boss, boss battle, this week, two lines of description, the info popup (server/src/boss.ts and bossmode.ts: turns, tries, rewards)
        static readonly string[] En = { "Weekly Boss", "Boss Battle", "This week: {0}", "Deal as much damage as you can\nWeekly ranking with rewards",
            "<size=21><size=28><color=#5b2c18>[Boss Battle]</color></size>\n    · Fight this week's boss with your current deck. A new boss comes every Monday, 00:00 UTC\n    · You have 3 tries a day\n    · The boss can't be defeated: deal as much damage as you can in 10 turns. The fight also ends when all your heroes have fallen\n    · From turn 6, the boss gets stronger every turn\n    · Stun doesn't work on the boss. All other debuffs do\n<size=28><color=#5b2c18>[Ranking]</color></size>\n    · Your best fight of the week counts\n    · Rewards come by mail after the week ends\n    · Rank 1: 60 Crystals, 3 Star Keys, 2 Cosmic Keys\n    · Rank 2-3: 45 Crystals, 3 Star Keys, 1 Cosmic Key\n    · Rank 4-10: 30 Crystals, 2 Star Keys\n    · Everyone else: 15 Crystals, 1 Star Key</size>" };
        static readonly string[] De = { "Wochenboss", "Bosskampf", "Diese Woche: {0}", "Richte so viel Schaden an wie möglich\nWöchentliche Bestenliste",
            "<size=21><size=28><color=#5b2c18>[Bosskampf]</color></size>\n    · Kämpfe mit deinem aktuellen Deck gegen den Boss der Woche. Jeden Montag um 00:00 UTC kommt ein neuer\n    · Du hast 3 Versuche pro Tag\n    · Der Boss ist unbesiegbar: Richte in 10 Zügen so viel Schaden an wie möglich. Der Kampf endet auch, wenn alle deine Helden gefallen sind\n    · Ab Zug 6 wird der Boss jeden Zug stärker\n    · Betäubung wirkt nicht auf den Boss, alle anderen Schwächungen schon\n<size=28><color=#5b2c18>[Bestenliste]</color></size>\n    · Dein bester Kampf der Woche zählt\n    · Belohnungen kommen nach Ende der Woche per Post\n    · Platz 1: 60 Kristalle, 3 Sternenschlüssel, 2 Kosmosschlüssel\n    · Platz 2-3: 45 Kristalle, 3 Sternenschlüssel, 1 Kosmosschlüssel\n    · Platz 4-10: 30 Kristalle, 2 Sternenschlüssel\n    · Alle anderen: 15 Kristalle, 1 Sternenschlüssel</size>" };
        static readonly string[] Ja = { "今週のボス", "ボスバトル", "今週：{0}", "できるだけ多くのダメージを与えよう\n週間ランキング報酬あり",
            "<size=21><size=28><color=#5b2c18>[ボスバトル]</color></size>\n    · 現在のデッキで今週のボスに挑戦します。ボスは毎週月曜0:00（UTC）に交代します\n    · 挑戦は1日3回まで\n    · ボスは倒せません。10ターンでできるだけ多くのダメージを与えましょう。味方が全員倒れるとバトル終了です\n    · 6ターン目から、ボスは毎ターン強くなります\n    · ボスにスタンは効きません。その他のデバフは有効です\n<size=28><color=#5b2c18>[ランキング]</color></size>\n    · 今週一番のバトルが記録されます\n    · 報酬は週の終了後にメールで届きます\n    · 1位：クリスタル×60、星辰のカギ×3、万象のカギ×2\n    · 2～3位：クリスタル×45、星辰のカギ×3、万象のカギ×1\n    · 4～10位：クリスタル×30、星辰のカギ×2\n    · その他の参加者：クリスタル×15、星辰のカギ×1</size>" };
        static readonly string[] Zh = { "每周首领", "首领战", "本周：{0}", "尽可能造成更多伤害\n每周排行奖励",
            "<size=21><size=28><color=#5b2c18>[首领战]</color></size>\n    · 使用当前卡组挑战本周首领。每周一00:00（UTC）更换首领\n    · 每天可挑战3次\n    · 首领无法被击败：在10回合内尽可能造成伤害。我方全员阵亡时战斗也会结束\n    · 第6回合起，首领每回合变强\n    · 昏迷对首领无效，其他负面状态有效\n<size=28><color=#5b2c18>[排行]</color></size>\n    · 取本周最佳成绩\n    · 奖励在本周结束后通过邮件发放\n    · 第1名：水晶×60、星辰钥匙×3、万象钥匙×2\n    · 第2-3名：水晶×45、星辰钥匙×3、万象钥匙×1\n    · 第4-10名：水晶×30、星辰钥匙×2\n    · 其他参与者：水晶×15、星辰钥匙×1</size>" };
        static readonly string[] Zht = { "每週首領", "首領戰", "本週：{0}", "盡可能造成更多傷害\n每週排行獎勵",
            "<size=21><size=28><color=#5b2c18>[首領戰]</color></size>\n    · 使用目前卡組挑戰本週首領。每週一00:00（UTC）更換首領\n    · 每天可挑戰3次\n    · 首領無法被擊敗：在10回合內盡可能造成傷害。我方全員陣亡時戰鬥也會結束\n    · 第6回合起，首領每回合變強\n    · 昏迷對首領無效，其他負面狀態有效\n<size=28><color=#5b2c18>[排行]</color></size>\n    · 取本週最佳成績\n    · 獎勵在本週結束後透過郵件發放\n    · 第1名：水晶×60、星辰鑰匙×3、萬象鑰匙×2\n    · 第2-3名：水晶×45、星辰鑰匙×3、萬象鑰匙×1\n    · 第4-10名：水晶×30、星辰鑰匙×2\n    · 其他參與者：水晶×15、星辰鑰匙×1</size>" };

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

        /// <summary>The mode card's "i": the rules and rewards.</summary>
        public static void ShowInfo() => UITools.ShowScrollDialog(CardTitle, RankedTexts.Sized(Texts()[4]), null, "");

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

        public static void Open() => Open(0);

        /// <summary>The boss window: the weekly boss (0) or the boss of that event.</summary>
        public static void Open(int eventId)
        {
            LuaInterface.LuaFunction open = LuaManager.HasLua ? LuaManager.Instance.GetFunctionQuiet("Boss.OpenWindow") : null;
            open?.Call(eventId);
        }

        /// <summary>The event page's ranking, over the place of its task list.</summary>
        public static void EventPage(RectTransform list, int eventId)
        {
            LuaInterface.LuaFunction page = LuaManager.HasLua ? LuaManager.Instance.GetFunctionQuiet("Boss.EventPage") : null;
            page?.Call(list, eventId);
        }

        /// <summary>Takes the ranking off the page again; an answer still on its way is not drawn any more.</summary>
        public static void LeaveEventPage(RectTransform list)
        {
            LuaInterface.LuaFunction leave = LuaManager.HasLua ? LuaManager.Instance.GetFunctionQuiet("Boss.LeaveEventPage") : null;
            leave?.Call(list);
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
