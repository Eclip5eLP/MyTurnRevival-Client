// REVIVAL: boss battles' window and score screen. C# port of content/lua/Boss.lua (the Lua file is gone; the last cut-over
// step). The boss window (this week's boss, the ranking or the rewards, Fight) and the score shown on the stats screen after a fight
// (the damage dealt). Server: server/src/bossmode.ts (messages 9140-9142):
//
//   request9140 {}                    -> response9140 {1 boss, 2 nameKey, 3 role, 4 floor, 5 endTime, 6 tries, 7 maxTries, 8 best, 9 rank,
//                                         10 players, 11 rows: BossRow {1 rank, 2 userId, 3 name, 4 score, 5 avatarIcon, 6 frameIcon}}
//   request9141 {}                    -> response9141 {1 err}   (Fight, after the deck chooser)
//   (pushed after a fight)            -> response9142 {1 score, 2 best, 3 record, 4 rank, 5 tries}
//
// Callers: BossMode.Open (the lobby banner, the mode panel's card: OpenWindow) and BossDeck (the deck chooser's Fight: StartFight).
// Ported from the former Lua module Boss.lua (removed). Built with RevivalUI and the guild screens' parts
// (GuildParts: avatars, buttons, the dialog frame).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Revival.Game.Core;
using Revival.Game.Guilds;
using UnityEngine;
using UnityEngine.UI;
using AssetBundleManager = global::Game.Manager.AssetBundleManager;
using Cfg_Item_JsonData = global::Game.Config.Cfg_Item_JsonData;
using Cfg_Item_JsonReader = global::Game.Config.Cfg_Item_JsonReader;

namespace Revival.Game
{
    public static class BossWindow
    {
        // ------------------------------------------------------------------------------------------------------------ texts
        static Dictionary<string, string> Texts(params string[] keyValues)
        {
            Dictionary<string, string> d = new Dictionary<string, string>();
            for (int i = 0; i + 1 < keyValues.Length; i += 2)
            {
                d[keyValues[i]] = keyValues[i + 1];
            }
            return d;
        }

        static readonly Dictionary<string, Dictionary<string, string>> TextTable = BuildTexts();

