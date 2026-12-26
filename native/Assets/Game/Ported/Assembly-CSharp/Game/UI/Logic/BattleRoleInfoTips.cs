// Ported from the 2.1 arm64 build (Game.UI.Logic.BattleRoleInfoTips incl. <>c and <>c__DisplayClass59_0 as lambdas).
// All methods ported, incl. the .ctor initializers (BUFF_ITEM_PREFAB, MinPanelHeight = 80, _maxHeight = 700,
// _textPadding = 8, _addPadding = 10, _touchTipsPositionOffsetX = 220) and TutorialTips' [Header] (string from the .so).
// REVIVAL: hidden while the starting-hand dialog (InitCardDialogLayer) is up: HideForInitCards / ShowAfterInitCards.
using System.Collections.Generic;
using Game.Config;
using Game.Controller;
using Game.Manager;
using Game.Model;
using Game.Model.PVP;
using Game.UI.UIMgr;
using Tools;
using UnityEngine;
using UnityEngine.UI;

namespace Game.UI.Logic
{
	public class BattleRoleInfoTips : BaseDialogLayer
	{
		private readonly string BUFF_ITEM_PREFAB = "UI_Battle_RoleInfo_Tips_BuffItem_Prefab";

		public RectTransform TipsRoot;

		public RectTransform PanelBase;

		public RectTransform PanelFlag;

		public Image ImgAttribute;

		public Text TextHeroName;

		public Text TextHeroLv;

		public Text TextAtk;

		public Text TextHp;

		public RectTransform SuperSkillIcon;

		public Text TextSuperSkillName;

		public Text TextSuperSkillDesc;

		public RectTransform EquiIcon;

		public Text TextEquipName;

		public Text TextEquipLv;

		public Text TextEquipDesc;

		public Image TalentIcon;

		public Text TextTalentName;

		public Text TextTalentDesc;

		public float MinPanelHeight = 80f;

		public RectTransform PanelSuperSkill;

		public RectTransform PanelEquip;

		public RectTransform PanelTalent;

		public RectTransform PanelBuffs;

		public RectTransform PanelLeftMoreBuffs;

		public RectTransform PanelRightMoreBuffs;

		[Header("新手提示")]
		public GameObject TutorialTips;

		public GameObject EquipTips;

		public GameObject TalentTips;

		public GameObject BuffsTips;

		private Role _role;

		private Vector3 _touchPos;

		private Cfg_SkillState_JsonReader _skillStateCfgReader;

		private CardModel.EquipCard _equipCard;

		private bool _haveDressEquip;

		private bool _inHeroRight;

		private float _baseHeight;

		private float _superSkillHeight;

		private float _equipHeight;

		private float _talentHeight;

		private float _panelFlagPosY;

		private int _totalBuffItemNum;

		private RectTransform _panelMoreBuffs;

		private float _maxHeight = 700f;

		private float _curHeight;

		private float _curCenterBuffHeight;

		private float _curSideBuffHeight;

		private float _textPadding = 8f;

		private float _addPadding = 10f;

		private int _touchTipsPositionOffsetX = 220;

		// REVIVAL: hidden while the starting-hand dialog is up (InitCardDialogLayer.IsUp), see there
		private static BattleRoleInfoTips _current;

		private static BattleRoleInfoTips _hidden;

		public static void HideForInitCards()
		{
			if (_current != null && _current.gameObject.activeSelf)
			{
				_current.gameObject.SetActive(false);
				_hidden = _current;
			}
		}

		public static void ShowAfterInitCards()
		{
			if (_hidden != null)
			{
				_hidden.gameObject.SetActive(true);
			}
			_hidden = null;
		}

		public override void OnEnter(Intent intent)
		{
			base.OnEnter(intent);
			_current = this;   // REVIVAL
			_role = (Role)intent.GetExtras().GetObject("role");
			_skillStateCfgReader = Singleton<CfgMgr>.Ref().GetFile("Cfg_SkillState_Json.json") as Cfg_SkillState_JsonReader;
			FillUI();
			if (InitCardDialogLayer.IsUp)   // REVIVAL: opened while the starting-hand dialog is up
			{
				HideForInitCards();
			}
		}

