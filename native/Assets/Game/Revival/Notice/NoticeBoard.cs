// REVIVAL: Notice board manager. C# port of the original game's NoticeUIMgr.lua (build/extracted/2.1/lua/TextAsset); the Lua file stays
// on disk until the last cut-over step. The dialog itself is NoticePanel (the revival's override content/lua/NoticeUIPanel.lua), the
// timed-award activity tab Active2Panel (Active2UIPanel.lua).
//
// Callers: NoticeController.ShowNoticeLayer (OpenNoticePanel), Tools.Utility.OnGetItemByIndex (InitLeftLoopListItem),
// LuaBaseDialogLayer (NoticeWindows.EnterWindow / ExitLayer).
//
// The news come from /usercenter/getNewNotify (server/src/usercenter.ts, content/notices.json) through NoticeController /
// NoticeModel; the "activity" messages 2501-2504 are the original's (server: none of them is answered, the dialog's activity tab is
// switched off, see NoticePanel), kept for the original behaviour:
//   2501 request { }                                  -> response { activity = 1 (repeated Activity) }
//   2502 request { activityId = 1, conId = 2 }        -> response { result = 1, activityInfo = 2 (ActivityUserData), awards = 3 }
//   2503 (server push)                                -> response { activity = 1 (repeated Activity) }
//   2504 (server push)                                -> response { userData = 1 (repeated ActivityUserData) }
//   Activity { activityTemp = 1, activityConTemp = 2 (repeated) }
//   ActivityTemp { activityId = 1, activityType = 2, title = 3, desc = 4, startDate = 5, endDate = 6, bgurl = 7, isValid = 8 }
//   ActivityConTemp { activityId = 1, conId = 2, conType = 3, param1 = 4, param2 = 5, param3 = 6, awardId1 = 7, awardId2 = 8 }
//   ActivityUserData { activityId = 1, conId = 2, param1 = 3, param2 = 4, param3 = 5, isReward = 6, takeTime = 7, createTime = 8 }
//
// Not ported: GetActivityData (a test-data helper whose only call is commented out in the dialog), EnterMainLobbyFromType (only called
// by Active3UIPanel, which nothing opens, and NoticeController has no EnterLayer), Msg_response1002 (an empty handler),
// Active1UIPanel (empty) and Active3UIPanel (unreachable: GetActivePanelFromActivityType only knows the timed-award type).
using System;
using System.Collections.Generic;
using Revival.Game.Core;
using SuperScrollView;
using UnityEngine;
using Cfg_Award_JsonReader = global::Game.Config.Cfg_Award_JsonReader;
using Cfg_Item_JsonReader = global::Game.Config.Cfg_Item_JsonReader;
using LayerManager = global::Game.UI.UIMgr.LayerManager;
using LuaBaseDialogLayer = global::Game.UI.UIMgr.LuaBaseDialogLayer;
using NoticeController = global::Game.Controller.NoticeController;
using NoticeModel = global::Game.Model.NoticeModel;
using Utility = global::Tools.Utility;

namespace Revival.Game.Notice
{
    /// <summary>ActivityTemp: one activity.</summary>
    public sealed class ActivityTemp
    {
        public int ActivityId;
        public int ActivityType;
        public string Title = "";
        public string Desc = "";
        public int StartDate;
        public int EndDate;
        public string BgUrl = "";
        public int IsValid;
    }

    /// <summary>ActivityConTemp: one condition (reward slot) of an activity.</summary>
    public sealed class ActivityCon
    {
        public int ActivityId;
        public int ConId;
        public int ConType;
        public int Param1;
        public int Param2;
        public string Param3 = "";
        public int AwardId1;
        public int AwardId2;
    }

    /// <summary>Activity: the template and its conditions (the Lua tables { activityTemp, activityConTemp }).</summary>
    public sealed class ActivityData
    {
        public ActivityTemp Temp;   // null when the message had none
        public List<ActivityCon> Cons = new List<ActivityCon>();
    }

    /// <summary>ActivityUserData: what the player already took.</summary>
    public sealed class ActivityUser
    {
        public int ActivityId;
        public int ConId;
        public int Param1;
        public int Param2;
        public string Param3 = "";
        public int IsReward;
        public int TakeTime;
        public int CreateTime;
    }

    /// <summary>One row of the dialog's list in the activity tab (the Lua tables { isOn, title, activityData }).</summary>
    public sealed class ActivityEntry
    {
        public bool IsOn;
        public string Title;
        public ActivityData Data;
    }

    /// <summary>A reward shown on an activity row (GetActivityConAward: { icon, num }).</summary>
    public sealed class ActivityAward
    {
        public string Icon;
        public int Num;
    }

