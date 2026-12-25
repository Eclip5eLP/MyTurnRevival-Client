// Ported from the 2.1 arm64 build (Game.UI.Logic.PvpRoleClick incl. <>c, written as the lambdas it was compiled from).
// All methods ported; 0.9 / 0.3 (touch scale) read from the .so.
// Revival: none needed (touch input on phones, mouse elsewhere, exactly as the original decides by platform).
using System;
using System.Collections.Generic;
using DG.Tweening;
using Game.Controller;
using Game.Manager;
using Game.Model.PVP;
using Game.UI.UIMgr;
using Tools;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Game.UI.Logic
{
	public class PvpRoleClick : MonoBehaviour
	{
		public PvpFightRoot fightRoot;

		private PvpCardModel _cardModel;

		public EventSystem eventSystem;

		private Camera _MainCam;

		private int _lastTouchObjectID;

		private bool _ignoreTouch;

		private Transform _lastTouchActor;

		private void Awake()
		{
			_cardModel = Singleton<PvpCardModel>.Ref();
		}

		private void Start()
		{
			_MainCam = PvpScene.Instance.SceneCamera;
		}

		private void Update()
		{
			if (Application.platform == RuntimePlatform.IPhonePlayer || Application.platform == RuntimePlatform.Android)
			{
				DoPhoneUpdate();
			}
			else
			{
				DoWindowUpdate();
			}
		}

		private void DoPhoneUpdate()
		{
			Transform actor = null;
			Transform upActor = null;
			Touch[] touches = Input.touches;
			for (int i = 0; i < touches.Length; i++)
			{
				Touch touch = touches[i];
				if (Input.touchCount < 1)
				{
					continue;
				}
				if (Input.GetTouch(0).phase == TouchPhase.Began)
				{
					if (CheckGuiRaycastObjects())
					{
						_lastTouchObjectID = 0;
						_ignoreTouch = true;
						continue;
					}
					_ignoreTouch = false;
					Ray ray = _MainCam.ScreenPointToRay(touch.position);
					_lastTouchObjectID = GetColliderObjectID(ray, out actor);
					DoTouchDownScaleAnim(actor);
				}
				else if (Input.GetTouch(0).phase == TouchPhase.Ended && !_ignoreTouch)
				{
					Ray ray2 = _MainCam.ScreenPointToRay(touch.position);
					int colliderObjectID = GetColliderObjectID(ray2, out upActor);
					DoTouchUpScaleAnim();
					if (_lastTouchObjectID == colliderObjectID)
					{
						DoRayHit(ray2);
					}
				}
			}
		}

		private void DoWindowUpdate()
		{
			Transform actor = null;
			Transform upActor = null;
			if (Input.GetMouseButtonDown(0))
			{
				if (CheckGuiRaycastObjects())
				{
					_lastTouchObjectID = 0;
					_ignoreTouch = true;
					return;
				}
				_ignoreTouch = false;
				Ray ray = _MainCam.ScreenPointToRay(Input.mousePosition);
				_lastTouchObjectID = GetColliderObjectID(ray, out actor);
				DoTouchDownScaleAnim(actor);
			}
			else if (Input.GetMouseButtonUp(0) && !_ignoreTouch)
			{
				Ray ray2 = _MainCam.ScreenPointToRay(Input.mousePosition);
				int colliderObjectID = GetColliderObjectID(ray2, out upActor);
				DoTouchUpScaleAnim();
				if (_lastTouchObjectID == colliderObjectID)
				{
					DoRayHit(ray2);
				}
			}
		}

		private void DoTouchDownScaleAnim(Transform actor)
		{
			if (!(actor == null))
			{
				_lastTouchActor = actor;
				// The original keeps the actor's localPosition.z as the z scale.
				actor.DOScale(new Vector3(0.9f, 0.9f, actor.localPosition.z), 0.3f).SetEase(Ease.OutExpo);
			}
		}

		private void DoTouchUpScaleAnim()
		{
			if (!(_lastTouchActor == null))
			{
				Transform transform = _lastTouchActor.transform;
				transform.DOScale(new Vector3(1f, 1f, transform.localPosition.z), 0.3f).SetEase(Ease.OutExpo);
			}
		}

		private int GetColliderObjectID(Ray ray, out Transform actor)
		{
			actor = null;
			int id = CheckBoxCollider2DReturn(ray, fightRoot.MyAllTarget);
			if (id != 0)
			{
				return id;
			}
			id = CheckBoxCollider2DReturn(ray, fightRoot.OtherAllTarget);
			if (id != 0)
			{
				return id;
			}
			id = CheckBoxCollider2DReturn(ray, fightRoot.OtherRandomTarget);
			if (id != 0)
			{
				return id;
			}
			int result = 0;
			HeroPos[] heroPositions = fightRoot.heroPositions;
			for (int i = 0; i < heroPositions.Length; i++)
			{
				HeroPos heroPos = heroPositions[i];
				if (!(heroPos.heroCollider == null) && !(heroPos.Actor == null) && heroPos.heroCollider.bounds.IntersectRay(ray))
				{
					result = heroPos.GetInstanceID();
					actor = heroPos.Actor.spriteRenderer.transform;
				}
			}
			return result;
		}

		private void DoRayHit(Ray ray)
		{
			if (!Singleton<PvpCardController>.Ref().CheckGameFinish())
			{
				if (HasSelectSuperSkill())
				{
					DoSuperSkillRayHit(ray);
				}
				else if (HasDirectivitySkill())
				{
					DoDirectivitySkill(ray);
				}
				else if (HasChooseCard())
				{
					DoChooseCardRayHit(ray);
				}
				else
				{
					DoHeroTipsRayHit(ray);
				}
			}
		}

		private void DoHeroTipsRayHit(Ray ray)
		{
			if (Singleton<PvpChooseCardController>.Ref().IsShowChooseLayer() || Singleton<PvpCardController>.Ref().CheckLockCardTouch() || (_cardModel.CurDragState != DragState.None && _cardModel.CurDragState != DragState.DragEnd))
			{
				return;
			}
			int index = CheckIsRayHit(ray);
			if (index != -1)
			{
				ShowHeroInfoTipsDialog(fightRoot.heroPositions[index].bindRole);
			}
		}

		private void ShowHeroInfoTipsDialog(Role role)
		{
			Intent intent = new Intent(LayerType.UIBattleRoleInfoTips);
			intent.SetAction(Intent.ACTION_ANIM_NONE | Intent.ACTION_BG_NONE | Intent.ACTION_TOUCH_CLOSE);
			Bundle bundle = new Bundle();
			bundle.PutObject("role", role);
			intent.PutExtras(bundle);
			LayerManager.ShowLayer(intent);
		}

		private void DoSuperSkillRayHit(Ray ray)
		{
			CardType outCardType = CardType.Null;
			if (Singleton<PvpCardController>.Ref().CheckLockCardTouch())
			{
				return;
			}
			if (CheckIsRayHitSuperSkill(ray, out outCardType))
			{
				DoSuperSkill();
				fightRoot.PlaySuperSkillTargetEnd(outCardType);
				return;
			}
			int index = CheckIsRayHit(ray, true);
			if (index != -1)
			{
				Role bindRole = fightRoot.heroPositions[index].bindRole;
				bindRole.heroPos.PlayHeroTargetEnd();
				DoSuperSkill(bindRole);
			}
			else
			{
				DoCancelSuperSkill();
			}
		}

		private int CheckBoxCollider2DReturn(Ray ray, BoxCollider2D box)
		{
			if (box.transform.childCount >= 1)
			{
				Transform child = box.transform.GetChild(0);
				if (child != null && child.gameObject.activeSelf && box.bounds.IntersectRay(ray))
				{
					return box.GetInstanceID();
				}
			}
			return 0;
		}

		private bool CheckBoxCollider2D(Ray ray, BoxCollider2D box)
		{
			if (box.transform.childCount >= 1)
			{
				Transform child = box.transform.GetChild(0);
				if (child != null && child.gameObject.activeSelf)
				{
					return box.bounds.IntersectRay(ray);
				}
			}
			return false;
		}

		private bool CheckIsRayHitSuperSkill(Ray ray, out CardType outCardType)
		{
			if (CheckBoxCollider2D(ray, fightRoot.MyAllTarget))
			{
				outCardType = CardType.MyAll;
				return true;
			}
			if (CheckBoxCollider2D(ray, fightRoot.OtherAllTarget))
			{
				outCardType = CardType.OtherAll;
				return true;
			}
			bool hit = CheckBoxCollider2D(ray, fightRoot.OtherRandomTarget);
			outCardType = hit ? CardType.OtherRandom : CardType.Null;
			return hit;
		}

		private int CheckIsRayHit(Ray ray, bool checkActive = false)
		{
			for (int i = 0; i < fightRoot.heroPositions.Length; i++)
			{
				if (fightRoot.heroPositions[i].heroCollider == null || fightRoot.heroPositions[i].Actor == null)
				{
					continue;
				}
				if (checkActive)
				{
					if (CheckBoxCollider2D(ray, fightRoot.heroPositions[i].heroCollider))
					{
						return i;
					}
				}
				else if (fightRoot.heroPositions[i].heroCollider.bounds.IntersectRay(ray))
				{
					return i;
				}
			}
			return -1;
		}

		private bool DoSuperSkill(Role role = null)
		{
			PvpSuperSkillModel.SuperSkill selectSkill = PvpSuperSkillModel.GetSelectSkill();
			if (selectSkill != null)
			{
				DoCancelSuperSkill();
				selectSkill.ExecuteSuperSkill(role);
				return true;
			}
			return false;
		}

		private void DoCancelSuperSkill()
		{
			LayerManager.CloseLayerByName(new Intent(LayerType.UIBattleSuperSkillDialogLayer));
			Singleton<PvpSceneController>.Ref().CancelSuperSkill();
		}

		private bool HasSelectSuperSkill()
		{
			return PvpSuperSkillModel.GetSelectSkill() != null;
		}

		private bool CheckGuiRaycastObjects()
		{
			PointerEventData pointerEventData = new PointerEventData(eventSystem);
			if (Application.platform == RuntimePlatform.IPhonePlayer || Application.platform == RuntimePlatform.Android)
			{
				// The original sets position twice from the first touch here (and pressPosition only for the mouse).
				pointerEventData.position = Input.GetTouch(0).position;
				pointerEventData.position = Input.GetTouch(0).position;
			}
			else
			{
				pointerEventData.pressPosition = Input.mousePosition;
				pointerEventData.position = Input.mousePosition;
			}
			List<RaycastResult> list = new List<RaycastResult>();
			EventSystem.current.RaycastAll(pointerEventData, list);
			if (list.Exists((RaycastResult s) => LayerType.UIBattleSuperSkillDialogLayer.Name.Equals(s.gameObject.name) || LayerType.UIBattleDirectivitySkillDialogLayer.Name.Equals(s.gameObject.name)))
			{
				list.Clear();
			}
			else
			{
				RaycastResult item = list.Find((RaycastResult s) => s.gameObject.name.Equals("PanelTouch"));
				list.Remove(item);
			}
			return list.Count > 0;
		}

		private bool HasChooseCard()
		{
			return _cardModel.GetCurChooseCard() != null;
		}

		private void DoChooseCardRayHit(Ray ray)
		{
			CardType outCardType = CardType.Null;
			if (Singleton<PvpCardController>.Ref().CheckLockCardTouch())
			{
				return;
			}
			if (CheckIsRayHitSuperSkill(ray, out outCardType))
			{
				DoChooseCard();
				return;
			}
			int index = CheckIsRayHit(ray, true);
			if (index != -1)
			{
				DoChooseCard(fightRoot.heroPositions[index].bindRole);
			}
			else
			{
				DoCancelChooseCard();
			}
		}

		private bool DoChooseCard(Role role = null)
		{
			Card curChooseCard = _cardModel.GetCurChooseCard();
			if (curChooseCard == null)
			{
				return false;
			}
			string defcellId = (role == null) ? "" : role.CellId;
			Singleton<PvpChooseCardController>.Ref().ExecuteChooseCard4Effect(curChooseCard, TeamType.My, defcellId);
			ClearChooseCardEffect();
			return true;
		}

		private void ClearChooseCardEffect()
		{
			_cardModel.ClearCurChooseCard();
			Singleton<PvpSceneController>.Ref().ClearAllTargetAction();
			LayerManager.CloseLayerByName(new Intent(LayerType.ChooseCardDialogLayer));
		}

		private void DoCancelChooseCard()
		{
			ClearChooseCardEffect();
			Singleton<PvpChooseCardController>.Ref().ShowMaskDialog();
			Singleton<PvpChooseCardController>.Ref().ShowOrHideChooseCards(TeamType.My, true);
		}

		private bool HasDirectivitySkill()
		{
			return _cardModel.UseDirectivityCard != null;
		}

		private void DoDirectivitySkill(Ray ray)
		{
			if (Singleton<PvpChooseCardController>.Ref().IsShowChooseLayer())
			{
				return;
			}
			int index = CheckIsRayHit(ray, true);
			if (index != -1)
			{
				Role bindRole = fightRoot.heroPositions[index].bindRole;
				if (_cardModel.UseDirectivityCard != null && _cardModel.UseDirectivityCard.CardView != null)
				{
					Singleton<PvpCardController>.Ref().HideAllHeroReadyAction();
					Singleton<PvpSceneController>.Ref().ClearAllTargetAction();
					bindRole.heroPos.PlayHeroTargetEnd();
					_cardModel.UseDirectivityCard.CardView.PlayCard(TeamType.My, bindRole);
					_cardModel.UseDirectivityCard = null;
					DoCancelDirectivitySkill();
				}
			}
			else
			{
				DoCancelDirectivitySkill(true);
			}
		}

		private void DoCancelDirectivitySkill(bool resetCard = false)
		{
			LayerManager.CloseLayerByName(new Intent(LayerType.UIBattleDirectivitySkillDialogLayer));
			if (resetCard)
			{
				UITools.DispatchMessage("CardEvent.CancelDirectivityCardEvent", Array.Empty<object>());
			}
		}

		public void OnClickSuperSkill(Role role)
		{
			Debug.LogWarning("OnClickSuperSkill...");
			if (Singleton<PvpSceneModel>.Ref().IsWatch || Singleton<PvpSceneModel>.Ref().IsTv || Singleton<PvpCardController>.Ref().CheckGameFinish() || LayerType.ChooseCardDialogLayer.Name.Equals(LayerManager.GetCurLayerIntent().LayerType.Name) || Singleton<PvpCardModel>.Ref().GetCurChooseCard() != null || Singleton<PvpCardModel>.Ref().UseDirectivityCard != null || Singleton<PvpSceneModel>.Ref().IsRoundTimeOut)
			{
				return;
			}
			if (!Singleton<PvpSceneModel>.Ref().CheckTurnMe())
			{
				GameManaTips gameManaTips = ToastManage.Play(ToastManage.ToastType.GameManaTips) as GameManaTips;
				if (gameManaTips != null)
				{
					gameManaTips.text.text = LanguageMgr.LanguageUI("ui_battle_10");
				}
			}
			else if (role.Status != RoleStatus.Die)
			{
				if (!role.IsAngerFull())
				{
					AudioMgr.PlayEffect(UIPlaySound.CommonSoundType.UiCardError.ToString());
					GameManaTips gameManaTips2 = ToastManage.Play(ToastManage.ToastType.GameManaTips) as GameManaTips;
					if (gameManaTips2 != null)
					{
						gameManaTips2.text.text = LanguageMgr.LanguageUI("ui_battle_11");
					}
				}
				else if (role.GetStateTypeCount("LE25") != 0)
				{
					AudioMgr.PlayEffect(UIPlaySound.CommonSoundType.UiCardError.ToString());
					GameManaTips gameManaTips3 = ToastManage.Play(ToastManage.ToastType.GameManaTips) as GameManaTips;
					if (gameManaTips3 != null)
					{
						gameManaTips3.text.text = LanguageMgr.LanguageUI("ui_battle_12");
					}
				}
				else
				{
					AudioMgr.PlayEffect(UIPlaySound.CommonSoundType.UiFinalAttack.ToString());
					ShowSelectTarget(role);
				}
			}
		}

		private void ShowSelectTarget(Role role)
		{
			if (Revival.Game.ExChoice.Ask(role)) return;   // REVIVAL
			PvpSuperSkillModel.SetSelectSkill(role.SuperSkillData);
			ShowSuperSkillDialog(role);
			List<Role> list = Singleton<PvpSceneController>.Ref().ShowSuerSkillTargetAction(role.SuperSkillData.SuperSkillCardType, role, true);
			PvpSuperSkillModel.SetSelectTargets(list);
			if (!list.Contains(role))
			{
				list.Add(role);
			}
			PvpSuperSkillModel.SetSelectRoles(list);
			PvpSuperSkillModel.SetRoleLayer();
			Singleton<PvpSceneController>.Ref().ReadySuperSkill(role.CellId);
		}

		private void ShowSuperSkillDialog(Role role)
		{
			Intent intent = new Intent(LayerType.UIBattleSuperSkillDialogLayer);
			intent.SetAction(Intent.ACTION_ANIM_NONE | Intent.ACTION_BG_GRAY | Intent.ACTION_TOUCH_BLOCK);
			Bundle bundle = new Bundle();
			bundle.PutObject("role", role);
			intent.PutExtras(bundle);
			LayerManager.ShowLayer(intent);
		}
	}
}
