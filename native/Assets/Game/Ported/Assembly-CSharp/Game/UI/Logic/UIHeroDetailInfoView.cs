// Ported from the 2.1 arm64 build (Game.UI.Logic.UIHeroDetailInfoView incl. <>c, <PlayUpgradeAnimCo>d__95,
// <PlayAttrTextAnim>d__96, <>c__DisplayClass96_0, <>c__DisplayClass107_0). All methods ported (incl. .cctor and ctor
// field initializers).
using System;
using System.Collections;
using System.Collections.Generic;
using DG.Tweening;
using Game.Config;
using Game.Controller;
using Game.Manager;
using Game.Manager.RedMgr;
using Game.Model;
using Game.UI.UIMgr;
using TMPro;
using Tools;
using UnityEngine;
using UnityEngine.UI;

namespace Game.UI.Logic
{
	[UIViewPath("UI_Lobby_Hero_Info_View")]
	public class UIHeroDetailInfoView : UIView<UIHeroDetailInfoView>
	{
		public Transform ImgStart;

		public TextMeshProUGUI TextStar;

		public Text LevelName;

		public Text Level;

		public OutlineEx OutlineTextlv;

		public Text HP;

		public Text Attack;

		public Image TypeIcon;

		public TextMeshProUGUI HeroName;

		public Text HeroicTitle;

		public RectTransform ProgressBar;

		public RectTransform ProgressBarFull;

		public Image CardRarityIcon;

		public GameObject LevelUpTip;

		public Text ProgressValue;

		public GameObject UnActiveObj;

		private RecycleAsset AnimProcressFull;

		public GameObject UpgradeObj;

		public GameObject UpgradeVfx;

		public GameObject UpgradeButton;

		public GameObject PreviewButton;

		public Button OverFlowConvertButton;

		public Text OverFlowConvertButtonTxt;

		public Color NormalCorlor_Covert;

		public Color DisabledColor_Covert;

		public Text ConsumeNum;

		public Text PreviewConsumeNum;

		public Color NormalColor = Color.white;

		public Color DisabledColor = Color.red;

		public UINumberAnim HPAnim;

		public UINumberAnim AttackAnim;

		public TextMeshProUGUI HPAddValue;

		public GameObject HPAddValueAnimObj;

		public TextMeshProUGUI AttackAddValue;

		public GameObject AttackAddValueAnimObj;

		public GameObject UpgradeEffect;

		public GameObject AttributeEffect;

		public Image FlashCardIcon;

		public Image SkinIcon;

		public Image TalentIcon;

		public Text TxtTalentProgress;

		public RectTransform FlashCardRedPointTrans;

		public RectTransform SkinRedPointTrans;

		public RectTransform TalentRedPointTrans;

		public Material GrayMaterial;

		public Color GrayColor = Color.gray;

		public Image[] SkillIcons;

		public GameObject[] SkillUpgradeAnimObj;

		public TextMeshProUGUI[] SkillUpgradeAddedValues;

		public UICardViewer[] UICardViewers;

		public GameObject TouchToCloseButton;

		public GameObject DerivativeCardsButton;

		public GameObject DerivativeCardPanel;

		public UICardDetailCell[] UIDerivativeCards;

		public BattleCardTipItem DerivativeCardSourceTipItem;

		private const string UpgradeBarAnimPath = "UI_Lobby_Card_ProgressBarFlowEffect_NoMask";

		private const string SKILL_UPGRADE_ANIM_ID = "UICardDetailInfoView.SkillUpgradeAnimID";

		private const string HP_UPGRADE_ANIM_ID = "UICardDetailInfoView.HPUpgradeAnimID";

		private const string ATTACK_UPGRADE_ANIM_ID = "UICardDetailInfoView.AttackUpgradeAnimID";

		private const string HERO_TYPE_ICON_FORMAT = "UI_Lobby_Basic_TypeIcon";

		private CardModel.BaseCard _baseCard;

		private List<CardModel.CardDetail> _cardDetailList = new List<CardModel.CardDetail>();

		private const float _maxProgressWidth = 184f;

		private static readonly WaitForSeconds _waitSeconds = new WaitForSeconds(0.1f);

		private const float _numberAnimTime = 0.65f;

		private const float _numberScaleAnimTime = 0.065f;

		private bool _isPlayUpgradeAnim;

		public override void OnEnter(Bundle bundle)
		{
			base.OnEnter(bundle);
			_baseCard = (bundle != null) ? bundle.GetObject<CardModel.BaseCard>("BaseCardKey") : null;
			InitUI();
		}

		protected override void OnDestroy()
		{
			base.OnDestroy();
			_cardDetailList.Clear();
			_cardDetailList = null;
			DoRecycle();
			_baseCard = null;
		}

		private void Reset()
		{
			SetConsumeState(true);
			_isPlayUpgradeAnim = false;
			StopAllCoroutines();
			DOTween.Kill(SKILL_UPGRADE_ANIM_ID);
			DOTween.Kill(HP_UPGRADE_ANIM_ID);
			DOTween.Kill(ATTACK_UPGRADE_ANIM_ID);
			AttackAddValue.text = string.Empty;
			HPAddValue.text = string.Empty;
			SetHPAddValueAnimEnabled(false);
			SetAttackAnimEnabled(false);
			Array.ForEach(SkillUpgradeAnimObj, delegate(GameObject obj)
			{
				obj.SetActive(false);
			});
			UpgradeEffect.SetActive(false);
			AttributeEffect.SetActive(false);
			ProgressValue.text = string.Empty;
			ProgressBarFull.gameObject.SetActive(false);
			UnActiveObj.SetActive(false);
			ProgressBar.sizeDelta = new Vector2(0f, ProgressBar.sizeDelta.y);
			UpgradeObj.SetActive(false);
			DerivativeCardsButton.SetActive(false);
			SetDerivativeCardsActive(false);
		}

