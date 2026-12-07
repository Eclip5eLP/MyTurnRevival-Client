// Ported from the 2.1 arm64 build (Game.Controller.BattleReconnectController incl. <>c__DisplayClass15_0 as a lambda).
// All methods ported, .cctor and ctor included. Revival: none needed (the reconnect itself goes through the game's own
// network path; this class only rebuilds the battle scene from response1111).
using System;
using System.Collections.Generic;
using Game.Model;
using Game.Model.PVP;
using Game.UI.Logic;
using Game.UI.UIMgr;
using Protocol;
using Tools;
using UnityEngine;

namespace Game.Controller
{
	public class BattleReconnectController
	{
		public static readonly string DisconnectEvent = "BattleReconnectController.DisconnectEvent";

		public const string ReconnectEvent = "BattleReconnectController.ReconnectEvent";

		public static readonly string AccountErrorEvent = "BattleReconnectController.AccountErrorEvent";

		public const string ReconnectTimeOutEvent = "BattleReconnectController.ReconnectTimeOutEvent";

		public const string BattleNotExistEvent = "BattleReconnectController.BattleNotExistEvent";

		// REVIVAL: response1111.pid when the first turn has not started (the starting hands are still being exchanged or swapped): its
		// TurnEvent follows. Without it the player going first could play cards at once, before the swap and the "your turn".
		public const int BeforeFirstTurn = 1;

		private PvpSceneModel _pvpSceneModel;

		private bool _beforeFirstTurn;

		public BattleReconnectController()
		{
			_pvpSceneModel = Singleton<PvpSceneModel>.Ref();
		}

		public bool IsBattleScene()
		{
			return GameSceneManager.Instance.CurSceneType() == SceneType.PVPScene;
		}

		public void DoBattleReconnect(response1111 response)
		{
			ClearFight();
			_beforeFirstTurn = response.Pid == BeforeFirstTurn;
			Singleton<PvpSceneModel>.Ref().Init(response);
			if (!Singleton<PvpInitCardController>.Ref().CheckInitSelectCard())
			{
				InitRoundTime(response);
				InitTurnRound(response);
			}
			if (IsBattleScene())
			{
				RefreshBattle();
			}
			else
			{
				Singleton<PvpSceneController>.Ref().StartBattle(RefreshBattle);
			}
		}

		public void RefreshBattle()
		{
			Singleton<PvpSceneController>.Ref().CancelSuperSkill();
			Singleton<PvpNCardController>.Ref().Start();
			InitRoles();
			InitRoleBuffs();
			InitCard(TeamType.Other);
			if (Singleton<PvpInitCardController>.Ref().CheckInitSelectCard())
			{
				UITools.DispatchMessage("RoleEvent.OnReConnectInitCard");
				return;
			}
			InitCard(TeamType.My);
			if (_beforeFirstTurn)
			{
				UITools.DispatchMessage("RoleEvent.OnReConnectInitTurn", true);
				return;
			}
			UITools.DispatchMessage("RoleEvent.OnReConnectInitTurn");
			Singleton<PvpNCardController>.Ref().DoEnableSkillAction();
		}

		private void ClearFight()
		{
			if (PvpScene.Instance != null && PvpScene.Instance.BattleBg != null)
			{
				PvpScene.Instance.BattleBg.enabled = true;
			}
			Singleton<PvpSceneController>.Ref().ClearAllTargetAction();
			Singleton<PvpNCardController>.Ref().ClearCardArea();
			Singleton<PvpHistoryCardController>.Ref().ClearHistoryCardArea();
			_pvpSceneModel.ClearAllBattle();
			Singleton<FightController>.Ref().ExitFight();
			Singleton<PvpInitCardController>.Ref().ClearInitCard();
		}

		private void InitTurnRound(response1111 response)
		{
			bool flag = PlayerModel.IsMyTeam(response.Teamid);
			Singleton<PvpSceneModel>.Ref().RoundNum = response.RoundIdx;
			Singleton<PvpSceneModel>.Ref().halfRoundNum = response.RoundIdx * 2 + ((!flag) ? 1 : 0);
			Singleton<PvpSceneModel>.Ref().SetTurnMe(flag && !_beforeFirstTurn);
			if (flag && !_beforeFirstTurn)
			{
				Singleton<PvpCardController>.Ref().UnLockTouchDrag();
				Singleton<PvpCardController>.Ref().UnLockTouchCard();
			}
		}

		private void InitRoundTime(response1111 response)
		{
			string teamid = response.Teamid;
			int roundEndTime = response.RoundEndTime;
			Singleton<PvpSceneModel>.Ref().SetRoundTimeOut(teamid, roundEndTime);
			UITools.DispatchMessage("RoleEvent.RoundTimer", teamid, roundEndTime);
		}

		private void InitRoles()
		{
			PvpFightRoot fightRoot = PvpScene.Instance.fightRoot;
			Team[] teamList = _pvpSceneModel.teamList;
			for (int i = 0; i < teamList.Length; i++)
			{
				Team team = teamList[i];
				Game.Model.PVP.Role[] roles = team.Roles;
				for (int j = 0; j < roles.Length; j++)
				{
					Game.Model.PVP.Role role = roles[j];
					if (role == null)
					{
						continue;
					}
					if (role.Pos < fightRoot.heroPositions.Length)
					{
						fightRoot.heroPositions[role.Pos].ReLoadRole(role, role.Pos > 3, IsBattleScene());
						continue;
					}
					Debug.LogWarning(string.Format("role id: {0}, teamIndex {1}, has wrong position:{2}", role.Id, team.TeamId, role.Pos));
				}
			}
		}

		private void InitRoleBuffs()
		{
			Team[] teamList = _pvpSceneModel.teamList;
			for (int i = 0; i < teamList.Length; i++)
			{
				Game.Model.PVP.Role[] roles = teamList[i].Roles;
				for (int j = 0; j < roles.Length; j++)
				{
					foreach (Game.Model.PVP.State buff in roles[j].Buffs)
					{
						PvpBuffController.CreateStateEffect4Role(buff);
						PvpBuffController.CreateStateEffect4CardOfRole(buff);
					}
				}
			}
		}

		private void InitCard(TeamType ty)
		{
			PvpNCardController cardController = Singleton<PvpNCardController>.Ref();
			List<Game.Model.PVP.Card> cards = Singleton<PvpCardModel>.Ref().GetCards(ty);
			Game.Model.PVP.Card card = null;
			foreach (Game.Model.PVP.Card item in cards)
			{
				cardController.CreateCardView(item, ty);
				card = item;
			}
			if (card != null && card.CardView != null)
			{
				card.CardView.PlayNoMoveAddCardAnimNoEffect(ty, delegate
				{
					cardController.ReOrderCardSibling(ty);
				});
			}
		}
	}
}
