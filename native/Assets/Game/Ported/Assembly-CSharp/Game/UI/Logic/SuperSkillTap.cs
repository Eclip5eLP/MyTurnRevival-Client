// Ported from the 2.1 arm64 build (Game.UI.Logic.SuperSkillTap). All methods ported, incl. the ctor initializer
// (_isBtnInteractable = true). OnClickSuperSkill's tail (past the RVA range il2cppdumper gives it) read at 0x10a894c.
using System;
using System.Collections.Generic;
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
	public class SuperSkillTap : MonoBehaviour
	{
		public Button BtnSuperSkill;

		private HeroBarMp _heroBarMp;

		[SerializeField]
		public Animator _superSkillForbitAnim;

		private Role _role;

		private bool _isBtnInteractable = true;

		private void Start()
		{
			UITools.ReceiveMessage("RoleEvent.UpdateAnger", UpdateAngerEvent);
			UITools.ReceiveMessage("RoleEvent.UpdateRoleStatus", UpdateRoleStatus);
			UITools.ReceiveMessage("RoleEvent.UpdateBuff", UpdateBuffEvent);
			CheckEnemyRoleAngerText(_role);
			CheckMyRoleAngerText(_role);
		}

		private void OnDestroy()
		{
			UITools.RemoveMessage("RoleEvent.UpdateAnger", UpdateAngerEvent);
			UITools.RemoveMessage("RoleEvent.UpdateRoleStatus", UpdateRoleStatus);
			UITools.RemoveMessage("RoleEvent.UpdateBuff", UpdateBuffEvent);
		}

		public void Init(Role role, HeroBarMp heroBarMp)
		{
			_role = role;
			_heroBarMp = heroBarMp;
			CheckRoleAnger(role);
		}

		public void MaskTapButton(bool isDie)
		{
			if (isDie)
			{
				BtnSuperSkill.gameObject.SetActive(false);
				_role.CanActionSuperskill = false;
			}
			else
			{
				CheckRoleAnger(_role);
			}
		}

		public void EnableSuperSkillButton(bool enable)
		{
			BtnSuperSkill.enabled = enable;
		}

		private void UpdateAngerEvent(object[] param)
		{
			Role role = param[0] as Role;
			if (role == null || _role == null || !role.CellId.Equals(_role.CellId))
			{
				return;
			}
			CheckRoleAnger(role);
			if (_role.ChangeAnger >= 1)
			{
				bool isMyTeam = PlayerModel.IsMyTeam(_role.TeamId);
				bool isTurnMe = Singleton<PvpSceneModel>.Ref().CheckTurnMe();
				if (((isMyTeam && isTurnMe) || (!isMyTeam && !isTurnMe)) && CheckButtonAll())
				{
					Singleton<HeroVoiceTipsController>.Ref().DoSuperSkillReadyVoice(_role.CellId);
				}
			}
		}

		private void UpdateRoleStatus(object[] param)
		{
			Role role = (Role)param[0];
			if (role.CellId.Equals(_role.CellId))
			{
				_isBtnInteractable = CheckButton();
				CheckEnemyRoleAngerText(_role);
				CheckMyRoleAngerText(_role);
			}
		}

		private void UpdateBuffEvent(object[] param)
		{
			State state = param[1] as State;
			if (state != null && state.Owner.Equals(_role.CellId))
			{
				_isBtnInteractable = CheckButton();
				CheckEnemyRoleAngerText(_role);
				CheckMyRoleAngerText(_role);
			}
		}

		public void RefreshTurn()
		{
			CheckEnemyRoleAngerText(_role);
			CheckMyRoleAngerText(_role);
			if (Singleton<PvpSceneModel>.Ref().CheckTurnMe())
			{
				if (_role.IsAngerFull() && _role.Status == RoleStatus.Alive)
				{
					BtnSuperSkill.gameObject.SetActive(true);
					_isBtnInteractable = CheckButton();
				}
			}
			else
			{
				BtnSuperSkill.gameObject.SetActive(false);
			}
		}

		private bool CheckButton()
		{
			if (PlayerModel.IsMyTeam(_role.TeamId))
			{
				bool result = CheckButtonAll();
				_role.CanActionSuperskill = result;
				return result;
			}
			return false;
		}

		private bool CheckButtonAll()
		{
			if (_role.Status == RoleStatus.Alive && _role.IsAngerFull())
			{
				return _role.GetStateTypeCount("LE25") == 0;
			}
			return false;
		}

		private void CheckRoleAnger(Role role)
		{
			CheckEnemyRoleAngerText(role);
			CheckMyRoleAngerText(role);
			if (Singleton<PvpSceneModel>.Ref().CheckTurnMe() && PlayerModel.IsMyTeam(_role.TeamId))
			{
				if (role.Anger >= role.MaxAnger && _role.Status == RoleStatus.Alive)
				{
					BtnSuperSkill.gameObject.SetActive(true);
				}
				else
				{
					BtnSuperSkill.gameObject.SetActive(false);
				}
				_isBtnInteractable = CheckButton();
			}
		}

		private void CheckEnemyRoleAngerText(Role role)
		{
			if (!PlayerModel.IsMyTeam(role.TeamId))
			{
				if (role.Anger < role.MaxAnger)
				{
					_heroBarMp.MpTextNotFull();
				}
				else
				{
					_heroBarMp.MpTextMax();
				}
			}
		}

		private void CheckMyRoleAngerText(Role role)
		{
			if (!PlayerModel.IsMyTeam(role.TeamId))
			{
				return;
			}
			if (role.Anger < role.MaxAnger)
			{
				_heroBarMp.MpTextNotFull();
			}
			else if (Singleton<PvpSceneModel>.Ref().CheckTurnMe() && CheckButton())
			{
				_heroBarMp.MpTextTouch();
			}
			else
			{
				_heroBarMp.MpTextMax();
			}
		}

		public void OnClickSuperSkill()
		{
			Debug.LogWarning("OnClickSuperSkill...");
			if (Singleton<PvpSceneModel>.Ref().IsWatch || Singleton<PvpSceneModel>.Ref().IsTv)
			{
				return;
			}
			if (Singleton<PvpCardController>.Ref().CheckGameFinish())
			{
				return;
			}
			if (LayerType.ChooseCardDialogLayer.Name.Equals(LayerManager.GetCurLayerIntent().LayerType.Name))
			{
				return;
			}
			if (Singleton<PvpCardModel>.Ref().GetCurChooseCard() != null || Singleton<PvpCardModel>.Ref().UseDirectivityCard != null)
			{
				return;
			}
			if (Singleton<PvpSceneModel>.Ref().IsRoundTimeOut || !PlayerModel.IsMyTeam(_role.TeamId))
			{
				return;
			}
			if (_role.GetStateTypeCount("LE25") != 0)
			{
				AudioMgr.PlayEffect(UIPlaySound.CommonSoundType.UiCardError.ToString(), null, false, true);
				if (!_superSkillForbitAnim.gameObject.activeSelf)
				{
					_superSkillForbitAnim.gameObject.SetActive(true);
				}
				_superSkillForbitAnim.SetTrigger("run");
				GameManaTips tips = ToastManage.Play(ToastManage.ToastType.GameManaTips) as GameManaTips;
				if (tips != null)
				{
					tips.text.text = LanguageMgr.LanguageUI("ui_battle_12");
				}
			}
			else
			{
				if (!_isBtnInteractable)
				{
					return;
				}
				if (!Singleton<PvpSceneModel>.Ref().CheckTurnMe())
				{
					GameManaTips tips = ToastManage.Play(ToastManage.ToastType.GameManaTips) as GameManaTips;
					if (tips != null)
					{
						tips.text.text = LanguageMgr.LanguageUI("ui_battle_10");
					}
				}
				else if (_role.Status != RoleStatus.Die)
				{
					if (_role.IsAngerFull())
					{
						AudioMgr.PlayEffect(UIPlaySound.CommonSoundType.UiFinalAttack.ToString(), null, false, true);
						UITools.DispatchMessage("TutorialController.ClickSuperSkillEvent", Array.Empty<object>());
						ShowSelectTarget();
					}
					else
					{
						AudioMgr.PlayEffect(UIPlaySound.CommonSoundType.UiCardError.ToString(), null, false, true);
						GameManaTips tips = ToastManage.Play(ToastManage.ToastType.GameManaTips) as GameManaTips;
						if (tips != null)
						{
							tips.text.text = LanguageMgr.LanguageUI("ui_battle_11");
						}
					}
				}
			}
		}

		private void ShowSelectTarget()
		{
			if (Revival.Game.ExChoice.Ask(_role)) return;   // REVIVAL
			PvpSuperSkillModel.SetSelectSkill(_role.SuperSkillData);
			List<Role> targets = Singleton<PvpSceneController>.Ref().ShowSuerSkillTargetAction(_role.SuperSkillData.SuperSkillCardType, _role, true);
			PvpSuperSkillModel.SetSelectTargets(targets);
			if (!targets.Contains(_role))
			{
				targets.Add(_role);
			}
			PvpSuperSkillModel.SetSelectRoles(targets);
			PvpSuperSkillModel.SetRoleLayer();
			Singleton<PvpSceneController>.Ref().ReadySuperSkill(_role.CellId);
			ShowSuperSkillDialog();
		}

		private void ShowSuperSkillDialog()
		{
			Intent intent = new Intent(LayerType.UIBattleSuperSkillDialogLayer);
			intent.SetAction(Intent.ACTION_ANIM_NONE | Intent.ACTION_BG_GRAY | Intent.ACTION_TOUCH_BLOCK);
			Bundle bundle = new Bundle();
			bundle.PutObject("role", _role);
			intent.PutExtras(bundle);
			LayerManager.ShowLayer(intent);
		}
	}
}
