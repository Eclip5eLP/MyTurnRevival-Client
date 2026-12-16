// REVIVAL guilds: the screens for a player without a guild and the dialogs (C# port of content/lua/Guild.lua, "not in one" to
// "ranking"): Find (search field, guild rows), Create, the create / settings form, another guild's public page, the ranking board.
// Part of GuildScreen (see GuildScreen.cs).
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Revival.Game.Core;
using static Revival.Game.Guilds.GuildParts;
using static Revival.Game.Guilds.GuildTexts;

namespace Revival.Game.Guilds
{
    public static partial class GuildScreen
    {
        static InputField _searchField;
        static string _lastSearch = "";
        static Transform _rankUI;
        // the ranking board: 1 = rank points / 2 = wins, 1 = this season / 2 = all time
        static int _rankBy = 1;
        static int _rankScope = 1;

        static void ForgetBrowse()
        {
            _searchField = null;
            _lastSearch = "";
            _rankUI = null;
            _rankBy = 1;
            _rankScope = 1;
        }

        // ---------------------------------------------------------------------------------------------------- not in one
        // Find: search field, guild rows from the leaderboard (List1 row, emblem in the avatar disc, name, members / level), Join

        /// <summary>The Join / Apply button's text, and whether it can be pressed (canJoin: 0 join, 1 apply, 2 full, 3 level too low).</summary>
        static string JoinLabel(GuildBrief b, out bool can)
        {
            string label = T("join");
            can = true;
            if (b.CanJoin == 1)
            {
                label = T("apply");
            }
            else if (b.CanJoin == 2)
            {
                label = T("full");
                can = false;
            }
            else if (b.CanJoin == 3)
            {
                label = T("lv") + " " + b.MinLevel + "+";
                can = false;
            }
            return label;
        }

        static Transform GuildRow(Transform parent, GuildBrief b)
        {
            GuildPartSet parts = Parts();
            // the leaderboard row at its own size: the emblem in the rank column, name + description (or leader), the member count in
            // the score slot; Join / Apply beside it
            Transform it = RevivalUI.Clone(RevivalUI.Path(parts.Rank, "Panel/ImageBg/Center/Scroll View/Viewport/Content/Item"), parent, "Guild");
            RevivalUI.Place(it, -130f, 0f, 587f, 103f);
            RevivalUI.StripLang(it);
            Show(RevivalUI.Path(it, "rank/img_rank"), false);
            SetTxt(RevivalUI.Path(it, "rank/text_rank"), "");
            Transform rk = RevivalUI.Path(it, "rank");
            if (rk != null)
            {
                Icon(rk, b.Icon, 0f, 0f, 58f);
            }
            Transform icon = RevivalUI.Path(it, "icon");
            Show(icon, false);
            Transform info = RevivalUI.Path(it, "info");
            if (info != null)
            {
                RectTransform ir = RevivalUI.RT(info);
                Vector2 fp = ir.anchoredPosition;
                ir.anchoredPosition = new Vector2(fp.x - 80f, fp.y);   // into the avatar slot's room
            }
            Show(RevivalUI.Path(info, "text_name"), true);
            SetTxt(RevivalUI.Path(info, "text_name"), b.Name);
            string lvl = T("lv") + " " + b.MinLevel + "+  ·  " + (b.JoinMode == 1 ? T("byApp") : T("anyone"));
            SetTxt(RevivalUI.Path(info, "text_sign"), (b.Desc != "" ? b.Desc : (T("leader") + ": " + b.Leader)) + "\n" + lvl);
            Fit(RevivalUI.Path(info, "text_sign"), 12);
            Show(RevivalUI.Path(it, "img_grade"), false);
            Transform sc = RevivalUI.Path(it, "Score");
            Show(sc, true);
            SetTxt(sc != null && sc.childCount > 1 ? sc.GetChild(1) : null, T("memberTab"));
            SetTxt(RevivalUI.Path(sc, "Text"), b.Members + "/" + b.Max);
            Fit(RevivalUI.Path(sc, "Text"), 14);
            bool can;
            string label = JoinLabel(b, out can);
            bool canJoin = can;
            Transform btn = Btn(parent, label, 315f, 0f, 170f, 66f, () =>
            {
                if (canJoin)
                {
                    RevivalMsgs.Send(9125, new PbWriter().Int(1, b.Id));
                }
            }, canJoin);
            if (!canJoin)
            {
                Disable(btn);
            }
            RevivalUI.OnClick(it, () => OpenPublic(b.Id));
            return it;
        }

