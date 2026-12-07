// Ported from the 2.1 arm64 build (Game.UI.Logic.UIFriendGroupCardExchangeItem). All methods ported (incl. closures).
using System;
using System.Collections.Generic;
using Game.Controller;
using Game.Config;
using Game.Manager;
using Game.Model;
using Protocol;
using Tools;
using UnityEngine;
using UnityEngine.UI;

namespace Game.UI.Logic
{
	public class UIFriendGroupCardExchangeItem : UIFriendGroupMomentItemBase
	{
		public enum ExchangeState
		{
			Available = -1,
			Unavailable = 0,
			Unlock = -2,
			CopperCardLimit = 1,
			SilverCardLimit = 2,
			GoldCardLimit = 3,
			Limit = 4
		}

		public Text Title;

		public Transform LeftCardTrans;

		public Transform RightCardTrans;

		public Text LeftCardCountTxt;

		public Text RightCardCountTxt;

		public Image InIcon;

		public Image OutIcon;

		public GameObject WaitingExchangeObj;

		public Button ExchangeButton;

		public Text ExchangeButtonTxt;

		public Color NormalColor = Color.white;

		public Color DisabledColor = Color.gray;

		public GameObject CommentsObj;

		public GameObject MoreCommentsObj;

		private const int Min_Comments = 5;

		private CommonCardSimple _leftCard;

		private CommonCardSimple _rightCard;

		private ExchangeState _exchangeState;

		private bool _moreComments;

		private bool HasMoreComments
		{
			get
			{
				int count = (Moment != null && Moment.Replys != null) ? Moment.Replys.Count : 0;
				int shown = (CommentsObj != null) ? (CommentsObj.transform.childCount - 1) : 0;
				return shown < count;
			}
		}

		protected override void Awake()
		{
			UITools.ReceiveMessage("FriendController.AddMomentReplyEvent", OnAddMomentReplyEvent);
			UITools.ReceiveMessage("FriendController.RemoveMomentReplyEvent", OnRemoveMomentReplyEvent);
			UITools.ReceiveMessage("FriendController.CardExchangeCountChangedEvent", OnTradesLeftChanged);
			base.Awake();
		}

		protected override void OnDestroy()
		{
			UITools.RemoveMessage("FriendController.AddMomentReplyEvent", OnAddMomentReplyEvent);
			UITools.RemoveMessage("FriendController.RemoveMomentReplyEvent", OnRemoveMomentReplyEvent);
			UITools.RemoveMessage("FriendController.CardExchangeCountChangedEvent", OnTradesLeftChanged);
			base.OnDestroy();
			if (_leftCard != null)
			{
				_leftCard.DoRecycle();
				_leftCard = null;
			}
			if (_rightCard != null)
			{
				_rightCard.DoRecycle();
				_rightCard = null;
			}
		}

		public override void InitUI()
		{
			base.InitUI();
			if (Moment != null && (!_partialUpdates || _moreComments))
			{
				_moreComments = false;
				int startIndex;
				int endIndex;
				bool hasMoreComments = TryGetNextCommentIndex(out startIndex, out endIndex);
				RefreshCommentList(Moment.Replys, hasMoreComments, startIndex, endIndex, Moment.TweetId, Moment.PublisherId, Moment.Type);
				ForceRebuildLayoutImmediate();
			}
		}

		// REVIVAL: the server tells when today's trades are used up (Card_Accept_Limit, in effect until NextTime).
		private static bool NoTradesLeftToday()
		{
			PlayerModel.CoolDown cool = Singleton<PlayerModel>.Ref().GetCoolDownByKey("Card_Accept_Limit");
			return cool != null && cool.count > 0 && cool.nextTime > Singleton<TimeTools>.Ref().GetServerTime();
		}

		private void OnTradesLeftChanged(params object[] param)
		{
			if (Moment != null)
			{
				_exchangeState = ExchangeState.Available;
				UIUpdateOnce();
			}
		}

