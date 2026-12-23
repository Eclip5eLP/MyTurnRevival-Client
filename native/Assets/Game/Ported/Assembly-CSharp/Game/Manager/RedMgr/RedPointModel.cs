// Ported from the 2.1 arm64 build (Game.Manager.RedMgr.RedPointModel incl. <>c__DisplayClass6/13/14/15/16_0).
// All methods ported. Revival: none.
using System.Collections.Generic;
using Google.Protobuf.Collections;
using System;
using Game.Controller;
using Game.Config;
using Game.Model;
using Protocol;
using Tools;

namespace Game.Manager.RedMgr
{
	public class RedPointModel
	{
		public MapField<int, RedPosMessage> RedPosDic;

		protected Dictionary<int, Dictionary<int, List<int>>> _localIds = new Dictionary<int, Dictionary<int, List<int>>>();

		public void Clear()
		{
			if (RedPosDic != null)
			{
				RedPosDic.Clear();
			}
			if (_localIds != null)
			{
				_localIds.Clear();
			}
		}

		public bool ExistsRedPoss(int type)
		{
			RedPosMessage value = null;
			if (RedPosDic != null)
			{
				if (!RedPosDic.TryGetValue(type, out value))
				{
					return false;
				}
				if (value != null && value.RedPoss != null)
				{
					return value.RedPoss.Count > 0;
				}
			}
			return false;
		}

		public int GetRedPosDataTypeFromID(int type, int id)
		{
			RedPosMessage value = null;
			int value2 = 0;
			if (RedPosDic != null && RedPosDic.TryGetValue(type, out value) && value != null)
			{
				if (!value.RedPos.TryGetValue(id, out value2))
				{
					return -1;
				}
				return value2;
			}
			return -1;
		}

		public int GetRedPossNumFromID(int type, int id)
		{
			RedPosMessage value = null;
			TaskIds value2 = null;
			if (RedPosDic != null)
			{
				if (!RedPosDic.TryGetValue(type, out value))
				{
					return 0;
				}
				if (value != null)
				{
					if (!value.RedPoss.TryGetValue(id, out value2))
					{
						return 0;
					}
					if (value2 != null && value2.TaskId != null)
					{
						return value2.TaskId.Count;
					}
				}
			}
			return 0;
		}

		public int GetRedPossNumFromID(int type, int id, int param)
		{
			RedPosMessage value = null;
			TaskIds value2 = null;
			if ((id | param) < 0 || RedPosDic == null)
			{
				return 0;
			}
			if (!RedPosDic.TryGetValue(type, out value))
			{
				return 0;
			}
			if (value == null)
			{
				return 0;
			}
			if (!value.RedPoss.TryGetValue(id, out value2))
			{
				return 0;
			}
			if (value2 == null || value2.TaskId == null)
			{
				return 0;
			}
			// the original returns the bool as an int (0/1)
			return Utility.Exists(value2.TaskId, (int p) => p == param) ? 1 : 0;
		}

		public List<int> GetRedPosListFromType(int type)
		{
			RedPosMessage value = null;
			List<int> list = null;
			if (RedPosDic == null)
			{
				return null;
			}
			bool flag = RedPosDic.TryGetValue(type, out value);
			if (value != null && flag)
			{
				list = new List<int>();
				if (value.RedPosValue != 0)
				{
					foreach (KeyValuePair<int, int> item in value.RedPos)
					{
						list.Add(item.Key);
					}
				}
				else
				{
					list.Add(0);
				}
			}
			return list;
		}

		public int GetRedPointNumByRedPosType(RedPosType redPosType)
		{
			List<int> redPosListFromType = GetRedPosListFromType((int)redPosType);
			if (redPosListFromType == null)
			{
				return 0;
			}
			return redPosListFromType.Count;
		}

		public int GetRedPointNumByRedPossType(RedPosType redPosType)
		{
			RedPosMessage value = null;
			int num = 0;
			if (RedPosDic != null && RedPosDic.TryGetValue((int)redPosType, out value) && value != null && value.RedPoss != null)
			{
				foreach (TaskIds value2 in value.RedPoss.Values)
				{
					if (value2 != null && value2.TaskId != null)
					{
						num += value2.TaskId.Count;
					}
				}
			}
			return num;
		}

