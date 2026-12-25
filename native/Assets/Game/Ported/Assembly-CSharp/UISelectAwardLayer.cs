// Ported from the 2.1 arm64 build (UISelectAwardLayer). All methods ported.
using System;
using System.Collections;
using System.Collections.Generic;
using DG.Tweening;
using Game.Config;
using Game.Controller;
using Game.Manager;
using Game.UI.Logic;
using Game.UI.UIMgr;
using Protocol;
using Tools;
using UnityEngine;
using UnityEngine.UI;

public class UISelectAwardLayer : BaseDialogLayer
{
	public const string IsSmall = "isSmall";

	public const string ItemIdKey = "ItemId";

	public const string ItemRecordInfoKey = "ItemRecord";

	public const string CallbackKey = "callback";

	public const string NoReceivedTips = "noreceiveTips";

	public const string BottomTipsVisible = "bottonTipsVisible";

	public const string OnAnimFinishEvent = "UISelectAwardLayer.OnAnimFinishEvent";

	public const string OnAnimHideTitleEvent = "UISelectAwardLayer.OnAnimHideTitleEvent";

	public const string OnAnimTitleNumEvent = "UISelectAwardLayer.OnAnimTitleNumEvent";

	public static int ResItemNum = 0;

	public static Vector3 ResItemPos = Vector3.zero;

	public Text Title;

	public GameObject ResItemTran;

	public GameObject Btns;

	public Button BtnTouchClose;

	public Button BtnReceive;

	public Text Tips;

	public GameObject BtnLeftScroller;

	public GameObject BtnRightScroller;

	public Transform sContent;

	public ScrollRect sRect;

	public Color DisableColor;

	public Color NormalColor;

	public GameObject NullObj;

	public GameObject ResIcon;

	public Image Icon;

	public Text TextTitleNum;

	public UINumberAnim TextTitleNumAnim;

	public GameObject TitleInfo;

	public GameObject TextTitle;

	public GameObject TextSubtitle;

	public float CellWidth = 184f;

	public float Spacing = 120f;

	public CanvasGroup CanvasGrp;

	public GameObject TitleEffectObj;

	public GameObject HighlightBgEffectObj;

	public GameObject[] BackRareEffects;

	public GameObject[] FrontRareEffects;

	public Transform CardRarityFrontEffectTrans;

	public CanvasGroup TouchCanvasGrp;

	public UIPageView UIPageView;

	public Text BottomTipsTxt;

	public GameObject SmallTitleGameObject;

	public UIMutilAwardScrollRect uIMutilAwardScrollRect;

	private const float SCALE_TIME = 0.25f;

	private const float SCALE_OUT_EXPO = 0.03f;

	private const float SCALE_IN_EXPO = 0.04f;

	private Vector3 SCALE_MIN = new Vector3(0.001f, 0.001f, 0.001f);

	public float smooting = 5f;

	private bool isDrag;

	private bool _isHideEffect;

	private List<float> listPageValue = new List<float>();

	private float m_targetPos;

	private CommonCardItem SelectCardItem;

	private int ItemId;

	private int PageIndex;

	private int CurrPageIndex;

	public int Col = 5;

	private int _battleType;

	private bool _bottomTipsVisible;

	private string _noReceiveTips = "";

	private bool _touchEnabled;

	private int _selectedIndex = -1;

	private float _lastTime;

	private int mItemId;

	private List<ItemRecord> m_ItemRecords;

	private Action<int> mCallback;

	private GridLayoutGroup gridLayoutGroup;

	private bool _isSmall;

	// REVIVAL: a list of skins (skin selector, up to 186): 7 x 2 smaller cards per page, made one per frame, the open page first
	private bool _skins;

	private const float SkinScale = 0.72f;

