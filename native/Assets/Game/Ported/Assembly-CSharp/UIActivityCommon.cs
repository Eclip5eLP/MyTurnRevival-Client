// Ported from the 2.1 arm64 build (UIActivityCommon). All methods ported, incl. the lambdas
// <>c.<GetHeroVoiceCondition>b__25_0/1 and <>c__DisplayClass40_0 (RefreshActivityAward); field initializers from .ctor
// (NoBtnDelta 474x384, IsBtnDelta 474x314, everyPageCount 4).
// SetContentData's switch on curIndex: jump table read from the .so (0..4 -> part1..part5).
// GetActivityTime: TimeSpan getters identified from their arm64 code as Days/Hours/Minutes.
using System;
using System.Collections.Generic;
using Tools;
using Game.Controller;
using Game.Manager;
using Game.Manager.RedMgr;
using Game.Model;
using Game.UI.Logic;
using Game.UI.UIMgr;
using Protocol;
using SuperScrollView;
using UnityEngine;
using UnityEngine.UI;

[UIViewPath("UIActive_Common_Prefab")]
public class UIActivityCommon : UIView<UIActivityCommon>
{
	public Image ImgBackground;

	public Image ImgTitle;

	public Image ImgFrame;

	public Text TxtDes;

	public GameObject BtnObj;

	public GameObject BtnTips;

	public Text TxtBtn;

	public Text TxtTips;

	public LoopListView LoopListView;

	public CommonHeroVoice CommonHero;

	public Toggle[] Tabs;

	public RectTransform[] RedPoints;

	private ActivityModel.ActivityItem _activityItem;

	private Vector2 NoBtnDelta = new Vector2(474f, 384f);

	private Vector2 IsBtnDelta = new Vector2(474f, 314f);

	private int curIndex;

	private int everyPageCount = 4;

	public override void OnEnter(Bundle bundle)
	{
		base.OnEnter(bundle);
		if (bundle != null)
		{
			_activityItem = bundle.GetObject<ActivityModel.ActivityItem>("activityItem");
		}
		OnInitUI();
	}

	protected override void OnDestroy()
	{
		base.OnDestroy();
	}

	public override void OnLeave()
	{
		base.OnLeave();
		if (CommonHero != null)
		{
			CommonHero.StopVoice();
		}
	}

	// REVIVAL: an event without tasks is an event boss (server/src/schedule.ts FESTIVE): its ranking (content/lua/Boss.lua) takes the tasks' place
	private bool IsBossEvent
	{
		get
		{
			return _activityItem != null && _activityItem.activityTask == null;
		}
	}

	private Transform _buttonParent;   // where the prefab has the button, set while a boss event has moved it

	private int _buttonIndex;

	private Vector2 _buttonAnchorMin;

	private Vector2 _buttonAnchorMax;

	private Vector2 _buttonPosition;

	/// <summary>The window is one object for all events: the next event gets it back without the ranking, with its tasks and its button.</summary>
	private void ClearBossEvent()
	{
		if (_buttonParent == null)
		{
			return;
		}
		RectTransform list = LoopListView.GetComponent<RectTransform>();
		Revival.Game.BossMode.LeaveEventPage(list);
		RectTransform button = BtnObj.GetComponent<RectTransform>();
		button.SetParent(_buttonParent, false);
		button.SetSiblingIndex(_buttonIndex);
		button.anchorMin = _buttonAnchorMin;
		button.anchorMax = _buttonAnchorMax;
		button.anchoredPosition = _buttonPosition;
		_buttonParent = null;
		LoopListView.gameObject.SetActive(true);
	}

