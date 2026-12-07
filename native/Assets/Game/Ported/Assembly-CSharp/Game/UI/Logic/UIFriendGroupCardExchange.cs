// Ported from the 2.1 arm64 build (Game.UI.Logic.UIFriendGroupCardExchange). All methods ported (incl. ctor field
// initializers).
// Notes (as in the original): OnEnter does not read the "FilterRarity" extra (_initRarity stays -1); OnItemTypeChanged
// always sets _includeEquipType; OnNextClicked moves to SelectMycard unless both cards are chosen; the Next button shows
// SpriteState.pressedSprite when enabled and disabledSprite when disabled.
using System.Collections.Generic;
using Game.Config;
using Game.Controller;
using Game.Manager;
using Game.Model;
using Game.UI.UIMgr;
using Mosframe;
using Tools;
using UnityEngine;
using UnityEngine.UI;

namespace Game.UI.Logic
{
	public class UIFriendGroupCardExchange : BaseDialogLayer
	{
		public const string FilterRarityKey = "FilterRarity";

		public DynamicScrollView ScrollView;

		public ToggleButton[] HeroTypeToggleButtons;

		public ToggleButton ItemTypeToggleButton;

		public Transform TargetCardTrans;

		public Transform MyCardTrans;

		public Text TargetCountTxt;

		public Text MyCardCountTxt;

		public Text Title;

		public Text PreviousTxt;

		public Button NextButton;

		public Color NormalColor = Color.white;

		public Color DisabledColor = Color.gray;

		public Text NextTxt;

		private const int MAX_HERO_TYPES = 5;

		private HeroType[] _heroTypeArr = new HeroType[5]
		{
			HeroType.Defense,
			HeroType.Physic,
			HeroType.Magic,
			HeroType.Assist,
			HeroType.Export
		};

		private bool _includeEquipType;

		private int _initRarity = -1;

		private CommonCardItem _targetCard;

		private CommonCardItem _myCard;

		private CommonCardItem _displayTargetCard;

		private CommonCardItem _displayMyCard;

		private MomentModel.CardExchangeData _cardExchangeModel;

		private MomentModel.CardExchangeData.State _state;

		private int _lastLineCount;

		private int selectedCardID
		{
			get
			{
				if (_state == MomentModel.CardExchangeData.State.SelectMycard)
				{
					if (_displayMyCard != null)
					{
						return _displayMyCard.GetID();
					}
				}
				else if (_displayTargetCard != null)
				{
					return _displayTargetCard.GetID();
				}
				return 0;
			}
		}

		private void Awake()
		{
			_cardExchangeModel = Singleton<MomentModel>.Ref().CardExchangeModel;
			if (ScrollView != null)
			{
				ScrollView.Data = new object[2]
				{
					new System.Action<CommonCardItem>(OnCardItemSelected),
					new System.Action<CommonCardItem>(OnCardItemHighlighted)
				};
			}
		}

		public override void OnEnter(Intent intent)
		{
			base.OnEnter(intent);
			Singleton<PlayerController>.Ref().OnReq1605(Constant.EnumGameModelType.CardExchange);
			InitUI();
		}

		public override void OnExit()
		{
			base.OnExit();
			_heroTypeArr = null;
			_cardExchangeModel.Clear();
			if (_targetCard != null)
			{
				_targetCard.DoRecycle();
			}
			if (_myCard != null)
			{
				_myCard.DoRecycle();
			}
			if (_displayTargetCard != null)
			{
				_displayTargetCard.DoRecycle();
			}
			if (_displayMyCard != null)
			{
				_displayMyCard.DoRecycle();
			}
			Singleton<PlayerController>.Ref().OnReq1605(Constant.EnumGameModelType.Moments);
		}

		public override void OnRegisterEvent()
		{
			base.OnRegisterEvent();
			UITools.ReceiveMessage("FriendController.OnLaunchCardExchangeSuccessEvent", OnLaunchCardExchangeSuccess);
		}

