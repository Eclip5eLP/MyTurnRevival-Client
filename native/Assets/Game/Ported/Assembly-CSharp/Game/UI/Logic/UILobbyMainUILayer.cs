// Ported from the 2.1 arm64 build (Game.UI.Logic.UILobbyMainUILayer). All methods ported.
// [EventMethod] event names recovered from the attribute generators (dump.cs lists the attribute without arguments).
// REVIVAL: asks for the Ranked mode state once per lobby and titles the Standard lobby Standard / Ranked (SetBackgroudParams).
using System;
using DG.Tweening;
using Game.Controller;
using Game.Manager;
using Game.Manager.RedMgr;
using Game.Model;
using Game.Model.PVP;
using Game.UI.UIMgr;
using Protocol;
using TMPro;
using Tools;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Game.UI.Logic
{
	public class UILobbyMainUILayer : BaseLayer
	{
		public enum MainUITabType
		{
			Shop = 0,
			CardPool = 1,
			Collect = 2,
			Count = 3
		}

		public Transform TopTrans;

		public Image ImgBackground;

		public Transform EffectTrans;

		public TextMeshProUGUI TxtLobbyType;

		public GameObject[] ModeSettings;

		public Image ImgLobbyType;

		public Image ImgFirstWinStatue;

		public Image ImgStarGame;

		public TextMeshProUGUI TxtStarGame;

		public Material NormalMat;

		public Material FreeMat;

		public UIMainUIWarOrder WarOrderItem;

		public UIArenaVicOrDefView ArenaVicOrDef;

		public MatchLevelInfo matchInfo;

		public MatchLevelInfo standard;

		public RectTransform[] RedTransfrom;

		public GameObject[] HighlightEffect;

		public GameObject StarAwardEffectObj;

		public GameObject RotationFreeObj;

		public RectTransform SignRedPointTran;

		public RectTransform RankingRedPointTran;

		public RectTransform TaskRedPointTran;

		public Text TxtCount;

		public UIActivityTaskShow ActivityShow;

		public Image Portrait;

		public GameObject PortraitArea;

		public GameObject DialogBox;

		public Text VoiceWords;

		public UILobbyMainMomentItem[] MomentItems;

		private const string TOP_BAR_ASSET_PATH = "UI_Lobby_Basic_TopBars_Prefab";

		private const string MOMENTS_REFRESH_CHECK_METHORD = "CheckMomentsRefresh";

		private const string MOMENTS_REFRESH_CHECK_INTERVAL_CONFIG_FIELD = "worldMomentsRefreshCheckInterval";

		private const string TUTORIAL_INTERVAL_CONFIG_FIELD = "newbieStayTime";

		private const string TUTORIAL_CHECK_METHORD = "CheckTriggerTutorial";

		private const string SCORE_CHECK_AUTOSHOW = "CheckScoreInMarket";

		private const float TUTORIAL_STAR_LIMIT = 100f;

		private const string DOSCALE_ZOOM_OUT_ANIM_ID = "UILobbyMainUILayer.DOScale.ZoomOut.AnimID";

		private const string DOSCALE_ZOOM_IN_ANIM_ID = "UILobbyMainUILayer.DOScale.ZoomIn.AnimID";

		private const string DOTXET_ANIM_ID = "UILobbyMainUILayer.DOText.AnimID";

		private const float VOICE_SPEECH_RATE = 2.5f;

		public const string TESTEvent = "TESTEvent";

		private MainUIModel _mainUIModel;

		private NewArenaModel _newArenaModel;

		private UIMainUITopBars _topBars;

		private float _moments_refresh_check_interval = 10f;

		private float _tutorialInterval;

		private bool _triggeredTutorial;

		private bool _triggeredScore;

		private GameObject _effectGo;

		private CardDetailModel.HeroVoices _heroVoices;

		private const float deltaTime = 1f;

		private float clickTime;

		private NewPeak _peak
		{
			get
			{
				return Singleton<PeakModel>.Ref().NewPeak;
			}
		}

		private string _curLobbyTypeKey
		{
			get
			{
				return string.Format("PVPSelectType_A_{0}", Singleton<PlayerModel>.Ref().AccountInfo.userId);
			}
		}

		private void Awake()
		{
			_mainUIModel = Singleton<MainUIModel>.Ref();
			_newArenaModel = Singleton<NewArenaModel>.Ref();
			DoRequests();
			// PORT?: the original parses into a local and drops it; _moments_refresh_check_interval keeps its 10f initializer.
			float interval = 0f;
			float.TryParse(LoadConfigMgr.GetGlobalConfig("worldMomentsRefreshCheckInterval").value, out interval);
		}

		public override void OnEnter(Intent intent)
		{
			base.OnEnter(intent);
			_mainUIModel.CurrentSelectLobby = (MainUIModel.PVPType)PlayerPrefs.GetInt(_curLobbyTypeKey);
			InitUI(intent);
			SyncStatus();
			// REVIVAL: Ranked mode: the state for this lobby (relogin, other account) and the title once it is known
			Revival.Game.RankedMode.Changed -= OnRankedModeChanged;
			Revival.Game.RankedMode.Changed += OnRankedModeChanged;
			Revival.Game.RankedMode.Query();
			Revival.Game.BossMode.Query();
		}

		// REVIVAL: the Standard lobby's mode title says Ranked or Standard (the server's state, or the card just picked)
		private void OnRankedModeChanged()
		{
			if (this != null && TxtLobbyType != null)
			{
				SetRankedModeTitle();
			}
		}

		private void SetRankedModeTitle()
		{
			if (_mainUIModel.CurrentSelectLobby == MainUIModel.PVPType.Normal && Revival.Game.RankedMode.Ranked >= 0)
			{
				TxtLobbyType.text = Revival.Game.RankedMode.IsRanked ? Revival.Game.RankedTexts.Ranked : Revival.Game.RankedTexts.Standard;
			}
		}

		public override void OnResume()
		{
			base.OnResume();
			ActivityShow.OnResume();
			SyncStatus();
			CancelInvoke("CheckMomentsRefresh");
			InvokeRepeating("CheckMomentsRefresh", 0f, _moments_refresh_check_interval);
			if (_triggeredTutorial)
			{
				CancelInvoke("CheckTriggerTutorial");
				Invoke("CheckTriggerTutorial", _tutorialInterval);
			}
			if (_triggeredScore)
			{
				CancelInvoke("CheckScoreInMarket");
				Invoke("CheckScoreInMarket", 1f);
			}
			clickTime = 0f;
			if (!EffectTrans.gameObject.activeSelf)
			{
				EffectTrans.gameObject.SetActive(true);
			}
		}

		public override void EnableLayer(bool enable)
		{
			base.EnableLayer(enable);
			if (EffectTrans.gameObject.activeSelf)
			{
				EffectTrans.gameObject.SetActive(false);
			}
		}

		public override void OnPause()
		{
			base.OnPause();
			ActivityShow.OnPause();
			CancelInvoke("CheckMomentsRefresh");
			if (_triggeredTutorial)
			{
				CancelInvoke("CheckTriggerTutorial");
			}
			if (_triggeredScore)
			{
				CancelInvoke("CheckScoreInMarket");
			}
		}

		private void SyncStatus()
		{
			if (_mainUIModel.CurrentSelectLobby == MainUIModel.PVPType.Normal)
			{
				Singleton<PlayerController>.Ref().OnReq1605(Constant.EnumGameModelType.StandardModeIdle);
			}
			else if (_mainUIModel.CurrentSelectLobby == MainUIModel.PVPType.Arena)
			{
				Singleton<PlayerController>.Ref().OnReq1605(Constant.EnumGameModelType.ArenaIdle);
			}
			else if (_mainUIModel.CurrentSelectLobby == MainUIModel.PVPType.Rank)
			{
				Singleton<PlayerController>.Ref().OnReq1605(Constant.EnumGameModelType.RankIdle);
			}
		}

		public override void OnExit()
		{
			base.OnExit();
			_triggeredScore = false;
			if (_topBars != null)
			{
				_topBars.DoRecycle();
				_topBars = null;
			}
			CancelInvoke("CheckMomentsRefresh");
			CancelInvoke("CheckTriggerTutorial");
			CancelInvoke("CheckScoreInMarket");
			DOTween.Kill("UILobbyMainUILayer.DOScale.ZoomOut.AnimID");
			DOTween.Kill("UILobbyMainUILayer.DOScale.ZoomIn.AnimID");
			DOTween.Kill("UILobbyMainUILayer.DOText.AnimID");
			OnSaveState();
		}

		protected override void OnDestroy()
		{
			base.OnDestroy();
			Revival.Game.RankedMode.Changed -= OnRankedModeChanged;   // REVIVAL
			OnSaveState();
		}

		private void Update()
		{
			if (Application.platform == RuntimePlatform.IPhonePlayer || Application.platform == RuntimePlatform.Android)
			{
				FingerTouches();
			}
			else
			{
				MouseTouch();
			}
		}

		private void MouseTouch()
		{
			if (Input.GetMouseButtonDown(0) && EventSystem.current.currentSelectedGameObject == PortraitArea)
			{
				OnTouchBegan();
			}
			if (Input.GetMouseButtonUp(0) && EventSystem.current.currentSelectedGameObject == PortraitArea)
			{
				OnTouchEnded();
			}
		}

		private void FingerTouches()
		{
			if (Input.touchCount <= 0)
			{
				return;
			}
			Touch touch = Input.GetTouch(0);
			TouchPhase phase = touch.phase;
			if (phase == TouchPhase.Ended)
			{
				if (EventSystem.current.currentSelectedGameObject == PortraitArea)
				{
					OnTouchEnded();
				}
			}
			else if (phase == TouchPhase.Began && EventSystem.current.currentSelectedGameObject == PortraitArea)
			{
				OnTouchBegan();
			}
		}

		private void OnTouchBegan()
		{
			DOTween.Kill("UILobbyMainUILayer.DOScale.ZoomOut.AnimID");
			if (Portrait != null)
			{
				Portrait.transform.DOScale(0.97f * Vector3.one, 0.75f).SetEase(Ease.OutExpo).SetId("UILobbyMainUILayer.DOScale.ZoomOut.AnimID");
			}
		}

		private void OnTouchEnded()
		{
			DOTween.Kill("UILobbyMainUILayer.DOScale.ZoomIn.AnimID");
			if (Portrait != null)
			{
				Portrait.transform.DOScale(Vector3.one, 0.75f).SetEase(Ease.OutExpo).SetId("UILobbyMainUILayer.DOScale.ZoomIn.AnimID");
			}
		}

		private void OnSaveState()
		{
			PlayerPrefs.SetInt(_curLobbyTypeKey, (int)_mainUIModel.CurrentSelectLobby);
		}

		private void InitUI(Intent intent)
		{
			InitTopBar();
			InitTaskData();
			InitWarOrder();
			InitLobbyData();
			LoadOnlyOnce();
			ShowResourceAnim();
			CheckScoreInMarket();
			ShowActivityAnim();
			OnCreateRedPointObj();
			InitBackAward(InitNotice);
			InvokeRepeating("CheckMomentsRefresh", 0f, _moments_refresh_check_interval);
		}

		private void InitBackAward(Action callback)
		{
			int comebackAwardTime = Singleton<PlayerModel>.Ref().AccountInfo.comebackAwardTime;
			if (Singleton<TimeTools>.Ref().GetServerTime() > comebackAwardTime)
			{
				if (callback != null)
				{
					callback();
				}
			}
			else
			{
				Singleton<ActiveTaskController>.Ref().ShowBackRewardLayer(callback);
			}
		}

		private void InitNotice()
		{
			Singleton<NoticeController>.Ref().GetNotice(this, ShowNoticeLayer);
		}

		private void RefreshFightCount()
		{
		}

		private void InitTopBar()
		{
			if (_topBars == null)
			{
				_topBars = CreateUITopBars(this, TopTrans, "", (UIMainUITopBars.StateMask)7);
				if (_topBars != null)
				{
					_topBars.StartCheeseEvent();
				}
			}
		}

		private void InitTaskData()
		{
			_mainUIModel.GetMainUIFuncIsUnlock(FunctionType.Func_TaskSwitch);
		}

		private void InitWarOrder()
		{
			WarOrderItem.OnEnter(GetBundle());
		}

		private Bundle GetBundle()
		{
			Intent intent = GetIntent();
			if (intent == null)
			{
				return null;
			}
			Bundle extras = intent.GetExtras();
			if (extras != null)
			{
				return extras;
			}
			intent.PutExtras(new Bundle());
			return intent.GetExtras();
		}

		private void InitStartBtn()
		{
			string buttonAssetPath = null;
			string buttonTxt = null;
			string buttonTxtFontColor = null;
			bool free = false;
			Color topColor = default(Color);
			Color bottomColor = default(Color);
			_mainUIModel.TryGetStartGameParams(out buttonAssetPath, out buttonTxt, out buttonTxtFontColor, out free);
			bool isRotationBtn = !string.IsNullOrEmpty(buttonTxt) && buttonTxt.Equals(LanguageMgr.LanguageUI("UI_Rotation_Btn04"));
			if (_peak != null)
			{
				// The original reads the peak state and does not use it.
				int curState = Singleton<PeakModel>.Ref().NewPeak.CurrState;
			}
			ImgStarGame.sprite = AssetBundleManager.Instance.LoadAsset<Sprite>(buttonAssetPath);
			TxtStarGame.text = buttonTxt;
			string[] colors = buttonTxtFontColor.Split(';');
			ColorUtility.TryParseHtmlString(colors[0], out topColor);
			ColorUtility.TryParseHtmlString(colors[1], out bottomColor);
			TxtStarGame.colorGradient = new VertexGradient(topColor, topColor, bottomColor, bottomColor);
			TxtStarGame.fontMaterial = free ? FreeMat : NormalMat;
			StarAwardEffectObj.gameObject.SetActive(isRotationBtn);
			RotationFreeObj.gameObject.SetActive(false);
			ImgFirstWinStatue.gameObject.SetActive(false);
		}

		private void OnResetLobbyType()
		{
			ArenaVicOrDef.OnLeave();
			matchInfo.OnLeave();
			standard.OnLeave();
		}

		private void InitLobbyData()
		{
			OnResetLobbyType();
			SetBackgroudParams();
			SetMode();
			InitStartBtn();
			Singleton<MainUIController>.Ref().ShowLobbyUI(standard, matchInfo);
		}

		private void SetBackgroudParams()
		{
			string backgroundPath = null;
			string title = null;
			string titleFontColor = null;
			string modeIcon = null;
			string effectPath = null;
			Color topColor = default(Color);
			Color bottomColor = default(Color);
			_mainUIModel.TryGetModeParams(out backgroundPath, out title, out titleFontColor, out modeIcon, out effectPath);
			ImgBackground.sprite = AssetBundleManager.Instance.LoadAsset<Sprite>(backgroundPath);
			TxtLobbyType.text = title;
			SetRankedModeTitle();   // REVIVAL
			string[] colors = titleFontColor.Split(';');
			ColorUtility.TryParseHtmlString(colors[0], out topColor);
			ColorUtility.TryParseHtmlString(colors[1], out bottomColor);
			TxtLobbyType.colorGradient = new VertexGradient(topColor, topColor, bottomColor, bottomColor);
			ImgLobbyType.sprite = AssetBundleManager.Instance.LoadAsset<Sprite>(modeIcon);
			if (_effectGo != null)
			{
				_effectGo.DestroyImmediate();
				_effectGo = null;
			}
			if (!string.IsNullOrEmpty(effectPath))
			{
				_effectGo = AssetBundleManager.Instance.LoadPrefabNotPool<GameObject>(effectPath);
				UITools.AddChildToParent(EffectTrans, _effectGo.transform);
			}
		}

		private void SetMode()
		{
			for (int i = 0; i < ModeSettings.Length; i++)
			{
				if (ModeSettings[i] != null)
				{
					ModeSettings[i].SetActive(i == (int)_mainUIModel.CurrentSelectLobby);
				}
			}
		}

		private void LoadOnlyOnce()
		{
			LoadPortrait(Singleton<PlayerModel>.Ref().BaseInfo.favouriteCardId);
		}

		private void LoadPortrait(int heroId)
		{
			CardModel.HeroCard heroCard = Singleton<CardModel>.Ref().GetBaseCard(heroId) as CardModel.HeroCard;
			string peakPortrait = heroCard.cfg.GetPeakPortrait(heroCard.activeSkinID);
			Portrait.sprite = UITools.LoadObject<Sprite>(peakPortrait);
		}

		private void ShowRedPoint()
		{
			for (int i = 0; i < 3; i++)
			{
				OnRefreshRedPoint((MainUITabType)i);
			}
		}

		private void ShowNoticeLayer()
		{
			Singleton<NoticeController>.Ref().AutoShowNoticeLayer(OnNoticeLayerClosed, ShowTutorialAward);
		}

		private void OnNoticeLayerClosed()
		{
			ShowTutorialAward();
		}

		private void ShowTutorialAward()
		{
			Google.Protobuf.Collections.RepeatedField<CAwardMsg> awards = Singleton<TutorialModel>.Ref().Awards;
			if (awards != null && awards.Count >= 1)
			{
				Singleton<AwardController>.Ref().ShowCommonAward(awards, true, "", true, OnGotFocus);
				Singleton<TutorialModel>.Ref().ClearAwards();
			}
			else
			{
				CheckTutorial();
			}
		}

		private void OnGotFocus()
		{
			CheckTutorial();
		}

		private void ShowActivityAnim()
		{
			if (ActivityShow != null)
			{
				ActivityShow.OnInitUI();
			}
		}

		private void ShowResourceAnim()
		{
			PvpSceneModel pvpSceneModel = Singleton<PvpSceneModel>.Ref();
			if (pvpSceneModel.IsTvForResource || Singleton<PvpSceneModel>.Ref().IsWatchForResource)
			{
				return;
			}
			BattleResult battleResult = Singleton<PvpSceneModel>.Ref().battleResult;
			if (battleResult.GameResult == null)
			{
				return;
			}
			Game.Model.PVP.BattleType type = battleResult.type;
			if (type != Game.Model.PVP.BattleType.Training && type != Game.Model.PVP.BattleType.Standard && type != Game.Model.PVP.BattleType.Peak && type != Game.Model.PVP.BattleType.Ranking)
			{
				return;
			}
			int gold = battleResult.GameResult.WinGold + battleResult.GameResult.FsGold + battleResult.GameResult.GoldenPassGold + battleResult.GameResult.FirstWinGold + battleResult.GameResult.DifficultUpGold;
			if (gold >= 1)
			{
				int myCoin = Singleton<ItemModel>.Ref().GetMyCoin();
				_topBars.SetCoin(Mathf.Clamp(myCoin - gold, 0, myCoin));
				Singleton<ResourceAnimController>.Ref().AddEventID(13, false);
				Singleton<ResourceAnimController>.Ref().Play(myCoin, gold);
			}
			// The original assigns (does not sum) the map values: only the last ExCAs / InCAs entry counts.
			int exValue = 0;
			foreach (System.Collections.Generic.KeyValuePair<int, int> exCA in battleResult.GameResult.ExCAs)
			{
				exValue = exCA.Value;
			}
			int inValue = 0;
			foreach (System.Collections.Generic.KeyValuePair<int, int> inCA in battleResult.GameResult.InCAs)
			{
				inValue = inCA.Value;
			}
			int exp = inValue + exValue;
			if (exp >= 1)
			{
				int lastExp = battleResult.lastExp;
				WarOrderItem.SetProgressInfo();
				Singleton<ResourceAnimController>.Ref().AddEventID(12, false);
				Singleton<ResourceAnimController>.Ref().Play(lastExp + exp, exp);
			}
			battleResult.GameResult = null;
		}

		private void DoRequests()
		{
			Singleton<ShopController>.Ref().OnReq1741();
		}

		private void CheckMomentsRefresh()
		{
			Singleton<FriendController>.Ref().OnReq1933(0, false, MomentModel.CircleType.WorldChannel);
		}

		private void SetMoments()
		{
			if (MomentItems == null || MomentItems.Length == 0)
			{
				return;
			}
			MomentModel.TweetModel[] tweets = Singleton<MomentModel>.Ref().Match<MomentModel.TweetModel>(MomentModel.CircleType.WorldChannel, MomentItems.Length);
			for (int i = 0; i < MomentItems.Length; i++)
			{
				MomentModel.TweetModel tweet = (tweets != null && i < tweets.Length) ? tweets[i] : null;
				MomentItems[i].Moment = tweet;
				MomentItems[i].gameObject.SetActive(tweet != null);
			}
		}

		private void OnVoicePlayStart(CardDetailModel.VoiceItem voice)
		{
			if (voice != null)
			{
				float time = AudioMgr.PlayLine(voice.VoicePath, voice.VoiceWords, OnVoicePlayEnd);
				SetDialogState(true, voice.VoiceWords, time);
			}
		}

		private void OnVoicePlayEnd()
		{
			SetDialogState(false, "", 0f);
		}

		private void SetDialogState(bool playing, string content = "", float time = 0f)
		{
			playing = playing && !string.IsNullOrWhiteSpace(content);   // REVIVAL: no empty box
			if (DialogBox != null && DialogBox.activeSelf != playing)
			{
				DialogBox.SetActive(playing);
			}
			if (VoiceWords != null)
			{
				ResetDialogSize(DialogBox, VoiceWords, content);
				DOTween.Kill("UILobbyMainUILayer.DOText.AnimID");
				VoiceWords.text = string.Empty;
				if (!string.IsNullOrEmpty(content))
				{
					VoiceWords.DOText(content, time / 2.5f, true, ScrambleMode.None, null).SetId("UILobbyMainUILayer.DOText.AnimID");
				}
			}
		}

		private void ResetDialogSize(GameObject dialogBox, Text voiceWords, string content)
		{
			if (dialogBox.activeSelf)
			{
				RectTransform dialogRect = dialogBox.transform as RectTransform;
				RectTransform wordsRect = voiceWords.transform as RectTransform;
				voiceWords.text = content;
				float height = voiceWords.preferredHeight + 16f;
				height = Mathf.Clamp(height, 78f, height);
				(dialogBox.transform as RectTransform).sizeDelta = new Vector2(dialogRect.sizeDelta.x, height);
				(VoiceWords.transform as RectTransform).sizeDelta = new Vector2(wordsRect.sizeDelta.x, voiceWords.preferredHeight);
			}
		}

		private void CheckScoreInMarket()
		{
			_triggeredScore = false;
			ScoreInMarket.Instance.GotoScoreInMarket();
		}

		private void CheckTutorial()
		{
			if (Singleton<NewArenaModel>.Ref().newArena != null && Singleton<NewArenaModel>.Ref().newArena.star < 100)
			{
				Singleton<TutorialController>.Ref().CheckTriggerTutorial(TutorialController.TutorialType.Idle, "01");
				float.TryParse(LoadConfigMgr.GetGlobalConfig("newbieStayTime").value, out _tutorialInterval);
				if (_tutorialInterval > 0f)
				{
					_triggeredTutorial = true;
					Invoke("CheckTriggerTutorial", _tutorialInterval);
				}
			}
		}

		private void CheckTriggerTutorial()
		{
			if (LayerManager.GetCurLayerIntent().LayerType == LayerType.UI_Lobby_Main_Prefab && !Singleton<MainUIModel>.Ref().IsExistRedInMainUI())
			{
				Singleton<TutorialController>.Ref().TriggerTutorial(TutorialController.TutorialType.Idle);
				_triggeredTutorial = false;
			}
		}

		public static UIMainUITopBars CreateUITopBars(BaseLayer parentBaseLayer, Transform parent, string title = "", UIMainUITopBars.StateMask stateMask = (UIMainUITopBars.StateMask)72, Func<bool> onPreBack = null, Action callback = null, Action chanName = null)
		{
			UIMainUITopBars topBars = AssetBundleManager.Instance.LoadPrefab<UIMainUITopBars>(LoadConfigMgr.GetResourceCode("UI_Lobby_Basic_TopBars_Prefab"));
			if (topBars == null)
			{
				return null;
			}
			RectTransform rectTransform = topBars.GetComponent<RectTransform>();
			UITools.AddChildToParent(parent, rectTransform);
			rectTransform.offsetMax = Vector2.zero;
			rectTransform.offsetMin = Vector2.zero;
			topBars.Init(parentBaseLayer, title, stateMask, onPreBack, callback, chanName);
			return topBars;
		}

		public void OnDialogClicked()
		{
			CardModel.BaseCard baseCard = Singleton<CardModel>.Ref().GetBaseCard(Singleton<PlayerModel>.Ref().BaseInfo.favouriteCardId);
			CardModel.HeroCard heroCard = baseCard as CardModel.HeroCard;
			if (_heroVoices == null || _heroVoices.Id != heroCard.id)
			{
				_heroVoices = new CardDetailModel.HeroVoices(baseCard);
			}
			int index = _heroVoices.index;
			if (_heroVoices.VoiceList != null && _heroVoices.VoiceList.Count > index)
			{
				OnVoicePlayStart(_heroVoices.VoiceList[index]);
				_heroVoices.index++;
				if (_heroVoices.index >= _heroVoices.VoiceList.Count)
				{
					_heroVoices.index = 0;
				}
			}
		}

		public void OnClickEnterTask()
		{
			Singleton<ActiveTaskController>.Ref().ShowTaskLayer();
		}

		public void OnClickEnterShop()
		{
			Singleton<MainUIController>.Ref().OnShowShopLayer();
		}

		public void OnClickEnterDrawCard()
		{
			Singleton<MainUIController>.Ref().OnShowCardPool();
		}

		public void OnClickEnterCard()
		{
			Singleton<MainUIController>.Ref().OnShowCollect();
		}

		public void OnClickEnterCareer()
		{
			Singleton<AchieveTaskController>.Ref().OpenAchieveLayer();
		}

		public void OnClickSelectLobbyType()
		{
			Singleton<MainUIController>.Ref().OnShowSelectLobbyDialog();
			SyncStateRedForSelectLobbyType();
		}

		private void SyncStateRedForSelectLobbyType()
		{
			if (Singleton<RedPointModel>.Ref().GetRedPointNumByRedPosType(RedPosType.Ranking) >= 1)
			{
				Singleton<RedPointController>.Ref().OnSyncStateRedPosProto(RedPosType.Ranking, 0, 1);
			}
		}

		public void OnClickStartGame()
		{
			Singleton<TutorialController>.Ref().CloseTutorial();
			if (Time.time - clickTime > 1f)
			{
				clickTime = Time.time;
				Singleton<MainUIController>.Ref().OnEnterGameScene();
			}
		}

		public void OnTouched()
		{
			if (_triggeredTutorial)
			{
				CancelInvoke("CheckTriggerTutorial");
				Invoke("CheckTriggerTutorial", _tutorialInterval);
			}
		}

		[EventMethod("MainUIController.OnRefrshMainUIRedPointEvent")]
		private void OnRefreshMainUIRedPoint(params object[] param)
		{
			ShowRedPoint();
		}

		[EventMethod("CardController.OnRefreshCard")]
		private void OnRefreshCardRedPoint(object[] param)
		{
			OnRefreshRedPoint(MainUITabType.Collect);
			_triggeredScore = true;
		}

		[EventMethod("ShopController.RedPointRefreshEvent", "CardController.OnRedPointRefresh")]
		private void OnRefreshRedPoint(params object[] param)
		{
			if (param == null || param.Length == 0)
			{
				return;
			}
			switch ((MainUITabType)param[0])
			{
			case MainUITabType.Shop:
				Singleton<RedPointController>.Ref().SetRedPointNodeData("Lobby.Shop");
				break;
			case MainUITabType.CardPool:
				Singleton<RedPointController>.Ref().SetRedPointNodeData("Lobby.DrawCarl");
				break;
			case MainUITabType.Collect:
				Singleton<RedPointController>.Ref().SetRedPointNodeData("Lobby.Collect");
				break;
			}
		}

		[EventMethod("PlayerController.RefreshUnlockFunc")]
		private void RefreshActivity(params object[] param)
		{
			Singleton<ActivityModel>.Ref().InitActiviyConfig();
			ShowActivityAnim();
			OnCreateRedPointObj();
		}

		[EventMethod("AchieveTaskController.OnRefreshAchieveTask")]
		private void RefreshAchieveTask(params object[] param)
		{
			Singleton<RedPointController>.Ref().SetRedPointNodeData("Lobby.AchieveTask");
		}

		[EventMethod("MainUIController.RefreshTaskEvent")]
		private void OnUpdateActiveTask(params object[] param)
		{
			int sortingOrder = (param != null && param.Length != 0) ? ((int)param[0]) : 0;
			sortingOrder = Mathf.Max(21, sortingOrder);
			if (WarOrderItem != null)
			{
				WarOrderItem.UpSortingOrder(sortingOrder);
			}
		}

		[EventMethod("MainUIController.RefreshWarOrderEvent")]
		private void OnRefreshActiveTotalExp(params object[] param)
		{
			InitWarOrder();
		}

		[EventMethod("MainUIController.RefreshNormalLobbyDataEvent")]
		private void OnRefreshNormalLobbyData(params object[] param)
		{
			// The original reads the lobby type and does nothing else.
			MainUIModel.PVPType curLobbyType = _mainUIModel.CurrentSelectLobby;
		}

		[EventMethod("MainUIController.OnMatchingEvent")]
		private void OnMatching(params object[] Params)
		{
			NewArenaModel.MatchType matchType = (NewArenaModel.MatchType)Params[0];
			int battleType = (int)Params[1];
			bool flag = (bool)Params[2];
			if (matchType == NewArenaModel.MatchType.CancelMatch)
			{
				if (battleType != (int)Game.Model.PVP.BattleType.Ranking && !flag)
				{
					Singleton<MainUIController>.Ref().OnEnterTeamLineupChoose();
				}
			}
			else
			{
				Singleton<NewArenaController>.Ref().ShowPVPMatchLayer(battleType);
			}
		}

		[EventMethod("MainUIController.OnSelectLobbyTypeEvent")]
		private void OnRefreshLobby(params object[] param)
		{
			_mainUIModel.CurrentSelectLobby = (MainUIModel.PVPType)param[0];
			InitLobbyData();
		}

		[EventMethod("UILobbyMainLayer.StarRewardRedPointEvent", "BattleReconnectController.ReconnectEvent", "Rsp1441", "Rsp1446", "Rsp1447", "Rsp1449", "Rsp1451", "Rsp1452", "Rsp1802")]
		private void OnRefresh(params object[] param)
		{
			InitStartBtn();
			_triggeredScore = true;
		}

		[EventMethod("Rsp1450")]
		private void OnRefreshFightCount(params object[] param)
		{
		}

		[EventMethod("MainUIController.OnUnLockFuncEvent")]
		private void OnUnlockFunc(params object[] param)
		{
			string str;
			switch ((int)param[0])
			{
			case 1:
				str = LanguageMgr.LanguageUI("UI_MainUI_UnlockTaskTips");
				InitTaskData();
				break;
			case 2:
				str = LanguageMgr.LanguageUI("UI_MainUI_UnlockRotationTips");
				break;
			case 3:
				str = LanguageMgr.LanguageUI("UI_MainUI_UnlockPeakTips");
				break;
			default:
				str = string.Empty;
				break;
			}
			ToastManage.MakeUIText(str);
		}

		[EventMethod("MainUIController.OnResetTaskProgressEvent")]
		private void OnResetTaskProgressFunc(params object[] param)
		{
			if (WarOrderItem != null)
			{
				WarOrderItem.SetProgressInfo();
			}
		}

		[EventMethod("PlayerController.RefreshPlayerInfo")]
		private void OnRefreshPlayerInfo(params object[] param)
		{
			if (param != null && param.Length == 3)
			{
				int itemId = (int)param[0];
				if (itemId == 120637 || itemId == 120608)
				{
					OnRefreshRedPoint(MainUITabType.CardPool);
				}
			}
			// PORT?: argument not visible in the arm64 (param unused by the callee).
			OnRefreshCardRedPoint(param);
		}

		[EventMethod("PlayerController.RefreshPlayerAppearance")]
		private void OnRefreshApprearance(params object[] param)
		{
			OnRefreshRedPoint(MainUITabType.Shop);
		}

		[EventMethod("PlayerController.FavouriteHeroChanged")]
		private void OnFavouriteHeroChanged(params object[] param)
		{
			int heroId = (param != null && param.Length != 0) ? ((int)param[0]) : 0;
			LoadPortrait(heroId);
			SetDialogState(false, "", 0f);
		}

		[EventMethod("CardController.OnRefreshSkin")]
		private void OnRefreshSkinEvent(params object[] param)
		{
			if (param != null && param.Length != 0)
			{
				CardModel.HeroCard heroCard = param[0] as CardModel.HeroCard;
				if (heroCard != null && Singleton<PlayerModel>.Ref().BaseInfo.favouriteCardId == heroCard.id)
				{
					LoadPortrait(Singleton<PlayerModel>.Ref().BaseInfo.favouriteCardId);
				}
			}
		}

		[EventMethod("ActiveTaskController.OnRefreshSignData", "ShopController.UpdateShopItemEvent")]
		private void OnRefreshSignEvent(params object[] param)
		{
			_triggeredScore = true;
		}

		[EventMethod("FriendController.RefreshMomentListEvent", "FriendController.RemoveMomentEvent")] // REVIVAL: also when a post is deleted
		private void OnRefreshMomentListEvent(params object[] param)
		{
			if (param != null && param.Length != 0 && (MomentModel.CircleType)param[0] == MomentModel.CircleType.WorldChannel)
			{
				SetMoments();
			}
		}

		[EventMethod("FriendController.FriendFightEvent")]
		private void OnFriendFightEvent(params object[] param)
		{
			Singleton<FriendController>.Ref().OnSendFriendFightEvent(param);
		}

		private void OnCreateRedPointObj()
		{
			Singleton<RedPointController>.Ref().CreateRedPoint(RedTransfrom[0], "Lobby.Shop", HighlightEffect[0]);
			Singleton<RedPointController>.Ref().CreateRedPoint(RedTransfrom[1], "Lobby.DrawCarl", HighlightEffect[1]);
			Singleton<RedPointController>.Ref().CreateRedPoint(RedTransfrom[2], "Lobby.Collect", HighlightEffect[2]);
			Singleton<RedPointController>.Ref().CreateRedPoint(RedTransfrom[3], "Lobby.AchieveTask", HighlightEffect[3]);
			Singleton<RedPointController>.Ref().CreateRedPoint(SignRedPointTran, "Lobby.Active");
			Singleton<RedPointController>.Ref().CreateRedPoint(RankingRedPointTran, "Lobby.Ranking");
			Singleton<RedPointController>.Ref().CreateRedPoint(TaskRedPointTran, "Lobby.TaskOut");
			OnRefreshRedPointNum();
		}

		private void OnRefreshRedPointNum()
		{
			Singleton<RedPointController>.Ref().SetRedPointNodeData("Lobby.Shop");
			Singleton<RedPointController>.Ref().SetRedPointNodeData("Lobby.DrawCarl");
			Singleton<RedPointController>.Ref().SetRedPointNodeData("Lobby.Collect");
			Singleton<RedPointController>.Ref().SetRedPointNodeData("Lobby.AchieveTask");
			Singleton<RedPointController>.Ref().SetRedPointNodeData("Lobby.Active");
			Singleton<RedPointController>.Ref().SetRedPointNodeData("Lobby.Ranking");
			Singleton<RedPointController>.Ref().SetRedPointNodeData("Lobby.TaskOut");
		}
	}
}
