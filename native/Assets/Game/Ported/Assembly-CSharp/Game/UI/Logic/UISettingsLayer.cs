// Ported from the 2.1 arm64 build (Game.UI.Logic.UISettingsLayer). All methods ported (incl. ctor field initializer).
// REVIVAL: Init shows BtnSkipTutorial while in the tutorial (docs/CLIENT_PATCHES.md). User center / Contact support stay
// the original PlayerController.ShowUserCenter / ShowCustomer calls (the website redirect belongs to SDKFeiyu).
using Game.Controller;
using Game.Manager;
using Game.Model;
using Game.Model.PVP;
using Game.SDK;
using Game.UI.UIMgr;
using Tools;
using UnityEngine;
using UnityEngine.UI;

namespace Game.UI.Logic
{
	public class UISettingsLayer : BaseDialogLayer
	{
		public Slider SliderMusic;

		public Slider SliderSound;

		public Slider SliderVoice;

		public Slider SliderResolution;

		public SwitchButton SwitchFps;

		public GameObject WatchObj;

		public Button BtnWatchOff;

		public Button BtnWatchOn;

		public GameObject BtnSkipTutorial;

		public Button BtnGameRule;

		public Button BtnSurrender;

		public GameObject BtnTrial;

		public Button BtnExit;

		public Button BtnUserCenter;

		public Button BtnAccountLink;

		public Button BtnPrivacy;

		public Text TextSwitchAccount;

		public Dropdown SwitchLang;

		public Dropdown SwitchVLang;

		public GameObject RecodingObj;

		public Button BtnPlayRecordOff;

		public Button BtnPlayRecordOn;

		public Button BtnAutoRecordOff;

		public Button BtnAutoRecordOn;

		private bool IsFight;

		private float _resolutionValue = 1f;

		private bool _dirtyResolution;

		private SettingsController _settingsController;

		public override void OnEnter(Intent intent)
		{
			base.OnEnter(intent);
			IsFight = intent.GetExtras().GetBool("IsFight");
			_settingsController = Singleton<SettingsController>.Ref();
			Init();
			SwitchLang.onValueChanged.AddListener(OnClickLang);
			SwitchVLang.onValueChanged.AddListener(OnClickVLang);
		}

		protected override void OnDestroy()
		{
			ResetResolution();
			SwitchLang.onValueChanged.RemoveListener(OnClickLang);
			SwitchVLang.onValueChanged.RemoveListener(OnClickVLang);
		}

		private void Init()
		{
			CreateLangDropdown();
			CreateVLangDropdown();
			HideGameObjectInBattle();
			InitRecordingSettingUI();
			if (SliderMusic != null)
			{
				SliderMusic.value = AudioMgr.Instance.MusicVolume;
			}
			if (SliderSound != null)
			{
				SliderSound.value = AudioMgr.Instance.EffectVolmue;
			}
			if (SliderResolution != null)
			{
				SliderResolution.value = _settingsController.GetResolutionValue();
			}
			if (SwitchFps != null)
			{
				SwitchFps.isOn = _settingsController.GetFps() == Constant.FRAME_RATE_60;
			}
			if (BtnSkipTutorial != null)
			{
				// REVIVAL: the original always hid it (SetActive(false)); shown again while in the tutorial (request2203).
				BtnSkipTutorial.SetActive(Singleton<TutorialModel>.Ref().IsTutorialLevel());
			}
			bool isWatch = Singleton<PvpSceneModel>.Ref().IsWatch || Singleton<PvpSceneModel>.Ref().IsTv;
			WatchUI(isWatch);
			BattleType battleType = Singleton<PvpSceneModel>.Ref().battleType;
			if (BtnSurrender != null)
			{
				GameObject surrenderObj = BtnSurrender.gameObject;
				bool surrenderActive = false;
				if (!isWatch && IsFight)
				{
					surrenderActive = !Singleton<TutorialModel>.Ref().IsTutorialLevel() && battleType != BattleType.Trial;
				}
				surrenderObj.SetActive(surrenderActive);
			}
			if (BtnTrial != null)
			{
				BtnTrial.SetActive(battleType == BattleType.Trial && !isWatch);
			}
			if (BtnExit != null)
			{
				BtnExit.gameObject.SetActive(isWatch && IsFight);
				ShowQuitGameButton();
			}
			if (SwitchLang != null)
			{
				int lang = _settingsController.GetLang();
				if (SwitchLang.value != lang)
				{
					SwitchLang.value = lang;
				}
			}
			if (SwitchVLang != null)
			{
				int vocalLang = _settingsController.GetVocalLang();
				if (SwitchVLang.value != vocalLang)
				{
					SwitchVLang.value = vocalLang;
				}
			}
			if (BtnGameRule != null)
			{
				GameObject gameRuleObj = BtnGameRule.gameObject;
				bool gameRuleActive = !Singleton<TutorialModel>.Ref().IsTutorialLevel() && !IsFight;
				gameRuleObj.SetActive(gameRuleActive);
			}
			SetAccountLinkBtnStatue();
		}