        internal static void RenderFind(List<GuildBrief> list)
        {
            RectTransform page = Page();
            _searchField = InputBox(page, T("search"), _lastSearch, -160f, 250f, 520f, 56f, 20);
            Btn(page, T("searchBtn"), 185f, 250f, 150f, 58f, () =>
            {
                _lastSearch = _searchField.text;
                RevivalMsgs.Send(9121, new PbWriter().String(1, _searchField.text));
            }, true);
            Btn(page, T("shuffle"), 345f, 250f, 150f, 58f, () =>
            {
                _lastSearch = "";
                RevivalMsgs.Send(9121, new PbWriter().String(1, ""));
            });
            if (list == null || list.Count == 0)
            {
                Label(page, _lastSearch != "" ? T("noResult") : T("none"), 0f, 40f, 800f, 60f, 26, Muted);
                Btn(page, T("create"), 0f, -60f, 300f, 72f, () => ShowTab("createTab"), true);
                return;
            }
            ScrollRect sr;
            RectTransform sl = RevivalUI.ScrollList(page, 0f, -35f, 900f, 500f, 6f, out sr);
            for (int i = 0; i < list.Count; i++)
            {
                RectTransform it = RevivalUI.Item(sl, 108f, 900f);
                GuildRow(it, list[i]);
            }
        }

        // Create (and the leader's settings): the same form; on the page, or in a dialog for an existing guild
        static void RenderCreate()
        {
            RectTransform page = Page();
            int cost = Mine != null ? Mine.CreateCost : 0;
            Transform btn = GuildFormUI.Build(page, null, 0f, T("create"), req => RevivalMsgs.Send(9123, req.ToWriter()));
            // the price under the button: free for your first guild, then crystals
            Vector2 bp = RevivalUI.RT(btn).anchoredPosition;
            if (cost > 0)
            {
                RectTransform d = RevivalUI.Box(page, "Crystal", bp.x - 30f, bp.y - 58f, 34f, 34f);
                Image di = d.gameObject.AddComponent<Image>();
                di.sprite = LoadSprite(SprCrystal);
                di.preserveAspect = true;
                Label(page, cost.ToString(), bp.x + 25f, bp.y - 58f, 80f, 34f, 24, Ink, TextAnchor.MiddleLeft);
            }
            else
            {
                Label(page, T("firstFree"), bp.x, bp.y - 58f, 330f, 34f, 20, Muted);
            }
            Label(page, T("startInfo"), -230f, -230f, 440f, 60f, 18, Muted);
        }

        // -------------------------------------------------------------------------------------------------------- dialogs
        internal static void OpenSettings(GuildBrief g)
        {
            if (Parts() == null)
            {
                return;
            }
            Transform frame = Dialog(T("settings"));
            if (frame == null)
            {
                return;
            }
            GuildFormUI.Build(frame, g, 0f, T("save"), req => RevivalMsgs.Send(9124, req.ToWriter()));
        }

        // another guild's page (a profile's guild box, a row in Find): emblem, name, description, leader, Join / Apply
        internal static void OpenPublic(int guildId)
        {
            RevivalMsgs.Send(9122, new PbWriter().Int(1, guildId));
        }

        internal static void ShowPublic(GuildBrief b)
        {
            if (Parts() == null)
            {
                return;
            }
            if (InGuild && Mine.Guild != null && Mine.Guild.Brief.Id == b.Id)
            {
                Open("overview");
                return;
            }
            Transform frame = Dialog(b.Name, 900f, 520f);
            if (frame == null)
            {
                return;
            }
            RectTransform av = RevivalUI.Box(frame, "Avatar", -300f, 60f, 160f, 160f);
            EmblemAvatar(av, 160f, b.Icon);
            Label(frame, b.Desc != "" ? b.Desc : T("noDesc"), 110f, 110f, 520f, 110f, 24, Ink);
            Label(frame, T("leader") + ": " + b.Leader, 110f, 20f, 520f, 36f, 22, Muted);
            Label(frame, b.Members + "/" + b.Max + " " + T("members") + "   ·   " + (b.JoinMode == 1 ? T("byApp") : T("anyone")) +
                "   ·   " + T("lv") + " " + b.MinLevel + "+", 110f, -25f, 600f, 36f, 20, Muted);
            if (!InGuild)
            {
                bool can;
                string label = JoinLabel(b, out can);
                bool canJoin = can;
                Transform btn = Btn(frame, label, 0f, -170f, 300f, 76f, () =>
                {
                    if (canJoin)
                    {
                        RevivalMsgs.Send(9125, new PbWriter().Int(1, b.Id));
                        CloseDialog();
                    }
                }, canJoin);
                if (!canJoin)
                {
                    Disable(btn);
                }
            }
        }

