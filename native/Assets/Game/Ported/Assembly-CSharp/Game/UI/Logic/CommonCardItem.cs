// Ported from the 2.1 arm64 build (Game.UI.Logic.CommonCardItem). All methods ported.
using System;
using DG.Tweening;
using Game.Config;
using Game.Manager;
using Game.Manager.RedMgr;
using Game.Model;
using TMPro;
using Tools;
using UnityEngine;
using UnityEngine.UI;

namespace Game.UI.Logic
{
	public class CommonCardItem : CommonCardBase
	{
		public float _cardRarePosY = -29.6f;

		private Vector2 _halfVector2 = new Vector2(0.5f, 0.5f);

		private const string UpgradeBarAnimPath = "UI_Lobby_Card_ProgressBarFlowEffect_NoMask";

		private const string LableFXPath = "UI_Lobby_Basic_LableFX";

		private const string BackgroundIconPath = "UI_Lobby_Basic_IconBG";

		private const string CARD_INCREASE_VFX = "CardIncrease_vfx";

		public const string DEFAULT_TALENT_ICON = "UI_Common_Talent_SmallIconDefault";

		public Image Background;

		public Button Button;

		public Image ImgButton;

		public Image ImgSelectBg;

		public Image ImgBg;

		public Image ImgFrameBg;

		public Image ImgIcon;

		public TextMeshProUGUI TextName;

		public RectTransform TranStar;

		public TextMeshProUGUI TextStar;

		public Image ImgCardRare;

		public TextMeshProUGUI TextLv;

		public TextMeshProUGUI TextLvName;

		public RectTransform TranMask;

		public RectTransform TranMaskSmall;

		public RectTransform TranProcress;

		public RectTransform TranShowProcress;

		public RectTransform TranHideProcress;

		public Image ImgProcressFull;

		private RecycleAsset AnimProcressFull;

		public Image ImgProcress;

		public Transform ProgressAddedEffectTrans;

		public Image ImgProcressLevelUp;

		public RectTransform ImgProcressBg;

		public TextMeshProUGUI TextProcressA;

		public TextMeshProUGUI TextProcress;

		public TextMeshProUGUI TextNotLvUp;

		public RectTransform TranNum;

		public TextMeshProUGUI TextNum;

		public Text TxtTypeName;

		public Image ImgBack;

		public GameObject PanelCardNum;

		public TextMeshProUGUI TextCardNum;

		public Image ImgNew;

		public TextMeshProUGUI TextNew;

		public RectTransform RedPointTrans;

		public Image ImgTask;

		public Image ImgMask;

		public Text TxtItemName;

		public GameObject TalentObj;

		public GameObject TalentProgressObj;

		public Text TxtTalentProgress;

		public Image TalentIcon;

		public Vector2 DefaultRect = new Vector2(170f, 135f);

		private string _heroUID;

		private int _id;

		private int _extraValue;

		private CardModel.CardItemType _ty;

		private Action<CommonCardItem> _clickAction;

		private Action<CommonCardItem> _longClickAction;

		private Action<CommonCardItem> _longClickCancelAction;

		private CardModel.BaseCard _baseCard;

		private bool _isShowAwardNum;

		private int _awardNum;

		private int _fullLv = -1;

		private int _skinID = -1;

		private int _flashCard = -1;

		private int _talentID = -1;

		private bool _isUnActive;

		private bool _grayIfUnActive;

		private bool _isShowProgress;

		private bool _isLongClick;

		private readonly float _maxProgressWidth = 148f;

		private bool _isGray;

		private bool _ignoreRedPoint = true;

		private Color _defaultColor = new Color(1f, 1f, 1f, 1f);

		private Color _garyColor = new Color(0.4314f, 0.4314f, 0.4314f, 0.7059f);

		private Color _textDefaultColor = new Color(1f, 1f, 1f, 1f);

		private Color _textStarDefaultColor = new Color(1f, 0.976f, 0.584f, 1f);

		private Color _textLvNameDefaultColor = new Color(0.298f, 0.098f, 0f, 1f);

		private Color _textGaryColor = new Color(1f, 1f, 1f, 0.275f);

		private string _imgCardRareSpritePath = string.Empty;

		private string _imgFrameBgSpritePath = string.Empty;

		private string _imgIconSpritePath = string.Empty;

		private const string IMG_TASK_PATH = "UI_Common_Icon_Coupon_Task1";

		private RecycleAsset NewEffectObj;

		private int _redType = -1;

		private bool _isShowNewCard;

		private bool _isFull;

		public bool _autoRefreshTalent = true;

		private Vector2 _defaultTalentPos = Vector2.zero;

		public int NeedNum;

		public int CurNum;

		private Color _imgCardRareOutLineColor;

		public int ExtraData { get; set; }

		public int ItemID { get; set; }

		public int AwardSelectId { get; set; }

		private int FlashCardType
		{
			get
			{
				if (_flashCard != -1)
				{
					return FlashCardModel.GetTypeByItemID(_flashCard);
				}
				if (_baseCard != null)
				{
					return _baseCard.flashCardType;
				}
				return 0;
			}
		}

