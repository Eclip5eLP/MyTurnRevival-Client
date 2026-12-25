// Ported from the 2.1 arm64 build (Game.UI.Logic.UIFriendGroupCardExchangeRecordItem). All methods ported.
using Game.Model;
using Tools;
using UnityEngine;
using UnityEngine.UI;

namespace Game.UI.Logic
{
	public class UIFriendGroupCardExchangeRecordItem : MonoBehaviour
	{
		public const string ItemKey = "UI_Lobby_FriendGroup_CardExchangeRecordItem";

		public Text TimeTxt;

		public Text FriendNameTxt;

		public Transform MyCardTrans;

		public Transform TargetCardTrans;

		public Transform PlayerNameRoot;

		private CommonCardItem _myCard;

		private CommonCardItem _targetCard;

		private PlayerNameBase _playerNameBase;

		private MomentModel.CardExchangeData.ExchangeRecord _exchangeRecord;

		public MomentModel.CardExchangeData.ExchangeRecord ExchangeRecord
		{
			get
			{
				return _exchangeRecord;
			}
			set
			{
				_exchangeRecord = value;
				Reset();
				InitUI();
			}
		}

		private void OnDestroy()
		{
			OnReleasePlayerName();
			DoRecycle();
		}

		private void Reset()
		{
			if (TimeTxt != null)
			{
				TimeTxt.text = string.Empty;
			}
			if (FriendNameTxt != null)
			{
				FriendNameTxt.text = string.Empty;
			}
			DoRecycle();
		}

		private void DoRecycle()
		{
			if (_myCard != null)
			{
				_myCard.DoRecycle();
				_myCard = null;
			}
			if (_targetCard != null)
			{
				_targetCard.DoRecycle();
				_targetCard = null;
			}
		}

		private void InitUI()
		{
			if (_exchangeRecord == null)
			{
				return;
			}
			if (_myCard == null)
			{
				_myCard = UIFriendGroupCardExchangeLineItem.CreateCardItem(MyCardTrans);
			}
			UIFriendGroupCardExchangeLineItem.RefreshCardItem(_myCard, _exchangeRecord.MyCardItemId, true);
			if (_targetCard == null)
			{
				_targetCard = UIFriendGroupCardExchangeLineItem.CreateCardItem(TargetCardTrans);
			}
			UIFriendGroupCardExchangeLineItem.RefreshCardItem(_targetCard, _exchangeRecord.TargetItemId, true);
			SetTimeTxt(_exchangeRecord.Time);
			CreatePlayerName();
		}

		private void SetTimeTxt(long time)
		{
			if (TimeTxt != null)
			{
				TimeTxt.text = TimeTools.ConvertToDateTime(time).ToString("yyyy/MM/dd HH:mm");
			}
		}

		private void SetNickName(int id, string defaultNickName)
		{
			FriendNameTxt.text = UIFriendGroupMomentItemBase.GetNickNameById(id, defaultNickName);
		}

		private void CreatePlayerName()
		{
			if (_exchangeRecord != null)
			{
				string nickNameById = UIFriendGroupMomentItemBase.GetNickNameById(_exchangeRecord.FriendId, _exchangeRecord.NickName);
				PlayerNameFactory.OnCreatePlayerName(ref _playerNameBase, PlayerNameRoot, nickNameById, _exchangeRecord.FriendId, 18, "#D5A681");
				Revival.Game.ProfileTap.Attach(_playerNameBase, _exchangeRecord.FriendId, base.transform);   // REVIVAL: a tap opens the profile
			}
		}

		private void OnReleasePlayerName()
		{
			PlayerNameFactory.OnReleasePlayerName(ref _playerNameBase);
			_playerNameBase = null;
		}
	}
}