	public override void OnEnter(Intent intent)
	{
		base.OnEnter(intent);
		Bundle extras = intent.GetExtras();
		if (extras == null)
		{
			return;
		}
		m_ItemRecords = extras.GetObject<List<ItemRecord>>(ItemRecordInfoKey);
		if (m_ItemRecords != null)
		{
			gridLayoutGroup = sContent.GetComponent<GridLayoutGroup>();
			mItemId = extras.GetInt(ItemIdKey);
			mCallback = extras.GetObject<Action<int>>(CallbackKey);
			_noReceiveTips = extras.GetString(NoReceivedTips);
			_bottomTipsVisible = extras.GetBool(BottomTipsVisible);
			_isSmall = extras.GetBool(IsSmall);
			_skins = m_ItemRecords.Count > 5 && m_ItemRecords.TrueForAll((ItemRecord r) => Cfg_Item_JsonReader.GetConfig(r.ItemId)?.GetItemType() == ItemType.Skin);
			_isSmall = _isSmall && !_skins;
			if (_isSmall)
			{
				gridLayoutGroup.padding.top = -30;
				gridLayoutGroup.constraintCount = 2;
			}
			else
			{
				gridLayoutGroup.padding.top = -100;
				gridLayoutGroup.constraintCount = 1;
				TitleInfo.SetActive(false);
				TextTitle.SetActive(true);
				TextSubtitle.SetActive(false);
			}
			if (_skins)
			{
				Col = 7;
				gridLayoutGroup.constraintCount = 2;
				gridLayoutGroup.cellSize = new Vector2(130f, 188f);
				gridLayoutGroup.spacing = new Vector2(1000f / 7f - 130f, 4f);
				gridLayoutGroup.padding = new RectOffset(6, 7, 0, 0);
			}
			uIMutilAwardScrollRect.LeftMove = OnClickLeftPage;
			uIMutilAwardScrollRect.RightMove = OnClickRightPage;
			uIMutilAwardScrollRect.smooting = smooting;
			InitUI();
		}
	}

	public override void OnRegisterEvent()
	{
		UITools.ReceiveMessage(OnAnimFinishEvent, OnAnimFinish);
		UITools.ReceiveMessage(OnAnimHideTitleEvent, OnAnimHideTitle);
		UITools.ReceiveMessage(OnAnimTitleNumEvent, OnAnimTitleNum);
	}

	public override void OnExit()
	{
		base.OnExit();
	}

	private void Update()
	{
		if (_isHideEffect && _lastTime + 0.65f < Time.realtimeSinceStartup)
		{
			int perPage = _skins ? 14 : 5;
			int pageEnd = CurrPageIndex * perPage;
			if (_selectedIndex < pageEnd && _selectedIndex >= pageEnd - perPage)
			{
				HighlightBgEffectObj.gameObject.SetActive(true);
				_isHideEffect = false;
			}
		}
	}

	private void InitUI()
	{
		CreateItems();
		int itemsPerPage = Col * sContent.GetComponent<GridLayoutGroup>().constraintCount;
		int count = m_ItemRecords.Count;
		PageIndex = (itemsPerPage + count - 1) / itemsPerPage;
		CurrPageIndex = 1;
		for (int i = 1; i <= PageIndex; i++)
		{
			listPageValue.Add(i);
		}
		for (int j = count; j < PageIndex * itemsPerPage; j++)
		{
			UnityEngine.Object.Instantiate(NullObj).transform.SetParent(sContent, false);
		}
		if (BtnReceive != null)
		{
			BtnReceive.interactable = false;
		}
		if (BottomTipsTxt != null)
		{
			BottomTipsTxt.transform.gameObject.SetActive(_bottomTipsVisible);
		}
		Cfg_Item_JsonData config = Cfg_Item_JsonReader.GetConfig(mItemId);
		if (Title != null)
		{
			Title.text = string.Format(LanguageMgr.LanguageUI("UI_PVP_SelectItemLayer_Prefab_5"), (config != null) ? config.itemName : string.Empty);
		}
		if (TextTitleNum != null)
		{
			TextTitleNum.text = string.Format("{0}", ResItemNum);
		}
		if (Icon != null)
		{
			Icon.sprite = UITools.LoadObject<Sprite>(config?.icon);
		}
		if (ResItemTran != null)
		{
			ResItemPos = ResItemTran.transform.position;
		}
		PageState();
		UIPageView.Init(PageIndex, 0);
	}

	private void PageState()
	{
		if (CurrPageIndex == 1)
		{
			BtnLeftScroller.GetComponent<Image>().color = DisableColor;
			BtnLeftScroller.GetComponent<Button>().interactable = false;
		}
		else if (CurrPageIndex >= 2)
		{
			BtnLeftScroller.GetComponent<Image>().color = NormalColor;
			BtnLeftScroller.GetComponent<Button>().interactable = true;
		}
		if (CurrPageIndex == PageIndex)
		{
			BtnRightScroller.GetComponent<Image>().color = DisableColor;
			BtnRightScroller.GetComponent<Button>().interactable = false;
		}
		else if (CurrPageIndex < PageIndex)
		{
			BtnRightScroller.GetComponent<Image>().color = NormalColor;
			BtnRightScroller.GetComponent<Button>().interactable = true;
		}
	}

