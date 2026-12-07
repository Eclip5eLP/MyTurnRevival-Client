// Ported from the 2.1 arm64 build (Game.Model.ActivityModel incl. ActivityTask, ActivityItem and all closures).
// All methods ported.
using System.Collections.Generic;
using Game.Config;
using Game.Manager;
using Game.Manager.RedMgr;
using Google.Protobuf.Collections;
using Protocol;
using Tools;

namespace Game.Model
{
	public class ActivityModel
	{
		public enum ActivityStatus
		{
			None = 0,
			Received = 1,
			Finished = 2
		}

		public enum ActivityOpnSta
		{
			None = 0,
			Start = 1,
			End = 2
		}

		public enum ActivityType
		{
			Custom = 0,
			Daily = 1,
			Magic = 2,
			GoldActivity = 3,
			ReturnActivity = 4,
			Daily2 = 5,
			Count = 6
		}

		public class ActivityTask
		{
			public int activityId;

			public string activityName;

			public int taskId;

			public int preTaskId;

			public int step;

			public bool isNewTask;

			public ActivityStatus taskStats;

			public ActivityOpnSta ActivityStats;

			public Cfg_Task_JsonData taskCfg;

			public bool IsAvailable
			{
				get
				{
					if (ActivityStats == ActivityOpnSta.Start && taskCfg != null)
					{
						return Singleton<TimeTools>.Ref().IsEqualOrGreaterThan(taskCfg.beginDate);
					}
					return false;
				}
			}
		}

		public class ActivityItem
		{
			public int id;

			public string name;

			public ActivityType activityType;

			public int sort;

			public int curTaskId;

			public ActivityStatus curStatus;

			public MagicLimbec magic;

			public ActiveTaskModel.SignStats signStats;

			public List<ActivityTask> activityTask;

			public Cfg_EventConfig_JsonData eventCfg;

			public List<Cfg_Task_JsonData> taskCfgs;

			public ActivityItem(Cfg_EventConfig_JsonData eventCfg)
			{
				id = eventCfg.eventId;
				name = eventCfg.name;
				activityType = (ActivityType)eventCfg.eventType;
				curStatus = ActivityStatus.None;
				this.eventCfg = eventCfg;
				sort = eventCfg.sort;
				InitTask(eventCfg.taskID);
				InitActivityTask(eventCfg.taskID);
			}

			public void InitActivityTask(List<int> tasks)
			{
				if (tasks.Count == 0)
				{
					return;
				}
				if (activityTask == null)
				{
					activityTask = new List<ActivityTask>();
				}
				activityTask.Clear();
				Cfg_Task_JsonReader cfg_Task_JsonReader = Singleton<CfgMgr>.Ref().GetFile("Cfg_Task_Json.json") as Cfg_Task_JsonReader;
				if (cfg_Task_JsonReader == null)
				{
					return;
				}
				for (int i = 0; i < tasks.Count; i++)
				{
					int num = tasks[i];
					Cfg_Task_JsonData value = null;
					if (cfg_Task_JsonReader.DataInFile.TryGetValue(num, out value))
					{
						ActivityTask activityTask2 = new ActivityTask();
						activityTask2.activityId = id;
						activityTask2.activityName = eventCfg.name;
						activityTask2.taskId = num;
						activityTask2.preTaskId = GetPreTaskId(eventCfg, num);
						activityTask2.taskStats = ActivityStatus.None;
						// PORT?: needNum is unused by GetPreTaskStatus, so 2.1 only kept the null check on value; conPara1 is a guess.
						activityTask2.ActivityStats = GetActivityStatus(eventCfg, GetPreTaskStatus(activityTask2.preTaskId, value.conPara1, null));
						activityTask2.taskCfg = value;
						activityTask.Add(activityTask2);
					}
				}
			}

			public void InitTask(List<int> tasks)
			{
				if (tasks.Count == 0)
				{
					return;
				}
				if (taskCfgs == null)
				{
					taskCfgs = new List<Cfg_Task_JsonData>();
				}
				taskCfgs.Clear();
				Cfg_Task_JsonReader cfg_Task_JsonReader = Singleton<CfgMgr>.Ref().GetFile("Cfg_Task_Json.json") as Cfg_Task_JsonReader;
				if (cfg_Task_JsonReader == null)
				{
					return;
				}
				curTaskId = tasks[0];
				foreach (int task in tasks)
				{
					Cfg_Task_JsonData value = null;
					if (cfg_Task_JsonReader.DataInFile.TryGetValue(task, out value))
					{
						taskCfgs.Add(value);
					}
				}
			}
		}

