// REVIVAL guilds: the patches of the game's other screens (C# port of content/lua/Guild.lua, "the guild board" to "Late"):
//   * the guild board is the Circle's own Guild tab (real Circle posts: likes, comments, replays);
//   * "Share to guild" on the result screen and in the replay dialog (the C# methods were empty);
//   * the profile's guild box next to views / follows / likes;
//   * the lobby's Guild button (C# greys its icon and toasts "not open yet").
// Part of GuildScreen (see GuildScreen.cs). Tick() runs these every 0.25 s and whenever the root canvas got or lost a screen.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Revival.Game.Core;
using static Revival.Game.Guilds.GuildParts;
using static Revival.Game.Guilds.GuildTexts;
using LayerManager = global::Game.UI.UIMgr.LayerManager;

namespace Revival.Game.Guilds
{
    public static partial class GuildScreen
    {
        sealed class Reopening
        {
            public bool Guild;
            public string Tab;
        }

        // the guild board / the Circle's Guild tab
        static bool _boardOpening;
        static bool _enteringGuild;
        static bool _circleGuild;
        static string _pendingCircleTab;
        static string _boardReturn;
        static Reopening _reopening;
        static Transform _circleTab;
        // a Circle was patched (the Transform itself is destroyed by the time the Circle is gone, and a destroyed object compares as null)
        static bool _circleSeen;
        static readonly Dictionary<string, Button.ButtonClickedEvent> CircleOrig = new Dictionary<string, Button.ButtonClickedEvent>();
        static bool _hasActiveTitle;
        static Color _activeTitle;
        // the profile's guild box
        static GuildBadge _badge;
        static int _badgeTries;
        static float _socW;   // 0 = not measured yet
        // the lobby button, the share buttons / window
        static Transform _lobbyBtn;
        static readonly Dictionary<int, Transform> ShareBtns = new Dictionary<int, Transform>();
        static int _shareKind;
        static long _redirectAt;   // 0 = none
        static GameObject _redirectWin;
        static bool _redirectWinSeen;
        // the Late() watch
        static Transform _root;
        static int _rootCount = -1;

        /// <summary>What the last tapped share button was: 1 the result screen, 2 a replay dialog (arms the redirect), 3 cancelled.</summary>
        internal static int ShareKind
        {
            get { return _shareKind; }
        }

        static void ForgetBoard()
        {
            _boardOpening = false;
            _enteringGuild = false;
            _circleGuild = false;
            _pendingCircleTab = null;
            _boardReturn = null;
            _reopening = null;
            _circleTab = null;
            _circleSeen = false;
            CircleOrig.Clear();
            _hasActiveTitle = false;
            _badge = null;
            _badgeTries = 0;
            _lobbyBtn = null;
            ShareBtns.Clear();
            _shareKind = 0;
            _redirectAt = 0;
            _redirectWin = null;
            _redirectWinSeen = false;
        }

        // ------------------------------------------------------------------------------------------------------ board
        // the guild board is the Circle's Guild tab (real Circle posts: likes, comments, replays); from here: open the Circle there
        // The guild view goes on first (9139), then the Circle opens once, already on the guild board: opening it on World and then
        // again on Guild made it jump. Closing that Circle brings the guild screen back on the tab it was opened from.
        static void OpenBoard()
        {
            GameObject lob = RevivalUI.Find(LobbyNames);
            if (lob == null || lob.transform.Find(CircleBtnPath) == null)
            {
                return;
            }
            _boardOpening = true;
            EnterGuildView();
        }

        static void OpenCircle(bool guildOn)
        {
            GameObject lob = RevivalUI.Find(LobbyNames);
            Transform b = lob != null ? lob.transform.Find(CircleBtnPath) : null;
            if (b == null)
            {
                return;
            }
            _boardReturn = Tab ?? "overview";
            Close();
            _reopening = new Reopening();
            _reopening.Guild = guildOn;
            b.GetComponent<Button>().onClick.Invoke();
        }

