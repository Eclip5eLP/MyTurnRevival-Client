// Ported from the 2.1 arm64 build (Game.UI.Logic.PvpBaseCardView incl. <>c, <>c__DisplayClass90_0/114_0/115_0/115_1/116_0/
// 117_0/117_1/119_0/120_0/121_0/122_0/132_0..132_3/133_0 as lambdas and <ShowLightEffectCo>d__143 as an iterator).
// All methods ported (incl. ctor field initializers).
// Note: Tools.Singleton/UITools/UIAnims/UIPlaySound are written qualified: a `using Tools;` would make ColorAnimation ambiguous
// (Tools.ColorAnimation vs Tools.Common.ColorAnimation, the field type is the latter).
using System;
using System.Collections;
using System.Collections.Generic;
using DG.Tweening;
using Game.Config;
using Game.Controller;
using Game.Manager;
using Game.Model;
using Game.Model.PVP;
using Tools.Common;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Game.UI.Logic
{
	public class PvpBaseCardView : RecycleAsset
	{
		private float _fadeTime = 0.2f;

		private float _cardFlyCenterTime = 0.15f;

		private Ease _easeCardFlyCenterTime = Ease.OutQuart;

		private float _cardFlyHomeTime = 1f;

		private float _cardSortTime = 0.85f;

		private float _cardNoFlyHomeTime = 0.45f;

		private float _cardNoSortTime = 0.45f;

		private Ease _easeCardFlyHomeTime = Ease.OutQuart;

		public bool IsFly;

		public bool IsPlaySortCardAnim;

		protected Vector3 _cardDefaultScale = Vector3.one;

		protected Vector3 _cardAddAnimScale = Vector3.one;

		protected Vector3 _cardAddMovePos = Vector3.one;

		public Image RootImg;

		public RectTransform RootTransform;

		public RectTransform CardTransform;

		public CanvasGroup RootCanvasGroup;

		public GameObject OutLineEffect;

		public ColorAnimation OutLineEffectImg;

		public GameObject DragEffect;

		public RecycleAsset FxCardEcho;

		public RecycleAsset FxCardCopy;

		public RecycleAsset FxCardWatch;

		public RecycleAsset FxCardFrozen;

		public RecycleAsset FxCardKey;

		public RecycleAsset FxCardAriseEffect;

		public RectTransform PanelFx;

		public Text UiPower;

		public Text UiName;

		public Text UiDesc;

		public Image UiImgCardIcon;

		public Image UiImgCardBg;

		public GameObject TalentObj;

		public Text TextTalentName;

		public Image TalentIcon;

		protected Vector3 _mEulerAngles;

		protected Vector3 _mLocalPosition;

		protected Vector3 _mPosition;

		protected Card _card;

		protected PvpCardModel _cardModel;

		protected PvpCardBuffController _cardBuffController;

		protected Cfg_Hero_JsonData _cfgHero;

		protected Cfg_SkillDefine_JsonData _cfgSkill;

		protected int maxAngle = 44;

		protected Vector2 oc = Vector2.zero;

		protected float RMax = 1800f;

		protected float RMin = 1100f;

		protected float _mCarPosYOffset = 200f;

		protected float RReal;

		protected float AnimPlayCardScale = 0.65f;

		protected Vector3 AnimPlayCardMyTeamPos = Vector3.zero;

		protected Vector3 AnimPlayCardEnemyTeamPos = Vector3.zero;

		protected Vector3 AnimPlayCardDispearEnemyTeamPos = new Vector3(0f, 150f, 0f);

		public bool IsHistoryCard;

		public bool IsAnimDrag;

		protected bool _isTipsInfo;

		public string CardUID;

		// OutLineEffectImg colours: blue (normal) and yellow (LE103/LE114 highlighted).
		private static readonly Color OutLineBlueStart = new Color(0.03137f, 0.4353f, 1f, 1f);

		private static readonly Color OutLineBlueEnd = new Color(0.03137f, 0.4353f, 1f, 0.8235f);

		private static readonly Color OutLineYellowStart = new Color(1f, 0.92f, 0.016f, 0.541f);

		private static readonly Color OutLineYellowEnd = new Color(1f, 0.92f, 0.016f, 0.353f);

		public Cfg_SkillDefine_JsonData CFGSkill
		{
			get
			{
				return _cfgSkill;
			}
		}

		public virtual void Init(Card card, bool isHistoryCard = false)
		{
			_card = card;
			IsHistoryCard = isHistoryCard;
			CardUID = card.Id;
			RefreshSkillConfigData();
			RReal = RMin;
			oc.y = 0f - (RMin - _mCarPosYOffset);
			SetAnimPlayCardPos();
			SetTalent(card);
		}

		public void ResetCardData(Card card)
		{
			_card = card;
			CardUID = card.Id;
		}

		public override void OnReset()
		{
			base.OnReset();
			if (OutLineEffect != null)
			{
				OutLineEffect.gameObject.SetActive(false);
			}
			SetTalentActive(false);
		}

		public override void OnRecycle()
		{
			DOTween.Kill("playSortCardAnim_" + _card.Id);
			if (FxCardEcho != null)
			{
				FxCardEcho.DoRecycle();
				FxCardEcho = null;
			}
			if (FxCardCopy != null)
			{
				FxCardCopy.DoRecycle();
				FxCardCopy = null;
			}
			if (FxCardWatch != null)
			{
				FxCardWatch.DoRecycle();
				FxCardWatch = null;
			}
			if (FxCardFrozen != null)
			{
				FxCardFrozen.DoRecycle();
				FxCardFrozen = null;
			}
			if (FxCardKey != null)
			{
				FxCardKey.DoRecycle();
				FxCardKey = null;
			}
			if (FxCardAriseEffect != null)
			{
				FxCardAriseEffect.DoRecycle();
				FxCardAriseEffect = null;
			}
			if (OutLineEffect != null)
			{
				OutLineEffect.gameObject.SetActive(false);
			}
			ResetUIPowerColor();
			IsPlaySortCardAnim = false;
			if (_card != null)
			{
				_card.CanAcion = false;
				_card.CardView = null;
			}
			IsHistoryCard = false;
			IsAnimDrag = false;
			RootImg.raycastTarget = true;
			_isTipsInfo = false;
			RootCanvasGroup.alpha = 1f;
			if (OutLineEffectImg != null)
			{
				OutLineEffectImg.startColor = OutLineBlueStart;
				OutLineEffectImg.endColor = OutLineBlueEnd;
			}
			SetAnimPlayCardPos();
		}

		private void SetAnimPlayCardPos()
		{
			AnimPlayCardEnemyTeamPos = Tools.Singleton<PvpNCardController>.Ref().EnemyCardShowPos;
			AnimPlayCardMyTeamPos = Tools.Singleton<PvpNCardController>.Ref().MyCardShowPos;
		}

		public void EnableTaycastTarget(bool enable)
		{
			RootImg.raycastTarget = enable;
		}

		public void SetIsTipsInfo(bool isTipsInfo)
		{
			_isTipsInfo = isTipsInfo;
		}

		public bool GetIsTipsInfo()
		{
			return _isTipsInfo;
		}

		public Vector3 GetPosition()
		{
			return _mPosition;
		}

		public virtual void Reset(Action callback = null)
		{
		}

		public virtual void Zoom(Action callback = null)
		{
		}

		public virtual void Zoom(SortCardType sortCardType, Action callback = null)
		{
		}

		public virtual void ReZoom()
		{
		}

		public virtual void ResetVal()
		{
		}

		public virtual void DoTimeOutReset()
		{
		}

		public virtual void DoReplaceCard(Card newCard)
		{
		}

		protected virtual int ResetMaxAngle(int num)
		{
			return 0;
		}

		public virtual void AnimTryDrag(RectTransform rect, PointerEventData eventData)
		{
		}

		public virtual void AnimDrag(RectTransform rect, PointerEventData eventData)
		{
		}

		public virtual void AnimDrag(Action callback = null)
		{
		}

		public virtual void AnimMoveToCenter(RectTransform myCardArea, RectTransform arrwoArea, Action callback = null)
		{
		}

		public virtual void AnimMoveToCenterReverse(RectTransform myCardArea, RectTransform arrwoArea, Action callback = null, Action callback2 = null)
		{
		}

		public virtual void ResetCardAreaRMax()
		{
		}

		public virtual void ResetUiImgDisCard()
		{
		}

		public virtual void FlipCard()
		{
		}

		protected void RefreshSkillConfigData()
		{
			(Tools.Singleton<CfgMgr>.Ref().GetFile("Cfg_SkillDefine_Json.json") as Cfg_SkillDefine_JsonReader).DataInFile.TryGetValue(int.Parse(_card.SkillId), out _cfgSkill);
			(Tools.Singleton<CfgMgr>.Ref().GetFile("Cfg_Hero_Json.json") as Cfg_Hero_JsonReader).DataInFile.TryGetValue(_card.Owner, out _cfgHero);
		}

		public void RefreshCard()
		{
			ShowExUiPower(_card.Power);
			UiName.text = _cfgSkill.name;
			RefreshCardDesc();
			FxFunc();
		}

		public void RefreshCardHistory()
		{
			ShowExUiPower(_card.HistoryPower);
			UiName.text = _cfgSkill.name;
			UiDesc.text = _card.HistoryDesc;
			if (_card != null)
			{
				ChangeColor(_card.ServerPower, _card.HistoryPower);
			}
		}

		private void FxFunc()
		{
			if (!_card.IsEnemy && !Fx150005())
			{
				FxLE106();
				if (!Fx150018() && !FxLE107() && !FxLE111() && !FxLE113() && !FxLE114())
				{
					FxLE116();
				}
			}
		}

		public void RefreshCardImg()
		{
			int owner = _card.Owner;
			PvpSceneModel pvpSceneModel = Tools.Singleton<PvpSceneModel>.Ref();
			string fullName = null;
			if (owner != 0)
			{
				Role role = pvpSceneModel.GetRole(_card.OwnerCellId);
				if (_card.CfgSkillType == 8)
				{
					if (role != null)
					{
						fullName = role.GetEquipFlashCardPath();
					}
				}
				else if (role != null)
				{
					fullName = role.FlashCardPath;
				}
			}
			else
			{
				Team team = pvpSceneModel.GetTeam(_card.IsEnemy ? TeamType.Other : TeamType.My);
				if (team != null)
				{
					fullName = team.GetItemFlashCardPath(int.Parse(_card.SkillId));
				}
			}
			UiImgCardBg.sprite = Tools.UITools.LoadObject<Sprite>(fullName);
			if (!string.IsNullOrEmpty(_cfgSkill.image))
			{
				UiImgCardIcon.sprite = Tools.UITools.LoadObject<Sprite>(_cfgSkill.image);
			}
			if (_cfgSkill.skill_type == 1 || _cfgSkill.skill_type == 5)
			{
				UiPower.gameObject.SetActive(false);
				return;
			}
			if (_cfgSkill.skill_type == 3)
			{
				UiPower.gameObject.SetActive(true);
				ShowExUiPower();
				return;
			}
			UiPower.gameObject.SetActive(_card.CanUseDirectly);
		}

		private void ShowExUiPower(int val = 0)
		{
			if (_cfgSkill.skill_type == 3)
			{
				UiPower.text = LanguageMgr.LanguageUI("UICardDetailCell_1");
			}
			else
			{
				UiPower.text = val.ToString();
			}
		}

		public string SkillDesc()
		{
			Role role = Tools.Singleton<PvpSceneModel>.Ref().GetRole(_card.OwnerCellId);
			bool isEnemy = _card.IsEnemy;
			PvpSceneModel pvpSceneModel = Tools.Singleton<PvpSceneModel>.Ref();
			int playerLv = (isEnemy ? pvpSceneModel.GetOtherTeamLevel() : pvpSceneModel.GetMyTeamLevel());
			CardModel.EquipCard equipCard = role?.HaveEquip();
			UiName.text = _cfgSkill.name;
			ExpressionParam expressionParam = new ExpressionParam();
			expressionParam.CfgSkillDefine = _cfgSkill;
			expressionParam.Text = Revival.Game.StateCardText.Of(_cfgSkill, role);   // REVIVAL
			expressionParam.EquipLv = equipCard?.lv ?? 1;
			expressionParam.CurAtk = ((role != null) ? Tools.Singleton<PvpNCardController>.Ref().GetAtkValueAdd(role.Atk, _card) : 0);
			expressionParam.CurHp = role?.CurHp ?? 0;
			expressionParam.MaxHp = role?.MaxHp ?? 0;
			expressionParam.CurAnger = role?.Anger ?? 0;
			expressionParam.CurShield = (int)(role?.GetBuffValueAdd("LE18") ?? 0f);
			expressionParam.CurMp = Tools.Singleton<PvpSceneModel>.Ref().GetCurMp(true);
			expressionParam.MaxMp = Tools.Singleton<PvpSceneModel>.Ref().GetMaxMp(true);
			expressionParam.Damage = () => Tools.Singleton<PvpNCardController>.Ref().GetDamageBuffValue(_card);
			expressionParam.Energy = () => Tools.Singleton<PvpNCardController>.Ref().GetEnergyBuffValue(_card);
			expressionParam.Heal = () => Tools.Singleton<PvpNCardController>.Ref().GetHealBuffValue(_card);
			expressionParam.Shield = () => Tools.Singleton<PvpNCardController>.Ref().GetShieldBuffValue(_card);
			expressionParam.CardsNowNum = () => Tools.Singleton<PvpCardModel>.Ref().GetCards(TeamType.My).Count;
			expressionParam.DeadAtkCellsNum = () => Tools.Singleton<PvpSceneModel>.Ref().GetDeadAtkCellsNum(true);
			expressionParam.DeadAllCellsNum = () => Tools.Singleton<PvpSceneModel>.Ref().GetDeadAllCellsNum();
			expressionParam.FuncCardStateStack = (int p) => PvpBuffController.GetBuffsStateNum(_card.Buffs, p);
			expressionParam.FuncCellStateStack = (int p) => PvpBuffController.GetBuffsStateNum(role?.Buffs, p);
			expressionParam.PlayerLv = playerLv;
			return SkillDescExpression.RunParameterExpr(expressionParam);
		}

		public void RefreshCardDesc()
		{
			UiDesc.text = SkillDesc();
		}

		public bool Fx150005()
		{
			Role role = Tools.Singleton<PvpSceneModel>.Ref().GetRole(_card.Owner, Tools.Singleton<PvpSceneModel>.Ref().MyTeamIndex);
			if (role != null && role.GetStateTypeCount("LE109") >= 1 && _card.CfgSkillType == 1)
			{
				return false;
			}
			if (_card.IsEnemy || _card.CfgSkillType == 3 || OutLineEffectImg == null)
			{
				return false;
			}
			if (PvpBuffController.GetStateTypeCount(_card.Buffs, "LE103") >= 1)
			{
				OutLineEffectImg.startColor = OutLineYellowStart;
				OutLineEffectImg.endColor = OutLineYellowEnd;
				return true;
			}
			OutLineEffectImg.startColor = OutLineBlueStart;
			OutLineEffectImg.endColor = OutLineBlueEnd;
			return false;
		}

		public bool FxLE114()
		{
			Role role = Tools.Singleton<PvpSceneModel>.Ref().GetRole(_card.Owner, Tools.Singleton<PvpSceneModel>.Ref().MyTeamIndex);
			if ((role != null && role.GetStateTypeCount("LE109") > 0) || _card.IsEnemy || OutLineEffectImg == null)
			{
				return false;
			}
			if (PvpBuffController.GetStateTypeCount(_card.Buffs, "LE114") >= 1)
			{
				OutLineEffectImg.startColor = OutLineYellowStart;
				OutLineEffectImg.endColor = OutLineYellowEnd;
				return true;
			}
			OutLineEffectImg.startColor = OutLineBlueStart;
			OutLineEffectImg.endColor = OutLineBlueEnd;
			return false;
		}

		public bool Fx150018()
		{
			if (_card.IsEnemy || _card.CfgSkillType == 3 || FxCardEcho != null)
			{
				return false;
			}
			if (PvpBuffController.GetStateTypeCount(_card.Buffs, "LE102") < 1)
			{
				return false;
			}
			FxCardEcho = LoadCardFx(PvpCardModel.UIBattleFxCardResoundEffectPrefab);
			return true;
		}

		public void FxRm150018()
		{
			if (!(FxCardEcho == null))
			{
				FxCardEcho.DoRecycle();
				FxCardEcho = null;
			}
		}

		public void FxLE106()
		{
			if (_cfgSkill.skill_type != 1 && _cfgSkill.skill_type != 5)
			{
				UiPower.gameObject.SetActive(_card.CanUseDirectly);
			}
		}

		public bool FxLE107()
		{
			if (_card.IsEnemy || _card.CfgSkillType == 3)
			{
				return false;
			}
			if (PvpBuffController.GetStateTypeCount(_card.Buffs, "LE107") <= 0)
			{
				FxRmLE107();
				return false;
			}
			if (FxCardCopy != null)
			{
				return false;
			}
			FxCardCopy = LoadCardFx(PvpCardModel.UIBattleFxCardVisionEffectPrefab);
			return true;
		}

		public void FxRmLE107()
		{
			if (!(FxCardCopy == null))
			{
				FxCardCopy.DoRecycle();
				FxCardCopy = null;
			}
		}

		public bool FxLE111()
		{
			if (_card.IsEnemy || _card.CfgSkillType == 3)
			{
				return false;
			}
			if (PvpBuffController.GetStateTypeCount(_card.Buffs, "LE111") <= 0)
			{
				FxRmLE111();
				return false;
			}
			if (FxCardWatch != null)
			{
				return false;
			}
			FxCardWatch = LoadCardFx(PvpCardModel.UIBattleFxCardRecalledEffectPrefab);
			return true;
		}

		public void FxRmLE111()
		{
			if (!(FxCardWatch == null))
			{
				FxCardWatch.DoRecycle();
				FxCardWatch = null;
			}
		}

		public bool FxLE113()
		{
			if (_card.IsEnemy || FxCardFrozen != null)
			{
				return false;
			}
			if (_card.CfgSkillType != 1 && _cfgSkill.skill_type_extra != 1)
			{
				return false;
			}
			Role role = Tools.Singleton<PvpSceneModel>.Ref().GetRole(_card.Owner, Tools.Singleton<PvpSceneModel>.Ref().MyTeamIndex);
			if (role == null || role.GetStateTypeCount("LE113") < 1)
			{
				return false;
			}
			FxCardFrozen = LoadCardFx(PvpCardModel.UIBattleFxCardFrozenEffectPrefab);
			return true;
		}

		public void FxRmLE113()
		{
			if (!(FxCardFrozen == null))
			{
				FxCardFrozen.DoRecycle();
				FxCardFrozen = null;
			}
		}

		public bool FxLE116()
		{
			if (_card.IsEnemy || _card.CfgSkillType == 3)
			{
				return false;
			}
			if (PvpBuffController.GetStateTypeCount(_card.Buffs, "LE116") <= 0)
			{
				FxRmLE116();
				return false;
			}
			if (FxCardKey != null)
			{
				return false;
			}
			FxCardKey = LoadCardFx(PvpCardModel.UIBattleFxCardTreasuryEffectPrefab);
			return true;
		}

		public void FxRmLE116()
		{
			if (!(FxCardKey == null))
			{
				FxCardKey.DoRecycle();
				FxCardKey = null;
			}
		}

		private void FxAddCardAriseEffect()
		{
			if (!(FxCardAriseEffect != null))
			{
				FxCardAriseEffect = LoadCardFx(PvpCardModel.UIBattleFxCardAriseEffectPrefab);
			}
		}

		// The original inlines this sequence in every Fx* method: load the effect prefab, parent it to PanelFx, reset it.
		private RecycleAsset LoadCardFx(string prefabPath)
		{
			RecycleAsset recycleAsset = AssetBundleManager.Instance.LoadPrefab<RecycleAsset>(LoadConfigMgr.GetResourceCode(prefabPath), false);
			recycleAsset.transform.SetParent(PanelFx, false);
			recycleAsset.transform.localScale = Vector3.one;
			recycleAsset.transform.localPosition = Vector3.zero;
			recycleAsset.transform.localEulerAngles = Vector3.zero;
			return recycleAsset;
		}

		public virtual bool FxAdd(State buff)
		{
			return false;
		}

		public virtual void FxRm(State buff)
		{
		}

		protected void ChangeColor(int oldVal, int newVal)
		{
			if (_cfgSkill.skill_type != 3 && !(UiPower == null))
			{
				if (newVal > oldVal)
				{
					UiPower.color = new Color(0.996f, 0.25f, 0.25f);
				}
				else if (newVal < oldVal)
				{
					UiPower.color = new Color(0.617f, 0.996f, 0.336f);
				}
				else
				{
					UiPower.color = Color.white;
				}
			}
		}

		protected void ResetUIPowerColor()
		{
			UiPower.color = Color.white;
		}

		public void SetTalentActive(bool active = true)
		{
			if (TalentObj != null && TalentObj.activeSelf != active)
			{
				TalentObj.SetActive(active);
			}
		}

		protected void SetTalent(Card card)
		{
			Cfg_HeroTalent_JsonData talentCfg = null;
			bool active = false;
			if (card != null && card.Owner != 0 && (card.CfgSkillType & -2) != 8)
			{
				int heroID = card.Owner;
				if (card.Cfg != null)
				{
					heroID = card.Cfg.owner;
				}
				active = Cfg_HeroTalent_JsonReader.TryGetHeroTalentBySkill(card.SkillId, heroID, out talentCfg);
				if (talentCfg != null)
				{
					TextTalentName.text = talentCfg.name;
					SetTalentIcon(talentCfg?.icon_small);
				}
			}
			SetTalentActive(active);
		}

		private void SetTalentIcon(string iconPath)
		{
			if (TalentIcon != null)
			{
				TalentIcon.sprite = Tools.UITools.LoadObject<Sprite>(iconPath);
			}
		}

		public void Fade(CanvasGroup canvasGroup, float finalAlpha, float fadeSpeed)
		{
			canvasGroup.alpha = Mathf.MoveTowards(canvasGroup.alpha, finalAlpha, Time.deltaTime * fadeSpeed);
			if (Mathf.Approximately(canvasGroup.alpha, finalAlpha))
			{
				canvasGroup.alpha = finalAlpha;
			}
		}

		public void PlayAddCardAnim(TeamType eType, Action callback)
		{
			if (eType == TeamType.My)
			{
				AudioMgr.PlayEffect(Tools.UIPlaySound.CommonSoundType.UiCard.ToString());
			}
			RootCanvasGroup.alpha = 0.3f;
			float fadeSpeed = Mathf.Abs(RootCanvasGroup.alpha - 1f) / _cardFlyCenterTime;
			Sequence sequence = DOTween.Sequence();
			sequence.SetId("PlayAddCardAnim" + _card.Id);
			sequence.SetEase(_easeCardFlyCenterTime);
			sequence.Append(base.transform.DOLocalMove(RootTransform.localPosition, _cardFlyCenterTime));
			if (eType == TeamType.My)
			{
				sequence.Insert(0f, base.transform.DOLocalRotate(Vector3.zero, _cardFlyCenterTime));
			}
			sequence.Insert(0f, base.transform.DOScale(_cardAddAnimScale * 0.12f, _cardFlyCenterTime));
			sequence.OnUpdate(delegate
			{
				Fade(RootCanvasGroup, 1f, fadeSpeed);
			});
			sequence.InsertCallback(_cardFlyCenterTime, delegate
			{
				PlaySortCardAnim(eType, true, _cardFlyHomeTime, _cardSortTime);
				callback?.Invoke();
			});
		}

		public void PlayNoMoveAddCardAnim(bool isFinish, TeamType eType, Action<bool> callback)
		{
			base.transform.DOKill();
			AudioMgr.PlayEffect(Tools.UIPlaySound.CommonSoundType.CardCreate.ToString());
			RootCanvasGroup.alpha = 0f;
			PlaySortCardAnim(eType, true, _cardNoFlyHomeTime, _cardNoSortTime, delegate
			{
				float fadeSpeed = Mathf.Abs(RootCanvasGroup.alpha - 1f) / _fadeTime;
				FxAddCardAriseEffect();
				DOTween.Sequence().Insert(0f, base.transform.DOScale(_cardDefaultScale, _fadeTime).SetEase(_easeCardFlyCenterTime)).OnUpdate(delegate
				{
					Fade(RootCanvasGroup, 1f, fadeSpeed);
				})
					.OnComplete(delegate
					{
						callback?.Invoke(isFinish);
					});
			});
		}

		public void PlayNoMoveAddCardAnimNoEffect(TeamType eType, Action callback)
		{
			base.transform.DOKill();
			AudioMgr.PlayEffect(Tools.UIPlaySound.CommonSoundType.CardCreate.ToString());
			PlaySortCardAnim(eType, true, _cardNoFlyHomeTime, _cardNoSortTime, delegate
			{
				callback?.Invoke();
			});
		}

		public void PlayNoMoveAddCardAnim(TeamType eType, Action callback)
		{
			base.transform.DOKill();
			AudioMgr.PlayEffect(Tools.UIPlaySound.CommonSoundType.CardCreate.ToString());
			RootCanvasGroup.alpha = 0f;
			PlaySortCardAnim(eType, true, _cardNoFlyHomeTime, _cardNoSortTime, delegate
			{
				float fadeSpeed = Mathf.Abs(RootCanvasGroup.alpha - 1f) / _fadeTime;
				FxAddCardAriseEffect();
				DOTween.Sequence().Insert(0f, base.transform.DOScale(_cardDefaultScale, _fadeTime).SetEase(_easeCardFlyCenterTime)).OnUpdate(delegate
				{
					Fade(RootCanvasGroup, 1f, fadeSpeed);
				})
					.OnComplete(delegate
					{
						callback?.Invoke();
					});
			});
		}

		public void PlayChangeCardAnim(TeamType eType, Action callback)
		{
			CreateChangeCardAction(eType, callback);
		}

		private void CreateChangeCardAction(TeamType eType, Action callback)
		{
			Card cloneCard = PvpCardAnimTool.CloneCardFromBuff(eType, _card, "LE108");
			float fCloneCardDelayTime = 0.5f;
			float fNewCardDelayTime = 0.3f;
			RootCanvasGroup.alpha = 0f;
			AnimCloneCardMove(eType, cloneCard, 0.4f, delegate
			{
				ReplaceCloneCard(eType, RootTransform, cloneCard, fCloneCardDelayTime, delegate
				{
					AnimResetChangeCard(eType, cloneCard, fNewCardDelayTime, callback);
				});
			});
		}

		private void AnimCloneCardMove(TeamType eType, Card cloneCard, float fTime, Action callback)
		{
			RectTransform rootTransform = cloneCard.CardView.RootTransform;
			Sequence sequence = DOTween.Sequence().SetEase(_easeCardFlyHomeTime);
			sequence.Append(rootTransform.DOMove(AnimPlayCardMyTeamPos, fTime)).Insert(0f, rootTransform.DOLocalRotate(Vector3.zero, fTime)).Insert(0f, rootTransform.DOScale(AnimPlayCardScale, fTime))
				.OnComplete(delegate
				{
					callback?.Invoke();
				});
		}

		private void ReplaceCloneCard(TeamType eType, RectTransform pRootTransform, Card cloneCard, float fCloneCardDelayTime, Action callback)
		{
			DOTween.Sequence().SetDelay(fCloneCardDelayTime).OnComplete(delegate
			{
				RectTransform rootTransform = cloneCard.CardView.RootTransform;
				pRootTransform.localPosition = rootTransform.localPosition;
				pRootTransform.localEulerAngles = rootTransform.localEulerAngles;
				pRootTransform.localScale = rootTransform.localScale;
				PvpCardAnimTool.DestoryCardWithDispearAnim(eType, cloneCard, 2.4f);
				callback?.Invoke();
			});
		}

		private void AnimResetChangeCard(TeamType eType, Card cloneCard, float fNewCardDelayTime, Action callback)
		{
			AudioMgr.PlayEffect(Tools.UIPlaySound.CommonSoundType.UiCard.ToString());
			RootCanvasGroup.alpha = 1f;
			DOTween.Sequence().SetDelay(fNewCardDelayTime).OnComplete(delegate
			{
				PlaySortCardAnim(eType, true, _cardFlyHomeTime, _cardSortTime, callback);
			});
		}

		public void PlayRemoveCardAnim(TeamType eType, Action callback, float delayTime = 0f)
		{
			if (!(RootTransform == null) && RootTransform.gameObject.activeSelf)
			{
				DestoryCardView(false, delayTime);
				PlaySortCardAnim(eType, true, _cardFlyHomeTime, _cardSortTime);
				callback?.Invoke();
			}
		}

		public virtual void PlayRemoveOverfollCardEffect(Transform effectTransform, TeamType eType, Action callback)
		{
		}

		public virtual void PlayRemoveCardWithEffectAnim(string stateType, Transform effectTransform, TeamType eType, Action callback)
		{
		}

		public virtual void PlaySpecialRemoveCardAnim(int curCardIndex, int CardCount, Transform effectTransform, TeamType eType, Action callback)
		{
		}

		public void PlayReplaceCardAnim(Card newCard, TeamType eType, Action callback)
		{
			DoReplaceCard(newCard);
			callback?.Invoke();
		}

		public virtual void PlayFlopCardAnim(RectTransform cardEffectArea, Action callback)
		{
		}

		public void PlaySortCardAnim(TeamType eType, Action callback = null)
		{
			PlaySortCardAnim(eType, true, _cardFlyHomeTime, _cardSortTime, callback);
		}

		public void PlaySortCardAnim(TeamType eType, bool needAnim, Action callback = null)
		{
			PlaySortCardAnim(eType, needAnim, _cardFlyHomeTime, _cardSortTime, callback);
		}

		public void StopCardSortAnim(TeamType eType)
		{
			List<Card> cards = _cardModel.GetCards(eType);
			if (cards == null)
			{
				return;
			}
			cards.ForEach(delegate(Card card)
			{
				if (card.CardView != null && card.CardView.RootCanvasGroup != null && !Mathf.Approximately(card.CardView.RootCanvasGroup.alpha, 1f))
				{
					card.CardView.RootCanvasGroup.alpha = 1f;
				}
				DOTween.Kill("playSortCardAnim_" + card.Id);
			});
		}

		public void PlaySortCardAnim(TeamType eType, bool needAnim, float playFlyTime, float playSortTime, Action callback = null)
		{
			IsPlaySortCardAnim = true;
			ResetCardAreaRMax();
			List<Card> cards = _cardModel.GetCards(eType);
			int count = cards.Count;
			int num = ResetMaxAngle(count);
			Mathf.FloorToInt(count / 2);
			if (count < 1)
			{
				return;
			}
			float halfStep = (float)num / (float)count * 0.5f;
			float startAngle = (float)(num + (180 - num) / 2) + -0.35f;
			int angleSum = 0;
			for (int i = 0; i < count; i++, angleSum += num)
			{
				Card card = cards[i];
				if (card.CardView != null && card.CardView.IsFly)
				{
					Debug.LogWarningFormat("skip playSortCardAnim name:{0}", card.Name);
					continue;
				}
				float angle = startAngle - (float)angleSum / (float)count - halfStep;
				if (eType == TeamType.Other)
				{
					angle += -180f;
				}
				float rad = angle * ((float)Math.PI / 180f);
				float x = RReal * Mathf.Cos(rad) + oc.x;
				float y = ((eType != TeamType.Other) ? (RReal * Mathf.Sin(rad) + oc.y) : (RReal * Mathf.Sin(rad) - oc.y));
				float rotZ = angle + -90f;
				bool isLast = i - count == -1;
				if (card.CardView != null && card.CardView.IsAnimDrag)
				{
					if (card.IsEnemy)
					{
						card.CardView.RootTransform.localScale = _cardDefaultScale;
						card.CardView._mEulerAngles = new Vector3(0f, 0f, rotZ);
						card.CardView._mLocalPosition = new Vector2(x, y);
					}
					if (isLast)
					{
						IsPlaySortCardAnim = false;
						callback?.Invoke();
					}
					continue;
				}
				if (!needAnim)
				{
					DOTween.Kill("playSortCardAnim_" + card.Id);
					if (card.CardView != null)
					{
						RectTransform rootTransform = card.CardView.RootTransform;
						rootTransform.anchoredPosition = new Vector2(x, y);
						rootTransform.localScale = _cardDefaultScale;
						rootTransform.localEulerAngles = new Vector3(0f, 0f, rotZ);
						card.CardView?.DoKeepTransformEvent();
					}
					if (isLast)
					{
						IsPlaySortCardAnim = false;
						callback?.Invoke();
					}
					continue;
				}
				if (card.CardView == null)
				{
					if (isLast)
					{
						IsPlaySortCardAnim = false;
						callback?.Invoke();
					}
					continue;
				}
				float duration = ((card.CardView.transform.localScale.x == _cardDefaultScale.x) ? playSortTime : playFlyTime);
				RectTransform rectTran = card.CardView.RootTransform;
				Sequence sequence = DOTween.Sequence();
				Sequence sequence2 = sequence.Append(DOTween.To(() => rectTran.anchoredPosition, delegate(Vector2 v)
				{
					rectTran.anchoredPosition = v;
				}, new Vector2(x, y), duration)).AppendCallback(delegate
				{
					if (card != null && card.CardView != null)
					{
						card.CardView?.DoKeepTransformEvent();
					}
				}).OnUpdate(delegate
				{
					if (card.IsZoom && card.CardView != null)
					{
						DOTween.Kill("Zoom_" + card.Id);
						DOTween.Kill("ResetMoveAnim_" + card.Id);
						float z = card.CardView.RootTransform.localEulerAngles.z;
						float width = card.CardView.RootTransform.rect.width;
						float num2 = Mathf.Tan((z + 180f) * ((float)Math.PI / 180f));
						card.CardView.CardTransform.localPosition = new Vector2(card.CardView.RootTransform.localPosition.x, card.CardView.RootTransform.localPosition.y + 300f + Mathf.Abs(width * num2) * 0.25f);
					}
				});
				sequence2.Insert(0f, card.CardView?.transform.DOLocalRotate(new Vector3(0f, 0f, rotZ), duration)).Insert(0f, card.CardView?.transform.DOScale(_cardDefaultScale, duration)).SetEase(_easeCardFlyHomeTime)
					.SetId("playSortCardAnim_" + card.Id);
				if (isLast)
				{
					bool ifRunCallback = false;
					sequence.OnComplete(delegate
					{
						if (!ifRunCallback)
						{
							IsPlaySortCardAnim = false;
							callback?.Invoke();
							ifRunCallback = true;
						}
					});
					sequence.OnKill(delegate
					{
						if (!ifRunCallback)
						{
							IsPlaySortCardAnim = false;
							callback?.Invoke();
							ifRunCallback = true;
						}
					});
				}
			}
		}

		public void PlayCardFlyAnim(int newCardCount, TeamType eType, Action callback = null)
		{
			List<Card> cards = _cardModel.GetCards(eType);
			if (cards == null)
			{
				return;
			}
			Vector3 vector = Vector3.one * AnimPlayCardScale;
			float x = Vector2.zero.x;
			int count = cards.Count;
			float num = ((count % 2 == 0) ? 1f : 0f);
			int num2 = Mathf.FloorToInt(count / 2);
			if (count < 1)
			{
				return;
			}
			for (int i = 0; i < count; i++)
			{
				Card card = cards[i];
				Vector3 localPosition = card.CardView.transform.localPosition;
				_ = card.CardView.transform.localEulerAngles;
				if (card.CardView.transform.localScale.x == 0f)
				{
					card.CardView.transform.localEulerAngles = new Vector3(60f, 10f, 0f);
					card.CardView.transform.localPosition = new Vector3(localPosition.x, localPosition.y, localPosition.z + 10f);
				}
				float num3 = vector.x * card.CardView.RootTransform.rect.width + 10f;
				float num4 = i - num2;
				float num5 = num3 * 0.5f;
				DOTween.Kill("PlayCardFlyAnim_" + card.Id);
				Sequence sequence = DOTween.Sequence().SetId("PlayCardFlyAnim_" + card.Id);
				float num6 = num3 * num4 + num * num5;
				sequence.Insert(0f, card.CardView.transform.DOLocalRotate(new Vector3(0f, 0f, 0f), 0.4f).SetEase(Ease.OutQuad));
				float num7 = x + num6;
				sequence.Insert(0f, card.CardView.transform.DOScale(vector, 0.4f).SetEase(Ease.OutQuad)).Insert(0f, card.CardView.transform.DOLocalMove(new Vector3(num7, 0f, 0f), 0.4f).SetEase(Ease.OutQuad)).SetDelay((float)i * 0.2f);
				if (i - count == -1)
				{
					sequence.OnComplete(delegate
					{
						callback?.Invoke();
					});
				}
			}
		}

		public bool CheckCardSortAnimPlaying()
		{
			return DOTween.IsTweening("playSortCardAnim_" + _card.Id);
		}

		public void CardDispearAnim(Transform parent, float scale = 1f)
		{
			CardDispearAnim(GetCardDispearPrefabPath(), parent, scale);
		}

		public void CardDispearAnim(string dispearPrefabPath, Transform parent, float scale = 1f)
		{
			Tools.UIAnims.Instance.CardDispearEffect(dispearPrefabPath, parent, RootTransform, scale);
		}

		public void CardDispearAnim(Transform parent, Vector3 offset, Vector3 rotationOffset, float scale = 1f)
		{
			CardDispearAnim(GetCardDispearPrefabPath(), parent, offset, rotationOffset, scale);
		}

		public void CardDispearAnim(string dispearPrefabPath, Transform parent, Vector3 offset, Vector3 rotationOffset, float scale = 1f)
		{
			Tools.UIAnims.Instance.CardDispearEffect(dispearPrefabPath, parent, RootTransform, offset, rotationOffset, scale);
		}

		private string GetCardDispearPrefabPath()
		{
			string resourceCode = LoadConfigMgr.GetResourceCode(PvpCardModel.CardDispearPath);
			int owner = _card.Owner;
			PvpSceneModel pvpSceneModel = Tools.Singleton<PvpSceneModel>.Ref();
			if (owner != 0)
			{
				Role role = pvpSceneModel.GetRole(_card.OwnerCellId);
				int flashCardTypeIndex;
				if (_card.CfgSkillType == 8)
				{
					flashCardTypeIndex = ((role.Equips != null && role.Equips.Count >= 1) ? role.Equips[0].flashCardType : 0);
				}
				else
				{
					flashCardTypeIndex = FlashCardModel.GetTypeByItemID(role.FlashCard);
				}
				return FlashCardModel.CardDispearPath(flashCardTypeIndex);
			}
			Team team = pvpSceneModel.GetTeam(_card.IsEnemy ? TeamType.Other : TeamType.My);
			if (team != null)
			{
				return team.GetItemFlashCardDispearPath(int.Parse(_card.SkillId));
			}
			return resourceCode;
		}

		public void ShowLightEffect(bool show)
		{
			OutLineEffect.SetActive(show);
		}

		public void ShowLightEffect(float time, Action callback = null)
		{
			StartCoroutine(ShowLightEffectCo(time, callback));
		}

		public void ShowLightEffect(Action callback = null)
		{
			StartCoroutine(ShowLightEffectCo(0.5f, callback));
		}

		private IEnumerator ShowLightEffectCo(float time, Action callback)
		{
			OutLineEffect.SetActive(true);
			yield return new WaitForSeconds(time);
			OutLineEffect.SetActive(false);
			callback?.Invoke();
			yield return null;
		}

		public void PlayCard(TeamType eType, Role touchRole)
		{
			Tools.Singleton<PvpCardController>.Ref().PlayCard(_card, touchRole);
			_cardModel.TryRemoveCard(_card);
			Tools.Singleton<PvpSceneModel>.Ref().UseClientPower(_card.Power);
			PlaySortCardAnim(eType, true, _cardFlyHomeTime, _cardSortTime);
			Tools.Singleton<PvpNCardController>.Ref().LockCard(eType);
			DestoryCardView();
		}

		public void DestoryCardView(bool destoryNow = false, float delayTime = 0f)
		{
			if (!IsHistoryCard && !destoryNow)
			{
				if (CardTransform != null)
				{
					CardTransform.SetParent(RootTransform);
				}
				Tools.Singleton<PvpHistoryCardController>.Ref().SaveHistoryCardInfo(_card);
			}
			if (delayTime > 0f)
			{
				Invoke("InvokeDoRecycle", delayTime);
			}
			else
			{
				DoRecycle();
			}
		}

		private void InvokeDoRecycle()
		{
			DoRecycle();
		}

		public void HideCardView()
		{
			Tools.Singleton<PvpNCardController>.Ref().LockCard(TeamType.My);
			if (CardTransform != null)
			{
				CardTransform.SetParent(RootTransform);
			}
			RootTransform.gameObject.SetActive(false);
			Reset();
		}

		public void ResetPlayCard()
		{
			Reset();
			if (FxCardAriseEffect != null)
			{
				FxCardAriseEffect.gameObject.SetActive(false);
			}
			RootTransform.gameObject.SetActive(true);
			Tools.Singleton<PvpNCardController>.Ref().UnLockCard(TeamType.My);
		}

		public void DoKeepTransformEvent()
		{
			_mEulerAngles = RootTransform.eulerAngles;
			_mLocalPosition = RootTransform.localPosition;
			_mPosition = RootTransform.transform.position;
		}

		public void SaveAngleAndPosition(Vector3 angle, Vector3 pos)
		{
			_mEulerAngles = angle;
			_mLocalPosition = pos;
		}

		public void SetAddCardMovePos(Vector3 pos)
		{
			_cardAddMovePos = pos;
		}

		public void SetLastEnterCard()
		{
			_cardModel.LastEnterCard = _card;
			_cardModel.SelectCard = _card;
		}
	}
}
