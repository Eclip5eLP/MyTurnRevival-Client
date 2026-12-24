// Partly ported: GetChannelId, DoUserCenter -> revival website, ServiceShowService -> Discord (the rest of this Feiyu SDK wrapper is still a stub; the revival runs without the SDK).
namespace Game.SDK
{
	public class SDKFeiyu : SDKInterface
	{
		public SDKState2 sdkState;

		public void SetState(SDKState2 sdkState)
		{
		}

		public SDKState2 GetState()
		{
			return SDKState2.NoInit;
		}

		public void DoStart()
		{
		}

		public void DoInit()
		{
		}

		public void DoLogin()
		{
		}

		public void DoLogout()
		{
		}

		public Product DoPay(int rechargeID, string productId, string productName, int amountExchange, string currency, int currencyNum, int shopID = 0)
		{
			return null;
		}

		public Product DoSubPay(int rechargeID, string productId, string productName, int amountExchange, string currency, int currencyNum)
		{
			return null;
		}

		public void DoExitGame()
		{
		}

		public void DoSwitchAccount()
		{
		}

		public void DoUserCenter(int roleId, string roleName)
		{
			// REVIVAL: the Feiyu account page is gone; open the revival website's account page (as the APK's RevivalWeb.userCenter)
			UnityEngine.Application.OpenURL(RevivalSite() + "account.html");
		}

		// REVIVAL: website from the login reply's appUrl (the server decides), else the live site
		private static string RevivalSite()
		{
			string url = Tools.Singleton<Game.Model.LoginModel>.Ref().appUrl;
			if (string.IsNullOrEmpty(url)) url = "https://myturn.eclip5e.com/";
			return url.EndsWith("/") ? url : url + "/";
		}

		public string GetChannelId()
		{
			// Ported. With the SDK the channel comes from FYCombine.getChannelId (Java); without it the original returns "2000".
			// REVIVAL: the SDK is never used (SysPlatform.IsUsingSDK() is false), so only the non-SDK branch is left.
			return "2000";
		}

		public void GetCountryCode()
		{
		}

		public string GetDataAppId()
		{
			return null;
		}

		public string GetDeviceId()
		{
			return null;
		}

		public string GetPlatfromName()
		{
			return null;
		}

		public void ServiceDoInit()
		{
		}

		public void ServiceShowService(int serverId, int playerId, string playerName, int playerLevel, int vipLevel, string gameVersion, string uuid, bool enterGame)
		{
			// REVIVAL: the Feiyu support page is gone; open the community Discord
			UnityEngine.Application.OpenURL(Revival.Game.RevivalSdk.SupportUrl);
		}

		public void ConfirmMigrationCode(string migrationCode)
		{
		}

		public void GetMigrationCode()
		{
		}

		public void QueryMigrationCode(string migrationCode)
		{
		}

		public void UnbindAccount()
		{
		}

		public void AccountLinkChect()
		{
		}

		public void SetAcountLink(int state)
		{
		}

		public void EventRoleLevel(params object[] param)
		{
		}

		public void EventRoleChat(params object[] param)
		{
		}

		public void FYADReportActivity()
		{
		}

		public void FYADReportUser(string userId, string userName)
		{
		}

		public void FYADReportAccountLogin(string userId)
		{
		}

		public void FYADReportLogin()
		{
		}

		public void FYADReportOpen()
		{
		}

		public void FYADReportEnterGame()
		{
		}

		public void FYGameReportActivity()
		{
		}

		public void FYGameReportUser(string userId, string userName)
		{
		}

		public void FYGameReportAccountLogin(string userId)
		{
		}

		public void FYGameReportLogin()
		{
		}

		public void FYGameReportCreateRole()
		{
		}

		public void FYADReportUpdateRole()
		{
		}

		public void FYGameReportOpen()
		{
		}

		public void FYGameReportStart()
		{
		}

		public void FYGameReportEnterGame()
		{
		}

		public void EventGameActivity()
		{
		}

		public void EventInitSuccess()
		{
		}

		public void EventEnterGame()
		{
		}

		public void EventLogin(string uuid)
		{
		}

		public void EventResourceLoad()
		{
		}

		public void EventPaySucc(string amount)
		{
		}

		public void EventPayFail()
		{
		}
	}
}