        // ---------------------------------------------------------------------------------------------------------- ranking
        // the game's leaderboard board: Points / Wins on the side tabs, This season / All time in the date box, rows with medals,
        // the emblem in the avatar disc, the score in the row's score slot; my guild pinned at the bottom
        static void OpenRanking()
        {
            GuildPartSet parts = Parts();
            if (parts == null)
            {
                return;
            }
            CloseDialog();
            GameObject layer = RevivalUI.Layer("RevivalGuildRanking", 0.6f, CloseDialog);
            CurrentDialog = layer;
            if (layer == null)
            {
                return;
            }
            Transform panel = RevivalUI.Clone(RevivalUI.Path(parts.Rank, "Panel"), layer.transform, "Panel");
            Transform bg = RevivalUI.Path(panel, "ImageBg");
            Button fb = bg.gameObject.AddComponent<Button>();
            fb.transition = Selectable.Transition.None;
            RevivalUI.StripLang(bg);
            _rankUI = bg;
            SetTxt(RevivalUI.Path(bg, "Top/Title"), T("guildRanking"));
            // the board has no close button of its own (it sits in the PvP screen): the dialog frame's X at its top right corner
            Transform x = RevivalUI.Clone(RevivalUI.Path(parts.Frame, "Bg/BtnClose"), bg, "BtnClose");
            RectTransform xr = RevivalUI.RT(x);
            xr.anchorMin = new Vector2(1f, 1f);
            xr.anchorMax = new Vector2(1f, 1f);
            xr.anchoredPosition = new Vector2(-10f, -10f);
            RevivalUI.OnClick(x, CloseDialog);
            Show(RevivalUI.Path(bg, "Left/Btn2"), false);
            string[] sideTabs = { "Left/Btn1", "Left/Btn3" };
            for (int i = 0; i < sideTabs.Length; i++)
            {
                int key = i + 1;
                Transform b = RevivalUI.Path(bg, sideTabs[i]);
                if (b == null)
                {
                    continue;
                }
                Toggle tg = b.GetComponent<Toggle>();
                if (tg != null)
                {
                    UnityEngine.Object.DestroyImmediate(tg);
                }
                Button bt = b.gameObject.AddComponent<Button>();
                RevivalUI.OnClick(bt, () =>
                {
                    _rankBy = key;
                    RequestRanking();
                });
            }
            // the date box: This season <-> All time
            Transform dd = RevivalUI.Path(bg, "Top/Dropdown");
            Show(RevivalUI.Path(dd, "Template"), false);
            if (dd != null)
            {
                Button ddb = dd.gameObject.AddComponent<Button>();
                RevivalUI.OnClick(ddb, () =>
                {
                    _rankScope = _rankScope == 1 ? 2 : 1;
                    RequestRanking();
                });
            }
            RequestRanking();
        }

        static void RequestRanking()
        {
            RevivalMsgs.Send(9133, new PbWriter().Int(1, _rankScope).Int(2, _rankBy));
        }

