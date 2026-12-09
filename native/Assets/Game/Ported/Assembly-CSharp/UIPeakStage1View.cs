// Ported from the 2.1 arm64 build (UIPeakStage1View). All methods ported, incl. the .ctor field initializers
// (_cardIcons, _animPlayTime/_animDelayTime/_animWaitTimeScale/_animThinkingTime = 0.8/0.4/0.65/9.5, read from the .so),
// the coroutine <DelayShowCardCo>d__46, the closures <>c__DisplayClass54_0 (ShowCardDetail), 58_0 (FlipCard),
// 60_0 (RefreshMyCardStatus), 61_0 (RefreshCardStatusWhenTeamFull), 62_0 (RefreshHeroCardsWithSameType),
// 70_0 (OnRsp1472), the static lambdas <>c.<CheckHaveSkin>b__67_0 / <GetDefauleSkin>b__75_0 / <OnCliCkSwitchSkin>b__78_0
// and the instance lambda <OnCliCkSwitchSkin>b__78_1, all written as C# lambdas.
// Float literals read from the .so: 0.8 (skill icon / card / timer scale), 0.2 (timer anim time). No jump tables.
using System.Collections;
using System.Collections.Generic;
using DG.Tweening;
using Game.Config;
using Game.Controller;
using Game.Manager;
using Game.Model;
using Game.UI.Logic;
using Tools;
using UnityEngine;
using UnityEngine.UI;

public class UIPeakStage1View : RecycleAsset
{
	private const float TIMER_ANIM_TIME = 0.2f;

	private const float TIMER_INIT_ALPHA = 0.5f;

	private const float TIMER_INIT_SCALE = 0.8f;

	public CanvasGroup TimerCanvasGrp;

	public RectTransform TranTimer;

	public Text TextTimerTitle;

	public Color DefaultColor;

	public Color CustomColor;

	public UIPeakTimerogerss PeakTimerogerss;

	public GameObject LeftHeroFx;

	public Image ImageLeftHero;

	public Text TextLeftHeroName;

	public Text TextLeftHeroCareer;

	public RectTransform LeftCard;

	public RectTransform LeftPanelSkill;

	public RectTransform LeftTouchMask;

	public Button BtnSwitchSkin;

	public GameObject RightHeroFx;

	public Image ImageRightHero;

	public Text TextRightHeroName;

	public Text TextRightHeroCareer;

	public RectTransform RightCard;

	public RectTransform TranHeroCardList;

	public RectTransform TranEquipCardList;

	public RectTransform TranItemCardList;

	public Image ImgSelectHeroCardLight;

	public Button BtnOk;

	private PeakModel _peakModel;

	private PeakController _peakController;

	private List<CommonCardSimple> _cardIcons = new List<CommonCardSimple>();

	private CommonCardSimple _lastSelectCard;

	private bool _isHeroCardAnimPlaying;

	private CardModel.HeroCard _curHeroCard;

	private int _curSkinID;

	private float _animPlayTime = 0.8f;

	private float _animDelayTime = 0.4f;

	private float _animWaitTimeScale = 0.65f;

	private float _animThinkingTime = 9.5f;

	private readonly RectTransform CurHeroTeamPos;

	private void Awake()
	{
		_peakModel = Singleton<PeakModel>.Ref();
		_peakController = Singleton<PeakController>.Ref();
	}

	private void Start()
	{
		OnRegisterEvent();
		Init();
	}

	private void OnDestroy()
	{
		UnRegisterEvent();
		foreach (CommonCardSimple cardIcon in _cardIcons)
		{
			cardIcon.DoRecycle();
		}
		_cardIcons.Clear();
		_curHeroCard = null;
		_curSkinID = 0;
		_cardIcons = null;
		_lastSelectCard = null;
	}

	public void OnRegisterEvent()
	{
		UITools.ReceiveMessage(PeakController.ProtRsp1471, OnRsp1471);
		UITools.ReceiveMessage(PeakController.ProtRsp1472, OnRsp1472);
		UITools.ReceiveMessage(PeakController.ProtRsp1473, OnRsp1473);
		UITools.ReceiveMessage(PeakController.ProtRsp1475, OnRsp1475);
	}