		private void Awake()
		{
			_isUnActive = false;
			_grayIfUnActive = true;
			_isShowProgress = false;
			if (TalentObj != null)
			{
				_defaultTalentPos = (TalentObj.transform as RectTransform).anchoredPosition;
			}
			UITools.ReceiveMessage("CollectingController.UseItemEvent", OnUseItemEvent);
			UITools.ReceiveMessage("CollectingController.CollectionItemActivetedEvent", OnCollectionItemActivetedEvent);
			UITools.ReceiveMessage("CollectingController.CollectionItemRelockedEvent", OnCollectionItemRelockedEvent);
			UITools.ReceiveMessage("CardController.CardOverFlowConvertSuccessEvent", OnCardOverFlowConvertSuccessEvent);
		}

		private void OnDestroy()
		{
			UITools.RemoveMessage("CollectingController.UseItemEvent", OnUseItemEvent);
			UITools.RemoveMessage("CollectingController.CollectionItemActivetedEvent", OnCollectionItemActivetedEvent);
			UITools.RemoveMessage("CollectingController.CollectionItemRelockedEvent", OnCollectionItemRelockedEvent);
			UITools.RemoveMessage("CardController.CardOverFlowConvertSuccessEvent", OnCardOverFlowConvertSuccessEvent);
			DOTween.Kill(this);
		}

		public override void OnReset()
		{
			base.OnReset();
			Button.interactable = true;
			((RectTransform)base.transform).pivot = _halfVector2;
			((RectTransform)base.transform).anchorMax = _halfVector2;
			((RectTransform)base.transform).anchorMin = _halfVector2;
			DOTween.Kill(this);
			SetGameObjectActive(ImgSelectBg.gameObject, false);
			SetGameObjectActive(TranProcress.gameObject, false);
			SetGameObjectActive(TranNum.gameObject, false);
			SetGameObjectActive(PanelCardNum, false);
			SetGameObjectActive(ImgBg.gameObject, true);
			SetGameObjectActive(TranMaskSmall.gameObject, false);
			SetGameObjectActive(ImgBack.gameObject, false);
			SetGameObjectActive(Background.gameObject, false);
			if (AnimProcressFull != null)
			{
				AnimProcressFull.DoRecycle();
				AnimProcressFull = null;
			}
			AwardSelectId = 0;
			_isShowAwardNum = false;
			_isUnActive = false;
			_clickAction = null;
			_longClickAction = null;
			_longClickCancelAction = null;
			_autoRefreshTalent = true;
			_grayIfUnActive = true;
			_isShowProgress = false;
			_ignoreRedPoint = true;
			_fullLv = -1;
			_skinID = -1;
			_flashCard = -1;
			_talentID = -1;
			_isFull = false;
			ImgButton.raycastTarget = true;
			ImgCardRare.rectTransform.anchoredPosition = new Vector2(ImgCardRare.rectTransform.anchoredPosition.x, 0f);
			TextLvName.text = LanguageMgr.LanguageUI("ui_lobby_card_6");
			HideLv(false);
			((RectTransform)base.transform).sizeDelta = DefaultRect;
			SetGameObjectActive(TalentObj, false);
			SetGameObjectActive(TalentProgressObj, false);
			TxtTalentProgress.text = string.Empty;
			if (TalentObj != null)
			{
				RectTransform rectTransform = TalentObj.transform as RectTransform;
				rectTransform.anchoredPosition = _defaultTalentPos;
				rectTransform.localScale = Vector3.one;
			}
			_redType = -1;
			HideNewSign();
			HideTaskImg();
			SetSpecLocalScale(1f, 1f);
		}

		public override void OnRecycle()
		{
			base.OnRecycle();
			SetGray(false);
		}

		public override CardModel.BaseCard GetBaseCard()
		{
			return _baseCard;
		}

		public override void EnableTouch(bool enable)
		{
			ImgButton.raycastTarget = enable;
		}

		public void SetExtraValue(int extraValue)
		{
			_extraValue = extraValue;
		}

		public int GetExtraValue()
		{
			return _extraValue;
		}

		public int GetID()
		{
			return _id;
		}

		public void SetLv(int lv)
		{
			_fullLv = lv;
		}

		public int GetFullLv()
		{
			return _fullLv;
		}

		public string GetHeroUID()
		{
			return _heroUID;
		}

		public CardModel.CardItemType GetTy()
		{
			return _ty;
		}

		public void SetUnActive(bool isUnActive)
		{
			_isUnActive = isUnActive;
		}

		public void SetGrayIfUnActive(bool grayIfUnActive = true)
		{
			_grayIfUnActive = grayIfUnActive;
		}

		public void SetShowAwardNum(bool isShowNum, int num = 0)
		{
			_isShowAwardNum = isShowNum;
			_awardNum = num;
			UpdateAwardNum();
		}

		public void SetTypeName(ItemType itemType)
		{
			string text = (itemType == ItemType.FlashCard) ? LanguageMgr.LanguageUI("UI_Common_Award_Tip06") : "";
			TxtTypeName.text = text;
			SetGameObjectActive(TranNum.gameObject, !string.IsNullOrEmpty(text));
		}

		public void SetItemName(string str)
		{
			TxtItemName.text = str;
		}

		public void SetShowCardNum(int num)
		{
			PanelCardNum.SetActive(true);
			TextCardNum.text = string.Format("+{0}", num);
		}

		public void SetAutoRefreshTalent(bool autoRefreshTalent)
		{
			_autoRefreshTalent = autoRefreshTalent;
		}

		public void ShowHearAndEquipData(int itemId, int num)
		{
			ItemID = itemId;
			SetShowCardNum(num);
		}

		public void IgnoreRedPoint(bool ignore = true)
		{
			_ignoreRedPoint = ignore;
		}

