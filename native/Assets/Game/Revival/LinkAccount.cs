// REVIVAL: the Link Account window (Settings -> "Link Account"). C# port of content/lua/LinkAccount.lua (the Lua file stays on disk
// until the last cut-over step). Shows this save and whether it is linked to a Penumbra account; "Link Account" opens the website
// with a one-time token, the player signs in there and the result comes back here by itself. When the Penumbra account already has
// another save, both are shown and the player picks the one to keep.
// Server: server/src/linkwindow.ts (messages 9110-9113).
// The login screen has the same window before any save exists (OpenLogin; Revival.Game.PreLink does the HTTP there, as there is no
// game session yet): sign in on the website, and the next start plays the Penumbra account's save, or a new save that is linked
// from the start. Built with RevivalUI from parts of the Settings prefab (frame, title, close button, divider, labels, buttons), so
// it looks like the game.
//
// Callers: UISettingsLayer (ButtonText, OpenWindow), LoginLayer (LoginButtonText), PreLink (OpenLogin, LoginOpen, OnLoginResult).
// Ported from the former Lua module LinkAccount.lua (removed).
using System;
using System.Collections.Generic;
using Revival.Game.Core;
using UnityEngine;
using UnityEngine.UI;

namespace Revival.Game
{
    public static class LinkAccount
    {
        const string Settings = "Assets/HotRes/UI/UI_Common/UI_Common_Setting_Prefab.prefab";