	public void UnRegisterEvent()
	{
		UITools.RemoveMessage(PeakController.ProtRsp1471, OnRsp1471);
		UITools.RemoveMessage(PeakController.ProtRsp1472, OnRsp1472);
		UITools.RemoveMessage(PeakController.ProtRsp1473, OnRsp1473);
		UITools.RemoveMessage(PeakController.ProtRsp1475, OnRsp1475);
	}

	public void Init()
	{
		BtnOk.interactable = false;
		CreateCardList();
		RefreshTimer();
		ShowTurnAnim();
		InitSectionStage();
	}

	private void CreateCardList()
	{
		_cardIcons.Clear();
		_isHeroCardAnimPlaying = true;
		int result = 0;
		int.TryParse(LoadConfigMgr.GetGlobalConfig("duelModeOneTageTime").value, out result);
		string[] array = LoadConfigMgr.GetGlobalConfig("duelModeThinkingTime").value.Split(';');
		float.TryParse(array[0], out _animPlayTime);
		float.TryParse(array[1], out _animDelayTime);
		float.TryParse(array[2], out _animWaitTimeScale);
		float.TryParse(array[3], out _animThinkingTime);
		int endTime = _peakModel.peakStageObj.endTime;
		// the original subtracts in 32 bits (w registers)
		int serverTime = (int)Singleton<TimeTools>.Ref().GetServerTime();
		StartCoroutine(DelayShowCardCo(_animThinkingTime <= (float)(endTime - serverTime - result)));
	}

	private void PlayAndCreateCard(PeakModel.PeakCard peakCard, float playTime, float delayTime)
	{
		CommonCardSimple commonCardSimple = CreateCard(GetCardParentTransform(peakCard.ty), peakCard.id, peakCard.lv, peakCard.talentId);
		CheckCardStatus(commonCardSimple, peakCard);
		commonCardSimple.transform.localScale = Vector3.zero;
		DOTween.Sequence().Append(commonCardSimple.transform.DOScale(1f, playTime)).SetDelay(delayTime).SetEase(Ease.InOutExpo);
	}

	private IEnumerator DelayShowCardCo(bool isFrist)
	{
		float playTime = isFrist ? _animPlayTime : 0f;
		float delayTime = isFrist ? _animDelayTime : 0f;
		int num = _peakModel.heroPeakCards.Count;
		int num2 = _peakModel.equipPeakCards.Count;
		int num3 = _peakModel.itemPeakCards.Count;
		int total = num2 + num + num3;
		if (total >= 1)
		{
			for (int i = 0; i != total; i++)
			{
				PeakModel.PeakCard peakCard = _peakModel.GetPeakCard(i);
				CommonCardSimple commonCardSimple = CreateCard(GetCardParentTransform(peakCard.ty), peakCard.id, peakCard.lv, peakCard.talentId);
				CheckCardStatus(commonCardSimple, peakCard);
				commonCardSimple.transform.DOScale(0.8f, playTime).SetDelay(delayTime * (float)i).SetEase(Ease.InOutExpo);
			}
		}
		int cdTime = -1;
		if (isFrist)
		{
			cdTime = (int)((float)_peakModel.peakStageObj.cdTime - _animThinkingTime);
			yield return new WaitForSeconds(_animThinkingTime);
		}
		DoTimerProgressAnim();
		RefreshMyCardStatus();
		RefreshTimer(cdTime);
		_isHeroCardAnimPlaying = false;
		BtnOk.interactable = _peakModel.IsTurnMy();
		yield return null;
	}

	private CommonCardSimple CreateCard(Transform parent, int id, int lv, int talentId)
	{
		CommonCardSimple commonCardSimple = UxShareManager.CreateShareUI<CommonCardSimple>("CommonCardSimple", parent);
		commonCardSimple.Init(id, lv, 0, 0, talentId);
		commonCardSimple.SetTalentPositionOffset(new Vector2(11f, -7f), 1f);
		commonCardSimple.SetClickAction(OnClickHeroIcon);
		commonCardSimple.HideLv(true);
		commonCardSimple.HideRarity(true);
		if (!PeakController.IsRandomCardPool() && !PeakController.CheckIsArenaVs())
		{
			commonCardSimple.HideTalentIcon();
		}
		commonCardSimple.transform.localScale = Vector3.zero;
		_cardIcons.Add(commonCardSimple);
		return commonCardSimple;
	}