    [RevivalModule(Order = 100)]
    public sealed class NoticeBoard : RevivalModule
    {
        // g_PanelNames (Module.lua)
        public const string PanelNotice = "Notice/NoticeUIPanel";
        public const string PanelActive1 = "Notice/Active1UIPanel";
        public const string PanelActive2 = "Notice/Active2UIPanel";
        public const string PanelActive3 = "Notice/Active3UIPanel";

        static List<ActivityData> _activityData = new List<ActivityData>();   // m_ActivityData
        static List<ActivityUser> _activityUserData = new List<ActivityUser>();   // m_ActivityUserData

        /// <summary>m_IsLogined: never set (the assignment in Msg_response1002 is commented out in the original).</summary>
        public static bool IsLogined;

        public override void OnInit()
        {
            _activityData = new List<ActivityData>();
            _activityUserData = new List<ActivityUser>();
            IsLogined = false;
        }

        // ------------------------------------------------------------------------------------------------------ the dialog
        /// <summary>NoticeUIMgr.OpenNoticePanel (called by NoticeController.ShowNoticeLayer).</summary>
        public static void OpenNoticePanel()
        {
            try
            {
                NoticeWindows.OpenNotice();
            }
            catch (Exception e)
            {
                Debug.LogError("[Notice] OpenNoticePanel: " + e);
            }
        }

        /// <summary>NoticeUIMgr:OnCloseNoticePanel: closes the top layer (the dialog), then tells the NoticeController (its close callback).</summary>
        public static void OnCloseNoticePanel()
        {
            LayerManager.CloseLayer();
            global::Tools.Singleton<NoticeController>.Ref().ToDoCloseLayerCallback();
        }

        /// <summary>NoticeUIMgr:GetChildPanel: loads an activity panel into the dialog; null (and a log line) when it cannot be loaded.</summary>
        public static Active2Panel GetChildPanel(string loadPanelName, Transform parentTrans)
        {
            Active2Panel panel = NoticeWindows.LoadChildPanel(loadPanelName, parentTrans, PanelNotice);
            if (panel == null)
            {
                Debug.Log("error!, GetChildPanel " + PanelActive1);
            }
            return panel;
        }

        /// <summary>NoticeUIMgr.InitLeftLoopListItem (called by Tools.Utility.OnGetItemByIndex): the dialog fills the list item.</summary>
        public static void InitLeftLoopListItem(int index, LoopListViewItem obj)
        {
            EventBus.Send(EventID.UpdateLeftScrollViewItem, index, obj);
        }

        /// <summary>NoticeUIMgr:CallCSharpReqNotice: fetches the news (NoticeController.LuaGetNotice) for the dialog object and hands
        /// the list to the dialog (UpdateLeftScrollView).</summary>
        public static void CallCSharpReqNotice(GameObject obj)
        {
            // LuaGetNotice: the dialog layer is the object the request belongs to (nothing happens without it)
            LuaBaseDialogLayer layer = obj != null ? obj.GetComponent<LuaBaseDialogLayer>() : null;
            if (layer == null)
            {
                return;
            }
            global::Tools.Singleton<NoticeController>.Ref().GetNotice(layer, delegate
            {
                List<NoticeModel.Notice> notices = new List<NoticeModel.Notice>(global::Tools.Singleton<NoticeModel>.Ref().notices);
                EventBus.Send(EventID.UpdateLeftScrollView, notices);
            });
        }

        // ---------------------------------------------------------------------------------------------------- activities
        /// <summary>NoticeUIMgr:GetActivityType: 1 without data.</summary>
        public static int GetActivityType(ActivityData activityData)
        {
            if (activityData == null)
            {
                return 1;
            }
            ActivityTemp temp = activityData.Temp;
            return temp.ActivityType;
        }

        /// <summary>NoticeUIMgr:GetActivePanelFromActivityType: the panel of an activity type ("" = none).</summary>
        public static string GetActivePanelFromActivityType(int activityType)
        {
            string name = "";
            if (MapDefine.ActivityType.TimeAwardUI == activityType)
            {
                name = PanelActive2;
            }
            return name;
        }