		private void InitUI()
		{
			Reset();
			if (_baseCard == null)
			{
				return;
			}
			InitCardRarity(_baseCard.rare);
			UpgradeObj.SetActive(_baseCard.active);
			UnActiveObj.SetActive(!_baseCard.active);
			Cfg_Hero_JsonData config = Cfg_Hero_JsonReader.GetConfig(_baseCard.id);
			if (config != null)
			{
				TypeIcon.sprite = AssetBundleManager.Instance.LoadAsset<Sprite>(HeroTypeIcon(config.heroType));
				HeroName.text = config.hero_name1;
				HeroicTitle.text = config.hero_name;
			}
			SetFlashCardIcon(_baseCard.flashCardType);
			CardModel.HeroCard heroCard = _baseCard as CardModel.HeroCard;
			// PORT?: with no active skin the arm64 passes cfgLvUp.consumeId1 (the hero's card item ID) as the skin ID.
			SetSkinIcon((heroCard.activeSkinID != 0) ? heroCard.activeSkinID : heroCard.cfgLvUp.consumeId1, heroCard.activeSkinID == 0);
			SetSkinEnabled(heroCard.active || heroCard.OwnSkinNum() > 0);
			SetTalentIcon(heroCard.inUseTalentID);
			RefreshUI();
			RefreshRedPoint(CollectingType.FlashCard);
			RefreshRedPoint(CollectingType.Skin);
			RefreshRedPoint(CollectingType.Talent);
		}

		private void RefreshUI(bool isUpgrade = false)
		{
			if (_baseCard == null)
			{
				return;
			}
			CardModel.HeroCard heroCard = _baseCard as CardModel.HeroCard;
			TextStar.text = _baseCard.star.ToString();
			Level.text = _baseCard.lv.ToString();
			OutlineTextlv.effectColor = Constant.ImgCardRareColor[heroCard.cfg.rare - 1];
			LevelName.color = Constant.ImgCardRareColor[heroCard.cfg.rare - 1];
			// REVIVAL: also for a hero the player doesn't own (it kept the prefab's 100 and 0)
			if (heroCard.cfgLvUp != null)
			{
				HP.text = heroCard.cfgLvUp.hpMax.ToString();
				Attack.text = heroCard.cfgLvUp.attack.ToString();
			}
			if (heroCard.active)
			{
				RefreshProgress(heroCard.cfgLvUp);
			}
			if (isUpgrade)
			{
				PlayUpgradeAnim();
			}
			UpdateSkillDatas(heroCard.inUseTalentID);
			SetTalentProgress();
		}

		private void UpdateSkillDatas(int talentID = 0)
		{
			CreateSkillDatas(talentID);
			int count = Mathf.Min(SkillIcons.Length, _cardDetailList.Count);
			for (int i = 0; i < count; i++)
			{
				CardModel.CardDetail cardDetail = _cardDetailList[i];
				SkillIcons[i].sprite = UITools.LoadObject<Sprite>(cardDetail.icon);
				UICardViewers[i].cardDetail = cardDetail;
			}
			DerivativeCardsButton.SetActive(ExistsDerivativeCard());
		}

		private void DoRecycle()
		{
			if (AnimProcressFull != null)
			{
				AnimProcressFull.DoRecycle();
				AnimProcressFull = null;
			}
		}

		private void InitCardRarity(int rare)
		{
			Sprite sprite = UITools.LoadObject<Sprite>(LoadConfigMgr.GetResourceCode(Constant.ImgCardRarePaths[rare - 1]));
			if (sprite != null)
			{
				CardRarityIcon.sprite = sprite;
			}
		}

		private void RefreshProgress(Cfg_HeroLvUp_JsonData lvUpJsonData)
		{
			if (lvUpJsonData == null)
			{
				return;
			}
			ConsumeNum.text = lvUpJsonData.consumeNum2.ToString();
			PreviewConsumeNum.text = lvUpJsonData.consumeNum2.ToString();
			ItemModel.Item item = Singleton<ItemModel>.Ref().GetItem(lvUpJsonData.consumeId1);
			DoProcress((item != null) ? item.num : 0, lvUpJsonData.consumeNum1);
			AddUpgradeBarAnim(lvUpJsonData.consumeId1, lvUpJsonData.consumeNum1, lvUpJsonData.consumeId2, lvUpJsonData.consumeNum2, lvUpJsonData.needCardTotalLevel);
			if (lvUpJsonData.consumeNum1 == -1)
			{
				UpgradeButton.SetActive(false);
				UpgradeVfx.SetActive(false);
				PreviewButton.SetActive(false);
				return;
			}
			bool enough1 = Singleton<ItemModel>.Ref().IsEnough(lvUpJsonData.consumeId1, lvUpJsonData.consumeNum1);
			bool enough2 = Singleton<ItemModel>.Ref().IsEnough(lvUpJsonData.consumeId2, lvUpJsonData.consumeNum2);
			bool totalLevel = Singleton<CardModel>.Ref().CheckNeedCardTotalLevel(lvUpJsonData.needCardTotalLevel);
			bool upgradable = enough1 & enough2 & totalLevel;
			UpgradeButton.SetActive(upgradable);
			UpgradeVfx.SetActive(upgradable);
			PreviewButton.SetActive(!upgradable);
		}

