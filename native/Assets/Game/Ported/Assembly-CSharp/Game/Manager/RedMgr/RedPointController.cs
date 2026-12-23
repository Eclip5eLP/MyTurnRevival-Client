// Ported from the 2.1 arm64 build (Game.Manager.RedMgr.RedPointController). All methods ported.
using System;
using System.Collections.Generic;
using System.Text;
using Game.Controller;
using Game.UI.Logic;
using Google.Protobuf.Collections;
using Protocol;
using Tools;
using UnityEngine;

namespace Game.Manager.RedMgr
{
	public class RedPointController
	{
		public void OnSyncStateRedPosProto(RedPosType redPosType, int redid = 0, int type = 1, Action<AddField> action = null)
		{
			MapField<int, int> idMap = new MapField<int, int>();
			idMap.Add(redid, type);
			OnSyncRedPosState((int)redPosType, idMap, action);
			OnSyncStateRedPointMessage(redPosType);
		}

		public void OnSyncStateRedPosProto(RedPosType redPosType, List<int> redidList, int type = 1, Action<AddField> action = null)
		{
			if (redidList == null || redidList.Count < 1)
			{
				return;
			}
			MapField<int, int> idMap = new MapField<int, int>();
			foreach (int redid in redidList)
			{
				idMap.Add(redid, type);
			}
			OnSyncRedPosState((int)redPosType, idMap, action);
			OnSyncStateRedPointMessage(redPosType);
		}

		public void OnSyncStateRedPossProto(RedPosType redPosType, int activityID, int taskID, Action<AddField> action = null)
		{
			MapField<int, TaskIds> taskIdMap = new MapField<int, TaskIds>();
			TaskIds taskIds = new TaskIds();
			taskIds.TaskId.Add(taskID);
			taskIdMap.Add(activityID, taskIds);
			OnSyncRedPossState((int)redPosType, taskIdMap, action);
			OnSyncStateRedPointMessage(redPosType);
		}

		public void OnSyncStateRedPossProto(RedPosType redPosType, int activityID, TaskIds taskIDs, Action<AddField> action = null)
		{
			if (taskIDs == null || taskIDs.TaskId == null || taskIDs.TaskId.Count == 0)
			{
				return;
			}
			MapField<int, TaskIds> taskIdMap = new MapField<int, TaskIds>();
			taskIdMap.Add(activityID, taskIDs);
			OnSyncRedPossState((int)redPosType, taskIdMap, action);
			OnSyncStateRedPointMessage(redPosType);
		}

		public void OnSyncStateRedPosProto(RedPosType redPosType, MapField<int, int> idMap, Action<AddField> action = null)
		{
			OnSyncRedPosState((int)redPosType, idMap, action);
			OnSyncStateRedPointMessage(redPosType);
		}

		public void OnSyncRedPosState(int type, MapField<int, int> idMap, Action<AddField> action = null)
		{
			Singleton<RedPointModel>.Ref().OnRemoveRedPosDic(type, idMap);
			Singleton<RedPointModel>.Ref().OnRemoveLocalRedPosDic(type, idMap);
			MapField<int, RedPosMessage> redPos = new MapField<int, RedPosMessage>();
			MapField<int, int> map = new MapField<int, int>();
			map.Add(idMap);
			RedPosMessage redPosMessage = new RedPosMessage();
			redPosMessage.RedPosValue = 1;
			redPosMessage.RedPos.Add(map);
			redPos.Add(type, redPosMessage);
			Debug.Log(string.Format("OnSyncRedPosState: {0}", idMap));
			Singleton<PlayerController>.Ref().OnReq2102(redPos, action);
		}

		public void OnSyncRedPossState(int type, MapField<int, TaskIds> taskIdMap, Action<AddField> action = null)
		{
			Singleton<RedPointModel>.Ref().OnRemoveRedPossDic(type, taskIdMap);
			Singleton<RedPointModel>.Ref().OnRemoveLocalRedPossDic(type, taskIdMap);
			MapField<int, RedPosMessage> redPos = new MapField<int, RedPosMessage>();
			MapField<int, TaskIds> map = new MapField<int, TaskIds>();
			map.Add(taskIdMap);
			RedPosMessage redPosMessage = new RedPosMessage();
			redPosMessage.RedPosValue = 1;
			redPosMessage.RedPoss.Add(map);
			redPos.Add(type, redPosMessage);
			Singleton<PlayerController>.Ref().OnReq2102(redPos, action);
		}

		public void ServerToClientRedPoint()
		{
			Singleton<RedPointController>.Ref().SetRedPointNodeData("Lobby.Shop");
			Singleton<RedPointController>.Ref().SetRedPointNodeData("Lobby.DrawCarl");
			Singleton<RedPointController>.Ref().SetRedPointNodeData("Lobby.Collect");
			Singleton<RedPointController>.Ref().SetRedPointNodeData("Lobby.PlayerInfo");
			Singleton<RedPointController>.Ref().SetRedPointNodeData("Lobby.Ranking");
			Singleton<RedPointController>.Ref().SetRedPointNodeData("Lobby.Setting.CustomerServiceFeedback");
			Singleton<RedPointController>.Ref().SetRedPointNodeData("Lobby.TaskOut");
		}

