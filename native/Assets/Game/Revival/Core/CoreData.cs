// REVIVAL core: the original game's Lua bootstrap data and helpers, as C#.
//   MapDefine  <- Const/MapDefine.lua   (the _em... enum tables)
//   EventID    <- Const/EventID.lua     (event names -> ids, 1-based in list order, as Lua assigned them)
//   EventBus   <- Utility/events.lua    (g_EventDispatcher / SendEvent)
//   CoreUtil   <- Utility/Tools.lua     (the pure helper functions; the string.* extensions and clone/IsInTable are C# built-ins)
// Not ported: Window.lua (the Lua window base class: OpenWindow / RegisterEvent by function name; C# screens are MonoBehaviours),
// PBMap.lua (id -> "responseN" names, only Lua's decoder needed it; the protoc classes carry their own), class/functions/Vector*...
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Revival.Game.Core
{
    public static class MapDefine
    {
        /// <summary>_emCommonSoundType: the keys AudioMgr.PlayEffect(key) takes (the game's own UIPlaySound.CommonSoundType enum has the
        /// same names, in this order).</summary>
        public static class CommonSound
        {
            public const string Btn001 = "Btn001";
            public const string Btn002 = "Btn002";
            public const string Btn003 = "Btn003";
            public const string Btn004 = "Btn004";
            public const string UiCardError = "UiCardError";
            public const string UiCard = "UiCard";
            public const string UiCardDrag = "UiCardDrag";
            public const string StarUp = "StarUp";
            public const string RankUp = "RankUp";
            public const string LevelUp = "LevelUp";
            public const string CardUnlock = "CardUnlock";
            public const string SpecialItem = "SpecialItem";
            public const string FinalAttack = "FinalAttack";
            public const string FightVictory = "FightVictory";
            public const string FightFail = "FightFail";
            public const string BattleTurn = "BattleTurn";
            public const string JobDone = "JobDone";
            public const string GameStart = "GameStart";
            public const string MatchStart = "MatchStart";
            public const string MatchSucceed = "MatchSucceed";
            public const string CountDown = "CountDown";
            public const string CountDown2 = "CountDown2";
            public const string CountDown3 = "CountDown3";
            public const string Bubble = "Bubble";
            public const string UiFinalAttack = "UiFinalAttack";
            public const string ItemGet = "ItemGet";
            public const string ShowCard = "ShowCard";
            public const string CardCancel = "CardCancel";
            public const string FinalAttackSing = "FinalAttackSing";
            public const string FinalAttackCancel = "FinalAttackCancel";
            public const string CardCreate = "CardCreate";
            public const string CardReturn = "CardReturn";
            public const string CardCheck = "CardCheck";
            public const string CardSelectInterface = "CardSelectInterface";
            public const string CardDisappear = "CardDisappear";
            public const string PeakCardAppear = "PeakCardAppear";
            public const string PeakReady = "PeakReady";
            public const string NewerPackReady = "NewerPackReady";
            public const string NewerLevelUnlock = "NewerLevelUnlock";
            public const string UnpackingUnfold = "UnpackingUnfold";
        }

        /// <summary>_emNoticeStatus</summary>
        public static class NoticeStatus
        {
            public const int Off = 0;
            public const int On = 1;
        }

        /// <summary>_emNoticeTypeEnum</summary>
        public static class NoticeType
        {
            public const int Notice = 1;
            public const int Events = 2;
            public const int Special = 3;
        }

        /// <summary>_emActiveType</summary>
        public static class ActiveType
        {
            public const int Notice = 1;   // announcement
            public const int Active = 2;   // activity
        }

        /// <summary>_emMainLayerType (Count = number of values)</summary>
        public static class MainLayerType
        {
            public const int Shop = 0;
            public const int BattlePass = 1;
            public const int Card = 2;
            public const int Arena = 3;    // preset decks, ranked, draft
            public const int Union = 4;    // guild
            public const int Moments = 5;  // circle
            public const int Friends = 6;
            public const int Count = 7;
        }

        /// <summary>_emActivityType</summary>
        public static class ActivityType
        {
            public const int TimeAwardUI = 1;
        }
    }

    public static class EventID
    {
        // order = the id (Lua: g_EventList[name] = index in _Event, from 1)
        static readonly string[] Names =
        {
            "UpdateLeftScrollView",          // NoticeUIPanel
            "UpdateLeftScrollViewItem",
            "UpdateActive2LeftScrollView",   // Active2UIPanel
        };

        public const int UpdateLeftScrollView = 1;
        public const int UpdateLeftScrollViewItem = 2;
        public const int UpdateActive2LeftScrollView = 3;

        /// <summary>g_EventList[name]; 0 when the name is not an event.</summary>
        public static int Of(string name)
        {
            for (int i = 0; i < Names.Length; i++)
            {
                if (Names[i] == name)
                {
                    return i + 1;
                }
            }
            return 0;
        }
    }

    /// <summary>fn(args) of EventBus.</summary>
    public delegate void BusHandler(object[] args);

    /// <summary>g_EventDispatcher: AddListener / RemoveListener / Brocast (SendEvent) by event id. Main thread only.</summary>
    public static class EventBus
    {
        static readonly Dictionary<int, List<BusHandler>> Listeners = new Dictionary<int, List<BusHandler>>();

        public static void Add(int evt, BusHandler fn)
        {
            if (fn == null)
            {
                return;
            }
            List<BusHandler> list;
            if (!Listeners.TryGetValue(evt, out list))
            {
                list = new List<BusHandler>();
                Listeners[evt] = list;
            }
            list.Add(fn);
        }

        public static void Remove(int evt, BusHandler fn)
        {
            List<BusHandler> list;
            if (Listeners.TryGetValue(evt, out list))
            {
                list.Remove(fn);
            }
        }

        /// <summary>SendEvent(event, ...): runs every listener (a copy of the list: they may Add / Remove). No listener is not an error.</summary>
        public static void Send(int evt, params object[] args)
        {
            List<BusHandler> list;
            if (!Listeners.TryGetValue(evt, out list) || list.Count == 0)
            {
                return;
            }
            BusHandler[] copy = list.ToArray();
            for (int i = 0; i < copy.Length; i++)
            {
                try
                {
                    copy[i](args);
                }
                catch (Exception e)
                {
                    Debug.LogError("[EventBus] " + evt + ": " + e);
                }
            }
        }
    }

    /// <summary>The pure helper functions of Tools.lua.</summary>
    public static class CoreUtil
    {
        /// <summary>float_equal(x, v): within 0.000001 of v.</summary>
        public static bool FloatEqual(double x, double v)
        {
            const double eps = 0.000001;
            return (v - eps) < x && x < (v + eps);
        }

        static string Pad(long n)
        {
            return n >= 10 ? n.ToString(CultureInfo.InvariantCulture) : "0" + n.ToString(CultureInfo.InvariantCulture);
        }

        // Lua's % is floored (never negative for a positive divisor)
        static long FloorMod(long a, long b)
        {
            long m = a % b;
            return m < 0 ? m + b : m;
        }

        static long FloorDiv(long a, long b)
        {
            long q = a / b;
            return (a % b != 0 && (a < 0) != (b < 0)) ? q - 1 : q;
        }

        /// <summary>GetTimeFormat: "HH:MM:SS" from one hour on, "MM:SS" from one minute, else "00:SS" ("" for a negative time).</summary>
        public static string TimeFormat(double seconds)
        {
            long total = (long)Math.Floor(seconds);
            long hours = FloorDiv(total, 3600);
            long minutes = FloorDiv(FloorMod(total, 3600), 60);
            long sec = FloorMod(total, 60);
            if (hours > 0)
            {
                return Pad(hours) + ":" + Pad(minutes) + ":" + Pad(sec);
            }
            if (hours == 0 && minutes > 0)
            {
                return Pad(minutes) + ":" + Pad(sec);
            }
            if (hours == 0 && minutes == 0 && sec >= 0)
            {
                return "00:" + Pad(sec);
            }
            return "";
        }

        /// <summary>GetScendTimeFormat: always "HH:MM:SS".</summary>
        public static string TimeFormatHms(double seconds)
        {
            long total = (long)Math.Floor(seconds);
            long hours = FloorDiv(total, 3600);
            long minutes = FloorDiv(FloorMod(total, 3600), 60);
            long sec = FloorMod(total, 60);
            return Pad(hours) + ":" + Pad(minutes) + ":" + Pad(sec);
        }

        /// <summary>GetTimeFormatTxt: "2时5分" style text (the units are the Chinese ones the original prints, each in a
        /// &lt;color&gt; tag; color "#ffffff" when null). From one hour on there are no seconds.</summary>
        public static string TimeFormatText(double seconds, string color = null)
        {
            string c = color ?? "#ffffff";
            long total = (long)Math.Floor(seconds);
            long hours = FloorDiv(total, 3600);
            long minutes = FloorDiv(FloorMod(total, 3600), 60);
            long sec = FloorMod(total, 60);
            StringBuilder sb = new StringBuilder();
            if (hours > 0)
            {
                sb.Append(hours).Append("<color=").Append(c).Append(">时</color>");   // hour
                if (minutes > 0)
                {
                    sb.Append(minutes).Append("<color=").Append(c).Append(">分</color>");   // minute
                }
                return sb.ToString();
            }
            if (minutes > 0)
            {
                sb.Append(minutes).Append("<color=").Append(c).Append(">分</color>");
            }
            if (sec > 0 || (minutes == 0 && sec == 0))
            {
                sb.Append(sec).Append("<color=").Append(c).Append(">秒</color>");   // second
            }
            return sb.ToString();
        }

        /// <summary>KeepOneDecimalPlaces: rounded half up to one decimal.</summary>
        public static double RoundOneDecimal(double value)
        {
            return Math.Floor(value * 10.0 + 0.5) * 0.1;
        }

        /// <summary>OneDecimalString: "12.3"; "0" for zero.</summary>
        public static string OneDecimalString(double value)
        {
            double r = RoundOneDecimal(value);
            return r == 0.0 ? "0" : r.ToString("0.0", CultureInfo.InvariantCulture);
        }

        /// <summary>RoundDown: one decimal rounding first, then towards zero for positives; negatives go away from zero (as the original).</summary>
        public static int RoundDown(double num)
        {
            if (num >= 0)
            {
                return (int)Math.Floor(RoundOneDecimal(num));
            }
            return -(int)Math.Ceiling(Math.Abs(RoundOneDecimal(Math.Abs(num))));
        }

        /// <summary>NumberToIconNum: 123 -> "{m_1}{m_2}{m_3}" (digits drawn as images in the original's rich text).</summary>
        public static string NumberToIconNum(int num)
        {
            if (num < 10)
            {
                return "{m_" + num.ToString(CultureInfo.InvariantCulture) + "}";
            }
            StringBuilder sb = new StringBuilder();
            string s = num.ToString(CultureInfo.InvariantCulture);
            for (int i = 0; i < s.Length; i++)
            {
                sb.Append("{m_").Append(s[i]).Append('}');
            }
            return sb.ToString();
        }

        /// <summary>IsOuNumber: even.</summary>
        public static bool IsEven(long num)
        {
            return num % 2 == 0;
        }

        /// <summary>HexToColor: "FFFFFF" (or "RRGGBBAA", the alpha is ignored as in the original: tables only had RGB) to a Color.</summary>
        public static Color HexToColor(string hex, float alpha = 1f)
        {
            if (hex == null)
            {
                return new Color(0f, 0f, 0f, alpha);
            }
            if (hex.StartsWith("#", StringComparison.Ordinal))
            {
                hex = hex.Substring(1);
            }
            return new Color(Channel(hex, 0), Channel(hex, 2), Channel(hex, 4), alpha);
        }

        static float Channel(string hex, int at)
        {
            if (hex.Length < at + 2)
            {
                return 0f;
            }
            int v;
            if (!int.TryParse(hex.Substring(at, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v))
            {
                return 0f;
            }
            return v / 255f;
        }
    }
}
