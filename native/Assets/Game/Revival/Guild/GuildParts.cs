// REVIVAL guilds: the reusable parts of the guild screens (Lua: the "parts" section of content/lua/Guild.lua: Parts, Icon, Avatar,
// Label, Button, Disable, Input, Points, Header, Dialog). The Boss screens (content/lua/Boss.lua) build theirs from the same parts,
// so everything here is static and independent of the guild screen's state.
//
// The parts are pieces of the game's own prefabs (RevivalUI.Template strips their C# logic, only the look stays): the Settings
// dialog's brown button, label and frame, the game's avatar (disc, picture, frame), the friend row, the battle pass task card, ...
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Revival.Game.Core;
using AssetBundleManager = global::Game.Manager.AssetBundleManager;

namespace Revival.Game.Guilds
{
    /// <summary>The loaded template parts (Lua: Guild.parts). Every field is a part to Clone, not to show.</summary>
    public sealed class GuildPartSet
    {
        public Transform Profile;
        public Transform Info;
        public Transform TopBars;
        public Transform Rank;
        public Transform FriendItem;
        public Transform TaskItem;
        public Transform Avatar;
        /// <summary>The Settings dialog's Text (a slider label).</summary>
        public Transform Label;
        /// <summary>The Settings dialog's brown button.</summary>
        public Transform Button;
        /// <summary>The Settings dialog's frame (Panel: Bg with title and close button).</summary>
        public Transform Frame;
        public Transform Switch;
        public Transform Input;
    }

    public static class GuildParts
    {
        // template prefabs, in the order of PathKeys
        static readonly string[] PathKeys = { "profile", "info", "topbars", "settings", "rename", "taskItem", "rank", "friendItem", "avatar" };

        static readonly string[] Paths =
        {
            "assets/hotres/ui/ui_lobby/ui_lobby_profile/ui_lobby_mainprofilelayer_prefab.prefab",
            "assets/hotres/ui/ui_lobby/ui_lobby_profile/ui_profile_infopanel_prefab.prefab",
            "assets/hotres/ui/ui_lobby/ui_lobby_basic/ui_lobby_basic_topbars_prefab.prefab",
            "assets/hotres/ui/ui_common/ui_common_setting_prefab.prefab",
            "assets/hotres/ui/ui_lobby/ui_lobby_card/ui_lobby_teamlineup_renamelayer_prefab.prefab",
            "assets/hotres/ui/ui_lobby/ui_lobby_battlepasstask/ui_lobby_battlepasstaskitem_prefab.prefab",
            "assets/hotres/ui/ui_lobby/ui_lobby_pvp/pvp_center/ui_lobby_pvp_merge_normalrank_prefab.prefab",
            "assets/hotres/ui/ui_lobby/ui_lobby_friend/ui_lobby_friend_item.prefab",
            "assets/hotres/ui/ui_common/ui_common_avatar_prefab.prefab",
        };