		public void Init(int id, int lv = -1, int skinID = -1, int flashCard = -1, int talentID = -1)
		{
			_id = id;
			if (lv != -1)
			{
				_fullLv = lv;
			}
			if (skinID != -1)
			{
				_skinID = skinID;
			}
			if (flashCard != -1)
			{
				_flashCard = flashCard;
			}
			if (talentID != -1)
			{
				_talentID = talentID;
			}
			_baseCard = Singleton<CardModel>.Ref().GetBaseCard(id);
			if (_baseCard == null)
			{
				InitByItemID(id);
				if (_baseCard == null)
				{
					return;
				}
			}
			FullUI();
		}

		public void Init(string uid, int lv = -1, int flashCard = -1, int talentID = -1)
		{
			_heroUID = uid;
			if (lv != -1)
			{
				_fullLv = lv;
			}
			if (flashCard != -1)
			{
				_flashCard = flashCard;
			}
			if (talentID != -1)
			{
				_talentID = talentID;
			}
			_baseCard = Singleton<CardModel>.Ref().Get(uid);
			if (_baseCard != null)
			{
				FullUI();
			}
		}

		public void Init(int id, int initNum, int addedNum, bool animated = true, bool withLvlupArrow = true, float delayTime = 0f, float animTime = 0.5f, Action onAnimCompleted = null)
		{
			_baseCard = Singleton<CardModel>.Ref().GetBaseCard(id);
			if (_baseCard == null)
			{
				_baseCard = Singleton<CardModel>.Ref().GetBaseCardByItemID(id);
				if (_baseCard == null)
				{
					return;
				}
			}
			FullUI();
			int customNum = (animated ? 0 : addedNum) + initNum;
			SetGameObjectActive(TranProcress.gameObject, true);
			SetCardRarityPosition();
			FullUIProgress(customNum, false);
			if (animated)
			{
				DoProcressWithAnimation(initNum, GetCardLvlUpConsumeNum(), addedNum, withLvlupArrow, delayTime, animTime, onAnimCompleted);
			}
		}

		private void SetNewText()
		{
			SetTextVal(TextNew, LanguageMgr.LanguageUI("UI_NewMainUI_NewRedPoint"));
		}

		public void SetBackground()
		{
			if (Background != null)
			{
				Background.sprite = AssetBundleManager.Instance.LoadAsset<Sprite>(LoadConfigMgr.GetResourceCode("UI_Lobby_Basic_IconBG"));
			}
			SetGameObjectActive(Background.gameObject, true);
			SetSpecLocalScale(0.9f, 0.85f);
		}

		private void SetSpecLocalScale(float scale = 1f, float frameScale = 1f)
		{
			if (!(ImgBg == null) && !(ImgIcon == null) && !(ImgFrameBg == null) && !(TranStar == null))
			{
				ImgBg.transform.localScale = Vector3.one * scale;
				ImgIcon.transform.localScale = Vector3.one * frameScale;
				ImgFrameBg.transform.localScale = Vector3.one * scale;
				TranStar.transform.localPosition = (scale.Equals(1f) ? new Vector3(62.5f, 71f, 0f) : new Vector3(56f, 65f, 0f));
				TranStar.transform.localScale = Vector3.one * scale;
			}
		}

		private void SetCardRarityPosition()
		{
			if (!Mathf.Approximately(ImgCardRare.rectTransform.anchoredPosition.y, _cardRarePosY))
			{
				ImgCardRare.rectTransform.anchoredPosition = new Vector2(ImgCardRare.rectTransform.anchoredPosition.x, _cardRarePosY);
			}
		}

		public void InitByItemID(int itemID)
		{
			Cfg_Item_JsonData value = null;
			(Singleton<CfgMgr>.Ref().GetFile("Cfg_Item_Json.json") as Cfg_Item_JsonReader).DataInFile.TryGetValue(itemID, out value);
			if (value != null)
			{
				Init(value.para1, -1, -1, -1, -1);
			}
		}

		public void HideRarity()
		{
			SetGameObjectActive(ImgCardRare.gameObject, false);
		}

		public void HideLv(bool hide = true)
		{
			SetGameObjectActive(TextLv.gameObject, !hide);
			SetGameObjectActive(TextLvName.gameObject, !hide);
		}

		public void HideProgressLevelUpIcon(bool hide = true)
		{
			SetGameObjectActive(ImgProcressLevelUp.gameObject, !hide);
		}

		public void ShowStar()
		{
			SetGameObjectActive(TranStar.gameObject, true);
		}

		public void HideStar()
		{
			SetGameObjectActive(TranStar.gameObject, false);
		}

		public void SetMask()
		{
			SetGray(true);
		}

		public void SetMaskSmall()
		{
			SetGray(true);
			TranMaskSmall.gameObject.SetActive(true);
		}

		public void SetGray(bool isGray)
		{
			if (_isGray != isGray)
			{
				_isGray = isGray;
				if (isGray)
				{
					SetGameObjectActive(ImgNew.gameObject, false);
					SetGameObjectActive(TranStar.gameObject, false);
				}
				SetGameObjectActive(ImgMask.gameObject, _isGray);
			}
		}

		public void ShowProgress(bool animated = true)
		{
			_isShowProgress = true;
			SetGameObjectActive(TranProcress.gameObject, _isShowProgress);
			if (_isShowProgress)
			{
				SetCardRarityPosition();
			}
			SetGray(_isUnActive && _grayIfUnActive);
			if (_isUnActive)
			{
				DoNotActive();
			}
			else
			{
				FullUIProgress(-1, animated);
			}
		}

