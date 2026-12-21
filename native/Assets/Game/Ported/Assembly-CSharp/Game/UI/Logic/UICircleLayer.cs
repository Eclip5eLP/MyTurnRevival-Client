// Ported from the 2.1 arm64 build (Game.UI.Logic.UICircleLayer). All methods ported (incl. ctor field initializers,
// LoadBackgroundAsync lambdas, <InitHighlightBar>d__39 as a yield iterator).
// Note: GetWebViewUrl / SetWebViewUrlImg read Cfg_Channel_JsonData.currencyNum / .currency (fields 0x30 / 0x20) as in the original.
using Tools;
using System.Collections;
using DG.Tweening;
using Game.Config;
using Game.Controller;
using Game.Manager;
using Game.Manager.RedMgr;
using Game.Model;
using Game.UI.UIMgr;
using Protocol;
using UnityEngine;
using UnityEngine.UI;

namespace Game.UI.Logic
{
	public class UICircleLayer : UIGeneralTabBarsLayer
	{
		public enum TabType
		{
			Friends = 0,
			Guild = 1,
			Official = 2,
			WorldChannel = 3,
			Mine = 4
		}

		public Image BackgroundImg;

		public Image DecoratedImg;

		public RectTransform HighlightTrans;

		public RectTransform TabGroupLayout;

		public GameObject WaitFightingObj;

		public Button ExchangeButton;

		public Text ExchangeTxt;

		public Color NormalColor = Color.cyan;

		public Color DisabledColor = Color.gray;

		public Text CountDownTxt;

		public GameObject BtnOpenWebView;

		public Text OpenWebViewButtonTxt;

		public CommonRedPoint[] redPoints;

		private const string BACKGROUND_ASSET_PATH = "SglPic_Bg_Universal";

		private const string DECORATION_IMG_ASSET_PATH = "SglPic_Circle_BgImg";

		protected bool _initialized;

		protected override string TopBarTitle
		{
			get
			{
				return LanguageMgr.LanguageUI("UI_Lobby_MainLayer_Prefab_6");
			}
		}

		protected override UIMainUITopBars.StateMask TopBarStateMask
		{
			get
			{
				return UIMainUITopBars.StateMask.BtnBack | UIMainUITopBars.StateMask.AllResources;
			}
		}

		public override void OnEnter(Intent intent)
		{
			Revival.Game.CircleFilter.Send(); // REVIVAL: before the lists are asked for
			base.OnEnter(intent);
			StartCoroutine("InitHighlightBar");
			OnCircleRedPointRefreshEvent(MomentModel.CircleType.Friends);
			OnCircleRedPointRefreshEvent(MomentModel.CircleType.Official);
			OnCircleRedPointRefreshEvent(MomentModel.CircleType.WorldChannel);
			Singleton<PlayerController>.Ref().OnReq1605(Constant.EnumGameModelType.Moments, null);
			CheckShowOpenWebViewButton();
		}

		public override void OnResume()
		{
			base.OnResume();
			CheckShowOpenWebViewButton();
			Singleton<PlayerController>.Ref().OnReq1605(Constant.EnumGameModelType.Moments, null);
		}

		protected override void InitUI()
		{
			base.InitUI();
			Revival.Game.CircleFilter.AddButton(ExchangeButton != null ? ExchangeButton.transform : null); // REVIVAL
			LoadBackgroundAsync();
			SetExchangeState(GetTotalExchangeCount());
		}

		private void CheckUncollectedCard()
		{
			if (Singleton<MomentModel>.Ref().CardExchangeModel.HasOngoingExchange() || Singleton<MomentModel>.Ref().CardExchangeModel.HasUncollectedCard())
			{
				Singleton<FriendController>.Ref().OnReq1942(null);
			}
		}