        // sprites the screens load themselves (found with tools/sprite_paths.py)
        public const string SprBackground = "Assets/HotRes/SglPic/SglPic_Bg/SglPic_ProfileBG.png";
        public const string SprCheese = "assets/hotres/ui/ui_common/ui_common_icon/ui_common_icon_cheese.png";
        public const string SprCrystal = "Assets/HotRes/UI/UI_Common/UI_Common_Icon/UI_Common_Icon_Diamond.png";
        public const string SprFans = "assets/hotres/ui/ui_lobby/ui_lobby_profile/ui_lobby_profile_fansicon.png";
        public const string SprVictory = "assets/hotres/ui/ui_lobby/ui_lobby_basic/ui_lobby_basic_rank/ui_lobby_basic_rank_victory.png";
        public const string SprMedal1 = "assets/hotres/ui/ui_lobby/ui_lobby_basic/ui_lobby_basic_rank/ui_lobby_basic_rank_1sticon.png";
        public const string SprMedal2 = "assets/hotres/ui/ui_lobby/ui_lobby_basic/ui_lobby_basic_rank/ui_lobby_basic_rank_2ndicon.png";
        public const string SprMedal3 = "assets/hotres/ui/ui_lobby/ui_lobby_basic/ui_lobby_basic_rank/ui_lobby_basic_rank_3rdicon.png";
        public const string SprChest = "assets/hotres/ui/ui_lobby/ui_lobby_main/ui_lobby_mainui_chesticon.png";
        public const string SprChestBg = "assets/hotres/ui/ui_lobby/ui_lobby_profile/ui_lobby_profile_friendinfobg.png";
        public const string SprBarBg = "assets/hotres/ui/ui_lobby/ui_lobby_main/ui_lobby_main_cheeseprogressbg.png";
        public const string SprBar = "assets/hotres/ui/ui_lobby/ui_lobby_main/ui_lobby_main_cheeseprogressbar.png";
        public const string SprRed = "assets/hotres/ui/ui_common/ui_common_reddot.png";
        /// <summary>The profile's trophy.</summary>
        public const string SprWins = "assets/hotres/ui/ui_lobby/ui_lobby_profile/ui_lobby_profile_1icon1.png";
        public const string SprFrame = "Assets/HotRes/SglPic/SglPic_PortraitFrame/SglPic_PortraitFrame_000.png";
        /// <summary>What the game's avatars show for a portrait it does not have.</summary>
        public const string SprPortrait = "Assets/HotRes/SglPic/SglPic_Portrait/SglPic_Portrait_085.png";
        const string SprYellowButton = "assets/hotres/ui/ui_common/ui_common_window/ui_common_btn_yellow.png";

        // text colours of the profile screen
        /// <summary>Names, values on parchment.</summary>
        public static readonly Color Ink = new Color(0.42f, 0.24f, 0.12f, 1f);
        /// <summary>IDs, captions.</summary>
        public static readonly Color Muted = new Color(0.62f, 0.45f, 0.3f, 1f);
        public static readonly Color TabOn = new Color(0.996f, 1f, 0.725f, 1f);
        public static readonly Color TabOff = new Color(0.72f, 0.48f, 0.29f, 1f);
        public static readonly Color White = new Color(1f, 1f, 1f, 1f);

        // guild icons: tint * 100 + emblem (server/src/guild.ts cleanIcon); emblems = the unused 2.1 SglPic_Badge1..13, shipped light grey
        public const int Emblems = 13;

        public static readonly Color[] Tints =
        {
            new Color(1.00f, 0.84f, 0.45f, 1f), new Color(0.92f, 0.92f, 0.95f, 1f), new Color(0.95f, 0.42f, 0.35f, 1f), new Color(0.45f, 0.70f, 1.00f, 1f),
            new Color(0.55f, 0.88f, 0.45f, 1f), new Color(0.80f, 0.55f, 1.00f, 1f), new Color(0.40f, 0.90f, 0.85f, 1f), new Color(1.00f, 0.62f, 0.30f, 1f),
        };

        public static void Log(string msg)
        {
            RevivalUI.Log("Guild", msg);
        }

        // ---------------------------------------------------------------------------------------------------- helpers
        static readonly Dictionary<string, Sprite> Sprites = new Dictionary<string, Sprite>();

        /// <summary>A sprite by asset path, loaded once (also when it is missing: null). Lua: sprite().</summary>
        public static Sprite LoadSprite(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }
            Sprite sp;
            if (!Sprites.TryGetValue(path, out sp))
            {
                try
                {
                    sp = AssetBundleManager.Instance.LuaLoadSprite(path);
                }
                catch (Exception)
                {
                    sp = null;
                }
                Sprites[path] = sp;
            }
            return sp;
        }

        public static string EmblemPath(int i)
        {
            return "Assets/HotRes/SglPic/SglPic_Badge/SglPic_Badge" + i + ".png";
        }

        /// <summary>The medal sprite of rank 1..3, else null.</summary>
        public static string MedalPath(int rank)
        {
            switch (rank)
            {
            case 1: return SprMedal1;
            case 2: return SprMedal2;
            case 3: return SprMedal3;
            default: return null;
            }
        }

