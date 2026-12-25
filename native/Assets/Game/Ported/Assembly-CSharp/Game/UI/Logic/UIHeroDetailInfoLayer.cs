// Ported from the 2.1 arm64 build (Game.UI.Logic.UIHeroDetailInfoLayer incl. <>c__DisplayClass70_0). All methods ported
// (incl. ctor field initializers).
using System;
using Tools;
using System.Collections.Generic;
using DG.Tweening;
using Game.Config;
using Game.Controller;
using Game.Manager;
using Game.Manager.RedMgr;
using Game.Model;
using Game.UI.UIMgr;
using Protocol;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace Game.UI.Logic
{
	public class UIHeroDetailInfoLayer : UICardDetailInfoLayer
	{
		public enum TabType
		{
			Info = 0,
			Story = 1,
			Voice = 2,
			RankList = 3,
			Comment = 4,
			Count = 5
		}

		public const string SwitchHeroEvent = "UIHeroDetailInfoLayer.SwitchHeroEvent";

		public const string PlayVoiceWordsEvent = "UIHeroDetailInfoLayer.PlayVoiceWordsEvent";

		public const string SyncPlayVoiceEvent = "UIHeroDetailInfoLayer.SyncPlayVoiceEvent";

		public TabType[] UnactiveEntries;

		public Color DisableColor = Color.black;

		public GameObject IllustrationLockedObj;

		public Text IllustrationLockedTips;

		public GameObject IllustrationObj;

		public Image IllustrationImg;

		public GameObject ZoomViewObj;

		public Image ZoomImg;

		public GameObject IllustrationEffect;

		public SortingGroup IllustrationSortingGrp;

		public Canvas ZoomViewSortingGrp;

		public Canvas AdditionalPanelSortingGrp;

		public GameObject AdditionalPanelObj;

		public GameObject TrialButton;

		public Button FavoriteButton;

		public Text FavoriteButtonTxt;

		public GameObject FavoriteHighlightObj;

		public GameObject SwitchButton;

		public GameObject PortraitArea;

		public Canvas DialogSortingGrp;

		public GameObject DialogBox;

		public Text VoiceWords;

		public RectTransform InfoRedPointTrans;

		public RectTransform VoiceRedPointTrans;

		public RectTransform IllustrationRedPointTrans;

		private const string ILLUSTRATION_UNLOCK_CONDITION = "illustrationUnlockStars";

		private const string DOSCALE_ZOOM_OUT_ANIM_ID = "UIHeroDetailInfoLayer.DOScale.ZoomOut.AnimID";

		private const string DOSCALE_ZOOM_IN_ANIM_ID = "UIHeroDetailInfoLayer.DOScale.ZoomIn.AnimID";

		private const string DOTXET_ANIM_ID = "UIHeroDetailInfoLayer.DOText.AnimID";

		private const float VOICE_SPEECH_RATE = 2.5f;

		private Dictionary<int, CardDetailModel.HeroVoices> _voiceDic = new Dictionary<int, CardDetailModel.HeroVoices>();

		private int _illustrationUnlockStars;

		private bool _switchOn;

		protected override string TopBarTitle
		{
			get
			{
				return LanguageMgr.LanguageUI("UI_Lobby_CardDetailInfo_Prefab_8");
			}
		}

		protected override UIMainUITopBars.StateMask TopBarStateMask
		{
			get
			{
				return UIMainUITopBars.StateMask.CommonResourceInfo | UIMainUITopBars.StateMask.BtnBack | UIMainUITopBars.StateMask.TalentStone;
			}
		}

		public override IUIView InitTabView(int tabIndex)
		{
			switch (tabIndex)
			{
			case 0:
				return UIView<UIHeroDetailInfoView>.Load(ContentTrans);
			case 1:
				return UIView<UIHeroDetailStoryView>.Load(ContentTrans);
			case 2:
				return UIView<UIHeroDetailVoiceView>.Load(ContentTrans);
			case 3:
				return UIView<UIRankView>.Load(ContentTrans);
			case 4:
				return UIView<UICardCommentView>.Load(ContentTrans);
			default:
				return null;
			}
		}

		public override bool OnTabBarPreSelected(UITabEntry entry)
		{
			return false;
		}

		protected override void OnTabSelected(UITabEntry entry)
		{
			base.OnTabSelected(entry);
			if (_bundle != null)
			{
				_bundle.PutInt("TabType", _curTabIndex);
			}
		}

		protected override CardModel.CardDetail CreateCardDetail(CardModel.BaseCard baseCard)
		{
			if (baseCard == null || baseCard.ty != CardModel.CardItemType.HeroCard)
			{
				return null;
			}
			CardModel.HeroCard heroCard = baseCard as CardModel.HeroCard;
			int skinId = 0;
			if (_bundle != null)
			{
				skinId = _bundle.GetInt("SkinID");
			}
			if (skinId == 0 || !heroCard.Exists(skinId))
			{
				skinId = SkinModel.GetCfgSkinID(heroCard.activeSkinID, heroCard.id);
			}
			CardModel cardModel = Singleton<CardModel>.Ref();
			int id = heroCard.id;
			if (skinId == 0)
			{
				skinId = heroCard.activeSkinID;
			}
			return cardModel.CreateSingleCardDetail(id, skinId, -1, 0, 1);
		}

		protected override void RefreshDetailInfo(CardModel.CardDetail cardDetail)
		{
			if (cardDetail != null)
			{
				SetName(cardDetail.name);
			}
		}

		protected override void Reset()
		{
			base.Reset();
			AudioMgr.FadeVocal(true);
			OnVoicePlayEnd();
			SetIllustrationEffectEnabled(false);
		}

		protected override void Refresh()
		{
			base.Refresh();
			bool active = _baseCard != null && _baseCard.active;
			for (int i = 0; i < UnactiveEntries.Length; i++)
			{
				SetEntryActive((int)UnactiveEntries[i], active);
			}
			SetAdditional();
			OnRefreshInfoRedPoint(Array.Empty<object>());
			OnRefreshVoiceRedPoint(Array.Empty<object>());
			OnRefreshIllustrationRedPoint(Array.Empty<object>());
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
			if (Input.touchCount < 1)
			{
				return;
			}
			Touch touch = Input.GetTouch(0);
			switch (touch.phase)
			{
			case TouchPhase.Began:
				if (EventSystem.current.currentSelectedGameObject == PortraitArea)
				{
					OnTouchBegan();
				}
				break;
			case TouchPhase.Ended:
				if (EventSystem.current.currentSelectedGameObject == PortraitArea)
				{
					OnTouchEnded();
				}
				break;
			}
		}

		private void OnTouchBegan()
		{
			DOTween.Kill("UIHeroDetailInfoLayer.DOScale.ZoomOut.AnimID");
			if (Icon != null)
			{
				Icon.transform.DOScale(0.97f * Vector3.one, 0.75f).SetEase(Ease.OutExpo).SetId("UIHeroDetailInfoLayer.DOScale.ZoomOut.AnimID");
			}
		}

		private void OnTouchEnded()
		{
			DOTween.Kill("UIHeroDetailInfoLayer.DOScale.ZoomIn.AnimID");
			if (Icon != null)
			{
				Icon.transform.DOScale(Vector3.one, 0.75f).SetEase(Ease.OutExpo).SetId("UIHeroDetailInfoLayer.DOScale.ZoomIn.AnimID");
			}
		}

		protected override void Awake()
		{
			base.Awake();
			int.TryParse(LoadConfigMgr.GetGlobalConfig("illustrationUnlockStars").value, out _illustrationUnlockStars);
			IllustrationLockedTips.text = string.Format(LanguageMgr.LanguageUI("UI_Lobby_Hero_DetailInfo_Prefab_1"), _illustrationUnlockStars);
		}

		public override void OnEnter(Intent intent)
		{
			base.OnEnter(intent);
			int sortingOrder = _uiRootCanvas.sortingOrder;
			IllustrationSortingGrp.sortingOrder = sortingOrder + 1;
			AdditionalPanelSortingGrp.sortingOrder = sortingOrder + 2;
			DialogSortingGrp.sortingOrder = sortingOrder + 3;
			ZoomViewSortingGrp.sortingOrder = sortingOrder + 5;
			Notify(_baseCard);
		}

		public override void OnExit()
		{
			base.OnExit();
			foreach (CardDetailModel.HeroVoices value in _voiceDic.Values)
			{
				if (value != null)
				{
					value.Clear();
				}
			}
			_voiceDic.Clear();
			_voiceDic = null;
			AudioMgr.FadeVocal(true);
			Notify(null);
		}

		protected void LoadIcon(string path, int skinId = 0)
		{
			base.LoadIcon(path);
			if (Icon != null)
			{
				if (_baseCard is CardModel.HeroCard heroCard && (skinId != 0 || heroCard.active))
				{
					Icon.color = Color.white;
				}
				else
				{
					Icon.color = DisableColor;
				}
			}
		}

		private static void Notify(CardModel.BaseCard baseCard)
		{
			// PORT?: the arm64 sends HeroCard.cfg's int at 0xE0, which dump.cs names Cfg_Hero_JsonData.talentStoneConsume
			int value = (baseCard is CardModel.HeroCard heroCard && heroCard.cfg != null) ? heroCard.cfg.talentStoneConsume : 0;
			UITools.DispatchMessage("UIHeroDetailInfoLayer.SwitchHeroEvent", value);
		}

		protected bool HasNewFlashCard()
		{
			if (_baseCard == null)
			{
				return false;
			}
			List<int> list = Singleton<RedPointModel>.Ref().GetRedPosListFromType(16);
			if (list != null && list.Count >= 1)
			{
				for (int i = 0; i < list.Count; i++)
				{
					Cfg_Item_JsonData itemCfg = Cfg_Item_JsonReader.GetConfig(list[i]);
					if (itemCfg != null)
					{
						Cfg_FlashCard_JsonData flashCardCfg = Cfg_FlashCard_JsonReader.GetConfig(itemCfg.para1);
						if (flashCardCfg != null && flashCardCfg.cardId == _baseCard.id)
						{
							return true;
						}
					}
				}
			}
			return Singleton<ItemModel>.Ref().GetNewAddItemNum(ItemType.FlashCard, _baseCard.id) > 0;
		}

		protected bool IsNew(RedPosType redPosType)
		{
			if (_baseCard == null)
			{
				return false;
			}
			int num;
			switch (redPosType)
			{
			case RedPosType.Skin:
				num = Singleton<RedPointModel>.Ref().GetRedPossNumFromID(17, _baseCard.id);
				if (num <= 0)
				{
					num = Singleton<RedPointModel>.Ref().GetRedPointNumFromLocal(RedPosType.Skin, _baseCard.id);
				}
				break;
			case RedPosType.Voice:
				num = Singleton<RedPointModel>.Ref().GetRedPossNumFromID(18, _baseCard.id);
				if (num <= 0)
				{
					num = Singleton<RedPointModel>.Ref().GetRedPointNumFromLocal(RedPosType.Voice, _baseCard.id);
				}
				break;
			case RedPosType.Picture:
				num = Singleton<RedPointModel>.Ref().GetRedPosDataTypeFromID(19, _baseCard.id);
				if (num <= 0)
				{
					num = Singleton<RedPointModel>.Ref().GetRedPointNumFromLocal(RedPosType.Picture, _baseCard.id);
				}
				break;
			default:
				num = 0;
				break;
			}
			return num > 0;
		}

		protected void RefreshRedPoint(RectTransform trans, bool available)
		{
			Singleton<RedPointController>.Ref().CreateRedPoint(trans, RedPointType.Img, available ? 1 : 0);
		}

		private void SetAdditional()
		{
			int trialModeDebug = 0;
			AdditionalPanelObj.SetActive(_baseCard != null && _baseCard.active);
			SetFavorite(Singleton<PlayerModel>.Ref().BaseInfo.favouriteCardId == _baseCard.id);
			int.TryParse(LoadConfigMgr.GetGlobalConfig("trialModeDebug").value, out trialModeDebug);
			bool trialEnabled;
			switch (trialModeDebug)
			{
			case 0:
				trialEnabled = true;
				break;
			case 1:
				trialEnabled = Singleton<LoginModel>.Ref().IsWhitelist() || SysPlatform.IsDebug();
				break;
			default:
				trialEnabled = false;
				break;
			}
			TrialButton.SetActive(trialEnabled);
			SwitchButton.SetActive(true);
			LoadPortrait();
		}

		private void SetFavorite(bool favorite = true)
		{
			if (FavoriteButton != null)
			{
				// the 2018 SpriteState: offset 0 = m_HighlightedSprite, 0x10 = m_DisabledSprite
				FavoriteButton.image.sprite = favorite ? FavoriteButton.spriteState.disabledSprite : FavoriteButton.spriteState.highlightedSprite;
			}
			if (FavoriteButtonTxt != null)
			{
				FavoriteButtonTxt.text = LanguageMgr.LanguageUI(favorite ? "UI_Lobby_CardDetailInfo_Prefab_28" : "UI_Lobby_CardDetailInfo_Prefab_27");
			}
			if (FavoriteHighlightObj != null)
			{
				FavoriteHighlightObj.SetActive(favorite);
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
				DOTween.Kill("UIHeroDetailInfoLayer.DOText.AnimID");
				VoiceWords.text = string.Empty;
				if (!string.IsNullOrEmpty(content))
				{
					VoiceWords.DOText(content, time / 2.5f).SetId("UIHeroDetailInfoLayer.DOText.AnimID");
				}
			}
		}

		private void LoadPortrait()
		{
			if (!(_baseCard is CardModel.HeroCard heroCard))
			{
				return;
			}
			SetIllustrationEffectEnabled(false);
			if (_switchOn)
			{
				int maxStar = heroCard.maxStar;
				SetIllustrationLocked(maxStar < _illustrationUnlockStars);
				if (maxStar < _illustrationUnlockStars)
				{
					return;
				}
				if (IsNew(RedPosType.Picture))
				{
					SetIllustrationEffectEnabled(true);
					Singleton<RedPointModel>.Ref().RemoveLocalRedPos(19, heroCard.id, heroCard.id);
					Singleton<RedPointController>.Ref().OnSyncStateRedPosProto(RedPosType.Picture, heroCard.id, heroCard.id);
				}
				IllustrationImg.sprite = UITools.LoadObject<Sprite>(heroCard.cfg.hero_illustration);
			}
			else
			{
				LoadIcon(heroCard.cfg.GetPeakPortrait(heroCard.activeSkinID), heroCard.activeSkinID);
			}
		}

		private void SetIllustrationLocked(bool locked)
		{
			if (IllustrationLockedObj != null && IllustrationLockedObj.activeSelf != locked)
			{
				IllustrationLockedObj.SetActive(locked);
			}
		}

		private void SetIllustrationEffectEnabled(bool enabled = true)
		{
			if (IllustrationEffect != null && IllustrationEffect.activeSelf != enabled)
			{
				IllustrationEffect.SetActive(enabled);
			}
		}

		public override void OnSwitchCard(bool forward)
		{
			base.OnSwitchCard(forward);
			Notify(_baseCard);
		}

		public void OnTrialClicked()
		{
			if (_baseCard is CardModel.HeroCard heroCard)
			{
				int skinId = SkinModel.GetCfgSkinID(heroCard.activeSkinID, heroCard.id);
				Singleton<PvpSceneController>.Ref().Req1501(heroCard.id, heroCard.activeSkinID, delegate
				{
					UITools.DispatchMessage("UICardDetailInfoLayer.SaveInstanceStateEvent", "SkinID", skinId);
				});
				Singleton<PlayerController>.Ref().OnReq1605(Constant.EnumGameModelType.Trial);
			}
		}

		public void OnFavoriteClicked()
		{
			Singleton<PlayerController>.Ref().OnReq1614(_baseCard.id);
		}

		public void OnSwitchClicked()
		{
			_switchOn = !_switchOn;
			IllustrationObj.SetActive(_switchOn);
			Icon.enabled = !_switchOn;
			LoadPortrait();
		}

		public void OnZoomIntoViewClicked()
		{
			if (_baseCard is CardModel.HeroCard heroCard)
			{
				ZoomViewObj.SetActive(true);
				ZoomImg.sprite = UITools.LoadObject<Sprite>(heroCard.cfg.hero_illustration);
			}
		}

		public void OnZoomOutClicked()
		{
			ZoomViewObj.SetActive(false);
		}

		public void OnDialogClicked()
		{
			CardDetailModel.HeroVoices value = null;
			if (!(_baseCard is CardModel.HeroCard heroCard))
			{
				return;
			}
			if (!_voiceDic.TryGetValue(heroCard.id, out value))
			{
				value = new CardDetailModel.HeroVoices(heroCard);
				_voiceDic.Add(heroCard.id, value);
			}
			if (value != null && value.VoiceList != null && value.VoiceList.Count > value.index)
			{
				OnVoicePlayStart(value.VoiceList[value.index]);
				UITools.DispatchMessage("UIHeroDetailInfoLayer.SyncPlayVoiceEvent");
				value.index++;
				if (value.index >= value.VoiceList.Count)
				{
					value.index = 0;
				}
			}
		}

		[EventMethod("CardController.OnRefreshSkin")]
		private void OnRefreshSkinEvent(params object[] param)
		{
			if (param != null && param.Length != 0 && param[0] is CardModel.HeroCard heroCard)
			{
				LoadIcon(heroCard.cfg.GetPeakPortrait(heroCard.activeSkinID), heroCard.activeSkinID);
			}
		}

		[EventMethod("UIHeroDetailInfoLayer.PlayVoiceWordsEvent")]
		private void OnPlayVoiceWordsEvent(params object[] param)
		{
			if (param != null && param.Length != 0)
			{
				bool playing = (bool)param[0];
				string content = (param.Length > 1) ? (param[1] as string) : string.Empty;
				float time = (param.Length >= 3) ? ((float)param[2]) : 0f;
				SetDialogState(playing, content, time);
			}
		}

		[EventMethod("PlayerController.FavouriteHeroChanged")]
		private void OnFavouriteHeroChanged(params object[] param)
		{
			int cardId = (param != null && param.Length != 0) ? ((int)param[0]) : 0;
			if (_baseCard != null && _baseCard.id == cardId)
			{
				SetFavorite(true);
			}
		}

		[EventMethod("CollectingController.RefreshFlashRedPointEvent", "CardController.RefreshSkinRedPoint", "CollectingController.RefreshVoiceRedPoint")]
		protected void OnRefreshInfoRedPoint(params object[] param)
		{
			if (InfoRedPointTrans != null)
			{
				RefreshRedPoint(InfoRedPointTrans, IsNew(RedPosType.Skin) || IsNew(RedPosType.Picture));
			}
		}

		[EventMethod("CollectingController.RefreshVoiceRedPoint")]
		private void OnRefreshVoiceRedPoint(params object[] param)
		{
			if (VoiceRedPointTrans != null)
			{
				RefreshRedPoint(VoiceRedPointTrans, IsNew(RedPosType.Voice));
			}
		}

		[EventMethod("CollectingController.RefreshVoiceRedPoint")]
		private void OnRefreshIllustrationRedPoint(params object[] param)
		{
			if (IllustrationRedPointTrans != null)
			{
				RefreshRedPoint(IllustrationRedPointTrans, IsNew(RedPosType.Picture));
			}
		}
	}
}
