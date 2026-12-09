// Ported from the 2.1 arm64 build (Game.UI.Logic.UIRankView). All methods ported (incl. ctor field initializers).
// REVIVAL: the month picker's list is fitted to its rows (Revival.Game.DropdownFit).
using System;
using System.Collections.Generic;
using System.Linq;
using Game.Controller;
using Game.Manager;
using Game.Model;
using Game.UI.UIMgr;
using Protocol;
using SuperScrollView;
using Tools;
using UnityEngine;
using UnityEngine.UI;

namespace Game.UI.Logic
{
	[UIViewPath("UI_Lobby_Rank_View")]
	public class UIRankView : UIView<UIRankView>
	{
		public LoopListView LoopListView;

		public UILobbyArenaNormalRankItem MyRecord;

		public Text TextCardName;

		public Text CountDownTxt;

		public Text CountDownTitleTxt;

		public Dropdown DropdownDate;

		private int _SelectBattleType;

		private int _currentMonthIndex;

		private List<string> _formatMonths = new List<string>();

		private List<string> _months = new List<string>();

		private response3000 _rankData;

		private int _lastId;

		protected CardModel.BaseCard _baseCard;

		protected override void Awake()
		{
			base.Awake();
			OnRegisterEvent();
		}

		protected override void OnDestroy()
		{
			base.OnDestroy();
			UnRegisterEvent();
		}

		public override void OnEnter(Bundle bundle)
		{
			base.OnEnter(bundle);
			_baseCard = (bundle != null) ? bundle.GetObject<CardModel.BaseCard>("BaseCardKey") : null;
			if (_lastId != _baseCard.id)
			{
				ReqRank("");
			}
			_lastId = _baseCard.id;
		}

		/// <summary>REVIVAL: the month last asked for, so the picker keeps showing it after the answer rebuilds the list.</summary>
		private string _askedMonth = "";

		private void ReqRank(string month = "")
		{
			_askedMonth = month ?? "";
			EnumRankType rankType = Singleton<RankController>.Ref().GetRankType(_baseCard);
			Singleton<RankController>.Ref().OnReq3000(rankType, _baseCard.id, month);
		}

		public void OnRegisterEvent()
		{
			UITools.ReceiveMessage("RankController.EventRefreshRank", OnRefreshRankInfo);
		}

		public void UnRegisterEvent()
		{
			UITools.RemoveMessage("RankController.EventRefreshRank", OnRefreshRankInfo);
		}

		private string GetCardName()
		{
			switch (_baseCard.ty)
			{
			case CardModel.CardItemType.ItemCard:
				return (_baseCard as CardModel.ItemCard).cfg.itemName;
			case CardModel.CardItemType.EquipCard:
				return (_baseCard as CardModel.EquipCard).cfgItem.itemName;
			default:
				return (_baseCard as CardModel.HeroCard).cfg.hero_name;
			}
		}

		private void RefreshRankInfo()
		{
			TextCardName.text = GetCardName() + LanguageMgr.LanguageUI("UI_Lobby_PVPNew_11");
			CountDownTxt.gameObject.SetActive(_rankData.NextRefreshTime > 0);
			CountDownTitleTxt.gameObject.SetActive(_rankData.NextRefreshTime > 0);
			if (_rankData.NextRefreshTime > 0)
			{
				DateTime nextRefreshTime = TimeTools.ConvertToDateTime(_rankData.NextRefreshTime);
				TimeSpan timeSpan = nextRefreshTime.Subtract(TimeTools.ConvertToDateTime(Singleton<TimeTools>.Ref().GetServerTime()));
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
		}

		private void OnReqPlayerNameProto()
		{
			List<int> userIds = new List<int>();
			foreach (NewArenaRank rank in _rankData.Ranks)
			{
				if (rank != null && rank.UserId >= 10000 && !userIds.Contains(rank.UserId))
				{
					userIds.Add(rank.UserId);
				}
			}
			PlayerNameFactory.OnReqProtePlayerName(userIds);
		}

		private LoopListViewItem OnGetItemByIndex(LoopListView listView, int i)
		{
			LoopListViewItem item = listView.NewListViewItem("Item");
			UILobbyArenaNormalRankItem rankItem = item.GetComponent<UILobbyArenaNormalRankItem>();
			Debug.Log(string.Format("{0}", _rankData.Ranks));
			Debug.Log(string.Format("{0},{1}", _rankData.Ranks.Count, i));
			rankItem.ShowPersonalInfo(_rankData.Ranks[i]);
			return item;
		}

		private void OnRefreshRankInfo(params object[] param)
		{
			_rankData = param[0] as response3000;
			_months = _rankData.Months.ToList();
			OnReqPlayerNameProto();
			RefreshRankInfo();
			RefreshDropdownDate(_months);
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
					string[] parts = months[i].Split('-');
					_formatMonths.Add(LanguageMgr.MonthLabel(parts[0], parts[1]));
					// PORT?: the arm64 compares the month string with the _months list itself (object.Equals), so this never matches.
					if (months[i].Equals(_months))
					{
						_currentMonthIndex = i;
					}
				}
			}
			return _formatMonths;
		}
	}
}