	private Transform CreateItem(ItemRecord awardRecord, int index)
	{
		int itemId = awardRecord.ItemId;
		int itemNum = awardRecord.ItemNum;
		GameObject go = UxShareManager.CreateAward(itemId, itemNum, sContent, true, _isSmall, true);
		if (go == null)
		{
			return null;
		}
		CommonCardItem commonCardItem = go.GetComponent<CommonCardItem>();
		if (commonCardItem != null)
		{
			commonCardItem.AwardSelectId = awardRecord.AwardSelectId;
			commonCardItem.ExtraData = index - 1;
			commonCardItem.SetClickAction(OnClickAward);
			commonCardItem.SetLongClickAction(OnLongClick);
		}
		CommonAwardItem commonAwardItem = go.GetComponent<CommonAwardItem>();
		if (commonAwardItem != null)
		{
			commonAwardItem.AwardSelectId = awardRecord.AwardSelectId;
			commonAwardItem.ExtraData = index - 1;
			commonAwardItem.SetClickAction(OnClickAward);
			commonAwardItem.SetLongClickAction(OnLongClick);
		}
		CommonHeroAndEquipAward commonHeroAndEquipAward = go.GetComponent<CommonHeroAndEquipAward>();
		if (commonHeroAndEquipAward != null)
		{
			commonHeroAndEquipAward.AwardSelectId = awardRecord.AwardSelectId;
			commonHeroAndEquipAward.ExtraData = index - 1;
			commonHeroAndEquipAward.SetClickAction(OnClickAward);
			commonHeroAndEquipAward.SetLongClickAction(OnLongClick);
		}
		UICommonTalentStoneAward talentStoneAward = go.GetComponent<UICommonTalentStoneAward>();
		if (talentStoneAward != null)
		{
			talentStoneAward.AwardSelectId = awardRecord.AwardSelectId;
			talentStoneAward.ExtraData = index - 1;
			talentStoneAward.SetClickAction(OnClickAward);
			talentStoneAward.SetLongClickAction(OnLongClick);
		}
		if (go != null)
		{
			return go.transform;
		}
		return null;
	}

	private void SetEffectLayer()
	{
		if (TitleEffectObj != null)
		{
			int sortingOrder = transform.GetComponent<Canvas>().sortingOrder;
			SpriteRenderer[] renderers = TitleEffectObj.GetComponentsInChildren<SpriteRenderer>();
			for (int i = 0; i < renderers.Length; i++)
			{
				renderers[i].sortingOrder = sortingOrder + 1;
			}
		}
	}

	private void SetEffectLayer(Transform trans)
	{
		if (trans == null)
		{
			return;
		}
		int sortingOrder = transform.GetComponent<Canvas>().sortingOrder;
		Renderer[] renderers = trans.GetComponentsInChildren<Renderer>();
		if (renderers != null)
		{
			Array.ForEach(renderers, delegate(Renderer r)
			{
				r.sortingOrder = sortingOrder + 1;
			});
		}
	}

	private IEnumerator FillSkins()
	{
		bool[] done = new bool[m_ItemRecords.Count];
		for (int n = 0; n < done.Length; n++)
		{
			int i = Array.IndexOf(done, false, Mathf.Clamp((CurrPageIndex - 1) * 14, 0, done.Length - 1));
			i = i < 0 ? Array.IndexOf(done, false) : i;
			done[i] = true;
			Transform item = CreateItem(m_ItemRecords[i], i + 1);
			if (item != null)
			{
				UnityEngine.Object.DestroyImmediate(sContent.GetChild(i).gameObject);
				item.SetSiblingIndex(i);
				TweenToScale(item, SCALE_MIN, Vector3.one * SkinScale, Ease.OutQuad, 0.15f);
				CommonSkinAward skin = item.GetComponent<CommonSkinAward>();
				if (skin != null && skin.TextNum != null)
				{
					skin.TextNum.transform.parent.gameObject.SetActive(false);   // "Skin" under every card
				}
			}
			yield return null;
		}
	}