        static void RankRow(Transform it, GuildRankRow row, long score, string label)
        {
            Show(RevivalUI.Path(it, "rank/img_rank"), row.Rank <= 3);
            if (row.Rank <= 3)
            {
                SetImg(RevivalUI.Path(it, "rank/img_rank"), MedalPath(row.Rank));
            }
            SetTxt(RevivalUI.Path(it, "rank/text_rank"), row.Rank <= 3 ? "" : (row.Rank > 0 ? row.Rank.ToString() : "-"));
            Transform iconSlot = RevivalUI.Path(it, "icon");
            if (iconSlot != null)
            {
                EmblemAvatar(iconSlot, 84f, row.Guild.Icon);
            }
            Transform info = RevivalUI.Path(it, "info");
            Show(RevivalUI.Path(info, "text_name"), true);
            SetTxt(RevivalUI.Path(info, "text_name"), row.Guild.Name);
            SetTxt(RevivalUI.Path(info, "text_sign"), row.Guild.Members + " " + T("members") + "   " + T("leader") + ": " + row.Guild.Leader);
            Show(RevivalUI.Path(it, "img_grade"), false);
            Transform sc = RevivalUI.Path(it, "Score");
            Show(sc, true);
            SetTxt(sc != null && sc.childCount > 1 ? sc.GetChild(1) : null, label);
            SetTxt(RevivalUI.Path(sc, "Text"), score.ToString());
        }

        /// <summary>response9133: fills the ranking board (a no-op when the board was closed meanwhile).</summary>
        internal static void ShowRanking(List<GuildRankRow> rows, int myRank, int myScore)
        {
            if (_rankUI == null)
            {
                return;
            }
            try
            {
                Transform bg = _rankUI;
                int by = _rankBy;
                int scope = _rankScope;
                Show(RevivalUI.Path(bg, "Left/Btn1/Background/Checkmark"), by == 1);
                Show(RevivalUI.Path(bg, "Left/Btn3/Background/Checkmark"), by == 2);
                SetTxt(RevivalUI.Path(bg, "Left/Btn1/Label"), T("rankPoints"), by == 1 ? TabOn : TabOff);
                Fit(RevivalUI.Path(bg, "Left/Btn1/Label"), 14);
                SetTxt(RevivalUI.Path(bg, "Left/Btn3/Label"), T("wins"), by == 2 ? TabOn : TabOff);
                SetTxt(RevivalUI.Path(bg, "Top/Dropdown/Label"), scope == 1 ? T("season") : T("allTime"));
                int ends = Mine != null ? Mine.SeasonEnd : 0;
                SetTxt(RevivalUI.Path(bg, "Top/Panel/Text"), scope == 1 ? T("seasonEnds") : "");
                SetTxt(RevivalUI.Path(bg, "Top/Panel/TextDate"), (scope == 1 && ends > 0) ? ("  " + FmtLeft(ends - Now())) : "");
                string label = by == 1 ? T("rankPoints") : T("wins");
                Transform center = RevivalUI.Path(bg, "Center");
                Transform old = center.Find("Rows");
                if (old != null)
                {
                    UnityEngine.Object.Destroy(old.gameObject);
                }
                Transform sv = RevivalUI.Path(center, "Scroll View");
                Show(sv, false);
                RectTransform svr = RevivalUI.RT(sv);
                Vector2 svp = svr.anchoredPosition;
                RectTransform holder = RevivalUI.Box(center, "Rows", svp.x, svp.y, 590f, 463f);
                holder.anchorMin = svr.anchorMin;
                holder.anchorMax = svr.anchorMax;
                holder.pivot = svr.pivot;
                ScrollRect sr;
                RectTransform list = RevivalUI.ScrollList(holder, 0f, 0f, 590f, 463f, 4f, out sr);
                Transform tmpl = RevivalUI.Path(center, "Scroll View/Viewport/Content/Item");
                for (int i = 0; i < rows.Count; i++)
                {
                    GuildRankRow row = rows[i];
                    RectTransform it = RevivalUI.Item(list, 105f, 590f);
                    Transform r = RevivalUI.Clone(tmpl, it, "Row");
                    RevivalUI.Place(r, 0f, 0f, 587f, 103f);
                    RankRow(r, row, row.Score, label);
                    RevivalUI.OnClick(r, () => OpenPublic(row.Guild.Id));
                }
                if (rows.Count == 0)
                {
                    Label(holder, T("none"), 0f, 0f, 500f, 60f, 24, Muted);
                }
                Transform me = RevivalUI.Path(bg, "Bottom/SelfInfo");
                if (myRank > 0 && Mine != null && Mine.Guild != null)
                {
                    Show(me, true);
                    GuildRankRow mine = new GuildRankRow();
                    mine.Rank = myRank;
                    mine.Guild = Mine.Guild.Brief;
                    RankRow(me, mine, myScore, label);
                }
                else
                {
                    Show(me, false);
                }
            }
            catch (Exception e)
            {
                Log("ranking: " + e);
            }
        }
    }