		public void ShowProgressWithAnim(out Image imgProcressOut, out Image imgFullProcressOut, out Transform progressAddedEffectTrans, out RectTransform tranNumOut, out TextMeshProUGUI textProcressOut)
		{
			progressAddedEffectTrans = ProgressAddedEffectTrans;
			imgProcressOut = (_isFull ? ImgProcressFull : ImgProcress);
			imgFullProcressOut = ImgProcressFull;
			tranNumOut = TranNum;
			textProcressOut = TextProcressA;
		}

		public void SetSelectState(bool sState)
		{
			ImgSelectBg.gameObject.SetActive(sState);
		}

		public void SetFlipAnim()
		{
			DOTween.Sequence().Insert(0f, base.transform.DOLocalRotate(new Vector3(0f, 90f, 0f), 0.2f)).InsertCallback(0f, delegate
			{
				ImgBack.gameObject.SetActive(true);
			}).Insert(0f, base.transform.DOLocalRotate(new Vector3(0f, 180f, 0f), 0.3f))
				.SetEase(Ease.OutQuad);
		}

		public void SetFlip()
		{
			ImgBack.gameObject.SetActive(true);
		}

		private void UpdateAwardNum()
		{
			SetGameObjectActive(TranNum.gameObject, _isShowAwardNum);
			if (_isShowAwardNum)
			{
				TextNum.text = string.Format("x{0}", _awardNum);
			}
		}

		private void FullUI()
		{
			_ty = _baseCard.ty;
			switch (_baseCard.ty)
			{
			case CardModel.CardItemType.HeroCard:
				FullUIHero();
				break;
			case CardModel.CardItemType.EquipCard:
				FullUIEquip();
				break;
			case CardModel.CardItemType.ItemCard:
				FullUIItem();
				break;
			}
			SetNewText();
		}

		private void FullUIProgress(int customNum = -1, bool animated = true)
		{
			if (_baseCard == null)
			{
				return;
			}
			_ty = _baseCard.ty;
			switch (_baseCard.ty)
			{
			case CardModel.CardItemType.HeroCard:
				FullUIProgressHero(customNum, animated);
				break;
			case CardModel.CardItemType.EquipCard:
			case CardModel.CardItemType.ItemCard:
				// PORT?: the original sends equip cards to FullUIProgressItem too (FullUIProgressEquip is never called here).
				FullUIProgressItem();
				break;
			}
		}

		private void FullCardRare(int rare)
		{
			SetGameObjectActive(ImgCardRare.gameObject, true);
			if (_imgCardRareSpritePath != LoadConfigMgr.GetResourceCode(Constant.ImgCardRarePaths[rare - 1]))
			{
				_imgCardRareSpritePath = LoadConfigMgr.GetResourceCode(Constant.ImgCardRarePaths[rare - 1]);
				SetSprite(ImgCardRare, _imgCardRareSpritePath);
			}
			SetTextLevelOuline(rare);
		}

		private void SetTextLevelOuline(int rare)
		{
			if (_imgCardRareOutLineColor != Constant.ImgCardRareColor[rare - 1])
			{
				_imgCardRareOutLineColor = Constant.ImgCardRareColor[rare - 1];
				TextLv.outlineColor = _imgCardRareOutLineColor;
				TextLvName.color = _imgCardRareOutLineColor;
			}
		}

		private void FullUIProgressHero(int customNum = -1, bool animated = true)
		{
			CardModel.HeroCard heroCard = _baseCard as CardModel.HeroCard;
			SetGameObjectActive(TranHideProcress.gameObject, false);
			SetGameObjectActive(TranShowProcress.gameObject, true);
			if (customNum == -1)
			{
				ItemModel.Item item = Singleton<ItemModel>.Ref().GetItem(heroCard.cfgLvUp.consumeId1);
				customNum = (item != null) ? item.num : 0;
			}
			customNum = Mathf.Max(0, customNum);
			DoProcress(customNum, heroCard.cfgLvUp.consumeNum1, -1f, animated);
			if (animated)
			{
				AddUpgradeBarAnim(heroCard.cfgLvUp.consumeId1, heroCard.cfgLvUp.consumeNum1, heroCard.cfgLvUp.consumeId2, heroCard.cfgLvUp.consumeNum2, heroCard.cfgLvUp.needCardTotalLevel);
			}
		}

		private void FullUIProgressEquip(int customNum = -1, bool animated = true)
		{
			CardModel.EquipCard equipCard = _baseCard as CardModel.EquipCard;
			SetGameObjectActive(TranHideProcress.gameObject, false);
			SetGameObjectActive(TranShowProcress.gameObject, true);
			if (customNum == -1)
			{
				ItemModel.Item item = Singleton<ItemModel>.Ref().GetItem(equipCard.cfgLvUp.consumeId1);
				customNum = (item != null) ? item.num : 0;
			}
			customNum = Mathf.Max(0, customNum);
			DoProcress(customNum, equipCard.cfgLvUp.consumeNum1, -1f, animated);
			if (animated)
			{
				AddUpgradeBarAnim(equipCard.cfgLvUp.consumeId1, equipCard.cfgLvUp.consumeNum1, equipCard.cfgLvUp.consumeId2, equipCard.cfgLvUp.consumeNum2, equipCard.cfgLvUp.needCardTotalLevel);
			}
		}

