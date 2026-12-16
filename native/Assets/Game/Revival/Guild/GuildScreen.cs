// REVIVAL guilds: the guild screen (C# port of content/lua/Guild.lua, the part from "the screen" to "requests"). Built with the
// RevivalUI helpers from the game's own screens, so it looks and feels like them:
//   * the guild screen is the profile screen (desk background, wooden tabs, parchment page); Overview is the profile overview
//     (avatar disc, name + ID, description, the social boxes, section headers, the hero pedestal); members are friend list rows;
//     tasks are battle pass task cards; the ranking is the leaderboard board; the chests use the Limited Set's cheese bar;
//   * the guild board is the Circle's own Guild tab (real Circle posts), see GuildBoard.cs;
//   * the profile shows the guild as a fourth box next to views / follows / likes.
// The static class is split over GuildScreen.cs (frame, tabs, overview, members, tasks, requests), GuildBrowse.cs (Find, Create,
// settings, public page, ranking), GuildBoard.cs (the patches of other screens: Circle, share, profile, lobby). Messages: GuildModule.cs.
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.UI;
using Revival.Game.Core;
using static Revival.Game.Guilds.GuildParts;
using static Revival.Game.Guilds.GuildTexts;

namespace Revival.Game.Guilds
{
    public static partial class GuildScreen
    {
        static readonly string[] LobbyNames = { "UI_Lobby_Main_Prefab", "UI_Lobby_Main_Prefab(Clone)" };
        const string GuildBtnPath = "UICanvas/TopBars/UI_Lobby_Basic_TopBars_Prefab(Clone)/BtnInfo/BtnGuild";
        const string CircleBtnPath = "UICanvas/TopBars/UI_Lobby_Basic_TopBars_Prefab(Clone)/BtnInfo/BtnCircle";
        static readonly string[] ResultNames = { "UI_Battle_ResultInfoLayer_Prefab", "UI_Battle_ResultInfoLayer_Prefab(Clone)" };
        static readonly string[] TvNames = { "UI_Lobby_Friend_WatchTv_Prefab", "UI_Lobby_Friend_WatchTv_Prefab(Clone)" };
        static readonly string[] CircleNames = { "UI_Lobby_Circle_Prefab", "UI_Lobby_Circle_Prefab(Clone)" };
        static readonly string[] ProfileNames = { "UI_Lobby_MainProfileLayer_Prefab", "UI_Lobby_MainProfileLayer_Prefab(Clone)", "UI_NewProfileLayer_Prefab", "UI_NewProfileLayer_Prefab(Clone)" };

        // ----------------------------------------------------------------------------------------------------- state
        /// <summary>My guild state (response9120); null before it arrived.</summary>
        internal static GuildMine Mine;
        /// <summary>The guilds of the Find tab (the last 9120 / 9121 list).</summary>
        internal static List<GuildBrief> Browse;
        /// <summary>The tab the screen shows (a TEXTS key: overview, memberTab, tasks, requests, find, createTab).</summary>
        internal static string Tab;
        static GameObject _layer;
        static RectTransform _page;
        static Transform _title;
        static Transform _tabGroup;
        static Transform _right;
        // the Leave / member action buttons ask twice: the one that was tapped once
        static Transform _armed;

        /// <summary>The guild screen is open.</summary>
        internal static bool IsOpen
        {
            get { return _layer != null; }
        }

        /// <summary>Whether I am in a guild, as far as the server told.</summary>
        internal static bool InGuild
        {
            get { return Mine != null && Mine.InGuild == 1; }
        }

        /// <summary>Forgets everything of the account (RevivalModules.Reset).</summary>
        internal static void Forget()
        {
            Close();
            Mine = null;
            Browse = null;
            Tab = null;
            _armed = null;
            ForgetBrowse();
            ForgetBoard();
        }

        // ------------------------------------------------------------------------------------------------- the screen
        public static void Close()
        {
            if (_layer != null)
            {
                UnityEngine.Object.Destroy(_layer);
            }
            _layer = null;
            _page = null;
            CloseDialog();
        }

