// Ported from the 2.1 arm64 build (Game.UI.Logic.PvpControlUILayer). All methods ported, incl. <>c (UpdateBuffEvent's
// predicates, OnClickWin's confirm callback), <>c__DisplayClass125_0 (PlayTurnAnimation's callback), the
// <ClickExitDelay>d__107 and <RunTimer>d__131 iterators, <OnRspTurn>b__112_0, <OnSkipHeroChat>b__119_0 and the ctor
// (_scaleNum 1.2, _curTimeScale 1, ColorA (0,0,0,0.706), ColorB clear, _tvSeedIndex 1, _tvSeeds {0.5, 1, 2} read
// from global-metadata, _lastCardLibNum -1, _emptySkillID ""). Floats read from the .so: text anim 0.22 / 0.1,
// card-count shake 1.6 / strength 3 / vibrato 15 / randomness 90, paused time scale 0.0001, camera turn 5 / 0.75.
using System;
using System.Collections;
using System.Collections.Generic;
using DG.Tweening;
using Game.Config;
using Game.Controller;
using Game.Logic.Fight;
using Game.Manager;
using Game.Model;
using Game.Model.PVP;
using Game.UI.UIMgr;
using Tools;
using UnityEngine;
using UnityEngine.UI;

namespace Game.UI.Logic
{
	public class PvpControlUILayer : BaseDialogLayer
	{
		private enum TVPlayStatus
		{
			On = 0,
			Off = 1
		}

		public GameObject BtnRoot;

		public bool IsUIInControl;

		public Animator AnimTurn;

		public Button btnTurn;

		public Button BtnWatcher;

		public Text TxtWatcherNum;

		public Button BtnDebug;

		public GameObject HistoryCardPanel;

		public GameObject PanelCardHistoryPreview;

		public Text TxtMyPower;

		public Text TxtMyPowerAll;

		public GameObject TutorialManaTips;

		public GameObject TutorialCardLibTips;

		public Image CardLibIcon;

		public Text TxtCardLibNum;

		public Image ImgCardLibNum;

		public Text TxtCurCardNum;

		private Vector3 TxtCurCardNumPos;

		public Image ImgCurCardNum;

		public Text TxtMyName;

		public RectTransform MyHead;

		public RectTransform arrwoArea;

		[Header("PlayerName")]
		public Transform PlayerNameRoot;

		public GameObject BtnTvFast;

		public Text TextTvSpeed;

		public GameObject GameObjectTv;

		public GameObject[] GameObjectTvSp1;

		public GameObject[] GameObjectTvSp2;

		public GameObject[] GameObjectTvSp3;

		public GameObject[] GameObjectTvPlayPause;

		public RectTransform PanelCardHistoryTouchBox;

		public Button BtnSetting;

		private PvpSceneController mPvpSceneControll;

		private PvpSceneModel mPvpSceneModel;

		private FightController mFightController;

		private PvpCardController mCardController;

		public GameObject PanelBlockTouch;

		private Image PanelTouch;

		public Image PanelMask;

		public Transform TrialModeView;

		public Image ImgTimeBar;

		private Vector3 _scaleNum = new Vector3(1.2f, 1.2f, 1.2f);

		private float _curTimeScale = 1f;

		private bool isRunHeroChat;

		public Button BtnSkipHeroChat;

		public Text TextSkipHeroChat;

		public GameObject Fx_ManaFlowEffect;

		public GameObject Fx_BlueBackLightEffect;

		public GameObject Fx_RedBackLightEffect;

		public GameObject Fx_CardLibResetEffect;

		public RectTransform RectTranMyCardLib;

		public GameObject Fx_CountDownEffect;

		private PlayerNameBase _playerNameBase;

		private Color ColorA = new Color(0f, 0f, 0f, 0.706f);

		private Color ColorB = new Color(0f, 0f, 0f, 0f);

		private int _tvSeedIndex = 1;

		private float[] _tvSeeds = new float[3] { 0.5f, 1f, 2f };

		private TVPlayStatus _curTvPlayStatus;

		private int _lastCardLibNum = -1;

		private string _emptySkillID = "";

		private void Start()
		{
			FillUI();
			Singleton<HeroVoiceTipsController>.Ref().Start();
			if (BtnDebug != null)
			{
				SysPlatform.HideDebugCompent(BtnDebug.gameObject);
			}
			if (Singleton<PvpSceneModel>.Ref().battleType == BattleType.Trial && !Singleton<PvpSceneModel>.Ref().IsWatch)
			{
				UIView<UIBattleTrialModeView>.Load(TrialModeView).GetComponent<RectTransform>().anchoredPosition = Vector2.zero;
			}
			CheckFightEnd();
			Tutorial();
		}

		private void Update()
		{
			Singleton<HeroVoiceTipsController>.Ref().Update();
		}

		protected override void OnDestroy()
		{
			base.OnDestroy();
			Time.timeScale = _curTimeScale;
			UnRegisterEvent();
			mFightController.DestoryFight();
			Singleton<HeroVoiceTipsController>.Ref().OnDestroy();
			Singleton<LoginModel>.Ref().Waitbattle = 0;
			OnReleasePlayerName();
		}

		public override void OnEnter(Intent intent)
		{
			base.OnEnter(intent);
			mPvpSceneControll = Singleton<PvpSceneController>.Ref();
			mPvpSceneModel = Singleton<PvpSceneModel>.Ref();
			mFightController = Singleton<FightController>.Ref();
			mCardController = Singleton<PvpCardController>.Ref();
			PanelTouch = PanelBlockTouch.transform.GetComponent<Image>();
			PanelTouch.raycastTarget = true;
			OnShowBattleUIChange(null);
		}