		private void SetAccountLinkBtnStatue()
		{
			// REVIVAL: the original always hid it (Feiyu account binding, gone). It opens the revival's Link Account window
			// (Revival.Game.LinkAccount; while the Lua state still runs: content/lua/LinkAccount.lua) outside battles; the label is
			// that module's text in the client language (LinkAccount.ButtonText), and the button's own language text component,
			// which would write the old label back, is removed.
			bool show = !IsFight;
			BtnAccountLink.gameObject.SetActive(show);
			if (!show)
			{
				return;
			}
			foreach (LanguageTextTools lang in BtnAccountLink.GetComponentsInChildren<LanguageTextTools>(true))
			{
				Destroy(lang);
			}
			Text text = BtnAccountLink.GetComponentInChildren<Text>(true);
			string str = Revival.Game.LinkAccount.ButtonText();
			if (text != null && !string.IsNullOrEmpty(str))
			{
				text.text = str;
			}
		}

		private void Start()
		{
		}

		private void InitRecordingSettingUI()
		{
			int playerRecorderData = GameRecorderManager.Instance.GetPlayerRecorderData();
			OnResetRecordBtnTxt(GameRecorderManager.Instance.JudgeMechineSupportRecording() ? playerRecorderData : 2);
		}

		private void HideGameObjectInBattle()
		{
			if (IsFight)
			{
				SwitchLang.gameObject.SetActive(false);
				SwitchVLang.gameObject.SetActive(false);
			}
		}

		private void WatchUI(bool isWatch)
		{
			if (BtnWatchOff != null)
			{
				BtnWatchOff.gameObject.SetActive(IsFight && !isWatch);
			}
			if (BtnWatchOn != null)
			{
				BtnWatchOn.gameObject.SetActive(IsFight && isWatch);
			}
			if (WatchObj != null)
			{
				WatchObj.gameObject.SetActive(false);
			}
		}

		public void OnValueChangeMusic()
		{
			float value = SliderMusic.value;
			if (value != _settingsController.GetMusic())
			{
				_settingsController.SetMusic(value);
			}
		}

		public void OnValueChangeSound()
		{
			float value = SliderSound.value;
			if (value != _settingsController.GetSound())
			{
				_settingsController.SetSound(value);
			}
		}

		public void OnValueChangeResolution()
		{
			float value = SliderResolution.value;
			if (value != _settingsController.GetResolutionValue())
			{
				SaveResolution(value);
			}
		}

		public void OnClickFPS()
		{
			AudioMgr.PlayEffect(UIPlaySound.CommonSoundType.Btn001.ToString(), null, false, true);
			_settingsController.SetFps(SwitchFps.isOn ? Constant.FRAME_RATE_60 : Constant.FRAME_RATE_30);
		}

		private void CreateLangDropdown()
		{
			SwitchLang.ClearOptions();
			SwitchLang.AddOptions(Singleton<LanguageMgr>.Ref().SupportLangName);
			Revival.Game.DropdownFit.Apply(SwitchLang);   // REVIVAL: the list showed no rows (Revival.Game.DropdownFit)
		}

		private void CreateVLangDropdown()
		{
			SwitchVLang.ClearOptions();
			SwitchVLang.AddOptions(Singleton<LanguageMgr>.Ref().SupportVLangName);
			Revival.Game.DropdownFit.Apply(SwitchVLang);   // REVIVAL: the list showed no rows (Revival.Game.DropdownFit)
		}

		public void OnClickLang(int index)
		{
			AudioMgr.PlayEffect(UIPlaySound.CommonSoundType.Btn001.ToString(), null, false, true);
			LanguageMgr languageMgr = Singleton<LanguageMgr>.Ref();
			SystemLanguage lang = languageMgr.GetLanguageByShort(Singleton<LanguageMgr>.Ref().SupportLangShot[index]);
			_settingsController.SetLang(lang);
		}

		public void OnClickVLang(int index)
		{
			AudioMgr.PlayEffect(UIPlaySound.CommonSoundType.Btn001.ToString(), null, false, true);
			LanguageMgr languageMgr = Singleton<LanguageMgr>.Ref();
			SystemLanguage lang = languageMgr.GetLanguageByShort(Singleton<LanguageMgr>.Ref().SupportVLangShot[index]);
			_settingsController.SetVocalLang(lang);
		}

		public void OnClickWatchOff()
		{
			// PORT?: the original only fetches Singleton<PvpSceneModel>.Ref() here (null check, nothing read or written).
			Singleton<PvpSceneModel>.Ref();
			WatchUI(true);
		}

		public void OnClickWatchOn()
		{
			// PORT?: the original only fetches Singleton<PvpSceneModel>.Ref() here (null check, nothing read or written).
			Singleton<PvpSceneModel>.Ref();
			WatchUI(false);
		}