		public int GetRedPointNumFromLocal(params RedPosType[] redPosTypes)
		{
			if (redPosTypes == null)
			{
				return 0;
			}
			int num = 0;
			for (int i = 0; i < redPosTypes.Length; i++)
			{
				num += GetRedPointNumFromLocal(redPosTypes[i]);
			}
			return num;
		}

		public int GetRedPointNumFromLocal(RedPosType redPosType)
		{
			Dictionary<int, List<int>> value = null;
			_localIds.TryGetValue((int)redPosType, out value);
			if (value == null)
			{
				return 0;
			}
			return value.Count;
		}

		public int GetRedPointNumFromLocal(RedPosType redPosType, int id)
		{
			Dictionary<int, List<int>> value = null;
			List<int> value2 = null;
			if (!_localIds.TryGetValue((int)redPosType, out value))
			{
				return 0;
			}
			if (value == null)
			{
				return 0;
			}
			value.TryGetValue(id, out value2);
			if (value2 == null)
			{
				return 0;
			}
			return value2.Count;
		}

		public int GetRedPointNumFromLocal(RedPosType redPosType, int id, int param)
		{
			Dictionary<int, List<int>> value = null;
			List<int> value2 = null;
			if (!_localIds.TryGetValue((int)redPosType, out value))
			{
				return 0;
			}
			if (value == null)
			{
				return 0;
			}
			if (!value.TryGetValue(id, out value2) || value2 == null)
			{
				return 0;
			}
			return value2.FindAll((int p) => p == param).Count;
		}

		public void AddLocalRedPos(int type, int id, int param)
		{
			Dictionary<int, List<int>> value = null;
			List<int> value2 = null;
			bool flag = _localIds.TryGetValue(type, out value);
			if (value != null && flag)
			{
				bool flag2 = value.TryGetValue(id, out value2);
				if (value2 != null && flag2)
				{
					if (!value2.Exists((int p) => p == param))
					{
						value2.Add(param);
					}
				}
				else
				{
					value2 = new List<int>();
					value2.Add(param);
					value.Add(id, value2);
				}
			}
			else
			{
				value = new Dictionary<int, List<int>>();
				List<int> list = new List<int>();
				list.Add(param);
				value.Add(id, list);
				_localIds.Add(type, value);
			}
		}

		public void RemoveLocalRedPos(int type, int id, int param)
		{
			Dictionary<int, List<int>> value = null;
			List<int> value2 = null;
			if (_localIds.TryGetValue(type, out value) && value != null && value.TryGetValue(id, out value2) && value2 != null)
			{
				value2.RemoveAll((int p) => p == param);
				if (value2.Count <= 0)
				{
					value.Remove(id);
				}
			}
		}

		public void RemoveLocalRedPos(int type, int id, TaskIds taskIds)
		{
			Dictionary<int, List<int>> value = null;
			List<int> value2 = null;
			if (taskIds == null || taskIds.TaskId == null || taskIds.TaskId.Count < 1 || !_localIds.TryGetValue(type, out value) || value == null)
			{
				return;
			}
			bool flag = value.TryGetValue(id, out value2);
			if (value2 == null || !flag)
			{
				return;
			}
			foreach (int item in taskIds.TaskId)
			{
				int taskId = item;
				value2.RemoveAll((int p) => p == taskId);
			}
			if (value2.Count <= 0)
			{
				value.Remove(id);
			}
		}

		public void OnRemoveRedPosDic(int type, MapField<int, int> idMap)
		{
			RedPosMessage value = null;
			int value2 = 0;
			if (RedPosDic == null || !RedPosDic.TryGetValue(type, out value) || value == null)
			{
				return;
			}
			if (value.RedPos != null && value.RedPos.Count > 0)
			{
				foreach (KeyValuePair<int, int> item in idMap)
				{
					if (value.RedPos.TryGetValue(item.Key, out value2))
					{
						value.RedPos.Remove(item.Key);
					}
				}
			}
			else
			{
				RedPosDic.Remove(type);
			}
		}

		public void OnRemoveRedPossDic(int type, MapField<int, TaskIds> idMap)
		{
			RedPosMessage value = null;
			if (RedPosDic == null || !RedPosDic.TryGetValue(type, out value) || value == null)
			{
				return;
			}
			if (value.RedPoss != null && value.RedPoss.Count > 0)
			{
				foreach (KeyValuePair<int, TaskIds> item in idMap)
				{
					TaskIds value2 = null;
					bool flag = value.RedPoss.TryGetValue(item.Key, out value2);
					if (value2 == null || !flag || value2.TaskId == null || value2.TaskId.Count < 1)
					{
						continue;
					}
					TaskIds value3 = item.Value;
					if (value3 == null || value3.TaskId == null)
					{
						continue;
					}
					foreach (int item2 in value3.TaskId)
					{
						value2.TaskId.Remove(item2);
					}
				}
			}
			else
			{
				RedPosDic.Remove(type);
			}
		}