		public override void OnRegisterEvent()
		{
			base.OnRegisterEvent();
			UITools.ReceiveMessage("PVP.CardEvent.AddPower", AddPowerEvent);
			UITools.ReceiveMessage("RoleEvent.UpdateHp", UpdateHpEvent);
			UITools.ReceiveMessage("RoleEvent.UpdateHpValue", UpdateHpValueEvent);
			UITools.ReceiveMessage("RoleEvent.UpdateMp", UpdateMpEvent);
			UITools.ReceiveMessage("RoleEvent.UpdateUIState", UpdateUIStateEvent);
			UITools.ReceiveMessage("RoleEvent.UpdateBuff", UpdateBuffEvent);
			UITools.ReceiveMessage("RoleEvent.UpdateTeamBuffEvent", UpdateTeamBuffEvent);
			UITools.ReceiveMessage("RoleEvent.UpdateAnger", UpdateAngerEvent);
			UITools.ReceiveMessage("RoleEvent.PlayDealCardEvent", OnPlayDealCard);
			UITools.ReceiveMessage("RoleEvent.OnReConnectInitTurn", OnReConnectInitTurn);
			UITools.ReceiveMessage("RoleEvent.OnReConnectInitCard", OnReConnectInitCard);
			UITools.ReceiveMessage("RoleEvent.OnClearInitCard", OnClearInitCard);
			UITools.ReceiveMessage("RoleEvent.OnShowCardHistoryMask", OnShowCardHistoryMask);
			UITools.ReceiveMessage("RoleEvent.AddHistoryCard", OnAddHistoryCard);
			UITools.ReceiveMessage("RoleEvent.EmtyCardLibEvent", OnEmtyCardLibEvent);
			UITools.ReceiveMessage("CardEvent.EnableSkillActionEvent", OnEnableSkillActionEvent);
			UITools.ReceiveMessage("CardEvent.EventRefreshCurCardNum", OnRefreshCurCardNum);
			UITools.ReceiveMessage("CardEvent.EventHideInitCard", OnHideInitCard);
			UITools.ReceiveMessage("RoleEvent.BattleResultEvent", OnRspFightEnd);
			UITools.ReceiveMessage(BattleReconnectController.DisconnectEvent, OnDisconnectEvent);
			UITools.ReceiveMessage("BattleReconnectController.ReconnectEvent", OnReconnectEvent);
			UITools.ReceiveMessage("BattleReconnectController.ReconnectTimeOutEvent", OnReconnectTimeOutEvent);
			UITools.ReceiveMessage("BattleReconnectController.BattleNotExistEvent", OnBattleNotExistEvent);
			UITools.ReceiveMessage(BattleReconnectController.AccountErrorEvent, OnDisconnectEvent);
			UITools.ReceiveMessage("ProtRsp1122", OnSuperSkillReady);
			UITools.ReceiveMessage("ProtRsp1123Op1", OnSkipHeroChatWithOneTeam);
			UITools.ReceiveMessage("ProtRsp1123Op2", OnSkipHeroChat);
			UITools.ReceiveMessage("ProtRsp1130", OnWatchBattle);
			UITools.ReceiveMessage("ShowBattleUIChange", OnShowBattleUIChange);
			if (Singleton<TutorialController>.Ref().IsNewbie)
			{
				Singleton<TutorialController>.Ref().RegisterEvent();
				UITools.ReceiveMessage("CardEvent.ShowKeyWord", OnShowKeyWord);
				UITools.ReceiveMessage("CardEvent.Reset", OnResetEvent);
			}
			UITools.ReceiveMessage("CardEvent.CardEndFragment", OnRspGetCard);
			UITools.ReceiveMessage("CardEvent.SkillEndFragment", OnRspSkill);
			UITools.ReceiveMessage("CardEvent.TurnEvent", OnRspTurn);
		}

		public void UnRegisterEvent()
		{
			UITools.RemoveMessage("PVP.CardEvent.AddPower", AddPowerEvent);
			UITools.RemoveMessage("RoleEvent.UpdateHp", UpdateHpEvent);
			UITools.RemoveMessage("RoleEvent.UpdateHpValue", UpdateHpValueEvent);
			UITools.RemoveMessage("RoleEvent.UpdateMp", UpdateMpEvent);
			UITools.RemoveMessage("RoleEvent.UpdateUIState", UpdateUIStateEvent);
			UITools.RemoveMessage("RoleEvent.UpdateBuff", UpdateBuffEvent);
			UITools.RemoveMessage("RoleEvent.UpdateTeamBuffEvent", UpdateTeamBuffEvent);
			UITools.RemoveMessage("RoleEvent.UpdateAnger", UpdateAngerEvent);
			UITools.RemoveMessage("RoleEvent.PlayDealCardEvent", OnPlayDealCard);
			UITools.RemoveMessage("RoleEvent.OnReConnectInitTurn", OnReConnectInitTurn);
			UITools.RemoveMessage("RoleEvent.OnReConnectInitCard", OnReConnectInitCard);
			UITools.RemoveMessage("RoleEvent.OnClearInitCard", OnClearInitCard);
			UITools.RemoveMessage("RoleEvent.OnShowCardHistoryMask", OnShowCardHistoryMask);
			UITools.RemoveMessage("RoleEvent.AddHistoryCard", OnAddHistoryCard);
			UITools.RemoveMessage("RoleEvent.EmtyCardLibEvent", OnEmtyCardLibEvent);
			UITools.RemoveMessage("CardEvent.EnableSkillActionEvent", OnEnableSkillActionEvent);
			UITools.RemoveMessage("CardEvent.EventRefreshCurCardNum", OnRefreshCurCardNum);
			UITools.RemoveMessage("CardEvent.EventHideInitCard", OnHideInitCard);
			UITools.RemoveMessage("RoleEvent.BattleResultEvent", OnRspFightEnd);
			UITools.RemoveMessage(BattleReconnectController.DisconnectEvent, OnDisconnectEvent);
			UITools.RemoveMessage("BattleReconnectController.ReconnectEvent", OnReconnectEvent);
			UITools.RemoveMessage("BattleReconnectController.ReconnectTimeOutEvent", OnReconnectTimeOutEvent);
			UITools.RemoveMessage("BattleReconnectController.BattleNotExistEvent", OnBattleNotExistEvent);
			UITools.RemoveMessage(BattleReconnectController.AccountErrorEvent, OnDisconnectEvent);
			UITools.RemoveMessage("ProtRsp1122", OnSuperSkillReady);
			UITools.RemoveMessage("ProtRsp1123Op1", OnSkipHeroChatWithOneTeam);
			UITools.RemoveMessage("ProtRsp1123Op2", OnSkipHeroChat);
			UITools.RemoveMessage("ShowBattleUIChange", OnShowBattleUIChange);
			UITools.RemoveMessage("ProtRsp1130", OnWatchBattle);
			Singleton<TutorialController>.Ref().UnregisterEvent();
			UITools.RemoveMessage("CardEvent.ShowKeyWord", OnShowKeyWord);
			UITools.RemoveMessage("CardEvent.Reset", OnResetEvent);
			UITools.RemoveMessage("CardEvent.CardEndFragment", OnRspGetCard);
			UITools.RemoveMessage("CardEvent.SkillEndFragment", OnRspSkill);
			UITools.RemoveMessage("CardEvent.TurnEvent", OnRspTurn);
		}