	private void ShowBossEvent()
	{
		for (int i = 0; i < Tabs.Length; i++)
		{
			Tabs[i].gameObject.SetActive(false);
		}
		SetContentData();
		BtnTips.SetActive(false);
		BtnObj.SetActive(true);
		TxtBtn.text = Revival.Game.BossMode.CardTitle;
		RectTransform list = LoopListView.GetComponent<RectTransform>();
		RectTransform button = BtnObj.GetComponent<RectTransform>();
		if (_buttonParent == null)
		{
			_buttonParent = button.parent;
			_buttonIndex = button.GetSiblingIndex();
			_buttonAnchorMin = button.anchorMin;
			_buttonAnchorMax = button.anchorMax;
			_buttonPosition = button.anchoredPosition;
		}
		button.SetParent(list.parent, false);   // it is a child of the list, whose mask hides it
		button.anchorMin = button.anchorMax = list.anchorMin;
		button.anchoredPosition = list.anchoredPosition + new Vector2(NoBtnDelta.x / 2f, -318f);
		LoopListView.gameObject.SetActive(false);
		Revival.Game.BossMode.EventPage(list, _activityItem.id);
		SetHeroVoice();
	}

	private void OnInitUI()
	{
		ClearBossEvent();
		if (IsBossEvent)
		{
			ShowBossEvent();
			return;
		}
		if (_activityItem != null && _activityItem.activityTask.Count != 0)
		{
			ShowTab();
			OnRefreshUI();
			SetHeroVoice();
		}
	}

	private void OnRefreshUI()
	{
		CreateListView();
		SetContentData();
		SetBtnShow();
	}

	private void SetContentData()
	{
		string text;
		switch (curIndex)
		{
		case 0:
			text = _activityItem.eventCfg.part1;
			break;
		case 1:
			text = _activityItem.eventCfg.part2;
			break;
		case 2:
			text = _activityItem.eventCfg.part3;
			break;
		case 3:
			text = _activityItem.eventCfg.part4;
			break;
		case 4:
			text = _activityItem.eventCfg.part5;
			break;
		default:
			text = "";
			break;
		}
		TxtDes.text = text;
		TxtTips.text = GetActivityTime();
		LoadSprite(ImgBackground, _activityItem.eventCfg.floorImage);
		LoadSprite(ImgTitle, _activityItem.eventCfg.titleImage);
		LoadSprite(ImgFrame, _activityItem.eventCfg.describeFloorImage);
	}

	private void SetHeroVoice()
	{
		if (_activityItem != null && _activityItem.eventCfg != null)
		{
			CommonHero.HeroIcon = _activityItem.eventCfg.roleImage;
			CommonHero.LayerType = _activityItem.eventCfg.triggerVoice;
			CommonHero.PlayHeroVoice(GetHeroVoiceCondition());
		}
	}

	private void PlayerHeroVoice(VoiceModel.ConditionType condition)
	{
		if (CommonHero != null)
		{
			CommonHero.PlayHeroVoice(condition);
		}
	}

	private VoiceModel.ConditionType GetHeroVoiceCondition()
	{
		if (_activityItem.activityTask != null && _activityItem.activityTask.Count != 0)
		{
			if (_activityItem.activityTask.Exists((ActivityModel.ActivityTask s) => s.taskStats == ActivityModel.ActivityStatus.Received))
			{
				return VoiceModel.ConditionType.Condtn_1002;
			}
			if (_activityItem.activityTask.FindAll((ActivityModel.ActivityTask s) => s.taskStats == ActivityModel.ActivityStatus.Finished).Count == _activityItem.taskCfgs.Count)
			{
				return VoiceModel.ConditionType.Condtn_1003;
			}
		}
		return VoiceModel.ConditionType.Condtn_1001;
	}

	private string GetActivityTime()
	{
		if (_activityItem.eventCfg.startDate == 0 && _activityItem.eventCfg.endDate == 0 && _activityItem.eventCfg.bufferDate == 0)
		{
			return "";
		}
		int num = (int)Singleton<TimeTools>.Ref().GetServerTime();
		DateTime dateTime = TimeTools.ConvertToDateTime(_activityItem.eventCfg.endDate);
		TimeSpan timeSpan = dateTime - TimeTools.ConvertToDateTime(num);
		int days = timeSpan.Days;
		int hours = timeSpan.Hours;
		int minutes = timeSpan.Minutes;
		string arg;
		if (days >= 1)
		{
			arg = string.Format("{0}{1}", days, LanguageMgr.LanguageUI("UI_CommonActivity_Tip16"));
		}
		else if (hours >= 1)
		{
			arg = string.Format("{0}{1}", hours, LanguageMgr.LanguageUI("UI_CommonActivity_Tip17"));
		}
		else if (minutes >= 1)
		{
			arg = string.Format("{0}{1}", minutes, LanguageMgr.LanguageUI("UI_CommonActivity_Tip18"));
		}
		else
		{
			arg = "1" + LanguageMgr.LanguageUI("UI_CommonActivity_Tip18");
		}
		return string.Format(LanguageMgr.LanguageUI("UI_CommonActivity_Tip15"), arg);
	}