		public void OnRemoveLocalRedPosDic(int type, MapField<int, int> idMap)
		{
			foreach (KeyValuePair<int, int> item in idMap)
			{
				OnRemoveLocalItemId(type, item.Key);
			}
		}

		public void OnRemoveLocalRedPossDic(int type, MapField<int, TaskIds> idMap)
		{
			foreach (KeyValuePair<int, TaskIds> item in idMap)
			{
				OnRemoveLocalId(type, item.Key, item.Value);
			}
		}

		private void OnRemoveLocalId(int type, int activityId, TaskIds taskIds)
		{
			if (type == 15)
			{
				Singleton<ActivityModel>.Ref().RemoveNewActivityTask(activityId, taskIds);
			}
			else if ((uint)(type - 17) < 3u)
			{
				RemoveLocalRedPos(type, activityId, taskIds);
			}
		}

		private void OnRemoveLocalItemId(int type, int id)
		{
			switch (type)
			{
			case 4:
				Singleton<CardModel>.Ref().RemoveNewAddCard(id);
				break;
			case 5:
				Singleton<ItemModel>.Ref().RemoveNewAddCard(ItemType.Avatar, id);
				break;
			case 6:
				Singleton<ItemModel>.Ref().RemoveNewAddCard(ItemType.AvatarFrame, id);
				break;
			case 7:
				Singleton<ItemModel>.Ref().RemoveNewAddCard(ItemType.Emotion, id);
				break;
			case 8:
				Singleton<ItemModel>.Ref().RemoveNewAddCard(ItemType.CardBack, id);
				break;
			case 9:
				Singleton<ItemModel>.Ref().RemoveNewAddCard(ItemType.Monument, id);
				break;
			case 16:
				Singleton<ItemModel>.Ref().RemoveNewAddCard(ItemType.FlashCard, id);
				break;
			case (int)Revival.Game.BattleMaps.RedPos: // REVIVAL
				Singleton<ItemModel>.Ref().RemoveNewAddCard(ItemType.Map, id);
				break;
			}
		}

		public void ParseRedPos(MapField<int, RedPosMessage> redPos)
		{
			RedPosMessage value = null;
			if (RedPosDic == null)
			{
				RedPosDic = new MapField<int, RedPosMessage>();
			}
			foreach (KeyValuePair<int, RedPosMessage> redPo in redPos)
			{
				if (RedPosDic.TryGetValue(redPo.Key, out value))
				{
					value = redPo.Value;
					RedPosDic[redPo.Key] = value;
				}
				else
				{
					RedPosDic.Add(redPo.Key, redPo.Value);
				}
			}
			Singleton<RedPointController>.Ref().ServerToClientRedPoint();
		}

		public int[] GetShopRedPointParams()
		{
			int[] array = new int[2];
			int redPointNumByRedPosType = Singleton<RedPointModel>.Ref().GetRedPointNumByRedPosType(RedPosType.CardShop);
			int redPointNumByRedPosType2 = Singleton<RedPointModel>.Ref().GetRedPointNumByRedPosType(RedPosType.DiscountShop);
			int redPointNumByRedPosType3 = Singleton<RedPointModel>.Ref().GetRedPointNumByRedPosType(RedPosType.Radinbow);
			int timeLimitedAppearanceRedPointNum = Singleton<ShopModel>.Ref().GetTimeLimitedAppearanceRedPointNum();
			int collectShopRedPointNum = Singleton<ShopModel>.Ref().GetCollectShopRedPointNum();
			bool flag = Singleton<ShopModel>.Ref().ExistsFree();
			int num = redPointNumByRedPosType + redPointNumByRedPosType2 + redPointNumByRedPosType3 + timeLimitedAppearanceRedPointNum + collectShopRedPointNum;
			if (flag)
			{
				array[0] = 4;
				num++;
			}
			else
			{
				array[0] = 0;
			}
			array[1] = num;
			return array;
		}