	private Transform GetCardParentTransform(CardModel.CardItemType ty)
	{
		switch (ty)
		{
		case CardModel.CardItemType.ItemCard:
			return TranItemCardList;
		case CardModel.CardItemType.EquipCard:
			return TranEquipCardList;
		default:
			return TranHeroCardList;
		}
	}

	private void RefreshTimer(int cdTime = -1)
	{
		bool flag = _peakModel.IsTurnMy();
		TextTimerTitle.text = LanguageMgr.LanguageUI(flag ? "ui_lobby_peak_select_heros" : "ui_lobby_peak_wait_for_the_other");
		TextTimerTitle.color = (flag ? DefaultColor : CustomColor);
		if (cdTime == -1)
		{
			cdTime = _peakModel.peakStageObj.cdTime;
		}
		PeakTimerogerss.Init(cdTime, _peakModel.peakStageObj.endTime, flag);
	}

	private Cfg_Hero_JsonData GetHeroCfg(int id)
	{
		Cfg_Hero_JsonData value = null;
		(Singleton<CfgMgr>.Ref().GetFile("Cfg_Hero_Json.json") as Cfg_Hero_JsonReader).DataInFile.TryGetValue(id, out value);
		return value;
	}

	private void ShowTurnAnim()
	{
		bool flag = _peakModel.IsTurnMy();
		LeftHeroFx.gameObject.SetActive(flag);
		RightHeroFx.gameObject.SetActive(!flag);
	}

	private void ShowhHeroCardDetail(int id, int selectUserID, int skinID, int heroLv, int talentID, CardModel.HeroCard heroCard)
	{
		bool flag = PlayerModel.IsMyTeam(selectUserID);
		Image image;
		Text text;
		Text text2;
		RectTransform rectTransform;
		if (flag)
		{
			image = ImageLeftHero;
			text = TextLeftHeroName;
			text2 = TextLeftHeroCareer;
			rectTransform = LeftCard;
		}
		else
		{
			image = ImageRightHero;
			text = TextRightHeroName;
			text2 = TextRightHeroCareer;
			rectTransform = RightCard;
		}
		rectTransform.gameObject.SetActive(false);
		image.gameObject.SetActive(true);
		LeftTouchMask.gameObject.SetActive(false);
		Cfg_Hero_JsonData heroCfg = GetHeroCfg(id);
		Sprite sprite = AssetBundleManager.Instance.LoadAsset<Sprite>(heroCfg.GetPeakPortrait(skinID));
		if (sprite != null)
		{
			image.sprite = sprite;
		}
		text.text = heroCfg.hero_name1;
		text2.text = heroCfg.hero_name;
		if (flag)
		{
			CreateSkillList(heroCard, heroLv, talentID);
		}
	}

	private void ShowhEquipOrItemCardDetail(int id, int selectUserID, int lv)
	{
		bool flag = PlayerModel.IsMyTeam(selectUserID);
		Image image = (flag ? ImageLeftHero : ImageRightHero);
		RectTransform rectTransform = (flag ? LeftCard : RightCard);
		image.gameObject.SetActive(false);
		rectTransform.gameObject.SetActive(true);
		LeftTouchMask.gameObject.SetActive(false);
		CommonCardDetail componentInChildren = rectTransform.GetComponentInChildren<CommonCardDetail>();
		if (componentInChildren != null)
		{
			componentInChildren.DoRecycle();
		}
		CardModel.CardDetail cardDetail = Singleton<CardModel>.Ref().CreateSingleCardDetail(id, 0, 0, lv, 1);
		UxShareManager.CreateShareUI<CommonCardDetail>("CommonCardDetail", rectTransform).Init(cardDetail, false, false);
	}

	private void ShowCardDetail(int id, int selectUserID, int skinID)
	{
		CommonCardSimple commonCardSimple = _cardIcons.Find((CommonCardSimple c) => c.GetID() == id);
		switch (commonCardSimple.GetBaseCard().ty)
		{
		case CardModel.CardItemType.HeroCard:
			ShowhHeroCardDetail(id, selectUserID, skinID, commonCardSimple.GetLv(), commonCardSimple.GetHeroTalentID(), commonCardSimple.GetBaseCard() as CardModel.HeroCard);
			break;
		case CardModel.CardItemType.EquipCard:
		case CardModel.CardItemType.ItemCard:
			ShowhEquipOrItemCardDetail(id, selectUserID, commonCardSimple.GetLv());
			break;
		}
	}