		protected override void OnDestroy()
		{
			base.OnDestroy();
			if (_current == this)   // REVIVAL
			{
				_current = null;
			}
			if (_hidden == this)
			{
				_hidden = null;
			}
			SkillIcon superSkillIcon = SuperSkillIcon.GetComponentInChildren<SkillIcon>();
			if (superSkillIcon != null)
			{
				superSkillIcon.DoRecycle();
			}
			SkillIcon equipIcon = EquiIcon.GetComponentInChildren<SkillIcon>();
			if (equipIcon != null)
			{
				equipIcon.DoRecycle();
			}
			if (_panelMoreBuffs != null)
			{
				RoleBuffItem[] moreItems = _panelMoreBuffs.GetComponentsInChildren<RoleBuffItem>();
				if (moreItems != null)
				{
					for (int i = 0; i < moreItems.Length; i++)
					{
						moreItems[i].DoRecycle();
					}
				}
			}
			if (_totalBuffItemNum >= 1)
			{
				RoleBuffItem[] items = PanelBuffs.GetComponentsInChildren<RoleBuffItem>();
				if (items != null)
				{
					for (int j = 0; j < items.Length; j++)
					{
						items[j].DoRecycle();
					}
				}
			}
		}

		private void FillUI()
		{
			Begin();
			CreateHeroInfo();
			CreateCard();
			CreateBuffList();
			End();
			InitTutorialTips();
		}

		private void InitTutorialTips()
		{
			bool isNewbie = Singleton<TutorialController>.Ref().IsNewbie;
			TutorialTips.SetActive(isNewbie);
			EquipTips.SetActive(isNewbie);
			TalentTips.SetActive(isNewbie);
			BuffsTips.SetActive(isNewbie);
		}

		private void Begin()
		{
			CheckShowBuffs();
			_equipCard = _role.HaveEquip();
			_inHeroRight = _role.Pos < 4;
			_baseHeight = PanelBase.sizeDelta.y;
			_curHeight = _baseHeight;
			if (_totalBuffItemNum < 1)
			{
				return;
			}
			PanelFlag.gameObject.SetActive(true);
			PanelBuffs.gameObject.SetActive(true);
			// Positions 1-3 overflow to the right, 0 and 4+ to the left; a negative position sets nothing (as compiled).
			if (_role.Pos <= 3 && _role.Pos >= 1)
			{
				_panelMoreBuffs = PanelRightMoreBuffs;
			}
			else if (_role.Pos >= 5 || _role.Pos >= 0)
			{
				_panelMoreBuffs = PanelLeftMoreBuffs;
			}
			else if (_role.Pos >= 4)
			{
				_panelMoreBuffs = PanelRightMoreBuffs;
			}
		}