		public int[] GetDrawCardsRedPointParams()
		{
			int num;
			int num2;
			if (Singleton<RedPointModel>.Ref().GetRedPosDataTypeFromID(2, 16) != -1)
			{
				num = 4;
				num2 = 1;
			}
			else
			{
				ItemModel.Item item = Singleton<ItemModel>.Ref().GetItem(120608);
				int num3 = (item != null) ? Math.Max(item.num, 0) : 0;
				ItemModel.Item item2 = Singleton<ItemModel>.Ref().GetItem(120637);
				num2 = ((item2 != null) ? item2.num : 0) + num3;
				if (num2 > 0)
				{
					num = 2;
				}
				else
				{
					num2 = Singleton<RedPointModel>.Ref().GetRedPointNumByRedPosType(RedPosType.DrawCardShop);
					num = 0;
				}
			}
			int[] array = new int[2];
			array[0] = num;
			array[1] = num2;
			return array;
		}

		public int[] GetCardRedPointParams()
		{
			int[] array = new int[2];
			int redPointNum = Singleton<CardModel>.Ref().GetRedPointNum();
			int num;
			if (redPointNum > 0)
			{
				num = 2;
			}
			else
			{
				redPointNum = Singleton<CardModel>.Ref().GetNewAddCardNum();
				redPointNum = Singleton<RedPointModel>.Ref().GetRedPointNumByRedPosType(RedPosType.Collection) + redPointNum;
				redPointNum += GetHeroUnlockVoicesRedPointNum();
				redPointNum += GetHeroSkinsRedPointNum();
				num = 0;
				redPointNum += GetHeroIllustrationRedPointNum();
			}
			array[0] = num;
			array[1] = redPointNum;
			return array;
		}

		public int[] GetCardBackRedPointParams()
		{
			int[] array = new int[2];
			array[0] = 0;
			array[1] = Singleton<CollectingModel>.Ref().GetCardBackRedPointNum();
			return array;
		}

		public int[] GetEmojiRedPointParams()
		{
			int[] array = new int[2];
			array[0] = 0;
			array[1] = Singleton<CollectingModel>.Ref().GetEmojiRedPointNum();
			return array;
		}

		public int[] GetMonumentRedPointParams()
		{
			int[] array = new int[2];
			array[0] = 0;
			array[1] = Singleton<CollectingModel>.Ref().GetMonumentRedPointNum();
			return array;
		}

		public int GetFlashCardRedPointNum()
		{
			List<int> redPosListFromType = GetRedPosListFromType(16);
			if (redPosListFromType != null && redPosListFromType.Count >= 1)
			{
				return redPosListFromType.Count;
			}
			return Singleton<ItemModel>.Ref().GetNewAddItemNum(ItemType.FlashCard);
		}

		public int GetHeroUnlockVoicesRedPointNum()
		{
			int redPointNumByRedPossType = GetRedPointNumByRedPossType(RedPosType.Voice);
			if (redPointNumByRedPossType > 0)
			{
				return redPointNumByRedPossType;
			}
			return GetRedPointNumFromLocal(RedPosType.Voice);
		}

		public int GetHeroSkinsRedPointNum()
		{
			int redPointNumByRedPossType = GetRedPointNumByRedPossType(RedPosType.Skin);
			if (redPointNumByRedPossType > 0)
			{
				return redPointNumByRedPossType;
			}
			return GetRedPointNumFromLocal(RedPosType.Skin);
		}

		public int GetHeroIllustrationRedPointNum()
		{
			List<int> redPosListFromType = GetRedPosListFromType(19);
			if (redPosListFromType != null && redPosListFromType.Count >= 1)
			{
				return redPosListFromType.Count;
			}
			return GetRedPointNumFromLocal(RedPosType.Picture);
		}

		public int[] GetActiveRedPointParams()
		{
			int[] array = new int[2];
			array[0] = 0;
			int activityRedNum = Singleton<ActivityModel>.Ref().GetActivityRedNum();
			array[1] = Math.Max(activityRedNum, 0);
			if (activityRedNum == 0)
			{
				array[1] = Singleton<ActivityModel>.Ref().GetActivityNewRedNum();
			}
			return array;
		}

		public int[] GetBattlePassRedPointParams()
		{
			int[] array = new int[2];
			array[0] = 0;
			array[1] = Singleton<ActiveTaskModel>.Ref().GetRedPointNum(-1);
			return array;
		}

