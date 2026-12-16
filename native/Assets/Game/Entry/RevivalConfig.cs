// Revival settings that the original client had as string literals (login host, ...), so ported code asks here instead.
// Server: command line "-gameServer http://host:port" > <hot dir>/server.txt (written by NativeBuild from -gameServer,
// else config.json in the repo root: server.nativeUrl/androidNativeUrl) > DefaultServer below (same local test server).
using System;
using System.IO;

namespace Revival.Game
{
    public static class RevivalConfig
    {
        public const string DefaultServer = "http://127.0.0.1:10819";

        static string _server;

        /// <summary>Usercenter base URL without trailing slash, e.g. "http://127.0.0.1:10819" or "https://myturn.eclip5e.com".
        /// Stands for Constant.LOGIN_URL_PREFIX ("http://" + AppInfo.loginUrl + ":10819") of the original client.</summary>
        public static string Server
        {
            get
            {
                if (_server != null) return _server;
                string s = Arg("-gameServer");
                if (s == null && Entry.HotDir != null)
                {
                    string f = Path.Combine(Entry.HotDir, "server.txt");
                    if (File.Exists(f)) s = File.ReadAllText(f).Trim();
                }
                _server = (string.IsNullOrEmpty(s) ? DefaultServer : s).TrimEnd('/');
                return _server;
            }
        }

        /// <summary>Host part of <see cref="Server"/>.</summary>
        public static string ServerHost => new Uri(Server).Host;

        /// <summary>The WebSocket URL of the regional node loginWeb sent this client to (its optional "wsUrl"); empty: the central
        /// server's own, derived from <see cref="Server"/>.</summary>
        public static string GameWsOverride;

        /// <summary>The game server address loginWeb hands out:
        ///   127.0.0.1 / localhost: production (no public game port): the relay inside the app (RevivalNet, as the live APK's
        ///     RevivalNet.java) carries the game socket to <see cref="GameWebSocketUrl"/>; the game connects to the relay;
        ///   10.0.2.2 (local development: the address the Android emulator sees) or empty: the usercenter's own host, plain TCP;
        ///   anything else: as given.</summary>
        public static string MapGameHost(string ip, ref int port)
        {
            if (ip == "127.0.0.1" || ip == "localhost")
            {
                port = RevivalNet.Ensure(GameWebSocketUrl);   // the relay's own port (any free one)
                return "127.0.0.1";
            }
            if (string.IsNullOrEmpty(ip) || ip == "10.0.2.2") return ServerHost;
            return ip;
        }

        /// <summary>The game socket as a WebSocket: -gameWs, else from <see cref="Server"/>: https://host -> wss://host/ws
        /// (production, through Cloudflare); http://host:port -> ws://host:10822/ws (a local server's WebSocket listener,
        /// MT_WS_PORT's default).</summary>
        public static string GameWebSocketUrl
        {
            get
            {
                string a = Arg("-gameWs");
                if (!string.IsNullOrEmpty(a)) return a;
                if (!string.IsNullOrEmpty(GameWsOverride)) return GameWsOverride;
                var u = new Uri(Server);
                return u.Scheme == "https" ? "wss://" + u.Host + (u.IsDefaultPort ? "" : ":" + u.Port) + "/ws"
                                           : "ws://" + u.Host + ":10822/ws";
            }
        }

        static string Arg(string name)
        {
            var a = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(a, name);
            return i >= 0 && i + 1 < a.Length && !a[i + 1].StartsWith("-") ? a[i + 1] : null;
        }
    }
}