		public void SetRedPointNodeData(string nodeName)
		{
			List<RedPointNode> leafList = Singleton<RedPointManager>.Ref().GetLeafRedPointNodeList(nodeName);
			if (leafList == null || leafList.Count == 0)
			{
				return;
			}
			foreach (RedPointNode item in leafList)
			{
				StringBuilder stringBuilder = new StringBuilder();
				Singleton<RedPointManager>.Ref().GetLeafRedNodeFullPathName(item, stringBuilder);
				SetRedPointLeafNodeData(stringBuilder.ToString());
			}
		}

		private void SetInvokeNodePointCallBack(string nodeName, int[] redPointData)
		{
			if (redPointData == null)
			{
				return;
			}
			Singleton<RedPointManager>.Ref().SetInvoke(nodeName, redPointData[1], (RedPointType)redPointData[0]);
			UITools.DispatchMessage("MainUIController.OnCreateMainUIRedPointEvent", Array.Empty<object>());
		}

		public CommonRedPoint CreateRedPoint(RectTransform redPointTran, string nodeName, GameObject effect = null)
		{
			CommonRedPoint commonRedPoint = (redPointTran.childCount >= 1) ? redPointTran.GetComponentInChildren<CommonRedPoint>(true) : null;
			if (commonRedPoint == null)
			{
				commonRedPoint = UxShareManager.CreateShareUI<CommonRedPoint>("RedPointUI", redPointTran);
				commonRedPoint.RedPointNodeName = nodeName;
				commonRedPoint.EffectObj = effect;
			}
			else
			{
				commonRedPoint.ShowRedPoint();
			}
			return commonRedPoint;
		}

		public void CreateRedPoint(RectTransform redPointTran, RedPointType ty, int redPointNum, GameObject effect = null)
		{
			try
			{
				CommonRedPoint commonRedPoint = (redPointTran.childCount >= 1) ? redPointTran.GetComponentInChildren<CommonRedPoint>(true) : null;
				if (commonRedPoint == null)
				{
					commonRedPoint = UxShareManager.CreateShareUI<CommonRedPoint>("RedPointUI", redPointTran);
					commonRedPoint.EffectObj = effect;
				}
				commonRedPoint.RedPointTy = ty;
				commonRedPoint.ShowRedPoint(redPointNum);
			}
			catch (Exception ex)
			{
				Debug.LogErrorFormat("CreateRedPoint  is null,name: {0}, error log: {1}", redPointTran.name, ex);
			}
		}

		public void SetRedPointLeafNodeData(string nodeName)
		{
			int[] redPointData = null;
			RedPointModel redPointModel = Singleton<RedPointModel>.Ref();
			switch (nodeName)
			{
			case "Lobby.Collect.CardCollet.Emoji":
				redPointData = redPointModel.GetEmojiRedPointParams();
				break;
			case "Lobby.DrawCarl":
				redPointData = redPointModel.GetDrawCardsRedPointParams();
				break;
			case "Lobby.TaskDay":
				redPointData = redPointModel.GetTaskParamsByTaskType(ActiveType.Day);
				break;
			case "Lobby.Collect.CardUpCollect":
				redPointData = redPointModel.GetCardRedPointParams();
				break;
			case "Lobby.Setting.CustomerServiceFeedback":
				redPointData = redPointModel.GetCustomerServiceFeedbackParams();
				break;
			case "Lobby.Active":
				redPointData = redPointModel.GetActiveRedPointParams();
				break;
			case "Lobby.Shop":
				redPointData = redPointModel.GetShopRedPointParams();
				break;
			case "Lobby.PlayerInfo.PlayerOverview.PlayerAvatarFrame":
				redPointData = redPointModel.GetCollectAtrFrameRedPointParams();
				break;
			case "Lobby.Collect.CardCollet.CardBack":
				redPointData = redPointModel.GetCardBackRedPointParams();
				break;
			case "Lobby.StarReward":
				redPointData = redPointModel.GetStarRewardRedPointParams();
				break;
			case "Lobby.Collect.CardCollet.Monument":
				redPointData = redPointModel.GetMonumentRedPointParams();
				break;
			case Revival.Game.BattleMaps.RedNode: // REVIVAL
				redPointData = new int[2] { 0, Singleton<Game.Model.ItemModel>.Ref().GetNewAddItemNum(Game.Config.ItemType.Map) };
				break;
			case "Lobby.TaskOut":
				redPointData = redPointModel.GetTaskParams();
				break;
			case "Lobby.Setting.Mail":
				redPointData = redPointModel.GetMailRedPointParams();
				break;
			case "Lobby.BattlePass":
				redPointData = redPointModel.GetBattlePassRedPointParams();
				break;
			case "Lobby.TaskMonth":
				redPointData = redPointModel.GetTaskParamsByTaskType(ActiveType.Month);
				break;
			case "Lobby.Ranking":
				redPointData = redPointModel.GetBattleTypeRedPointParams();
				break;
			case "Lobby.RankingReward":
				redPointData = redPointModel.GetRankingRewardRedPointParams();
				break;
			case "Lobby.AchieveTask":
				redPointData = redPointModel.GetAchieveTaskRedPointParams();
				break;
			case "Lobby.PlayerInfo.PlayerOverview.PlayerAvatar":
				redPointData = redPointModel.GetCollectAvatarRePointParams();
				break;
			case "Lobby.StandardReward":
				redPointData = redPointModel.GetStandardRewardRedPointParams();
				break;
			case "Lobby.TaskWeek":
				redPointData = redPointModel.GetTaskParamsByTaskType(ActiveType.Week);
				break;
			case "Lobby.Friend":
				redPointData = redPointModel.GetFriendRedPointParams();
				break;
			case "Lobby.Cicle":
				redPointData = redPointModel.GetCicleRedPointParams();
				break;
			case "Lobby.Setting.Notice":
				redPointData = redPointModel.GetNoticeParams();
				break;
			}
			if (redPointData != null)
			{
				SetInvokeNodePointCallBack(nodeName, redPointData);
			}
		}

