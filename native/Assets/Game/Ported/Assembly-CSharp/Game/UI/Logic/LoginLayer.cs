// Ported from the 2.1 arm64 build (Game.UI.Logic.LoginLayer incl. <>c, <AutoLogin>d__29, <WaitReEnterBattle>d__46,
// <StartLogin>b__34_0). All methods of this class ported.
// Not ported: the 2.1 build also has UserAgeIcon, SetUserAgeIcon and OnClickShowUserAge (age rating icon); the ripped
// assembly and login prefab this stub comes from do not have them, so OnEnter does not call SetUserAgeIcon.
// Revival: CheckName -> true (docs/CLIENT_PATCHES.md); SdkEnterGame's SDK/analytics calls only run with the SDK on.
// The account button (hidden in 2.1) is the Penumbra link before login (ShowAccountLoginIcon, OnClickAccounLinkLogin).
using System;
using System.Collections;
using System.Collections.Generic;
using Game.Config;
using Game.Controller;
using Game.Manager;
using Game.Manager.Net;
using Game.Model;
using Game.SDK;
using Game.UI.UIMgr;
using TMPro;
using Tools;
using UnityEngine;
using UnityEngine.UI;

namespace Game.UI.Logic
{
	public class LoginLayer : BaseLayer
	{
		public InputField UserNameField;

		public GameObject BtnStart;

		public GameObject TextUserName;

		public Text TextVer;

		public Image ImageBg;

		public Image ImageAccountBg;

		public Text TextAccountLogin;

		public TextMeshProUGUI TextStartGame;

		private int BtnAccountClicks;

		private static bool _accountButtonReported;

		public Dropdown ServerListUI;

		private bool IsClickStartGameBtn;

		private bool IsReplaceScene;

		private bool _enterGame;

		private LoginModel _loginModel;

		private float _lastClickTime;

		private float _clickInterval = 5f;

		private int _serverId;

		private void Awake()
		{
			TextStartGame.text = LanguageMgr.LanguageUI("UI_Login_LoginLayer_Prefab_3");
		}

		private void FillServerListUI()
		{
			if (_loginModel.ServerInfos == null)
			{
				return;
			}
			string savedName = PlayerPrefs.GetString("ServerName", "内网");
			List<string> options = new List<string>();
			int selected = -1;
			for (int i = 0; i < _loginModel.ServerInfos.Count; i++)
			{
				if (savedName.Equals(_loginModel.ServerInfos[i].name))
				{
					selected = i;
				}
				options.Add(_loginModel.ServerInfos[i].name);
			}
			if (ServerListUI != null)
			{
				ServerListUI.ClearOptions();
				ServerListUI.AddOptions(options);
				if (selected != -1)
				{
					ServerListUI.value = selected;
				}
				OnSelectServer();
				ServerListUI.enabled = true;
			}
		}

		public void OnSelectServer()
		{
			if (ServerListUI == null)
			{
				return;
			}
			string text = ServerListUI.captionText.text;
			LoginModel.ServerInfo serverInfo = _loginModel.FindServerInfo(text);
			if (serverInfo != null)
			{
				_serverId = serverInfo.serverId;
				PlayerPrefs.SetString("ServerName", text);
				PlayerPrefs.SetInt("ServerID", _serverId);
			}
		}

		public override void OnEnter(Intent intent)
		{
			base.OnEnter(intent);
			ShowAccountLoginIcon();
			if (SysPlatform.IsUsingSDK())
			{
				TextUserName.SetActive(false);
			}
			else
			{
				UserNameField.text = PlayerPrefs.GetString("UserName", "");
			}
			Sprite sprite = AssetBundleManager.Instance.LoadAsset<Sprite>(LoadConfigMgr.GetResourceCode("UI_Lobby_SignIn_BG"));
			if (sprite != null)
			{
				ImageBg.sprite = sprite;
			}
			_enterGame = false;
			// PORT?: the 2.1 build calls SetUserAgeIcon() here (UserAgeIcon.SetActive(false)); not in this stub/prefab.
		}