	private void SetBtnShow()
	{
		if (LoopListView == null)
		{
			return;
		}
		RectTransform component = LoopListView.transform.GetComponent<RectTransform>();
		if (component != null)
		{
			component.sizeDelta = (_activityItem.eventCfg.jumpButton == 0) ? NoBtnDelta : IsBtnDelta;
		}
		BtnObj.SetActive(_activityItem.eventCfg.jumpButton != 0);
		TxtBtn.text = LanguageMgr.LanguageUI("UI_CommonActivity_Tip08");
		BtnTips.SetActive(!string.IsNullOrEmpty(_activityItem.eventCfg.eventGuide));
	}

	private int GetCurItemCount(int index = -1)
	{
		if (index == -1)
		{
			index = curIndex;
		}
		int result = everyPageCount;
		if (everyPageCount * (index + 1) > _activityItem.activityTask.Count)
		{
			result = _activityItem.activityTask.Count % everyPageCount;
		}
		return result;
	}

	private void CreateListView()
	{
		LoopListView.ClearSnapData();
		bool isListViewInited = LoopListView.IsListViewInited;
		int curItemCount = GetCurItemCount(-1);
		if (isListViewInited)
		{
			LoopListView.SetListItemCount(curItemCount, true);
		}
		else
		{
			LoopListView.InitListView(curItemCount, OnGetItemByIndex, null);
		}
	}

	private LoopListViewItem OnGetItemByIndex(LoopListView listView, int i)
	{
		string itemPrefabName = "UIActive_Common_TaskItem";
		ActivityModel.ActivityTask activityTask = _activityItem.activityTask[curIndex * everyPageCount + i];
		if (activityTask.taskCfg != null && activityTask.taskCfg.conType == 18)
		{
			itemPrefabName = "UIActive_SpecTaskItem";
		}
		LoopListViewItem loopListViewItem = listView.NewListViewItem(itemPrefabName);
		UIActivityCommonTaskItem component = loopListViewItem.GetComponent<UIActivityCommonTaskItem>();
		component.OnInitUIPath(_activityItem.eventCfg);
		component.taskStats = activityTask;
		return loopListViewItem;
	}

	private void LoadSprite(Image imgIcon, string path)
	{
		if (imgIcon != null)
		{
			Sprite sprite = AssetBundleManager.Instance.LoadAsset<Sprite>(path);
			imgIcon.sprite = sprite;
			imgIcon.SetNativeSize();
		}
	}

	public void OnClickTips()
	{
		UITools.ShowScrollDialog(_activityItem.eventCfg.name, _activityItem.eventCfg.eventGuide, null, "", TextAnchor.UpperLeft);
	}

	private void ShowTab()
	{
		curIndex = -1;
		int count = _activityItem.activityTask.Count;
		int num = (count + everyPageCount - 1) / everyPageCount;
		for (int i = 0; i < Tabs.Length; i++)
		{
			Tabs[i].targetGraphic.GetComponent<Image>().sprite = AssetBundleManager.Instance.LoadAsset<Sprite>(_activityItem.eventCfg.eventTabDefault);
			Tabs[i].graphic.GetComponent<Image>().sprite = AssetBundleManager.Instance.LoadAsset<Sprite>(_activityItem.eventCfg.eventTabActive);
			Tabs[i].gameObject.SetActive(i < num);
			if (Tabs[i].gameObject.activeSelf)
			{
				CreateRedPoint(RedPoints[i], CheckHaveNewTask(i), CheckHaveReceivedTask(i));
			}
			if (num == 1)
			{
				Tabs[i].gameObject.SetActive(false);
			}
		}
		Tabs[0].isOn = false;
		Tabs[0].isOn = true;
	}