        static Dictionary<string, Dictionary<string, string>> BuildTexts()
        {
            Dictionary<string, Dictionary<string, string>> t = new Dictionary<string, Dictionary<string, string>>();
            t["en"] = Texts(
                "title", "Boss Battle", "fight", "Fight", "tries", "Tries left today: %d/%d", "ends", "New boss in %s", "best", "Your best: %s  (rank %d)",
                "noBest", "You haven't fought this boss yet", "none", "Nobody has fought this boss yet. Be the first!", "damage", "damage", "rules", "Rewards",
                "ranking", "Ranking", "err_tries", "No tries left today. Come back tomorrow!", "err_busy", "You are in a battle already.",
                "err_deck", "You need a full deck to fight.", "dealt", "Damage dealt", "record", "New best this week!", "yourBest", "Your best: %s", "place", "Rank %d",
                "rank", "Rank", "others", "Everyone else", "d", "d", "h", "h", "m", "min",
                "info", "Fight with your current deck. The boss can't be defeated: deal as much damage as you can in 10 turns. From turn 6 it gets stronger every turn. Stun doesn't work on it. Your best fight of the week counts; rewards come by mail after Monday, 00:00 UTC.");
            t["de"] = Texts(
                "title", "Bosskampf", "fight", "Kämpfen", "tries", "Versuche heute: %d/%d", "ends", "Neuer Boss in %s", "best", "Dein Bestwert: %s  (Platz %d)",
                "noBest", "Du hast noch nicht gegen diesen Boss gekämpft", "none", "Noch niemand hat gegen diesen Boss gekämpft. Sei der Erste!", "damage", "Schaden",
                "rules", "Belohnungen", "ranking", "Bestenliste", "err_tries", "Keine Versuche mehr heute. Komm morgen wieder!", "err_busy", "Du bist schon in einem Kampf.",
                "err_deck", "Du brauchst ein vollständiges Deck.", "dealt", "Verursachter Schaden", "record", "Neuer Wochenbestwert!", "yourBest", "Dein Bestwert: %s",
                "place", "Platz %d", "rank", "Platz", "others", "Alle anderen", "d", " T", "h", " Std", "m", " Min",
                "info", "Kämpfe mit deinem aktuellen Deck. Der Boss ist unbesiegbar: Richte in 10 Zügen so viel Schaden an wie möglich. Ab Zug 6 wird er jeden Zug stärker. Betäubung wirkt nicht. Dein bester Kampf der Woche zählt; Belohnungen kommen nach Montag, 00:00 UTC per Post.");
            t["ja"] = Texts(
                "title", "ボスバトル", "fight", "挑戦", "tries", "本日の残り回数：%d/%d", "ends", "次のボスまで %s", "best", "自己ベスト：%s（%d位）",
                "noBest", "まだこのボスに挑戦していません", "none", "まだ誰も挑戦していません。一番乗りしよう！", "damage", "ダメージ", "rules", "報酬", "ranking", "ランキング",
                "err_tries", "本日の挑戦回数を使い切りました。また明日！", "err_busy", "すでにバトル中です。", "err_deck", "完成したデッキが必要です。", "dealt", "与えたダメージ",
                "record", "今週の自己ベスト更新！", "yourBest", "自己ベスト：%s", "place", "%d位", "rank", "順位", "others", "その他の参加者", "d", "日", "h", "時間", "m", "分",
                "info", "現在のデッキで戦います。ボスは倒せません。10ターンでできるだけ多くのダメージを与えましょう。6ターン目から毎ターン強くなります。スタンは効きません。今週一番のバトルが記録され、報酬は月曜0:00（UTC）以降にメールで届きます。");
            t["zh"] = Texts(
                "title", "首领战", "fight", "挑战", "tries", "今日剩余次数：%d/%d", "ends", "下个首领：%s", "best", "最佳：%s（第%d名）", "noBest", "你还没有挑战过这个首领",
                "none", "还没有人挑战过，来当第一个吧！", "damage", "伤害", "rules", "奖励", "ranking", "排行", "err_tries", "今日次数已用完，明天再来吧！", "err_busy", "你已在战斗中。",
                "err_deck", "需要完整的卡组。", "dealt", "造成伤害", "record", "本周新纪录！", "yourBest", "最佳：%s", "place", "第%d名", "rank", "排名", "others", "其他参与者", "d", "天", "h", "小时", "m", "分",
                "info", "使用当前卡组战斗。首领无法被击败：在10回合内尽可能造成伤害。第6回合起首领每回合变强。昏迷对其无效。取本周最佳成绩，奖励在周一00:00（UTC）后通过邮件发放。");
            t["zht"] = Texts(
                "title", "首領戰", "fight", "挑戰", "tries", "今日剩餘次數：%d/%d", "ends", "下個首領：%s", "best", "最佳：%s（第%d名）", "noBest", "你還沒有挑戰過這個首領",
                "none", "還沒有人挑戰過，來當第一個吧！", "damage", "傷害", "rules", "獎勵", "ranking", "排行", "err_tries", "今日次數已用完，明天再來吧！", "err_busy", "你已在戰鬥中。",
                "err_deck", "需要完整的卡組。", "dealt", "造成傷害", "record", "本週新紀錄！", "yourBest", "最佳：%s", "place", "第%d名", "rank", "排名", "others", "其他參與者", "d", "天", "h", "小時", "m", "分",
                "info", "使用目前卡組戰鬥。首領無法被擊敗：在10回合內盡可能造成傷害。第6回合起首領每回合變強。昏迷對其無效。取本週最佳成績，獎勵在週一00:00（UTC）後透過郵件發放。");
            return t;
        }

        static string T(string name)
        {
            return RevivalUI.Pick(TextTable, name);
        }

        // string.format with %s / %d (the texts keep their Lua form)
        static string Fmt(string format, params object[] args)
        {
            StringBuilder sb = new StringBuilder();
            int a = 0;
            for (int i = 0; i < format.Length; i++)
            {
                char c = format[i];
                if (c == '%' && i + 1 < format.Length)
                {
                    char n = format[i + 1];
                    if (n == 's' || n == 'd')
                    {
                        if (a < args.Length)
                        {
                            sb.Append(Convert.ToString(args[a], CultureInfo.InvariantCulture));
                        }
                        a++;
                        i++;
                        continue;
                    }
                    if (n == '%')
                    {
                        sb.Append('%');
                        i++;
                        continue;
                    }
                }
                sb.Append(c);
            }
            return sb.ToString();
        }

        // ------------------------------------------------------------------------------------------------------------ constants
        sealed class Reward
        {
            public string Ranks;   // null: everyone else
            public int Crystals;
            public int StarKeys;
            public int CosmicKeys;