		private static int GetTotalExchangeCount()
		{
			// REVIVAL: also used up when no rarity has an offer left today (2.1 only looks at the open offer)
			MomentModel.CardExchangeData trades = Singleton<MomentModel>.Ref().CardExchangeModel;
			return (trades.NoOffersLeft(1) && trades.NoOffersLeft(2) && trades.NoOffersLeft(3)) ? 0 : trades.GetCardExchangeLeftCount();
		}

		private void SetExchangeState(int count)
		{
			if (ExchangeButton != null)
			{
				Image image = ExchangeButton.image;
				image.sprite = (count > 0) ? ExchangeButton.spriteState.pressedSprite : ExchangeButton.spriteState.disabledSprite;
			}
			SetExchangeLabel(count);
		}

		private void SetExchangeLabel(int count)
		{
			if (ExchangeTxt != null)
			{
				ExchangeTxt.color = (count > 0) ? NormalColor : DisabledColor;
			}
		}

		private void ShowCardExchangeLayer(int filterRarity = -1)
		{
			Intent intent = new Intent(LayerType.FriendGroupCardExchangeLayer);
			intent.SetAction(Intent.ACTION_TOUCH_BLOCK | Intent.ACTION_BG_GRAY | Intent.ACTION_ANIM_SCALE);
			Bundle bundle = new Bundle();
			bundle.PutInt("FilterRarity", filterRarity);
			intent.PutExtras(bundle);
			LayerManager.ShowLayer(intent);
		}

		private void CheckShowOpenWebViewButton()
		{
			if (BtnOpenWebView != null)
			{
				BtnOpenWebView.SetActive(!string.IsNullOrEmpty(GetWebViewUrl()));
				if (BtnOpenWebView.activeSelf)
				{
					SetWebViewName();
				}
			}
		}

		private string GetWebViewUrl()
		{
			return Cfg_Channel_JsonReader.GetChannelConfig(Singleton<LoginModel>.Ref().channel).currencyNum;
		}

		private void SetWebViewUrlImg()
		{
			string currency = Cfg_Channel_JsonReader.GetChannelConfig(Singleton<LoginModel>.Ref().channel).currency;
			if (!string.IsNullOrEmpty(currency))
			{
				BtnOpenWebView.GetComponent<Image>().sprite = AssetBundleManager.Instance.LoadAsset<Sprite>(currency);
			}
		}

		private void SetWebViewName()
		{
			Cfg_Channel_JsonData channelConfig = Cfg_Channel_JsonReader.GetChannelConfig(Singleton<LoginModel>.Ref().channel);
			OpenWebViewButtonTxt.text = (channelConfig != null) ? channelConfig.icon_name : null;
		}

		private void LoadBackgroundAsync()
		{
			AssetBundleManager.Instance.LoadAssetAsync(LoadConfigMgr.GetResourceCode("SglPic_Bg_Universal"), delegate(Sprite sprite)
			{
				if (sprite != null)
				{
					BackgroundImg.sprite = sprite;
				}
			});
			AssetBundleManager.Instance.LoadAssetAsync(LoadConfigMgr.GetResourceCode("SglPic_Circle_BgImg"), delegate(Sprite sprite)
			{
				if (sprite != null)
				{
					DecoratedImg.sprite = sprite;
				}
			});
		}

		protected override bool OnViewWillDismiss()
		{
			Singleton<PlayerController>.Ref().OnReq1618(607, null);
			return false;
		}

		public override IUIView InitTabView(int tabIndex)
		{
			switch ((TabType)tabIndex)
			{
			case TabType.Friends:
				return UIView<UIMomentsLayer>.Load(ContentTrans);
			case TabType.Official:
				return UIView<UIOfficialCircleLayer>.Load(ContentTrans);
			case TabType.WorldChannel:
				return UIView<UIMomentsWorldChannelView>.Load(ContentTrans);
			case TabType.Mine:
				return UIView<UIMomentsMineView>.Load(ContentTrans);
			default:
				return null;
			}
		}