        // -------------------------------------------------------------------------------------------- the Circle's Guild tab
        // The Guild tab (off in the prefab; C# only toasts "not open yet") shows the guild board in the Circle's own World view, so
        // posts, comments, likes and replays work as in the Circle. The World view loads its posts once, when the Circle opens, so:
        // Guild switches my guild view on (9139) and opens the Circle again (layer animation off for that moment); the World view's
        // 1933 then gets the guild's posts (circle.ts), and the Guild entry carries the highlight. World (while the guild view is on)
        // switches it off and opens the Circle again the same way; the other tabs switch it off and then run their own C# click.
        static readonly string[] CircleTabs = { "WorldChannel", "Friends", "Official", "Mine" };

        static void SendGuildView(int on)
        {
            RevivalMsgs.Send(9139, new PbWriter().Int(1, on));
        }

        static void ReopenCircle(bool guildOn, string tab)
        {
            _reopening = new Reopening();
            _reopening.Guild = guildOn;
            _reopening.Tab = tab;
            bool anim = true;
            try
            {
                anim = LayerManager.GetEnableLayerAnim();
                LayerManager.SetEnableLayerAnim(false);
            }
            catch (Exception)
            {
            }
            try
            {
                LayerManager.CloseLayer();
            }
            catch (Exception)
            {
            }
            GameObject lob = RevivalUI.Find(LobbyNames);
            Transform b = lob != null ? lob.transform.Find(CircleBtnPath) : null;
            if (b != null)
            {
                b.GetComponent<Button>().onClick.Invoke();
            }
            try
            {
                LayerManager.SetEnableLayerAnim(anim);
            }
            catch (Exception)
            {
            }
        }

        static void PatchCircle()
        {
            GameObject layer = RevivalUI.Find(CircleNames);
            if (layer == null)
            {
                if (_circleGuild && _reopening == null)
                {
                    _circleGuild = false;
                    SendGuildView(0);
                }
                // the Circle opened from the guild screen was closed: back to the guild screen
                if (_circleSeen && _reopening == null && _boardReturn != null)
                {
                    string back = _boardReturn;
                    _boardReturn = null;
                    Open(back);
                }
                _circleTab = null;
                _circleSeen = false;
                return;
            }
            Transform group = RevivalUI.Path(layer.transform, "Panel/TabBarPanel/UITabGroup");
            Transform tab = group != null ? group.Find("Guild") : null;
            if (tab == null)
            {
                return;
            }
            if (tab != _circleTab)
            {
                _circleTab = tab;
                _circleSeen = true;
                CircleOrig.Clear();
                tab.gameObject.SetActive(true);
                RevivalUI.StripLang(tab);
                RevivalUI.SetText(tab, "(txt)Title", T("guildTab"));
                // five entries in the room of four (the Post button sits right below the bar): 70 high instead of 84
                Transform panel = RevivalUI.Path(layer.transform, "Panel/TabBarPanel");
                for (int k = 0; k < group.childCount; k++)
                {
                    RectTransform crt = RevivalUI.RT(group.GetChild(k));
                    crt.sizeDelta = new Vector2(crt.sizeDelta.x, 70f);
                }
                Transform[] bars = { panel, RevivalUI.Path(panel, "Background"), group };
                for (int k = 0; k < bars.Length; k++)
                {
                    if (bars[k] != null)
                    {
                        RectTransform brt = RevivalUI.RT(bars[k]);
                        brt.sizeDelta = new Vector2(brt.sizeDelta.x, 354f);
                    }
                }
                Transform hi0 = RevivalUI.Path(panel, "Highlight");
                if (hi0 != null)
                {
                    RectTransform hrt = RevivalUI.RT(hi0);
                    hrt.sizeDelta = new Vector2(hrt.sizeDelta.x, 70f);
                }
                for (int k = 0; k < CircleTabs.Length; k++)
                {
                    string name = CircleTabs[k];
                    Transform b = group.Find(name);
                    if (b != null)
                    {
                        Button bt = b.GetComponent<Button>();
                        CircleOrig[name] = bt.onClick;   // the C# click (the tab group's listener), kept to run it ourselves
                        RevivalUI.OnClick(bt, () =>
                        {
                            if (_circleGuild)
                            {
                                _pendingCircleTab = name;
                                SendGuildView(0);
                            }
                            else
                            {
                                CircleOrig[name].Invoke();
                            }
                        });
                    }
                }
                RevivalUI.OnClick(tab, () =>
                {
                    if (!_circleGuild)
                    {
                        EnterGuildView();
                    }
                });
                // a Circle we just opened again
                Reopening r = _reopening;
                _reopening = null;
                _circleGuild = r != null && r.Guild;
                _hasActiveTitle = false;
                Button.ButtonClickedEvent orig;
                if (r != null && r.Tab != null && r.Tab != "WorldChannel" && CircleOrig.TryGetValue(r.Tab, out orig))
                {
                    orig.Invoke();
                }
            }
            // while the guild view is on: the highlight and the title colours on the Guild entry, not World
            if (_circleGuild)
            {
                Transform panel = RevivalUI.Path(layer.transform, "Panel/TabBarPanel");
                Transform hi = RevivalUI.Path(panel, "Highlight");
                if (hi != null)
                {
                    float ty = RevivalUI.RT(tab).position.y;
                    Vector3 p = hi.position;
                    if (Mathf.Abs(p.y - ty) > 0.001f)
                    {
                        hi.position = new Vector3(p.x, ty, p.z);
                    }
                }
                Text world = Txt(RevivalUI.Path(group, "WorldChannel/(txt)Title"));
                Text mine = Txt(RevivalUI.Path(tab, "(txt)Title"));
                Text other = Txt(RevivalUI.Path(group, "Official/(txt)Title"));
                if (world != null && mine != null && other != null)
                {
                    if (!_hasActiveTitle)
                    {
                        _hasActiveTitle = true;
                        _activeTitle = world.color;
                    }
                    mine.color = _activeTitle;
                    world.color = other.color;
                }
            }
        }