        /// <summary>Destroys the children of tr except those named in keep.</summary>
        public static void DestroyChildren(Transform tr, params string[] keep)
        {
            for (int k = tr.childCount - 1; k >= 0; k--)
            {
                Transform c = tr.GetChild(k);
                if (keep == null || Array.IndexOf(keep, c.name) < 0)
                {
                    UnityEngine.Object.Destroy(c.gameObject);
                }
            }
        }

        public static Image Img(Transform tr)
        {
            return tr != null ? tr.GetComponent<Image>() : null;
        }

        public static Text Txt(Transform tr)
        {
            return tr != null ? tr.GetComponent<Text>() : null;
        }

        /// <summary>Sets the sprite of an Image (when it loads).</summary>
        public static void SetImg(Transform tr, string path)
        {
            Image i = Img(tr);
            if (i == null)
            {
                return;
            }
            Sprite sp = LoadSprite(path);
            if (sp != null)
            {
                i.sprite = sp;
            }
        }

        /// <summary>The same, and its colour.</summary>
        public static void SetImg(Transform tr, string path, Color color)
        {
            Image i = Img(tr);
            if (i == null)
            {
                return;
            }
            SetImg(tr, path);
            i.color = color;
        }

        /// <summary>Sets the text of a Text.</summary>
        public static void SetTxt(Transform tr, string s)
        {
            Text t = Txt(tr);
            if (t != null)
            {
                t.text = s;
            }
        }

        /// <summary>The text and its colour.</summary>
        public static void SetTxt(Transform tr, string s, Color color)
        {
            Text t = Txt(tr);
            if (t != null)
            {
                t.text = s;
                t.color = color;
            }
        }

        /// <summary>The text, its colour and its font size.</summary>
        public static void SetTxt(Transform tr, string s, Color color, int size)
        {
            Text t = Txt(tr);
            if (t != null)
            {
                t.text = s;
                t.color = color;
                t.fontSize = size;
            }
        }

        /// <summary>Shrinks the text to fit its box (best fit down to minSize), wrapping, cut at the bottom.</summary>
        public static void Fit(Transform tr, int minSize = 12)
        {
            Text t = Txt(tr);
            if (t == null)
            {
                return;
            }
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Truncate;
            t.resizeTextForBestFit = true;
            t.resizeTextMinSize = minSize;
            t.resizeTextMaxSize = Mathf.Max(t.fontSize, minSize);
        }

        public static void Show(Transform tr, bool on)
        {
            if (tr != null)
            {
                tr.gameObject.SetActive(on);
            }
        }

        /// <summary>A player name without the server's badge mark (NameBadges; the fonts draw the mark as nothing anyway).</summary>
        public static string PlainName(string s)
        {
            try
            {
                return NameBadges.Strip(s);
            }
            catch (Exception)
            {
                return s;
            }
        }

        /// <summary>os.time()</summary>
        public static long Now()
        {
            return DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        }

        /// <summary>"2d 5h" / "5h 12m" (the unit texts of the client language).</summary>
        public static string FmtLeft(long secs)
        {
            if (secs < 0)
            {
                secs = 0;
            }
            long d = secs / 86400;
            long h = (secs % 86400) / 3600;
            if (d > 0)
            {
                return d + GuildTexts.T("d") + " " + h + GuildTexts.T("h");
            }
            return h + GuildTexts.T("h") + " " + ((secs % 3600) / 60) + GuildTexts.T("m");
        }

        // ------------------------------------------------------------------------------------------------------ parts
        static GuildPartSet _parts;