        // The texts. (Lua had no "confirm" in en / de, so those showed the key itself: added here.)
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
                "title", "Link Account", "button", "Link Account", "thisSave", "This save", "penumbra", "Penumbra account",
                "notLinked", "Not linked", "linked", "Linked", "id", "Game ID", "lv", "Lv",
                "infoOff", "Link this save to a Penumbra account to keep it when you change or lose your phone. The website opens: sign in, and this window updates by itself.",
                "infoOn", "This save is safe. On a new phone, tap Link Account and sign in with the same Penumbra account to continue here.",
                "opening", "Opening the website…", "done", "Account linked!", "switched", "Switching to your linked save…",
                "chooseTitle", "Your Penumbra account already has a save. Which one do you want to keep?",
                "chooseWarn", "The save you don't keep is removed and can't be played again.",
                "linkedSave", "Linked save", "deviceSave", "This phone's save", "keep", "Keep this one", "confirm", "Tap again to confirm", "wins", "wins",
                "already", "This save is already linked to another Penumbra account.", "failed", "Something went wrong. Try again.",
                "loginButton", "Link Account",
                "loginInfo", "Sign in with your Penumbra account before you play. If it already has a save, you continue that save; if not, your new save is linked from the start. The website opens: sign in, and this window updates by itself.",
                "signIn", "Sign in", "waiting", "Waiting for the sign-in on the website…",
                "loginLinked", "Linked to %s. Close this window and tap the screen to start: your new save is linked from the start.",
                "loginSwitched", "Linked to %s. Close this window and tap the screen to start: you continue your save.",
                "loginChoose", "This phone already has a save and %s has another one. Close this window and start the game, then choose which to keep in Settings → Link Account.",
                "loginAlready", "This phone's save is already linked to another Penumbra account.",
                "expired", "The link expired. Close this window and tap Link Account again.",
                "logout", "Log out", "logoutConfirm", "Tap again to log out", "logoutFailed", "Could not log out. Try again.", "logoutNotLinked", "Only a linked save can be logged out: link it first, or it would be lost.", "loggedOut", "Logged out. Tap Link Account on the title screen to sign in again.");
            t["de"] = Texts(
                "title", "Account verknüpfen", "button", "Account verknüpfen", "thisSave", "Dieser Spielstand", "penumbra", "Penumbra-Account",
                "notLinked", "Nicht verknüpft", "linked", "Verknüpft", "id", "Spiel-ID", "lv", "Lv",
                "infoOff", "Verknüpfe diesen Spielstand mit einem Penumbra-Account, damit er erhalten bleibt, wenn du dein Handy wechselst oder verlierst. Die Website öffnet sich: Melde dich an, dieses Fenster aktualisiert sich von selbst.",
                "infoOn", "Dieser Spielstand ist sicher. Tippe auf einem neuen Handy auf Account verknüpfen und melde dich mit demselben Penumbra-Account an, um hier weiterzuspielen.",
                "opening", "Website wird geöffnet …", "done", "Account verknüpft!", "switched", "Wechsle zu deinem verknüpften Spielstand …",
                "chooseTitle", "Dein Penumbra-Account hat schon einen Spielstand. Welchen möchtest du behalten?",
                "chooseWarn", "Der andere Spielstand wird entfernt und kann nicht mehr gespielt werden.",
                "linkedSave", "Verknüpfter Spielstand", "deviceSave", "Spielstand dieses Handys", "keep", "Diesen behalten", "confirm", "Zum Bestätigen erneut tippen", "wins", "Siege",
                "already", "Dieser Spielstand ist schon mit einem anderen Penumbra-Account verknüpft.", "failed", "Etwas ist schiefgelaufen. Versuch es noch einmal.",
                "loginButton", "Verknüpfen",
                "loginInfo", "Melde dich vor dem Spielen mit deinem Penumbra-Account an. Hat er schon einen Spielstand, spielst du ihn weiter; wenn nicht, ist dein neuer Spielstand von Anfang an verknüpft. Die Website öffnet sich: Melde dich an, dieses Fenster aktualisiert sich von selbst.",
                "signIn", "Anmelden", "waiting", "Warte auf die Anmeldung auf der Website …",
                "loginLinked", "Mit %s verknüpft. Schließe dieses Fenster und tippe auf den Bildschirm: Dein neuer Spielstand ist von Anfang an verknüpft.",
                "loginSwitched", "Mit %s verknüpft. Schließe dieses Fenster und tippe auf den Bildschirm: Du spielst deinen Spielstand weiter.",
                "loginChoose", "Dieses Handy hat schon einen Spielstand und %s einen anderen. Schließe dieses Fenster, starte das Spiel und wähle unter Einstellungen → Account verknüpfen, welchen du behältst.",
                "loginAlready", "Der Spielstand dieses Handys ist schon mit einem anderen Penumbra-Account verknüpft.",
                "expired", "Der Link ist abgelaufen. Schließe dieses Fenster und tippe erneut auf Account verknüpfen.",
                "logout", "Abmelden", "logoutConfirm", "Zum Abmelden erneut tippen", "logoutFailed", "Abmelden fehlgeschlagen. Versuch es noch einmal.", "logoutNotLinked", "Nur ein verknüpfter Spielstand kann abgemeldet werden: Verknüpfe ihn zuerst, sonst ginge er verloren.", "loggedOut", "Abgemeldet. Tippe auf dem Startbildschirm auf Verknüpfen, um dich wieder anzumelden.");
            t["zh"] = Texts(
                "title", "关联账号", "button", "关联账号", "thisSave", "当前存档", "penumbra", "Penumbra 账号",
                "notLinked", "未关联", "linked", "已关联", "id", "游戏 ID", "lv", "Lv",
                "infoOff", "将存档关联到 Penumbra 账号，换手机或丢失手机时也能保留进度。点击后会打开网页：登录即可，本窗口会自动更新。",
                "infoOn", "存档已受保护。在新手机上点击“关联账号”并登录同一个 Penumbra 账号即可继续游戏。",
                "opening", "正在打开网页…", "done", "账号关联成功！", "switched", "正在切换到已关联的存档…",
                "chooseTitle", "你的 Penumbra 账号已有一个存档。要保留哪一个？",
                "chooseWarn", "未保留的存档将被移除，无法再游玩。",
                "linkedSave", "已关联的存档", "deviceSave", "本机存档", "keep", "保留这个", "confirm", "再次点击确认", "wins", "胜",
                "already", "此存档已关联到另一个 Penumbra 账号。", "failed", "出错了，请重试。",
                "loginButton", "关联账号",
                "loginInfo", "开始游戏前先登录 Penumbra 账号。如果账号已有存档，将继续该存档；没有的话，新存档从一开始就会关联。点击后会打开网页：登录即可，本窗口会自动更新。",
                "signIn", "登录", "waiting", "正在等待网页登录…",
                "loginLinked", "已关联到 %s。关闭窗口后点击屏幕开始游戏：新存档从一开始就已关联。",
                "loginSwitched", "已关联到 %s。关闭窗口后点击屏幕开始游戏：将继续你的存档。",
                "loginChoose", "本机已有存档，而 %s 有另一个存档。关闭窗口后点击屏幕开始游戏，然后在 设置 → 关联账号 中选择保留哪一个。",
                "loginAlready", "本机存档已关联到另一个 Penumbra 账号。",
                "expired", "链接已过期。请关闭窗口并再次点击“关联账号”。",
                "logout", "登出", "logoutConfirm", "再次点击登出", "logoutFailed", "登出失败，请重试。", "logoutNotLinked", "只有已关联的存档可以登出：请先关联，否则存档会丢失。", "loggedOut", "已登出。在标题画面点击“关联账号”即可重新登录。");
            t["zht"] = Texts(
                "title", "關聯帳號", "button", "關聯帳號", "thisSave", "目前存檔", "penumbra", "Penumbra 帳號",
                "notLinked", "未關聯", "linked", "已關聯", "id", "遊戲 ID", "lv", "Lv",
                "infoOff", "將存檔關聯到 Penumbra 帳號，換手機或遺失手機時也能保留進度。點擊後會開啟網頁：登入即可，本視窗會自動更新。",
                "infoOn", "存檔已受保護。在新手機上點擊「關聯帳號」並登入同一個 Penumbra 帳號即可繼續遊戲。",
                "opening", "正在開啟網頁…", "done", "帳號關聯成功！", "switched", "正在切換到已關聯的存檔…",
                "chooseTitle", "你的 Penumbra 帳號已有一個存檔。要保留哪一個？",
                "chooseWarn", "未保留的存檔將被移除，無法再遊玩。",
                "linkedSave", "已關聯的存檔", "deviceSave", "本機存檔", "keep", "保留這個", "confirm", "再次點擊確認", "wins", "勝",
                "already", "此存檔已關聯到另一個 Penumbra 帳號。", "failed", "出錯了，請重試。",
                "loginButton", "關聯帳號",
                "loginInfo", "開始遊戲前先登入 Penumbra 帳號。如果帳號已有存檔，將繼續該存檔；沒有的話，新存檔從一開始就會關聯。點擊後會開啟網頁：登入即可，本視窗會自動更新。",
                "signIn", "登入", "waiting", "正在等待網頁登入…",
                "loginLinked", "已關聯到 %s。關閉視窗後點擊畫面開始遊戲：新存檔從一開始就已關聯。",
                "loginSwitched", "已關聯到 %s。關閉視窗後點擊畫面開始遊戲：將繼續你的存檔。",
                "loginChoose", "本機已有存檔，而 %s 有另一個存檔。關閉視窗後點擊畫面開始遊戲，然後在 設定 → 關聯帳號 中選擇保留哪一個。",
                "loginAlready", "本機存檔已關聯到另一個 Penumbra 帳號。",
                "expired", "連結已過期。請關閉視窗並再次點擊「關聯帳號」。",
                "logout", "登出", "logoutConfirm", "再次點擊登出", "logoutFailed", "登出失敗，請重試。", "logoutNotLinked", "只有已關聯的存檔可以登出：請先關聯，否則存檔會遺失。", "loggedOut", "已登出。在標題畫面點擊「關聯帳號」即可重新登入。");
            t["ja"] = Texts(
                "title", "アカウント連携", "button", "アカウント連携", "thisSave", "このデータ", "penumbra", "Penumbraアカウント",
                "notLinked", "未連携", "linked", "連携済み", "id", "ゲームID", "lv", "Lv",
                "infoOff", "データをPenumbraアカウントに連携すると、機種変更や紛失の時もデータを引き継げます。Webサイトが開くのでログインしてください。この画面は自動で更新されます。",
                "infoOn", "データは保護されています。新しい端末で「アカウント連携」を押し、同じPenumbraアカウントでログインすると続きから遊べます。",
                "opening", "Webサイトを開いています…", "done", "連携しました！", "switched", "連携済みのデータに切り替えています…",
                "chooseTitle", "このPenumbraアカウントには別のデータがあります。どちらを残しますか？",
                "chooseWarn", "残さなかったデータは削除され、遊べなくなります。",
                "linkedSave", "連携済みのデータ", "deviceSave", "この端末のデータ", "keep", "こちらを残す", "confirm", "もう一度押して確定", "wins", "勝",
                "already", "このデータは別のPenumbraアカウントに連携済みです。", "failed", "エラーが発生しました。もう一度お試しください。",
                "loginButton", "アカウント連携",
                "loginInfo", "遊ぶ前にPenumbraアカウントでログインできます。アカウントにデータがあればその続きから、なければ新しいデータが最初から連携されます。Webサイトが開くのでログインしてください。この画面は自動で更新されます。",
                "signIn", "ログイン", "waiting", "Webサイトでのログインを待っています…",
                "loginLinked", "%s に連携しました。画面を閉じてからタップして開始：新しいデータは最初から連携されています。",
                "loginSwitched", "%s に連携しました。画面を閉じてからタップして開始：データの続きから遊べます。",
                "loginChoose", "この端末にはデータがあり、%s には別のデータがあります。画面を閉じてからタップして開始し、設定 → アカウント連携 でどちらを残すか選んでください。",
                "loginAlready", "この端末のデータは別のPenumbraアカウントに連携済みです。",
                "expired", "リンクの有効期限が切れました。画面を閉じて、もう一度「アカウント連携」を押してください。",
                "logout", "ログアウト", "logoutConfirm", "もう一度押してログアウト", "logoutFailed", "ログアウトできませんでした。もう一度お試しください。", "logoutNotLinked", "連携済みのデータのみログアウトできます。先に連携しないとデータが失われます。", "loggedOut", "ログアウトしました。タイトル画面の「アカウント連携」から再びログインできます。");
            return t;
        }

        static string T(string name)
        {
            return RevivalUI.Pick(TextTable, name);
        }

        static void Log(string msg)
        {
            RevivalUI.Log("LinkAccount", msg);
        }

        const int CdLinked = 160490;
        const int CdSwitched = 160491;
        const int CdAlready = 160493;
        const int CdChoose = 160494;

        static readonly Color Ink = new Color(0.33f, 0.17f, 0.07f, 1f);
        static readonly Color Muted = new Color(0.45f, 0.3f, 0.18f, 1f);
        static readonly Color Red = new Color(0.6f, 0.15f, 0.1f, 1f);
        static readonly Color Green = new Color(0.2f, 0.45f, 0.15f, 1f);

        // ------------------------------------------------------------------------------------------------------ state
        const int LogoutArmed = 3;   // _armed: 1 / 2 are the save choice

        static GameObject _layer;      // the window's layer (null: closed)
        static GameObject _body;       // the current content of the frame
        static Transform _frame;
        static string _mode;           // "game" (Settings) | "login" (login screen)
        static Transform _labelPart;   // template parts: a Text, a button
        static Transform _buttonPart;
        static State _state;           // the last state drawn (the poll redraws on change only)
        static int _armed;             // the save choice (1 / 2) whose button was tapped once
        static string _loginUrl;
        static int _ticks;

        sealed class State
        {
            public int Linked;
            public string PenumbraName = "";
            public int UserId;
            public string Nickname = "";
            public int Level;
            public int Pending;
            public PbMsg PendLinked;   // null when the message has none
            public PbMsg PendDevice;
            public int Result;
        }

        static bool LayerOpen()
        {
            return _layer != null;
        }

        // --------------------------------------------------------------------------------------------- Settings button
        /// <summary>The Settings button is the prefab's own BtnAccountLink: UISettingsLayer shows it outside battles, labels it
        /// with ButtonText and opens the window with OpenWindow.</summary>
        public static string ButtonText()
        {
            return T("button");
        }

        public static void OpenWindow()
        {
            try
            {
                Open();
            }
            catch (Exception e)
            {
                Log("open: " + e);
            }
        }

        // PreLink.Logout: refused (1 session, 2 not linked) or no answer (-2)
        public static void OnLogoutResult(int code)
        {
            RevivalUI.Toast(T(code == 2 ? "logoutNotLinked" : "logoutFailed"));
            if (LayerOpen())
            {
                RevivalMsgs.Send(9110);
            }
        }

        // PreLink.Logout: logged out, the game goes back to the title screen
        public static void CloseAll()
        {
            RevivalUI.Toast(T("loggedOut"));
            Close();
            _state = null;
        }

        // ----------------------------------------------------------------------------------------------------- window
        static void Close()
        {
            if (_layer != null)
            {
                UnityEngine.Object.Destroy(_layer);
            }
            _layer = null;
            _body = null;
            _mode = null;
        }

        /// <summary>The window's frame (title, close button), from the Settings prefab; false when the prefab is not available.</summary>
        static bool Frame(string mode)
        {
            Close();
            _state = null;
            _mode = mode;
            GameObject t = RevivalUI.Template(Settings);
            if (t == null)
            {
                return false;
            }
            Transform bg = RevivalUI.Path(t.transform, "Panel/Bg");
            _labelPart = RevivalUI.Path(bg, "SliderMusic/(txt)Label");
            _buttonPart = RevivalUI.Path(bg, "SDK/BtnUserCenter");
            _layer = RevivalUI.Layer("RevivalLinkAccount", 0.6f, null);
            if (_layer == null)
            {
                return false;
            }
            Transform panel = RevivalUI.Clone(RevivalUI.Path(t.transform, "Panel"), _layer.transform, "Panel");
            Transform frame = RevivalUI.Path(panel, "Bg");
            if (frame == null)
            {
                Log("frame: the Settings prefab has no Panel/Bg");
                Close();
                return false;
            }
            // keep the frame, title, close button and divider; everything else goes
            for (int k = frame.childCount - 1; k >= 0; k--)
            {
                Transform c = frame.GetChild(k);
                if (c.name != "(txt)TextTitle" && c.name != "BtnClose")
                {
                    UnityEngine.Object.Destroy(c.gameObject);
                }
            }
            RevivalUI.SetText(frame, "(txt)TextTitle", T("title"));
            RevivalUI.OnClick(RevivalUI.Path(frame, "BtnClose"), Close);
            _frame = frame;
            return true;
        }

        static void Open()
        {
            if (!Frame("game"))
            {
                return;
            }
            Render(null);
            RevivalMsgs.Send(9110);
        }

        // ------------------------------------------------------------------------------------- login screen (before a save)
        // PreLink (LoginLayer's account button) calls these: LoginButtonText labels the button, OpenLogin(url) opens the window
        // once the server gave a link, LoginOpen tells PreLink to keep asking for the result, OnLoginResult(result, username) shows
        // it (-2: the server could not be reached, -1: the link expired).
        public static string LoginButtonText()
        {
            return T("loginButton");
        }

        public static bool LoginOpen()
        {
            return _mode == "login" && LayerOpen();
        }

        public static void OpenLogin(string url)
        {
            try
            {
                if (!Frame("login"))
                {
                    return;
                }
                _loginUrl = url;
                RenderLogin(null, "");
            }
            catch (Exception e)
            {
                Log("open login: " + e);
            }
        }

        public static void OnLoginResult(int result, string username)
        {
            try
            {
                if (result == -2)
                {
                    RevivalUI.Toast(T("failed"));
                    return;
                }
                if (!LoginOpen())
                {
                    return;
                }
                RenderLogin(result, username ?? "");
            }
            catch (Exception e)
            {
                Log("login result: " + e);
            }
        }

        // result: null = nothing asked yet, 0 = waiting for the website, else the outcome
        static void RenderLogin(int? result, string username)
        {
            Transform body = Clear();
            Transform label = _labelPart;
            string name = !string.IsNullOrEmpty(username) ? username : T("penumbra");
            if (result == null)
            {
                RevivalUI.Label(label, body, T("loginInfo"), 0, 60, 820, 200, 26, TextAnchor.MiddleCenter, Ink);
                Button(body, T("signIn"), 0, -150, 320, delegate
                {
                    RevivalUI.Toast(T("opening"));
                    RevivalUI.OpenURL(_loginUrl);
                    RenderLogin(0, "");
                });
                return;
            }
            if (result.Value == 0)
            {
                RevivalUI.Label(label, body, T("loginInfo"), 0, 60, 820, 200, 26, TextAnchor.MiddleCenter, Ink);
                RevivalUI.Label(label, body, T("waiting"), 0, -80, 820, 50, 24, TextAnchor.MiddleCenter, Muted);
                Button(body, T("signIn"), 0, -170, 320, delegate { RevivalUI.OpenURL(_loginUrl); });
                return;
            }
            int r = result.Value;
            string text = T("failed");
            Color color = Red;
            if (r == CdLinked)
            {
                text = T("loginLinked").Replace("%s", name);
                color = Green;
            }
            else if (r == CdSwitched)
            {
                text = T("loginSwitched").Replace("%s", name);
                color = Green;
            }
            else if (r == CdChoose)
            {
                text = T("loginChoose").Replace("%s", name);
                color = Ink;
            }
            else if (r == CdAlready)
            {
                text = T("loginAlready");
            }
            else if (r == -1)
            {
                text = T("expired");
            }
            RevivalUI.Label(label, body, text, 0, 20, 820, 220, 28, TextAnchor.MiddleCenter, color);
            if (r == CdLinked || r == CdSwitched)
            {
                RevivalUI.Toast(T("done"));
            }
        }

        /// <summary>A fresh empty "Body" in the frame (the old one goes).</summary>
        static Transform Clear()
        {
            if (_body != null)
            {
                UnityEngine.Object.Destroy(_body);
            }
            GameObject go = new GameObject("Body", typeof(RectTransform));
            go.transform.SetParent(_frame, false);
            RevivalUI.Stretch(go.transform);
            _body = go;
            return go.transform;
        }

        static Transform Button(Transform parent, string str, float x, float y, float w, Action fn)
        {
            Transform b = RevivalUI.Clone(_buttonPart, parent, "Btn");
            RevivalUI.Place(b, x, y, w, 80f);
            RevivalUI.SetText(b, "(txt)Text", str);
            Transform txt = RevivalUI.Path(b, "(txt)Text");
            if (txt != null)
            {
                RevivalUI.Stretch(txt);
            }
            RevivalUI.OnClick(b, fn);
            return b;
        }

        /// <summary>A player / account name on one line, shrunk to fit its 420-wide box.</summary>
        static Text Name(Transform parent, string str, float x, float y)
        {
            Text t = RevivalUI.Label(_labelPart, parent, str, x, y, 420, 50, 32, TextAnchor.MiddleCenter, Ink);
            t.resizeTextForBestFit = true;
            t.resizeTextMinSize = 16;
            t.resizeTextMaxSize = 32;
            t.verticalOverflow = VerticalWrapMode.Truncate;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            return t;
        }

        static void SaveBox(Transform parent, PbMsg s, float x, string title, int choice)
        {
            Transform label = _labelPart;
            RevivalUI.Label(label, parent, title, x, 112, 400, 50, 26, TextAnchor.MiddleCenter, Muted);
            if (s != null)
            {
                Name(parent, s.Str(2), x, 62);
                RevivalUI.Label(label, parent, T("lv") + " " + s.Int(3) + "  ·  " + s.Int(4) + " " + T("wins") + "  ·  " + s.Str(5), x, 18, 420, 40, 22, TextAnchor.MiddleCenter, Muted);
                RevivalUI.Label(label, parent, T("id") + " " + s.Int(1), x, -18, 420, 40, 22, TextAnchor.MiddleCenter, Muted);
            }
            // removing a save can't be undone: the first tap only arms the button
            Transform b = null;
            b = Button(parent, T("keep"), x, -95, 280, delegate
            {
                if (_armed != choice)
                {
                    _armed = choice;
                    RevivalUI.SetText(b, "(txt)Text", T("confirm"));
                    return;
                }
                _armed = 0;
                RevivalMsgs.Send(9113, new PbWriter().Int(1, choice));
            });
        }

        static void Render(State st)
        {
            if (_frame == null)
            {
                return;
            }
            Transform body = Clear();
            Transform label = _labelPart;
            if (st == null)
            {
                return;
            }
            _armed = 0;
            if (st.Pending == 1)
            {
                RevivalUI.Label(label, body, T("chooseTitle"), 0, 185, 860, 60, 26, TextAnchor.MiddleCenter, Ink);
                SaveBox(body, st.PendLinked, -230, T("linkedSave"), 1);
                SaveBox(body, st.PendDevice, 230, T("deviceSave"), 2);
                RevivalUI.Label(label, body, T("chooseWarn"), 0, -205, 860, 50, 22, TextAnchor.MiddleCenter, Red);
                return;
            }
            bool linked = st.Linked == 1;
            RevivalUI.Label(label, body, T("thisSave"), -230, 165, 400, 50, 26, TextAnchor.MiddleCenter, Muted);
            Name(body, st.Nickname, -230, 112);
            RevivalUI.Label(label, body, T("lv") + " " + st.Level + "  ·  " + T("id") + " " + st.UserId, -230, 62, 420, 40, 22, TextAnchor.MiddleCenter, Muted);
            RevivalUI.Label(label, body, T("penumbra"), 230, 165, 400, 50, 26, TextAnchor.MiddleCenter, Muted);
            string name = linked ? (!string.IsNullOrEmpty(st.PenumbraName) ? st.PenumbraName : T("linked")) : T("notLinked");
            Text nt = Name(body, name, 230, 112);
            nt.color = linked ? Green : new Color(0.7f, 0.35f, 0.1f, 1f);
            RevivalUI.Label(label, body, linked ? T("infoOn") : T("infoOff"), 0, -45, 820, 120, 24, TextAnchor.MiddleCenter, Ink);
            if (!linked)
            {
                Button(body, T("button"), 0, -190, 320, delegate
                {
                    RevivalUI.Toast(T("opening"));
                    RevivalMsgs.Send(9111);
                });
            }
            else
            {
                // Log out (PreLink.Logout): this phone forgets the save and goes back to the title screen. Leaving the save
                // is a big step, so the first tap only arms the button.
                Transform b = null;
                b = Button(body, T("logout"), 0, -190, 320, delegate
                {
                    if (_armed != LogoutArmed)
                    {
                        _armed = LogoutArmed;
                        RevivalUI.SetText(b, "(txt)Text", T("logoutConfirm"));
                        return;
                    }
                    _armed = 0;
                    PreLink.Logout();
                });
            }
        }

        // ------------------------------------------------------------------------------------------------------ server
        static State ParseState(PbMsg m)
        {
            State s = new State();
            s.Linked = m.Int(1);
            s.PenumbraName = m.Str(2);
            s.UserId = m.Int(3);
            s.Nickname = m.Str(4);
            s.Level = m.Int(5);
            s.Pending = m.Int(6);
            s.PendLinked = m.Has(7) ? m.Msg(7) : null;
            s.PendDevice = m.Has(8) ? m.Msg(8) : null;
            s.Result = m.Int(9);
            return s;
        }

        static bool SameState(State a, State b)
        {
            if (a == null || b == null)
            {
                return false;
            }
            return a.Linked == b.Linked && a.PenumbraName == b.PenumbraName && a.Pending == b.Pending && a.Nickname == b.Nickname
                && a.Level == b.Level;
        }

        // response9110: the state (also the answer of the poll)
        static void OnState(int retCode, PbMsg msg)
        {
            if (retCode != 0 || msg == null || _mode == "login")
            {
                return;
            }
            State tb = ParseState(msg);
            if (tb.Result != 0)
            {
                ShowResult(tb.Result);
            }
            if (SameState(_state, tb) && _body != null)
            {
                return;   // the poll: redraw on change only
            }
            _state = tb;
            try
            {
                Render(tb);
            }
            catch (Exception e)
            {
                Log("render: " + e);
            }
        }

        // response9111: the website's address with the one-time token
        static void OnUrl(int retCode, PbMsg msg)
        {
            if (retCode != 0 || msg == null || msg.Str(1) == "")
            {
                RevivalUI.Toast(T("failed"));
                return;
            }
            RevivalUI.OpenURL(msg.Str(1));
        }

        // response9112: the link was finished on the website (push)
        static void OnResult(int retCode, PbMsg msg)
        {
            if (retCode != 0 || msg == null)
            {
                return;
            }
            ShowResult(msg.Int(1));
            if (LayerOpen())
            {
                RevivalMsgs.Send(9110);
            }
        }

        static void ShowResult(int r)
        {
            if (r == CdLinked)
            {
                RevivalUI.Toast(T("done"));
            }
            else if (r == CdSwitched)
            {
                RevivalUI.Toast(T("switched"));
            }
            else if (r == CdAlready)
            {
                RevivalUI.Toast(T("already"));
            }
            else if (r != CdChoose)
            {
                RevivalUI.Toast(T("failed"));
            }
        }

        // response9113: the answer to the save choice
        static void OnChoice(int retCode, PbMsg msg)
        {
            if (retCode != 0 || msg == null)
            {
                return;
            }
            if (msg.Int(1) == 1)
            {
                RevivalUI.Toast(T("done"));
                Close();
            }
            else
            {
                string error = msg.Str(2);
                RevivalUI.Toast(!string.IsNullOrEmpty(error) ? error : T("failed"));
                RevivalMsgs.Send(9110);
            }
        }

        internal static void Init()
        {
            RevivalMsgs.On(9110, OnState);
            RevivalMsgs.On(9111, OnUrl);
            RevivalMsgs.On(9112, OnResult);
            RevivalMsgs.On(9113, OnChoice);
            _ticks = 0;
            RevivalLoop.Every(0.3f, delegate
            {
                // while the window is open, ask for the state every 3 s: the link is finished on the website, usually while the game
                // was in the background (and disconnected), so a push alone could be missed
                _ticks++;
                if (_mode == "game" && LayerOpen() && _ticks % 10 == 0)
                {
                    RevivalMsgs.Send(9110);
                }
            });
            Log("ready");
        }

        internal static void ResetState()
        {
            _state = null;
            _armed = 0;
        }
    }

    // The messages (9110-9113) are registered in LinkAccount.Init (the game's PBNetMgr keeps one callback per id).
    [RevivalModule(Order = 300)]
    sealed class LinkAccountModule : RevivalModule
    {
        public override string Name
        {
            get { return "LinkAccount"; }
        }

        public override void OnInit()
        {
            LinkAccount.Init();
        }

        public override void Reset()
        {
            LinkAccount.ResetState();
        }
    }
}
