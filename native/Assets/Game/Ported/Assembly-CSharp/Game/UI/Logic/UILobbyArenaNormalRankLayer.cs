// Ported from the 2.1 arm64 build (Game.UI.Logic.UILobbyArenaNormalRankLayer). All methods ported, incl. the .ctor
// field initializers.
// REVIVAL: the month picker's list is fitted to its rows (Revival.Game.DropdownFit).
using Tools;
using System;
using System.Collections.Generic;
using System.Linq;
using Game.Controller;
using Game.Manager;
using Game.Model;
using Game.UI.UIMgr;
using Protocol;
using SuperScrollView;
using UnityEngine;
using UnityEngine.UI;

namespace Game.UI.Logic
{
	public class UILobbyArenaNormalRankLayer : BaseDialogLayer
	{
		public LoopListView LoopListView;

		public UILobbyArenaNormalRankItem MyRecord;

		public Text TitleTxt;

		public Text CountDownTitleTxt;

		public Text CountDownTxt;

		public Dropdown DropdownDate;

		private response3000 _rankData;

		private int _currentMonthIndex;

		private MainUIModel.PVPType _curLobbyType;

		private List<string> _formatMonths = new List<string>();

		private List<string> _months = new List<string>();

		public Toggle ToggleArena;

		public Toggle ToggleRank;

		public override void OnEnter(Intent intent)
		{
			base.OnEnter(intent);
			Bundle extras = intent.GetExtras();
			if (extras != null)
			{
				_curLobbyType = (MainUIModel.PVPType)extras.GetInt("curLobbyType");
			}
		}

		protected override void OnDestroy()
		{
			base.OnDestroy();
			DestotyToggleClickListener();
			_months.Clear();
			_formatMonths.Clear();
		}

		private void Start()
		{
			SetRankFuncIsOpen();
			SetToggle();
		}

		/// <summary>REVIVAL: the month last asked for, so the picker keeps showing it after the answer rebuilds the list.</summary>
		private string _askedMonth = "";

		private void ReqRank(string month = "")
		{
			_askedMonth = month ?? "";
			EnumRankType rankType = Singleton<RankController>.Ref().GetRankType(_curLobbyType);
			Singleton<RankController>.Ref().OnReq3000(rankType, 0, month);
		}

		private void SetTitle()
		{
			string key;
			switch (_curLobbyType)
			{
			case MainUIModel.PVPType.Normal:
				key = "UI_Lobby_MainLayer_Prefab_11";
				break;
			case MainUIModel.PVPType.Arena:
				key = "UI_Lobby_MainLayer_Prefab_12";
				break;
			case MainUIModel.PVPType.Rank:
				key = "UI_Lobby_MainLayer_Prefab_13";
				break;
			default:
				key = string.Empty;
				break;
			}
			TitleTxt.text = LanguageMgr.LanguageUI(key);
		}

		private void RefreshRankInfo()
		{
			CountDownTxt.gameObject.SetActive(_rankData.NextRefreshTime > 0);
			CountDownTitleTxt.gameObject.SetActive(_rankData.NextRefreshTime > 0);
			if (_rankData.NextRefreshTime > 0)
			{
				TimeSpan timeSpan = TimeTools.ConvertToDateTime(_rankData.NextRefreshTime) - TimeTools.ConvertToDateTime(Singleton<TimeTools>.Ref().GetServerTime());
				if (DropdownDate.value == 0)
				{
					CountDownTxt.text = string.Format(LanguageMgr.LanguageUI("UI_Lobby_PVPNew_17"), timeSpan.Days, timeSpan.Hours);
					CountDownTitleTxt.text = LanguageMgr.LanguageUI("UI_Lobby_PVPNew_12");
					CountDownTxt.gameObject.SetActive(true);
				}
			}
			if (DropdownDate.value >= 1)
			{
				CountDownTitleTxt.text = LanguageMgr.LanguageUI("UI_SeasonRank_Finish");
				CountDownTxt.gameObject.SetActive(false);
			}
			MyRecord.ShowPersonalInfo(_rankData.SelfRank);
			LoopListView.ClearSnapData();
			LoopListView.InitListView(_rankData.Ranks.Count, OnGetItemByIndex);
			OnReqPlayerNameProto();
		}

		private void OnReqPlayerNameProto()
		{
			List<int> list = new List<int>();
			foreach (NewArenaRank rank in _rankData.Ranks)
			{
				if (rank.UserId >= 10000 && !list.Contains(rank.UserId) && Singleton<PlayerNameModel>.Ref().GetPlayerNameData(rank.UserId) == null)
				{
					list.Add(rank.UserId);
				}
			}
			PlayerNameFactory.OnReqProtePlayerName(list);
		}