        /// <summary>The template parts (loaded once; null, with a log line, when a prefab is missing). Lua: Guild:Parts().</summary>
        public static GuildPartSet Parts()
        {
            if (_parts != null && _parts.Label != null)
            {
                return _parts;
            }
            GameObject[] t = new GameObject[PathKeys.Length];
            for (int i = 0; i < PathKeys.Length; i++)
            {
                t[i] = RevivalUI.Template(Paths[i]);
                if (t[i] == null)
                {
                    Log("template missing: " + PathKeys[i]);
                    return null;
                }
            }
            GameObject profile = t[0], info = t[1], topbars = t[2], settings = t[3], rename = t[4], taskItem = t[5], rank = t[6], friendItem = t[7], avatar = t[8];
            Transform sbg = RevivalUI.Path(settings.transform, "Panel/Bg");
            GuildPartSet p = new GuildPartSet();
            p.Profile = profile.transform;
            p.Info = info.transform;
            p.TopBars = topbars.transform;
            p.Rank = rank.transform;
            p.FriendItem = friendItem.transform;
            p.TaskItem = taskItem.transform;
            p.Avatar = avatar.transform;
            p.Label = RevivalUI.Path(sbg, "SliderMusic/(txt)Label");
            p.Button = RevivalUI.Path(sbg, "SDK/BtnUserCenter");
            p.Frame = RevivalUI.Path(settings.transform, "Panel");
            p.Switch = RevivalUI.Path(sbg, "SwitchFps");
            p.Input = RevivalUI.Path(rename.transform, "Panel/InputField");
            _parts = p;
            return p;
        }

        /// <summary>Forgets the loaded parts (the templates themselves stay in RevivalUI).</summary>
        public static void ResetParts()
        {
            _parts = null;
        }

        // a guild emblem image (tinted) on a dark outline copy; returns the front Image
        public static Image Icon(Transform parent, int icon, float x, float y, float size)
        {
            RectTransform go = RevivalUI.Box(parent, "GuildIcon", x, y, size, size);
            RectTransform back = RevivalUI.Box(go, "Outline", 0f, 0f, size, size);
            RevivalUI.Stretch(back);
            back.localScale = new Vector3(1.1f, 1.1f, 1f);
            Image bimg = back.gameObject.AddComponent<Image>();
            bimg.raycastTarget = false;
            RectTransform front = RevivalUI.Box(go, "Emblem", 0f, 0f, size, size);
            RevivalUI.Stretch(front);
            Image i = front.gameObject.AddComponent<Image>();
            i.raycastTarget = false;
            SetIcon(i, icon);
            return i;
        }

        public static int FloorMod(int a, int b)
        {
            int m = a % b;
            return m < 0 ? m + b : m;
        }

        public static int FloorDiv(int a, int b)
        {
            int q = a / b;
            return (a % b != 0 && (a < 0) != (b < 0)) ? q - 1 : q;
        }

        /// <summary>The emblem (icon % 100) and tint (icon / 100) of an icon value on an Image made by Icon(); also its outline copy.</summary>
        public static void SetIcon(Image i, int icon)
        {
            int emblem = FloorMod(icon, 100);
            int tint = FloorDiv(icon, 100);
            if (emblem < 1 || emblem > Emblems)
            {
                emblem = 1;
            }
            i.sprite = LoadSprite(EmblemPath(emblem));
            i.color = (tint >= 0 && tint < Tints.Length) ? Tints[tint] : Tints[0];
            i.preserveAspect = true;
            Transform back = i.transform.parent != null ? i.transform.parent.Find("Outline") : null;
            if (back != null)
            {
                Image b = Img(back);
                if (b != null)
                {
                    b.sprite = i.sprite;
                    b.color = new Color(0.18f, 0.08f, 0.03f, 0.95f);
                    b.preserveAspect = true;
                }
            }
        }

        /// <summary>The game's avatar (background disc, picture, frame) with a player's portrait (portrait / frame = sprite asset paths,
        /// "" or null for the defaults). Lua: Guild:Avatar(parent, size, portrait, frame, nil).</summary>
        public static Transform Avatar(Transform parent, float size, string portrait, string frame)
        {
            return MakeAvatar(parent, size, portrait, frame, false, 0);
        }

        /// <summary>The same with a guild emblem in the disc (icon = the guild's icon value). Lua: Guild:Avatar(parent, size, nil, nil, icon).</summary>
        public static Transform EmblemAvatar(Transform parent, float size, int icon)
        {
            return MakeAvatar(parent, size, null, null, true, icon);
        }