		private void SetConsumeState(bool enabled)
		{
			PreviewConsumeNum.color = enabled ? NormalColor : DisabledColor;
		}

		private void AddUpgradeBarAnim(int consumeId1, int consumeNum1, int consumeId2, int consumeNum2, int needTotalLv)
		{
			if (consumeNum1 == -1)
			{
				if (AnimProcressFull != null)
				{
					AnimProcressFull.gameObject.SetActive(false);
				}
				return;
			}
			bool enough1 = Singleton<ItemModel>.Ref().IsEnough(consumeId1, consumeNum1);
			bool enough2 = Singleton<ItemModel>.Ref().IsEnough(consumeId2, consumeNum2);
			bool upgradable = enough1 & enough2 & Singleton<CardModel>.Ref().CheckNeedCardTotalLevel(needTotalLv);
			LevelUpTip.SetActive(upgradable);
			if (AnimProcressFull != null)
			{
				AnimProcressFull.gameObject.SetActive(upgradable);
			}
			else if (upgradable)
			{
				AssetBundleManager.Instance.LoadPrefabAsync(LoadConfigMgr.GetResourceCode(UpgradeBarAnimPath), delegate(RecycleAsset asset)
				{
					AnimProcressFull = asset;
					UITools.AddChildToParent(ProgressBarFull.transform, AnimProcressFull.transform);
					(AnimProcressFull.transform as RectTransform).anchoredPosition3D = Vector3.zero;
				});
			}
		}

		private void DoProcress(int num, int needNum)
		{
			if (needNum != -1)
			{
				ProgressValue.text = string.Format("{0}/{1}", num, needNum);
				OverFlowConvertButton.gameObject.SetActive(false);
				ProgressBarFull.GetComponent<Image>().color = Color.white;
			}
			else
			{
				ProgressValue.text = string.Format("{0}/Max", num);
				OverFlowConvertButton.gameObject.SetActive(true);
				SetOverFlowConvertButton(num > 0);
				ProgressBarFull.GetComponent<Image>().color = Color.clear;
			}
			Vector2 sizeDelta = Vector2.zero;
			if (needNum >= 1)
			{
				int clamped = Mathf.Clamp(num, 0, needNum);
				sizeDelta = new Vector2((float)clamped * _maxProgressWidth / (float)needNum, ProgressBarFull.sizeDelta.y);
			}
			else
			{
				sizeDelta = new Vector2(_maxProgressWidth, ProgressBarFull.sizeDelta.y);
			}
			ProgressBarFull.gameObject.SetActive(num >= needNum);
			ProgressBar.gameObject.SetActive(num < needNum);
			LevelUpTip.SetActive(num >= needNum && needNum != -1);
			((num >= needNum) ? ProgressBarFull : ProgressBar).sizeDelta = sizeDelta;
		}

		private void SetOverFlowConvertButton(bool enable)
		{
			if (OverFlowConvertButton != null)
			{
				OverFlowConvertButton.image.sprite = enable ? OverFlowConvertButton.spriteState.pressedSprite : OverFlowConvertButton.spriteState.disabledSprite;
			}
			if (OverFlowConvertButtonTxt != null)
			{
				OverFlowConvertButtonTxt.color = enable ? NormalCorlor_Covert : DisabledColor_Covert;
			}
		}

		private string HeroTypeIcon(int type)
		{
			string typeName;
			switch (type)
			{
			case 1:
				typeName = "Defense";
				break;
			case 2:
				typeName = "Attack";
				break;
			case 3:
				typeName = "Magic";
				break;
			case 4:
				typeName = "Assistant";
				break;
			case 5:
				typeName = "Expert";
				break;
			default:
				typeName = string.Empty;
				break;
			}
			return string.Format(LoadConfigMgr.GetResourceCode(HERO_TYPE_ICON_FORMAT), typeName);
		}

		private void SetFlashCardIcon(int flashCardType)
		{
			FlashCardIcon.sprite = UITools.LoadObject<Sprite>(UIFlashCardOverviewLayer.IconPath(flashCardType));
		}

		private void SetSkinIcon(int skinId, bool defaultSkin = false)
		{
			SkinIcon.sprite = UITools.LoadObject<Sprite>(UISkinOverviewLayer.IconPath(skinId, defaultSkin));
		}

		private void SetSkinEnabled(bool enabled = true)
		{
			SkinIcon.material = enabled ? null : GrayMaterial;
			SkinIcon.color = enabled ? Color.white : GrayColor;
		}

		private void SetTalentIcon(int talentID)
		{
			string path;
			if (talentID < 1)
			{
				path = LoadConfigMgr.GetResourceCode("UI_Common_Talent_IconDefault");
			}
			else
			{
				Cfg_HeroTalent_JsonData config = Cfg_HeroTalent_JsonReader.GetConfig(talentID);
				path = (config != null) ? config.icon : null;
			}
			TalentIcon.sprite = UITools.LoadObject<Sprite>(path);
		}