    /// <summary>The create / settings form (Lua: Guild:Form): name, description, joining switch, minimum level, emblem and tint pickers,
    /// submit button. One instance per form built.</summary>
    internal sealed class GuildFormUI
    {
        int _icon;
        int _joinMode;
        int _minLevel;
        Transform _parent;
        Transform _a;
        Transform _b;
        Text _lvl;
        Image _preview;
        readonly List<Image> _emblemCells = new List<Image>();
        readonly List<Image> _tintCells = new List<Image>();

        /// <summary>Builds the form under `parent` (g = the guild to edit, null for a new one; x0 = the form's centre x); returns the submit button.</summary>
        public static Transform Build(Transform parent, GuildBrief g, float x0, string submitLabel, Action<GuildRequest> onSubmit)
        {
            GuildFormUI f = new GuildFormUI();
            return f.Make(parent, g, x0, submitLabel, onSubmit);
        }

        Transform Make(Transform parent, GuildBrief g, float x0, string submitLabel, Action<GuildRequest> onSubmit)
        {
            _parent = parent;
            _icon = g != null ? g.Icon : 1;
            _joinMode = g != null ? g.JoinMode : 0;
            _minLevel = g != null ? g.MinLevel : 1;
            float left = x0 - 200f;
            GuildParts.Label(parent, GuildTexts.T("name"), left, 215f, 400f, 34f, 22, GuildParts.Muted, TextAnchor.MiddleLeft);
            InputField name = GuildParts.InputBox(parent, GuildTexts.T("name"), g != null ? g.Name : "", left, 175f, 400f, 56f, 16);
            GuildParts.Label(parent, GuildTexts.T("desc"), left, 125f, 400f, 34f, 22, GuildParts.Muted, TextAnchor.MiddleLeft);
            InputField desc = GuildParts.InputBox(parent, GuildTexts.T("desc"), g != null ? g.Desc : "", left, 70f, 400f, 84f, 120);
            desc.lineType = InputField.LineType.MultiLineSubmit;
            // joining: the Settings switch (two options)
            GuildParts.Label(parent, GuildTexts.T("joining"), left, 0f, 400f, 34f, 22, GuildParts.Muted, TextAnchor.MiddleLeft);
            Transform sw = RevivalUI.Clone(GuildParts.Parts().Switch, parent, "Joining");
            RevivalUI.Place(sw, left + 40f, -45f, 221f, 60f);
            sw.localScale = new Vector3(1.4f, 1f, 1f);
            RevivalUI.StripLang(sw);
            GuildParts.Show(RevivalUI.Path(sw, "(txt)Label"), false);
            _a = RevivalUI.Path(sw, "ToggleFpsA");
            _b = RevivalUI.Path(sw, "ToggleFpsB");
            Transform[] toggles = { _a, _b };
            for (int i = 0; i < toggles.Length; i++)
            {
                Transform tg = toggles[i];
                if (tg == null)
                {
                    continue;
                }
                Toggle t = tg.GetComponent<Toggle>();
                if (t != null)
                {
                    UnityEngine.Object.DestroyImmediate(t);
                }
                Button bt = tg.gameObject.AddComponent<Button>();
                int mode = i == 0 ? 1 : 0;   // A = by application (1), B = anyone (0)
                RevivalUI.OnClick(bt, () =>
                {
                    _joinMode = mode;
                    Paint();
                });
            }
            for (int i = 0; i < toggles.Length; i++)
            {
                Transform lab = RevivalUI.Path(toggles[i], "(txt)Label");
                if (lab != null)
                {
                    lab.localScale = new Vector3(1f / 1.4f, 1f, 1f);
                }
            }
            Paint();
            // minimum level: - value +
            _lvl = GuildParts.Label(parent, GuildTexts.T("minLevel") + ": " + _minLevel, left, -115f, 240f, 40f, 22, GuildParts.Ink);
            GuildParts.Btn(parent, "-", left - 160f, -115f, 70f, 56f, () =>
            {
                _minLevel = Mathf.Max(1, _minLevel == 5 ? 1 : _minLevel - 5);
                _lvl.text = GuildTexts.T("minLevel") + ": " + _minLevel;
            });
            GuildParts.Btn(parent, "+", left + 160f, -115f, 70f, 56f, () =>
            {
                _minLevel = Mathf.Min(200, _minLevel == 1 ? 5 : _minLevel + 5);
                _lvl.text = GuildTexts.T("minLevel") + ": " + _minLevel;
            });
            // emblem: preview, 13 emblems, 8 tints
            float right = x0 + 230f;
            GuildParts.Label(parent, GuildTexts.T("icon"), right, 215f, 400f, 34f, 22, GuildParts.Muted);
            _preview = GuildParts.Icon(parent, _icon, right, 145f, 110f);
            for (int i = 1; i <= GuildParts.Emblems; i++)
            {
                int num = i;
                int col = (i - 1) % 7;
                int row = (i - 1) / 7;
                _emblemCells.Add(Cell(num, right + (col - 3) * 60f, 45f - row * 62f, 52f, () => _icon = GuildParts.FloorDiv(_icon, 100) * 100 + num));
            }
            for (int t = 1; t <= GuildParts.Tints.Length; t++)
            {
                int tt = t;
                _tintCells.Add(Cell((t - 1) * 100 + 1, right + (t - 4.5f) * 54f, -85f, 44f, () => _icon = (tt - 1) * 100 + GuildParts.FloorMod(_icon, 100)));
            }
            Mark();
            Transform btn = GuildParts.Btn(parent, submitLabel, right, -190f, 330f, 74f, () =>
            {
                GuildRequest req = new GuildRequest();
                req.Name = name.text;
                req.Desc = desc.text;
                req.Icon = _icon;
                req.JoinMode = _joinMode;
                req.MinLevel = _minLevel;
                onSubmit(req);
            }, true);
            return btn;
        }