		private bool CheckFightEnd()
		{
			if (mPvpSceneModel.IsTv)
			{
				return false;
			}
			if (!mPvpSceneModel.battleResult.HasResult)
			{
				return false;
			}
			OnRspFightEnd();
			return true;
		}

		private void InitCards()
		{
			if (Singleton<PvpInitCardController>.Ref().InitCards())
			{
				PanelMask.gameObject.SetActive(true);
				PanelMask.color = ColorA;
			}
		}

		private void ClearInitCards()
		{
			PanelMask.color = ColorA;
			PanelMask.gameObject.SetActive(false);
		}

		private void OnHideInitCard(object[] param)
		{
			if ((bool)param[0])
			{
				PanelMask.color = ColorB;
			}
			else
			{
				PanelMask.color = ColorA;
			}
		}

		private void FillUI()
		{
			InitTurnButton();
			Team myTeam = mPvpSceneModel.GetMyTeam();
			TxtMyPower.text = myTeam.Mananow.ToString();
			TxtMyPowerAll.text = myTeam.Manamax.ToString();
			CardLibIcon.sprite = UITools.LoadObject<Sprite>(myTeam.cardLibraryPath);
			TxtCardLibNum.text = myTeam.CardNum.ToString();
			PlayerAvatar playerAvatar = UxShareManager.CreateShareUI<PlayerAvatar>("Avatar", MyHead);
			playerAvatar.RemoveClick();
			playerAvatar.Init(myTeam.avatarID, myTeam.avatarFrameID);
			TxtCurCardNumPos = TxtCurCardNum.transform.position;
			TxtCurCardNum.text = Singleton<PvpCardModel>.Ref().GetCards(TeamType.My).Count.ToString();
			UpdateMyTeamMaxCardNum();
			Singleton<PvpHistoryCardController>.Ref().Init(HistoryCardPanel, PanelCardHistoryPreview);
			WatchUI();
			CreatePlayerName();
		}

		private void WatchUI()
		{
			if (mPvpSceneModel.IsWatch || mPvpSceneModel.IsTv)
			{
				if (BtnWatcher != null)
				{
					BtnWatcher.gameObject.SetActive(true);
					TxtWatcherNum.text = LanguageMgr.LanguageUI("ui_battle_8");
				}
				if (GameObjectTv != null)
				{
					GameObjectTv.SetActive(false);
				}
			}
			if (mPvpSceneModel.IsTv)
			{
				if (BtnTvFast != null)
				{
					BtnTvFast.gameObject.SetActive(true);
				}
				if (GameObjectTv != null)
				{
					GameObjectTv.SetActive(true);
				}
				if (btnTurn != null)
				{
					btnTurn.gameObject.SetActive(false);
				}
				if (BtnWatcher != null)
				{
					BtnWatcher.gameObject.SetActive(false);
				}
			}
			OnWatchBattle(null);
		}

		private void OnWatchBattle(object[] param)
		{
			if (mPvpSceneModel.IsWatch || mPvpSceneModel.IsTv || !(BtnWatcher != null))
			{
				return;
			}
			int count = mPvpSceneModel.GetWatcherRequser().Count;
			if (count >= 1)
			{
				BtnWatcher.gameObject.SetActive(true);
				TxtWatcherNum.text = count.ToString();
			}
			else
			{
				BtnWatcher.gameObject.SetActive(false);
				LayerManager.CloseLayerJustName(new Intent(LayerType.UIBattleWatcherListLayer), true);
			}
		}

		private void AddPowerEvent(params object[] param)
		{
			Refresh();
		}