		private void SetTalentProgress()
		{
			if (TxtTalentProgress != null)
			{
				int id = _baseCard.id;
				// REVIVAL: one line. The box is barely wide enough, and at PC resolutions the font's rounding made it wrap ("0/" + "3").
				TxtTalentProgress.horizontalOverflow = HorizontalWrapMode.Overflow;
				TxtTalentProgress.text = string.Format("{0}/{1}", Singleton<TalentModel>.Ref().GetHeroLearnedTalentNum(id), TalentModel.GetHeroMaxTalentNum(id));
			}
		}

		private void SyncHeroTalentConsumeNum(int heroID)
		{
			int learningNextTalentConsumeNum = Singleton<TalentModel>.Ref().GetLearningNextTalentConsumeNum(heroID);
			int heroUnlockableTalentNum = Singleton<TalentModel>.Ref().GetHeroUnlockableTalentNum(heroID);
			UITools.DispatchMessage("UITalentOverviewLayer.ConsumeItemNumChangedEvent", learningNextTalentConsumeNum, heroUnlockableTalentNum > 0);
		}

		private void CreateSkillDatas(int talentID = 0)
		{
			_cardDetailList.Clear();
			List<CardModel.CardDetail> list = Singleton<CardModel>.Ref().CreateCardDetail(_baseCard.id, -1, talentID);
			if (list != null && list.Count >= 1)
			{
				for (int i = 0; i < list.Count; i++)
				{
					CardModel.CardDetail cardDetail = list[i];
					switch (cardDetail.ty)
					{
					case CardModel.CardDetailType.SuperCard:
					case CardModel.CardDetailType.AtkCard:
					case CardModel.CardDetailType.SkillCard:
					case CardModel.CardDetailType.ExtCard:
						_cardDetailList.Add(cardDetail);
						break;
					}
				}
			}
			_cardDetailList.Sort((CardModel.CardDetail a, CardModel.CardDetail b) => a.ty.CompareTo(b.ty));
		}

		private bool ExistsDerivativeCard()
		{
			return _cardDetailList.Exists((CardModel.CardDetail c) => c.ty == CardModel.CardDetailType.ExtCard);
		}

		private void CheckDerivativeCards()
		{
			List<CardModel.CardDetail> list = _cardDetailList.FindAll((CardModel.CardDetail c) => c.ty == CardModel.CardDetailType.ExtCard);
			if (list != null && list.Count >= 1)
			{
				CreateDerivativeCardList(list);
				SetDerivativeCardSourceAttr(list[0]);
				SetDerivativeCardsActive(true);
				SetTouchToCloseButton(true);
			}
		}

		private void CreateDerivativeCardList(List<CardModel.CardDetail> extCards)
		{
			if (UIDerivativeCards == null || UIDerivativeCards.Length == 0)
			{
				return;
			}
			UIDerivativeCards = Revival.Game.ExtraCards.Places(UIDerivativeCards, extCards != null ? extCards.Count : 0, DerivativeCardPanel);   // REVIVAL: more than three
			for (int i = 0; i < UIDerivativeCards.Length; i++)
			{
				bool active = extCards != null && extCards.Count > i;
				UIDerivativeCards[i].gameObject.SetActive(active);
				if (active)
				{
					UIDerivativeCards[i].Init(extCards[i], false, false);
				}
			}
		}

		private void SetDerivativeCardSourceAttr(CardModel.CardDetail cardDetail)
		{
			if (cardDetail != null && cardDetail.cfgHero != null)
			{
				string careerIcon = cardDetail.cfgHero.career_icon;
				string name = cardDetail.cfgHero.hero_name + ":" + LanguageMgr.LanguageUI("UI_Lobby_InfoContent_Prefab_10");
				string color = Constant.ColorList16[cardDetail.cfgHero.heroType - 1];
				if (DerivativeCardSourceTipItem != null)
				{
					DerivativeCardSourceTipItem.FillUI(name, careerIcon, "");
					DerivativeCardSourceTipItem.SetColoredTitleBg(color);
				}
			}
		}

		private void SetDerivativeCardsActive(bool active = true)
		{
			if (DerivativeCardPanel != null && DerivativeCardPanel.activeSelf != active)
			{
				DerivativeCardPanel.SetActive(active);
			}
		}

		private void SetTouchToCloseButton(bool active = true)
		{
			if (TouchToCloseButton != null && TouchToCloseButton.activeSelf != active)
			{
				TouchToCloseButton.SetActive(active);
			}
		}

		private void PlayUpgradeAnim()
		{
			StopCoroutine("PlayUpgradeAnimCo");
			StartCoroutine("PlayUpgradeAnimCo");
		}

		private IEnumerator PlayUpgradeAnimCo()
		{
			_isPlayUpgradeAnim = true;
			ResetAttrValue();
			UpgradeEffect.gameObject.SetActive(true);
			AttributeEffect.gameObject.SetActive(true);
			yield return _waitSeconds;
			PlayUpgradeEffect();
			yield return PlayAttrTextAnim();
			_isPlayUpgradeAnim = false;
		}