        internal static void EnterGuildView()
        {
            // the server checks the guild (my guild may not be loaded yet: the guild screen was not opened this session)
            if (Mine != null && Mine.InGuild != 1)
            {
                RevivalUI.Toast(T("joinFirst"));
                return;
            }
            _enteringGuild = true;
            SendGuildView(1);
        }

        /// <summary>response9139 (on = 1 / 0).</summary>
        internal static void OnGuildView(int on)
        {
            if (on == 1 && _enteringGuild)
            {
                _enteringGuild = false;
                if (_boardOpening)
                {
                    _boardOpening = false;
                    OpenCircle(true);
                }
                else
                {
                    ReopenCircle(true, null);
                }
            }
            else if (on == 0 && _enteringGuild)
            {
                _enteringGuild = false;
                _boardOpening = false;
                RevivalUI.Toast(T("joinFirst"));
            }
            else if (on == 0 && _pendingCircleTab != null)
            {
                string name = _pendingCircleTab;
                _pendingCircleTab = null;
                ReopenCircle(false, name);
            }
        }

        // -------------------------------------------------------------------------------------------- share, profile, lobby
        static Transform FindDeep(Transform tr, string name)
        {
            if (tr.name == name)
            {
                return tr;
            }
            for (int k = 0; k < tr.childCount; k++)
            {
                Transform x = FindDeep(tr.GetChild(k), name);
                if (x != null)
                {
                    return x;
                }
            }
            return null;
        }