		private void UpdateHpEvent(params object[] param)
		{
			Role role = (Role)param[0];
			bool isCrit = (bool)param[1];
			string state = (string)param[2];
			FrameEvent frameEvent = (FrameEvent)param[3];
			float num = ((frameEvent == FrameEvent.Shield) ? role.ChangeShield : role.ChangeHp);
			HeroBarHp heroBarHp = role.heroPos.heroBar.heroBarHp;
			if (frameEvent == FrameEvent.Shield)
			{
				heroBarHp.SetShielProgress();
				if (!(num > 0f))
				{
					return;
				}
			}
			else
			{
				heroBarHp.SetProgress();
				if (num == 0f)
				{
					return;
				}
			}
			HurtValueNormal hurtValueNormal = ToastManage.Play(ToastManage.ToastType.HurtValueNormal, role.heroPos.GetMiddleBip().gameObject) as HurtValueNormal;
			if (hurtValueNormal != null)
			{
				hurtValueNormal.Init(num.ToString(), state, isCrit);
			}
		}

		private void UpdateHpValueEvent(params object[] param)
		{
		}

		private void UpdateMpEvent(params object[] param)
		{
			Refresh();
		}

		private void UpdateUIStateEvent(params object[] param)
		{
			Refresh();
		}

		private void UpdateBuffEvent(params object[] param)
		{
			StateEventInfo stateEventInfo = param[0] as StateEventInfo;
			Role defender = stateEventInfo.defender;
			Cfg_SkillState_JsonData value = null;
			(Singleton<CfgMgr>.Ref().GetFile("Cfg_SkillState_Json.json") as Cfg_SkillState_JsonReader).DataInFile.TryGetValue(stateEventInfo.StateCfgId, out value);
			if (value == null)
			{
				Debug.LogWarningFormat("Buff({0}) can't be found in config file.", stateEventInfo.StateCfgId);
				return;
			}
			if ((stateEventInfo.actionType == StateActionType.Add || stateEventInfo.actionType == StateActionType.Set) && !string.IsNullOrEmpty(value.toast))
			{
				ToastManage.MakeBattleUIText(value.toast, defender.heroPos.GetMiddleBip().gameObject);
			}
			if (value.IsEventRule && stateEventInfo.actionType == StateActionType.Add)
			{
				ToastManage.MakeBattleUIText(Cfg_SkillState_JsonData.EventRuleText(value.name), defender.heroPos.GetMiddleBip().gameObject);
			}
			if (value.hide == 1 || value.hidestatusbar == 1)
			{
				return;
			}
			HeroPanelBuff heroPanelBuff = defender.heroPos.heroBar.heroPanelBuff;
			if (stateEventInfo.actionType == StateActionType.Del)
			{
				heroPanelBuff.RemoveBuff(stateEventInfo.StateCfgId);
			}
			else
			{
				string value2 = string.Empty;
				if (!string.IsNullOrEmpty(value.state_value) && stateEventInfo.Seqtypes != null && stateEventInfo.Seqtypes.Count >= 1 && stateEventInfo.Seqvalues != null && stateEventInfo.Seqvalues.Length != 0)
				{
					value2 = string.Format(value.state_value, (int)stateEventInfo.Seqvalues[stateEventInfo.Seqvalues.Length - 1]);
				}
				heroPanelBuff.AddBuff(stateEventInfo.StateCfgId, stateEventInfo.stackNum, stateEventInfo.duration, value2);
			}
			if (mPvpSceneModel.CheckTurnMe() && stateEventInfo.OwnerType != StateOwnerType.Team)
			{
				mCardController.CheckCardPower();
			}
			if (stateEventInfo.Seqtypes != null)
			{
				if (stateEventInfo.Seqtypes.Exists((string s) => s == "LE3" || s == "LE4"))
				{
					defender.heroPos.heroBar.heroBarHp.SetProgress();
				}
				else if (stateEventInfo.Seqtypes.Exists((string s) => s == "LE33"))
				{
					UpdateMyTeamMaxCardNum();
				}
			}
		}

		private void UpdateTeamBuffEvent(params object[] param)
		{
			if (param[0] is StateEventInfo stateEventInfo)
			{
				mPvpSceneModel.GetTeam(stateEventInfo.OwnerId)?.UpdateManaMax();
				Refresh();
			}
		}

		private void UpdateMyTeamMaxCardNum()
		{
			int count = Singleton<PvpCardModel>.Ref().GetCards(TeamType.My).Count;
			int result = 0;
			int.TryParse(LoadConfigMgr.GetGlobalConfig("cardsNowMaxNum").value, out result);
			Role[] roles = mPvpSceneModel.GetMyTeam().Roles;
			for (int i = 0; i < roles.Length; i++)
			{
				result += (int)roles[i].GetBuffValueAdd("LE33");
			}
			if (count < result)
			{
				TxtCurCardNum.color = Color.white;
				TxtCurCardNum.transform.position = TxtCurCardNumPos;
				if (DOTween.IsTweening("UpdateMyTeamMaxCardNumAnim"))
				{
					DOTween.Kill("UpdateMyTeamMaxCardNumAnim");
				}
			}
			else if (!DOTween.IsTweening("UpdateMyTeamMaxCardNumAnim"))
			{
				Color color;
				ColorUtility.TryParseHtmlString("#FFC030", out color);
				TxtCurCardNum.color = color;
				DOTween.Sequence().SetId("UpdateMyTeamMaxCardNumAnim").SetLoops(-1).Append(TxtCurCardNum.transform.DOShakePosition(1.6f, 3f, 15, 90f, true, true))
					.AppendInterval(1f);
			}
		}

		private void UpdateAngerEvent(params object[] param)
		{
			(param[0] as Role).heroPos.heroBar.heroBarMp.SetProgress();
		}

		public void ShowFightLog()
		{
			mPvpSceneControll.ShowFightLog();
		}

		private void SwitchTvSpeedStatus(GameObject[] GameObjects, TVPlayStatus status)
		{
			GameObjects[0].SetActive(status == TVPlayStatus.On);
			GameObjects[1].SetActive(status != TVPlayStatus.On);
		}