		private IEnumerator PlayAttrTextAnim()
		{
			Cfg_HeroLvUp_JsonReader reader = Singleton<CfgMgr>.Ref().GetFile("Cfg_HeroLvUp_Json.json") as Cfg_HeroLvUp_JsonReader;
			Cfg_HeroLvUp_JsonData lvUpCfg = reader.GetHeroLvUpCfg(_baseCard.id, _baseCard.lv);
			HPAnim.Do(HP, _numberAnimTime, lvUpCfg.hpMax);
			AttackAnim.Do(Attack, _numberAnimTime, lvUpCfg.attack);
			int hpAdded = int.Parse(HPAddValue.text);
			HPAddValue.text = string.Format("+{0}", hpAdded);
			DOTween.Kill(HP_UPGRADE_ANIM_ID);
			Sequence hpSequence = DOTween.Sequence();
			hpSequence.Append(HP.transform.DOScale(1.4f, _numberScaleAnimTime));
			hpSequence.Append(HP.transform.DOScale(1f, _numberScaleAnimTime));
			hpSequence.OnStart(delegate
			{
				SetHPAddValueAnimEnabled(false);
			}).OnComplete(delegate
			{
				SetHPAddValueAnimEnabled(hpAdded > 0);
			}).SetLoops(hpAdded)
				.SetId(HP_UPGRADE_ANIM_ID);
			int attackAdded = int.Parse(AttackAddValue.text);
			AttackAddValue.text = string.Format("+{0}", attackAdded);
			if (attackAdded >= 1)
			{
				DOTween.Kill(ATTACK_UPGRADE_ANIM_ID);
				Sequence attackSequence = DOTween.Sequence();
				attackSequence.Append(Attack.transform.DOScale(1.4f, _numberScaleAnimTime));
				attackSequence.Append(Attack.transform.DOScale(1f, _numberScaleAnimTime));
				// Faithful: the arm64 passes the HP loop count (hpAdded, <>c__DisplayClass96_0+0x18) to SetLoops here too.
				attackSequence.OnStart(delegate
				{
					SetAttackAnimEnabled(false);
				}).OnComplete(delegate
				{
					SetAttackAnimEnabled(attackAdded > 0);
				}).SetLoops(hpAdded)
					.SetId(ATTACK_UPGRADE_ANIM_ID);
			}
			PlaySkillUpgradeAnim(_baseCard.lv - 1);
			yield return null;
		}

		private void PlaySkillUpgradeAnim(int level)
		{
			Array.ForEach(SkillUpgradeAnimObj, delegate(GameObject obj)
			{
				obj.SetActive(false);
			});
			if (_baseCard == null)
			{
				return;
			}
			List<CardModel.CardUpdateTipsCell> cells = CardModel.CreateHeroCardUpgradeTipsCells(_baseCard.id, level, in _cardDetailList);
			int count = Mathf.Min(cells.Count, SkillUpgradeAnimObj.Length);
			for (int i = 0; i < count; i++)
			{
				int skillAddedAttack = CardModel.GetSkillAddedAttack(cells[i]);
				SkillUpgradeAnimObj[i].SetActive(skillAddedAttack > 0);
				SkillUpgradeAddedValues[i].text = string.Format("+{0}", skillAddedAttack);
			}
		}

		private void ResetAttrValue()
		{
			Cfg_HeroLvUp_JsonReader reader = Singleton<CfgMgr>.Ref().GetFile("Cfg_HeroLvUp_Json.json") as Cfg_HeroLvUp_JsonReader;
			Cfg_HeroLvUp_JsonData curCfg = reader.GetHeroLvUpCfg(_baseCard.id, _baseCard.lv);
			Cfg_HeroLvUp_JsonData lastCfg = reader.GetHeroLvUpCfg(_baseCard.id, _baseCard.lv - 1);
			HP.text = lastCfg.hpMax.ToString();
			Attack.text = lastCfg.attack.ToString();
			HPAddValue.text = (curCfg.hpMax - lastCfg.hpMax).ToString();
			AttackAddValue.text = (curCfg.attack - lastCfg.attack).ToString();
		}

		private void PlayUpgradeEffect()
		{
			if (_baseCard == null)
			{
				return;
			}
			Cfg_HeroSkin_JsonData config = Cfg_HeroSkin_JsonReader.GetConfig(SkinModel.GetCfgSkinID(0, _baseCard.id));
			if (config != null && !(string.IsNullOrEmpty(config.levelupVoice) && string.IsNullOrEmpty(config.levelupWords)))
			{
				float length = AudioMgr.PlayLine(config.levelupVoice, config.levelupWords, OnUpgradeVoicePlayEnd);
				UITools.DispatchMessage("UIHeroDetailInfoLayer.PlayVoiceWordsEvent", true, config.levelupWords, length);
			}
		}

		private void OnUpgradeVoicePlayEnd()
		{
			UITools.DispatchMessage("UIHeroDetailInfoLayer.PlayVoiceWordsEvent", false);
		}

		private void SetHPAddValueAnimEnabled(bool enabled = true)
		{
			if (HPAddValueAnimObj != null && HPAddValueAnimObj.activeSelf != enabled)
			{
				HPAddValueAnimObj.SetActive(enabled);
			}
		}

		private void SetAttackAnimEnabled(bool enabled = true)
		{
			if (AttackAddValueAnimObj != null && AttackAddValueAnimObj.activeSelf != enabled)
			{
				AttackAddValueAnimObj.SetActive(enabled);
			}
		}

		protected bool HasNewFlashCard()
		{
			if (_baseCard == null)
			{
				return false;
			}
			List<int> redPosListFromType = Singleton<RedPointModel>.Ref().GetRedPosListFromType(16);
			if (redPosListFromType != null && redPosListFromType.Count >= 1)
			{
				for (int i = 0; i < redPosListFromType.Count; i++)
				{
					Cfg_Item_JsonData config = Cfg_Item_JsonReader.GetConfig(redPosListFromType[i]);
					if (config != null)
					{
						Cfg_FlashCard_JsonData config2 = Cfg_FlashCard_JsonReader.GetConfig(config.para1);
						if (config2 != null && config2.cardId == _baseCard.id)
						{
							return true;
						}
					}
				}
			}
			return Singleton<ItemModel>.Ref().GetNewAddItemNum(ItemType.FlashCard, _baseCard.id) > 0;
		}

