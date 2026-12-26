// REVIVAL: staff badges next to player names (developer, moderator, tester, official). C# port of content/lua/StaffBadge.lua.
//
// The server decides by account id who wears a badge (server/src/names.ts) and appends an invisible mark to that player's
// name in everything it sends: U+2063 (invisible separator) + one zero-width role character. Players cannot type it (the server
// removes these characters from chosen names), so the mark only ever comes from the server.
// This module finds Texts that carry the mark, removes it, and on the game's name label (UI_Common_PlayerName_Prefab: NickName
// Text + BattlePassIcon + FriendAttentionIcon + OfficialIcon in a HorizontalLayoutGroup) switches on the OfficialIcon, tinted
// per role. In other texts (a "Name: message" line) the mark is only removed. (The ported PlayerName handles its own label through
// Revival.Game.NameBadges and strips the mark itself; this scan covers every other Text and the circle reply padding.)
//
// When: from the per-frame tick (RevivalLoop.Tick): on every frame in which the UI root's child count changed (a layer opened or
// closed), otherwise every ScanEvery frames (names filled in later, list items reused while scrolling). Labels already handled are
// checked on the same schedule: if the game sets a new name, the label is handled again or put back.
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Revival.Game.Core;
using LayerManager = global::Game.UI.UIMgr.LayerManager;

namespace Revival.Game.Names
{
    [RevivalModule(Order = 500)]
    public sealed class StaffBadgesModule : RevivalModule
    {
        const char Mark = '\u2063';   // invisible separator; the role character follows it
        const int ScanEvery = 6;

        /// <summary>What was done to one Text (Lua: an entry of self.done).</summary>
        sealed class Entry
        {
            public string Shown;        // text we set
            public Transform Icon;      // OfficialIcon transform or null
            public bool PrevActive;
            public Image Img;
            public Color PrevColor;
            public Text Content;        // the reply row's text that was padded (circle replies)
            public string Name;
            public string Extra;        // the spaces added
            public string Padded;
            public string Unpadded;
            public int Pads;
        }

        readonly Dictionary<Text, Entry> _done = new Dictionary<Text, Entry>();
        readonly List<Text> _keys = new List<Text>();
        int _frame;
        int _rootCount = -1;
        Transform _root;
        int _scans;
        double _scanTime;
        bool _errLogged;

        public override string Name
        {
            get { return "StaffBadge"; }
        }

        public override void OnInit()
        {
            _frame = 0;
            _rootCount = -1;
            RevivalLoop.Tick += Late;
            Log("ready");
        }

        static void Log(string msg)
        {
            Debug.Log("[StaffBadge] " + msg);
        }