	private int CheckHaveReceivedTask(int index)
	{
		int curItemCount = GetCurItemCount(index);
		int num = everyPageCount * index;
		for (int i = num; i < num + curItemCount; i++)
		{
			if (_activityItem.activityTask[i].taskStats == ActivityModel.ActivityStatus.Received)
			{
				return 1;
			}
		}
		return 0;
	}

	private int CheckHaveNewTask(int index)
	{
		int curItemCount = GetCurItemCount(index);
		int num = everyPageCount * index;
		for (int i = num; i < num + curItemCount; i++)
		{
			if (_activityItem.activityTask[i].isNewTask && _activityItem.activityTask[i].IsAvailable)
			{
				return 1;
			}
		}
		return 0;
	}

	private TaskIds GetNewTaskIDs()
	{
		TaskIds taskIds = new TaskIds();
		int curItemCount = GetCurItemCount(-1);
		int num = curIndex * everyPageCount;
		for (int i = num; i < num + curItemCount; i++)
		{
			if (_activityItem.activityTask[i].isNewTask)
			{
				taskIds.TaskId.Add(_activityItem.activityTask[i].taskId);
			}
		}
		return taskIds;
	}

	private void ClickTab(int index)
	{
		curIndex = index;
		AsyncRedPoint();
		CreateListView();
		SetContentData();
	}

	public void OnClickSwitchTab(int index)
	{
		if (curIndex != index)
		{
			ClickTab(index);
		}
	}

	public void OnClickGoto()
	{
		if (IsBossEvent)
		{
			Revival.Game.BossMode.Open(_activityItem.id);
			return;
		}
		if (_activityItem.eventCfg.jumpButton == -1)
		{
			UITools.ShowBuyCurrencyDialog(CurrencyType.Diamond, null);
		}
		else if (_activityItem.eventCfg.jumpButton >= 1)
		{
			Singleton<MainUIController>.Ref().OnShowCardPool(_activityItem.eventCfg.jumpButton);
		}
	}

	[EventMethod("AtiveTaskController.RefreshActivityAward")]
	private void RefreshActivityAward(params object[] param)
	{
		if (param == null || param.Length < 1)
		{
			return;
		}
		int activityId = (int)param[0];
		if (_activityItem != null && _activityItem.id == activityId)
		{
			_activityItem = Singleton<ActivityModel>.Ref().ActivityList.Find((ActivityModel.ActivityItem s) => s.id == activityId);
			if (_activityItem != null)
			{
				OnRefreshUI();
				PlayerHeroVoice(VoiceModel.ConditionType.Condtn_3001);
			}
		}
	}

	[EventMethod("ActiveTaskController.OnRedPointNewTask", "AtiveTaskController.RefreshActivityAward")]
	private void RefreshRedPoint(params object[] param)
	{
		for (int i = 0; i < Tabs.Length; i++)
		{
			if (Tabs[i] != null && Tabs[i].gameObject.activeSelf)
			{
				CreateRedPoint(RedPoints[i], CheckHaveNewTask(i), CheckHaveReceivedTask(i));
			}
		}
	}

	private void CreateRedPoint(RectTransform redPointTran, int newTaskNum, int receivedTaskNum)
	{
		int redPointNum = Mathf.Max(newTaskNum, receivedTaskNum);
		Singleton<RedPointController>.Ref().CreateRedPoint(redPointTran, RedPointType.Img, redPointNum, null);
	}

	private void AsyncRedPoint()
	{
		Singleton<RedPointController>.Ref().OnSyncStateRedPossProto(RedPosType.ActivityTask, _activityItem.id, GetNewTaskIDs(), null);
		Singleton<RedPointController>.Ref().OnSyncStateRedPointMessage(RedPosType.Activity);
	}
}