		private void RefreshRedPoint(CollectingType collectingType)
		{
			if (_baseCard == null)
			{
				return;
			}
			switch (collectingType)
			{
			case CollectingType.FlashCard:
			{
				int num = Singleton<FlashCardModel>.Ref().GetUnlockableFlashCardNum(_baseCard.id);
				Singleton<RedPointController>.Ref().CreateRedPoint(FlashCardRedPointTrans, RedPointType.GreenImgAndNum, num);
				break;
			}
			case CollectingType.Talent:
			{
				int num = Singleton<TalentModel>.Ref().GetHeroUnlockableTalentNum(_baseCard.id);
				Singleton<RedPointController>.Ref().CreateRedPoint(TalentRedPointTrans, RedPointType.GreenImgAndNum, num);
				break;
			}
			case CollectingType.Skin:
			{
				int num = Singleton<RedPointModel>.Ref().GetRedPossNumFromID(17, _baseCard.id);
				if (num <= 0)
				{
					num = Singleton<RedPointModel>.Ref().GetRedPointNumFromLocal(Protocol.RedPosType.Skin, _baseCard.id);
				}
				Singleton<RedPointController>.Ref().CreateRedPoint(SkinRedPointTrans, RedPointType.Img, num);
				break;
			}
			}
		}

		public void OnUpgradeClicked()
		{
			if (!_isPlayUpgradeAnim)
			{
				Singleton<CardController>.Ref().ShowCardUpgradeDialog(_baseCard.id, false);
			}
		}

		public void OnPreviewClicked()
		{
			Singleton<CardController>.Ref().ShowCardUpgradeDialog(_baseCard.id, true);
		}

		public void OnOverFlowConvertClicked()
		{
			CardModel.HeroCard heroCard = _baseCard as CardModel.HeroCard;
			if (heroCard == null || heroCard.cfgLvUp == null)
			{
				return;
			}
			ItemModel.Item item = Singleton<ItemModel>.Ref().GetItem(heroCard.cfgLvUp.consumeId1);
			if (item == null || item.num <= 0)
			{
				ToastManage.MakeUIText(LanguageMgr.LanguageUI("ui_lobby_card_11"));
				return;
			}
			int itemID = heroCard.cfgLvUp.consumeId1;
			Cfg_Item_JsonData config = Cfg_Item_JsonReader.GetConfig(itemID);
			if (config != null)
			{
				Cfg_Item_JsonData changeConfig = Cfg_Item_JsonReader.GetConfig(config.overflowChangeItem);
				UITools.ShowConfirm(string.Format(LanguageMgr.LanguageUI("ui_lobby_card_12"), item.num, config.itemName, Mathf.FloorToInt(config.overflowChangeItemNum * (float)item.num), (changeConfig != null) ? changeConfig.itemName : string.Empty), delegate
				{
					Singleton<CardController>.Ref().OnReq1305(itemID);
				}, null, null, "");
			}
		}

		public void OnClickHeroStarTips()
		{
			UITools.ShowAwardTips(LanguageMgr.LanguageUI("UI_Lobby_CardDetailInfo_Prefab_31"), ImgStart.position, Vector2.zero);
		}

		public void OnClickLevelTips()
		{
			UITools.ShowAwardTips(LanguageMgr.LanguageUI("UI_Lobby_CardDetailInfo_Prefab_32"), CardRarityIcon.transform.position, Vector2.zero);
		}

		public void OnClickStarTips()
		{
			UITools.ShowItemTips(LanguageMgr.LanguageUI("ui_lobby_card_8"), LanguageMgr.LanguageUI("ui_lobby_card_9"), 1);
		}

		public void OnTalentSkillClicked()
		{
			Intent intent = new Intent(LayerType.UI_Common_Hero_Talent_Layer);
			intent.SetAction(Intent.ACTION_TOUCH_CLOSE | Intent.ACTION_BG_GRAY | Intent.ACTION_ANIM_SCALE);
			Bundle bundle = new Bundle();
			bundle.PutObject("UICollectionOverviewLayer.BaseCard", _baseCard);
			bundle.PutObject("UITalentOverviewLayer.TelentUIMode", TalentModel.TelentUIType.Lobby);
			bundle.PutObject<Action<CardDetailModel.CollectingItem>>("UICollectionOverviewLayer.UseItemCallback", OnUseTalent);
			bundle.PutObject<Action<CardDetailModel.CollectingItem>>("UICollectionOverviewLayer.UnlockItemCallback", OnLearnTalent);
			bundle.PutObject<Action<CardDetailModel.CollectingItem>>("UICollectionOverviewLayer.LockItemCallback", OnForgetTalent);
			intent.PutExtras(bundle);
			LayerManager.ShowLayer(intent);
			SyncHeroTalentConsumeNum(_baseCard.id);
		}