		private List<ActivityItem> _activityList = new List<ActivityItem>();

		private List<string> _activityLobbyIcons = new List<string>();

		private bool _initServerActivityData;

		public List<ActivityItem> ActivityList
		{
			get
			{
				return _activityList;
			}
		}

		public List<string> ActivityLobbyIcons
		{
			get
			{
				return _activityLobbyIcons;
			}
		}

		public void Clear()
		{
			_activityList.Clear();
			_activityLobbyIcons.Clear();
			_initServerActivityData = false;
		}

		public void ClearActivityList()
		{
			_activityList.Clear();
		}

		public void InitActiviyConfig()
		{
			_activityLobbyIcons.Clear();
			_activityList.Sort(Sort);
			foreach (ActivityItem activity in _activityList)
			{
				Cfg_EventConfig_JsonData cfg = activity.eventCfg;
				if (!string.IsNullOrEmpty(cfg.addIcon) && cfg.broadcast == 1)
				{
					_activityLobbyIcons.Add(cfg.addIcon);
				}
			}
			if (Revival.Game.BossMode.Active)   // REVIVAL: last, the others' places are indexes into _activityList
			{
				_activityLobbyIcons.Add(Revival.Game.BossMode.BannerKey);
			}
		}

		private static int Sort(ActivityItem a, ActivityItem b)
		{
			return a.sort.CompareTo(b.sort);
		}

		private static ActivityOpnSta GetActivityStatus(Cfg_EventConfig_JsonData cfg, bool preTaskFinish)
		{
			if (cfg.startDate == 0 && cfg.endDate == 0 && cfg.bufferDate == 0)
			{
				return preTaskFinish ? ActivityOpnSta.Start : ActivityOpnSta.None;
			}
			if ((Singleton<TimeTools>.Ref().IsEqualOrGreaterThan(cfg.startDate) && !Singleton<TimeTools>.Ref().IsEqualOrGreaterThan(cfg.endDate)) & preTaskFinish)
			{
				return ActivityOpnSta.Start;
			}
			if (Singleton<TimeTools>.Ref().IsEqualOrGreaterThan(cfg.endDate))
			{
				return ActivityOpnSta.End;
			}
			return ActivityOpnSta.None;
		}

		private static bool GetTaskStatus(int taskId, RepeatedField<Protocol.ActivityTask> tasks)
		{
			if (tasks == null)
			{
				return false;
			}
			return Utility.Exists(tasks, (Protocol.ActivityTask a) => a.TaskId == taskId);
		}

		private static bool GetPreTaskStatus(int preTaskId, int needNum, RepeatedField<Protocol.ActivityTask> tasks)
		{
			if (preTaskId < 1)
			{
				return true;
			}
			if (tasks == null)
			{
				return false;
			}
			Cfg_Task_JsonReader cfg_Task_JsonReader = Singleton<CfgMgr>.Ref().GetFile("Cfg_Task_Json.json") as Cfg_Task_JsonReader;
			if (cfg_Task_JsonReader == null)
			{
				return false;
			}
			Cfg_Task_JsonData value = null;
			if (cfg_Task_JsonReader.DataInFile.TryGetValue(preTaskId, out value))
			{
				Protocol.ActivityTask activityTask = Utility.Find(tasks, (Protocol.ActivityTask a) => a.TaskId == preTaskId);
				if (activityTask == null)
				{
					return false;
				}
				return activityTask.FinishNum >= value.conPara1;
			}
			return true;
		}

		private static int GetPreTaskId(Cfg_EventConfig_JsonData cfg, int taskId)
		{
			if (cfg != null && cfg.sequenceUnlock != 0)
			{
				int num = cfg.taskID.FindIndex((int s) => s == taskId);
				if (num - 1 >= 0 && num < cfg.taskID.Count)
				{
					return cfg.taskID[num - 1];
				}
			}
			return 0;
		}

		private void SetActivityAwardState(ActivityItem item, ActivityStatus status)
		{
			if (item != null)
			{
				item.curStatus = status;
			}
		}

