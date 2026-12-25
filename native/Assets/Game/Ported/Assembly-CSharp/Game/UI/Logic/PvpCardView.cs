// Ported from the 2.1 arm64 build (Game.UI.Logic.PvpCardView incl. <>c, <>c__DisplayClass40_0/47_0/50_0/53_0 and
// <Zoom>b__41_0/1, <AnimCardDragEffect>b__55_0 as lambdas, <IShowKeyWordTip>d__84 as an iterator).
// All methods ported (incl. ctor field initializers).
// Note: the original's [Tooltip] attributes on _maxDragAngle.._easeCardDragTime are not in the rip (texts unknown).
// Note: as in the original, AnimMoveToCenterReverse passes callback2 to Reset and invokes callback itself, and
// AnimMoveToCenter rotates RootTransform to Vector3.one (not zero).
using System;
using System.Collections;
using System.Collections.Generic;
using DG.Tweening;
using Game.Config;
using Game.Controller;
using Game.Logic.Fight;
using Game.Manager;
using Game.Model.PVP;
using Tools;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Game.UI.Logic
{
	public class PvpCardView : PvpBaseCardView
	{
		public RectTransform PanelTipLeft;

		public RectTransform PanelTipRight;

		public GameObject UiImgDisCard;

		public Animator AnimCardPrompts;

		public GameObject FxCardPrompts;

		public Text TextCardPrompts;

		public GameObject TutorialManaTips;

		public GameObject TutorialUseCardTips;

		private GameObject _keyWordTip;

		private Vector3 imgIncreaseScale = Vector3.one;

		private Vector3 imgNormalScale = Vector3.one;

		private bool _mIsZoom;

		private bool _mIsLockEvent;

		private bool _ignoreSystemEvent;

		private PvpSceneModel _pvpSceneModel;

		private PvpChooseCardController _pvpChooseCardController;

		[SerializeField]
		private float _maxDragAngle = 26f;

		[SerializeField]
		private float _dragAngleTime = 0.2f;

		[SerializeField]
		private Ease _easeDragAngleTime = Ease.InOutQuad;

		[SerializeField]
		private float _cardDragTime = 0.1f;

		[SerializeField]
		private Ease _easeCardDragTime = Ease.OutQuad;

		private Vector2 _mLastMousePos;

		private Vector3 _mMovePos = Vector3.zero;

		private bool _isTimeOutReset;

		private List<BattleCardTipItem> _tipItems = new List<BattleCardTipItem>();

		private Coroutine _CoroutineDelayShowKeyWordTip;

		public override void OnReset()
		{
			base.OnReset();
			if (OutLineEffect != null)
			{
				OutLineEffect.SetActive(false);
			}
			if (DragEffect != null)
			{
				DragEffect.SetActive(false);
			}
			UiImgDisCard.SetActive(false);
			if (_keyWordTip != null)
			{
				_keyWordTip.SetActive(false);
			}
			if (CardTransform != null)
			{
				CardTransform.localEulerAngles = Vector3.zero;
				CardTransform.localScale = imgNormalScale;
			}
			if (RootTransform != null)
			{
				RootTransform.localEulerAngles = Vector3.zero;
				RootTransform.localScale = Vector3.zero;
				RootTransform.anchorMin = new Vector2(0.5f, 0f);
				RootTransform.anchorMax = new Vector2(0.5f, 0f);
				RootTransform.pivot = new Vector2(0.5f, 0.5f);
			}
			SetTutorialManaTips(false);
			SetTutorialUseCardTips(false);
			IsAnimDrag = false;
			_mIsZoom = false;
			_mIsLockEvent = false;
			_ignoreSystemEvent = false;
		}

		public override void OnRecycle()
		{
			base.OnRecycle();
			ClearKeyWordItem();
			if (!IsHistoryCard && !_isTipsInfo)
			{
				UITools.RemoveMessage("PVP.CardEvent.CardPowerHide", CardPowerHide);
				UITools.RemoveMessage(CardEvent.CardPowerFull, CardPowerFull);
				UITools.RemoveMessage("PVP.CardEvent.ExitCard", ExitCard);
				UITools.RemoveMessage("CardEvent.UpdateBuffEvent", UpdateBuffEvent);
				UITools.RemoveMessage("CardEvent.CardTiredEvent", OnCardTiredEvent);
				UITools.RemoveMessage("CardEvent.CardOwnerDieEvent", OnCardOwnerDieEvent);
				UITools.RemoveMessage("RoleEvent.UpdateTeamBuffEvent", UpdateTeamBuffEvent);
				UITools.RemoveMessage("RoleEvent.UpdateBuff", UpdateRoleBuffEvent);
				UITools.RemoveMessage("RoleEvent.TurnEvent", OnTurnEvent);
				UITools.UnRegisterClickListener(RootTransform.gameObject, new PointerClickListener.VoidDelegate(OnClickCard));
			}
		}

		private void OnDestroy()
		{
		}

		private void Awake()
		{
			_cardModel = Singleton<PvpCardModel>.Ref();
			_pvpSceneModel = Singleton<PvpSceneModel>.Ref();
			_cardBuffController = Singleton<PvpCardBuffController>.Ref();
			_pvpChooseCardController = Singleton<PvpChooseCardController>.Ref();
		}

		public void InitUI(Card card)
		{
			InitCardInfo();
			base.Init(card);
			RefreshCardImg();
			RefreshCard();
			CreateKeyWordTip();
			DelayShowKeyWordTip(0.02f);
		}

		public override void Init(Card card, bool isHistoryCard = false)
		{
			_ignoreSystemEvent = isHistoryCard;
			if (isHistoryCard)
			{
				InitHistoryCrad(card, true);
				return;
			}
			InitCardInfo();
			base.Init(card);
			RefreshCardImg();
			RefreshCard();
			if (!_isTipsInfo)
			{
				CreateKeyWordTip();
				CheckInitCard();
				ChangeCardPower();
				InitFxAdd();
				UITools.ReceiveMessage(CardEvent.CardPowerFull, CardPowerFull);
				UITools.ReceiveMessage("PVP.CardEvent.CardPowerHide", CardPowerHide);
				UITools.ReceiveMessage("PVP.CardEvent.ExitCard", ExitCard);
				UITools.ReceiveMessage("CardEvent.UpdateBuffEvent", UpdateBuffEvent);
				UITools.ReceiveMessage("CardEvent.CardTiredEvent", OnCardTiredEvent);
				UITools.ReceiveMessage("CardEvent.CardOwnerDieEvent", OnCardOwnerDieEvent);
				UITools.ReceiveMessage("RoleEvent.UpdateTeamBuffEvent", UpdateTeamBuffEvent);
				UITools.ReceiveMessage("RoleEvent.UpdateBuff", UpdateRoleBuffEvent);
				UITools.RegisterClickListener(RootTransform, new PointerClickListener.VoidDelegate(OnClickCard));
			}
		}

		private void InitHistoryCrad(Card card, bool isHistoryCard = false)
		{
			base.Init(card, isHistoryCard);
			RefreshCardImg();
			RefreshCardHistory();
			CreateKeyWordTip();
			DelayShowKeyWordTip(0.02f);
		}

		private void InitCardInfo()
		{
			_cardDefaultScale = Vector3.one * 0.6f;
			_cardAddAnimScale = Vector3.one * 0.65f;
			RMax = 1000f;
			RMin = 700f;
			_mCarPosYOffset = 50f;
		}

		public void OnPointerEnter(PointerEventData eventData)
		{
			if (_ignoreSystemEvent || _isTipsInfo || Singleton<PvpSceneModel>.Ref().IsWatch || Singleton<PvpSceneModel>.Ref().IsTv || Singleton<PvpChooseCardController>.Ref().IsShowChooseLayer() || _card.Cety == CardEventType.InitCardBegin || _card.Cety == CardEventType.InitCardFinish || _card.Cety == CardEventType.CloneCard || _card.Cety == CardEventType.CardOverflow || _card.Cety == CardEventType.DeadCard || _card.CardOwnerDie)
			{
				return;
			}
			_cardModel.LastEnterCard = _card;
			if (!_cardModel.LockCardTouch && !_mIsLockEvent && _cardModel.CurDragState != DragState.DragBegin && _cardModel.CurDragState != DragState.Draging && _cardModel.CurDragState != DragState.DragingTry && _cardModel.CurDragState != DragState.DragError && !_mIsZoom)
			{
				SendCardSort(SortCardType.In);
				Zoom();
				DelayShowKeyWordTip(0.05f);
			}
		}

		public void OnPointerExit(PointerEventData eventData)
		{
			if (!IsHistoryCard && !_isTipsInfo && !Singleton<PvpSceneModel>.Ref().IsWatch && !Singleton<PvpSceneModel>.Ref().IsTv && !Singleton<PvpChooseCardController>.Ref().IsShowChooseLayer() && _card.Cety != CardEventType.InitCardBegin && _card.Cety != CardEventType.InitCardFinish && !_card.CardOwnerDie && _cardModel.CurDragState != DragState.DragBegin && _cardModel.CurDragState != DragState.Draging && _cardModel.CurDragState != DragState.DragingTry)
			{
				_cardModel.LastEnterCard = null;
				if (_mIsZoom)
				{
					SendCardSort(SortCardType.Out);
					Reset();
				}
			}
		}

		private void OnClickCard(GameObject go)
		{
			if (Singleton<PvpSceneModel>.Ref().IsWatch || Singleton<PvpSceneModel>.Ref().IsTv || _isTipsInfo)
			{
				return;
			}
			if (_card.Cety == CardEventType.InitCardBegin)
			{
				DoDiscard();
			}
			else
			{
				Debug.LogWarningFormat("OnClickCard on choose card flag:{0}........", _card.CurChooseCardFlag);
				if (_card.CurChooseCardFlag == ChooseCardFlag.None)
				{
					if (_cardModel.CurDragState == DragState.DragBegin || _cardModel.CurDragState == DragState.DragingTry || _cardModel.CurDragState == DragState.Draging)
					{
						Reset();
						UITools.DispatchMessage("CardEvent.CardError", Array.Empty<object>());
					}
					return;
				}
				_pvpChooseCardController.ChooseOneCard(_card);
			}
			AudioMgr.PlayEffect(UIPlaySound.CommonSoundType.Btn001.ToString());
		}

		private void DoDiscard()
		{
			if (!Singleton<PvpInitCardController>.Ref().SelectCardFinish)
			{
				_card.InitDiscard = !_card.InitDiscard;
				UiImgDisCard.SetActive(_card.InitDiscard);
				OutLineEffect.SetActive(!_card.InitDiscard);
				if (_card.InitDiscard)
				{
					_cardModel.AddDiscard(_card.Id);
					Singleton<PVPCardSortController>.Ref().SendSortCardDataForInitCard(_card.Id);
				}
				else
				{
					_cardModel.RemoveDiscard(_card.Id);
				}
			}
		}

		public override void ResetUiImgDisCard()
		{
			UiImgDisCard.SetActive(false);
		}

		public override void ResetCardAreaRMax()
		{
			List<Card> cards = _cardModel.GetCards(TeamType.My);
			if (cards.Count <= 1)
			{
				RReal = RMin;
			}
			else if (cards.Count <= 2)
			{
				RReal = RMin * 1.2f;
			}
			else
			{
				RReal = RMax;
			}
			oc.y = 0f - (RReal - _mCarPosYOffset);
		}

		public void ZoomErrorReset()
		{
			_card.IsZoom = false;
			CardTransform.SetParent(RootTransform);
			DOTween.Kill("ReZoom_" + _card.Id);
			DOTween.Kill("Zoom_" + _card.Id);
			_mIsLockEvent = false;
			_card.IsZoom = false;
			RootTransform.localEulerAngles = _mEulerAngles;
			RootTransform.localPosition = _mLocalPosition;
			RootTransform.localScale = _cardDefaultScale;
			CardTransform.localScale = imgNormalScale;
			CardTransform.anchoredPosition = Vector2.zero;
			CardTransform.localEulerAngles = Vector3.zero;
			ReOrderSibling();
			ResetVal();
			if (!_isTimeOutReset)
			{
				CardPowerFull(Array.Empty<object>());
			}
			_isTimeOutReset = false;
		}

		public void ResetNoAnim()
		{
			if (this == null)
			{
				return;
			}
			DOTween.Kill("CardDragEffect");
			DragEffect.SetActive(false);
			if (_mIsZoom)
			{
				ReZoom();
				return;
			}
			DOTween.Kill("ReZoom_" + _card.Id);
			DOTween.Kill("Zoom_" + _card.Id);
			_mIsLockEvent = false;
			_card.IsZoom = false;
			RootTransform.localEulerAngles = _mEulerAngles;
			RootTransform.localPosition = _mLocalPosition;
			RootTransform.localScale = _cardDefaultScale;
			CardTransform.localScale = imgNormalScale;
			CardTransform.anchoredPosition = Vector2.zero;
			CardTransform.localEulerAngles = Vector3.zero;
			ResetVal();
			ReOrderSibling();
			if (!_isTimeOutReset)
			{
				CardPowerFull(Array.Empty<object>());
			}
			_isTimeOutReset = false;
		}

		public override void Reset(Action callback = null)
		{
			SetTutorialManaTips(false);
			SetTutorialUseCardTips(false);
			UITools.DispatchMessage("CardEvent.Reset", Array.Empty<object>());
			if (this == null)
			{
				callback?.Invoke();
				return;
			}
			DOTween.Kill("CardDragEffect");
			DragEffect.SetActive(false);
			if (_mIsZoom)
			{
				ReZoom();
				callback?.Invoke();
				return;
			}
			DOTween.Kill("ReZoom_" + _card.Id);
			DOTween.Kill("Zoom_" + _card.Id);
			_mIsLockEvent = false;
			_card.IsZoom = false;
			Vector2 vector = _mLocalPosition;
			RootTransform.localEulerAngles = _mEulerAngles;
			RootTransform.localPosition = new Vector2(vector.x, vector.y + 30f);
			RootTransform.localScale = _cardDefaultScale;
			CardTransform.localScale = imgNormalScale;
			CardTransform.anchoredPosition = new Vector2(0f, 5f);
			CardTransform.localEulerAngles = Vector3.zero;
			RootTransform.DOLocalMove(_mLocalPosition, 0.4f).SetEase(Ease.OutQuad).SetId("ResetMoveAnim_" + _card.Id)
				.OnComplete(delegate
				{
					callback?.Invoke();
				});
			ResetVal();
			ReOrderSibling();
			if (!_isTimeOutReset)
			{
				CardPowerFull(Array.Empty<object>());
			}
			_isTimeOutReset = false;
		}

		public override void Zoom(Action callback = null)
		{
			if (this == null || _cardModel.LockCardTouch)
			{
				return;
			}
			RefreshCardDesc();
			_cardModel.SelectCard = _card;
			_card.IsZoom = true;
			DOTween.Kill("Zoom_" + _card.Id);
			DOTween.Kill("ReZoom_" + _card.Id);
			_mIsZoom = true;
			CardTransform.SetParent(RootTransform.parent);
			CardTransform.SetAsLastSibling();
			if (Vector3.zero != _mLocalPosition)
			{
				RootTransform.localPosition = _mLocalPosition;
			}
			float z = RootTransform.localEulerAngles.z;
			float width = RootTransform.rect.width;
			float num = Mathf.Tan((z + 180f) * ((float)Math.PI / 180f));
			CardTransform.localEulerAngles = Vector3.zero;
			CardTransform.localScale = imgIncreaseScale;
			float f = width * num;
			CardTransform.localPosition = new Vector2(RootTransform.localPosition.x, RootTransform.localPosition.y + 300f + Mathf.Abs(f) * 0.25f);
			DOTween.To(() => CardTransform.anchoredPosition, delegate(Vector2 v)
			{
				CardTransform.anchoredPosition = v;
			}, new Vector2(CardTransform.anchoredPosition.x, CardTransform.anchoredPosition.y + 10f), 1.85f).SetEase(Ease.OutQuad).SetId("Zoom_" + _card.Id);
			_mIsLockEvent = false;
			ShowHeroReadyAnim(true);
		}

		public override void ReZoom()
		{
			if (!(this == null) && !_cardModel.LockCardTouch && _card.IsZoom)
			{
				_card.IsZoom = false;
				CardTransform.SetParent(RootTransform);
				DOTween.Kill("ReZoom_" + _card.Id);
				DOTween.Kill("Zoom_" + _card.Id);
				CardTransform.localScale = imgNormalScale;
				CardTransform.anchoredPosition = new Vector2(0f, 80f);
				CardTransform.localEulerAngles = Vector3.zero;
				CardTransform.DOLocalMove(new Vector2(0f, 5f), 0.4f).SetEase(Ease.OutQuad).SetId("ReZoom_" + _card.Id);
				ReOrderSibling();
				ResetVal();
			}
		}

		private void ShowHeroReadyAnim(bool isShow)
		{
			if (_card.Owner != 0)
			{
				Role role = Singleton<PvpSceneModel>.Ref().GetRole(_card.OwnerCellId);
				if (role != null && role.heroPos != null)
				{
					role.heroPos.ShowReadyFx1(isShow);
				}
			}
		}

		private void ExitCard(params object[] param)
		{
			if (this == null)
			{
				UITools.RemoveMessage("PVP.CardEvent.CardPowerHide", CardPowerHide);
			}
			else if (_mIsZoom)
			{
				DOTween.Kill("ReZoom_" + _card.Id);
				DOTween.Kill("Zoom_" + _card.Id);
				DOTween.Kill("CardDragEffect");
				_card.IsZoom = false;
				CardTransform.SetParent(RootTransform);
				CardTransform.localScale = imgNormalScale;
				CardTransform.localPosition = new Vector2(0f, 5f);
				CardTransform.localEulerAngles = Vector3.zero;
				ResetVal();
			}
		}

		protected override int ResetMaxAngle(int num)
		{
			if (num > 3)
			{
				return maxAngle;
			}
			if (num == 3)
			{
				return (int)((float)maxAngle * 0.9f);
			}
			if (num < 2)
			{
				return maxAngle;
			}
			return (int)((float)maxAngle * 0.7f);
		}

		public override void PlayRemoveOverfollCardEffect(Transform effectTransform, TeamType eType, Action callback)
		{
			CardDispearAnim(LoadConfigMgr.GetResourceCode(PvpCardModel.CardDestructionEffectPath), effectTransform, 1f);
			PlayRemoveCardAnim(eType, callback, 0.55f);
		}

		public override void PlaySpecialRemoveCardAnim(int curCardIndex, int CardCount, Transform effectTransform, TeamType eType, Action callback)
		{
			Singleton<PvpCardController>.Ref().LockTouchCard();
			Singleton<PvpCardController>.Ref().LockTouchDrag();
			DOTween.Sequence().SetDelay(0.65f).Insert(0.65f, RootTransform.DOAnchorPosY(RootTransform.anchoredPosition.y + 200f, 0.5f)).SetEase(Ease.OutQuad)
				.OnComplete(delegate
				{
					CardDispearAnim(LoadConfigMgr.GetResourceCode(PvpCardModel.CardDestructionEffectPath), effectTransform, 1f);
					PlayRemoveCardAnim(eType, callback, 0.55f);
					Singleton<PvpCardController>.Ref().UnLockTouchCard();
					Singleton<PvpCardController>.Ref().UnLockTouchDrag();
				})
				.OnKill(delegate
				{
					Singleton<PvpCardController>.Ref().UnLockTouchCard();
					Singleton<PvpCardController>.Ref().UnLockTouchDrag();
				});
		}

		public override void PlayRemoveCardWithEffectAnim(string stateType, Transform effectTransform, TeamType eType, Action callback)
		{
			if (stateType == "LE115")
			{
				CardDispearAnim(LoadConfigMgr.GetResourceCode(PvpCardModel.CardDestructionEffectPath), effectTransform, 1.3f);
				PlayRemoveCardAnim(eType, callback, 0.55f);
			}
			else
			{
				// The original calls the (private) base GetCardDispearPrefabPath() and the string overload; this public overload
				// does exactly that.
				CardDispearAnim(effectTransform, 1.3f);
				PlayRemoveCardAnim(eType, callback);
			}
		}

		public override void PlayFlopCardAnim(RectTransform cardEffectArea, Action callback)
		{
			AudioMgr.PlayEffect(UIPlaySound.CommonSoundType.ShowCard.ToString());
			Vector3 animPlayCardMyTeamPos = AnimPlayCardMyTeamPos;
			ResetCardPower();
			RefreshCardDesc();
			PlayCardAnim(cardEffectArea, animPlayCardMyTeamPos, 0.3f, Ease.OutQuad, 1f, callback);
		}

		public void PlayCardAnim(Transform tran, Vector3 flyToPos, float fFlyTime, Ease ease, float fDisplayTime, Action callback)
		{
			DOTween.Kill("playSortCardAnim_" + _card.Id);
			Sequence sequence = DOTween.Sequence();
			sequence.Append(base.transform.DOLocalRotate(Vector3.zero, 0f));
			sequence.Append(DOTween.Sequence().Insert(0f, base.transform.DOMove(flyToPos, fFlyTime).SetEase(ease)).Insert(0f, base.transform.DOScale(Vector3.one * AnimPlayCardScale, fFlyTime).SetEase(ease)));
			sequence.Append(DOTween.Sequence().PrependInterval(fDisplayTime).AppendCallback(delegate
			{
				IsFly = false;
				if (PvpBuffController.CheckBuffByTypesJustOne(_card.Buffs, "LE115"))
				{
					CardDispearAnim(LoadConfigMgr.GetResourceCode(PvpCardModel.CardDestructionEffectPath), tran, 2.4f);
				}
				else
				{
					CardDispearAnim(tran, 2.4f);
				}
				callback?.Invoke();
			}));
		}

		public override void AnimDrag(RectTransform rect, PointerEventData eventData)
		{
			IsAnimDrag = true;
			AnimTryDrag(rect, eventData);
			RunDragEffect(true);
			SetTutorialUseCardTips(Singleton<TutorialController>.Ref().IsNewbie);
		}

		public override void AnimTryDrag(RectTransform rect, PointerEventData eventData)
		{
			SetSibling();
			DOTween.Kill("ResetMoveAnim_" + _card.Id);
			Vector2 position = eventData.position;
			Vector2 v = position - _mLastMousePos;
			_mLastMousePos = position;
			if (RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, position, eventData.enterEventCamera, out var localPoint))
			{
				_mMovePos = new Vector3(localPoint.x, localPoint.y, 5f);
				Sequence sequence = DOTween.Sequence().SetId("CardDragEffect");
				sequence.Append(base.transform.DOLocalMove(_mMovePos, _cardDragTime).SetEase(_easeCardDragTime));
				sequence.Insert(0f, base.transform.DOScale(new Vector3(0.4f, 0.4f, 0.4f), _cardDragTime).SetEase(_easeCardDragTime));
				AnimCardDragEffect(v);
			}
			RunDragEffect(false);
		}

		public override void AnimMoveToCenter(RectTransform myCardArea, RectTransform arrwoArea, Action callback = null)
		{
			DOTween.Kill("ResetMoveAnim_" + _card.Id);
			DOTween.Kill("playSortCardAnim_" + _card.Id);
			DOTween.Kill("CardDragEffect");
			RootTransform.SetParent(arrwoArea);
			DOTween.Sequence().Insert(0f, RootTransform.DORotate(Vector3.one, 0.2f)).Insert(0f, RootTransform.DOScale(Vector3.one * 0.4f, 0.2f)).Insert(0f, RootTransform.DOLocalMove(new Vector3(0f, -280f, 0f), 0.2f))
				.SetEase(Ease.OutExpo)
				.SetId("AnimMoveToCenter")
				.OnComplete(delegate
				{
					callback?.Invoke();
				});
			myCardArea.localScale = Vector3.one * 0.5f;
			float width = myCardArea.rect.width;
			float num = (width - myCardArea.rect.width * 0.5f) * 0.5f;
			float height = myCardArea.rect.height;
			float y = (height + myCardArea.rect.height * -0.5f) * -0.5f;
			myCardArea.localPosition = new Vector3(0f - num, y, 0f);
		}

		public override void AnimMoveToCenterReverse(RectTransform myCardArea, RectTransform arrwoArea, Action callback = null, Action callback2 = null)
		{
			DOTween.Kill("AnimMoveToCenter");
			myCardArea.localScale = Vector3.one;
			RootTransform.SetParent(myCardArea);
			myCardArea.localPosition = Vector3.zero;
			Reset(callback2);
			callback?.Invoke();
		}

		public void AnimCardDragEffect(Vector2 v2)
		{
			Vector3 zero = Vector3.zero;
			zero = new Vector3(v2.y % _maxDragAngle, (0f - v2.x) % _maxDragAngle, 0f);
			base.transform.DOLocalRotate(zero, _dragAngleTime).SetEase(_easeDragAngleTime).SetId("CardDragEffect")
				.OnComplete(delegate
				{
					base.transform.DOLocalRotate(Vector3.zero, _dragAngleTime).SetEase(_easeDragAngleTime).SetId("CardDragEffect");
				});
		}

		private void InitFxAdd()
		{
			if (_card == null)
			{
				return;
			}
			Role role = Singleton<PvpSceneModel>.Ref().GetRole(_card.OwnerCellId);
			if (role == null || role.Buffs == null)
			{
				return;
			}
			foreach (State buff in role.Buffs)
			{
				if (FxAdd(buff))
				{
					break;
				}
			}
		}

		public override bool FxAdd(State buff)
		{
			return false;
		}

		public override void FxRm(State buff)
		{
			if (_card.StateEffectObjOnly != null)
			{
				_card.StateEffectObjOnly.DoRecycle();
				_card.StateEffectObjOnly = null;
			}
		}

		public void ShowForbidCardFx(string tips)
		{
			AnimCardPrompts.SetTrigger("play");
			TextCardPrompts.text = tips;
		}

		private void CheckInitCard()
		{
			if (_card.Cety == CardEventType.InitCardBegin)
			{
				OutLineEffect.SetActive(true);
			}
			else
			{
				OutLineEffect.SetActive(false);
			}
		}

		public override void DoReplaceCard(Card newCard)
		{
			_card = newCard;
			FxRmLE113();
			FxRm150018();
			RefreshSkillConfigData();
			RefreshCardImg();
			RefreshCard();
			CreateKeyWordItem();
			ChangeCardPower();
			ClearKeyWordItem();
			CreateKeyWordItem();
			if (IsAnimDrag && _cardModel.SelectCard != null && _cardModel.SelectCard.Id.Equals(_card.Id))
			{
				_card.IsError = true;
				_card.ServerReplaceCard = false;
				_cardModel.SelectCard = _card;
				UITools.DispatchMessage("RoleEvent.CardReplaceEvent", Array.Empty<object>());
			}
			SetTalent(_card);
		}

		public override void DoTimeOutReset()
		{
			_isTimeOutReset = true;
			Reset();
			OutLineEffect.SetActive(false);
		}

		public override void ResetVal()
		{
			_card.IsError = false;
			IsAnimDrag = false;
			_mIsZoom = false;
			_mIsLockEvent = false;
			HideShowKeyWordTip();
			SetTutorialManaTips(false);
			SetTutorialUseCardTips(false);
			ShowHeroReadyAnim(false);
		}

		private void SetSibling()
		{
			// PORT?: the original null-checks _card here (throws when it is null) but reads nothing from it.
			_ = _card.Id;
			base.gameObject.transform.SetAsLastSibling();
		}

		public void ReOrderSibling()
		{
			Singleton<PvpNCardController>.Ref().ReOrderCardSibling(TeamType.My);
		}

		private void OnTurnEvent(object[] param)
		{
			RefreshCard();
		}

		private void CardPowerFull(params object[] param)
		{
			if (_card.Cety == CardEventType.InitCardBegin || _card.Cety == CardEventType.InitCardFinish)
			{
				return;
			}
			_mIsLockEvent = false;
			if (this == null)
			{
				UITools.RemoveMessage(CardEvent.CardPowerFull, CardPowerFull);
			}
			else
			{
				if (!_pvpSceneModel.CheckTurnMe())
				{
					return;
				}
				Role role = Singleton<PvpSceneModel>.Ref().GetRole(_card.Owner, Singleton<PvpSceneModel>.Ref().MyTeamIndex);
				bool flag;
				if (_card.CardOwnerDie)
				{
					flag = false;
				}
				else if (PvpBuffController.GetStateTypeCount(_card.Buffs, "LE101") > 0)
				{
					flag = true;
				}
				else if (role != null && (_card.CfgSkillType == 1 || _card.Cfg.skill_type_extra == 1) && role.GetStateTypeCount("LE23") > 0)
				{
					flag = false;
				}
				else if (role != null && _card.CfgSkillType != 1 && role.GetStateTypeCount("LE24") > 0)
				{
					flag = false;
				}
				else if (PvpBuffController.GetStateTypeCount(_card.Buffs, "LE106") > 0)
				{
					flag = false;
				}
				else if (_pvpSceneModel.halfRoundNum == -1)
				{
					flag = false;
				}
				else if (PvpScene.Instance != null && PvpScene.Instance.GetState() == PvpScene.SceneState.Pause)
				{
					flag = false;
				}
				else
				{
					flag = _pvpSceneModel.GetPower() >= _card.Power;
				}
				OutLineEffect.SetActive(flag);
				_card.CanAcion = flag;
			}
		}

		private void CardPowerHide(params object[] param)
		{
			_mIsLockEvent = false;
			OutLineEffect.SetActive(false);
		}

		private void RunDragEffect(bool isShow)
		{
			DragEffect.SetActive(isShow);
			OutLineEffect.SetActive(!isShow);
		}

		private void OnCardTiredEvent(params object[] param)
		{
			RefreshCardDesc();
		}

		private void OnCardOwnerDieEvent(object[] param)
		{
			if (param[0] is string text && text.Equals(_card.OwnerCellId))
			{
				_card.CardOwnerDie = true;
				CardPowerFull(Array.Empty<object>());
				ResetNoAnim();
			}
		}

		private static string[] PowerStateTypes(Card card)
		{
			return new string[4]
			{
				StateType.AddSuffix("LE13", 0),
				StateType.AddSuffix("LE13", card.CfgSkillType),
				StateType.AddSuffix("LE14", 0),
				StateType.AddSuffix("LE14", card.CfgSkillType)
			};
		}

		private void UpdateRoleBuffEvent(params object[] param)
		{
			StateEventInfo stateEventInfo = param[0] as StateEventInfo;
			if (!(param[1] is State state) || stateEventInfo == null || stateEventInfo.defender == null || !stateEventInfo.defender.CellId.Equals(_card.OwnerCellId))
			{
				return;
			}
			if (_card.MagicCardType != null && _card.MagicCardType.ContainsKey(state.StateCfgId))   // REVIVAL: the text changes with it (StateCardText)
			{
				RefreshCard();
				CardPowerFull(Array.Empty<object>());
				if (stateEventInfo.actionType == StateActionType.Add)
				{
					PlayCardScaleAnim();
				}
			}
			if (PvpBuffController.CheckBuffByTypesJustOne(state, PowerStateTypes(_card)))
			{
				ChangeCardPower();
			}
			else if (PvpBuffController.CheckBuffByTypesJustOne(state, "LE113"))
			{
				if (stateEventInfo.actionType == StateActionType.Del)
				{
					FxRmLE113();
				}
				else if (stateEventInfo.actionType == StateActionType.Add)
				{
					FxLE113();
				}
			}
		}

		private void UpdateTeamBuffEvent(params object[] param)
		{
			State buff = param[1] as State;
			if (PvpBuffController.CheckBuffByTypesJustOne(buff, PowerStateTypes(_card)))
			{
				ChangeCardPower();
			}
		}

		private void UpdateBuffEvent(params object[] param)
		{
			StateEventInfo stateEventInfo = param[0] as StateEventInfo;
			if (param[1] is State state && stateEventInfo != null && _card.Id.Equals(stateEventInfo.OwnerId) && !PvpBuffController.CheckBuffByTypesJustOne(state, "LE115"))
			{
				if (PvpBuffController.CheckBuffByTypesJustOne(state, PowerStateTypes(_card)))
				{
					ChangeCardPower();
					return;
				}
				RefreshCard();
				CardPowerFull(Array.Empty<object>());
				PlayCardScaleAnim();
			}
		}

		private void ChangeCardPower()
		{
			if (_cfgSkill.skill_type != 1 && _cfgSkill.skill_type != 3 && _cfgSkill.skill_type != 5)
			{
				int newVal = _cardBuffController.ResetCardPower(_card, TeamType.My);
				ChangeColor(_card.ServerPower, newVal);
				PlayCardPowerAnim(_card.Power);
			}
			CardPowerFull(Array.Empty<object>());
		}

		private void ResetCardPower()
		{
			int num = 0;
			if (_cfgSkill.skill_type != 1 && _cfgSkill.skill_type != 3 && _cfgSkill.skill_type != 5)
			{
				num = _cardBuffController.ResetCardPower(_card, TeamType.My);
				ChangeColor(_card.ServerPower, num);
				UiPower.text = num.ToString();
			}
		}

		private void PlayCardPowerAnim(int num)
		{
			UITools.PlayTextChangeScaleAnim(UiPower, num);
		}

		private void PlayCardScaleAnim()
		{
			if (!_mIsZoom)
			{
				DOTween.Sequence().Append(CardTransform.DOScale(1.3f, 0.5f)).Append(CardTransform.DOScale(1f, 0.3f))
					.SetEase(Ease.InOutExpo);
			}
		}

		public void SendCardSort(SortCardType ty = SortCardType.Auto)
		{
			if (!CheckCardSortAnimPlaying())
			{
				Singleton<PVPCardSortController>.Ref().SendSortCardData(_card.Id, ty);
			}
		}

		private void DelayShowKeyWordTip(float delay = 0.5f)
		{
			if (!CheckCardSortAnimPlaying())
			{
				if (_CoroutineDelayShowKeyWordTip != null)
				{
					StopCoroutine(_CoroutineDelayShowKeyWordTip);
				}
				_CoroutineDelayShowKeyWordTip = StartCoroutine(IShowKeyWordTip(delay));
			}
		}

		private void HideShowKeyWordTip()
		{
			if (_CoroutineDelayShowKeyWordTip != null)
			{
				StopCoroutine(_CoroutineDelayShowKeyWordTip);
			}
			_keyWordTip.SetActive(false);
		}

		private IEnumerator IShowKeyWordTip(float delay)
		{
			yield return new WaitForSeconds(delay);
			RefreshKeyWordTip();
			bool tutorialManaTips = Singleton<TutorialController>.Ref().IsNewbie && _card.CfgSkillType != 1 && _card.CfgSkillType != 5 && _card.CfgSkillType != 9;
			SetTutorialManaTips(tutorialManaTips);
			UITools.DispatchMessage("CardEvent.ShowKeyWord", _cardModel.LastEnterCard);
			yield return null;
		}

		private void CreateKeyWordTip()
		{
			if (_keyWordTip == null)
			{
				_keyWordTip = UITools.LoadPrefab(LoadConfigMgr.GetResourceCode("UI_Common_Card_Tips"));
			}
			_keyWordTip.SetActive(false);
			ChangeTipDirection();
			CreateKeyWordItem();
		}

		private void CreateKeyWordItem()
		{
			CreteKeyWorldRoleInfo();
			if (_cfgSkill == null)
			{
				return;
			}
			List<int> keyWords = _cfgSkill.GetKeyWords();
			if (keyWords == null)
			{
				return;
			}
			Cfg_KeyWord_JsonReader cfg_KeyWord_JsonReader = Singleton<CfgMgr>.Ref().GetFile("Cfg_KeyWord_Json.json") as Cfg_KeyWord_JsonReader;
			foreach (int item in keyWords)
			{
				Cfg_KeyWord_JsonData value = null;
				cfg_KeyWord_JsonReader.DataInFile.TryGetValue(item, out value);
				if (value != null)
				{
					BattleCardTipItem battleCardTipItem = UxShareManager.CreateShareUI<BattleCardTipItem>("UICardTipItem", _keyWordTip.transform);
					battleCardTipItem.FillUI(value.name, value.image, value.desc);
					battleCardTipItem.Refresh();
					_tipItems.Add(battleCardTipItem);
				}
			}
		}

		private void CreteKeyWorldRoleInfo()
		{
			string text = "";
			string resourceCode = LoadConfigMgr.GetResourceCode("UI_Common_CardTypeBg");
			string colorStr = "#ffffff";
			string name = text;
			Role role;
			switch (_card.CfgSkillType)
			{
			case 2:
			case 3:
			case 4:
				role = Singleton<PvpSceneModel>.Ref().GetRole(_card.OwnerCellId);
				if (role != null)
				{
					text = role.Cfg.career_icon;
					name = role.Name + ":" + LanguageMgr.LanguageUI("ui_battle_34");
					colorStr = Constant.ColorList16[role.Cfg.heroType - 1];
				}
				break;
			case 1:
				role = Singleton<PvpSceneModel>.Ref().GetRole(_card.OwnerCellId);
				if (role != null)
				{
					text = role.Cfg.career_icon;
					name = role.Name + ":" + LanguageMgr.LanguageUI("ui_battle_35");
					colorStr = Constant.ColorList16[role.Cfg.heroType - 1];
				}
				break;
			case 5:
			case 9:
				text = LoadConfigMgr.GetResourceCode("UI_Common_IconTool");
				name = "<color=#c7c4c3>" + LanguageMgr.LanguageUI("ui_battle_37") + "</color>";
				colorStr = "#6b625f";
				break;
			case 8:
				role = Singleton<PvpSceneModel>.Ref().GetRole(_card.OwnerCellId);
				if (role != null)
				{
					text = GetEquipColorIcon(role.Cfg.heroType);
					name = string.Concat("<color=#ebe7e6>", role.Name, ":", LanguageMgr.LanguageUI("ui_battle_36"), "</color>");
					colorStr = Constant.ColorList16[role.Cfg.heroType - 1];
				}
				break;
			}
			BattleCardTipItem battleCardTipItem = UxShareManager.CreateShareUI<BattleCardTipItem>("UICardTipItem", _keyWordTip.transform);
			battleCardTipItem.FillUI(name, text, "");
			battleCardTipItem.RefreshTitleBg(resourceCode, colorStr);
			battleCardTipItem.Refresh();
			_tipItems.Add(battleCardTipItem);
		}

		private string GetEquipColorIcon(int heroType)
		{
			string key;
			switch (heroType)
			{
			case 1:
				key = "UI_Common_EquipIconYellow";
				break;
			case 2:
				key = "UI_Common_EquipIconRed";
				break;
			case 3:
				key = "UI_Common_EquipIconblue";
				break;
			case 4:
				key = "UI_Common_EquipIconGreen";
				break;
			case 5:
				key = "UI_Common_EquipIconPurple";
				break;
			default:
				key = string.Empty;
				break;
			}
			return LoadConfigMgr.GetResourceCode(key);
		}

		private void ClearKeyWordItem()
		{
			_tipItems.ForEach(delegate(BattleCardTipItem t)
			{
				t.DoRecycle();
			});
			_tipItems.Clear();
		}

		private void RefreshKeyWordTip()
		{
			ChangeTipDirection();
			_keyWordTip.SetActive(true);
			foreach (BattleCardTipItem tipItem in _tipItems)
			{
				tipItem.Refresh();
			}
		}

		private void ChangeTipDirection()
		{
			float x = base.transform.localPosition.x;
			_keyWordTip.transform.SetParent((x > 0f) ? PanelTipLeft : PanelTipRight);
			_keyWordTip.transform.localScale = Vector3.one;
			_keyWordTip.transform.localPosition = Vector3.zero;
			_keyWordTip.transform.localEulerAngles = Vector3.zero;
		}

		private void HideTutorialTips()
		{
			SetTutorialManaTips(false);
			SetTutorialUseCardTips(false);
		}

		private void SetTutorialManaTips(bool active)
		{
			if (TutorialManaTips != null && TutorialManaTips.activeSelf != active)
			{
				TutorialManaTips.SetActive(active);
			}
		}

		private void SetTutorialUseCardTips(bool active)
		{
			if (TutorialUseCardTips != null && TutorialUseCardTips.activeSelf != active)
			{
				TutorialUseCardTips.SetActive(active);
			}
		}
	}
}