		public void OnClickBtnFast()
		{
			_tvSeedIndex++;
			int num = _tvSeedIndex % _tvSeeds.Length;
			switch (num)
			{
			case 0:
				SwitchTvSpeedStatus(GameObjectTvSp1, TVPlayStatus.On);
				SwitchTvSpeedStatus(GameObjectTvSp2, TVPlayStatus.Off);
				SwitchTvSpeedStatus(GameObjectTvSp3, TVPlayStatus.Off);
				break;
			case 1:
				SwitchTvSpeedStatus(GameObjectTvSp1, TVPlayStatus.On);
				SwitchTvSpeedStatus(GameObjectTvSp2, TVPlayStatus.On);
				SwitchTvSpeedStatus(GameObjectTvSp3, TVPlayStatus.Off);
				break;
			case 2:
				SwitchTvSpeedStatus(GameObjectTvSp1, TVPlayStatus.On);
				SwitchTvSpeedStatus(GameObjectTvSp2, TVPlayStatus.On);
				SwitchTvSpeedStatus(GameObjectTvSp3, TVPlayStatus.On);
				break;
			}
			TextTvSpeed.text = string.Format("{0}x", _tvSeeds[num]);
			if (_curTvPlayStatus == TVPlayStatus.On)
			{
				Time.timeScale = _tvSeeds[num];
			}
		}

		public void OnClickBtnPlayPause()
		{
			if (_curTvPlayStatus != TVPlayStatus.On)
			{
				_curTvPlayStatus = TVPlayStatus.On;
				Time.timeScale = _tvSeeds[_tvSeedIndex % _tvSeeds.Length];
			}
			else
			{
				_curTvPlayStatus = TVPlayStatus.Off;
				Time.timeScale = 0.0001f;
			}
			SwitchTvSpeedStatus(GameObjectTvPlayPause, _curTvPlayStatus);
		}

		public void OnClickHelp()
		{
			Singleton<PvpSceneController>.Ref().ShowBattleStatusHelpLayer();
		}

		public void OnClickHistory()
		{
			Singleton<PvpSceneController>.Ref().ShowBattleCardHistoryLayer();
		}

		public void OnClickTurn()
		{
			if (!mPvpSceneModel.IsWatch && !mPvpSceneModel.IsTv && IsUIInControl && !Singleton<PvpCardController>.Ref().CheckGameFinish() && Singleton<PvpChooseCardController>.Ref().CanTouchUI() && !Singleton<TutorialController>.Ref().CanTriggerTutorial(TutorialController.TutorialType.AvailableCards))
			{
				IsUIInControl = false;
				btnTurn.interactable = false;
				mCardController.LockTouchDrag();
				mCardController.HideCardPower();
				mPvpSceneControll.ReqEndRoundEvent();
				mPvpSceneModel.SetTurnMe(false);
				DoFxCountDownEffect(false);
				UITools.DispatchMessage("RoleEvent.RoundTimerStop");
				AnimTurn.Play("TurnEnemy");
				UITools.DispatchMessage("PvpSceneController.ClickEndTurnEvent");
			}
		}

		public void OnClickWin()
		{
			if (!Singleton<PvpCardController>.Ref().CheckGameFinish())
			{
				UITools.ShowConfirm(LanguageMgr.LanguageUI("ui_battle_5"), delegate
				{
					Singleton<PvpSceneController>.Ref().OnReq1113(2);
				}, null, null, "");
			}
		}

		public void OnClickSetting()
		{
			Singleton<PlayerController>.Ref().ShowSettingsLayer(true);
		}

		public void OnClickDebug()
		{
			Singleton<PlayerController>.Ref().ShowDebugLayer();
		}

		public void OnClickWatcherList()
		{
			if (mPvpSceneModel.GetWatcherRequser().Count >= 1)
			{
				Singleton<PvpSceneController>.Ref().ShowWatcherListLayer();
			}
		}

		private void Refresh()
		{
			Team myTeam = mPvpSceneModel.GetMyTeam();
			if (myTeam == null)
			{
				return;
			}
			mCardController.CheckCardPower();
			UITools.PlayTextChangeScaleAnim(TxtMyPower, myTeam.Mananow, _scaleNum, Vector3.one);
			UITools.PlayTextChangeScaleAnim(TxtMyPowerAll, myTeam.Manamax, _scaleNum, Vector3.one);
			UITools.PlayTextChangeScaleAnim(TxtCardLibNum, myTeam.CardNum, _scaleNum, Vector3.one, 0.22f, 0.1f);
			UITools.PlayTextChangeScaleAnim(TxtCurCardNum, Singleton<PvpCardModel>.Ref().GetCards(TeamType.My).Count, _scaleNum, Vector3.one, 0.22f, 0.1f);
			if (myTeam.CardNum != 0)
			{
				if (ImgCardLibNum.color != Color.white)
				{
					ImgCardLibNum.color = Color.white;
					DoFxCardLibResetEffect();
				}
			}
			else
			{
				ImgCardLibNum.color = Color.red;
				_lastCardLibNum = myTeam.CardNum;
			}
			if (myTeam.Mananow == 0)
			{
				DoFxManaFlowEffect();
			}
		}

		private void RefreshRoleBar()
		{
			Team myTeam = mPvpSceneModel.GetMyTeam();
			if (myTeam == null)
			{
				return;
			}
			Role[] roles = myTeam.Roles;
			foreach (Role role in roles)
			{
				if (role != null && role.heroPos != null && role.heroPos.heroBar != null && role.heroPos.heroBar.superSkillTap != null)
				{
					role.heroPos.heroBar.superSkillTap.RefreshTurn();
				}
			}
		}

