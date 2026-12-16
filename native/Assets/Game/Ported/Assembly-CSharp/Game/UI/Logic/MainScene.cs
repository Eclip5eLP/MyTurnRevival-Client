// Ported from the 2.1 arm64 build (Game.UI.Logic.MainScene incl. <LoadAssetBundleFInish>b__15_0, <InvokeCancel>b__18_0).
// All methods ported. Revival: SDK init (Feiyu DoStart, Bugly, Adjust, TianTi, AppsFlyer, TrackingIO) is skipped;
// InitCrashReport is skipped (Unity's CrashReporting module is not in the project). FMOD calls stay (no-ops elsewhere).
using System;
using Game.Controller;
using Game.Manager;
using Game.Manager.Net;
using Game.Model;
using Game.Model.PVP;
using Game.UI.UIMgr;
using Tool;
using Tools;
using UnityEngine;

namespace Game.UI.Logic
{
	public class MainScene : BaseScene
	{
		private bool GetSererlistSuccess;

		public override void Awake()
		{
			base.Awake();
			Debug.Log(AppInfo.loginUrl);
			InitManagerTools();
			InitConfigInfo();
		}

		private void Start()
		{
			ClearAppData();
			InitAssetBundleManager();
		}

		private void InitManagerTools()
		{
			UnityEngine.Object.DontDestroyOnLoad(base.gameObject);
			base.gameObject.AddComponent<DoOnMainThread>();
			InitAllGameSingleton();
			InitCrashReport();
			LoginController.LoginLog(101, "");
		}

		private void InitConfigInfo()
		{
			Screen.sleepTimeout = SleepTimeout.NeverSleep;
		}

		private void InitCrashReport()
		{
			// REVIVAL: the original set Unity Cloud crash report metadata:
			//   CrashReportHandler.SetUserMetadata("version", AppInfo.BundleVersion + "_" + AppInfo.SvnVersion);
			// The CrashReporting module is not part of this project and nothing collects those reports.
		}

		private void InitFY()
		{
			// REVIVAL: Feiyu SDK start (SDKManager.GetInstance().DoStart()) skipped; the SDK is off.
		}

		private void InitBugly()
		{
			// REVIVAL: Bugly skipped (docs/CLIENT_PATCHES.md "MainScene.InitBugly -> return"). The original:
			//   BuglyAgent.ConfigDebugMode(false); BuglyAgent.InitWithAppId("7c6f800747"); BuglyAgent.EnableExceptionHandler();
		}

		private void InitAdjust()
		{
			// REVIVAL: AdjustSdkManager.InitAdjust() skipped.
		}

		private void InitTianTi()
		{
			// REVIVAL: TianTiSDKManager.Init() skipped.
		}

		private void InitAppsFlyer()
		{
			// REVIVAL: SDKAppsFlyer.Init() skipped.
		}

		private void InitTrackingIOSDK()
		{
			// REVIVAL: TrackingIOSDKManager.Init() skipped.
		}

		private void InitSDK()
		{
			Singleton<LoginController>.Ref().LoginStep(LoginModel.LoginStep.InitSDK);
			// The original inlines these; each one is a REVIVAL no-op now.
			InitFY();
			InitBugly();
			InitAdjust();
			InitTianTi();
			InitAppsFlyer();
			InitTrackingIOSDK();
		}

		private void ClearAppData()
		{
			Singleton<AssetBundleModel>.Ref();
			CheckDownloadMgr.CheckAndClearAppVersion();
		}

		private void InitAssetBundleManager()
		{
			AssetBundleManager.Create();
			AssetBundleManager.Instance.LoadMainManifestAsync(LoadBaseAssetBundle);
		}

		private void LoadBaseAssetBundle()
		{
			AssetBundleManager.Instance.LoadAssetBundle(new string[7] { "assets/hotres/cfg.bundle", "assets/hotres/shaders.bundle", "assets/hotres/ui/ui_maincommon.bundle", "assets/hotres/ui/ui_common.bundle", "assets/hotres/materials.bundle", "assets/hotres/audio.bundle", "assets/hotres/lua.bundle" });
			LoadAssetBundleFInish();
		}