	private void ShowClickCardFx(CommonCardSimple commonCardItem)
	{
		if (!ImgSelectHeroCardLight.gameObject.activeSelf)
		{
			ImgSelectHeroCardLight.gameObject.SetActive(true);
		}
		if (commonCardItem != null)
		{
			ImgSelectHeroCardLight.transform.SetParent(commonCardItem.transform, false);
			ImgSelectHeroCardLight.transform.SetSiblingIndex(commonCardItem.GetHeroTalentSiblingIndex() - 1);
		}
		ImgSelectHeroCardLight.transform.localPosition = Vector3.zero;
	}

	private void HideClickCardFx()
	{
		ImgSelectHeroCardLight.gameObject.SetActive(false);
	}

	private void FlipCard(int id, bool flipAnim)
	{
		CommonCardSimple commonCardSimple = _cardIcons.Find((CommonCardSimple c) => c.GetID() == id);
		if (commonCardSimple != null)
		{
			if (flipAnim)
			{
				commonCardSimple.SetFlipAnim();
			}
			else
			{
				commonCardSimple.SetFlip();
			}
		}
	}

	private void CheckCardStatus(CommonCardSimple commonCardSimple, PeakModel.PeakCard peakCard)
	{
		if (_peakModel.CheckCardInMyTeam(peakCard.id) || _peakModel.CheckCardInOtherTeam(peakCard.id))
		{
			commonCardSimple.SetFlip();
		}
	}

	private void RefreshMyCardStatus()
	{
		bool num = RefreshCardStatusWhenTeamFull(CardModel.CardItemType.HeroCard);
		RefreshCardStatusWhenTeamFull(CardModel.CardItemType.EquipCard);
		RefreshCardStatusWhenTeamFull(CardModel.CardItemType.ItemCard);
		if (num)
		{
			return;
		}
		foreach (global::Protocol.Role role in _peakModel.peakStageObj.peakStage.Left.Roles)
		{
			PeakModel.PeakCard peakCard = _peakModel.heroPeakCards.Find((PeakModel.PeakCard p) => p.id == role.Rolecfgid);
			if (peakCard != null)
			{
				RefreshHeroCardsWithSameType(peakCard.id, peakCard.colorTy);
			}
		}
	}

	private bool RefreshCardStatusWhenTeamFull(CardModel.CardItemType cardItemType)
	{
		global::Protocol.PeakStage peakStage = _peakModel.peakStageObj.peakStage;
		if (cardItemType == CardModel.CardItemType.HeroCard && peakStage.Left.Roles.Count < 4)
		{
			return false;
		}
		if (cardItemType == CardModel.CardItemType.EquipCard && peakStage.Left.Equips.Count < 4)
		{
			return false;
		}
		if (cardItemType == CardModel.CardItemType.ItemCard && peakStage.Left.Items.Count < 2)
		{
			return false;
		}
		_cardIcons.ForEach(delegate(CommonCardSimple c)
		{
			if (c.GetBaseCard().ty == cardItemType)
			{
				c.SetInteractable(false);
			}
		});
		return true;
	}

	private void RefreshHeroCardsWithSameType(int id, int colorTy)
	{
		List<CommonCardSimple> list = _cardIcons.FindAll((CommonCardSimple c) => c.GetBaseCard().colorTy == colorTy && c.GetID() != id);
		if (list == null)
		{
			return;
		}
		foreach (CommonCardSimple item in list)
		{
			item.SetInteractable(false);
		}
	}

	private void ClearHeroCardCache()
	{
		_curSkinID = 0;
		BtnSwitchSkin.gameObject.SetActive(false);
	}

	private void ClearSkillList()
	{
		SkillIcon[] componentsInChildren = LeftPanelSkill.GetComponentsInChildren<SkillIcon>();
		for (int i = 0; i < componentsInChildren.Length; i++)
		{
			componentsInChildren[i].DoRecycle();
		}
	}

