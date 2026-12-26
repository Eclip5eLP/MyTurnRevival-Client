// REVIVAL: link a Penumbra account from the login screen (LoginLayer's account button), before this phone has a save.
//
// There is no game session yet, so the server is asked over HTTP (server/src/usercenter.ts, linkwindow.ts), keyed by the same
// device key loginWeb uses (uuid, else phoneUuid):
//   preLink {uuid, phoneUuid} -> {code, token, url}   url = the website's account page with a one-time token
//   preLinkState {token}      -> {result, username}   0 while waiting, -1 unknown/expired, else a link result (160490...)
// The window itself is Revival.Game.LinkAccount (while the Lua state still runs, its content/lua/LinkAccount.lua): OpenLogin(url)
// shows it, LoginOpen() says whether it is still open, OnLoginResult(result, username) shows the outcome. While it is open the state is asked every 3 s (the player confirms on the
// website, usually with the game in the background). The server decides what the link means: the phone's next login plays the
// linked save, or a new save that is linked from the start; no guest save is made by any of this.
//
// Logout (the Link Account window's "Log out", Revival.Game.LinkAccount -> PreLink.Logout): asks the server to make this
// device forget its Penumbra-linked save (usercenter logout {uuid, phoneUuid, userId, token}: the same device key as loginWeb and
// this login's session), then goes back to the login screen. There, Link Account signs in again (any Penumbra account); a
// start without it begins a new save, as on a new phone. The server refuses a save that is not linked (it would be lost).
// LinkAccount.OnLogoutResult(code) gets the reply when it was not done: 1 refused (session), 2 not linked, -2 no answer.
using System.Collections;
using Game.Controller;
using Game.Manager;
using Game.Model;
using Tools;
using UnityEngine;
using UnityEngine.Networking;

namespace Revival.Game
{
    public static class PreLink
    {
        [System.Serializable]
        private class StartReply
        {
            public int code = 1;
            public string token = "";
            public string url = "";
        }

        [System.Serializable]
        private class StateReply
        {
            public int result = -1;
            public string username = "";
        }

        private static Coroutine _running;
        private static MonoBehaviour _host;

        /// <summary>The login screen's button: opens the window and follows the link until the window is closed.</summary>
        public static void Open(MonoBehaviour host, string uuid, string phoneUuid)
        {
            if (host == null)
            {
                return;
            }
            if (_running != null && _host != null)
            {
                _host.StopCoroutine(_running);
            }
            _host = host;
            _running = host.StartCoroutine(Run(uuid ?? "", phoneUuid ?? ""));
        }

        private static string Base => RevivalConfig.Server + "/usercenter/";

        [System.Serializable]
        private class CodeReply
        {
            public int code = -2;
        }

        private class Runner : MonoBehaviour
        {
        }

        private static Runner _runner;
        private static bool _loggingOut;

        /// <summary>The Link Account window's Log out . Ignored while one is running.</summary>
        public static void Logout()
        {
            if (_loggingOut)
            {
                return;
            }
            if (_runner == null)
            {
                var go = new GameObject("RevivalLogout");
                Object.DontDestroyOnLoad(go);
                _runner = go.AddComponent<Runner>();
            }
            _loggingOut = true;
            _runner.StartCoroutine(RunLogout());
        }

        private static IEnumerator RunLogout()
        {
            LoginModel login = Singleton<LoginModel>.Ref();
            string json = "{\"uuid\":\"" + Escape(login.UUID ?? "") + "\",\"phoneUuid\":\"" + Escape(login.phoneUuid ?? "")
                + "\",\"userId\":" + login.userId + ",\"token\":\"" + Escape(login.loginToken ?? "") + "\"}";
            CodeReply reply = null;
            yield return Post("logout", json, text => reply = Parse<CodeReply>(text));
            _loggingOut = false;
            int code = reply != null ? reply.code : -2;
            if (code != 0)
            {
                LinkAccount.OnLogoutResult(code);
                yield break;
            }
            Debug.Log("[PreLink] logged out");
            LinkAccount.CloseAll();
            login.loginToken = "";
            Singleton<LoginController>.Ref().ReturnToLoginScene();
        }

        private static IEnumerator Run(string uuid, string phoneUuid)
        {
            string startJson = "{\"uuid\":\"" + Escape(uuid) + "\",\"phoneUuid\":\"" + Escape(phoneUuid) + "\"}";
            StartReply start = null;
            yield return Post("preLink", startJson, text => start = Parse<StartReply>(text));
            if (start == null || start.code != 0 || string.IsNullOrEmpty(start.token))
            {
                Result(-2, "");   // the window says "something went wrong"
                _running = null;
                yield break;
            }
            if (Debug.isDebugBuild)
            {
                Debug.Log("[PreLink] " + start.url);   // development builds only (tests confirm the token without the website)
            }
            OpenWindow(start.url);
            float next = 0f;
            while (LoginOpen())
            {
                if (Time.realtimeSinceStartup >= next)
                {
                    next = Time.realtimeSinceStartup + 3f;
                    StateReply st = null;
                    yield return Post("preLinkState", "{\"token\":\"" + Escape(start.token) + "\"}", text => st = Parse<StateReply>(text));
                    if (st != null && st.result != 0 && LoginOpen())
                    {
                        Result(st.result, st.username ?? "");
                        break;   // a result (or an expired token) ends this link; the window stays to show it
                    }
                }
                yield return null;
            }
            _running = null;
        }

        private static IEnumerator Post(string name, string json, System.Action<string> done)
        {
            var form = new WWWForm();
            form.AddField("data", json);   // as the game's own usercenter requests (HttpMgr)
            using (UnityWebRequest req = UnityWebRequest.Post(Base + name, form))
            {
                req.timeout = 10;
                yield return req.SendWebRequest();
                if (req.result == UnityWebRequest.Result.Success)
                {
                    done(req.downloadHandler.text);
                }
                else
                {
                    Debug.LogWarning("[PreLink] " + name + ": " + req.error);
                }
            }
        }

        private static T Parse<T>(string text) where T : class
        {
            try
            {
                return JsonUtility.FromJson<T>(text);
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[PreLink] reply: " + e.Message);
                return null;
            }
        }

        private static bool LoginOpen()
        {
            return LinkAccount.LoginOpen();
        }

        private static void OpenWindow(string url)
        {
            LinkAccount.OpenLogin(url);
        }

        private static void Result(int result, string username)
        {
            LinkAccount.OnLoginResult(result, username);
        }

        private static string Escape(string s)
        {
            return s.Replace("\\", "\\\\").Replace("\"", "\\\"");
        }
    }
}