		public override void UIUpdateOnce()
		{
			if (Moment == null)
			{
				return;
			}
			MomentModel.SwapInfoModel swap = Moment as MomentModel.SwapInfoModel;
			int userId = Singleton<PlayerModel>.Ref().AccountInfo.userId;
			int publisherId = Moment.PublisherId;
			BagItem publisherItem = swap.PublisherItem;
			BagItem reviewerItem = swap.ReviewerItem;
			if (_leftCard == null)
			{
				_leftCard = CreateCardItem((publisherItem != null) ? publisherItem.Itemid : 0, LeftCardTrans);
			}
			if (_rightCard == null)
			{
				// PORT?: the arm64 tests PublisherItem (not ReviewerItem) for null here; kept as in the original.
				_rightCard = CreateCardItem((publisherItem != null) ? reviewerItem.Itemid : 0, RightCardTrans);
			}
			RefreshCardCountTxt(LeftCardCountTxt, (publisherItem != null) ? publisherItem.Itemnum : 0);
			RefreshCardCountTxt(RightCardCountTxt, (reviewerItem != null) ? reviewerItem.Itemnum : 0);
			bool isSponsor = userId == publisherId;
			SetTitle(isSponsor);
			SetExchangeIcon(!isSponsor);
			SetWaitingExchangeActive(isSponsor);
			SetExchangeButtonActive(!isSponsor);
			if (isSponsor)
			{
				return;
			}
			if (NoTradesLeftToday() || Singleton<MomentModel>.Ref().CardExchangeModel.GetCardExchangeLeftCount() < 1)
			{
				_exchangeState = ExchangeState.Limit;
			}
			else
			{
				if (reviewerItem == null)
				{
					_exchangeState = ExchangeState.Unavailable;
				}
				else
				{
					ItemModel.Item item = Singleton<ItemModel>.Ref().GetItem(reviewerItem.Itemid);
					if (item == null || item.num < reviewerItem.Itemnum)
					{
						_exchangeState = ExchangeState.Unavailable;
					}
				}
				if (publisherItem == null || Singleton<ItemModel>.Ref().GetItem(publisherItem.Itemid) == null)
				{
					_exchangeState = ExchangeState.Unlock;
				}
			}
			SetExchangeButtonState(_exchangeState);
		}

		public override void Reset()
		{
			base.Reset();
			if (!_partialUpdates)
			{
				Array.ForEach(CommentsObj.GetComponentsInChildren<UIFriendGroupMomentReplyItem>(), delegate(UIFriendGroupMomentReplyItem item)
				{
					item.DoRecycle();
				});
			}
		}

		public override void ResetOnce()
		{
			base.ResetOnce();
			_moreComments = false;
			Title.text = string.Empty;
			RightCardCountTxt.text = string.Empty;
			LeftCardCountTxt.text = string.Empty;
			SetWaitingExchangeActive(false);
			SetExchangeButtonActive(false);
			SetExchangeButtonEnabled(false);
			_exchangeState = ExchangeState.Available;
		}

		public override void DoRecycle()
		{
			base.DoRecycle();
			if (_leftCard != null)
			{
				_leftCard.DoRecycle();
				_leftCard = null;
			}
			if (_rightCard != null)
			{
				_rightCard.DoRecycle();
				_rightCard = null;
			}
		}

		public override string GetDeleteTips()
		{
			return LanguageMgr.LanguageUI("UI_Lobby_FriendGroup_Moments_Prefab_25");
		}

		public override void OnRequestDeleteMoment(Action callback)
		{
			if (Moment != null)
			{
				// The callback is not used (as in the original).
				Singleton<FriendController>.Ref().OnReq1943(Moment.TweetId);
			}
		}

		private void SetTitle(bool isSponsor)
		{
			Title.text = LanguageMgr.LanguageUI(isSponsor ? "UI_Lobby_FriendGroup_Moments_Prefab_14" : "UI_Lobby_FriendGroup_Moments_Prefab_13");
		}

		private static CommonCardSimple CreateCardItem(int id, Transform parent, Action<CommonCardItem> onClick = null)
		{
			CommonCardSimple card = UxShareManager.CreateShareUI<CommonCardSimple>("CommonCardSimple", parent);
			if (card != null)
			{
				card.Init(id, -1, -1, -1, -1);
				card.HideStar();
				card.SetTalentActive(false);
			}
			return card;
		}

		private void RefreshCardCountTxt(Text txt, int num)
		{
			string text = string.Format(LanguageMgr.LanguageUI("UI_Lobby_FriendGroup_Moments_Prefab_16"), num.ToString());
			if (txt != null)
			{
				txt.text = text;
			}
		}

		private void SetExchangeIcon(bool swapIn)
		{
			InIcon.enabled = swapIn;
			OutIcon.enabled = !swapIn;
		}

		private void SetWaitingExchangeActive(bool active = true)
		{
			if (WaitingExchangeObj != null && WaitingExchangeObj.activeSelf != active)
			{
				WaitingExchangeObj.SetActive(active);
			}
		}

		private void SetExchangeButtonActive(bool active = true)
		{
			if (ExchangeButton != null && ExchangeButton.gameObject.activeSelf != active)
			{
				ExchangeButton.gameObject.SetActive(active);
			}
		}

