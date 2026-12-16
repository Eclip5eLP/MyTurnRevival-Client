// Ported from the 2.1 arm64 build (Game.Model.LoginModel incl. <>c__DisplayClass47_0/48_0).
// All methods ported. Revival: the game-server ip from loginWeb goes through RevivalConfig.MapGameHost (ParseLoginWeb).
using System.Collections.Generic;
using Game.Controller;
using Game.Manager;
using Game.Manager.Net;
using Game.SDK;
using MojoUnity;
using Tools;
using UnityEngine;

namespace Game.Model
{
	public class LoginModel
	{
		public enum ReconnectStatus
		{
			RECON_OK = 0,
			RECON_FAIL = 1,
			RECON_TIMEOUT = 2
		}

		public enum ServerStatus
		{
			UnNormal = -1,
			Freeze = -2,
			Normal = 1,
			StopService = 20,
			ForcedUpdate = 30,
			UpdatePrompt = 40
		}

		public class ServerInfo
		{
			public int serverId;

			public string name;

			public int status;

			public string svrOpenDate;
		}

		public enum LoginStep
		{
			Logo = 1000,
			InitConfig = 2000,
			PrivacyPolicy = 2100,
			InitSDK = 3000,
			ServerList = 4000,
			ServerListError = 4001,
			DownloadObb = 4100,
			LoginScene = 5000,
			LoginSDK = 6000,
			LoginLoginServer = 7000,
			LoginLoginServerError = 7001,
			Upgrade = 7100,
			HotUpdate = 7200,
			LoginServerErrorCodeStopService = 8100,
			LoginServerErrorCodeFreeze = 8200,
			TcpConnect = 9000,
			TcpConnectError = 9100,
			TcpConnectTimeout = 9200,
			TcpConnectOk = 9300,
			LoginProtocol = 10000,
			LoginProtocolRecv = 10100,
			HomeScene = 11000
		}

		private const string jsonBegin = "{";

		private const string jsonEnd = "}";

		public int Waitbattle;

		public string randomName = "";

		public bool IsAccountError;

		public string ServerVersion;

		public List<ServerInfo> ServerInfos;

		public int gameid;

		public string version = "";

		public string channel = "2000";

		public string phoneUuid = "";

		public string language = "";

		public string UUID = "";

		public string deviceModel = "";

		public string deviceName = "";

		public string deviceSysName = "";

		public string sdkDeviceId = "";

		public int serverID;

		public string serverName = "";

		public int iswhitelist;

		public int hideweb;

		public int debugInfo;

		public string notifyt = "";

		public string notifyc = "";

		public string resVersion = "";

		public string resUrl = "";

		public string obbUrl = "";

		public string payNotifyUrl = "";

		public string ip = "";

		public string localIp = "";

		public int port;

		public int userId;

		public int loginTime;

		public string loginToken = "";

		public int code;

		public string desct = "";

		public string descc = "";

		public string appUrl = "";

		public string maintainUrl = "";

		public string maintainImgUrl = "";

		public LoginModel()
		{
			ServerInfos = new List<ServerInfo>();
			version = AppInfo.BundleVersion + "_" + AppInfo.SvnVersion;
			phoneUuid = ExternalAPI.GetDeviceID();
			language = Singleton<LanguageMgr>.Ref().GetLanguage().ToString();
			deviceModel = SystemInfo.deviceModel;
			deviceName = SystemInfo.deviceName;
			deviceSysName = SystemInfo.operatingSystem;
			channel = "ch_" + SDKManager.GetInstance().GetChannelId(); // SDK (called unconditionally by the original)
		}

		public void AddServerInfo(ServerInfo serverInfo)
		{
			ServerInfos.Add(serverInfo);
		}

		public void Clear()
		{
		}

		public ServerInfo FindServerInfo(string name)
		{
			return ServerInfos.Find((ServerInfo s) => string.Equals(name, s.name));
		}

		public ServerInfo FindServer(int serverId)
		{
			return ServerInfos.Find((ServerInfo s) => s.serverId == serverId);
		}

		public static string CreateLogReq(int step, string info = "")
		{
			return new CreateJson().Begin().Join("phoneUuid", ExternalAPI.GetDeviceID()).Join("step", step)
				.Join("info", info)
				.End()
				.ToString();
		}

		public string CreateGetSrvListReq()
		{
			return new CreateJson().Begin().Join("gameid", gameid).Join("version", version)
				.Join("channel", channel)
				.Join("phoneUuid", phoneUuid)
				.Join("language", language)
				.End()
				.ToString();
		}

		public string CreateLoginWebReq(int svrId)
		{
			UUID = Singleton<SDKData>.Ref().Uuid;
			CreateJson json = new CreateJson().Begin().Join("gameid", gameid).Join("version", version)
				.Join("channel", channel)
				.Join("phoneUuid", phoneUuid)
				.Join("language", language)
				.Join("svrId", svrId)
				.Join("uuid", UUID)
				.Join("deviceModel", deviceModel)
				.Join("deviceName", deviceName)
				.Join("deviceSysName", deviceSysName)
				.Join("serverResVersion", Singleton<LoginModel>.Ref().resVersion)
				.Join("resVersion", PlayerPrefs.GetString("ResVersion", ""))
				.Join("cfgResVersion", LoadConfigMgr.GetGlobalConfig("version").value)
				.Join("token", Singleton<SDKData>.Ref().Token)
				.Join("extra", Singleton<SDKData>.Ref().Extra);
			if (debugInfo == 1)
			{
				json = json.Join("debugInfo", CheckDownloadMgr.DownloadDebugInfo());
			}
			string req = json.End().ToString();
			Debug.LogWarning(req);
			return req;
		}