	private void CreateSkillList(CardModel.HeroCard heroCard, int heroLv, int talentID)
	{
		_curHeroCard = heroCard;
		_curSkinID = 0;
		CheckHaveSkin();
		ClearSkillList();
		List<CardModel.HeroCard.Skill> list = ((talentID > 0) ? Cfg_HeroTalent_JsonReader.GetSkillList(talentID) : heroCard.skills);
		for (int i = 1; i < list.Count; i++)
		{
			Cfg_SkillDefine_JsonData cfgSkill = list[i].cfgSkill;
			if (cfgSkill.skill_type == 2 || cfgSkill.skill_type == 3)
			{
				SkillIcon skillIcon = UxShareManager.CreateShareUI<SkillIcon>("SkillIcon", LeftPanelSkill);
				skillIcon.transform.localScale = new Vector3(0.8f, 0.8f, 0.8f);
				skillIcon.Init(list[i].id, heroLv, talentID, OnClickSkillIcon);
			}
		}
	}

	private void ShowhSkillCardDetail(int id, int skillID, int heroLv, int flashCard, int talentID)
	{
		LeftCard.gameObject.SetActive(true);
		CommonCardDetail componentInChildren = LeftCard.GetComponentInChildren<CommonCardDetail>();
		if (componentInChildren != null)
		{
			componentInChildren.DoRecycle();
		}
		CardModel.CardDetail cardDetail = Singleton<CardModel>.Ref().CreateSingleSkillCardDetail(id, skillID, heroLv, flashCard, talentID);
		UxShareManager.CreateShareUI<CommonCardDetail>("CommonCardDetail", LeftCard).Init(cardDetail, false, false);
	}

	private void CheckHaveSkin()
	{
		bool active = false;
		if (_curHeroCard != null)
		{
			active = _curHeroCard.skins.FindAll((SkinModel.Skin s) => s.status == CollectingStatus.InUse || s.status == CollectingStatus.Activated).Count > 1;
		}
		BtnSwitchSkin.gameObject.SetActive(active);
	}

	private void RefreshHeroSkin(int id, int selectUserID, int skinID)
	{
		Image image;
		Text text;
		Text text2;
		RectTransform rectTransform;
		if (PlayerModel.IsMyTeam(selectUserID))
		{
			image = ImageLeftHero;
			text = TextLeftHeroName;
			text2 = TextLeftHeroCareer;
			rectTransform = LeftCard;
		}
		else
		{
			image = ImageRightHero;
			text = TextRightHeroName;
			text2 = TextRightHeroCareer;
			rectTransform = RightCard;
		}
		rectTransform.gameObject.SetActive(false);
		image.gameObject.SetActive(true);
		LeftTouchMask.gameObject.SetActive(false);
		Cfg_Hero_JsonData heroCfg = GetHeroCfg(id);
		Sprite sprite = AssetBundleManager.Instance.LoadAsset<Sprite>(heroCfg.GetPeakPortrait(skinID));
		if (sprite != null)
		{
			image.sprite = sprite;
		}
		text.text = heroCfg.hero_name1;
		text2.text = heroCfg.hero_name;
	}

	private void OnRsp1471(object[] param)
	{
		PeakModel.PeakStageObj peakStageObj = _peakModel.peakStageObj;
		FlipCard(peakStageObj.selectCardID, true);
		ShowCardDetail(peakStageObj.selectCardID, peakStageObj.selectUserID, peakStageObj.selectSkinID);
		if (_peakModel.IsTurnMy())
		{
			RefreshMyCardStatus();
		}
		BtnOk.interactable = _peakModel.IsTurnMy();
		_lastSelectCard = null;
	}

	private void OnRsp1472(object[] param)
	{
		PeakModel.PeakStageObj peakStageObj = _peakModel.peakStageObj;
		CommonCardSimple commonCardSimple = _cardIcons.Find((CommonCardSimple c) => c.GetID() == peakStageObj.selectCardID);
		if (commonCardSimple != null)
		{
			ShowClickCardFx(commonCardSimple);
		}
		ShowCardDetail(peakStageObj.selectCardID, peakStageObj.selectUserID, 0);
	}

	private void OnRsp1475(object[] param)
	{
		PeakModel.PeakStageObj peakStageObj = _peakModel.peakStageObj;
		if (PlayerModel.IsMyTeam(peakStageObj.selectUserID) && _curHeroCard != null && _curHeroCard.id == peakStageObj.selectCardID && peakStageObj.selectSkinID != 0)
		{
			_curSkinID = peakStageObj.selectSkinID;   // REVIVAL: the skin the server confirmed is the one on screen
		}
		RefreshHeroSkin(peakStageObj.selectCardID, peakStageObj.selectUserID, peakStageObj.selectSkinID);
	}