	private void CreateItems()
	{
		if (_skins)
		{
			for (int k = 0; k < m_ItemRecords.Count; k++)
			{
				UnityEngine.Object.Instantiate(NullObj).transform.SetParent(sContent, false);
			}
			StartCoroutine(FillSkins());
			_touchEnabled = true;
			TouchCanvasGrp.enabled = true;
			return;
		}
		Cfg_Award_JsonData value = null;
		if (m_ItemRecords != null && m_ItemRecords.Count >= 1)
		{
			Cfg_Award_JsonReader reader = Singleton<CfgMgr>.Ref().GetFile("Cfg_Award_Json.json") as Cfg_Award_JsonReader;
			int rarity = (reader != null && reader.DataInFile.TryGetValue(m_ItemRecords[0].Awardid, out value)) ? value.rare : 0;
			int siblingIndex = 0;
			for (int i = 0; i < m_ItemRecords.Count; i++)
			{
				Vector3 position = new Vector3((Spacing + CellWidth) * (float)(i - 1), 0f, 0f);
				Transform backEffect = InitCardRarityBackEffect(rarity, position);
				if (backEffect != null)
				{
					backEffect.SetSiblingIndex(siblingIndex);
					siblingIndex++;
				}
				Transform item = CreateItem(m_ItemRecords[i], i + 1);
				if (item.GetComponent<CommonCardItem>() == null && backEffect != null)
				{
					backEffect.gameObject.SetActive(false);
				}
				if (item == null)
				{
					if (backEffect != null)
					{
						// PORT?: the original destroys the Transform itself (no .gameObject), which Unity refuses.
						backEffect.DestroyImmediate();
					}
					continue;
				}
				item.localPosition = position;
				item.SetSiblingIndex(siblingIndex);
				Sequence sequence = DOTween.Sequence();
				sequence = sequence.Append(TweenToScale(item, SCALE_MIN, Vector3.one, Ease.InExpo, SCALE_TIME));
				sequence = sequence.Append(TweenToScale(item, item.localScale, new Vector3(1.1f, 1.1f, 1.1f), Ease.InExpo, SCALE_OUT_EXPO).SetDelay(0.01f));
				sequence = sequence.Append(TweenToScale(item, item.localScale, Vector3.one, Ease.InExpo, SCALE_IN_EXPO));
				siblingIndex++;
				if (backEffect != null)
				{
					sequence.OnUpdate(delegate
					{
						backEffect.localScale = item.localScale;
					});
				}
			}
			InitCardRarityFrontEffect(rarity);
		}
		_touchEnabled = true;
		TouchCanvasGrp.enabled = true;
	}

	private Transform InitCardRarityBackEffect(int rarity, Vector3 position)
	{
		if (rarity < 2 || !(sContent != null))
		{
			return null;
		}
		GameObject effect = UnityEngine.Object.Instantiate(BackRareEffects[rarity - 2]);
		UITools.AddChildToParent(sContent, effect.transform);
		effect.transform.localPosition = position;
		return effect.transform;
	}

	private void InitCardRarityFrontEffect(int rarity)
	{
		if (rarity >= 2 && sContent != null)
		{
			GameObject effect = UnityEngine.Object.Instantiate(FrontRareEffects[rarity - 2]);
			UITools.AddChildToParent(CardRarityFrontEffectTrans, effect.transform);
			effect.transform.localPosition = Vector3.zero;
			effect.transform.SetAsLastSibling();
			SetEffectLayer(effect.transform);
		}
	}

	private Tweener TweenToScale(Transform trans, Vector3 from, Vector3 to, Ease easeType = Ease.Linear, float time = 0.25f)
	{
		trans.localScale = from;
		return trans.DOScale(to, time).SetEase(easeType);
	}

	private void OnClickAward(CommonCardItem cardItem)
	{
		int extraData = cardItem.ExtraData;
		if (_selectedIndex != extraData)
		{
			ItemId = cardItem.AwardSelectId;
			_selectedIndex = extraData;
			ShowEffect(cardItem);
		}
	}

	private void OnClickAward(CommonHeroAndEquipAward cardItem)
	{
		int extraData = cardItem.ExtraData;
		if (_selectedIndex != extraData)
		{
			ItemId = cardItem.AwardSelectId;
			_selectedIndex = extraData;
			ShowEffect(cardItem);
		}
	}

	private void OnLongClick(CommonCardItem commonCardItem)
	{
		Debug.LogFormat("OnLongClick:{0}", commonCardItem.name);
		if (_touchEnabled)
		{
			Singleton<CardController>.Ref().ShowCardDetailInfoLayer(commonCardItem.GetBaseCard());
		}
	}

	private void OnClickAward(UICommonTalentStoneAward talentStoneItem)
	{
		int extraData = talentStoneItem.ExtraData;
		if (_selectedIndex != extraData)
		{
			ItemId = talentStoneItem.AwardSelectId;
			_selectedIndex = extraData;
			ShowEffect(talentStoneItem);
		}
	}

	private void OnClickAward(CommonAwardItem awardItem)
	{
		if (!awardItem.NotCanSelected)
		{
			int extraData = awardItem.ExtraData;
			if (_selectedIndex != extraData)
			{
				ItemId = awardItem.AwardSelectId;
				_selectedIndex = extraData;
				ShowEffect(awardItem);
			}
		}
	}

	private void OnLongClick(CommonAwardItem awardItem)
	{
		if (_touchEnabled)
		{
			awardItem.ShowItemTips();
		}
	}