		private void InitUI()
		{
			SetState(MomentModel.CardExchangeData.State.SelectTarget);
			SetCardCountTxt(TargetCountTxt, 0);
			SetCardCountTxt(MyCardCountTxt, 0);
		}

		private void CloseLayer()
		{
			LayerManager.CloseLayer();
		}

		private void RefreshCardItemList()
		{
			ClearHighlightItem();
			HeroType[] heroTypeArr = _heroTypeArr;
			bool includeEquipType = _includeEquipType;
			int filterRare = _initRarity;
			int filterId = -1;
			bool checkNum = false;
			if (_state == MomentModel.CardExchangeData.State.SelectMycard && _displayTargetCard != null)
			{
				CardModel.BaseCard baseCard = _displayTargetCard.GetBaseCard();
				if (baseCard != null)
				{
					filterRare = baseCard.rare;
					filterId = baseCard.id;
				}
				checkNum = true;
			}
			List<CardModel.BaseCard> cardList = Singleton<MomentModel>.Ref().CardExchangeModel.GetCardList(true, heroTypeArr, includeEquipType, filterRare, filterId, checkNum);
			_cardExchangeModel.SelectedCardId = selectedCardID;
			int lineCount = (cardList.Count + 3) / 4;
			if (_lastLineCount == lineCount)
			{
				ScrollView.Clear(true);
			}
			ScrollView.ResetScrollView();
			ScrollView.SetTotalItemCount(lineCount);
			_lastLineCount = lineCount;
		}

		private void SetState(MomentModel.CardExchangeData.State state)
		{
			switch (state)
			{
			case MomentModel.CardExchangeData.State.SelectTarget:
				Title.text = LanguageMgr.LanguageUI("UI_Lobby_FriendGroup_CardExchange_Prefab_1");
				PreviousTxt.text = LanguageMgr.LanguageUI("UI_Lobby_FriendGroup_CardExchange_Prefab_5");
				NextTxt.text = LanguageMgr.LanguageUI("UI_Lobby_FriendGroup_CardExchange_Prefab_8");
				SetNextButtonEnabled(_displayTargetCard != null);
				if (_displayMyCard != null)
				{
					_displayMyCard.DoRecycle();
					_displayMyCard = null;
				}
				break;
			case MomentModel.CardExchangeData.State.SelectMycard:
				Title.text = LanguageMgr.LanguageUI("UI_Lobby_FriendGroup_CardExchange_Prefab_2");
				PreviousTxt.text = LanguageMgr.LanguageUI("UI_Lobby_FriendGroup_CardExchange_Prefab_7");
				NextTxt.text = LanguageMgr.LanguageUI("UI_Lobby_FriendGroup_CardExchange_Prefab_6");
				SetNextButtonEnabled(_displayMyCard != null);
				break;
			}
			_cardExchangeModel.ExchangeState = state;
			_state = state;
			RefreshCardItemList();
		}

		private void SetNextButtonEnabled(bool enabled)
		{
			if (NextButton.enabled != enabled)
			{
				NextButton.enabled = enabled;
				// SpriteState of the original Unity version is { highlighted, pressed, disabled }; the arm64 reads pressed/disabled.
				NextButton.image.sprite = enabled ? NextButton.spriteState.pressedSprite : NextButton.spriteState.disabledSprite;
				NextTxt.color = enabled ? NormalColor : DisabledColor;
			}
		}

		private void ClearHighlightItem()
		{
			if (_targetCard != null)
			{
				_targetCard.SetSelectState(false);
				_targetCard = null;
			}
			if (_myCard != null)
			{
				_myCard.SetSelectState(false);
				_myCard = null;
			}
		}

		private void SetCardCountTxt(Text txt, int num)
		{
			string text = string.Format(LanguageMgr.LanguageUI("UI_Lobby_FriendGroup_CardExchange_Prefab_9"), num.ToString());
			if (txt != null)
			{
				txt.text = text;
			}
		}