	private void OnRsp1473(object[] param)
	{
		BtnOk.interactable = _peakModel.IsTurnMy();
		ClearHeroCardCache();
		RefreshTimer();
		HideClickCardFx();
		ShowTurnAnim();
	}

	public void OnClickOK()
	{
		if (_isHeroCardAnimPlaying || !_peakModel.IsTurnMy())
		{
			return;
		}
		if (_lastSelectCard == null)
		{
			ToastManage.MakeUIText(LanguageMgr.LanguageUI("ui_lobby_peak_first_to_select_heros"));
			return;
		}
		HideClickCardFx();
		_lastSelectCard.SetFlipAnim();
		_peakController.OnReq1471(_lastSelectCard.GetID(), 2);
		BtnOk.interactable = false;
	}

	public void OnClickHeroIcon(CommonCardSimple commonCardItem)
	{
		if (!_isHeroCardAnimPlaying && _peakModel.IsTurnMy() && BtnOk.interactable)
		{
			_lastSelectCard = commonCardItem;
			ShowClickCardFx(commonCardItem);
			int defauleSkin = GetDefauleSkin();
			int iD = _lastSelectCard.GetID();
			ShowCardDetail(commonCardItem.GetID(), Singleton<PlayerModel>.Ref().AccountInfo.userId, defauleSkin);
			_curSkinID = defauleSkin;   // REVIVAL: CreateSkillList (via ShowCardDetail) had set it back to 0, see OnCliCkSwitchSkin
			_peakController.OnReq1471(iD, 1);
			if (defauleSkin != 0)
			{
				Debug.LogWarning(string.Format("OnClickHeroIcon cardID:{0}, skinID:{1}", iD, defauleSkin));
				_peakController.OnReq1475(iD, defauleSkin);
			}
		}
	}

	private int GetDefauleSkin()
	{
		CardModel.BaseCard baseCard = _lastSelectCard.GetBaseCard();
		if (baseCard.ty != CardModel.CardItemType.HeroCard)
		{
			return 0;
		}
		CardModel.HeroCard heroCard = baseCard as CardModel.HeroCard;
		int index = heroCard.skins.FindIndex((SkinModel.Skin s) => s.status == CollectingStatus.InUse);
		_curSkinID = heroCard.skins[index].id;
		return _curSkinID;
	}

	public void OnClickSkillIcon(int skillID, int heroLv, int talentID)
	{
		LeftTouchMask.gameObject.SetActive(true);
		if (_curHeroCard != null)
		{
			ShowhSkillCardDetail(_curHeroCard.id, skillID, heroLv, 0, talentID);
		}
	}

	public void OnClickCloseSkillIcon()
	{
		LeftTouchMask.gameObject.SetActive(false);
		LeftCard.gameObject.SetActive(false);
	}

	public void OnCliCkSwitchSkin()
	{
		if (_peakModel.IsTurnMy() && _curHeroCard != null)
		{
			List<SkinModel.Skin> list = _curHeroCard.skins.FindAll((SkinModel.Skin s) => s.status == CollectingStatus.InUse || s.status == CollectingStatus.Activated);
			if (list.Count == 0)
			{
				return;
			}
			// REVIVAL 2026-12-09: the button did nothing (player report). The original went from the last skin to 0, which the server
			// refused, and _curSkinID had been reset to 0 when the hero was shown, so the cycle started at the wrong skin. It now
			// steps from the skin on screen (kept by OnClickHeroIcon / OnRsp1475) to the next owned one and wraps to the first.
			int num = list.FindIndex((SkinModel.Skin s) => s.id == _curSkinID);
			_curSkinID = list[(num + 1) % list.Count].id;
			_peakController.OnReq1475(_curHeroCard.id, _curSkinID);
		}
	}

	private void InitSectionStage()
	{
		TimerCanvasGrp.alpha = 0f;
	}

	private void DoTimerProgressAnim()
	{
		TimerCanvasGrp.alpha = 0.5f;
		TimerCanvasGrp.DOFade(1f, 0.2f);
		TimerCanvasGrp.transform.localScale = Vector3.one * 0.8f;
		TimerCanvasGrp.transform.DOScale(1f, 0.2f);
	}
}