		private void FullUIProgressItem()
		{
			SetGameObjectActive(TranHideProcress.gameObject, true);
			SetGameObjectActive(TranShowProcress.gameObject, false);
			SetTextVal(TextNotLvUp, LanguageMgr.LanguageUI("ui_lobby_card_4"));
		}

		private void DoNotActive()
		{
			SetGameObjectActive(TranHideProcress.gameObject, true);
			SetGameObjectActive(TranShowProcress.gameObject, false);
			SetGameObjectActive(TranStar.gameObject, false);
			SetTextVal(TextNotLvUp, LanguageMgr.LanguageUI("ui_lobby_card_2"));
		}

		private void DoProcressIncVfx(Image imgBarEffect, int num, int needNum, float fillAmount = -1f)
		{
			if (!(imgBarEffect != null))
			{
				return;
			}
			int num2 = Mathf.Clamp(num, 0, needNum);
			NeedNum = needNum;
			_isFull = num >= needNum;
			CurNum = num;
			if (num < needNum)
			{
				if (fillAmount < 0f)
				{
					fillAmount = (float)num2 / (float)needNum;
				}
				imgBarEffect.fillAmount = fillAmount;
			}
			else
			{
				imgBarEffect.fillAmount = 1f;
			}
		}

		private void DoProcressTextIncVfx()
		{
			DOTween.Sequence().Append(TextProcressA.transform.DOScale(1.3f, 0.065f)).Append(TextProcressA.transform.DOScale(1f, 0.065f));
		}

		private void DoProcress(int num, int needNum, float fillAmount = -1f, bool withLvlUpArrow = true)
		{
			float y = TextProcressA.rectTransform.anchoredPosition.y;
			SetGameObjectActive(TextProcress.gameObject, true);
			SetTextVal(TextProcressA, string.Format("{0}", num));
			TextProcressA.alignment = TextAlignmentOptions.Right;
			if (needNum != -1)
			{
				SetTextVal(TextProcress, string.Format("/{0}", needNum));
				ImgProcressFull.color = Color.white;
			}
			else
			{
				SetTextVal(TextProcress, "/Max");
				ImgProcressFull.color = Color.clear;
			}
			TextProcressA.rectTransform.anchoredPosition = new Vector2(-108f, y);
			int num2 = Mathf.Clamp(num, 0, needNum);
			// PORT?: the original builds this size and never applies it (no set_sizeDelta follows).
			_ = new Vector2(_maxProgressWidth * (float)num2 / (float)needNum, ImgProcressFull.rectTransform.sizeDelta.y);
			_isFull = num >= needNum;
			NeedNum = needNum;
			CurNum = num;
			SetGameObjectActive(ImgProcressFull.gameObject, num >= needNum);
			SetGameObjectActive(ImgProcress.gameObject, num < needNum);
			SetGameObjectActive(ImgProcressLevelUp.gameObject, num >= needNum && needNum != -1 && withLvlUpArrow);
			if (num < needNum)
			{
				ImgProcress.fillAmount = ((fillAmount < 0f) ? ((float)num2 / (float)needNum) : fillAmount);
			}
		}

		private void AddUpgradeBarAnim(int consumeId1, int consumeNum1, int consumeId2, int consumeNum2, int needTotalLv)
		{
			if (consumeNum1 != -1)
			{
				bool flag = CheckConsume(consumeId1, consumeNum1) & CheckConsume(consumeId2, consumeNum2) & Singleton<CardModel>.Ref().CheckNeedCardTotalLevel(needTotalLv);
				SetGameObjectActive(ImgProcressLevelUp.gameObject, flag);
				if (AnimProcressFull != null)
				{
					SetGameObjectActive(AnimProcressFull.gameObject, flag);
				}
				else if (flag)
				{
					AssetBundleManager.Instance.LoadPrefabAsync<RecycleAsset>(LoadConfigMgr.GetResourceCode("UI_Lobby_Card_ProgressBarFlowEffect_NoMask"), delegate(RecycleAsset asset)
					{
						AnimProcressFull = asset;
						UITools.AddChildToParent(ImgProcressFull.transform, AnimProcressFull.transform);
						(AnimProcressFull.transform as RectTransform).anchoredPosition3D = Vector3.zero;
					});
				}
			}
			else if (AnimProcressFull != null)
			{
				SetGameObjectActive(AnimProcressFull.gameObject, false);
			}
		}

		public void DoProcressWithAnimation(int num, int incrementVal, bool withLvlupArrow = true, float delayTime = 0f, float animTime = 0.5f, Action onAnimCompleted = null)
		{
			DoProcressWithAnimation(num, GetCardLvlUpConsumeNum(), incrementVal, withLvlupArrow, delayTime, animTime, onAnimCompleted);
		}