		private void LoadAssetBundleFInish()
		{
			LoadConfigData();
			AudioMgr.Create();
			FmodComponent.Create();
			TimeActiomManager.Create();
			InitResolution();
			ShowPrivacyPolicy(delegate
			{
				InitSDK();
				InitServerList(ReplaceScene);
			});
			Revival.Game.Core.RevivalModules.Boot();   // REVIVAL: the revival modules (was the Lua start, Main.lua)
		}

		private void InitResolution()
		{
			Singleton<SettingsController>.Ref().ResetResolution();
		}

		private void LoadConfigData()
		{
			Singleton<LoadConfigMgr>.Ref().LoadAll();
			Singleton<LoginController>.Ref().LoginStep(LoginModel.LoginStep.InitConfig);
		}

		public void InvokeCancel()
		{
			// The original inlines ShowPrivacyPolicy here.
			Action action = delegate
			{
				InitServerList(ReplaceScene);
			};
			action?.Invoke();
		}

		private void ShowPrivacyPolicy(Action callback)
		{
			callback?.Invoke();
		}

		private void InitServerList(Action callback)
		{
			LoginController.LoginLog(201, "");
			Singleton<LoginController>.Ref().LoginStep(LoginModel.LoginStep.ServerList);
			Singleton<LoginController>.Ref().GetServerList(this, callback);
		}

		private void ReplaceScene()
		{
			// REVIVAL: no OBB step (the shell delivers all content). Original: && !new CheckDownloadMgr().CheckObb()
			if (!GetSererlistSuccess)
			{
				Singleton<LoginController>.Ref().LoginStep(LoginModel.LoginStep.LoginScene);
				GameSceneManager.Instance.EnterLoginScene(false);
				GetSererlistSuccess = true;
			}
		}

		public static void InitAllGameSingleton()
		{
			GameSceneManager.Create();
			Constant.ScreenResolution = new Vector2(Screen.currentResolution.width, Screen.currentResolution.height);
			Singleton<PvpSceneController>.Ref();
			Singleton<NewArenaController>.Ref();
			Singleton<BattleReconnectController>.Ref();
			Singleton<MailController>.Ref();
			Singleton<FriendController>.Ref();
			Singleton<SocialModel>.Ref();
			Singleton<MomentModel>.Ref();
			Singleton<TutorialController>.Ref();
			Singleton<SystemOpenController>.Ref();
			Singleton<PlayerController>.Ref();
			Singleton<PlayerModel>.Ref();
			Singleton<PeakController>.Ref();
			Singleton<ActiveTaskController>.Ref();
			Singleton<ActiveTaskModel>.Ref();
			Singleton<ShopController>.Ref();
			Singleton<MarqueeController>.Ref();
			Singleton<NewArenaModel>.Ref();
			Singleton<CollectingController>.Ref();
			Singleton<CallupModel>.Ref();
			Singleton<ResourceAnimController>.Ref();
		}

		public static void ClearAllGameSingleton()
		{
			Singleton<LoginModel>.Ref().Clear();
			Singleton<ShopModel>.Ref().Clear();
			Singleton<SocialModel>.Ref().Clear();
			Singleton<MomentModel>.Ref().Clear();
			Singleton<ActiveTaskModel>.Ref().Clear();
			Singleton<CollectingModel>.Ref().Clear();
			Singleton<FlashCardModel>.Ref().Clear();
			Singleton<TalentModel>.Ref().Clear();
			Singleton<CallupModel>.Ref().Clear();
			Singleton<CardCommentModel>.Ref().Clear();
			Singleton<DrawCardRecordModel>.Ref().Clear();
			Singleton<ResourceAnimController>.Ref().Clear();
			Singleton<AchieveTaskModel>.Ref().Clear();
			Singleton<PvpSceneModel>.Ref().battleResult.GameResult = null;
		}

		public static void ExitGame()
		{
			Singleton<PvpSceneController>.Ref().ExitFight();
			LayerManager.GetInstance().ClearSceneData();
			ClearAllGameSingleton();
		}
	}
}