		private void CheckCardLibraryNum()
		{
			Team myTeam = mPvpSceneModel.GetMyTeam();
			if (myTeam != null && myTeam.CardLibraryNum != myTeam.CardNum)
			{
				myTeam.CardNum = myTeam.CardLibraryNum;
				if (TxtCardLibNum != null)
				{
					TxtCardLibNum.text = myTeam.CardNum.ToString();
					ImgCardLibNum.color = ((myTeam.CardNum >= 1) ? Color.white : Color.red);
				}
			}
		}

		private void OnRefreshCurCardNum(object[] param)
		{
			UITools.PlayTextChangeScaleAnim(TxtCurCardNum, Singleton<PvpCardModel>.Ref().GetCards(TeamType.My).Count, _scaleNum, Vector3.one, 0.22f, 0.1f);
			UpdateMyTeamMaxCardNum();
		}

		private void InitTurnButton()
		{
			btnTurn.interactable = false;
		}

		private void OnShowBattleUIChange(object[] param)
		{
			bool isShowBattleUI = Singleton<DebugModel>.Ref().IsShowBattleUI;
			if (BtnRoot != null)
			{
				BtnRoot.SetActive(isShowBattleUI);
			}
			// PORT?: the arm64 only evaluates this comparison; its body (if any) was compiled out.
			if (PanelCardHistoryTouchBox != null)
			{
			}
		}

		private void OnEmtyCardLibEvent(object[] param)
		{
			if (mPvpSceneModel.CheckTurnMe())
			{
				string text = param[0] as string;
				if (!_emptySkillID.Equals(text))
				{
					AudioMgr.PlayEffect(UIPlaySound.CommonSoundType.UiCardError.ToString());
					ToastManage.MakeUIText(LanguageMgr.LanguageUI("ui_battle_9"));
				}
				_emptySkillID = text;
			}
		}

		private void OnSuperSkillReady(object[] param)
		{
			if (param != null && param.Length == 3)
			{
				int num = (int)param[0];
				string cellID = param[2] as string;
				if (num == 1)
				{
					Singleton<PvpSceneController>.Ref().ShowRoleSuperSkillReady(cellID);
				}
				else
				{
					Singleton<PvpSceneController>.Ref().HideRoleSuperSkillReady(cellID);
				}
			}
		}

		private void OnReconnectTimeOutEvent(params object[] param)
		{
			if (Singleton<PvpSceneModel>.Ref().IsTv)
			{
				PvpScene.Instance.SetState(PvpScene.SceneState.Pause, true);
			}
		}

		private void OnBattleNotExistEvent(params object[] param)
		{
			if (Singleton<PvpSceneModel>.Ref().IsTv)
			{
				PvpScene.Instance.SetState(PvpScene.SceneState.Pause, true);
			}
		}

		private void OnDisconnectEvent(params object[] param)
		{
			LayerManager.CloseLayerJustName(new Intent(LayerType.UIBattleSuperSkillDialogLayer), true);
			LayerManager.CloseLayerJustName(new Intent(LayerType.UIBattleDirectivitySkillDialogLayer), true);
		}

		private void OnReconnectEvent(params object[] param)
		{
			if (PvpScene.Instance != null && PvpScene.Instance.GetState() == PvpScene.SceneState.Pause)
			{
				PvpScene.Instance.PopState();
			}
		}

		public void OnRspFightEnd(params object[] param)
		{
			if (mPvpSceneModel.battleResult.IsShowResultImmd)
			{
				StartCoroutine(ClickExitDelay());
			}
		}

		private IEnumerator ClickExitDelay()
		{
			yield return Constant.WaitSec2;
			Singleton<PvpSceneController>.Ref().ShowBattleResultLayer(mPvpSceneModel.battleResult.type, mPvpSceneModel.battleResult.IsWin, mPvpSceneModel.battleResult.ResultExternData);
			yield return null;
		}

		private void OnReConnectInitTurn(params object[] param)
		{
			LayerManager.CloseLayerByName(new Intent(LayerType.AlertDialogLayer));
			if (param != null && param.Length != 0)   // REVIVAL: BattleReconnectController.BeforeFirstTurn, the TurnEvent does the rest
			{
				IsUIInControl = false;
				btnTurn.interactable = false;
				mCardController.LockTouchDrag();
				mCardController.HideCardPower();
				Refresh();
				RefreshRoleBar();
			}
			else
			{
				OnRspTurn();
			}
			DoFxCountDownEffect(false);
			HideSkipHeroChat();
		}

		private void OnReConnectInitCard(params object[] param)
		{
			LayerManager.CloseLayerByName(new Intent(LayerType.AlertDialogLayer));
			InitCards();
			DoFxCountDownEffect(false);
		}

		private void OnClearInitCard(params object[] param)
		{
			ClearInitCards();
		}

		private void OnShowCardHistoryMask(object[] param)
		{
			PanelCardHistoryPreview.SetActive((bool)param[0]);
		}

		private void OnRspTurn(params object[] param)
		{
			if (!mPvpSceneModel.IsReconnect && mPvpSceneModel.halfRoundNum == 0)
			{
				if (PvpScene.Instance != null && PvpScene.Instance.GetState() != PvpScene.SceneState.Pause)
				{
					PvpScene.Instance.SetState(PvpScene.SceneState.Pause, true);
				}
				ShowSkipHeroChat();
				Singleton<HeroChatTipsController>.Ref().Play(delegate
				{
					HideSkipHeroChat();
				});
				if (PvpScene.Instance != null && PvpScene.Instance.GetState() == PvpScene.SceneState.Pause)
				{
					PvpScene.Instance.PopState();
				}
			}
			PlayTurnAction();
			DoFxCountDownEffect(false);
		}

