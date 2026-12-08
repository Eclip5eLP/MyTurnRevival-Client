// REVIVAL: Ranked mode (C# version of content/lua/RankedMode.lua, which the live APK needed because its C# could not change).
// The mode panel gets a Ranked card (UIMainUILobbyTypeDialog); Ranked plays the Standard lobby (lobby type 0, battleType 5,
// saved deck); the server (server/src/rankedmode.ts) only moves the Standard rank for players who picked Ranked and matches
// ranked players only with each other (AI fallback as before).
//
// Messages (revival-only id range 9100-9199; not in Protocol.proto, so encoded here by hand, field numbers as rankedmode.ts):
//   request9103 {1 set (0 query / 1 set), 2 ranked 0|1} -> response9103 {1 ranked}
//   push 9104 {1 ranked, 2 battleId, 3 crystals} right before a battle's result (1444): whether that battle was Ranked and the
//   crystals it gave (the victory screen shows only gold: UxBattleResultLayer adds a Crystal row).
// The ranked state is asked for once per lobby instance (UILobbyMainUILayer.OnEnter) and set by the mode cards.
//
// Note: inside namespace Revival.Game, "Game" means Revival.Game, so game classes are named through the usings.
using System;
using System.IO;
using System.Text.RegularExpressions;
using Game.Manager;
using Game.Manager.Net;
using Google.Protobuf;
using Protocol;
using Tools;
using UnityEngine;

namespace Revival.Game
{
    public static class RankedMode
    {
        const int PidMode = 9103, PidBattle = 9104;

        static PBNetMgr _registered;

        /// <summary>0/1 from the server; -1 until the first reply.</summary>
        public static int Ranked { get; private set; } = -1;

        public static bool IsRanked => Ranked == 1;

        /// <summary>From the last 9104 (stays until the next battle's): whether that battle was Ranked, the crystals it gave.</summary>
        public static bool LastBattleRanked { get; private set; }

        public static int LastCrystals { get; private set; }

        /// <summary>The ranked state changed (reply or a mode card): the lobby re-titles its mode button.</summary>
        public static event Action Changed;

        static void Log(string s) => Debug.Log("[RankedMode] " + s);

        static void Ensure()
        {
            PBNetMgr net = Singleton<PBNetMgr>.Ref();
            if (_registered == net) return;
            _registered = net;
            net.RegMessage(PidMode, OnMode);
            net.RegMessage(PidBattle, OnBattle);
        }

        /// <summary>Ask the server (set 0). Once per lobby instance (relogin, other account).</summary>
        public static void Query()
        {
            Ensure();
            Send(0, 0);
        }

        /// <summary>A mode card was picked: Ranked (1) or Standard (0).</summary>
        public static void Set(int ranked)
        {
            Ensure();
            Ranked = ranked;
            Send(1, ranked);
            Changed?.Invoke();
        }

        static void Send(int set, int ranked)
        {
            var ms = new MemoryStream();
            var o = new CodedOutputStream(ms);
            o.WriteTag(1, WireFormat.WireType.Varint);
            o.WriteInt32(set);
            o.WriteTag(2, WireFormat.WireType.Varint);
            o.WriteInt32(ranked);
            o.Flush();
            Singleton<PBNetMgr>.Ref().LuaSendMessage(PidMode, ms.ToArray(), null, false);
        }

        static bool OnMode(AddField ext, Stream stream)
        {
            if (ext.Errcode != 0) return false;
            int ranked = 0;
            var input = new CodedInputStream(stream);
            uint tag;
            while ((tag = input.ReadTag()) != 0)
            {
                if (WireFormat.GetTagFieldNumber(tag) == 1) ranked = input.ReadInt32();
                else input.SkipLastField();
            }
            Ranked = ranked;
            Log("ranked = " + ranked);
            Changed?.Invoke();
            return true;
        }

        static bool OnBattle(AddField ext, Stream stream)
        {
            if (ext.Errcode != 0) return false;
            int ranked = 0, crystals = 0;
            string battleId = "";
            var input = new CodedInputStream(stream);
            uint tag;
            while ((tag = input.ReadTag()) != 0)
            {
                switch (WireFormat.GetTagFieldNumber(tag))
                {
                case 1: ranked = input.ReadInt32(); break;
                case 2: battleId = input.ReadString(); break;
                case 3: crystals = input.ReadInt32(); break;
                default: input.SkipLastField(); break;
                }
            }
            LastBattleRanked = ranked == 1;
            LastCrystals = crystals;
            Log("battle " + battleId + " ranked = " + ranked + ", crystals = " + crystals);
            return true;
        }
    }

