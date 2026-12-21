// Ported from the 2.1 arm64 IL2CPP code (Game.UI.Logic.UIMomentsLayer). All methods ported, incl. <CreateLoopListViewCo>d__23
// as a yield iterator and the <>c__DisplayClass27_0 predicate as a lambda.
using Tools;
using System;
using System.Collections;
using System.Collections.Generic;
using Game.Controller;
using Game.Model;
using Game.UI.UIMgr;
using SuperScrollView;
using UnityEngine;

namespace Game.UI.Logic
{
	[UIViewPath("UI_Lobby_FriendGroup_Moments_Prefab")]
	public class UIMomentsLayer : UIView<UIMomentsLayer>
	{
		public LoopListView LoopListView;

		public PullToRefreshAndClickToLoadMoreView PullToRefreshAndClickToLoadMoreView;

		public GameObject EmptyListObj;

		private const int MaxItemsPerPage = 30;

		private const string MomentItem = "MomentItem";

		private const string FightItem = "FightItem";

		private const string CardExchangeItem = "CardExchangeItem";

		public MomentModel.CircleType Type;

		private MomentModel _momentModel;

		private FriendController _friendController;

		private int _pageIndex;

		private Action _onRequestRefreshDataListFinished;

		private Action _onRequestLoadMoreDataListFinished;

		protected bool _initialized;

		private MomentModel.Moments momentModel
		{
			get
			{
				return _momentModel?.Get(Type);
			}
		}

		private int MaxViewItemCount
		{
			get
			{
				return GetTotalItemDataCount() + (HasMoreData() ? 2 : 1);
			}
		}

		protected override void Awake()
		{
			base.Awake();
			_friendController = Singleton<FriendController>.Ref();
			_momentModel = Singleton<MomentModel>.Ref();
			CreateLoopListViewAsync();
		}

		protected override void OnDestroy()
		{
			base.OnDestroy();
			StopCoroutine("CreateLoopListViewCo");
			if (momentModel != null)
			{
				momentModel.Clear();
			}
			_friendController = null;
		}

		public override void OnEnter(Bundle bundle)
		{
			base.OnEnter(bundle);
			if (_initialized)
			{
				RequestRefreshDataList(null);
			}
			Singleton<PlayerController>.Ref().OnReq1605(Constant.EnumGameModelType.Moments);
		}

		public override void OnResume()
		{
			base.OnResume();
			Singleton<PlayerController>.Ref().OnReq1605(Constant.EnumGameModelType.Moments);
		}

		public override void OnLeave()
		{
			base.OnLeave();
			_pageIndex = 0;
		}

		private void InitUI()
		{
			CreateLoopListViewAsync();
		}

		private void CreateLoopListViewAsync()
		{
			StopCoroutine("CreateLoopListViewCo");
			StartCoroutine("CreateLoopListViewCo");
		}

		private IEnumerator CreateLoopListViewCo()
		{
			yield return new WaitForEndOfFrame();
			yield return new WaitForEndOfFrame();
			CreateLoopListView();
			RequestRefreshDataList(null);
			_initialized = true;
		}

		private void CreateLoopListView()
		{
			// PORT?: the Action<Action> for the refresh request is an unresolved METHOD slot in the disassembly; the only
			// matching method is RequestRefreshDataList (load-more is RequestLoadMoreDataList, resolved).
			PullToRefreshAndClickToLoadMoreView.Init(GetTotalItemDataCount, HasMoreData, RequestRefreshDataList, RequestLoadMoreDataList);
			UITools.InitListView(LoopListView, MaxViewItemCount, OnGetItemByIndex);
			OnReqPlayerNameProto();
		}

		private void OnReqPlayerNameProto()
		{
			List<int> userIds = new List<int>();
			for (int i = 0; i < momentModel.Count; i++)
			{
				MomentModel.MomentBaseModel moment = momentModel.Get(i);
				if (moment is MomentModel.FightModel || moment is MomentModel.TweetModel || moment is MomentModel.SwapInfoModel)
				{
					ExistSameUserId(ref userIds, moment.PublisherId);
					foreach (MomentModel.Reply reply in moment.Replys)
					{
						ExistSameUserId(ref userIds, reply.ReviewerId);
					}
				}
			}
			PlayerNameFactory.OnReqProtePlayerName(userIds);
		}

		private List<string> GetTweetlistByUserId(int userId)
		{
			List<string> list = new List<string>();
			for (int i = 0; i < momentModel.Count; i++)
			{
				MomentModel.MomentBaseModel moment = momentModel.Get(i);
				if ((moment is MomentModel.FightModel || moment is MomentModel.TweetModel || moment is MomentModel.SwapInfoModel) && ExistSameUserId(userId, moment.PublisherId, moment.Replys))
				{
					list.Add(moment.TweetId);
				}
			}
			return list;
		}

		private bool ExistSameUserId(int userId, int pulishId, List<MomentModel.Reply> replys)
		{
			if (userId == pulishId)
			{
				return true;
			}
			return replys.Exists((MomentModel.Reply r) => r.ReviewerId == userId);
		}

		private void ExistSameUserId(ref List<int> userIds, int userId)
		{
			if (!userIds.Contains(userId) && Singleton<PlayerNameModel>.Ref().GetPlayerNameData(userId) == null)
			{
				userIds.Add(userId);
			}
		}