	private void OnLongClick(UICommonTalentStoneAward talentStoneItem)
	{
		if (_touchEnabled)
		{
			talentStoneItem.ShowItemTips();
		}
	}

	private void OnLongClick(CommonHeroAndEquipAward commonHeroAndEquipAward)
	{
		Debug.LogFormat("OnLongClick:{0}", commonHeroAndEquipAward.name);
		if (_touchEnabled)
		{
			Singleton<CardController>.Ref().ShowCardDetailInfoLayer(commonHeroAndEquipAward.GetBaseCard());
		}
	}

	public void OnClickCloseBtn()
	{
		LayerManager.CloseLayer();
	}

	public void OnClickReceiveBtn()
	{
		if (string.IsNullOrEmpty(_noReceiveTips))
		{
			if (mCallback != null)
			{
				LayerManager.CloseLayer();
				if (mCallback != null)
				{
					mCallback(ItemId);
				}
			}
		}
		else
		{
			ToastManage.MakeUIText(_noReceiveTips);
		}
	}

	private void HideSomeObject()
	{
		BtnLeftScroller.SetActive(false);
		BtnRightScroller.SetActive(false);
		sContent.gameObject.SetActive(false);
		Btns.SetActive(false);
		UIPageView.gameObject.SetActive(false);
		BottomTipsTxt.gameObject.SetActive(false);
		SmallTitleGameObject.gameObject.SetActive(false);
	}

	private void OnAnimFinish(object[] param)
	{
		BtnTouchClose.gameObject.SetActive(true);
	}

	private void OnAnimHideTitle(object[] param)
	{
		TitleEffectObj.SetActive(false);
	}

	private void OnAnimTitleNum(object[] param)
	{
		if (TextTitleNum != null)
		{
			float duration = (float)param[0];
			TextTitleNumAnim.Do(TextTitleNum, duration, 0, false, 0f);
		}
	}

	public void OnClickTouchClose()
	{
		LayerManager.CloseLayerByName(new Intent(LayerType.UI_SelectAwardLayer_Prefab));
	}

	public void OnClickLeftPage()
	{
		_isHideEffect = true;
		_lastTime = Time.realtimeSinceStartup;
		CurrPageIndex = Mathf.Clamp(CurrPageIndex - 1, 1, PageIndex);
		refreshScrollView();
		if ((bool)UIPageView)
		{
			UIPageView.OnSnapPageItem(CurrPageIndex - 1);
		}
		HighlightBgEffectObj.gameObject.SetActive(false);
	}

	public void OnClickRightPage()
	{
		_isHideEffect = true;
		_lastTime = Time.realtimeSinceStartup;
		CurrPageIndex = Mathf.Clamp(CurrPageIndex + 1, 1, PageIndex);
		refreshScrollView();
		if ((bool)UIPageView)
		{
			UIPageView.OnSnapPageItem(CurrPageIndex - 1);
		}
		HighlightBgEffectObj.gameObject.SetActive(false);
	}

	private void refreshScrollView()
	{
		m_targetPos = 1f / (float)(PageIndex - 1) * (listPageValue[CurrPageIndex - 1] + -1f);
		uIMutilAwardScrollRect.m_targetPos = m_targetPos;
		PageState();
	}

	private void ShowEffect(Component component)
	{
		component.DOKill();
		HighlightBgEffectObj.SetActive(false);
		HighlightBgEffectObj.SetActive(true);
		UITools.AddChildToParent(component.transform, HighlightBgEffectObj.transform);
		HighlightBgEffectObj.transform.SetAsFirstSibling();
		if (_isSmall)
		{
			HighlightBgEffectObj.transform.localScale = Vector3.one;
			(HighlightBgEffectObj.transform as RectTransform).anchoredPosition = Vector2.zero;
		}
		else if (component.GetComponent<CommonHeroAndEquipAward>() != null)
		{
			HighlightBgEffectObj.transform.localScale = new Vector3(1f, 1.675f, 1f);
			(HighlightBgEffectObj.transform as RectTransform).anchoredPosition = new Vector2(0f, 14.2f);
		}
		else
		{
			HighlightBgEffectObj.transform.localScale = new Vector3(1f, 1.5f, 1f);
			(HighlightBgEffectObj.transform as RectTransform).anchoredPosition = new Vector2(0f, 26f);
		}
		if (BtnReceive != null)
		{
			BtnReceive.interactable = ItemId > 0;
		}
		AudioMgr.PlayEffect(UIPlaySound.CommonSoundType.Btn001.ToString(), null, false, true);
	}
}