		private bool CheckIfCanSelect(MomentModel.CardExchangeData.State state, CardModel.BaseCard card)
		{
			switch (state)
			{
			case MomentModel.CardExchangeData.State.SelectTarget:
			{
				if (card.active)
				{
					return true;
				}
				AudioMgr.PlayEffect(UIPlaySound.CommonSoundType.UiCardError.ToString());
				Cfg_Item_JsonData configByParam = Cfg_Item_JsonReader.GetConfigByParam(card.id);
				ToastManage.MakeUIText(string.Format(LanguageMgr.LanguageUI("UI_Lobby_FriendGroup_CardExchange_Prefab_19"), (configByParam != null) ? configByParam.itemName : string.Empty));
				return false;
			}
			case MomentModel.CardExchangeData.State.SelectMycard:
			{
				if (_displayTargetCard == null || _displayTargetCard.GetBaseCard() == null)
				{
					return true;
				}
				int exchangedCardNum = _cardExchangeModel.GetExchangedCardNum(card.rare);
				ItemModel.Item item = Singleton<ItemModel>.Ref().GetItem(card);
				if (((item != null) ? item.num : 0) >= exchangedCardNum)
				{
					return true;
				}
				string param = (item != null && item.cfg != null) ? item.cfg.itemName : Singleton<CardModel>.Ref().GetCardName(card.id);
				ShowWarningTips("UI_Lobby_FriendGroup_CardExchange_Prefab_10", exchangedCardNum.ToString(), param);
				return false;
			}
			default:
				return false;
			}
		}

		private void ShowWarningTips(string tipsKey, string param1 = "", string param2 = "")
		{
			AudioMgr.PlayEffect(UIPlaySound.CommonSoundType.UiCardError.ToString());
			Text text = (ToastManage.Play(ToastManage.ToastType.GameManaTips) as GameManaTips).text;
			string text2 = (!string.IsNullOrEmpty(param1)) ? string.Format(LanguageMgr.LanguageUI(tipsKey), param1, param2) : LanguageMgr.LanguageUI(tipsKey);
			text.text = text2;
		}

		private static int FindItemIdByCardId(int cardId)
		{
			Cfg_Item_JsonReader cfg_Item_JsonReader = Singleton<CfgMgr>.Ref().GetFile("Cfg_Item_Json.json") as Cfg_Item_JsonReader;
			if (cfg_Item_JsonReader == null)
			{
				return 0;
			}
			foreach (Cfg_Item_JsonData value in cfg_Item_JsonReader.DataInFile.Values)
			{
				if (value.para1 == cardId)
				{
					return value.itemId;
				}
			}
			return 0;
		}

		private void OnCardItemSelected(CommonCardItem cardItem)
		{
			CardModel.BaseCard baseCard = cardItem.GetBaseCard();
			if (baseCard == null)
			{
				return;
			}
			switch (_state)
			{
			case MomentModel.CardExchangeData.State.SelectTarget:
				if (!CheckIfCanSelect(MomentModel.CardExchangeData.State.SelectTarget, baseCard))
				{
					return;
				}
				if (_targetCard != null)
				{
					_targetCard.SetSelectState(false);
				}
				_cardExchangeModel.TargetCard = baseCard;
				_targetCard = cardItem;
				if (_displayTargetCard == null)
				{
					_displayTargetCard = UIFriendGroupCardExchangeLineItem.CreateCardItem(TargetCardTrans);
				}
				UIFriendGroupCardExchangeLineItem.RefreshCardItem(_displayTargetCard, baseCard.id, baseCard.active);
				SetCardCountTxt(TargetCountTxt, _cardExchangeModel.GetExchangedCardNum(baseCard.rare));
				SetCardCountTxt(MyCardCountTxt, 0);
				SetNextButtonEnabled(_displayTargetCard != null);
				break;
			case MomentModel.CardExchangeData.State.SelectMycard:
				if (!CheckIfCanSelect(MomentModel.CardExchangeData.State.SelectMycard, baseCard))
				{
					return;
				}
				if (_myCard != null)
				{
					_myCard.SetSelectState(false);
				}
				_myCard = cardItem;
				if (_displayMyCard == null)
				{
					_displayMyCard = UIFriendGroupCardExchangeLineItem.CreateCardItem(MyCardTrans);
				}
				UIFriendGroupCardExchangeLineItem.RefreshCardItem(_displayMyCard, baseCard.id, baseCard.active);
				SetCardCountTxt(MyCardCountTxt, _cardExchangeModel.GetExchangedCardNum(baseCard.rare));
				SetNextButtonEnabled(_displayMyCard != null);
				break;
			}
			cardItem.SetSelectState(true);
			_cardExchangeModel.SelectedCardId = cardItem.GetID();
		}

