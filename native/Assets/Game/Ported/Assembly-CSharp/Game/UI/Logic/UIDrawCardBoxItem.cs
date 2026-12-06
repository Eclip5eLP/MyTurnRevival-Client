// Ported from the 2.1 arm64 build (Game.UI.Logic.UIDrawCardBoxItem). All methods ported.
using System;
using DG.Tweening;
using Game.Config;
using Game.Manager;
using Game.Model;
using Tools;
using UnityEngine;
using UnityEngine.UI;

namespace Game.UI.Logic
{
	public class UIDrawCardBoxItem : MonoBehaviour
	{
		public Animator UICardAnimator;

		public BoxCollider DrawCardCollider;

		public RectTransform ItemTran;

		public RectTransform CardNumTrans;

		public float CardNumOffset = 26f;

		public Text CardDescriptionTxt;

		public GameObject CardConvertedIcon;

		public Text CardNumTxt;

		public Transform BackEffectTrans;

		public Transform FrontEffectTrans;

		public GameObject[] BackRareEffects;

		public GameObject[] FrontRareEffects;

		public GameObject[] TalentStoneBackRareEffects;

		public GameObject NewObj;

		private const string DRAW_CARD_ANIM_STATE_DEFAULT = "Stone_1";

		private const string DRAW_CARD_ANIM_STATE = "Stone_2";

		private const float DELAY_TIME = 0.001f;

		public AwardDetail AwardDetail;

		private RecycleAsset _commonItem;

		private int _rarity;

		private Action<UIDrawCardBoxItem> _onDrawCardEvent;

		private Action _onDrawCardAnimFinishedEvent;

		private GameObject _backEffectGo;

		private GameObject _frontEffectGo;

		private bool _interactive = true;

		private bool _isNew;

		public bool Interactive
		{
			get
			{
				return _interactive;
			}
			set
			{
				_interactive = value;
				if (DrawCardCollider != null)
				{
					DrawCardCollider.enabled = _interactive;
				}
			}
		}

		public bool IsNew
		{
			get
			{
				return _isNew;
			}
			set
			{
				_isNew = value;
				SetNewTag(value);
			}
		}

		private void Awake()
		{
		}

		private void OnDestroy()
		{
			DOTween.Kill(this);
		}

		public void Init(Action<UIDrawCardBoxItem> onDrawCardEvent, Action onDrawCardAnimFinishedEvent)
		{
			_onDrawCardEvent = onDrawCardEvent;
			_onDrawCardAnimFinishedEvent = onDrawCardAnimFinishedEvent;
		}

		public void Init(AwardDetail awardDetail, Action<UIDrawCardBoxItem> onDrawCardEvent, Action onDrawCardAnimFinishedEvent)
		{
			AwardDetail = awardDetail;
			_onDrawCardEvent = onDrawCardEvent;
			_onDrawCardAnimFinishedEvent = onDrawCardAnimFinishedEvent;
		}

		public void Reset()
		{
			SetAnimatorState(false);
			if (_backEffectGo != null)
			{
				_backEffectGo.DestroyImmediate();
			}
			if (_frontEffectGo != null)
			{
				_frontEffectGo.DestroyImmediate();
			}
			_isNew = false;
			SetNewTag(false);
			DOTween.Kill(this);
			if (_commonItem != null)
			{
				_commonItem.DoRecycle();
				_commonItem = null;
			}
		}

		private void SetAnimatorState(bool drawState = true)
		{
			if (UICardAnimator != null)
			{
				UICardAnimator.enabled = false;
				UICardAnimator.SetBool("Draw", drawState);
			}
			PlayAnimation(drawState ? DRAW_CARD_ANIM_STATE : DRAW_CARD_ANIM_STATE_DEFAULT);
		}

		private void PlayAnimation(string anim)
		{
			if (!(UICardAnimator == null))
			{
				if (!UICardAnimator.gameObject.activeSelf)
				{
					UICardAnimator.gameObject.SetActive(true);
				}
				UICardAnimator.enabled = true;
				UICardAnimator.Play(anim, -1, 0f);
			}
		}

		private void InitCardItem(AwardDetail awardDetail)
		{
			if (awardDetail == null)
			{
				return;
			}
			if (awardDetail.ItemType == ItemType.Hero || awardDetail.ItemType == ItemType.Equip)
			{
				CommonCardItem commonCardItem = UxShareManager.CreateShareUI<CommonCardItem>("CommonCardItem", ItemTran);
				if (commonCardItem != null)
				{
					float progress = 0f;
					commonCardItem.Init(awardDetail.ItemID, -1, -1, -1, -1);
					commonCardItem.HideLv(true);
					commonCardItem.HideProgressLevelUpIcon(true);
					commonCardItem.SetNew(_isNew ? 0 : -1);
					commonCardItem.HideStar();
					DOTween.Kill(this);
					progress = 0f;
					DOTween.To(() => progress, delegate(float x)
					{
						progress = x;
					}, 1f, 1f).OnComplete(delegate
					{
						// 2.1 showed the "converted" panel for every card that is not new, but only gear fills it in: a hero
						// copy (kept as level-up material, nothing is converted) showed the prefab's placeholder "convert 1000".
						// Revival: the panel is for gear only.
						SetCardNumActive(!_isNew && awardDetail.ItemType == ItemType.Equip);
						if (!_isNew && AwardDetail != null && awardDetail.ItemType == ItemType.Equip && AwardDetail.CardDetail != null)
						{
							int index = Mathf.Max(0, GetCardRarity(AwardDetail.CardDetail.id) - 1);
							int[] convertedAwardNum = ShopModel.DrawItem.GetConvertedAwardNum();
							int num = (convertedAwardNum != null && index < convertedAwardNum.Length) ? convertedAwardNum[index] : 0;
							InitCardNum(num, true);
							DoCardNumScaleAnim();
						}
					});
				}
				_commonItem = commonCardItem;
				return;
			}
			UICommonTalentStoneItem talentStoneItem = UxShareManager.CreateShareUI<UICommonTalentStoneItem>("UICommonTalentStoneItem", ItemTran);
			if (talentStoneItem != null)
			{
				float progress2 = 0f;
				talentStoneItem.Init(awardDetail.ItemID, awardDetail.ItemAddedNum, false);
				DOTween.Kill(this);
				progress2 = 0f;
				DOTween.To(() => progress2, delegate(float x)
				{
					progress2 = x;
				}, 1f, 1f).OnComplete(delegate
				{
					SetCardNumActive(awardDetail != null);
					if (awardDetail != null)
					{
						InitCardNum(awardDetail.ItemAddedNum, false);
						DoCardNumScaleAnim();
					}
				});
			}
			_commonItem = talentStoneItem;
		}