        /// <summary>NoticeUIMgr:GetActivityConAward: the reward icons and counts of a condition (award 1, then award 2).</summary>
        public static List<ActivityAward> GetActivityConAward(ActivityCon activityConTemp)
        {
            List<ActivityAward> result = new List<ActivityAward>();
            if (activityConTemp == null)
            {
                return result;
            }
            List<int> awardIds = new List<int>();
            if (activityConTemp.AwardId1 > 0)
            {
                awardIds.Add(activityConTemp.AwardId1);
            }
            if (activityConTemp.AwardId2 > 0)
            {
                awardIds.Add(activityConTemp.AwardId2);
            }
            for (int i = 0; i < awardIds.Count; i++)
            {
                Cfg_Award_JsonReader awards = Utility.GetCfgJson("Cfg_Award_Json.json") as Cfg_Award_JsonReader;
                if (awards == null)
                {
                    continue;
                }
                foreach (KeyValuePair<int, global::Game.Config.Cfg_Award_JsonData> awardKv in awards.DataInFile)
                {
                    global::Game.Config.Cfg_Award_JsonData award = awardKv.Value;
                    if (awardIds[i] != award.id)
                    {
                        continue;
                    }
                    Cfg_Item_JsonReader items = Utility.GetCfgJson("Cfg_Item_Json.json") as Cfg_Item_JsonReader;
                    if (items == null)
                    {
                        continue;
                    }
                    foreach (KeyValuePair<int, global::Game.Config.Cfg_Item_JsonData> itemKv in items.DataInFile)
                    {
                        global::Game.Config.Cfg_Item_JsonData item = itemKv.Value;
                        if (item.itemId == award.itemId1)
                        {
                            ActivityAward a = new ActivityAward();
                            a.Icon = item.icon;
                            a.Num = award.itemNum1;
                            result.Add(a);
                            break;
                        }
                    }
                }
            }
            return result;
        }

        /// <summary>NoticeUIMgr:CheckComplete: the player can take the condition now (not taken yet, and the local hour is inside its
        /// time window param1 ..param2).</summary>
        public static bool CheckComplete(ActivityCon activityConTemp)
        {
            int nowHourTime = DateTime.Now.Hour;
            bool isComplete = false;
            for (int i = 0; i < _activityUserData.Count; i++)
            {
                ActivityUser userData = _activityUserData[i];
                if (userData.ActivityId == activityConTemp.ActivityId && userData.ConId == activityConTemp.ConId)
                {
                    if (userData.IsReward == 0 && activityConTemp.Param1 <= nowHourTime && activityConTemp.Param2 > nowHourTime)
                    {
                        isComplete = true;
                        break;
                    }
                }
            }
            return isComplete;
        }

        /// <summary>NoticeUIMgr:UpdateActivityData: the valid activities that have not ended.</summary>
        static List<ActivityData> UpdateActivityData(List<ActivityData> data)
        {
            long nowTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            List<ActivityData> result = new List<ActivityData>();
            for (int i = 0; i < data.Count; i++)
            {
                ActivityTemp temp = data[i].Temp;
                if (temp != null && temp.IsValid != 0 && temp.EndDate >= nowTime)
                {
                    result.Add(data[i]);
                }
            }
            return result;
        }

        /// <summary>NoticeUIMgr:InitActivityUserData: copies the player's activity data from the login (NoticeModel.ActivityUserDatas).</summary>
        static void InitActivityUserData()
        {
            _activityUserData = new List<ActivityUser>();
            List<global::Protocol.ActivityUserData> list = global::Tools.Singleton<NoticeModel>.Ref().ActivityUserDatas;
            for (int i = 0; i < list.Count; i++)
            {
                ActivityUser u = new ActivityUser();
                u.ActivityId = list[i].ActivityId;
                u.ConId = list[i].ConId;
                u.Param1 = list[i].Param1;
                u.Param2 = list[i].Param2;
                u.Param3 = list[i].Param3;
                u.IsReward = list[i].IsReward;
                u.TakeTime = list[i].TakeTime;
                u.CreateTime = list[i].CreateTime;
                _activityUserData.Add(u);
            }
        }

        /// <summary>NoticeUIMgr:UpdateUserActivityData: replaces the entry of that activity and condition.</summary>
        static void UpdateUserActivityData(ActivityUser userData)
        {
            for (int i = 0; i < _activityUserData.Count; i++)
            {
                ActivityUser tempData = _activityUserData[i];
                if (tempData.ActivityId == userData.ActivityId && tempData.ConId == userData.ConId)
                {
                    _activityUserData[i] = userData;
                    break;
                }
            }
        }

        // the list rows of the activity tab: the first one is open
        static List<ActivityEntry> BuildEntries()
        {
            List<ActivityEntry> table = new List<ActivityEntry>();
            for (int i = 0; i < _activityData.Count; i++)
            {
                ActivityEntry e = new ActivityEntry();
                e.IsOn = i == 0;
                e.Title = _activityData[i].Temp.Title;
                e.Data = _activityData[i];
                table.Add(e);
            }
            return table;
        }