		public void OnCardItemHighlighted(CommonCardItem cardItem)
		{
			switch (_state)
			{
			case MomentModel.CardExchangeData.State.SelectTarget:
				_targetCard = cardItem;
				break;
			case MomentModel.CardExchangeData.State.SelectMycard:
				_myCard = cardItem;
				break;
			}
		}

		public void OnHeroTypeChanged(ToggleButton toggleButton)
		{
			AudioMgr.PlayEffect(UIPlaySound.CommonSoundType.Btn001.ToString());
			for (int i = 0; i < HeroTypeToggleButtons.Length; i++)
			{
				ToggleButton toggleButton2 = HeroTypeToggleButtons[i];
				if (toggleButton2 == toggleButton)
				{
					_heroTypeArr[i] = (HeroType)(i + 1);
					continue;
				}
				_heroTypeArr[i] = toggleButton.isOn ? ((HeroType)0) : ((HeroType)(i + 1));
				toggleButton2.isOn = false;
			}
			RefreshCardItemList();
		}

		public void OnItemTypeChanged(ToggleButton toggleButton)
		{
			AudioMgr.PlayEffect(UIPlaySound.CommonSoundType.Btn001.ToString());
			_includeEquipType = true;
			for (int i = 0; i < HeroTypeToggleButtons.Length; i++)
			{
				_heroTypeArr[i] = toggleButton.isOn ? ((HeroType)0) : ((HeroType)(i + 1));
				HeroTypeToggleButtons[i].isOn = false;
			}
			RefreshCardItemList();
		}

		public void OnClickTips()
		{
			UITools.ShowScrollDialog(LanguageMgr.LanguageUI("UIFriendGroupCardExchangeChooseRarity_1"), LanguageMgr.LanguageUI("UIFriendGroupCardExchangeChooseRarity_2"), null, "", TextAnchor.UpperLeft);
		}

		public void OnCloseClicked()
		{
			CloseLayer();
		}

		public void OnPreviousClicked()
		{
			if (_state != MomentModel.CardExchangeData.State.SelectTarget)
			{
				SetState(MomentModel.CardExchangeData.State.SelectTarget);
			}
			else
			{
				CloseLayer();
			}
		}

		public void OnNextClicked()
		{
			if (_displayTargetCard != null && _displayMyCard != null)
			{
				FriendController friendController = Singleton<FriendController>.Ref();
				int outCardId = FindItemIdByCardId(_displayMyCard.GetID());
				int inCardId = FindItemIdByCardId(_displayTargetCard.GetID());
				// REVIVAL: 2.1 let the server refuse it (an error dialog); one offer per rarity and day
				int rarity = Singleton<CardModel>.Ref().GetCardRarity(outCardId);
				if (rarity >= 1 && rarity <= 3 && Singleton<MomentModel>.Ref().CardExchangeModel.NoOffersLeft(rarity))
				{
					ToastManage.MakeUIText(LanguageMgr.LanguageUI("UI_Lobby_FriendGroup_CardExchange_Prefab_" + (14 - rarity)));
					return;
				}
				friendController.OnReq1940(outCardId, inCardId);
			}
			else
			{
				SetState(MomentModel.CardExchangeData.State.SelectMycard);
			}
		}

		private void OnLaunchCardExchangeSuccess(params object[] param)
		{
			AudioMgr.PlayEffect(UIPlaySound.CommonSoundType.Btn002.ToString());
			CloseLayer();
		}
	}
}