		public void OnFlashCardClicked()
		{
			if (_baseCard != null && _baseCard.active)
			{
				Intent intent = new Intent(LayerType.UI_Lobby_FlashCard_Layer);
				intent.SetAction(Intent.ACTION_TOUCH_CLOSE | Intent.ACTION_BG_GRAY | Intent.ACTION_ANIM_SCALE);
				Bundle bundle = new Bundle();
				bundle.PutObject("UICollectionOverviewLayer.BaseCard", _baseCard);
				bundle.PutObject<Action<CardDetailModel.CollectingItem>>("UICollectionOverviewLayer.UseItemCallback", OnUseFlashCard);
				bundle.PutObject<Action<CardDetailModel.CollectingItem>>("UICollectionOverviewLayer.UnlockItemCallback", OnUnlockFlashCard);
				intent.PutExtras(bundle);
				LayerManager.ShowLayer(intent);
			}
			else
			{
				ToastManage.MakeUIText(LanguageMgr.LanguageUI("UI_Lobby_CardDetailInfo_Prefab_30"));
			}
		}

		public void OnSkinClicked()
		{
			CardModel.HeroCard heroCard = _baseCard as CardModel.HeroCard;
			if (heroCard.active || heroCard.OwnSkinNum() >= 1)
			{
				Intent intent = new Intent(LayerType.UI_Lobby_Skin_Layer);
				intent.SetAction(Intent.ACTION_TOUCH_CLOSE | Intent.ACTION_BG_GRAY | Intent.ACTION_ANIM_SCALE);
				Bundle bundle = new Bundle();
				bundle.PutObject("UICollectionOverviewLayer.BaseCard", _baseCard);
				bundle.PutObject<Action<CardDetailModel.CollectingItem>>("UICollectionOverviewLayer.UseItemCallback", OnUseSkin);
				intent.PutExtras(bundle);
				LayerManager.ShowLayer(intent);
			}
		}

		public void OnDerivativeCardButtonClicked()
		{
			CheckDerivativeCards();
		}

		public void OnTouchToCloseClicked()
		{
			SetDerivativeCardsActive(false);
			SetTouchToCloseButton(false);
			UITools.DispatchMessage("UICardViewer.CardZoomInEvent", false);
		}

		protected void OnLearnTalent(CardDetailModel.CollectingItem collectingItem)
		{
			if (collectingItem != null)
			{
				CardDetailModel.TalentItem talentItem = collectingItem as CardDetailModel.TalentItem;
				Singleton<CollectingController>.Ref().OnReq1620(collectingItem.ID, talentItem.HeroID);
			}
		}

		protected void OnForgetTalent(CardDetailModel.CollectingItem collectingItem)
		{
			if (collectingItem != null)
			{
				CardDetailModel.TalentItem talentItem = collectingItem as CardDetailModel.TalentItem;
				Singleton<CollectingController>.Ref().OnReq1622(collectingItem.ID, talentItem.HeroID);
			}
		}

		protected void OnUnlockFlashCard(CardDetailModel.CollectingItem collectingItem)
		{
			if (collectingItem != null)
			{
				Singleton<CollectingController>.Ref().OnReq1611(collectingItem.ActivateItemID, 1, 4);
			}
		}

		protected void OnUseTalent(CardDetailModel.CollectingItem collectingItem)
		{
			if (collectingItem != null)
			{
				CardDetailModel.TalentItem talentItem = collectingItem as CardDetailModel.TalentItem;
				Singleton<CollectingController>.Ref().OnReq1621(collectingItem.ID, talentItem.HeroID);
			}
		}

		protected void OnUseFlashCard(CardDetailModel.CollectingItem collectingItem)
		{
			if (collectingItem != null)
			{
				CardDetailModel.FlashCardItem flashCardItem = collectingItem as CardDetailModel.FlashCardItem;
				int target = (_baseCard != null) ? _baseCard.id : 0;
				Singleton<CollectingController>.Ref().OnReq1612(target, collectingItem.ActivateItemID, flashCardItem.CardType);
			}
		}

		protected void OnUseSkin(CardDetailModel.CollectingItem collectingItem)
		{
			if (collectingItem != null && _baseCard != null)
			{
				CardModel.HeroCard heroCard = _baseCard as CardModel.HeroCard;
				if (heroCard != null)
				{
					int skinID = (collectingItem.ID % heroCard.id != 0) ? collectingItem.ID : 0;
					Singleton<CardController>.Ref().OnReq1304(heroCard.uid, skinID);
				}
			}
		}

		[EventMethod("UICardViewer.CardZoomInEvent")]
		private void OnCardZoomInEvent(params object[] param)
		{
			SetTouchToCloseButton(param == null || param.Length == 0 || (bool)param[0]);
		}

		[EventMethod("PlayerController.RefreshPlayerCoin")]
		private void OnRefreshPlayerCoinEvent(params object[] param)
		{
			if (_baseCard == null || !_baseCard.active)
			{
				return;
			}
			CardModel.HeroCard heroCard = _baseCard as CardModel.HeroCard;
			if (heroCard == null)
			{
				return;
			}
			Cfg_HeroLvUp_JsonData cfgLvUp = heroCard.cfgLvUp;
			if (cfgLvUp != null && cfgLvUp.consumeNum1 != -1)
			{
				bool enough1 = Singleton<ItemModel>.Ref().IsEnough(cfgLvUp.consumeId1, cfgLvUp.consumeNum1);
				bool enough2 = Singleton<ItemModel>.Ref().IsEnough(cfgLvUp.consumeId2, cfgLvUp.consumeNum2);
				bool upgradable = enough1 & enough2 & Singleton<CardModel>.Ref().CheckNeedCardTotalLevel(cfgLvUp.needCardTotalLevel);
				UpgradeButton.SetActive(upgradable);
				UpgradeVfx.SetActive(upgradable);
				PreviewButton.SetActive(!upgradable);
				UITools.DispatchMessage("UICardUpgradeLayer.RefreshEvent", _baseCard.id, enough2);
			}
		}