		public override bool OnTabBarPreSelected(UITabEntry entry)
		{
			if (entry.TabIndex == 1)
			{
				ToastManage.MakeUIText(LanguageMgr.LanguageUI("UI_NewMainUI_Tips_Guild_Unopened"));
				return true;
			}
			return false;
		}

		protected override void OnTabSelected(UITabEntry entry)
		{
			base.OnTabSelected(entry);
			OnTabEntryHighlight(_initialized);
		}

		protected virtual void OnTabEntryHighlight(bool animated = true)
		{
			if (UITabGroup == null)
			{
				return;
			}
			UITabEntry entry = UITabGroup.GetEntry(_curTabIndex);
			if (entry == null)
			{
				return;
			}
			RectTransform component = entry.GetComponent<RectTransform>();
			if (HighlightTrans != null)
			{
				if (animated)
				{
					HighlightTrans.DOAnchorPosY(component.anchoredPosition.y, 0.4f, false).SetEase(Ease.OutQuad);
					return;
				}
				if (TabGroupLayout != null)
				{
					LayoutRebuilder.ForceRebuildLayoutImmediate(TabGroupLayout);
				}
				HighlightTrans.anchoredPosition = component.anchoredPosition;
			}
		}

		protected IEnumerator InitHighlightBar()
		{
			yield return new WaitForEndOfFrame();
			OnTabEntryHighlight(false);
			_initialized = true;
		}

		public void OnExchangeRecordsClicked()
		{
			Intent intent = new Intent(LayerType.FriendGroupCardExchangeRecordsLayer);
			intent.SetAction(Intent.ACTION_TOUCH_CLOSE | Intent.ACTION_BG_BLUR | Intent.ACTION_ANIM_SCALE);
			LayerManager.ShowLayer(intent);
		}

		public void OnExchangeButtonClicked()
		{
			if (GetTotalExchangeCount() > 0)
			{
				ShowCardExchangeLayer(-1);
			}
			else
			{
				ToastManage.MakeUIText(LanguageMgr.LanguageUI("UI_Lobby_FriendGroup_Moments_Prefab_38"));
			}
		}

		public void OnPostMomentButtonClicked()
		{
			Intent intent = new Intent(LayerType.FriendGroupPostMomentLayer);
			intent.SetAction(Intent.ACTION_TOUCH_BLOCK | Intent.ACTION_BG_BLUR | Intent.ACTION_ANIM_SCALE);
			LayerManager.ShowLayer(intent);
		}

		public void OnOpenWebViewClicked()
		{
			string webViewUrl = GetWebViewUrl();
			if (!string.IsNullOrEmpty(webViewUrl))
			{
				Application.OpenURL(webViewUrl);
			}
		}

		[EventMethod("FriendController.CancelCardExchangeEvent")]
		private void OnCancelCardExchangeEvent(params object[] param)
		{
			SetExchangeState(GetTotalExchangeCount());
		}

		[EventMethod("FriendController.CardExchangeSuccessEvent")]
		private void OnCardExchangeSuccess(params object[] param)
		{
		}

		[EventMethod("FriendController.CardExchangeCountChangedEvent")]
		private void OnCardExchangeCountChangedEvent(params object[] param)
		{
			SetExchangeState(GetTotalExchangeCount());
		}

		[EventMethod("FriendController.CircleRedPointRefreshEvent")]
		private void OnCircleRedPointRefreshEvent(params object[] param)
		{
			if (param == null || param.Length == 0 || redPoints == null)
			{
				return;
			}
			MomentModel.CircleType circleType = (MomentModel.CircleType)param[0];
			int num;
			if (circleType == MomentModel.CircleType.Official)
			{
				num = Singleton<RedPointModel>.Ref().GetRedPointNumByRedPosType(RedPosType.Officered);
			}
			else
			{
				MomentModel.Moments moments = Singleton<MomentModel>.Ref().Get(circleType);
				num = (moments != null) ? moments.NewMsgNum : 0;
			}
			redPoints[(int)circleType].ShowRedPoint(num);
		}
	}
}