		public void DoProcressWithAnimation(int num, int needNum, int incrementVal, bool withLvlupArrow = true, float delayTime = 0f, float animTime = 0.5f, Action onAnimCompleted = null)
		{
			Image imgBarEffect = null;
			UICommonCardFlowEffect commonCardFlowEffect = null;
			float curValue;
			int lastValue;
			Debug.LogWarning(string.Format("DoProcressWithAnimation num:{0},needNum:{1},incrementVal:{2}", num, needNum, incrementVal));
			if (needNum <= 0)
			{
				needNum = -1;
			}
			// PORT?: both clamps' results are discarded in the original; the tween still runs from num to num + incrementVal.
			Mathf.Clamp(num, 0, needNum);
			int num2 = incrementVal + num;
			Mathf.Clamp(num2, 0, needNum);
			CreateProgressBarAnim(ProgressAddedEffectTrans, out imgBarEffect, out commonCardFlowEffect);
			curValue = num;
			lastValue = (int)curValue;
			DOTween.Kill(this);
			DOTween.To(() => curValue, delegate(float x)
			{
				curValue = x;
			}, num2, animTime).SetEase(Ease.Linear).SetDelay(delayTime)
				.SetTarget(this)
				.OnUpdate(delegate
				{
					float fillAmount = curValue / (float)needNum;
					int num3 = Mathf.CeilToInt(curValue);
					DoProcress(num3, needNum, fillAmount, withLvlupArrow);
					DoProcressIncVfx(imgBarEffect, (int)curValue, needNum, fillAmount);
					if (lastValue != num3)
					{
						lastValue = num3;
						DoProcressTextIncVfx();
					}
				})
				.OnStart(delegate
				{
					if (imgBarEffect != null)
					{
						imgBarEffect.fillAmount = curValue / (float)needNum;
						imgBarEffect.gameObject.SetActive(true);
						if (commonCardFlowEffect != null)
						{
							commonCardFlowEffect.Play();
						}
					}
				})
				.OnComplete(delegate
				{
					if (imgBarEffect != null)
					{
						if (commonCardFlowEffect != null)
						{
							commonCardFlowEffect.Stop();
						}
						imgBarEffect.gameObject.SetActive(false);
					}
					if (onAnimCompleted != null)
					{
						onAnimCompleted();
					}
				});
		}

		private int GetCardLvlUpConsumeNum()
		{
			if (_baseCard == null)
			{
				return -1;
			}
			switch (_baseCard.ty)
			{
			case CardModel.CardItemType.HeroCard:
				return (_baseCard as CardModel.HeroCard).cfgLvUp.consumeNum1;
			case CardModel.CardItemType.EquipCard:
				return (_baseCard as CardModel.EquipCard).cfgLvUp.consumeNum1;
			default:
				return -1;
			}
		}

		private static void CreateProgressBarAnim(Transform parent, out Image imgBar, out UICommonCardFlowEffect commonCardFlowEffect)
		{
			imgBar = null;
			commonCardFlowEffect = null;
			RecycleAsset recycleAsset = AssetBundleManager.Instance.LoadPrefab<RecycleAsset>(LoadConfigMgr.GetResourceCode("CardIncrease_vfx"));
			if (recycleAsset != null)
			{
				UITools.AddChildToParent(parent, recycleAsset.transform);
				(recycleAsset.transform as RectTransform).anchoredPosition3D = Vector3.zero;
				commonCardFlowEffect = recycleAsset.GetComponentInChildren<UICommonCardFlowEffect>();
				imgBar = recycleAsset.GetComponentInChildren<Image>();
				imgBar.gameObject.SetActive(false);
			}
		}

		public void RefreshImgFrameBg(int colorTy = 0)
		{
			int flashCardType = FlashCardType;
			string text = (colorTy >= 1) ? FlashCardModel.SmallCardFront(colorTy, flashCardType) : FlashCardModel.CardFront("Equip", flashCardType, "Small");
			if (_imgFrameBgSpritePath != text)
			{
				_imgFrameBgSpritePath = text;
				SetSprite(ImgFrameBg, text);
			}
		}

		private void FullUIHero()
		{
			CardModel.HeroCard heroCard = _baseCard as CardModel.HeroCard;
			SetGameObjectActive(ImgCardRare.gameObject, true);
			SetGameObjectActive(ImgBg.gameObject, true);
			SetGameObjectActive(TranStar.gameObject, true);
			HideLv(false);
			SetTextVal(TextName, heroCard.cfg.hero_name);
			SetTextVal(TextStar, heroCard.star.ToString());
			SetTextVal(TextLv, ((_fullLv != -1) ? _fullLv : heroCard.lv).ToString());
			RefreshImgFrameBg(heroCard.colorTy);
			FullCardRare(heroCard.cfg.rare);
			int skinID = (_skinID != -1) ? _skinID : heroCard.activeSkinID;
			string battleSettlementIcon = heroCard.cfg.GetBattleSettlementIcon(skinID);
			if (_imgIconSpritePath != battleSettlementIcon)
			{
				_imgIconSpritePath = battleSettlementIcon;
				SetSprite(ImgIcon, battleSettlementIcon);
			}
			SetTalent((_talentID != -1) ? _talentID : heroCard.inUseTalentID);
		}

		private void FullUIEquip()
		{
			CardModel.EquipCard equipCard = _baseCard as CardModel.EquipCard;
			SetGameObjectActive(ImgCardRare.gameObject, true);
			SetGameObjectActive(ImgBg.gameObject, true);
			SetGameObjectActive(TranStar.gameObject, true);
			SetGameObjectActive(TalentObj, false);
			HideLv(true);
			SetTextVal(TextName, equipCard.cfgSkill.name);
			SetTextVal(TextStar, equipCard.star.ToString());
			FullCardRare(equipCard.cfg.rare);
			string text = FlashCardModel.CardFront("Equip", FlashCardType, "Small");
			if (_imgFrameBgSpritePath != text)
			{
				_imgFrameBgSpritePath = text;
				SetSprite(ImgFrameBg, text);
			}
			if (_imgIconSpritePath != equipCard.cfgItem.icon)
			{
				_imgIconSpritePath = equipCard.cfgItem.icon;
				SetSprite(ImgIcon, equipCard.cfgItem.icon);
			}
		}