		// Stacks the panels (base, super skill, equip, talent, buffs) and puts the tips beside the hero.
		private void End()
		{
			Vector2 localPoint = Vector2.zero;
			PanelEquip.gameObject.SetActive(_haveDressEquip);
			if (_haveDressEquip)
			{
				PanelEquip.anchoredPosition = new Vector2(0f, 0f - _baseHeight - _superSkillHeight);
			}
			PanelTalent.anchoredPosition = new Vector2(0f, 0f - (_baseHeight + _superSkillHeight + (_haveDressEquip ? _equipHeight : 0f)));
			if (_totalBuffItemNum >= 1)
			{
				_panelFlagPosY = _baseHeight + _superSkillHeight + _talentHeight + (_haveDressEquip ? _equipHeight : 0f);
				PanelFlag.anchoredPosition = new Vector2(PanelFlag.anchoredPosition.x, 0f - _panelFlagPosY);
				PanelBuffs.anchoredPosition = new Vector2(PanelBuffs.anchoredPosition.x, 0f - _panelFlagPosY);
				PanelBuffs.sizeDelta = new Vector2(PanelBuffs.sizeDelta.x, _curCenterBuffHeight);
			}
			_curHeight += _addPadding;
			TipsRoot.sizeDelta = new Vector2(TipsRoot.sizeDelta.x, _curHeight);
			if (_curSideBuffHeight > 0f)
			{
				_panelMoreBuffs.gameObject.SetActive(true);
				_panelMoreBuffs.sizeDelta = new Vector2(_panelMoreBuffs.sizeDelta.x, _curSideBuffHeight);
			}
			_touchPos = _role.heroPos.container.transform.position;
			Canvas canvas = LayerManager.GetInstance().GetRootCanvas().GetComponent<Canvas>();
			Transform canvasTransform = canvas.transform;
			Vector2 screenPoint = PvpScene.Instance.SceneCamera.WorldToScreenPoint(_touchPos);
			RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasTransform as RectTransform, screenPoint, canvas.worldCamera, out localPoint);
			TipsRoot.anchoredPosition = localPoint;
			int offsetX = _inHeroRight ? _touchTipsPositionOffsetX : (-_touchTipsPositionOffsetX);
			float y = (_totalBuffItemNum > 0) ? 0f : 50f;
			TipsRoot.anchoredPosition = new Vector2(TipsRoot.anchoredPosition.x + (float)offsetX, y);
		}

		private void CreateHeroInfo()
		{
			Sprite sprite = AssetBundleManager.Instance.LoadAsset<Sprite>(LoadConfigMgr.GetResourceCode(Constant.ImgHeroCardTypePath[_role.HeroData.heroType - 1]));
			if (sprite != null)
			{
				ImgAttribute.sprite = sprite;
			}
			TextHeroName.text = _role.HeroData.hero_name;
			TextHeroLv.text = string.Format("{0}{1}", LanguageMgr.LanguageUI("UI_Common_CardCell_Prefab_1"), _role.Lv);
			TextHeroLv.rectTransform.anchoredPosition = new Vector2(TextHeroName.rectTransform.anchoredPosition.x + TextHeroName.preferredWidth + 10f, TextHeroLv.rectTransform.anchoredPosition.y);
			int atk = Singleton<PvpNCardController>.Ref().GetAtkValueAdd(_role.Atk, _role);
			string atkColor = GetValueTextColor(_role.Atk, atk);
			string hpColor = GetValueTextColor(_role.BaseMaxHp, _role.MaxHp);
			TextAtk.text = string.Format("<color={0}>{1}</color>", atkColor, atk);
			TextHp.text = _role.CurHp.ToString() + "/<color=" + hpColor + ">" + _role.MaxHp.ToString() + "</color>";
		}

		private string GetValueTextColor(int baseVal, int newVal)
		{
			if (newVal > baseVal)
			{
				return Constant.COLOR_GREEN_16;
			}
			if (newVal < baseVal)
			{
				return Constant.COLOR_RED_16;
			}
			return Constant.COLOR_WHITE_16;
		}