		public string GetTimeStr(string str, int time, bool isSingle = false)
		{
			long serverTime = Singleton<TimeTools>.Ref().GetServerTime();
			if (time == 0 || serverTime > time)
			{
				return "";
			}
			long num = time - serverTime;
			long num2 = num / 86400;
			long num3 = num % 86400 / 3600;
			if (isSingle)
			{
				if (num > 86399)
				{
					return string.Format(LanguageMgr.LanguageUI("UI_CommonActivity_Tip13"), num2) + str;
				}
				return string.Format(LanguageMgr.LanguageUI("UI_CommonActivity_Tip14"), num3) + str;
			}
			return string.Format(str, num2, num3);
		}

		public object[] GetAwardData(int awardId)
		{
			object[] array = new object[2];
			Cfg_Item_JsonReader cfg_Item_JsonReader = Singleton<CfgMgr>.Ref().GetFile("Cfg_Item_Json.json") as Cfg_Item_JsonReader;
			List<ItemModel.Item> list = ((Cfg_Award_JsonReader)Singleton<CfgMgr>.Ref().GetFile("Cfg_Award_Json.json")).BuildAwardItemList(awardId);
			for (int i = 0; i < list.Count; i++)
			{
				Cfg_Item_JsonData value = null;
				if (cfg_Item_JsonReader.DataInFile.TryGetValue(list[i].id, out value))
				{
					array[0] = value;
					array[1] = list[i].num;
					break;
				}
			}
			return array;
		}

		public int GetActivityTaskAwardId(int activityId, int taskId)
		{
			if (_activityList == null || _activityList.Count == 0)
			{
				return 0;
			}
			ActivityItem activityItem = _activityList.Find((ActivityItem a) => a.id == activityId);
			if (activityItem == null)
			{
				return 0;
			}
			ActivityTask activityTask = activityItem.activityTask.Find((ActivityTask s) => s.taskId == taskId);
			if (activityTask == null)
			{
				return 0;
			}
			return activityTask.taskCfg.awardID;
		}

		public int GetActivityRedNum()
		{
			if (!_initServerActivityData)
			{
				return Singleton<RedPointModel>.Ref().GetRedPointNumByRedPosType(RedPosType.Activity);
			}
			int num = 0;
			foreach (ActivityItem activity in _activityList)
			{
				if (activity == null)
				{
					continue;
				}
				if (activity.signStats != null)
				{
					if (activity.signStats.signStats == 1)
					{
						num++;
					}
				}
				else
				{
					if (activity.activityTask == null)
					{
						continue;
					}
					foreach (ActivityTask item in activity.activityTask)
					{
						if (item.taskStats == ActivityStatus.Received || activity.curStatus == ActivityStatus.Received)
						{
							num++;
						}
					}
				}
			}
			return num;
		}

		public int GetActivityNewRedNum()
		{
			if (!_initServerActivityData)
			{
				return Singleton<RedPointModel>.Ref().GetRedPointNumByRedPosType(RedPosType.ActivityTask);
			}
			int num = 0;
			foreach (ActivityItem activity in _activityList)
			{
				if (activity == null || activity.activityTask == null)
				{
					continue;
				}
				foreach (ActivityTask item in activity.activityTask)
				{
					if (item.isNewTask)
					{
						num += item.IsAvailable ? 1 : 0;
					}
				}
			}
			return num;
		}

		public void SetInitActivity()
		{
			_initServerActivityData = true;
		}

		public void ParseActivityMagiclimbec(int activityId, MagicLimbec magic)
		{
			ActivityItem activityItem = CreateActivityItem(activityId);
			if (activityItem == null)
			{
				return;
			}
			activityItem.magic = magic;
			activityItem.curTaskId = magic.Tasks[0].TaskId;
			int state = magic.Tasks[0].State;
			ActivityStatus curStatus;
			if (Singleton<TimeTools>.Ref().IsEqualOrGreaterThan(magic.SubExpires / 1000))
			{
				curStatus = ActivityStatus.None;
			}
			else
			{
				switch (state)
				{
				case 1:
					curStatus = ActivityStatus.Finished;
					break;
				case 0:
					curStatus = (magic.Tasks[0].FinishNum >= activityItem.taskCfgs[0].conPara1) ? ActivityStatus.Received : ActivityStatus.None;
					break;
				default:
					curStatus = (ActivityStatus)state;
					break;
				}
			}
			activityItem.curStatus = curStatus;
		}