        // ------------------------------------------------------------------------------------------------------ messages
        // message parsing (field numbers: see the header)
        static ActivityData ParseActivity(PbMsg m)
        {
            ActivityData a = new ActivityData();
            if (m.Has(1))
            {
                PbMsg t = m.Msg(1);
                ActivityTemp temp = new ActivityTemp();
                temp.ActivityId = t.Int(1);
                temp.ActivityType = t.Int(2);
                temp.Title = t.Str(3);
                temp.Desc = t.Str(4);
                temp.StartDate = t.Int(5);
                temp.EndDate = t.Int(6);
                temp.BgUrl = t.Str(7);
                temp.IsValid = t.Int(8);
                a.Temp = temp;
            }
            List<PbMsg> cons = m.Msgs(2);
            for (int i = 0; i < cons.Count; i++)
            {
                ActivityCon c = new ActivityCon();
                c.ActivityId = cons[i].Int(1);
                c.ConId = cons[i].Int(2);
                c.ConType = cons[i].Int(3);
                c.Param1 = cons[i].Int(4);
                c.Param2 = cons[i].Int(5);
                c.Param3 = cons[i].Str(6);
                c.AwardId1 = cons[i].Int(7);
                c.AwardId2 = cons[i].Int(8);
                a.Cons.Add(c);
            }
            return a;
        }

        static List<ActivityData> ParseActivities(PbMsg msg)
        {
            List<ActivityData> list = new List<ActivityData>();
            List<PbMsg> items = msg.Msgs(1);
            for (int i = 0; i < items.Count; i++)
            {
                list.Add(ParseActivity(items[i]));
            }
            return list;
        }

        static ActivityUser ParseUser(PbMsg m)
        {
            ActivityUser u = new ActivityUser();
            u.ActivityId = m.Int(1);
            u.ConId = m.Int(2);
            u.Param1 = m.Int(3);
            u.Param2 = m.Int(4);
            u.Param3 = m.Str(5);
            u.IsReward = m.Int(6);
            u.TakeTime = m.Int(7);
            u.CreateTime = m.Int(8);
            return u;
        }

        // the list goes to the dialog only while it is open
        static void SendEntries()
        {
            List<ActivityEntry> table = BuildEntries();
            if (NoticeWindows.IsOpened(PanelNotice))
            {
                EventBus.Send(EventID.UpdateLeftScrollView, table);
            }
        }

        /// <summary>Reqrequest2501: asks for the activity list (message 2501).</summary>
        public static void Reqrequest2501()
        {
            RevivalMsgs.Send(2501, new byte[0], true, null);
        }

        [RevivalMsg(2501)]
        void OnResponse2501(PbMsg msg)
        {
            _activityData = UpdateActivityData(ParseActivities(msg));
            _activityData.Sort(delegate (ActivityData a, ActivityData b)
            {
                return a.Temp.ActivityId.CompareTo(b.Temp.ActivityId);
            });
            List<ActivityEntry> table = BuildEntries();
            InitActivityUserData();
            if (NoticeWindows.IsOpened(PanelNotice))
            {
                EventBus.Send(EventID.UpdateLeftScrollView, table);
            }
        }

        /// <summary>Reqrequest2502: takes the reward of an activity condition (message 2502).</summary>
        public static void Reqrequest2502(int activityId, int conId)
        {
            RevivalMsgs.Send(2502, new PbWriter().Int(1, activityId).Int(2, conId), true, null);
        }

        [RevivalMsg(2502)]
        void OnResponse2502(PbMsg msg)
        {
            if (msg.Has(2))
            {
                UpdateUserActivityData(ParseUser(msg.Msg(2)));
                if (NoticeWindows.IsOpened(PanelActive2))
                {
                    EventBus.Send(EventID.UpdateActive2LeftScrollView);
                }
            }
            global::Tools.UITools.DispatchMessage("PlayerController.RefreshPlayerInfo");
        }

        // activity templates changed
        [RevivalMsg(2503)]
        void OnResponse2503(PbMsg msg)
        {
            _activityData = UpdateActivityData(ParseActivities(msg));
            SendEntries();
        }

        // the player's activity data changed
        [RevivalMsg(2504)]
        void OnResponse2504(PbMsg msg)
        {
            _activityUserData = new List<ActivityUser>();
            List<PbMsg> users = msg.Msgs(1);
            for (int i = 0; i < users.Count; i++)
            {
                _activityUserData.Add(ParseUser(users[i]));
            }
            SendEntries();
        }
    }
}