		public override void OnRegisterEvent()
		{
			base.OnRegisterEvent();
			UITools.ReceiveMessage(LoginController.ProtRsp1002, OnRsp1002);
			UITools.ReceiveMessage("SDK_Event_Logout", OnSDKLogoutEvent);
		}

		private void OnDestory()
		{
		}

		private void Start()
		{
			_loginModel = Singleton<LoginModel>.Ref();
			if (ServerListUI != null)
			{
				ServerListUI.enabled = false;
			}
			FillServerListUI();
			StartCoroutine(AutoLogin());
			if (SysPlatform.IsUsingSDK() || !SysPlatform.IsDebug())
			{
				UserNameField.gameObject.SetActive(false);
				ServerListUI.gameObject.SetActive(false);
				TextUserName.SetActive(false);
			}
			if (Singleton<LoginModel>.Ref().IsWhitelist() || SysPlatform.IsDebug())
			{
				UserNameField.gameObject.SetActive(true);
				ServerListUI.gameObject.SetActive(true);
				TextUserName.SetActive(true);
			}
			ShowVersion();
		}

		private void Update()
		{
			if (Input.GetKeyDown(KeyCode.KeypadEnter) || Input.GetKeyDown(KeyCode.Return))
			{
				IsClickStartGameBtn = false;
				OnClickStart();
			}
		}

		private void ShowAccountLoginIcon()
		{
			// REVIVAL: the original hides this button (the global client's Google sign-in). It is the Penumbra link before
			// login now (Revival.Game.PreLink): labelled by Lua (LinkAccount.LoginButtonText) and shown only when that
			// exists, with the User center's icon instead of the Google one.
			GameObject button = ImageAccountBg.transform.parent.gameObject;
			LuaInterface.LuaFunction label = LuaManager.HasLua ? LuaManager.Instance.GetFunctionQuiet("LinkAccount.LoginButtonText") : null;
			string text = null;
			string why = label != null ? "no label" : "no Lua: " + (LuaManager.StartError ?? (LuaManager.HasLua ? "module missing" : "not started"));
			if (label != null)
			{
				try
				{
					text = label.Invoke<string>();
				}
				catch (Exception e)
				{
					Debug.LogWarning("LinkAccount.LoginButtonText: " + e.Message);
					why = e.Message;
				}
			}
			if (string.IsNullOrEmpty(text))
			{
				button.SetActive(false);
				// one player never had the button (2026-12-27): the server's log gets the reason (step 902), and it is tried again
				if (!_accountButtonReported)
				{
					_accountButtonReported = true;
					LoginController.LoginLog(902, "account button: " + (why.Length > 1200 ? why.Substring(0, 1200) : why));
				}
				Invoke("ShowAccountLoginIcon", 2f);
				return;
			}
			button.SetActive(true);
			foreach (LanguageTextTools languageText in TextAccountLogin.GetComponents<LanguageTextTools>())
			{
				UnityEngine.Object.Destroy(languageText);
			}
			TextAccountLogin.text = text;
			Transform userCenterIcon = base.transform.Find("UICanvas/BtnUserCenter/Icon");
			Image icon = (userCenterIcon != null) ? userCenterIcon.GetComponent<Image>() : null;
			if (icon != null)
			{
				ImageAccountBg.sprite = icon.sprite;
			}
		}

		private void ShowVersion()
		{
			TextVer.text = CreateVersionInfo();
		}

		private string CreateVersionInfo()
		{
			Cfg_GlobalConfig_JsonData globalConfig = LoadConfigMgr.GetGlobalConfig("version");
			// REVIVAL: "v<content version>" (the live APK patches this format to "v{1}"). Original:
			// string.Format("{0} {1} ({2})  {3}", (SysPlatform.OSEnum)SysPlatform.GetOs(), globalConfig.value, AppInfo.SvnVersion, AppInfo.BuildDatae)
			return string.Format("v{1}", (SysPlatform.OSEnum)SysPlatform.GetOs(), globalConfig.value, AppInfo.SvnVersion, AppInfo.BuildDatae);
		}