		// Super skill, equip (when a buff marks one as dressed) and talent panels; each grows with its text.
		private void CreateCard()
		{
			SkillIcon superSkillIcon = UxShareManager.CreateShareUI<SkillIcon>("SkillIcon", SuperSkillIcon);
			superSkillIcon.Init(int.Parse(_role.SuperSkillData.SuperSkillCfgId));
			superSkillIcon.transform.localPosition = Vector3.zero;
			superSkillIcon.transform.localScale = Vector3.one;
			TextSuperSkillName.text = _role.SuperSkillData.CardData.Name;
			TextSuperSkillDesc.text = GetCardDescText(_role, _role.SuperSkillData.CardData);
			float height = Mathf.Max(MinPanelHeight, TextSuperSkillName.preferredHeight + TextSuperSkillDesc.preferredHeight);
			PanelSuperSkill.sizeDelta = new Vector2(PanelSuperSkill.sizeDelta.x, height + _textPadding);
			_superSkillHeight = PanelSuperSkill.sizeDelta.y;
			_curHeight = _superSkillHeight + _curHeight;
			if (_haveDressEquip)
			{
				SkillIcon equipIcon = UxShareManager.CreateShareUI<SkillIcon>("SkillIcon", EquiIcon);
				equipIcon.Init(_equipCard.id);
				equipIcon.transform.localPosition = Vector3.zero;
				equipIcon.transform.localScale = Vector3.one;
				TextEquipName.text = _equipCard.cfgSkill.name;
				TextEquipLv.text = string.Format("{0}{1}", LanguageMgr.LanguageUI("UI_Common_CardCell_Prefab_1"), _equipCard.lv);
				TextEquipLv.rectTransform.anchoredPosition = new Vector2(TextEquipName.rectTransform.anchoredPosition.x + TextEquipName.preferredWidth + 10f, TextEquipLv.rectTransform.anchoredPosition.y);
				Card card = Singleton<PvpCardModel>.Ref().CreateTmpCardByEquipCard(_role.CellId, _role.Id, _equipCard);
				TextEquipDesc.text = GetCardDescText(_role, card, _equipCard.lv);
				float equipHeight = Mathf.Max(MinPanelHeight, TextEquipName.preferredHeight + TextEquipDesc.preferredHeight);
				PanelEquip.sizeDelta = new Vector2(PanelEquip.sizeDelta.x, equipHeight + _textPadding);
				_equipHeight = PanelEquip.sizeDelta.y;
				_curHeight = _equipHeight + _curHeight;
			}
			Cfg_HeroTalent_JsonData talent = Cfg_HeroTalent_JsonReader.GetConfig(_role.TalentID);
			string iconPath = (talent != null) ? talent.icon : LoadConfigMgr.GetResourceCode("UI_Common_Talent_IconDefault");
			TalentIcon.sprite = UITools.LoadObject<Sprite>(iconPath);
			TextTalentName.text = (talent != null) ? talent.name : LanguageMgr.LanguageUI("HeroTalent_name_default");
			TextTalentDesc.text = TalentModel.GetTalentDescription(_role, talent, (_equipCard != null) ? _equipCard.lv : 0);
			float talentHeight = Mathf.Max(MinPanelHeight, TextTalentName.preferredHeight + TextTalentDesc.preferredHeight);
			PanelTalent.sizeDelta = new Vector2(PanelTalent.sizeDelta.x, talentHeight + _textPadding);
			_talentHeight = PanelTalent.sizeDelta.y;
			_curHeight = _talentHeight + _curHeight;
		}

		private string GetCardDescText(Role role, Card card, int equipLv = 0)
		{
			ExpressionParam expressionParam = new ExpressionParam();
			expressionParam.CfgSkillDefine = card.Cfg;
			expressionParam.EquipLv = equipLv;
			expressionParam.CurAtk = ((role != null) ? Singleton<PvpNCardController>.Ref().GetAtkValueAdd(role.Atk, card) : 0);
			expressionParam.CurHp = role?.CurHp ?? 0;
			expressionParam.MaxHp = role?.MaxHp ?? 0;
			expressionParam.CurAnger = role?.Anger ?? 0;
			expressionParam.CurShield = (int)(role?.GetBuffValueAdd("LE18") ?? 0f);
			expressionParam.CurMp = Singleton<PvpSceneModel>.Ref().GetCurMp(true);
			expressionParam.MaxMp = Singleton<PvpSceneModel>.Ref().GetMaxMp(true);
			expressionParam.Damage = () => Singleton<PvpNCardController>.Ref().GetDamageBuffValue(card);
			expressionParam.Energy = () => Singleton<PvpNCardController>.Ref().GetEnergyBuffValue(card);
			expressionParam.Heal = () => Singleton<PvpNCardController>.Ref().GetHealBuffValue(card);
			expressionParam.Shield = () => Singleton<PvpNCardController>.Ref().GetShieldBuffValue(card);
			expressionParam.CardsNowNum = () => Singleton<PvpCardModel>.Ref().GetCards(TeamType.My).Count;
			expressionParam.DeadAtkCellsNum = () => Singleton<PvpSceneModel>.Ref().GetDeadAtkCellsNum(true);
			expressionParam.DeadAllCellsNum = () => Singleton<PvpSceneModel>.Ref().GetDeadAllCellsNum();
			expressionParam.FuncCardStateStack = (int p) => PvpBuffController.GetBuffsStateNum(card.Buffs, p);
			expressionParam.FuncCellStateStack = (int p) => PvpBuffController.GetBuffsStateNum(role?.Buffs, p);
			return SkillDescExpression.RunParameterExprExtra(expressionParam);
		}