        void Paint()
        {
            GuildParts.Show(RevivalUI.Path(_b, "Background/Checkmark"), _joinMode == 0);
            GuildParts.Show(RevivalUI.Path(_a, "Background/Checkmark"), _joinMode == 1);
            GuildParts.SetTxt(RevivalUI.Path(_b, "(txt)Label"), GuildTexts.T("anyoneShort"), _joinMode == 0 ? GuildParts.White : GuildParts.TabOff, 18);
            GuildParts.SetTxt(RevivalUI.Path(_a, "(txt)Label"), GuildTexts.T("applyShort"), _joinMode == 1 ? GuildParts.White : GuildParts.TabOff, 18);
        }

        // the preview and the pickers show the chosen emblem / tint
        void Mark()
        {
            int emblem = GuildParts.FloorMod(_icon, 100);
            int tint = GuildParts.FloorDiv(_icon, 100);
            GuildParts.SetIcon(_preview, _icon);
            for (int i = 0; i < _emblemCells.Count; i++)
            {
                Image c = _emblemCells[i];
                int num = i + 1;
                GuildParts.SetIcon(c, tint * 100 + num);
                c.transform.parent.localScale = (num == emblem) ? new Vector3(1.25f, 1.25f, 1f) : new Vector3(1f, 1f, 1f);
                if (num != emblem)
                {
                    Color col = c.color;
                    c.color = new Color(col.r, col.g, col.b, 0.55f);
                }
            }
            for (int i = 0; i < _tintCells.Count; i++)
            {
                Image c = _tintCells[i];
                GuildParts.SetIcon(c, i * 100 + emblem);
                c.transform.parent.localScale = (i == tint) ? new Vector3(1.3f, 1.3f, 1f) : new Vector3(1f, 1f, 1f);
            }
        }

        // an emblem picker cell: the icon with a click on its root
        Image Cell(int icon, float x, float y, float size, Action fn)
        {
            Image i = GuildParts.Icon(_parent, icon, x, y, size);
            Transform root = i.transform.parent;
            Image hit = root.gameObject.AddComponent<Image>();
            hit.color = new Color(1f, 1f, 1f, 0.004f);
            Button bt = root.gameObject.AddComponent<Button>();
            RevivalUI.OnClick(bt, () =>
            {
                fn();
                Mark();
            });
            return i;
        }
    }
}