		[EventMethod("CardController.OnCardUpgrade")]
		private void OnCardUpgradeEvent(params object[] param)
		{
			RefreshUI(true);
		}

		[EventMethod("CardController.OnRefreshCard")]
		private void OnCardRefreshEvent(params object[] param)
		{
			RefreshUI();
		}

		[EventMethod("CardController.CardOverFlowConvertSuccessEvent")]
		private void OnCardOverFlowConvertSuccessEvent(params object[] param)
		{
			if (param == null || param.Length == 0 || _baseCard == null)
			{
				return;
			}
			CardModel.HeroCard heroCard = _baseCard as CardModel.HeroCard;
			if (heroCard != null && heroCard.cfgLvUp != null && (int)param[0] == heroCard.cfgLvUp.consumeId1)
			{
				DoProcress(0, -1);
			}
		}

		[EventMethod("CardController.OnRefreshSkin")]
		private void OnRefreshSkinEvent(params object[] param)
		{
			if (param == null || param.Length == 0)
			{
				return;
			}
			CardModel.HeroCard heroCard = param[0] as CardModel.HeroCard;
			if (heroCard != null)
			{
				_baseCard = heroCard;
				// PORT?: same skin-ID fallback as in InitUI (cfgLvUp.consumeId1).
				SetSkinIcon((heroCard.activeSkinID != 0) ? heroCard.activeSkinID : heroCard.cfgLvUp.consumeId1, heroCard.activeSkinID == 0);
				SetSkinEnabled(heroCard.active || heroCard.OwnSkinNum() > 0);
				UITools.DispatchMessage("UICollectionOverviewLayer.UseItemEvent", CollectingType.Skin, SkinModel.GetCfgSkinID(heroCard.activeSkinID, heroCard.id));
			}
		}

		[EventMethod("CollectingController.UseItemEvent")]
		private void OnUseItemEvent(params object[] param)
		{
			switch ((CollectingType)param[0])
			{
			case CollectingType.FlashCard:
			{
				int id = (int)param[1];
				_baseCard = Singleton<CardModel>.Ref().Get(id);
				SetFlashCardIcon(_baseCard.flashCardType);
				CardModel.HeroCard heroCard = _baseCard as CardModel.HeroCard;
				UpdateSkillDatas((heroCard != null) ? heroCard.inUseTalentID : 0);
				UITools.DispatchMessage("UICollectionOverviewLayer.UseItemEvent", CollectingType.FlashCard, _baseCard.flashCard);
				break;
			}
			case CollectingType.Talent:
			{
				int heroID = (int)param[1];
				int talentID = (int)param[2];
				SetTalentIcon(talentID);
				UpdateSkillDatas(talentID);
				UITools.DispatchMessage("UICollectionOverviewLayer.UseItemEvent", CollectingType.Talent, heroID, talentID);
				break;
			}
			}
		}

		[EventMethod("UICardDetailCollectingItem.OnSelectedEvent")]
		private void OnSelectedItemEvent(params object[] param)
		{
			if (param == null || param.Length == 0)
			{
				return;
			}
			CollectingType collectingType = (CollectingType)param[0];
			UICardDetailCollectingItem collectingItem = param[1] as UICardDetailCollectingItem;
			if (collectingItem != null && collectingItem.Item != null && collectingType == CollectingType.Skin)
			{
				Singleton<RedPointController>.Ref().OnSyncStateRedPossProto(Protocol.RedPosType.Skin, (_baseCard != null) ? _baseCard.id : 0, collectingItem.Item.ID);
			}
			RefreshRedPoint(collectingType);
		}

		[EventMethod("CollectingController.CollectionItemActivetedEvent")]
		private void OnCollectionItemActivetedEvent(params object[] param)
		{
			if (param == null || param.Length == 0)
			{
				return;
			}
			switch ((CollectingType)param[0])
			{
			case CollectingType.FlashCard:
				RefreshRedPoint(CollectingType.FlashCard);
				break;
			case CollectingType.Talent:
			{
				int heroID = (int)param[2];
				if (_baseCard != null && _baseCard.id == heroID)
				{
					RefreshRedPoint(CollectingType.Talent);
					SetTalentProgress();
					SyncHeroTalentConsumeNum(heroID);
					Singleton<RedPointController>.Ref().SetRedPointNodeData("Lobby.Collect");
				}
				break;
			}
			}
		}

		[EventMethod("CollectingController.CollectionItemRelockedEvent")]
		private void OnCollectionItemRelockedEvent(params object[] param)
		{
			if (param == null || param.Length == 0 || (CollectingType)param[0] != CollectingType.Talent)
			{
				return;
			}
			int heroID = (int)param[1];
			bool inUse = (bool)param[3];
			if (_baseCard != null && _baseCard.id == heroID)
			{
				if (inUse)
				{
					RefreshRedPoint(CollectingType.Talent);
					SetTalentIcon(0);
					SetTalentProgress();
					UpdateSkillDatas();
				}
				SyncHeroTalentConsumeNum(heroID);
				Singleton<RedPointController>.Ref().SetRedPointNodeData("Lobby.Collect");
			}
		}
	}
}