        static Transform MakeAvatar(Transform parent, float size, string portrait, string frame, bool hasEmblem, int emblem)
        {
            GuildPartSet parts = Parts();
            Transform a = RevivalUI.Clone(parts.Avatar, parent, "Avatar");
            RevivalUI.Place(a, 0f, 0f, size, size);
            // the prefab: an 80 disc and picture, the frame stretched over the 109 root (it covers the picture's corners)
            float s = size / 84f;
            a.localScale = new Vector3(s, s, 1f);
            RevivalUI.RT(a).sizeDelta = new Vector2(109f, 109f);
            if (hasEmblem)
            {
                Show(RevivalUI.Path(a, "AvatarIcon"), false);
                Icon(a, emblem, 0f, 0f, 58f);
            }
            else
            {
                Transform icon = RevivalUI.Path(a, "AvatarIcon");
                // a portrait whose picture we do not have (e.g. the default 126085's SglPic_Portrait_159): the game's default portrait
                SetImg(icon, (!string.IsNullOrEmpty(portrait) && LoadSprite(portrait) != null) ? portrait : SprPortrait);
                // the portrait cut to the round disc (square pictures reach past the frame's ring otherwise)
                Transform disc = RevivalUI.Path(a, "Background");
                if (disc != null && disc.GetComponent<Mask>() == null)
                {
                    disc.gameObject.AddComponent<Mask>().showMaskGraphic = true;
                    if (icon != null)
                    {
                        icon.SetParent(disc, false);
                    }
                }
            }
            Transform f = RevivalUI.Path(a, "AvatarFrameIcon");
            SetImg(f, !string.IsNullOrEmpty(frame) ? frame : SprFrame);
            string[] graphics = { "Background", "AvatarIcon", "Background/AvatarIcon", "AvatarFrameIcon" };
            for (int k = 0; k < graphics.Length; k++)
            {
                Transform p = RevivalUI.Path(a, graphics[k]);
                Graphic gr = p != null ? p.GetComponent<Graphic>() : null;
                if (gr != null)
                {
                    gr.enabled = true;
                }
            }
            return a;
        }

        /// <summary>A label in the Settings dialog's text style (ink colour, centred). Lua: Guild:Label.</summary>
        public static Text Label(Transform parent, string str, float x, float y, float w, float h, int size)
        {
            return Label(parent, str, x, y, w, h, size, Ink, TextAnchor.MiddleCenter);
        }

        public static Text Label(Transform parent, string str, float x, float y, float w, float h, int size, Color color)
        {
            return Label(parent, str, x, y, w, h, size, color, TextAnchor.MiddleCenter);
        }

        public static Text Label(Transform parent, string str, float x, float y, float w, float h, int size, Color color, TextAnchor align)
        {
            return RevivalUI.Label(Parts().Label, parent, str, x, y, w, h, size, align, color);
        }

        /// <summary>The Settings dialog's brown button; yellow = the game's yellow action button. Lua: Guild:Button.</summary>
        public static Transform Btn(Transform parent, string str, float x, float y, float w, float h, Action fn, bool yellow = false)
        {
            Transform b = RevivalUI.Clone(Parts().Button, parent, "Btn");
            RevivalUI.Place(b, x, y, w, h);
            Transform t = RevivalUI.Path(b, "(txt)Text");
            if (t != null)
            {
                // the template's text box has its pivot on the left: centred over the button, a little inset, shrinks to fit
                RectTransform rt = RevivalUI.RT(t);
                rt.anchorMin = new Vector2(0f, 0f);
                rt.anchorMax = new Vector2(1f, 1f);
                rt.pivot = new Vector2(0.5f, 0.5f);
                rt.offsetMin = new Vector2(8f, 0f);
                rt.offsetMax = new Vector2(-8f, 0f);
                Text tt = Txt(t);
                if (tt != null)
                {
                    tt.alignment = TextAnchor.MiddleCenter;
                }
                Fit(t, 12);
            }
            RevivalUI.SetText(b, "(txt)Text", str);
            if (yellow)
            {
                SetImg(b, SprYellowButton);
                Text tx = Txt(t);
                if (tx != null)
                {
                    tx.color = new Color(0.45f, 0.2f, 0.05f, 1f);
                }
            }
            RevivalUI.OnClick(b, fn);
            return b;
        }