		public string CreateCdKeyRequest(string cdKeyCode)
		{
			return new CreateJson().Begin().Join("userId", Singleton<LoginModel>.Ref().userId).Join("cdKeyCode", cdKeyCode)
				.End()
				.ToString();
		}

		public int ParseCdKeyResult(string data)
		{
			JsonValue json = Json.Parse(data);
			if (json != null)
			{
				return json.AsObjectGetInt("code");
			}
			return -1;
		}

		public void ParseServerList(string data)
		{
			ServerInfos.Clear();
			JsonValue json = Json.Parse(data);
			if (json == null)
			{
				return;
			}
			foreach (JsonValue item in json.AsObjectGetArray("svrlist"))
			{
				ServerInfo serverInfo = new ServerInfo();
				serverInfo.serverId = item.AsObjectGetInt("serverId");
				serverInfo.name = item.AsObjectGetString("name");
				serverInfo.status = item.AsObjectGetInt("status");
				serverInfo.svrOpenDate = item.AsObjectGetString("svrOpenDate");
				AddServerInfo(serverInfo);
			}
			iswhitelist = json.AsObjectGetInt("iswhitelist");
			hideweb = json.AsObjectGetInt("hideweb");
			if (json.AsObjectGet("debugInfo") != null)
			{
				debugInfo = json.AsObjectGetInt("debugInfo");
			}
			if (json.AsObjectGet("obbUrl") != null)
			{
				obbUrl = json.AsObjectGetString("obbUrl");
			}
			if (json.AsObjectGet("isLog") != null)
			{
				Constant.IsLog = json.AsObjectGetInt("isLog") == 1;
			}
		}

		public void ParseLoginWeb(string data)
		{
			JsonValue json = Json.Parse(data);
			if (json == null)
			{
				return;
			}
			ip = json.AsObjectGet("ip") != null ? json.AsObjectGetString("ip") : string.Empty;
			port = json.AsObjectGet("port") != null ? json.AsObjectGetInt("port") : 0;
			userId = json.AsObjectGet("userId") != null ? json.AsObjectGetInt("userId") : 0;
			loginTime = json.AsObjectGet("loginTime") != null ? json.AsObjectGetInt("loginTime") : 0;
			loginToken = json.AsObjectGet("loginToken") != null ? json.AsObjectGetString("loginToken") : string.Empty;
			code = json.AsObjectGet("code") != null ? json.AsObjectGetInt("code") : 0;
			desct = json.AsObjectGet("desct") != null ? json.AsObjectGetString("desct") : string.Empty;
			descc = json.AsObjectGet("descc") != null ? json.AsObjectGetString("descc") : string.Empty;
			appUrl = json.AsObjectGet("appUrl") != null ? json.AsObjectGetString("appUrl") : string.Empty;
			resVersion = json.AsObjectGet("resVersion") != null ? json.AsObjectGetString("resVersion") : string.Empty;
			resUrl = json.AsObjectGet("resUrl") != null ? json.AsObjectGetString("resUrl") : string.Empty;
			// REVIVAL: the server's resUrl / resVersion describe the APK clients' CDN; the native client's content is on its
			// own CDN (the shell's, per platform), whose version the shell read at start (null when unreachable: no update).
			resUrl = Revival.Game.Entry.ContentUrl ?? resUrl;
			resVersion = Revival.Game.Entry.ServerContentVersion ?? string.Empty;
			// REVIVAL: the current event / season dates (the rotation needs no content update)
			Revival.Game.LiveSchedule.Apply(json.AsObjectGet("schedule") != null ? json.AsObjectGetString("schedule") : null);
			if (json.AsObjectGet("payNotifyUrl") != null)
			{
				payNotifyUrl = json.AsObjectGetString("payNotifyUrl");
			}
			if (json.AsObjectGet("serverID") != null)
			{
				serverID = json.AsObjectGetInt("serverID");
			}
			if (json.AsObjectGet("serverName") != null)
			{
				serverName = json.AsObjectGetString("serverName");
			}
			if (json.AsObjectGet("localIp") != null)
			{
				localIp = json.AsObjectGetString("localIp");
			}
			if (json.AsObjectGet("maintainUrl") != null)
			{
				maintainUrl = json.AsObjectGetString("maintainUrl");
			}
			if (json.AsObjectGet("maintainImgUrl") != null)
			{
				maintainImgUrl = json.AsObjectGetString("maintainImgUrl");
			}
			if (!string.IsNullOrEmpty(ip))
			{
				// REVIVAL: the usercenter hands out the game host for the APK: 10.0.2.2 (local development, the emulator's view of
				// the host) or 127.0.0.1 (production: the in-app WebSocket relay); RevivalConfig.MapGameHost maps it (and starts
				// the relay, RevivalNet, for 127.0.0.1).
				// a regional node (server-rs cluster) hands its own WebSocket URL for the relay; none: the central server's
				Revival.Game.RevivalConfig.GameWsOverride = json.AsObjectGet("wsUrl") != null ? json.AsObjectGetString("wsUrl") : null;
				int gamePort = port;
				string gameHost = Revival.Game.RevivalConfig.MapGameHost(ip, ref gamePort);
				Singleton<LoginController>.Ref().SetServerInfo(gameHost, gamePort);
			}
		}

		public bool IsWhitelist()
		{
			return iswhitelist == 1;
		}
	}
}