		private void SetCardNumActive(bool active = true)
		{
			if (CardNumTrans != null)
			{
				CardNumTrans.gameObject.SetActive(active);
			}
		}

		private void InitCardNum(int num, bool cardItem = true)
		{
			if (CardDescriptionTxt != null)
			{
				CardDescriptionTxt.text = LanguageMgr.LanguageUI(cardItem ? "UI_Lobby_Basic_DrawCards_Prefab_6" : "UI_Lobby_Basic_DrawCards_Prefab_5");
			}
			if (CardNumTxt != null)
			{
				CardNumTxt.text = cardItem ? num.ToString() : string.Empty;
			}
			if (CardConvertedIcon != null)
			{
				CardConvertedIcon.SetActive(cardItem);
			}
		}

		private void DoCardNumScaleAnim()
		{
			if (CardNumTrans != null)
			{
				CardNumTrans.localScale = 0.3f * Vector3.one;
				DOTween.Sequence().Append(CardNumTrans.DOScale(1.5f, 0.06f)).Append(CardNumTrans.DOScale(1f, 0.03f)).SetTarget(this);
			}
		}

		private void ResetCardNumScale()
		{
			DOTween.Kill(this);
			if (CardNumTrans != null)
			{
				CardNumTrans.localScale = Vector3.one;
			}
		}

		private void SetNewTag(bool isNew)
		{
			if (_commonItem != null)
			{
				CommonCardItem commonCardItem = _commonItem as CommonCardItem;
				if (commonCardItem != null)
				{
					commonCardItem.SetNew(isNew ? 0 : -1);
				}
			}
		}

		private void UpdateCardRarityEffect(int rarity, ItemType itemType)
		{
			if (rarity < 1)
			{
				return;
			}
			transform.DOLocalMoveZ(0.1f, DELAY_TIME).OnComplete(delegate
			{
				GameObject[] backEffects = (itemType == ItemType.TalentStone) ? TalentStoneBackRareEffects : BackRareEffects;
				_backEffectGo = UnityEngine.Object.Instantiate(backEffects[rarity - 1]);
				UITools.AddChildToParent(BackEffectTrans, _backEffectGo.transform);
				_frontEffectGo = UnityEngine.Object.Instantiate(FrontRareEffects[rarity - 1]);
				UITools.AddChildToParent(FrontEffectTrans, _frontEffectGo.transform);
			});
		}

		private static int GetCardRarity(int cardId)
		{
			CardModel.BaseCard baseCard = Singleton<CardModel>.Ref().GetBaseCard(cardId);
			if (baseCard == null)
			{
				return 0;
			}
			if ((uint)baseCard.ty <= 1u)
			{
				return baseCard.rare;
			}
			return 0;
		}

		private static int GetAwardRarity(int awardId)
		{
			Cfg_Award_JsonData value = null;
			Cfg_Award_JsonReader reader = Singleton<CfgMgr>.Ref().GetFile("Cfg_Award_Json.json") as Cfg_Award_JsonReader;
			if (reader == null)
			{
				return 0;
			}
			reader.DataInFile.TryGetValue(awardId, out value);
			if (value == null)
			{
				return 0;
			}
			return value.rare;
		}

		public void OnPrepareAnimFinished()
		{
			if (UICardAnimator != null)
			{
				UICardAnimator.enabled = false;
			}
			if (DrawCardCollider != null)
			{
				DrawCardCollider.enabled = _interactive;
			}
		}

		public void OnDrawCardAnimFinished()
		{
			if (_onDrawCardAnimFinishedEvent != null)
			{
				_onDrawCardAnimFinishedEvent();
			}
		}

		public void OnDrawCardClicked()
		{
			if (DrawCardCollider != null)
			{
				DrawCardCollider.enabled = false;
			}
			if (_onDrawCardEvent != null)
			{
				_onDrawCardEvent(this);
			}
		}

		public void PlayDrawCardAnim(bool skipScale = false)
		{
			if (AwardDetail != null)
			{
				InitCardItem(AwardDetail);
				int rarity = GetCardRarity(AwardDetail.CardDetail.id);
				UpdateCardRarityEffect(rarity, AwardDetail.ItemType);
			}
			SetAnimatorState(true);
		}
	}
}