            public Reward(string ranks, int crystals, int starKeys, int cosmicKeys)
            {
                Ranks = ranks;
                Crystals = crystals;
                StarKeys = starKeys;
                CosmicKeys = cosmicKeys;
            }

            public int Amount(int k)
            {
                return k == 0 ? Crystals : (k == 1 ? StarKeys : CosmicKeys);
            }
        }

        // as server/src/bossmode.ts REWARDS: ranks, crystals, Star Keys, Cosmic Keys
        static readonly Reward[] Rewards =
        {
            new Reward("1", 60, 3, 2), new Reward("2-3", 45, 3, 1), new Reward("4-10", 30, 2, 0), new Reward(null, 15, 1, 0),
        };

        const string CrystalIcon = "Assets/HotRes/UI/UI_Common/UI_Common_Icon/UI_Common_Icon_Diamond1.png";
        const int StarKeyItem = 120637;
        const int CosmicKeyItem = 120608;

        static readonly Color Ink = new Color(0.36f, 0.19f, 0.09f, 1f);
        static readonly Color Muted = new Color(0.52f, 0.34f, 0.2f, 1f);
        static readonly Color Good = new Color(0.2f, 0.42f, 0.12f, 1f);
        const string Art = "Assets/HotRes/SglPic/SglPic_Event/SglPic_Event_";
        const string Medal = "assets/hotres/ui/ui_lobby/ui_lobby_basic/ui_lobby_basic_rank/ui_lobby_basic_rank_";
        static readonly string[] MedalNames = { "1st", "2nd", "3rd" };
        const string ResultLayerName = "UI_Battle_ResultInfoLayer_Prefab";

        // ------------------------------------------------------------------------------------------------------------ data
        sealed class BossRow
        {
            public int Rank;
            public int UserId;
            public string Name;
            public int Score;
            public string AvatarIcon;
            public string FrameIcon;
        }

        sealed class BossState
        {
            public string Boss;
            public string NameKey;
            public string Role;
            public string Floor;
            public int EndTime;
            public int Tries;
            public int MaxTries;
            public int Best;
            public int Rank;
            public int Players;
            public List<BossRow> Rows = new List<BossRow>();
        }

        sealed class BossResult
        {
            public int Score;
            public int Best;
            public int Record;
            public int Rank;
            public int Tries;
        }

        static GameObject _layer;
        static Transform _frame;
        static GameObject _body;
        static string _page = "ranking";
        static BossState _state;
        static BossResult _result;

        // ------------------------------------------------------------------------------------------------------------ helpers
        static void Log(string msg)
        {
            RevivalUI.Log("Boss", msg);
        }

        static void Try(string what, Action fn)
        {
            try
            {
                fn();
            }
            catch (Exception e)
            {
                Log(what + ": " + e);
            }
        }

        // 1234567 -> "1,234,567"
        static string Num(long n)
        {
            string s = n.ToString(CultureInfo.InvariantCulture);
            if (n < 0)
            {
                return s;
            }
            for (int i = s.Length - 3; i > 0; i -= 3)
            {
                s = s.Insert(i, ",");
            }
            return s;
        }

        static string Left(long secs)
        {
            if (secs < 0)
            {
                secs = 0;
            }
            long d = secs / 86400;
            long h = (secs % 86400) / 3600;
            if (d > 0)
            {
                return d + T("d") + " " + h + T("h");
            }
            return h + T("h") + " " + ((secs % 3600) / 60) + T("m");
        }

        static Sprite LoadSprite(string path)
        {
            try
            {
                return AssetBundleManager.Instance.LuaLoadSprite(path);
            }
            catch (Exception)
            {
                return null;
            }
        }

        // the picture's own size (its sprite's)
        static Vector2 Native(RectTransform box, Image i)
        {
            i.SetNativeSize();
            return RevivalUI.RT(box).sizeDelta;
        }

        // an Image box with a sprite from `path`; without the sprite the Image is off (loaded = false)
        static RectTransform Pic(Transform parent, string path, float x, float y, float w, float h, out Image img, out bool loaded)
        {
            Sprite sp = LoadSprite(path);
            RectTransform box = RevivalUI.Box(parent, "Image", x, y, w, h);
            img = box.gameObject.AddComponent<Image>();
            img.raycastTarget = false;
            if (sp != null)
            {
                img.sprite = sp;
            }
            else
            {
                img.enabled = false;
            }
            loaded = sp != null;
            return box;
        }