		private void SetExchangeButtonState(ExchangeState state)
		{
			string key;
			switch (state)
			{
			case ExchangeState.Unlock:
				key = "UI_Lobby_FriendGroup_Moments_Prefab_45";
				break;
			case ExchangeState.Available:
				key = "UI_Lobby_FriendGroup_Moments_Prefab_21";
				break;
			case ExchangeState.Unavailable:
				key = "UI_Lobby_FriendGroup_Moments_Prefab_36";
				break;
			case ExchangeState.CopperCardLimit:
			case ExchangeState.SilverCardLimit:
			case ExchangeState.GoldCardLimit:
			case ExchangeState.Limit:
				key = "UI_Lobby_FriendGroup_Moments_Prefab_38";
				break;
			default:
				key = string.Empty;
				break;
			}
			SetExchangeButtonEnabled(state == ExchangeState.Available);
			SetExchangeButtonLabel(LanguageMgr.LanguageUI(key));
		}

		private void ShowExchangeUnavailableTips(ExchangeState state)
		{
			string text = string.Empty;
			int rarity;
			switch (state)
			{
			case ExchangeState.Unlock:
			{
				Cfg_Item_JsonData config = null;
				MomentModel.SwapInfoModel swap = Moment as MomentModel.SwapInfoModel;
				if (swap != null && swap.PublisherItem != null && swap.PublisherItem.Itemid >= 1)
				{
					config = Cfg_Item_JsonReader.GetConfig(swap.PublisherItem.Itemid);
				}
				text = string.Format(LanguageMgr.LanguageUI("UI_Lobby_FriendGroup_Moments_Prefab_46"), (config != null) ? config.itemName : string.Empty);
				ToastManage.MakeUIText(text);
				return;
			}
			case ExchangeState.Unavailable:
				text = LanguageMgr.LanguageUI("UI_Lobby_FriendGroup_Moments_Prefab_37");
				ToastManage.MakeUIText(text);
				return;
			case ExchangeState.CopperCardLimit:
				text = LanguageMgr.LanguageUI("UI_Lobby_FriendGroup_Moments_Prefab_41");
				rarity = 1;
				break;
			case ExchangeState.SilverCardLimit:
				text = LanguageMgr.LanguageUI("UI_Lobby_FriendGroup_Moments_Prefab_40");
				rarity = 2;
				break;
			case ExchangeState.GoldCardLimit:
				text = LanguageMgr.LanguageUI("UI_Lobby_FriendGroup_Moments_Prefab_39");
				rarity = 3;
				break;
			case ExchangeState.Limit:
				text = LanguageMgr.LanguageUI("UI_Lobby_FriendGroup_Moments_Prefab_38");
				rarity = 4;
				break;
			default:
				ToastManage.MakeUIText(text);
				return;
			}
			if (Singleton<MomentModel>.Ref().CardExchangeModel.HasOngoingExchange(rarity))
			{
				text = text + LanguageMgr.LanguageUI("UI_Lobby_FriendGroup_Moments_Prefab_42");
			}
			ToastManage.MakeUIText(text);
		}

		private void SetExchangeButtonEnabled(bool enabled = true)
		{
			if (ExchangeButton != null)
			{
				// SpriteState of this Unity version is { highlighted, pressed, disabled }; the arm64 reads those fields.
				ExchangeButton.image.sprite = enabled ? ExchangeButton.spriteState.pressedSprite : ExchangeButton.spriteState.disabledSprite;
			}
			if (ExchangeButtonTxt != null)
			{
				ExchangeButtonTxt.color = enabled ? NormalColor : DisabledColor;
			}
		}

		private void SetExchangeButtonLabel(string text)
		{
			if (ExchangeButtonTxt != null)
			{
				ExchangeButtonTxt.text = text;
			}
		}

		private void SetMoreComments(bool more)
		{
			if (MoreCommentsObj != null)
			{
				MoreCommentsObj.SetActive(more);
				MoreCommentsObj.transform.SetAsLastSibling();
			}
		}

		private void RefreshCommentList(List<MomentModel.Reply> replys, bool hasMoreComments, int startIndex, int endIndex, string tweetId, int publisherId, TweetType tweetType)
		{
			if (replys != null)
			{
				CommentsObj.SetActive(replys.Count > 0);
				if (replys.Count >= 1)
				{
					int end = Mathf.Min(replys.Count, endIndex);
					// The arm64 passes TweetType.SwqpCard (4), not tweetType.
					for (int i = startIndex; i < end; i++)
					{
						UIFriendGroupMomentItem.CreateCommentItem(replys[i], tweetId, publisherId, TweetType.SwqpCard, CircleType, CommentsObj.transform);
					}
				}
			}
			else
			{
				CommentsObj.SetActive(false);
			}
			SetMoreComments(hasMoreComments);
			UITools.ForceRebuildLayoutImmediate(CommentsObj.GetComponent<RectTransform>());
		}