		private void FullUIItem()
		{
			CardModel.ItemCard itemCard = _baseCard as CardModel.ItemCard;
			if (itemCard == null)
			{
				return;
			}
			SetTextVal(TextName, itemCard.cfg.itemName);
			SetTextVal(TextStar, itemCard.star.ToString());
			SetGameObjectActive(ImgCardRare.gameObject, false);
			SetGameObjectActive(TranStar.gameObject, true);
			SetGameObjectActive(ImgBg.gameObject, false);
			SetGameObjectActive(TalentObj, false);
			string text = FlashCardModel.CardFront("Item", FlashCardType, "Small");
			if (_imgFrameBgSpritePath != text)
			{
				_imgFrameBgSpritePath = text;
				SetSprite(ImgFrameBg, text);
			}
			if (_imgIconSpritePath != itemCard.cfg.icon)
			{
				_imgIconSpritePath = itemCard.cfg.icon;
				SetSprite(ImgIcon, itemCard.cfg.icon);
			}
		}

		private void SetGameObjectActive(GameObject go, bool isActive = true)
		{
			if (go == null)
			{
				return;
			}
			if (isActive)
			{
				if (!go.activeSelf)
				{
					go.SetActive(true);
				}
			}
			else if (go.activeSelf)
			{
				go.SetActive(false);
			}
		}

		private void SetTextVal(TextMeshProUGUI text, string val)
		{
			if (text.text.CompareTo(val) != 0)
			{
				text.text = val;
			}
		}

		private void SetSprite(Image img, string imgPath)
		{
			Sprite value = null;
			if (!Singleton<CardModel>.Ref().SpriteCaches.TryGetValue(imgPath, out value))
			{
				value = AssetBundleManager.Instance.LoadAsset<Sprite>(imgPath);
				Singleton<CardModel>.Ref().SpriteCaches.Add(imgPath, value);
			}
			if (img != null)
			{
				img.sprite = value;
			}
		}

		public void SetTalentActive(bool active = true)
		{
			SetGameObjectActive(TalentObj, active);
		}

		public void SetTalentPositionOffset(Vector2 offset, float scaleFactor = 1f)
		{
			if (!(TalentObj == null))
			{
				RectTransform rectTransform = TalentObj.transform as RectTransform;
				rectTransform.anchoredPosition = _defaultTalentPos + offset;
				rectTransform.localScale = scaleFactor * Vector3.one;
			}
		}

		public void ShowTalentProgress(bool show = true)
		{
			SetGameObjectActive(TalentProgressObj, show);
		}

		private void SetTalent(int talentID)
		{
			if (_baseCard == null)
			{
				SetGameObjectActive(TalentObj, false);
				return;
			}
			bool flag = _baseCard.ty == CardModel.CardItemType.HeroCard;
			SetGameObjectActive(TalentObj, flag);
			if (flag)
			{
				if (TxtTalentProgress != null)
				{
					// REVIVAL: one line (see UIHeroDetailInfoView)
					TxtTalentProgress.horizontalOverflow = HorizontalWrapMode.Overflow;
					TxtTalentProgress.text = string.Format("{0}/{1}", Singleton<TalentModel>.Ref().GetHeroLearnedTalentNum(_baseCard.id), TalentModel.GetHeroMaxTalentNum(_baseCard.id));
				}
				SetTalentIcon(talentID);
			}
		}

		public void SetTalentIcon(int talentID)
		{
			string imgPath;
			if (talentID >= 1)
			{
				Cfg_HeroTalent_JsonData config = Cfg_HeroTalent_JsonReader.GetConfig(talentID);
				imgPath = (config != null) ? config.icon_small : null;
			}
			else
			{
				imgPath = LoadConfigMgr.GetResourceCode("UI_Common_Talent_SmallIconDefault");
			}
			SetSprite(TalentIcon, imgPath);
		}

		public void SetClickAction(Action<CommonCardItem> action)
		{
			_clickAction = action;
		}

		public void SetLongClickAction(Action<CommonCardItem> action)
		{
			_longClickAction = action;
		}

		public void SetLongClickCancelAction(Action<CommonCardItem> action)
		{
			_longClickCancelAction = action;
		}

		public void OnClick(CommonCardItem commonCardItem)
		{
			if (_isLongClick)
			{
				_isLongClick = false;
			}
			else if (_clickAction != null)
			{
				_clickAction(commonCardItem);
			}
		}

		public void OnLongClick(CommonCardItem commonCardItem)
		{
			_isLongClick = true;
			if (_longClickAction != null)
			{
				_longClickAction(commonCardItem);
			}
		}

		public void OnLongClickCancel(CommonCardItem commonCardItem)
		{
			_isLongClick = false;
			if (_longClickCancelAction != null)
			{
				_longClickCancelAction(commonCardItem);
			}
		}

		private void OnUseItemEvent(params object[] param)
		{
			if (param == null || param.Length < 2 || _baseCard == null)
			{
				return;
			}
			CollectingType collectingType = (CollectingType)param[0];
			int num = (int)param[1];
			if (_baseCard.id != num)
			{
				return;
			}
			if (collectingType == CollectingType.Talent)
			{
				if (_autoRefreshTalent)
				{
					SetTalentIcon((int)param[2]);
				}
			}
			else if (collectingType == CollectingType.FlashCard)
			{
				RefreshImgFrameBg(_baseCard.colorTy);
			}
		}