		private void ShowSkipHeroChat()
		{
			if (!mPvpSceneModel.IsWatch && !mPvpSceneModel.IsTv && !Singleton<TutorialModel>.Ref().IsTutorialLevel())
			{
				BtnSkipHeroChat.gameObject.SetActive(true);
			}
		}

		private void ShowSkipHeroChatVfx()
		{
			TextSkipHeroChat.text = LanguageMgr.LanguageUI("ui_battle_46");
			BtnSkipHeroChat.GetComponent<Animator>().enabled = true;
		}

		private void ShowSkipHeroChatText()
		{
			TextSkipHeroChat.text = LanguageMgr.LanguageUI("ui_battle_45");
			BtnSkipHeroChat.interactable = false;
			BtnSkipHeroChat.GetComponent<Animator>().enabled = false;
		}

		private void HideSkipHeroChat()
		{
			if (BtnSkipHeroChat != null)
			{
				BtnSkipHeroChat.gameObject.SetActive(false);
			}
		}

		public void OnClickSkipHeroChat()
		{
			mPvpSceneControll.Req1123(mPvpSceneModel.GetMyTeam().TeamId);
		}

		public void OnCardLibraryClicked()
		{
			List<List<CardLibraryItemHandlerParam>> handlerParamsGroups = null;
			Intent intent = new Intent(LayerType.UIBattleCardLibraryLayer);
			intent.SetAction(Intent.ACTION_TOUCH_CLOSE | Intent.ACTION_BG_GRAY | Intent.ACTION_ANIM_SCALE);
			Team myTeam = Singleton<PvpSceneModel>.Ref().GetMyTeam();
			if (myTeam != null)
			{
				myTeam.TryGenerateCardLibraryHandlerParams(out handlerParamsGroups);
				Bundle bundle = new Bundle();
				bundle.PutObject("UIBattleCardLibraryLayer.CardLibraryItemHandlerParams", handlerParamsGroups);
				intent.PutExtras(bundle);
			}
			LayerManager.ShowLayer(intent);
			Singleton<TutorialController>.Ref().SetTriggeredTutorial(TutorialController.TutorialType.CardLibrary, "");
			SetTutorialCardLibraryTips(false);
		}

		private void OnSkipHeroChat(object[] param)
		{
			if (isRunHeroChat)
			{
				HideSkipHeroChat();
				Singleton<HeroChatTipsController>.Ref().Stop(delegate
				{
					if (PvpScene.Instance != null && PvpScene.Instance.GetState() == PvpScene.SceneState.Pause)
					{
						PvpScene.Instance.PopState();
					}
					isRunHeroChat = false;
					PlayTurnAction();
				});
			}
		}

		private void OnSkipHeroChatWithOneTeam(object[] param)
		{
			string text = param[0] as string;
			if (mPvpSceneModel.GetMyTeam().TeamId != text)
			{
				ShowSkipHeroChatVfx();
			}
			else
			{
				ShowSkipHeroChatText();
			}
		}

		private void OnShowKeyWord(params object[] param)
		{
			bool active = false;
			if (param != null && param.Length != 0 && param[0] is Card card)
			{
				int cfgSkillType = card.CfgSkillType;
				active = cfgSkillType != 1 && cfgSkillType != 5 && cfgSkillType != 9;
			}
			SetTutorialManaTips(active);
		}

		private void OnResetEvent(params object[] param)
		{
			SetTutorialManaTips(false);
		}

		private void PlayTurnAction()
		{
			if (!(PvpScene.Instance == null) && !(base.gameObject == null))
			{
				CameraController sceneCameraRoot = PvpScene.Instance.SceneCameraRoot;
				float radius = PvpScene.Instance.SceneCameraRoot.Radius;
				sceneCameraRoot.MoveTo(radius, Vector3.up * (mPvpSceneModel.CheckTurnMe() ? 5f : -5f), 0.75f);
				Singleton<HeroVoiceTipsController>.Ref().ResetTime();
				PlayTurnAnimation(mPvpSceneModel.CheckTurnMe());
				Refresh();
				RefreshRoleBar();
				Singleton<PvpSceneController>.Ref().HideAllHeroReadyEffect();
				RefreshAllFx();
				bool num = mPvpSceneModel.CheckTurnMe();
				GameObject gameObject = ImgTimeBar.gameObject;
				if (num)
				{
					gameObject.SetActive(true);
					AnimTurn.Play("TurnMe");
				}
				else
				{
					gameObject.SetActive(false);
					AnimTurn.Play("TurnEnemy");
				}
			}
		}

		public void EnableTurnButton(bool enable)
		{
			btnTurn.interactable = enable;
		}

		private void PlayTurnAnimation(bool IsTureMe)
		{
			AudioMgr.PlayEffect(UIPlaySound.CommonSoundType.BattleTurn.ToString());
			UITools.DispatchMessage("PVP.CardEvent.ExitCard");
			if (IsTureMe)
			{
				UITools.DispatchMessage("PvpSceneController.PrepareMyTurnEvent");
				IsUIInControl = true;
				mCardController.CheckCardPower();
				mCardController.UnLockTouchDrag();
				Singleton<PVPCardSortController>.Ref().StopSort();
				CheckCardLibraryNum();
			}
			else
			{
				mCardController.HideCardPower();
				mCardController.LockTouchDrag();
				Singleton<PVPCardSortController>.Ref().StartSort();
				Singleton<TutorialController>.Ref().CheckTriggerTutorial(TutorialController.TutorialType.DefensivePosition, "");
			}
			mPvpSceneControll.ClearAllTargetAction();
			GameObject gameObject = mCardController.PlayTurnAnim(IsTureMe, delegate
			{
				StartBattleIdleMonitor();
				btnTurn.interactable = IsTureMe;
				Singleton<HeroVoiceTipsController>.Ref().DoSuperSkillReadyVoiceByTurn(IsTureMe);
				if (IsTureMe)
				{
					UITools.DispatchMessage("PvpSceneController.PlayMyTurnAnimEvent");
				}
			});
			if (gameObject != null)
			{
				gameObject.transform.SetParent(arrwoArea, false);
				gameObject.transform.localScale = Vector3.one;
				gameObject.transform.localPosition = Vector3.zero;
				gameObject.transform.localEulerAngles = Vector3.zero;
			}
		}