		private LoopListViewItem OnGetItemByIndex(LoopListView listView, int i)
		{
			LoopListViewItem loopListViewItem = listView.NewListViewItem("Item");
			loopListViewItem.GetComponent<UILobbyArenaNormalRankItem>().ShowPersonalInfo(_rankData.Ranks[i]);
			return loopListViewItem;
		}

		private void RefreshDropdownDate(List<string> months)
		{
			DropdownDate.ClearOptions();
			DropdownDate.AddOptions(FormatMonth(months));
			Revival.Game.DropdownFit.Apply(DropdownDate);   // REVIVAL: the list showed no rows (Revival.Game.DropdownFit)
			// REVIVAL: ClearOptions set the picker back to the first entry, so it always showed that one whatever was picked.
			int asked = months.IndexOf(_askedMonth);
			DropdownDate.SetValueWithoutNotify(asked > 0 ? asked : 0);
			DropdownDate.RefreshShownValue();
		}

		public void OnValueChange()
		{
			AudioMgr.PlayEffect(UIPlaySound.CommonSoundType.Btn001.ToString(), null, false, true);
			if (!string.IsNullOrEmpty(DropdownDate.captionText.text))
			{
				ReqRank(_months[DropdownDate.value]);
			}
		}

		private List<string> FormatMonth(List<string> months)
		{
			_formatMonths.Clear();
			for (int i = 0; i < months.Count; i++)
			{
				if (months[i].Contains("-"))
				{
					string[] array = months[i].Split('-');
					_formatMonths.Add(LanguageMgr.MonthLabel(array[0], array[1]));
					// As in the original: compares the month string with the _months list itself.
					if (months[i].Equals(_months))
					{
						_currentMonthIndex = i;
					}
				}
			}
			return _formatMonths;
		}

		public void OnClickRankType(Toggle toggle)
		{
			if (toggle.isOn)
			{
				GetLobbyTypeFromToggle(toggle);
				ReqRank("");
			}
		}

		private void GetLobbyTypeFromToggle(Toggle toggle)
		{
			_curLobbyType = (MainUIModel.PVPType)toggle.GetComponent<GameObjectData>().IntValue;
		}

		private void SetRankFuncIsOpen()
		{
			if (Singleton<PlayerModel>.Ref().GetFunctionState(FunctionType.Func_DuelMode) != response1616.Types.state.Used)
			{
				ToggleArena.interactable = false;
				UITools.RegisterClickListener(ToggleArena.gameObject, OnClickToggleArenaLock);
			}
			if (Singleton<PlayerModel>.Ref().GetFunctionState(FunctionType.Func_PeakMode) != response1616.Types.state.Used)
			{
				ToggleRank.interactable = false;
				UITools.RegisterClickListener(ToggleRank.gameObject, OnClickToggleRankLock);
			}
		}

		private void OnClickToggleArenaLock(GameObject go)
		{
			ToastManage.MakeUIText(LanguageMgr.LanguageUI("ui_common_tip_1"));
		}

		private void OnClickToggleRankLock(GameObject go)
		{
			ToastManage.MakeUIText(LanguageMgr.LanguageUI("ui_common_tip_1"));
		}

		private void DestotyToggleClickListener()
		{
			UITools.UnRegisterClickListener(ToggleArena.gameObject, OnClickToggleArenaLock);
			// As in the original: the rank toggle is unregistered with the arena handler too.
			UITools.UnRegisterClickListener(ToggleRank.gameObject, OnClickToggleArenaLock);
		}

		private void SetToggle()
		{
			if (_curLobbyType != MainUIModel.PVPType.Normal)
			{
				ToggleArena.isOn = false;
				ToggleRank.isOn = true;
			}
			else
			{
				ReqRank("");
			}
		}

		[EventMethod("RankController.EventRefreshRank")]
		private void OnRefreshRankInfo(params object[] param)
		{
			_rankData = param[0] as response3000;
			_months = _rankData.Months.ToList();
			RefreshRankInfo();
			RefreshDropdownDate(_months);
		}

		[EventMethod("FriendController.SearchSocialEvent")]
		private void OnSearchSocialEvent(params object[] param)
		{
			if (param != null && param.Length != 0 && param[0] is SocialModel.Social social)
			{
				Singleton<FriendController>.Ref().ShowSocialInfoDialog(social);
			}
		}
	}
}