        // text without marks, and the role of a mark at its very end (null when there is none there)
        static string Parse(string s, out string role)
        {
            role = null;
            if (s.IndexOf(Mark) < 0)
            {
                return s;
            }
            System.Text.StringBuilder sb = new System.Text.StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == Mark && i + 1 < s.Length)
                {
                    i++;   // and its key
                    continue;
                }
                sb.Append(s[i]);
            }
            if (s.Length >= 2 && s[s.Length - 2] == Mark)
            {
                role = RoleOf(s[s.Length - 1]);
            }
            return sb.ToString();
        }

        static string Strip(string s)
        {
            string role;
            return Parse(s, out role);
        }

        static string RoleOf(char key)
        {
            switch (key)
            {
            case '\u200B': return "developer";
            case '\u200C': return "moderator";
            case '\u200D': return "tester";
            case '\u2060': return "official";
            default: return null;
            }
        }

        // tint of the gold Official icon per role (multiplies the sprite's colours, so gold can only turn greener or darker:
        // moderator comes out green, tester bronze; own icons per role need new sprites)
        static Color TintOf(string role)
        {
            switch (role)
            {
            case "moderator": return new Color(0.55f, 0.85f, 1f, 1f);
            case "tester": return new Color(0.9f, 0.62f, 0.48f, 1f);   // bronze
            default: return Color.white;   // developer, official
            }
        }

        Transform Root()
        {
            if (_root != null)
            {
                return _root;
            }
            try
            {
                LayerManager lm = LayerManager.GetInstance();
                _root = lm != null ? lm.GetRootCanvas() : null;
            }
            catch (System.Exception)
            {
                _root = null;
            }
            return _root;
        }

        void Late()
        {
            _frame++;
            Transform root = Root();
            int n = root != null ? root.childCount : -1;
            if (n == _rootCount && _frame % ScanEvery != 0)
            {
                return;
            }
            _rootCount = n;
            double t0 = Time.realtimeSinceStartup;
            try
            {
                Scan();
            }
            catch (System.Exception err)
            {
                if (!_errLogged)
                {
                    _errLogged = true;
                    Log("scan: " + err);
                }
            }
            _scans++;
            _scanTime += Time.realtimeSinceStartup - t0;
            if (_scans == 200)
            {
                Log("200 scans, " + (_scanTime * 5).ToString("0.00") + " ms each on average");
            }
        }

        void Scan()
        {
            // labels handled before: still ours, changed by the game, or gone
            _keys.Clear();
            foreach (KeyValuePair<Text, Entry> kv in _done)
            {
                _keys.Add(kv.Key);
            }
            for (int k = 0; k < _keys.Count; k++)
            {
                Text t = _keys[k];
                Entry e = _done[t];
                if (t == null)
                {
                    _done.Remove(t);
                    continue;
                }
                string s = t.text;
                if (s != e.Shown)
                {
                    Undo(e);
                    _done.Remove(t);
                }
                else
                {
                    if (e.Icon != null && !e.Icon.gameObject.activeSelf)
                    {
                        e.Icon.gameObject.SetActive(true);   // the game refreshed the label's icons without a new name
                    }
                    // the row's text was set again (its padding is the game's again): pad it once more. Only while the label still
                    // sits in that row: list rows are recycled (e.g. after a delete), and a label that moved on kept re-padding its
                    // old row, which the row's own label padded too (the reply grew every scan)
                    if (e.Content != null && e.Content.text != e.Padded)
                    {
                        if (t.transform.IsChildOf(e.Content.transform))
                        {
                            Pad(e);
                        }
                        else
                        {
                            e.Content = null;
                        }
                    }
                }
            }
            UnityEngine.Object[] arr = UnityEngine.Object.FindObjectsByType(typeof(Text), FindObjectsSortMode.None);
            for (int i = 0; i < arr.Length; i++)
            {
                Text t = arr[i] as Text;
                if (t == null)
                {
                    continue;
                }
                string s = t.text;
                if (s != null && s.IndexOf(Mark) >= 0)
                {
                    Apply(t, s);
                }
            }
        }

        void Apply(Text t, string s)
        {
            string role;
            string clean = Parse(s, out role);
            Entry e = new Entry();
            e.Shown = clean;
            t.text = clean;
            if (role != null)
            {
                Transform parent = t.transform.parent;
                Transform icon = parent != null ? parent.Find("OfficialIcon") : null;
                if (icon != null && t.name.StartsWith("NickName", System.StringComparison.Ordinal))
                {
                    Image img = icon.GetComponent<Image>();
                    e.Icon = icon;
                    e.PrevActive = icon.gameObject.activeSelf;
                    if (img != null)
                    {
                        e.Img = img;
                        e.PrevColor = img.color;
                        img.color = TintOf(role);
                    }
                    icon.gameObject.SetActive(true);
                    try
                    {
                        FindContent(t, e);
                    }
                    catch (System.Exception err)
                    {
                        Log("pad: " + err);
                    }
                }
            }
            _done[t] = e;
        }

        // Circle replies (UIFriendGroupMomentReplyItem) lay the name label over the reply text and keep room for it with an invisible
        // copy of the name: '<color=#421B0A00>Bob448      </color>:Nice!' (alpha 00; the spaces stand for the label's icons, counted
        // when the row was built, GetNameEmptySpace). The badge icon comes on later, so it covered ':Nice!'. Find the row's text with a
        // transparent block holding this label's name and add spaces inside it as wide as the icon. "@name" replies have a second
        // block for the other name; the one that matches is padded.
        // Returns the index to insert at (just before the block's '</color>'), or -1.
        static int FindBlock(string s, string name)
        {
            const string Open = "<color=#";
            const string Close = "</color>";
            int from = 0;
            while (true)
            {
                // '<color=#' + 6 hex digits + '00' + '>'
                int i = s.IndexOf(Open, from, System.StringComparison.Ordinal);
                if (i < 0)
                {
                    return -1;
                }
                int innerStart = i + Open.Length + 8 + 1;
                if (!IsBlockHead(s, i + Open.Length))
                {
                    from = i + 1;   // Lua find: the pattern is tried again from the next position
                    continue;
                }
                int close = s.IndexOf(Close, innerStart, System.StringComparison.Ordinal);
                if (close < 0)
                {
                    return -1;   // no closing tag: no later block can have one either
                }
                string inner = s.Substring(innerStart, close - innerStart);
                string clean = Strip(inner);
                if (clean.TrimEnd(' ', '\t', '\n', '\v', '\f', '\r') == name)
                {
                    return close;
                }
                from = close + Close.Length;
            }
        }

        // 6 hex digits, "00", ">" at s[at ...]
        static bool IsBlockHead(string s, int at)
        {
            if (at + 9 > s.Length)
            {
                return false;
            }
            for (int k = 0; k < 6; k++)
            {
                if (!IsHex(s[at + k]))
                {
                    return false;
                }
            }
            return s[at + 6] == '0' && s[at + 7] == '0' && s[at + 8] == '>';
        }

        static bool IsHex(char c)
        {
            return (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
        }

        void FindContent(Text t, Entry e)
        {
            string name = e.Shown;
            Transform tr = t.transform;
            for (int step = 0; step < 4; step++)
            {
                tr = tr.parent;
                if (tr == null)
                {
                    return;
                }
                Component[] texts = tr.GetComponentsInChildren(typeof(Text), true);
                for (int i = 0; i < texts.Length; i++)
                {
                    Text c = texts[i] as Text;
                    // only the reply row this label belongs to (its name labels sit under the row's text object): the post's own
                    // author label is near the same rows, and two labels padding one text re-padded it forever (a staff member
                    // replying under their own post: the reply grew by the icon's spaces every scan)
                    if (c != null && c != t && c.text != null && t.transform.IsChildOf(c.transform) && FindBlock(Strip(c.text), name) >= 0)
                    {
                        RectTransform icon = e.Icon.GetComponent<RectTransform>();
                        float scale = c.transform.lossyScale.x;
                        float width = (icon.sizeDelta.x + 4f) * icon.lossyScale.x / (scale != 0f ? scale : 1f);
                        string basis = c.text;
                        c.text = "a" + new string(' ', 20) + "a";
                        float w20 = c.preferredWidth;
                        c.text = "aa";
                        float per = (w20 - c.preferredWidth) / 20f;
                        c.text = basis;
                        if (per <= 0f)
                        {
                            return;
                        }
                        e.Content = c;
                        e.Name = name;
                        e.Extra = new string(' ', Mathf.Max(0, Mathf.CeilToInt(width / per)));
                        Pad(e);
                        return;
                    }
                }
            }
        }

        static void Pad(Entry e)
        {
            // a safety net: the game sets a row's text a few times at most; more means something else keeps changing it
            e.Pads++;
            if (e.Pads > 20)
            {
                e.Content = null;
                return;
            }
            string s = Strip(e.Content.text);   // marks out first, so the scan does not rewrite (and re-pad) this text
            int at = FindBlock(s, e.Name);
            if (at < 0)
            {
                e.Padded = s;
                return;
            }
            e.Unpadded = s;
            e.Padded = s.Substring(0, at) + e.Extra + s.Substring(at);
            e.Content.text = e.Padded;
        }

        static void Undo(Entry e)
        {
            if (e.Icon != null)
            {
                e.Icon.gameObject.SetActive(e.PrevActive);
                if (e.Img != null)
                {
                    e.Img.color = e.PrevColor;
                }
            }
            if (e.Content != null && e.Content.text == e.Padded && e.Unpadded != null)
            {
                e.Content.text = e.Unpadded;
            }
            // a new text with a mark is handled by the scan right after this
        }
    }
}
