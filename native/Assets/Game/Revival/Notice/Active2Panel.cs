// REVIVAL: The timed-award activity panel of the notice dialog (one row per time window, a button takes the reward). C# port of the
// original game's Active2UIPanel.lua (build/extracted/2.1/lua/TextAsset); the Lua file stays on disk until the last cut-over step.
//
// Prefab Assets/HotRes/UI/UI_Active/Active2.prefab, loaded as a child of the dialog by NoticeWindows.LoadChildPanel (activity type
// MapDefine.ActivityType.TimeAwardUI). The activity tab of the dialog is switched off in the revival (NoticePanel), so this panel
// only opens when the activity messages 2501-2504 are used (NoticeBoard).
//
// Items are numbered from 1 here, as in the Lua (the list view's own index is from 0).
using System;
using System.Collections.Generic;
using Revival.Game.Core;
using SuperScrollView;
using UnityEngine;
using UnityEngine.UI;
using AssetBundleManager = global::Game.Manager.AssetBundleManager;
using AudioMgr = global::Game.Manager.AudioMgr;

namespace Revival.Game.Notice
{
    public sealed class Active2Panel : NoticeWindow
    {
        public const string AssetName = "HotRes/UI/UI_Active/Active2";
        public const string FullAssetName = "Assets/HotRes/UI/UI_Active/Active2.prefab";

        // the award button's two looks: can be taken now / cannot
        const string AwardCanSelectIcon = "Assets/HotRes/UI/UI_Common/UI_Common_BadgeNum_Green.png";
        const string AwardUnselectIcon = "Assets/HotRes/UI/UI_Common/UI_Common_BadgeNum.png";

        sealed class AwardSlot
        {
            public Image Icon;
            public Text Num;
        }

        // the controls of one list item (m_ItemTranList[index])
        sealed class ItemRefs
        {
            public Text DesTxt;
            public Button AwardBtn;
            public Image AwardBtnIcon;
            public List<AwardSlot> AwardList = new List<AwardSlot>();
        }

        Dictionary<int, ItemRefs> _itemTranList = new Dictionary<int, ItemRefs>();
        List<ActivityCon> _activityConList = new List<ActivityCon>();   // m_ActivityConlist
        Dictionary<int, bool> _activityBtnState = new Dictionary<int, bool>();   // the award button of an item can be used
        LoopListView _leftScrollView;

        // OnEvent_UpdateActive2LeftScrollView (Window:RegisterEvent found it by name)
        protected override void RegisterEvents()
        {
            OnEvent(EventID.UpdateActive2LeftScrollView, OnEventUpdateActive2LeftScrollView);
        }

        void OnInitPanelData()
        {
            _itemTranList = new Dictionary<int, ItemRefs>();
            _activityConList = new List<ActivityCon>();
            _activityBtnState = new Dictionary<int, bool>();
        }

        /// <summary>The panel was loaded (NoticeWindows.LoadChildPanel).</summary>
        public void OnInitPanel()
        {
            OnInitPanelData();
            OnGetComponent();
            OnInitLeftScrollView(1);
            StartTimer(Update1S, 60f);
        }

        // every 60 seconds (the name is the original's): the rows' state depends on the hour
        void Update1S()
        {
            RefreshListView(_activityConList.Count);
        }

        void OnGetComponent()
        {
            _leftScrollView = Find<LoopListView>("Scroll View");
        }

        void OnInitLeftScrollView(int count)
        {
            _leftScrollView.ClearSnapData();
            _leftScrollView.InitListView(count, delegate (LoopListView leftScrollView, int index)
            {
                LoopListViewItem item = leftScrollView.NewListViewItem("Item1");
                OnInitItem(item, index + 1);
                return item;
            });
        }

        /// <summary>Shows an activity (its conditions as rows).</summary>
        public void Enter(ActivityData activityData)
        {
            if (activityData == null)
            {
                return;
            }

            _activityBtnState = new Dictionary<int, bool>();
            _activityConList = activityData.Cons;
            FullUI();
        }

        void FullUI()
        {
            RefreshListView(_activityConList.Count);
        }