		public void OnPlayDealCard(params object[] param)
		{
			Singleton<PvpNCardController>.Ref().PlayCard();
		}

		private void OnRspGetCard(params object[] param)
		{
			Singleton<PvpNCardController>.Ref().PlayCard();
		}

		private void OnRspSkill(params object[] param)
		{
			mFightController.TryPlayAllFight();
		}

		private void Tutorial()
		{
			SetTutorialCardLibraryTips(false);
			if (!mPvpSceneModel.IsWatch && !mPvpSceneModel.IsTv)
			{
				SetTutorialCardLibraryTips(Singleton<TutorialController>.Ref().CheckTriggerTutorial(TutorialController.TutorialType.CardLibrary, ""));
			}
		}

		private void StartBattleIdleMonitor()
		{
			if (Constant.TURORIAL && !mPvpSceneModel.IsWatch && mPvpSceneModel.CheckTurnMe())
			{
				StopCoroutine("RunTimer");
				StartCoroutine(RunTimer(5));
			}
		}

		private IEnumerator RunTimer(int count)
		{
			while (mPvpSceneModel.CheckTurnMe())
			{
				yield return Constant.WaitSec1;
				mPvpSceneModel.BattleIdleTime++;
				if (mPvpSceneModel.BattleIdleTime > count && mPvpSceneModel.CheckTurnMe())
				{
					UITools.DispatchMessage("TutorialController.BattleIdleEvent");
					yield break;
				}
			}
		}

		private void SetTutorialManaTips(bool active)
		{
			if (TutorialManaTips != null && TutorialManaTips.activeSelf != active)
			{
				TutorialManaTips.SetActive(active);
			}
		}

		private void SetTutorialCardLibraryTips(bool active)
		{
			if (TutorialCardLibTips != null && TutorialCardLibTips.activeSelf != active)
			{
				TutorialCardLibTips.SetActive(active);
			}
		}

		private void RefreshAllFx()
		{
			DoFxManaFlowEffect();
			DoFxBlueBackLightEffect();
			DoFxRedBackLightEffect();
		}

		private void DoFxManaFlowEffect()
		{
			bool flag = mPvpSceneModel.CheckTurnMe();
			Team myTeam = mPvpSceneModel.GetMyTeam();
			if (myTeam != null)
			{
				Fx_ManaFlowEffect.gameObject.SetActive(flag && myTeam.Mananow != 0);
			}
		}

		private void DoFxBlueBackLightEffect()
		{
			Fx_BlueBackLightEffect.gameObject.SetActive(mPvpSceneModel.CheckTurnMe());
		}

		private void DoFxRedBackLightEffect()
		{
			Fx_RedBackLightEffect.gameObject.SetActive(!mPvpSceneModel.CheckTurnMe());
		}

		private void DoFxCardLibResetEffect()
		{
			if (_lastCardLibNum == 0)
			{
				_lastCardLibNum = -1;
				Fx_CardLibResetEffect.gameObject.SetActive(false);
				Fx_CardLibResetEffect.gameObject.transform.SetParent(RectTranMyCardLib, false);
				Fx_CardLibResetEffect.gameObject.transform.localScale = Vector3.one;
				Fx_CardLibResetEffect.gameObject.transform.localPosition = Vector3.zero;
				Fx_CardLibResetEffect.gameObject.SetActive(true);
			}
		}

		private void DoFxCountDownEffect(bool show)
		{
			Fx_CountDownEffect.gameObject.SetActive(show);
		}

		private void OnEnableSkillActionEvent(object[] param)
		{
			if (param != null)
			{
				DoFxCountDownEffect(!(bool)param[0]);
			}
		}

		public void OnPressHistoryCard()
		{
			Singleton<PvpHistoryCardController>.Ref().IsHold = true;
		}

		public void OnPressEndHistoryCard()
		{
			Singleton<PvpHistoryCardController>.Ref().IsHold = false;
			Singleton<PvpHistoryCardController>.Ref().ExecuteHistoryCard();
		}

		public void OnReleaseHistoryCard()
		{
			Singleton<PvpHistoryCardController>.Ref().IsHold = false;
		}

		private void OnAddHistoryCard(object[] param)
		{
		}

		private void CreatePlayerName()
		{
			Team myTeam = mPvpSceneModel.GetMyTeam();
			if (myTeam != null)
			{
				PlayerNameFactory.OnCreatePlayerName(ref _playerNameBase, PlayerNameRoot, myTeam.Nickname, int.Parse(myTeam.TeamId), 20, "#AE9177");
				_playerNameBase.PlayerNameData = new PlayerNameModel.PlayerNickName
				{
					name = myTeam.Nickname,
					playerId = int.Parse(myTeam.TeamId),
					battlePassFlag = false,
					attentionFlag = false
				};
			}
		}

		private void OnReleasePlayerName()
		{
			PlayerNameFactory.OnReleasePlayerName(ref _playerNameBase);
			_playerNameBase = null;
		}
	}
}