        /// <summary>The profile screen (desk background, wooden tabs on the left, the parchment page) with our top bar.</summary>
        public static void Open()
        {
            Open(null);
        }

        public static void Open(string tab)
        {
            GuildPartSet parts = Parts();
            if (parts == null)
            {
                return;
            }
            Close();
            Tab = tab;
            _layer = RevivalUI.Layer("RevivalGuild", 1f, null);
            if (_layer == null)
            {
                return;
            }
            Transform panel = RevivalUI.Clone(RevivalUI.Path(parts.Profile, "Panel"), _layer.transform, "Panel");
            SetImg(RevivalUI.Path(panel, "Background"), SprBackground);
            // top bar: the strip and the back button with the title (resources and player info are C#-driven: left out)
            Transform root = RevivalUI.Path(panel, "TopFrameRoot");
            Transform bar = RevivalUI.Clone(parts.TopBars, root, "TopBar");
            DestroyChildren(bar, "Background", "BtnBack");
            Transform back = RevivalUI.Path(bar, "BtnBack");
            Show(back, true);
            _title = RevivalUI.Path(back, "ChangeNameObj/Title");
            Show(RevivalUI.Path(back, "ChangeNameObj/Sign"), false);
            RevivalUI.OnClick(back, Close);
            _tabGroup = RevivalUI.Path(panel, "Panel/LeftPanel/LeftTapGroup/UITabGroup");
            // the profile's own tabs came with the clone: hidden until the guild tabs are built (9120's answer), so they never show
            if (_tabGroup != null)
            {
                for (int k = 0; k < _tabGroup.childCount; k++)
                {
                    Show(_tabGroup.GetChild(k), false);
                }
            }
            _right = RevivalUI.Path(panel, "Panel/RightPanel");
            DestroyChildren(_right);
            SetTitle(T("guilds"));
            GuildModule.Refresh();
        }

        static void SetTitle(string s)
        {
            if (_title != null)
            {
                SetTxt(_title, s);
            }
        }

        // the left tabs (the profile's Tab01..05 look: TabDefault, TabActive highlight, title colours)
        static void Tabs(string[] keys, string active, bool redRequests)
        {
            Transform g = _tabGroup;
            if (g == null)
            {
                return;
            }
            Transform tmpl = g.GetChild(0);
            for (int k = g.childCount - 1; k >= 1; k--)
            {
                UnityEngine.Object.Destroy(g.GetChild(k).gameObject);
            }
            Show(tmpl, false);
            for (int i = 0; i < keys.Length; i++)
            {
                string key = keys[i];
                Transform e = RevivalUI.Clone(tmpl, g, "Tab_" + key);
                RevivalUI.StripLang(e);
                string[] graphics = { "TabBg", "Highlight", "Title" };
                for (int p = 0; p < graphics.Length; p++)
                {
                    Transform x = RevivalUI.Path(e, graphics[p]);
                    Graphic gr = x != null ? x.GetComponent<Graphic>() : null;
                    if (gr != null)
                    {
                        gr.enabled = true;
                    }
                }
                bool on = key == active;
                Show(RevivalUI.Path(e, "Highlight"), on);
                Transform title = RevivalUI.Path(e, "Title");
                SetTxt(title, T(key), on ? TabOn : TabOff);
                Fit(title, 11);
                RevivalUI.OnClick(e, () => ShowTab(key));
                if (redRequests && key == "requests")
                {
                    RectTransform dot = RevivalUI.Box(e, "Red", 40f, 26f, 22f, 22f);
                    Image di = dot.gameObject.AddComponent<Image>();
                    di.sprite = LoadSprite(SprRed);
                }
            }
            tmpl.SetAsLastSibling();
        }

        // the parchment's content, cleared for each page
        static RectTransform Page()
        {
            if (_page != null)
            {
                UnityEngine.Object.Destroy(_page.gameObject);
            }
            _page = RevivalUI.Box(_right, "Page", 0f, 0f, 969f, 589f);
            return _page;
        }