		private void RefreshCommentList(List<MomentModel.Reply> replys, string tweetId, int publisherId)
		{
			CommentsObj.SetActive(replys != null && replys.Count > 0);
			if (replys == null || replys.Count < 1)
			{
				return;
			}
			foreach (MomentModel.Reply reply in replys)
			{
				UIFriendGroupMomentItem.CreateCommentItem(reply, tweetId, publisherId, TweetType.SwqpCard, CircleType, CommentsObj.transform);
			}
		}

		private bool TryGetNextCommentIndex(out int startIndex, out int endIndex)
		{
			int count = (Moment != null && Moment.Replys != null) ? Moment.Replys.Count : 0;
			int shown = (CommentsObj != null) ? (CommentsObj.transform.childCount - 1) : 0;
			int step = (shown < 5) ? 5 : 25;
			if (shown >= 30)
			{
				step = 50;
			}
			startIndex = shown;
			endIndex = shown + step;
			return endIndex < count;
		}

		private UIFriendGroupMomentReplyItem GetReplyItem(int index)
		{
			if (CommentsObj == null)
			{
				return null;
			}
			Transform child = CommentsObj.transform.GetChild(index);
			if ((object)child == null)
			{
				return null;
			}
			return child.GetComponent<UIFriendGroupMomentReplyItem>();
		}

		public void OnExchangeButtonClicked()
		{
			if (IsInteractionForbbidden() || Moment == null)
			{
				return;
			}
			if (_exchangeState != ExchangeState.Available)
			{
				ShowExchangeUnavailableTips(_exchangeState);
				return;
			}
			UITools.ShowConfirm(LanguageMgr.LanguageUI("system_1"), LanguageMgr.LanguageUI("UI_Lobby_FriendGroup_Moments_Prefab_30"), LanguageMgr.LanguageUI("system_11"), delegate
			{
				MomentModel.SwapInfoModel swap = Moment as MomentModel.SwapInfoModel;
				FriendController friendController = Singleton<FriendController>.Ref();
				friendController.OnReq1941(swap.TweetId, swap.PublisherId, swap.PublisherItem, swap.ReviewerId, swap.ReviewerItem);
			}, null, null, "");
		}

		public void OnMoreReplyClicked()
		{
			if (Moment != null)
			{
				int startIndex;
				int endIndex;
				bool hasMoreComments = TryGetNextCommentIndex(out startIndex, out endIndex);
				RefreshCommentList(Moment.Replys, hasMoreComments, startIndex, endIndex, Moment.TweetId, Moment.PublisherId, Moment.Type);
				ForceRebuildLayoutImmediate();
				base.ParentListView.OnItemSizeChanged(base.ItemIndex);
			}
		}

		public void OnCommentClicked()
		{
			if (!IsInteractionForbbidden())
			{
				ShowMomentReplyLayer(Moment.TweetId, Moment.PublisherId, Moment.Avatar, GetNickNameById(Moment.PublisherId, Moment.NickName), string.Empty, Moment.Type, CircleType);
			}
		}

		private void OnAddMomentReplyEvent(params object[] param)
		{
			if (param != null && param.Length != 0 && Moment != null)
			{
				string tweetId = param[0] as string;
				if (!string.IsNullOrEmpty(tweetId) && tweetId.Equals(Moment.TweetId))
				{
					_moreComments = !HasMoreComments;
				}
			}
		}

		private void OnRemoveMomentReplyEvent(params object[] param)
		{
			if (param == null || param.Length == 0 || Moment == null)
			{
				return;
			}
			string tweetId = param[0] as string;
			if (string.IsNullOrEmpty(tweetId) || !tweetId.Equals(Moment.TweetId))
			{
				return;
			}
			string replyId = param[1] as string;
			int index = (int)param[2];
			UIFriendGroupMomentReplyItem replyItem = (index != -1) ? GetReplyItem(index) : null;
			if (replyItem != null && replyItem.Reply != null && replyItem.Reply.ReplyId == replyId)
			{
				replyItem.DoRecycle();
				if (CommentsObj != null)
				{
					CommentsObj.SetActive(Moment.Replys != null && Moment.Replys.Count > 0);
				}
				ForceRebuildLayoutImmediate();
				base.ParentListView.OnItemSizeChanged(base.ItemIndex);
			}
		}
	}
}