    /// <summary>Ranked mode texts in the client's text language (zh / zht / ja / en as LanguageMgr resolves it, anything else
    /// en). Standard and Ranked come from Cfg_Language where it has them (UI_ModeSelect_PreGroupType,
    /// UI_Battle_ResultInfoLayer_Prefab_5); the rest are our own (no Cfg_Language row says them).</summary>
    public static class RankedTexts
    {
        public const string KeyRanked = "UI_Battle_ResultInfoLayer_Prefab_5";
        public const string KeyStandard = "UI_ModeSelect_PreGroupType";
        public const string KeyChooser = "UI_TeamLineup_PreGroup";
        public const string KeyRankRules = "UI_Lobby_PVP_Idle_InfoContent";   // the game's Standard rules text: it describes the ranks

        // standard, ranked, rankedMode, crystal, standardTips, rankedTips, rankedTitle, standardInfo, rankedHead
        static readonly string[] En =
        {
            "Standard", "Ranked", "Ranked mode", "Crystal",
            "Play your saved deck\nJust for fun:\nyour rank stays the same",
            "Play your saved deck\nWins and losses\nchange your rank",
            "About Ranked",
            "<size=21><size=28><color=#5b2c18>[Standard]</color></size>\n    · Play your saved deck against other players (or the AI when no one is free)\n    · Just for fun: wins and losses don't change your rank\n    · Card stars, Star Road stars and gold are earned as usual\n<size=28><color=#5b2c18>[Ranked]</color></size>\n    · Want your games to count? Pick the Ranked card: same rules, and your rank moves</size>",
            "<size=28><color=#5b2c18>[Ranked]</color></size>\n    · Play your saved deck: wins and losses change your rank\n    · You only meet other Ranked players (or the AI when no one is free)\n",
        };

        static readonly string[] Zh =
        {
            "标准模式", "排位赛", "排位模式", "水晶",
            "使用你保存的卡组\n休闲娱乐：\n段位不会变化",
            "使用你保存的卡组\n胜负将会\n影响你的段位",
            "排位赛说明",
            "<size=21><size=28><color=#5b2c18>[标准模式]</color></size>\n    · 使用你保存的卡组与其他玩家对战（无人匹配时为AI）\n    · 休闲娱乐：胜负不会影响段位\n    · 卡牌星级、星光之路星数与金币照常获得\n<size=28><color=#5b2c18>[排位赛]</color></size>\n    · 想让对局计入段位？请选择排位赛：规则相同，段位会变化</size>",
            "<size=28><color=#5b2c18>[排位赛]</color></size>\n    · 使用你保存的卡组对战：胜负会影响段位\n    · 只会匹配到同样选择排位赛的玩家（无人匹配时为AI）\n",
        };

        static readonly string[] Zht =
        {
            "標準模式", "排位賽", "排位模式", "水晶",
            "使用你保存的卡組\n休閒娛樂：\n段位不會變化",
            "使用你保存的卡組\n勝負將會\n影響你的段位",
            "排位賽說明",
            "<size=21><size=28><color=#5b2c18>[標準模式]</color></size>\n    · 使用你保存的卡組與其他玩家對戰（無人匹配時為AI）\n    · 休閒娛樂：勝負不會影響段位\n    · 卡牌星級、星光之路星數與金幣照常獲得\n<size=28><color=#5b2c18>[排位賽]</color></size>\n    · 想讓對局計入段位？請選擇排位賽：規則相同，段位會變化</size>",
            "<size=28><color=#5b2c18>[排位賽]</color></size>\n    · 使用你保存的卡組對戰：勝負會影響段位\n    · 只會匹配到同樣選擇排位賽的玩家（無人匹配時為AI）\n",
        };

        static readonly string[] Ja =
        {
            "レギュラー", "ランクマッチ", "ランクマッチ", "ダイヤ",
            "保存したデッキで対戦\n気軽に楽しもう：\nランクは変動しません",
            "保存したデッキで対戦\n勝敗によって\nランクが変動します",
            "ランクマッチについて",
            "<size=21><size=28><color=#5b2c18>[レギュラー]</color></size>\n    · 保存したデッキで他のプレイヤーと対戦（相手がいない時はAI）\n    · 気軽に楽しもう：勝敗でランクは変動しません\n    · カードのスター、スターロードのスター、ゴールドは通常どおり獲得できます\n<size=28><color=#5b2c18>[ランクマッチ]</color></size>\n    · ランクを上げたいならランクマッチを選ぼう：ルールは同じで、ランクが変動します</size>",
            "<size=28><color=#5b2c18>[ランクマッチ]</color></size>\n    · 保存したデッキで対戦：勝敗によってランクが変動します\n    · 対戦相手はランクマッチを選んだプレイヤーのみ（相手がいない時はAI）\n",
        };