        /// <summary>A button that cannot be pressed: greyed. Lua: Guild:Disable.</summary>
        public static void Disable(Transform btn)
        {
            Button bt = btn.GetComponent<Button>();
            if (bt != null)
            {
                bt.interactable = false;
            }
            Image i = Img(btn);
            if (i != null)
            {
                i.color = new Color(0.65f, 0.65f, 0.65f, 0.8f);
            }
        }

        /// <summary>The rename dialog's input field. Lua: Guild:Input.</summary>
        public static InputField InputBox(Transform parent, string placeholder, string value, float x, float y, float w, float h, int limit)
        {
            Transform tr = RevivalUI.Clone(Parts().Input, parent, "Input");
            RevivalUI.Place(tr, x, y, w, h);
            InputField f = tr.GetComponent<InputField>();
            f.characterLimit = limit;
            f.text = value ?? "";
            RevivalUI.SetText(tr, "Placeholder", placeholder ?? "");
            return f;
        }

        /// <summary>The cheese icon + a number (guild points). Lua: Guild:Points.</summary>
        public static RectTransform Points(Transform parent, long n, float x, float y, float size)
        {
            return Points(parent, n, x, y, size, Ink);
        }

        public static RectTransform Points(Transform parent, long n, float x, float y, float size, Color color)
        {
            RectTransform box = RevivalUI.Box(parent, "Points", x, y, 160f, size);
            RectTransform i = RevivalUI.Box(box, "Icon", -50f, 0f, size, size);
            Image im = i.gameObject.AddComponent<Image>();
            im.sprite = LoadSprite(SprCheese);
            im.preserveAspect = true;
            im.raycastTarget = false;
            Label(box, n.ToString(), -50f + size / 2f + 8f + 60f, 0f, 120f, size, (int)Mathf.Floor(size * 0.8f), color, TextAnchor.MiddleLeft);
            return box;
        }

        /// <summary>A section header strip (the profile's "Career achievements" bar). Lua: Guild:Header.</summary>
        public static Transform Header(Transform parent, string str, float x, float y, float w = 466f)
        {
            Transform h = RevivalUI.Clone(RevivalUI.Path(Parts().Info, "AchieveObj/LineBg_01"), parent, "Header");
            RevivalUI.Place(h, x, y, w, 30f);
            RevivalUI.StripLang(h);
            Transform t = RevivalUI.Path(h, "Text");
            RevivalUI.SetText(t, null, str);
            return h;
        }

        // --------------------------------------------------------------------------------------------------- dialogs
        static GameObject _dialog;

        /// <summary>The open dialog layer (a dialog or the ranking board); null when there is none.</summary>
        public static GameObject CurrentDialog
        {
            get { return _dialog; }
            internal set { _dialog = value; }
        }

        public static void CloseDialog()
        {
            if (_dialog != null)
            {
                UnityEngine.Object.Destroy(_dialog);
            }
            _dialog = null;
        }

        /// <summary>A dialog in the Settings frame (title, close button) at the frame's own size; returns the frame to fill (null when the UI is not up).</summary>
        public static Transform Dialog(string title)
        {
            return MakeDialog(title, false, 0f, 0f);
        }

        /// <summary>The same, w x h.</summary>
        public static Transform Dialog(string title, float w, float h)
        {
            return MakeDialog(title, true, w, h);
        }

        static Transform MakeDialog(string title, bool sized, float w, float h)
        {
            CloseDialog();
            _dialog = RevivalUI.Layer("RevivalGuildDialog", 0.6f, CloseDialog);
            if (_dialog == null)
            {
                return null;
            }
            Transform panel = RevivalUI.Clone(Parts().Frame, _dialog.transform, "Panel");
            Transform frame = RevivalUI.Path(panel, "Bg");
            DestroyChildren(frame, "(txt)TextTitle", "BtnClose");
            if (sized)
            {
                RevivalUI.RT(frame).sizeDelta = new Vector2(w, h);
            }
            // a tap on the frame must not close the dialog
            Button fb = frame.gameObject.AddComponent<Button>();
            fb.transition = Selectable.Transition.None;
            RevivalUI.SetText(frame, "(txt)TextTitle", title);
            RevivalUI.OnClick(RevivalUI.Path(frame, "BtnClose"), CloseDialog);
            return frame;
        }
    }
}