        // ------------------------------------------------------------------------------------------------------------ window
        /// <summary>Opens the boss window (Lua: Boss.OpenWindow) and asks for this week's state.</summary>
        public static void OpenWindow()
        {
            Try("open", delegate
            {
                GuildPartSet parts = GuildParts.Parts();
                if (parts == null)
                {
                    return;
                }
                Close();
                _page = "ranking";
                _layer = RevivalUI.Layer("RevivalBossWindow", 0.6f, Close);
                if (_layer == null)
                {
                    Log("open: no layer");
                    return;
                }
                Transform panel = RevivalUI.Clone(parts.Frame, _layer.transform, "Panel");
                Transform frame = RevivalUI.Path(panel, "Bg");
                GuildParts.DestroyChildren(frame, "(txt)TextTitle", "BtnClose");
                RevivalUI.RT(frame).sizeDelta = new Vector2(1180f, 640f);
                Button fb = frame.gameObject.AddComponent<Button>();   // a tap on the frame must not close it
                fb.transition = Selectable.Transition.None;
                RevivalUI.SetText(frame, "(txt)TextTitle", T("title"));
                RevivalUI.OnClick(RevivalUI.Path(frame, "BtnClose"), Close);
                _frame = frame;
                RevivalMsgs.Send(9140);
            });
        }

        public static void Close()
        {
            if (_layer != null)
            {
                UnityEngine.Object.Destroy(_layer);
            }
            _layer = null;
            _frame = null;
            _body = null;
        }

        // the boss over its scene
        static void Picture(Transform parent, BossState st, float x, float y, float w, float h)
        {
            RectTransform box = RevivalUI.Box(parent, "Picture", x, y, w, h);
            box.gameObject.AddComponent<RectMask2D>();
            Image fi;
            bool fs;
            RectTransform f = Pic(box, Art + "Floor_" + st.Floor + ".png", 0f, 0f, w, h, out fi, out fs);
            if (fs)
            {
                Vector2 fsz = Native(f, fi);
                float k = Mathf.Max(w / fsz.x, h / fsz.y) * 1.06f;
                RevivalUI.RT(f).sizeDelta = new Vector2(fsz.x * k, fsz.y * k);
                fi.color = new Color(0.8f, 0.8f, 0.8f, 1f);
            }
            Image ri;
            bool rs;
            RectTransform r = Pic(box, Art + "Role_" + st.Role + ".png", 0f, 0f, w, h, out ri, out rs);
            if (rs)
            {
                Vector2 rsz = Native(r, ri);
                float k = h * 0.86f / rsz.y;
                RevivalUI.Place(r, 0f, -h * 0.07f, rsz.x * k, rsz.y * k);
            }
            RevivalUI.Rect(box, "Shade", 0f, -h / 2f + 40f, w, 80f, new Color(0f, 0f, 0f, 0.5f));
            GuildParts.Label(box, RevivalUI.LangText(st.NameKey) ?? "", 0f, -h / 2f + 40f, w - 20f, 70f, 40, new Color(1f, 0.9f, 0.72f, 1f));
        }

        static void Row(Transform list, BossRow row, bool me)
        {
            RectTransform it = RevivalUI.Item(list, 62f, 640f);
            RevivalUI.Rect(it, "Bg", 0f, 0f, 640f, 58f, me ? new Color(1f, 0.86f, 0.5f, 0.75f) : new Color(1f, 0.95f, 0.83f, row.Rank % 2 == 1 ? 0.55f : 0.3f));
            if (row.Rank <= 3)
            {
                Image i;
                bool ok;
                Pic(it, Medal + MedalNames[Mathf.Clamp(row.Rank, 1, 3) - 1] + "icon.png", -285f, 0f, 50f, 50f, out i, out ok);
                i.preserveAspect = true;
            }
            else
            {
                GuildParts.Label(it, row.Rank.ToString(CultureInfo.InvariantCulture), -285f, 0f, 60f, 50f, 26, Ink);
            }
            GuildParts.Avatar(RevivalUI.Box(it, "Av", -222f, 0f, 50f, 50f), 46f, row.AvatarIcon, row.FrameIcon);
            Text t = GuildParts.Label(it, GuildParts.PlainName(row.Name), -20f, 0f, 320f, 46f, 26, Ink, TextAnchor.MiddleLeft);
            t.resizeTextForBestFit = true;
            t.resizeTextMinSize = 14;
            t.resizeTextMaxSize = 26;
            GuildParts.Label(it, Num(row.Score), 225f, 0f, 170f, 46f, 28, Ink, TextAnchor.MiddleRight);
        }