        void OnInitItem(Component obj, int index)
        {
            OnGetItemComponent(obj, index);
            ShowContentUI(index);
        }

        void OnGetItemComponent(Component obj, int index)
        {
            _activityBtnState[index] = false;

            ItemRefs r = new ItemRefs();
            _itemTranList[index] = r;
            // the client renames the "Text" of the prefab "Text_AutoReSize" at runtime
            Transform des = obj.transform.Find("Text_AutoReSize");
            if (des == null)
            {
                des = obj.transform.Find("Text");
            }
            r.DesTxt = des.GetComponent<Text>();
            r.AwardBtn = obj.transform.Find("AwardBtn").GetComponent<Button>();
            r.AwardBtnIcon = obj.transform.Find("AwardBtn").GetComponent<Image>();

            AwardSlot slot1 = new AwardSlot();
            slot1.Icon = obj.transform.Find("award1Icon").GetComponent<Image>();
            slot1.Num = obj.transform.Find("Award1Num").GetComponent<Text>();
            r.AwardList.Add(slot1);
            AwardSlot slot2 = new AwardSlot();
            slot2.Icon = obj.transform.Find("award2Icon").GetComponent<Image>();
            slot2.Num = obj.transform.Find("Award2Num").GetComponent<Text>();
            r.AwardList.Add(slot2);

            r.AwardBtn.onClick.RemoveAllListeners();
            r.AwardBtn.onClick.AddListener(delegate
            {
                AudioMgr.PlayEffect(MapDefine.CommonSound.Btn003);
                bool usable;
                if (_activityBtnState.TryGetValue(index, out usable) && !usable)
                {
                    return;
                }
                if (index < 1 || index > _activityConList.Count)
                {
                    return;
                }

                ActivityCon con = _activityConList[index - 1];
                bool isComplete = NoticeBoard.CheckComplete(con);
                if (!isComplete)
                {
                    RefreshListView(_activityConList.Count);
                    return;
                }

                NoticeBoard.Reqrequest2502(con.ActivityId, con.ConId);
            });
        }

        void RefreshListView(int count)
        {
            _leftScrollView.SetListItemCount(count, true);
            _leftScrollView.RefreshAllShownItem();
        }

        void RefreshButtonStatus(int index)
        {
            ItemRefs r;
            if (index < 1 || index > _activityConList.Count || !_itemTranList.TryGetValue(index, out r))
            {
                return;
            }
            ActivityCon con = _activityConList[index - 1];

            bool isComplete = NoticeBoard.CheckComplete(con);
            if (isComplete)
            {
                r.AwardBtnIcon.sprite = AssetBundleManager.Instance.LuaLoadSprite(AwardCanSelectIcon);
            }
            else
            {
                r.AwardBtnIcon.sprite = AssetBundleManager.Instance.LuaLoadSprite(AwardUnselectIcon);
            }

            _activityBtnState[index] = isComplete;
            r.DesTxt.text = con.Param1 + "--" + con.Param2;
            List<ActivityAward> awardList = NoticeBoard.GetActivityConAward(con);
            int shown = Math.Min(awardList.Count, r.AwardList.Count);
            for (int i = 0; i < shown; i++)
            {
                r.AwardList[i].Icon.sprite = AssetBundleManager.Instance.LuaLoadSprite(awardList[i].Icon);
                r.AwardList[i].Num.text = "x" + awardList[i].Num;
                r.AwardList[i].Icon.gameObject.SetActive(true);
                r.AwardList[i].Num.gameObject.SetActive(true);
            }

            for (int i = shown; i < r.AwardList.Count; i++)
            {
                r.AwardList[i].Icon.gameObject.SetActive(false);
                r.AwardList[i].Num.gameObject.SetActive(false);
            }
        }

        void ShowContentUI(int index)
        {
            RefreshButtonStatus(index);
        }

        // a reward was taken (NoticeBoard, message 2502): the rows are drawn again
        void OnEventUpdateActive2LeftScrollView(object[] args)
        {
            RefreshListView(_activityConList.Count);
        }
    }
}