        static readonly string[] InTabs = { "overview", "memberTab", "tasks", "board", "ranking", "requests" };
        static readonly string[] OutTabs = { "find", "createTab", "ranking" };

        internal static void ShowTab(string key)
        {
            if (key == "board")
            {
                OpenBoard();
                return;
            }
            if (key == "ranking")
            {
                OpenRanking();
                return;
            }
            Tab = key;
            if (InGuild)
            {
                GuildFull g = Mine.Guild;
                // Requests is for officers and the leader (e.g. still open after a hand-over): Overview instead
                if (key == "requests" && g.MyRole < 1)
                {
                    key = "overview";
                    Tab = key;
                }
                List<string> keys = new List<string>();
                for (int i = 0; i < InTabs.Length; i++)
                {
                    if (InTabs[i] != "requests" || g.MyRole >= 1)
                    {
                        keys.Add(InTabs[i]);
                    }
                }
                Tabs(keys.ToArray(), key, g.Applications > 0);
                SetTitle(g.Brief.Name);
                if (key == "overview")
                {
                    RenderOverview(g);
                }
                else if (key == "memberTab")
                {
                    RenderMembers(g);
                }
                else if (key == "tasks")
                {
                    Page();
                    RevivalMsgs.Send(9130);
                }
                else if (key == "requests")
                {
                    Page();
                    RevivalMsgs.Send(9128);
                }
            }
            else
            {
                Tabs(OutTabs, key, false);
                SetTitle(T("guilds"));
                if (key == "find")
                {
                    RenderFind(Browse ?? new List<GuildBrief>());
                }
                else if (key == "createTab")
                {
                    RenderCreate();
                }
            }
        }