        static void RewardsPage(Transform body)
        {
            GuildParts.Label(body, T("info"), 190f, 112f, 640f, 140f, 21, Ink, TextAnchor.MiddleLeft);
            for (int i = 0; i < Rewards.Length; i++)
            {
                Reward r = Rewards[i];
                float y = -10f - i * 50f;
                RevivalUI.Rect(body, "Bg", 190f, y, 640f, 46f, new Color(1f, 0.95f, 0.83f, (i + 1) % 2 == 1 ? 0.55f : 0.3f));
                GuildParts.Label(body, r.Ranks != null ? (T("rank") + " " + r.Ranks) : T("others"), 20f, y, 270f, 44f, 24, Ink, TextAnchor.MiddleLeft);
                for (int k = 0; k < 3; k++)
                {
                    int amount = r.Amount(k);
                    if (amount > 0)
                    {
                        string icon = k == 0 ? CrystalIcon : ItemIcon(k == 1 ? StarKeyItem : CosmicKeyItem);
                        Image im;
                        bool ok;
                        Pic(body, icon ?? "", 200f + k * 110f, y, 40f, 40f, out im, out ok);
                        im.preserveAspect = true;
                        GuildParts.Label(body, "x" + amount, 258f + k * 110f, y, 70f, 44f, 24, Ink, TextAnchor.MiddleLeft);
                    }
                }
            }
        }

        static string ItemIcon(int id)
        {
            try
            {
                Cfg_Item_JsonData data = Cfg_Item_JsonReader.GetConfig(id);
                if (data != null && data.icon != null)
                {
                    return data.icon;
                }
            }
            catch (Exception)
            {
            }
            return id == CosmicKeyItem ? "Assets/HotRes/UI/UI_Common/UI_Common_Icon/UI_Common_Icon_DrawKey1.png" : "Assets/HotRes/UI/UI_Common/UI_Common_Icon/UI_Common_Icon_DrawKey2.png";
        }

        static void Render()
        {
            BossState st = _state;
            if (_frame == null || st == null)
            {
                return;
            }
            if (_body != null)
            {
                UnityEngine.Object.Destroy(_body);
            }
            _body = RevivalUI.Box(_frame, "Body", 0f, 0f, 1180f, 640f).gameObject;
            Transform b = _body.transform;
            Picture(b, st, -362f, -28f, 400f, 526f);
            // right: when the week ends, my best, then the ranking or the rewards, then Fight
            bool onRank = _page == "ranking";
            GuildParts.Label(b, Fmt(T("ends"), Left(st.EndTime - GuildParts.Now())), 80f, 215f, 420f, 36f, 22, Muted, TextAnchor.MiddleLeft);
            GuildParts.Btn(b, onRank ? T("rules") : T("ranking"), 425f, 212f, 170f, 50f, delegate
            {
                _page = onRank ? "rewards" : "ranking";
                Render();
            });
            if (onRank)
            {
                bool mine = st.Rank > 0;
                GuildParts.Label(b, mine ? Fmt(T("best"), Num(st.Best), st.Rank) : T("noBest"), 190f, 168f, 640f, 40f, 26, mine ? Good : Ink, TextAnchor.MiddleLeft);
                ScrollRect scroll;
                RectTransform list = RevivalUI.ScrollList(b, 190f, -25f, 640f, 330f, 4f, out scroll);
                for (int i = 0; i < st.Rows.Count; i++)
                {
                    Row(list, st.Rows[i], st.Rows[i].Rank == st.Rank);
                }
                if (st.Rows.Count == 0)
                {
                    GuildParts.Label(b, T("none"), 190f, 0f, 600f, 80f, 24, Muted);
                }
            }
            else
            {
                RewardsPage(b);
            }
            bool can = st.Tries > 0;
            GuildParts.Label(b, Fmt(T("tries"), st.Tries, st.MaxTries), 60f, -240f, 380f, 50f, 26, can ? Ink : new Color(0.65f, 0.15f, 0.1f, 1f), TextAnchor.MiddleLeft);
            Transform btn = GuildParts.Btn(b, T("fight"), 400f, -240f, 220f, 76f, delegate
            {
                if (!can)
                {
                    RevivalUI.Toast(T("err_tries"));
                    return;
                }
                // the deck chooser first, as the other modes' Start (its Fight calls StartFight)
                bool ok = true;
                try
                {
                    BossDeck.Choose(T("title"));
                }
                catch (Exception e)
                {
                    Log("deck chooser: " + e);
                    ok = false;
                }
                if (!ok)
                {
                    StartFight();
                }
            }, true);
            if (!can)
            {
                GuildParts.Disable(btn);
            }
        }