		private void OnCollectionItemActivetedEvent(params object[] param)
		{
			if (param != null && param.Length != 0 && _baseCard != null && (CollectingType)param[0] == CollectingType.Talent)
			{
				int num = (int)param[2];
				if (_baseCard.id == num)
				{
					SetTalent((_baseCard as CardModel.HeroCard).inUseTalentID);
					if (!_ignoreRedPoint)
					{
						RefreshRedPoint();
					}
				}
			}
		}

		private void OnCollectionItemRelockedEvent(params object[] param)
		{
			if (param != null && param.Length != 0 && _baseCard != null && (CollectingType)param[0] == CollectingType.Talent && _autoRefreshTalent)
			{
				int num = (int)param[1];
				int num2 = (int)param[2];
				bool flag = (bool)param[3];
				if (_baseCard.id == num)
				{
					SetTalent((!flag) ? num2 : 0);
					if (!_ignoreRedPoint)
					{
						RefreshRedPoint();
					}
				}
			}
		}

		private void OnCardOverFlowConvertSuccessEvent(params object[] param)
		{
			if (param == null || param.Length == 0 || _baseCard == null || _baseCard.ty == CardModel.CardItemType.ItemCard)
			{
				return;
			}
			int num = 0;
			if (_baseCard.ty == CardModel.CardItemType.HeroCard)
			{
				CardModel.HeroCard heroCard = _baseCard as CardModel.HeroCard;
				if (heroCard != null && heroCard.cfgLvUp != null)
				{
					num = heroCard.cfgLvUp.consumeId1;
				}
			}
			else if (_baseCard.ty == CardModel.CardItemType.EquipCard)
			{
				CardModel.EquipCard equipCard = _baseCard as CardModel.EquipCard;
				if (equipCard != null && equipCard.cfgLvUp != null)
				{
					num = equipCard.cfgLvUp.consumeId1;
				}
			}
			if ((int)param[0] == num)
			{
				DoProcress(0, -1, -1f, true);
			}
		}

		private bool CheckConsume(int consumeId, int consumeNum)
		{
			ItemModel.Item item = Singleton<ItemModel>.Ref().GetItem(consumeId);
			if (item != null)
			{
				return item.num >= consumeNum;
			}
			return false;
		}

		public void HideNewSign()
		{
			SetGameObjectActive(ImgNew.gameObject, false);
			Singleton<RedPointController>.Ref().CreateRedPoint(RedPointTrans, RedPointType.Img, 0);
		}

		public void RefreshRedPoint()
		{
			SetNew(-1);
			SetGameObjectActive(TranStar.gameObject, false);
			int num = 0;
			int num2 = 0;
			if (_baseCard != null)
			{
				num = Singleton<FlashCardModel>.Ref().GetUnlockableFlashCardNum(_baseCard.id);
				if (_baseCard != null && _baseCard.ty == CardModel.CardItemType.HeroCard && _baseCard.active)
				{
					num2 = Singleton<TalentModel>.Ref().GetHeroUnlockableTalentNum(_baseCard.id);
				}
			}
			num = num2 + num;
			if (num >= 1)
			{
				Singleton<RedPointController>.Ref().CreateRedPoint(RedPointTrans, RedPointType.GreenImgAndNum, num);
			}
			else
			{
				SetNew(UICardItem.IsNew(_baseCard));
			}
		}

		private void CreateNewFx()
		{
			if (NewEffectObj == null)
			{
				NewEffectObj = AssetBundleManager.Instance.LoadPrefab<RecycleAsset>(LoadConfigMgr.GetResourceCode("UI_Lobby_Basic_LableFX"));
				NewEffectObj.transform.SetParent(ImgNew.transform, false);
				NewEffectObj.transform.localPosition = Vector3.zero;
				NewEffectObj.transform.localScale = Vector3.one;
			}
		}

		public void ShowTaskImg()
		{
			bool flag = Singleton<ActiveTaskModel>.Ref().IsHeroDoTask(GetBaseCard().id);
			SetGameObjectActive(ImgTask.gameObject, flag);
			if (flag)
			{
				ImgTask.sprite = AssetBundleManager.Instance.LoadAsset<Sprite>(LoadConfigMgr.GetResourceCode("UI_Common_Icon_Coupon_Task1"));
			}
		}

		public void HideTaskImg()
		{
			SetGameObjectActive(ImgTask.gameObject, false);
		}

		public void SetNew(int type)
		{
			_redType = type;
			_isShowNewCard = type == 0;
			SetGameObjectActive(ImgNew.gameObject, type == 0);
			switch (type)
			{
			case -1:
				if ((bool)NewEffectObj)
				{
					NewEffectObj.DoRecycle();
					NewEffectObj = null;
				}
				Singleton<RedPointController>.Ref().CreateRedPoint(RedPointTrans, RedPointType.Img, 0);
				break;
			case 0:
				CreateNewFx();
				break;
			case 1:
				Singleton<RedPointController>.Ref().CreateRedPoint(RedPointTrans, RedPointType.Img, 1);
				break;
			}
			SetGameObjectActive(TranStar.gameObject, type == -1);
		}

		public bool GetIsNewAddCard()
		{
			return _isShowNewCard;
		}

		public int GetRedType()
		{
			return _redType;
		}

		public int GetItemType()
		{
			switch (_baseCard.ty)
			{
			case CardModel.CardItemType.HeroCard:
				return 3;
			case CardModel.CardItemType.EquipCard:
				return 5;
			case CardModel.CardItemType.ItemCard:
				return 6;
			default:
				return -1;
			}
		}
	}
}