        static readonly string[] De =
        {
            "Standard", "Rangliste", "Ranglistenmodus", "Kristall",
            "Spiele dein gespeichertes Deck\nNur zum Spaß:\nDein Rang bleibt gleich",
            "Spiele dein gespeichertes Deck\nSiege und Niederlagen\nändern deinen Rang",
            "Über Rangliste",
            "<size=21><size=28><color=#5b2c18>[Standard]</color></size>\n    · Spiele dein gespeichertes Deck gegen andere Spieler (oder die KI, wenn niemand frei ist)\n    · Nur zum Spaß: Siege und Niederlagen ändern deinen Rang nicht\n    · Kartensterne, Sterne des Sternenpfads und Gold gibt es wie gewohnt\n<size=28><color=#5b2c18>[Rangliste]</color></size>\n    · Deine Spiele sollen zählen? Wähle die Ranglistenkarte: gleiche Regeln, aber dein Rang ändert sich</size>",
            "<size=28><color=#5b2c18>[Rangliste]</color></size>\n    · Spiele dein gespeichertes Deck: Siege und Niederlagen ändern deinen Rang\n    · Du triffst nur auf andere Ranglistenspieler (oder die KI, wenn niemand frei ist)\n",
        };

        static string[] Table()
        {
            LanguageMgr mgr = Singleton<LanguageMgr>.Ref();
            switch (mgr.GetLanguageShort(mgr.GetLanguage()))
            {
            case "zh": return Zh;
            case "zht": return Zht;
            case "ja": return Ja;
            case "de": return De;
            default: return En;
            }
        }

        /// <summary>Cfg_Language text in the client language; null when the key is missing (LanguageMgr gives "" then).</summary>
        public static string Cfg(string key)
        {
            string s = LanguageMgr.LanguageUI(key);
            return string.IsNullOrEmpty(s) || s == key ? null : s;
        }

        public static string Standard => Cfg(KeyStandard) ?? Table()[0];
        public static string Ranked => Cfg(KeyRanked) ?? Table()[1];
        public static string RankedModeTitle => Table()[2];
        public static string Crystal => Cfg("itemName_diamond") ?? Table()[3];
        public static string StandardTips => Table()[4];
        public static string RankedTips => Table()[5];
        public static string RankedTitle => Table()[6];

        /// <summary>The Standard card's rules popup: casual play. Its size tags take the numbers the game's own rules text uses.</summary>
        public static string StandardInfo
        {
            get
            {
                Sizes(out string outer, out string head);
                return Sized(Table()[7], outer, head);
            }
        }

        /// <summary>The Ranked card's rules popup: our Ranked part, then the "[Ranks]" part of the game's rules text (from its
        /// second heading on, with the outer &lt;/size&gt; at its end).</summary>
        public static string RankedInfo
        {
            get
            {
                string rules = Cfg(KeyRankRules) ?? "";
                Sizes(out string outer, out string head);
                string mark = "<size=" + head + "><color=#5b2c18>";
                int first = rules.IndexOf(mark, StringComparison.Ordinal);
                int second = first >= 0 ? rules.IndexOf(mark, first + 1, StringComparison.Ordinal) : -1;
                string ranks = second >= 0 ? rules.Substring(second) : "";
                ranks = ranks.Replace("Standard has 15 ranks", "Ranked has 15 ranks");
                string s = "<size=" + outer + ">" + Sized(Table()[8], outer, head) + ranks;
                return second >= 0 ? s : s + "</size>";
            }
        }

        // the game's rules text is "<size=O><size=H>[Preset decks]...<size=H>[Ranks]...</size>"
        static void Sizes(out string outer, out string head)
        {
            string rules = Cfg(KeyRankRules) ?? "";
            Match m = Regex.Match(rules, "^<size=(\\d+)>(?:<size=(\\d+)>)?");
            outer = m.Success ? m.Groups[1].Value : "21";
            head = m.Success && m.Groups[2].Success ? m.Groups[2].Value : "28";
        }

        public static string Sized(string s)
        {
            Sizes(out string outer, out string head);
            return Sized(s, outer, head);
        }

        static string Sized(string s, string outer, string head) =>
            s.Replace("<size=21>", "<size=" + outer + ">").Replace("<size=28>", "<size=" + head + ">");
    }
}