		public int[] GetStarRewardRedPointParams()
		{
			NewArenaModel.StarReward availableStarReward = Singleton<NewArenaModel>.Ref().newArena.GetAvailableStarReward();
			bool flag = availableStarReward != null && availableStarReward.cfg.lv <= Singleton<NewArenaModel>.Ref().newArena.lastStarLv;
			int[] array = new int[2];
			array[0] = 0;
			array[1] = (flag ? 1 : 0);
			return array;
		}

		public int[] GetMailRedPointParams()
		{
			int[] array = new int[2];
			array[0] = 0;
			array[1] = Singleton<MailModel>.Ref().GetRedPoint();
			return array;
		}

		public int[] GetFriendRedPointParams()
		{
			int[] array = new int[2];
			array[0] = 0;
			array[1] = Singleton<FriendModel>.Ref().GetRedPointNum();
			return array;
		}

		public int[] GetCollectAvatarRePointParams()
		{
			int[] array = new int[2];
			array[0] = 0;
			array[1] = Singleton<CollectingModel>.Ref().GetAvatarRedPointCount();
			return array;
		}

		public int[] GetCollectAtrFrameRedPointParams()
		{
			int[] array = new int[2];
			array[0] = 0;
			array[1] = Singleton<CollectingModel>.Ref().GetAvatarFrameRedPoint();
			return array;
		}

		public int[] GetCicleRedPointParams()
		{
			int[] array = new int[2];
			array[0] = 0;
			array[1] = Singleton<MomentModel>.Ref().GetRedPointNum();
			return array;
		}

		public int[] GetBattleTypeRedPointParams()
		{
			int[] array = new int[2];
			array[0] = 0;
			array[1] = Singleton<RedPointModel>.Ref().GetRedPointNumByRedPosType(RedPosType.Ranking);
			return array;
		}

		public int[] GetRankingRewardRedPointParams()
		{
			int[] array = new int[2];
			array[0] = 0;
			array[1] = (Singleton<NewArenaController>.Ref().CheckHaveDuelReward() ? 1 : 0);
			return array;
		}

		public int[] GetStandardRewardRedPointParams()
		{
			int[] array = new int[2];
			array[0] = 0;
			array[1] = (Singleton<NewArenaController>.Ref().CheckHaveStandardReward() ? 1 : 0);
			return array;
		}

		public int[] GetCustomerServiceFeedbackParams()
		{
			int[] array = new int[2];
			array[0] = 0;
			array[1] = Singleton<RedPointModel>.Ref().GetRedPointNumByRedPosType(RedPosType.ClientDealNotify);
			return array;
		}

		public int[] GetNoticeParams()
		{
			int[] array = new int[2];
			array[0] = 0;
			array[1] = Singleton<NoticeModel>.Ref().noticeRedPointNum;
			return array;
		}

		public int[] GetTaskParams()
		{
			int[] array = new int[2];
			int taskNewRedNum = Singleton<ActiveTaskModel>.Ref().GetTaskNewRedNum();
			if (taskNewRedNum >= 1)
			{
				array[0] = 3;
				array[1] = taskNewRedNum;
				return array;
			}
			taskNewRedNum = Singleton<ActiveTaskModel>.Ref().GetTaskRedNum();
			array[0] = 0;
			array[1] = ((taskNewRedNum >= 1) ? taskNewRedNum : 0);
			return array;
		}

		public int[] GetTaskParamsByTaskType(ActiveType taskType)
		{
			int[] array = new int[2];
			int taskNewRedNumByTaskType = Singleton<ActiveTaskModel>.Ref().GetTaskNewRedNumByTaskType(taskType);
			if (taskNewRedNumByTaskType >= 1)
			{
				array[0] = 3;
				array[1] = taskNewRedNumByTaskType;
				return array;
			}
			taskNewRedNumByTaskType = Singleton<ActiveTaskModel>.Ref().GetTaskRedNumByTaskType(taskType);
			array[0] = 0;
			array[1] = ((taskNewRedNumByTaskType >= 1) ? taskNewRedNumByTaskType : 0);
			return array;
		}

		public int[] GetAchieveTaskRedPointParams()
		{
			int availableReward = Singleton<AchieveTaskController>.Ref().GetAvailableReward();
			int[] array = new int[2];
			array[0] = 0;
			array[1] = availableReward;
			return array;
		}
	}
}