        // ---------------------------------------------------------------------------------------------------- overview
        // the profile's overview page, its parts holding the guild: emblem in the avatar disc, name + ID, description; members /
        // your points / season wins in the three social boxes; the two chests under "Guild chests"; the emblem on the hero pedestal
        // with leader, joining and minimum level in the three hero boxes. Leader and officers edit through the pencils.
        static string FormatDate(long unix)
        {
            return DateTimeOffset.FromUnixTimeSeconds(unix).LocalDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        static void RenderOverview(GuildFull g)
        {
            GuildPartSet parts = Parts();
            RectTransform page = Page();
            Transform info = RevivalUI.Clone(parts.Info, page, "Info");
            RevivalUI.Place(info, 0f, 0f, 969f, 589f);
            GuildBrief b = g.Brief;
            bool canEdit = g.MyRole >= 1;
            // head
            Transform head = RevivalUI.Path(info, "HeadInfoObj");
            Transform av = RevivalUI.Path(head, "EditAvatar/Avatar");
            EmblemAvatar(av, 85f, b.Icon);
            Show(RevivalUI.Path(head, "EditAvatar/EditIcon"), canEdit);
            RevivalUI.OnClick(RevivalUI.Path(head, "EditAvatar/EditAvatarButton"), () =>
            {
                if (canEdit)
                {
                    OpenSettings(b);
                }
            });
            Show(RevivalUI.Path(head, "AvatarRedPoint"), false);
            Transform nameBtn = RevivalUI.Path(head, "EditNameButton");
            Transform nameObj = RevivalUI.Path(nameBtn, "EditNameObj");
            Show(RevivalUI.Path(nameObj, "EditIcon"), canEdit);
            Text nm = Label(nameBtn, b.Name, -25f, 0f, 300f, 45f, 30, Ink, TextAnchor.MiddleLeft);
            nm.fontStyle = FontStyle.Bold;
            Fit(nm.transform, 18);
            float w = Mathf.Min(300f, nm.preferredWidth);
            Label(nameBtn, "ID:" + b.Id, -175f + w + 72f, 0f, 110f, 45f, 22, Muted, TextAnchor.MiddleLeft);
            RevivalUI.OnClick(nameBtn, () =>
            {
                if (canEdit)
                {
                    OpenSettings(b);
                }
            });
            Transform sign = RevivalUI.Path(head, "EditSignButton");
            SetTxt(RevivalUI.Path(sign, "Text"), b.Desc != "" ? b.Desc : T("noDesc"));
            Show(RevivalUI.Path(sign, "EditIcon"), canEdit);
            RevivalUI.OnClick(sign, () =>
            {
                if (canEdit)
                {
                    OpenSettings(b);
                }
            });
            // social boxes: members, your points this week, season wins
            Transform soc = RevivalUI.Path(info, "SocialObj");
            string[] boxNames = { "view (1)", "view", "view (2)" };
            string[] boxSprites = { SprFans, SprCheese, SprWins };
            string[] boxTexts = { b.Members + "/" + b.Max, g.MyWeekCheese.ToString(), g.SeasonWins.ToString() };
            for (int i = 0; i < boxNames.Length; i++)
            {
                Transform v = RevivalUI.Path(soc, boxNames[i]);
                if (v == null)
                {
                    continue;
                }
                Transform vimg = RevivalUI.Path(v, "Image");
                SetImg(vimg, boxSprites[i]);
                Image vi = Img(vimg);
                if (vi != null)
                {
                    vi.preserveAspect = true;
                }
                SetTxt(RevivalUI.Path(v, "Text"), boxTexts[i]);
                // no click (the profile's opens visitors / fans / likes); not interactable = false, which draws them faded
                Button bt = v.GetComponent<Button>();
                if (bt != null)
                {
                    RevivalUI.OnClick(bt, () => { });
                    bt.transition = Selectable.Transition.None;
                }
            }
            Show(RevivalUI.Path(soc, "view (3)"), false);
            // chests: the achievements header, two chest rows over the achievements and battle record blocks
            Transform ach = RevivalUI.Path(info, "AchieveObj");
            for (int k = 1; k <= 4; k++)
            {
                Show(RevivalUI.Path(ach, "StatisticItem_" + k), false);
            }
            if (ach != null)
            {
                RevivalUI.StripLang(ach);
            }
            SetTxt(RevivalUI.Path(ach, "LineBg_01/Text"), T("chests"));
            Show(RevivalUI.Path(info, "BattleRecordObj"), false);
            float cy = 30f;
            for (int i = 0; i < g.Chests.Count; i++)
            {
                if (cy > -260f)
                {
                    ChestCard(info, g.Chests[i], -184f, cy);
                }
                cy -= 134f;
            }
            // the right column (the profile's hero pedestal): guild facts as label / value rows; the emblem is already in the head
            Transform hero = RevivalUI.Path(info, "HeroObj");
            if (hero == null)
            {
                return;
            }
            RevivalUI.StripLang(hero);
            for (int k = 0; k < hero.childCount; k++)
            {
                Transform c = hero.GetChild(k);
                if (c.name != "TitleBg")
                {
                    Show(c, false);
                }
            }
            SetTxt(RevivalUI.Path(hero, "TitleBg/Text"), T("guildInfo"));
            string founded = g.Created > 0 ? FormatDate(g.Created) : "-";
            string[] rowLabels = { T("leader"), T("joining"), T("minLevel"), T("founded"), T("yourRank") };
            string[] rowValues =
            {
                b.Leader,
                b.JoinMode == 1 ? T("byApp") : T("anyone"),
                T("lv") + " " + b.MinLevel,
                founded,
                g.MyRankWeek > 0 ? "#" + g.MyRankWeek : "-",
            };
            float ry = 150f;
            for (int k = 0; k < rowLabels.Length; k++)
            {
                Text l = Label(hero, rowLabels[k], -65f, ry, 180f, 34f, 20, Muted, TextAnchor.MiddleLeft);
                Fit(l.transform, 13);
                Text v = Label(hero, rowValues[k], 65f, ry, 180f, 34f, 22, Ink, TextAnchor.MiddleRight);
                Fit(v.transform, 13);
                if (k < rowLabels.Length - 1)
                {
                    RevivalUI.Rect(hero, "Line", 0f, ry - 28f, 300f, 2f, new Color(0.55f, 0.36f, 0.2f, 0.3f));
                }
                ry -= 56f;
            }
        }

        // a guild chest as a battle pass task card (like the Tasks page): the points icon, "Weekly chest · time left", the points bar,
        // the chest in the reward slot; a full chest glows (the card's finished look) and claims on tap; claimed ones are dimmed
        static Transform ChestCard(Transform parent, GuildChest ch, float x, float y)
        {
            GuildPartSet parts = Parts();
            Transform c = RevivalUI.Clone(parts.TaskItem, parent, "Chest");
            RevivalUI.Place(c, x, y, 424f, 122f);
            float s = 460f / 424f;
            c.localScale = new Vector3(s, s, 1f);
            bool claimable = ch.State == 1;
            Show(RevivalUI.Path(c, "Tasks/UnFinishTask"), !claimable);
            Show(RevivalUI.Path(c, "Tasks/FinishTask"), claimable);
            Show(RevivalUI.Path(c, "Tasks/UI_Lobby_Main_Task_Effect"), claimable);
            Transform icon = RevivalUI.Path(c, "Tasks/ImgIcon/AwatarIcon");
            if (icon != null)
            {
                SetImg(icon, SprCheese);
                Image ii = Img(icon);
                if (ii != null)
                {
                    ii.preserveAspect = true;
                }
            }
            Transform award = RevivalUI.Path(c, "Tasks/AwardObj/TaskAward");
            SetImg(award, SprChest);
            Image ai = Img(award);
            if (ai != null)
            {
                ai.preserveAspect = true;
                if (ch.Type == 2)
                {
                    ai.color = new Color(1f, 0.85f, 0.55f, 1f);
                }
            }
            SetTxt(RevivalUI.Path(c, "Tasks/AwardObj/TaskAwardNum"), "");
            bool past = ch.EndTime <= Now();
            string when = past ? (T("claimWithin") + " " + FmtLeft(ch.ClaimUntil - Now())) : FmtLeft(ch.EndTime - Now());
            RevivalUI.StripLang(c);
            SetTxt(RevivalUI.Path(c, "Tasks/TaskDes"), (ch.Type == 1 ? T("weekly") : T("monthly")) + "  ·  " + when);
            Transform prog = RevivalUI.Path(c, "Tasks/ProgressBG/Progress");
            Image pi = Img(prog);
            if (pi != null)
            {
                pi.fillAmount = ch.Target > 0 ? Mathf.Min(1f, (float)ch.Cheese / ch.Target) : 0f;
            }
            bool over = ch.State == 2 || ch.State == 3;
            Show(RevivalUI.Path(prog, "TextProgress"), !over);
            SetTxt(RevivalUI.Path(prog, "TextProgress"), ch.Cheese + "/" + ch.Target);
            Show(RevivalUI.Path(prog, "FinishTxt"), over);
            SetTxt(RevivalUI.Path(prog, "FinishTxt"), ch.State == 2 ? T("claimed") : (ch.Mine > 0 ? T("claimedElsewhere") : T("notEligible")));
            if (over)
            {
                c.gameObject.AddComponent<CanvasGroup>().alpha = 0.6f;
            }
            RevivalUI.OnClick(c, () =>
            {
                if (claimable)
                {
                    RevivalMsgs.Send(9132, new PbWriter().Int(1, ch.Type).String(2, ch.Period));
                }
            });
            return c;
        }

        // ------------------------------------------------------------------------------------------------------ members
        // friend list rows (two columns): avatar, name, role tag, level, rank icon, this week's points (cheese), online dot
        internal static Transform MemberRow(Transform parent, GuildMember m, float w)
        {
            GuildPartSet parts = Parts();
            Transform r = RevivalUI.Clone(parts.FriendItem, parent, "Member");
            RevivalUI.Place(r, 0f, 0f, 487f, 122f);
            float sc = w / 487f;
            r.localScale = new Vector3(sc, sc, 1f);
            Avatar(RevivalUI.Path(r, "Avatar"), 84f, m.AvatarIcon, m.FrameIcon);
            Transform nick = RevivalUI.Path(r, "NameObj/NickName");
            Show(nick, true);
            SetTxt(nick, PlainName(m.Name), Ink);
            Fit(nick, 14);
            // role tag: the yellow / green labels of the friend row
            RevivalUI.StripLang(r);
            Show(RevivalUI.Path(r, "Apply"), m.Role == 2);
            Show(RevivalUI.Path(r, "Recommend"), m.Role == 1);
            SetTxt(RevivalUI.Path(r, "Apply/(txt)Text"), T("leader"));
            SetTxt(RevivalUI.Path(r, "Recommend/(txt)Text"), T("officer"));
            // status line: level, online / last seen
            Show(RevivalUI.Path(r, "PlayerId"), false);
            Show(RevivalUI.Path(r, "StatusIcon"), true);
            Transform st = RevivalUI.Path(r, "Status");
            Show(st, true);
            SetTxt(st, T("lv") + " " + m.Level + (m.Online == 1 ? ("  " + T("online")) : ""), Muted);
            // the right box: this week's points under the rank icon
            Show(RevivalUI.Path(r, "Stars"), false);
            Show(RevivalUI.Path(r, "MaxRankObj"), false);
            Show(RevivalUI.Path(r, "Fighting"), false);
            Transform rank = RevivalUI.Path(r, "Rank");
            if (m.RankIcon != "")
            {
                SetImg(rank, m.RankIcon);
                Image ri = Img(rank);
                if (ri != null)
                {
                    ri.preserveAspect = true;
                }
            }
            else
            {
                Show(rank, false);
            }
            if (m.Role != -1 && st != null)
            {
                // this week's points at the end of the status line (a child of it, so they share its anchors)
                // in one column for every row: after the widest status ("Lv 99  online")
                float stw = RevivalUI.RT(st).sizeDelta.x;
                Text t = Txt(st);
                if (t != null)
                {
                    string shown = t.text;
                    t.text = T("lv") + " 99  " + T("online");
                    float col = t.preferredWidth;
                    t.text = shown;
                    Points(st, m.WeekCheese, -stw / 2f + col + 110f, 0f, 52f, Muted);   // the status text is drawn at half scale
                }
            }
            return r;
        }

        static void RenderMembers(GuildFull g)
        {
            RectTransform page = Page();
            Header(page, T("memberTab") + "  " + g.Members.Count + "/" + g.Brief.Max, 0f, 262f, 900f);
            ScrollRect sr;
            RectTransform list = RevivalUI.ScrollList(page, 0f, -30f, 940f, 520f, 6f, out sr);
            RevivalUI.Item(list, 12f, 940f);   // room for the role tags that stick out above the first row
            List<GuildMember> ms = g.Members;
            for (int i = 0; i < ms.Count; i += 2)
            {
                RectTransform it = RevivalUI.Item(list, 118f, 940f);
                for (int k = 0; k < 2; k++)
                {
                    if (i + k >= ms.Count)
                    {
                        continue;
                    }
                    GuildMember m = ms[i + k];
                    RectTransform cell = RevivalUI.Box(it, "Cell", -235f + k * 470f, 0f, 460f, 115f);
                    Transform r = MemberRow(cell, m, 460f);
                    Transform bg = RevivalUI.Path(r, "Background");
                    RevivalUI.OnClick(bg, () => MemberActions(g, m));
                }
            }
            // leave: at the end of the list
            RectTransform leaveItem = RevivalUI.Item(list, 90f, 940f);
            Transform leaveBtn = null;
            leaveBtn = Btn(leaveItem, T("leave"), 0f, 0f, 260f, 64f, () =>
            {
                if (_armed != leaveBtn)
                {
                    _armed = leaveBtn;
                    RevivalUI.SetText(leaveBtn, "(txt)Text", T("confirmLeave"));
                    return;
                }
                _armed = null;
                RevivalMsgs.Send(9126);
            });
        }

        // what the leader / an officer may do with a member: a small dialog in the Settings frame
        static void MemberActions(GuildFull g, GuildMember m)
        {
            int me = g.MyRole;
            List<string> keys = new List<string>();
            List<int> actions = new List<int>();
            if (me == 2 && m.Role == 0)
            {
                keys.Add("mkOfficer");
                actions.Add(1);
            }
            if (me == 2 && m.Role == 1)
            {
                keys.Add("mkMember");
                actions.Add(2);
            }
            if (me == 2 && m.Role < 2)
            {
                keys.Add("mkLeader");
                actions.Add(4);
            }
            if ((me == 2 && m.Role < 2) || (me == 1 && m.Role == 0))
            {
                keys.Add("remove");
                actions.Add(3);
            }
            if (keys.Count == 0)
            {
                return;
            }
            Transform frame = Dialog(PlainName(m.Name), 620f, 140f + keys.Count * 84f);
            if (frame == null)
            {
                return;
            }
            float y = (keys.Count - 1) * 42f - 20f;
            for (int i = 0; i < keys.Count; i++)
            {
                int action = actions[i];
                Transform b = null;
                b = Btn(frame, T(keys[i]), 0f, y, 360f, 70f, () =>
                {
                    if (_armed != b)
                    {
                        _armed = b;
                        RevivalUI.SetText(b, "(txt)Text", T("sure"));
                        return;
                    }
                    _armed = null;
                    CloseDialog();
                    RevivalMsgs.Send(9127, new PbWriter().Int(1, m.UserId).Int(2, action));
                });
                y -= 84f;
            }
        }

        // ------------------------------------------------------------------------------------------------------- tasks
        // the battle pass task cards: description, progress bar, the cheese reward; a finished one lights up and is claimed by a tap
        static string TaskText(GuildTask t)
        {
            string key;
            if (t.Kind == 13)
            {
                key = t.Para == 1 ? "t_win" : "t_play";
            }
            else
            {
                switch (t.Kind)
                {
                case 7: key = "t_damage"; break;
                case 9: key = "t_heal"; break;
                case 1: key = "t_defeat"; break;
                case 8: key = "t_shield"; break;
                case 12: key = "t_summon"; break;
                case 103: key = "t_login"; break;
                case 901: key = "t_post"; break;
                default: key = null; break;
                }
            }
            if (key == null)
            {
                return "#" + t.Id;
            }
            string f = T(key);
            return f.IndexOf("%d", StringComparison.Ordinal) >= 0 ? f.Replace("%d", t.Target.ToString()) : f;
        }

        static Transform TaskCard(Transform parent, GuildTask t, float x, float y)
        {
            GuildPartSet parts = Parts();
            Transform c = RevivalUI.Clone(parts.TaskItem, parent, "Task");
            RevivalUI.Place(c, x, y, 424f, 122f);
            bool done = t.Step >= t.Target;
            bool claimable = done && t.Claimed != 1;
            Show(RevivalUI.Path(c, "Tasks/UnFinishTask"), !claimable);
            Show(RevivalUI.Path(c, "Tasks/FinishTask"), claimable);
            Show(RevivalUI.Path(c, "Tasks/UI_Lobby_Main_Task_Effect"), claimable);
            Transform icon = RevivalUI.Path(c, "Tasks/ImgIcon/AwatarIcon");
            if (icon != null)
            {
                Image ic = Img(icon);
                if (ic != null)
                {
                    GuildFull mg = Mine != null ? Mine.Guild : null;
                    int gi = mg != null ? mg.Brief.Icon : 0;
                    ic.sprite = LoadSprite(mg != null ? EmblemPath(FloorMod(gi, 100)) : EmblemPath(1));
                    int tint = FloorDiv(gi, 100);
                    ic.color = (tint >= 0 && tint < Tints.Length) ? Tints[tint] : Tints[0];
                    ic.preserveAspect = true;
                }
            }
            Transform award = RevivalUI.Path(c, "Tasks/AwardObj/TaskAward");
            SetImg(award, SprCheese);
            Image awi = Img(award);
            if (awi != null)
            {
                awi.preserveAspect = true;
            }
            SetTxt(RevivalUI.Path(c, "Tasks/AwardObj/TaskAwardNum"), t.Cheese.ToString());
            SetTxt(RevivalUI.Path(c, "Tasks/TaskDes"), TaskText(t));
            Transform prog = RevivalUI.Path(c, "Tasks/ProgressBG/Progress");
            Image pi = Img(prog);
            if (pi != null)
            {
                pi.fillAmount = t.Target > 0 ? Mathf.Min(1f, (float)t.Step / t.Target) : 0f;
            }
            Show(RevivalUI.Path(prog, "TextProgress"), t.Claimed != 1);
            SetTxt(RevivalUI.Path(prog, "TextProgress"), Mathf.Min(t.Step, t.Target) + "/" + t.Target);
            Show(RevivalUI.Path(prog, "FinishTxt"), t.Claimed == 1);
            RevivalUI.StripLang(c);
            SetTxt(RevivalUI.Path(prog, "FinishTxt"), T("claimed"));
            if (t.Claimed == 1)
            {
                CanvasGroup cg = c.gameObject.AddComponent<CanvasGroup>();
                cg.alpha = 0.6f;
            }
            RevivalUI.OnClick(c, () =>
            {
                if (claimable)
                {
                    RevivalMsgs.Send(9131, new PbWriter().Int(1, t.Id));
                }
            });
            return c;
        }

        internal static void RenderTasks(List<GuildTask> tasks, int dayEnd, int weekEnd)
        {
            RectTransform page = Page();
            for (int period = 1; period <= 2; period++)
            {
                float cx = period == 1 ? -228f : 228f;
                long left = period == 1 ? dayEnd : weekEnd;
                Header(page, (period == 1 ? T("daily") : T("weeklyTasks")) + "  ·  " + T("resetsIn") + " " + FmtLeft(left - Now()), cx, 262f, 440f);
                float y = 175f;
                for (int i = 0; i < tasks.Count; i++)
                {
                    if (tasks[i].Period == period)
                    {
                        TaskCard(page, tasks[i], cx, y);
                        y -= 132f;
                    }
                }
            }
            Label(page, T("tasksInfo"), 0f, -215f, 900f, 40f, 19, Muted);
        }

        // ---------------------------------------------------------------------------------------------------- requests
        internal static void RenderRequests(List<GuildMember> list)
        {
            RectTransform page = Page();
            Header(page, T("requests"), 0f, 262f, 900f);
            if (list.Count == 0)
            {
                Label(page, T("noRequests"), 0f, 60f, 800f, 50f, 24, Muted);
                return;
            }
            ScrollRect sr;
            RectTransform sl = RevivalUI.ScrollList(page, 0f, -30f, 940f, 520f, 6f, out sr);
            RevivalUI.Item(sl, 12f, 940f);   // room for the tag that sticks out above the first row
            for (int i = 0; i < list.Count; i++)
            {
                GuildMember m = list[i];
                RectTransform it = RevivalUI.Item(sl, 118f, 940f);
                RectTransform cell = RevivalUI.Box(it, "Cell", -170f, 0f, 600f, 115f);
                m.Role = -1;
                Transform r = MemberRow(cell, m, 560f);
                Show(RevivalUI.Path(r, "Stars"), false);
                Show(RevivalUI.Path(r, "Apply"), true);
                SetTxt(RevivalUI.Path(r, "Apply/(txt)Text"), T("applies"));
                Btn(it, T("accept"), 225f, 0f, 150f, 60f, () => RevivalMsgs.Send(9129, new PbWriter().Int(1, m.UserId).Int(2, 1)), true);
                Btn(it, T("decline"), 375f, 0f, 140f, 60f, () => RevivalMsgs.Send(9129, new PbWriter().Int(1, m.UserId).Int(2, 0)));
            }
        }
    }
}