        // "Share to guild" (result screen: my last battle; replay dialog: the replay I opened); the C# methods were empty
        static void PatchShare(string[] names, int kind)
        {
            GameObject layer = RevivalUI.Find(names);
            if (layer == null)
            {
                return;
            }
            Transform b = FindDeep(layer.transform, "ShareToGuildButton");
            if (b == null)
            {
                return;
            }
            if (!b.gameObject.activeSelf)
            {
                b.gameObject.SetActive(true);
            }
            // the game only has the grey (unavailable) guild share art; tinted copper it matches the Copy / Circle buttons beside it
            Image bi = Img(b);
            if (bi != null && bi.color.b > 0.5f)
            {
                bi.color = new Color(1f, 0.72f, 0.45f, 1f);
            }
            Transform known;
            if (ShareBtns.TryGetValue(kind, out known) && known == b)
            {
                return;
            }
            ShareBtns[kind] = b;
            RevivalUI.OnClick(b, () =>
            {
                _shareKind = kind;
                if (kind == 2)
                {
                    _redirectAt = Now();
                }
                RevivalMsgs.Send(9137, new PbWriter().String(1, "").Int(2, kind));
                // a replay dialog: the server cannot tell which battle it shows, but the dialog's own Circle share sends it (1931 with the
                // battle id); 9137 kind 2 makes the server put that share on the guild board instead (circle.ts redirect), so press it
                if (kind == 2)
                {
                    Transform circle = b.parent != null ? b.parent.Find("ShareMomentButton") : null;
                    Button cb = circle != null ? circle.GetComponent<Button>() : null;
                    if (cb != null)
                    {
                        cb.onClick.Invoke();
                    }
                }
            });
        }

        /// <summary>response9135: the guild of the profile that was just opened.</summary>
        internal static void SetBadge(GuildBadge b)
        {
            _badge = b;
            _badgeTries = 20;
        }

        // the profile: the guild as one more box after views / follows / likes (emblem, name); a tap opens the guild's page. The fourth
        // box (view (3)) is the game's Follow button on other players' profiles (hidden on mine), so the guild gets a box of its own: a
        // copy of the likes box; with Follow showing, five boxes share the row (a little wider, drawn at 90%).
        static void PatchProfile()
        {
            GameObject layer = RevivalUI.Find(ProfileNames);
            if (layer == null)
            {
                if (_badge != null)
                {
                    _badgeTries--;
                    if (_badgeTries <= 0)
                    {
                        _badge = null;
                    }
                }
                return;
            }
            Transform soc = FindDeep(layer.transform, "SocialObj");
            if (soc == null)
            {
                return;
            }
            Transform box = soc.Find("GuildBox");
            // the row: five boxes when Follow shows (C# switches it after the profile data arrived, so this runs every tick)
            if (box != null && box.gameObject.activeSelf)
            {
                Transform follow = soc.Find("view (3)");
                bool five = follow != null && follow.gameObject.activeSelf;
                RectTransform rt = RevivalUI.RT(soc);
                if (_socW == 0f)
                {
                    _socW = rt.sizeDelta.x;
                }
                float w = five ? _socW + 44f : _socW;
                if (Mathf.Abs(rt.sizeDelta.x - w) > 0.5f)
                {
                    float grow = w - rt.sizeDelta.x;
                    rt.sizeDelta = new Vector2(w, rt.sizeDelta.y);
                    rt.anchoredPosition = new Vector2(rt.anchoredPosition.x - grow * (1f - rt.pivot.x), rt.anchoredPosition.y);   // right edge stays
                }
                float sc = five ? 0.9f : 1f;
                for (int k = 0; k < soc.childCount; k++)
                {
                    soc.GetChild(k).localScale = new Vector3(sc, sc, 1f);
                }
            }
            if (_badge == null)
            {
                return;
            }
            GuildBadge b = _badge;
            _badge = null;
            if (Parts() == null)
            {
                return;
            }
            if (b.GuildId == 0)
            {
                if (box != null)
                {
                    box.gameObject.SetActive(false);
                }
                return;
            }
            if (box == null)
            {
                box = RevivalUI.Clone(soc.Find("view (2)"), soc, "GuildBox");
                box.SetAsLastSibling();
                RevivalUI.StripLang(box);
            }
            box.gameObject.SetActive(true);
            Transform old = box.Find("GuildIcon");
            if (old != null)
            {
                UnityEngine.Object.Destroy(old.gameObject);
            }
            Transform imgPart = RevivalUI.Path(box, "Image");
            Show(imgPart, false);
            Vector2 ip = RevivalUI.RT(imgPart).anchoredPosition;
            Icon(box, b.Icon, ip.x, ip.y, 44f);
            Transform t = RevivalUI.Path(box, "Text");
            SetTxt(t, b.Name);
            Fit(t, 10);
            Button bt = box.GetComponent<Button>();
            if (bt == null)
            {
                bt = box.gameObject.AddComponent<Button>();
            }
            int guildId = b.GuildId;
            RevivalUI.OnClick(bt, () => OpenPublic(guildId));
        }