		private LoopListViewItem OnGetItemByIndex(LoopListView listView, int index)
		{
			if (index < 0 || index >= MaxViewItemCount)
			{
				return null;
			}
			LoopListViewItem item = PullToRefreshAndClickToLoadMoreView.OnGetItemByIndex(listView, index);
			if (item != null)
			{
				return item;
			}
			MomentModel.MomentBaseModel moment = momentModel.Get(index - 1);
			if (moment == null)
			{
				return null;
			}
			if (moment is MomentModel.FightModel)
			{
				item = listView.NewListViewItem("FightItem");
				UIFriendGroupFightItem fightItem = item.GetComponent<UIFriendGroupFightItem>();
				fightItem.CircleType = Type;
				fightItem.Moment = moment as MomentModel.FightModel;
			}
			else if (moment is MomentModel.TweetModel)
			{
				item = listView.NewListViewItem("MomentItem");
				UIFriendGroupMomentItem momentItem = item.GetComponent<UIFriendGroupMomentItem>();
				momentItem.CircleType = Type;
				momentItem.Moment = moment as MomentModel.TweetModel;
			}
			else if (moment is MomentModel.SwapInfoModel)
			{
				item = listView.NewListViewItem("CardExchangeItem");
				UIFriendGroupCardExchangeItem exchangeItem = item.GetComponent<UIFriendGroupCardExchangeItem>();
				exchangeItem.CircleType = Type;
				exchangeItem.Moment = moment as MomentModel.SwapInfoModel;
			}
			// (an unknown moment type leaves item null here and throws, as in the original)
			if (!item.IsInitHandlerCalled)
			{
				item.IsInitHandlerCalled = true;
			}
			return item;
		}

		private void SetEmptyList(bool empty)
		{
			if (EmptyListObj.activeSelf != empty)
			{
				EmptyListObj.SetActive(empty);
			}
		}

		private int GetTotalItemDataCount()
		{
			if (momentModel == null)
			{
				return 0;
			}
			return momentModel.Count;
		}

		private bool HasMoreData()
		{
			if (momentModel == null)
			{
				return false;
			}
			return momentModel.Count < momentModel.Total;
		}

		private void RequestRefreshDataList(Action onFinished)
		{
			_pageIndex = 0;
			_onRequestRefreshDataListFinished = onFinished;
			_friendController.OnReq1933(0, false, Type);
		}

		private void RequestLoadMoreDataList(Action onFinished)
		{
			int pageIndex = momentModel.PageIndex + 1;
			_onRequestLoadMoreDataListFinished = onFinished;
			_pageIndex = pageIndex;
			_friendController.OnReq1933(_pageIndex, false, Type);
		}

		[EventMethod("FriendController.RefreshMomentListEvent")]
		private void OnRefreshMomentListEvent(params object[] param)
		{
			if (param == null || param.Length == 0 || (MomentModel.CircleType)param[0] != Type)
			{
				return;
			}
			SetEmptyList(GetTotalItemDataCount() < 1);
			if (_onRequestRefreshDataListFinished != null)
			{
				_onRequestRefreshDataListFinished();
				return;
			}
			UITools.RefreshListView(LoopListView, MaxViewItemCount, true);
			OnReqPlayerNameProto();
		}

		// REVIVAL: the Circle's filter changed (Revival/CircleFilter.cs): load the list again
		[EventMethod("CircleFilter.ChangedEvent")]
		private void OnFilterChangedEvent(params object[] param)
		{
			if (_initialized)
			{
				RequestRefreshDataList(null);
			}
		}

		[EventMethod("FriendController.LoadMoreMomentsEvent")]
		private void OnLoadMoreMomentsEvent(params object[] param)
		{
			if (param == null || param.Length == 0 || (MomentModel.CircleType)param[0] != Type)
			{
				return;
			}
			if (_onRequestLoadMoreDataListFinished != null)
			{
				_onRequestLoadMoreDataListFinished();
			}
		}

		[EventMethod("FriendController.AddMomentEvent")]
		private void OnAddMomentEvent(params object[] param)
		{
			if (param == null || param.Length == 0 || (MomentModel.CircleType)param[0] != Type)
			{
				return;
			}
			SetEmptyList(false);
			UITools.RefreshListView(LoopListView, MaxViewItemCount);
			OnReqPlayerNameProto();
		}

		[EventMethod("FriendController.RemoveMomentEvent")]
		private void OnRemoveMomentEvent(params object[] param)
		{
			if (param == null || param.Length == 0 || (MomentModel.CircleType)param[0] != Type)
			{
				return;
			}
			SetEmptyList(GetTotalItemDataCount() < 1);
			UITools.RefreshListView(LoopListView, MaxViewItemCount);
		}

		[EventMethod("FriendController.SearchSocialEvent")]
		private void OnSearchSocialEvent(params object[] param)
		{
			if (param != null && param.Length != 0 && param[0] is SocialModel.Social social)
			{
				Singleton<FriendController>.Ref().ShowSocialInfoDialog(social);
			}
		}

		[EventMethod("FriendController.CancelCardExchangeEvent")]
		private void OnCancelCardExchangeEvent(params object[] param)
		{
			string swapId = (param != null && param.Length != 0) ? (param[0] as string) : null;
			if (!string.IsNullOrEmpty(swapId))
			{
				OnRemoveMomentEvent(Type);
			}
		}

		[EventMethod("FriendController.CardExchangeSuccessEvent")]
		private void OnCardExchangeSuccess(params object[] param)
		{
			string swapId = (param != null && param.Length != 0) ? (param[0] as string) : null;
			if (!string.IsNullOrEmpty(swapId))
			{
				OnRemoveMomentEvent(Type);
			}
		}
	}
}