		// REVIVAL: on PC (not Android: its system Back / home closes the app, and the original's Feiyu SDK offered "Quit the
		// game?" on Back) Settings outside a battle gets an Exit button: a copy of the prefab's Exit (the spectator's exit,
		// label UI_Common_Setting_Prefab_14) in the same button row, asking the original's "Quit the game?" (system_10).
		// A copy, not BtnExit itself: LinkAccount.lua reads an active BtnExit as "in a battle".
		private GameObject _quitGameButton;

		private void ShowQuitGameButton()
		{
			bool show = !IsFight && Application.platform != RuntimePlatform.Android && Application.platform != RuntimePlatform.IPhonePlayer;
			if (_quitGameButton == null)
			{
				if (!show)
				{
					return;
				}
				_quitGameButton = Instantiate(BtnExit.gameObject, BtnExit.transform.parent, false);
				_quitGameButton.name = "BtnQuitGame";
				_quitGameButton.transform.SetAsLastSibling();
				Button button = _quitGameButton.GetComponent<Button>();
				button.onClick = new Button.ButtonClickedEvent();
				button.onClick.AddListener(delegate
				{
					UITools.ShowConfirm(LanguageMgr.LanguageUI("system_10"), Application.Quit);
				});
			}
			_quitGameButton.SetActive(show);
		}

		public void OnClickUserCenter()
		{
			OnCloseLayer();
			Singleton<PlayerController>.Ref().ShowUserCenter();
		}

		public void OnClickSwitchAccount()
		{
			Singleton<PlayerController>.Ref().OnReq1605(Constant.EnumGameModelType.Offline, null);
			OnCloseLayer();
			SDKManager.GetInstance().DoLogout();
		}

		public void OnClickAccountLink()
		{
			// REVIVAL: empty in the original; opens the Link Account window (Revival.Game.LinkAccount) over Settings
			Revival.Game.LinkAccount.OpenWindow();
		}

		public void OnClickCustomer()
		{
			OnCloseLayer();
			Singleton<PlayerController>.Ref().ShowCustomer(true);
		}

		public void OnClickClose()
		{
			OnCloseLayer();
		}

		public void OnClickSurrenderButton()
		{
			OnCloseLayer();
			Singleton<DebugController>.Ref().OnClickExit();
		}

		public void OnClickExitTrialMode()
		{
			OnCloseLayer();
			Singleton<DebugController>.Ref().OnExitTrialMode();
		}

		public void OnClickExit()
		{
			OnCloseLayer();
			Singleton<DebugController>.Ref().OnClickExitWatch();
		}

		public void OnClickSkipTutorial()
		{
			OnCloseLayer();
			Singleton<TutorialController>.Ref().OnReq2203(null);
			SDKManager.AddSDKEvents("reportSkipGuide", 0f, "");
		}

		public void OnClickGameRule()
		{
			OnCloseLayer();
			Intent intent = new Intent(LayerType.UI_Rule_Dialog_Prefab);
			intent.SetAction(Intent.ACTION_TOUCH_CLOSE | Intent.ACTION_BG_GRAY | Intent.ACTION_ANIM_SCALE);
			LayerManager.ShowLayer(intent);
		}

		public void OnClickRecordBtn(int sign)
		{
			if (GameRecorderManager.Instance.ForceCloseRecording())
			{
				ToastManage.MakeUIText(LanguageMgr.LanguageUI("ui_common_tip_1"));
				return;
			}
			if (GameRecorderManager.Instance.JudgeMechineSupportRecording())
			{
				GameRecorderManager.Instance.SavePlayerRecorderData(sign);
				GameRecorderManager.Instance.JudgeShowRecorder();
				OnResetRecordBtnTxt(sign);
			}
			else
			{
				ToastManage.MakeUIText(LanguageMgr.LanguageUI("UI_Common_Settimg_NosupportRecord"));
			}
		}

		private void OnResetRecordBtnTxt(int sign)
		{
			BtnAutoRecordOff.gameObject.SetActive(sign != 3);
			BtnAutoRecordOn.gameObject.SetActive(sign == 3);
			BtnPlayRecordOff.gameObject.SetActive(sign != 1);
			BtnPlayRecordOn.gameObject.SetActive(sign == 1);
		}

		private void OnCloseLayer()
		{
			LayerManager.CloseLayerJustName(new Intent(LayerType.UI_SettingsLayer_Prefab), true);
		}

		private void SaveResolution(float value)
		{
			_resolutionValue = value;
			_dirtyResolution = true;
		}

		private void ResetResolution()
		{
			if (_dirtyResolution)
			{
				_settingsController.SetResolutionValue(_resolutionValue);
				_settingsController.ResetResolution();
			}
		}

		public void OnClickFYPrivacyCheckAuth()
		{
		}

		private void CheckShowBtnPrivacy()
		{
		}
	}
}