        // ------------------------------------------------------------------------------------------------------ result screen
        // the stats screen after a boss fight: the enemy's side has one card, the score goes next to it
        static void OnResultLayer(string name, GameObject go)
        {
            BossResult r = _result;
            _result = null;
            if (r == null || GuildParts.Parts() == null)
            {
                return;
            }
            Try("result", delegate
            {
                RectTransform box = RevivalUI.Box(go.transform, "RevivalBossScore", 300f, -10f, 330f, 260f);
                Color soft = new Color(1f, 0.85f, 0.7f, 1f);
                GuildParts.Label(box, T("dealt"), 0f, 90f, 330f, 40f, 26, soft);
                GuildParts.Label(box, Num(r.Score), 0f, 30f, 330f, 80f, 64, new Color(1f, 0.93f, 0.6f, 1f));
                GuildParts.Label(box, r.Record == 1 ? T("record") : Fmt(T("yourBest"), Num(r.Best)), 0f, -35f, 330f, 40f, 24,
                    r.Record == 1 ? new Color(0.6f, 1f, 0.5f, 1f) : soft);
                if (r.Rank > 0)
                {
                    GuildParts.Label(box, Fmt(T("place"), r.Rank), 0f, -75f, 330f, 40f, 26, soft);
                }
            });
        }

        // ------------------------------------------------------------------------------------------------------------ server
        static void OnState(int retCode, PbMsg msg)
        {
            if (retCode != 0 || msg == null)
            {
                return;
            }
            BossState st = new BossState();
            st.Boss = msg.Str(1);
            st.NameKey = msg.Str(2);
            st.Role = msg.Str(3);
            st.Floor = msg.Str(4);
            st.EndTime = msg.Int(5);
            st.Tries = msg.Int(6);
            st.MaxTries = msg.Int(7, 3);
            st.Best = msg.Int(8);
            st.Rank = msg.Int(9);
            st.Players = msg.Int(10);
            List<PbMsg> rows = msg.Msgs(11);
            for (int i = 0; i < rows.Count; i++)
            {
                BossRow row = new BossRow();
                row.Rank = rows[i].Int(1);
                row.UserId = rows[i].Int(2);
                row.Name = rows[i].Str(3);
                row.Score = rows[i].Int(4);
                row.AvatarIcon = rows[i].Str(5);
                row.FrameIcon = rows[i].Str(6);
                st.Rows.Add(row);
            }
            _state = st;
            Try("render", Render);
        }

        /// <summary>Fight (the deck chooser's Fight, or the window's when there is no chooser): request9141 (Lua: Boss.StartFight).</summary>
        public static void StartFight()
        {
            RevivalMsgs.Send(9141);
        }

        static void OnFight(int retCode, PbMsg msg)
        {
            if (retCode != 0 || msg == null)
            {
                return;
            }
            string err = msg.Str(1);
            if (err != "")
            {
                RevivalUI.Toast(T("err_" + err));
                RevivalMsgs.Send(9140);
                return;
            }
            _result = null;
            try
            {
                BossDeck.Close();
            }
            catch (Exception)
            {
            }
            Close();
        }

        static void OnResult(int retCode, PbMsg msg)
        {
            if (retCode != 0 || msg == null)
            {
                return;
            }
            BossResult r = new BossResult();
            r.Score = msg.Int(1);
            r.Best = msg.Int(2);
            r.Record = msg.Int(3);
            r.Rank = msg.Int(4);
            r.Tries = msg.Int(5);
            _result = r;
        }

        internal static void Init()
        {
            RevivalMsgs.On(9140, OnState);
            RevivalMsgs.On(9141, OnFight);
            RevivalMsgs.On(9142, OnResult);
            RevivalHooks.On(RevivalHooks.LayerEnter, ResultLayerName, OnResultLayer);
            Log("ready");
        }
    }

    // The messages (9140-9142) are registered in BossWindow.Init (the game's PBNetMgr keeps one callback per id).
    [RevivalModule(Order = 400)]
    sealed class BossWindowModule : RevivalModule
    {
        public override string Name
        {
            get { return "Boss"; }
        }

        public override void OnInit()
        {
            BossWindow.Init();
        }
    }
}