		private IEnumerator AutoLogin()
		{
			yield return new WaitForSeconds(0.05f);
			if (SDKManager.AUTO_LOGIN)
			{
				SDKManager.AUTO_LOGIN = false;
				IsClickStartGameBtn = false;
				OnClickStart();
			}
			yield return null;
		}

		public void OnClickNotify()
		{
			Singleton<NoticeController>.Ref().ShowNoticeLayer();
		}

		public void OnClickUserCenter()
		{
			Singleton<PlayerController>.Ref().ShowUserCenter();
		}

		public void OnClickCustomer()
		{
			Singleton<PlayerController>.Ref().ShowCustomer(false);
		}

		public void OnClickStart()
		{
			ClickInterval();
			if (IsClickStartGameBtn)
			{
				return;
			}
			LoginController.LoginLog(502, "");
			Debug.LogWarning("IsUsingSDK::=" + !SysPlatform.IsUsingSDK());
			if (SysPlatform.IsUsingSDK())
			{
				SDKState2 state = SDKManager.GetInstance().GetState();
				Debug.LogWarning("SDKState::=" + state);
				if (!SysPlatform.isLogin())
				{
					SDKManager.GetInstance().DoStart();
					return;
				}
			}
			else
			{
				// REVIVAL: a guest login without an SDK. The name field is a developer account field shown only to
				// whitelisted/debug builds; when it is hidden there is nothing to check (the server identifies the guest by
				// loginWeb's phoneUuid). The original checked it always, so an empty hidden field refused every login.
				if (UserNameField.gameObject.activeInHierarchy && !CheckName(UserNameField.text))
				{
					ToastManage.MakeUIText(LanguageMgr.LanguageUI("profile_11"));
					return;
				}
				PlayerPrefs.SetString("UserName", UserNameField.text);
				Singleton<SDKData>.Ref().Uuid = UserNameField.text;
			}
			IsClickStartGameBtn = true;
			IsReplaceScene = true;
			StartLogin();
		}

		private void StartLogin()
		{
			Singleton<LoginModel>.Ref().randomName = CreateRandomName();
			Singleton<LoginController>.Ref().StartLogin(this, _serverId, delegate(ClientSocket.EStatus status)
			{
				if (status == ClientSocket.EStatus.CONN_ERR)
				{
					LoginController.ShowConnectToastCount = 0;
				}
				IsClickStartGameBtn = false;
			});
		}

		private string CreateRandomName()
		{
			return (Singleton<CfgMgr>.Ref().GetFile("Cfg_NameRandom_Json.json") as Cfg_NameRandom_JsonReader).CreateRandomName();
		}

		public void OnClickAccount()
		{
		}

		public void OnClickAccounLinkLogin()
		{
			// REVIVAL: link a Penumbra account before playing (Revival.Game.PreLink); the original's body is empty here.
			// The device key is the one loginWeb will send: the name field (uuid; empty unless a developer typed one), else
			// the device id.
			Revival.Game.PreLink.Open(this, UserNameField.text, Singleton<LoginModel>.Ref().phoneUuid);
		}

		[EventMethod("SDK_Event_AccountLinkCallBack")]
		private void OnAccountLinkCallback(params object[] param)
		{
			if (param == null || param.Length < 2)
			{
				return;
			}
			string result = param[0] as string;
			// PORT?: the original bounds-checks param[1] here but never reads it (dead "as string" load).
			_ = param[1];
			if ("Success".Equals(result))
			{
				_enterGame = true;
				SDKManager.GetInstance().DoLogin();
			}
			else if ("Fail".Equals(result))
			{
				UITools.ShowConfirm(LanguageMgr.LanguageUI("UI_SDK_40"), null, null, null, "");
			}
		}