		/// <summary>REVIVAL: a cosmetic was added to the bag. The original only looked again at the next visit to the lobby.</summary>
		public void OnNewCosmetic(Game.Config.ItemType type)
		{
			switch (type)
			{
			case Game.Config.ItemType.CardBack:
			case Game.Config.ItemType.Emotion:
			case Game.Config.ItemType.Monument:
			case Game.Config.ItemType.Map:
				SetRedPointNodeData("Lobby.Collect.CardCollet");
				break;
			case Game.Config.ItemType.Avatar:
			case Game.Config.ItemType.AvatarFrame:
				SetRedPointNodeData("Lobby.PlayerInfo");
				break;
			}
		}

		public void OnSyncStateRedPointMessage(RedPosType redPosType)
		{
			string message = string.Empty;
			switch (redPosType)
			{
			case RedPosType.CardShop:
			case RedPosType.CollectionShop:
			case RedPosType.DiscountShop:
			case RedPosType.LimitTime:
			case RedPosType.Radinbow:
				SetRedPointLeafNodeData("Lobby.Shop");
				break;
			case RedPosType.DrawCardShop:
				SetRedPointLeafNodeData("Lobby.DrawCarl");
				break;
			case RedPosType.Collection:
				SetRedPointLeafNodeData("Lobby.Collect.CardUpCollect");
				message = "CardController.OnRefreshCard";
				break;
			case RedPosType.Avatar:
				SetRedPointLeafNodeData("Lobby.PlayerInfo.PlayerOverview.PlayerAvatar");
				break;
			case RedPosType.AvatarFrame:
				SetRedPointLeafNodeData("Lobby.PlayerInfo.PlayerOverview.PlayerAvatarFrame");
				break;
			case RedPosType.Face:
				SetRedPointLeafNodeData("Lobby.Collect.CardCollet.Emoji");
				break;
			case RedPosType.CardBg:
				SetRedPointLeafNodeData("Lobby.Collect.CardCollet.CardBack");
				break;
			case RedPosType.Monument:
				SetRedPointLeafNodeData("Lobby.Collect.CardCollet.Monument");
				break;
			case Revival.Game.BattleMaps.RedPos: // REVIVAL
				SetRedPointLeafNodeData(Revival.Game.BattleMaps.RedNode);
				break;
			case RedPosType.Activity:
				SetRedPointLeafNodeData("Lobby.Active");
				break;
			case RedPosType.Officered:
				SetRedPointLeafNodeData("Lobby.Cicle");
				message = "FriendController.CircleRedPointRefreshEvent";
				break;
			case RedPosType.Ranking:
				SetRedPointLeafNodeData("Lobby.Ranking");
				break;
			case RedPosType.ActivityTask:
				message = "ActiveTaskController.OnRedPointNewTask";
				break;
			case RedPosType.FlashCard:
				SetRedPointLeafNodeData("Lobby.Collect.CardUpCollect");
				message = "CollectingController.RefreshFlashRedPointEvent";
				break;
			case RedPosType.Skin:
				SetRedPointLeafNodeData("Lobby.Collect.CardUpCollect");
				message = "CardController.RefreshSkinRedPoint";
				break;
			case RedPosType.Voice:
			case RedPosType.Picture:
				SetRedPointLeafNodeData("Lobby.Collect.CardUpCollect");
				message = "CollectingController.RefreshVoiceRedPoint";
				break;
			case RedPosType.ClientDealNotify:
				SetRedPointLeafNodeData("Lobby.Setting.CustomerServiceFeedback");
				break;
			case RedPosType.BattlePassTask:
			case RedPosType.BattlePassTaskAward:
				SetRedPointLeafNodeData("Lobby.TaskOut");
				SetRedPointLeafNodeData("Lobby.TaskDay");
				SetRedPointLeafNodeData("Lobby.TaskWeek");
				SetRedPointLeafNodeData("Lobby.TaskMonth");
				break;
			}
			if (!string.IsNullOrEmpty(message))
			{
				UITools.DispatchMessage(message, Array.Empty<object>());
			}
		}
	}
}