		public void ParseActivityAwardState(int activityId, int taskId)
		{
			ActivityItem activityItem = _activityList.Find((ActivityItem a) => a.id == activityId);
			if (activityItem.curTaskId == taskId)
			{
				activityItem.curStatus = ActivityStatus.Finished;
			}
			ActivityTask activityTask = activityItem.activityTask.Find((ActivityTask s) => s.taskId == taskId);
			if (activityTask != null)
			{
				activityTask.taskStats = ActivityStatus.Finished;
			}
		}

		public void ParseSignActivity(int activityId, SignStats signStats)
		{
			ActivityItem activityItem = CreateActivityItem(activityId);
			if (activityItem != null)
			{
				// Revival: the repeating third week (section 3, Cfg_SignInReward 15-21) is the "Daily Check-in"
				activityItem.name = (signStats != null && signStats.Section >= 3) ? LanguageMgr.LanguageUI("UI_Event_Name1_Daily") : activityItem.eventCfg.name;
				ActiveTaskModel.SignStats signStats2 = new ActiveTaskModel.SignStats();
				signStats2.section = (SignSection)signStats.Section;
				signStats2.signId = (signStats != null) ? signStats.SignId : 1;
				signStats2.signStats = (signStats == null) ? 1 : (signStats.IsSign ? 2 : 1);
				activityItem.signStats = signStats2;
			}
		}

		public void RefreshSignActivity(SignStats signStats)
		{
			ActivityItem activityItem = _activityList.Find((ActivityItem a) => a.signStats != null && (int)a.signStats.section == signStats.Section);
			if (activityItem != null)
			{
				ActiveTaskModel.SignStats signStats2 = activityItem.signStats;
				signStats2.section = (SignSection)signStats.Section;
				signStats2.signId = (signStats != null) ? signStats.SignId : 1;
				signStats2.signStats = (signStats == null) ? 1 : (signStats.IsSign ? 2 : 1);
				activityItem.signStats = signStats2;
			}
		}

		private ActivityItem CreateActivityItem(int activityId)
		{
			ActivityItem activityItem = _activityList.Find((ActivityItem a) => a.id == activityId);
			if (activityItem == null)
			{
				Cfg_EventConfig_JsonData value = null;
				if (!((Cfg_EventConfig_JsonReader)Singleton<CfgMgr>.Ref().GetFile("Cfg_EventConfig_Json.json")).DataInFile.TryGetValue(activityId, out value))
				{
					return null;
				}
				activityItem = new ActivityItem(value);
				_activityList.Add(activityItem);
			}
			return activityItem;
		}

		public void ParseCommonActivity(int activityId, CommonActivity commonAct)
		{
			ActivityItem activityItem = CreateActivityItem(activityId);
			if (activityItem == null || activityItem.activityTask == null)
			{
				return;
			}
			foreach (ActivityTask task in activityItem.activityTask)
			{
				bool taskStatus = GetTaskStatus(task.taskId, commonAct.Tasks);
				task.ActivityStats = GetActivityStatus(activityItem.eventCfg, taskStatus);
				Protocol.ActivityTask activityTask = Utility.Find(commonAct.Tasks, (Protocol.ActivityTask a) => a.TaskId == task.taskId);
				if (activityTask == null)
				{
					continue;
				}
				task.isNewTask = activityTask.TaskState;
				task.step = (activityTask.FinishNum > task.taskCfg.conPara1) ? task.taskCfg.conPara1 : activityTask.FinishNum;
				if (activityTask.State == 0 && activityTask.FinishNum >= task.taskCfg.conPara1)
				{
					task.taskStats = ActivityStatus.Received;
				}
				else if (activityTask.State == 1)
				{
					task.taskStats = ActivityStatus.Finished;
				}
			}
		}

		public void RemoveNewActivityTask(int activityId, TaskIds taskIds)
		{
			if (taskIds == null || taskIds.TaskId == null)
			{
				return;
			}
			ActivityItem activityItem = _activityList.Find((ActivityItem a) => a.id == activityId);
			if (activityItem == null)
			{
				return;
			}
			foreach (int id in taskIds.TaskId)
			{
				ActivityTask activityTask = activityItem.activityTask.Find((ActivityTask s) => s.taskId == id);
				if (activityTask != null)
				{
					activityTask.isNewTask = false;
				}
			}
		}
	}
}