		private void CheckShowBuffs()
		{
			foreach (State buff in _role.Buffs)
			{
				Cfg_SkillState_JsonData outCfg;
				if (CheckShowBuffIcon(buff.StateCfgId, out outCfg))
				{
					_totalBuffItemNum++;
				}
			}
		}

		// Fills the buff panel up to _maxHeight; the rest goes to the side panel (_panelMoreBuffs).
		private void CreateBuffList()
		{
			Cfg_SkillState_JsonData outCfg = null;
			if (_role.Buffs.Count == 0)
			{
				return;
			}
			foreach (State buff in _role.Buffs)
			{
				if (!CheckShowBuffIcon(buff.StateCfgId, out outCfg))
				{
					continue;
				}
				string showValue = string.Empty;
				float value = 0f;
				if (!string.IsNullOrEmpty(outCfg.state_value) && buff.Seqtypes != null && buff.Seqtypes.Count >= 1 && buff.Seqvalues != null && buff.Seqvalues.Length != 0)
				{
					value = buff.Seqvalues[buff.Seqvalues.Length - 1];
					showValue = string.Format(outCfg.state_value, (int)value);
				}
				RoleBuffItem roleBuffItem = CreateBuffItem(buff.NowStack, (int)buff.NowDuration, buff.StateCfgId, value, showValue);
				if (_curHeight + roleBuffItem.BuffItemHeight > _maxHeight)
				{
					_curSideBuffHeight += roleBuffItem.BuffItemHeight;
					SetBuffItem(roleBuffItem, _panelMoreBuffs);
				}
				else
				{
					_curHeight += roleBuffItem.BuffItemHeight;
					_curCenterBuffHeight += roleBuffItem.BuffItemHeight;
					SetBuffItem(roleBuffItem, PanelBuffs);
				}
			}
		}

		// Shown unless hidden; a buff with mark 5 is the dressed equip (shown in the equip panel, not as a buff).
		private bool CheckShowBuffIcon(int stateCfgId, out Cfg_SkillState_JsonData outCfg)
		{
			Cfg_SkillState_JsonData value = null;
			_skillStateCfgReader.DataInFile.TryGetValue(stateCfgId, out value);
			outCfg = value;
			if (value.mark == 5)
			{
				_haveDressEquip = true;
			}
			if (value.hide == 1)
			{
				return false;
			}
			return value.mark != 5;
		}

		private RoleBuffItem CreateBuffItem(int stacknum, int duration, int buffCfgID, float value, string showValue)
		{
			RoleBuffItem roleBuffItem = AssetBundleManager.Instance.LoadPrefab<RoleBuffItem>(LoadConfigMgr.GetResourceCode(BUFF_ITEM_PREFAB));
			roleBuffItem.GetComponent<RoleBuffItem>().FillUI(stacknum, duration, buffCfgID, value, showValue, _role.Atk);
			return roleBuffItem;
		}

		private void SetBuffItem(RoleBuffItem buffItem, Transform parent)
		{
			buffItem.transform.SetParent(parent, false);
			buffItem.transform.localScale = Vector3.one;
			buffItem.transform.localPosition = Vector3.zero;
		}
	}
}