        // the lobby's Guild button: C# greys its icon (UI_Common_GrayHightLight material, purple tint) and toasts "not open yet"
        static void PatchLobby()
        {
            GameObject lob = RevivalUI.Find(LobbyNames);
            if (lob == null)
            {
                return;
            }
            Transform b = lob.transform.Find(GuildBtnPath);
            if (b == null)
            {
                return;
            }
            Image icon = Img(b.Find("Icon"));
            if (icon != null && (icon.material != icon.defaultMaterial || icon.color.r < 0.99f))
            {
                icon.material = null;
                icon.color = White;
            }
            if (b == _lobbyBtn)
            {
                return;
            }
            _lobbyBtn = b;
            RevivalUI.OnClick(b, () => Open());
        }

        // the game's share window after a replay dialog's "share to guild": titled for the guild; closed without sharing, the
        // redirect is cancelled (9137 kind 3), so a later Circle share goes to the Circle again
        static readonly string[] ShareNames = { "UI_Common_Share_FightMoment_Prefab", "UI_Common_Share_FightMoment_Prefab(Clone)" };

        static void PatchShareWindow()
        {
            if (_redirectAt == 0)
            {
                return;
            }
            GameObject w = RevivalUI.Find(ShareNames);
            if (w != null && Now() - _redirectAt < 120)
            {
                _redirectWin = w;
                _redirectWinSeen = true;
                Transform title = RevivalUI.Path(w.transform, "Panel/Background/(txt)Title_AutoReSize");
                Text tt = Txt(title);
                if (title != null && tt != null && tt.text != T("shareToGuild"))
                {
                    RevivalUI.StripLang(title);
                    SetTxt(title, T("shareToGuild"));
                }
            }
            else if (_redirectWinSeen || Now() - _redirectAt >= 120)
            {
                _redirectWin = null;
                _redirectWinSeen = false;
                _redirectAt = 0;
                _shareKind = 3;
                RevivalMsgs.Send(9137, new PbWriter().String(1, "").Int(2, 3));
            }
        }

        /// <summary>Every 0.25 s and when the root canvas changed (Lua: M:Tick).</summary>
        internal static void Tick()
        {
            try { PatchShareWindow(); } catch (Exception) { }
            try { PatchLobby(); } catch (Exception) { }
            try { PatchShare(ResultNames, 1); } catch (Exception) { }
            try { PatchShare(TvNames, 2); } catch (Exception) { }
            try
            {
                PatchCircle();
            }
            catch (Exception e)
            {
                Log("circle: " + e);
            }
            try
            {
                PatchProfile();
            }
            catch (Exception e)
            {
                Log("profile: " + e);
            }
        }

        /// <summary>Every frame (Lua: LateUpdate): Tick when a screen was added to / removed from the root canvas, and for as long as the Circle shows the guild board.</summary>
        internal static void Late()
        {
            if (_root == null)
            {
                try
                {
                    LayerManager lm = LayerManager.GetInstance();
                    _root = lm != null ? lm.GetRootCanvas() : null;
                }
                catch (Exception)
                {
                    _root = null;
                }
            }
            if (_root == null)
            {
                return;
            }
            int n = _root.childCount;
            if (n == _rootCount && !_circleGuild)
            {
                return;
            }
            _rootCount = n;
            Tick();
        }
    }
}