		[EventMethod("SDK_Event_AccountLinkCheck")]
		private void OnAccountLinkCallbackEvent(params object[] param)
		{
			if (param != null && param.Length >= 2)
			{
				string result = param[0] as string;
				string state = param[1] as string;
				if ("Success".Equals(result))
				{
					string msg = LanguageMgr.LanguageUI("0".Equals(state) ? "UI_SDK_41" : "UI_SDK_42");
					UITools.ShowAlert(msg, delegate
					{
						SDKManager.GetInstance().SetAcountLink(1);
					}, LoadConfigMgr.GetResourceCode("UI_Common_SigninGoogle"));
				}
			}
		}

		[EventMethod("SDK_Event_LoginSuccess")]
		private void OnLoginSuccessEvent(params object[] param)
		{
			if (_enterGame)
			{
				IsClickStartGameBtn = false;
				OnClickStart();
			}
		}

		private void OnSDKLogoutEvent(params object[] param)
		{
			SDKManager.GetInstance().DoStart();
		}

		private void OnRsp1002(params object[] param)
		{
			Debug.LogWarning(string.Format("OnRsp1002 IsReplaceScene:{0}", IsReplaceScene));
			if (IsReplaceScene)
			{
				IsReplaceScene = false;
				ReplaceScene((bool)param[0]);
			}
		}

		private bool CheckName(string name)
		{
			return true;   // REVIVAL: guests log in without a name (the server identifies them by phoneUuid). Original:
			// return new System.Text.RegularExpressions.Regex("^[A-Za-z0-9]+$").IsMatch(name);
		}

		private void ReplaceScene(bool haveBattle = false)
		{
			Singleton<LoginController>.Ref().LoginStep(LoginModel.LoginStep.HomeScene);
			SdkEnterGame();
			if (haveBattle)
			{
				return;
			}
			if (Singleton<TutorialModel>.Ref().IsTutorialLevel())
			{
				Singleton<TutorialController>.Ref().RequestTutorialLevel();
				return;
			}
			Action enterHome = delegate
			{
				GameSceneManager.Instance.EnterHomeScene(true);
			};
			if (Singleton<PlayerModel>.Ref().BaseInfo.isNewbie)
			{
				Singleton<TutorialController>.Ref().TriggerTutorial(TutorialController.TutorialType.ForceChangeName, new object[1] { enterHome });
			}
			else
			{
				enterHome?.Invoke();
			}
		}

		private void SdkEnterGame()
		{
			// REVIVAL: SDK event + Adjust/TrackingIO analytics; the original always ran these.
			if (SysPlatform.IsUsingSDK())
			{
				SDKManager.GetInstance().EventEnterGame();
				AdjustSdkManager.TrackEventLogin();
				TrackingIOSDKManager.Login(Singleton<SDKData>.Ref().Uuid);
			}
		}

		private IEnumerator WaitReEnterBattle()
		{
			yield return new WaitForSeconds(7f);
			GameSceneManager.Instance.EnterHomeScene(true);
		}

		private void OnProtRsp1111(object[] param)
		{
			StopCoroutine("WaitReEnterBattle");
		}

		private bool ClickInterval()
		{
			if (!SysPlatform.IsUsingSDK() || SysPlatform.isLogin())
			{
				if (_lastClickTime > 0f && Time.time - _lastClickTime < _clickInterval)
				{
					Debug.LogWarning("click too fast....");
					return true;
				}
				_lastClickTime = Time.time;
				IsClickStartGameBtn = false;
				return false;
			}
			Debug.LogFormat("ClickInterval sdk IsUsingSDK:{0}, isLogin :{1}", SysPlatform.IsUsingSDK(), SysPlatform.isLogin());
			return false;
		}
	}
}
