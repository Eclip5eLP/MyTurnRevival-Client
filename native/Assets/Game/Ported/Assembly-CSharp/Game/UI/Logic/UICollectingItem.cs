// Ported from the 2.1 arm64 IL2CPP code (Game.UI.Logic.UICollectingItem). All ported.
using Game.Controller;
using Game.Manager.RedMgr;
using Game.Model;
using Protocol;
using Tools;
using UnityEngine;
using UnityEngine.UI;

namespace Game.UI.Logic
{
	public class UICollectingItem : MonoBehaviour
	{
		public const string OnSelectedEvent = "UICollectingItem.OnSelectedEvent";

		public CollectingType CollectingType;

		public Image Icon;

		public Image ItemIcon;

		public Text ItemNum;

		public GameObject LockObj;

		public GameObject UsingObj;

		public GameObject ActiveTips;

		public GameObject NewObj;

		protected bool _partialUpdates;

		private CollectingModel.CollectingItem _collectingItem;

		public CollectingModel.CollectingItem Item
		{
			get
			{
				return _collectingItem;
			}
			set
			{
				_collectingItem = value;
				Reset();
				Init();
			}
		}

		public bool IsNew
		{
			get
			{
				if (_collectingItem == null)
				{
					return false;
				}
				if (Singleton<RedPointModel>.Ref().GetRedPosDataTypeFromID((int)GetRedPosType(), _collectingItem.ActivateItemID) != -1)
				{
					return true;
				}
				return Singleton<ItemModel>.Ref().ExistsNewAddItem(_collectingItem.ActivateItemID);
			}
		}

		protected virtual void Awake()
		{
			UITools.ReceiveMessage("UICollectingItem.OnSelectedEvent", OnItemSelectedEvent);
			UITools.ReceiveMessage("CollectingController.UpdateCollectingItemEvent", OnUpdateCollectingItemEvent);
			UITools.ReceiveMessage("CollectingController.CollectionItemActivetedEvent", OnCollectionItemActivetedEvent);
		}

		protected virtual void OnDestroy()
		{
			UITools.RemoveMessage("UICollectingItem.OnSelectedEvent", OnItemSelectedEvent);
			UITools.RemoveMessage("CollectingController.UpdateCollectingItemEvent", OnUpdateCollectingItemEvent);
			UITools.RemoveMessage("CollectingController.CollectionItemActivetedEvent", OnCollectionItemActivetedEvent);
		}

		protected virtual void Init()
		{
			if (_collectingItem != null)
			{
				if (!_partialUpdates)
				{
					UIUpdateOnce();
				}
				SetStatus();
				SetNewShow(IsNew);
			}
		}

		protected virtual void UIUpdateOnce()
		{
			if (_collectingItem == null)
			{
				return;
			}
			if (Icon != null)
			{
				Icon.sprite = UITools.LoadObject<Sprite>(_collectingItem.IconPath);
			}
			if (_collectingItem.Status == CollectingStatus.Unlocked && ItemIcon != null)
			{
				if (ItemIcon != null)
				{
					ItemIcon.sprite = UITools.LoadObject<Sprite>(_collectingItem.ConsumeIconPath);
				}
				if (ItemNum != null)
				{
					ItemNum.text = _collectingItem.ConsumeNum1.ToString();
				}
			}
		}

		protected virtual void Reset()
		{
			if (!_partialUpdates)
			{
				ResetOnce();
			}
			ResetStatus();
		}

		protected virtual void ResetOnce()
		{
			if (ItemNum != null)
			{
				ItemNum.text = string.Empty;
			}
		}

		protected virtual void SetStatus()
		{
			switch (_collectingItem.Status)
			{
			case CollectingStatus.Unlocked:
				if (ActiveTips != null)
				{
					ActiveTips.SetActive(true);
				}
				break;
			case CollectingStatus.Locked:
				if (LockObj != null)
				{
					LockObj.SetActive(true);
				}
				break;
			}
		}

		protected virtual void ResetStatus()
		{
			if (ActiveTips != null)
			{
				ActiveTips.SetActive(false);
			}
			if (LockObj != null)
			{
				LockObj.SetActive(false);
			}
			if (NewObj != null)
			{
				NewObj.SetActive(false);
			}
		}

		public virtual void SetHighlight(bool highlight = true)
		{
		}

		public void SetUsing(bool isUsing = true)
		{
			if (UsingObj != null)
			{
				UsingObj.SetActive(isUsing);
			}
		}

		public RedPosType GetRedPosType()
		{
			switch (CollectingType)
			{
			case CollectingType.Map: // REVIVAL
				return Revival.Game.BattleMaps.RedPos;
			case CollectingType.Emoji:
				return RedPosType.Face;
			case CollectingType.Tombstone:
				return RedPosType.Monument;
			case CollectingType.FlashCard:
				return RedPosType.CardBg;
			case CollectingType.Skin:
				return RedPosType.CardBg;
			case CollectingType.Avatar:
				return RedPosType.Avatar;
			case CollectingType.AvatarFrame:
				return RedPosType.AvatarFrame;
			default:
				return RedPosType.CardBg;
			}
		}

		public void SetNewShow(bool show)
		{
			if (NewObj != null)
			{
				NewObj.SetActive(show);
			}
		}

		public void OnClickNewObj()
		{
			if (NewObj != null && NewObj.activeSelf)
			{
				Singleton<RedPointController>.Ref().OnSyncStateRedPosProto(GetRedPosType(), _collectingItem.ActivateItemID, 1);
				SetNewShow(false);
			}
		}

		public virtual void OnItemClicked()
		{
			if (_collectingItem == null)
			{
				return;
			}
			OnClickNewObj();
			switch (_collectingItem.Status)
			{
			case CollectingStatus.Unlocked:
				ShowActivationConfirm();
				break;
			case CollectingStatus.Activated:
				UITools.DispatchMessage("UICollectingItem.OnSelectedEvent", CollectingType, this);
				break;
			case CollectingStatus.Locked:
				UITools.ShowAwardTips(_collectingItem.Tips, base.transform.position, Vector2.zero);
				break;
			}
		}

		protected virtual void ShowActivationConfirm()
		{
			CollectingController.ShowBuyOptionsLayer(CreateBuyOptionsModel());
		}

		protected virtual BuyOptionsModel CreateBuyOptionsModel()
		{
			if (_collectingItem == null)
			{
				return null;
			}
			return new BuyOptionsModel(CollectingType, _collectingItem.ActivateItemID, _collectingItem.Name, _collectingItem.IconPath, _collectingItem.ConsumeID1, _collectingItem.ConsumeNum1, _collectingItem.ConsumeID2, _collectingItem.ConsumeNum2, _collectingItem.ConsumeIconPath);
		}

		protected virtual void OnItemSelectedEvent(params object[] param)
		{
			if ((CollectingType)param[0] == CollectingType)
			{
				UICollectingItem uICollectingItem = param[1] as UICollectingItem;
				SetHighlight(_collectingItem != null && uICollectingItem._collectingItem.ID == _collectingItem.ID);
			}
		}

		protected virtual void OnUpdateCollectingItemEvent(params object[] param)
		{
			if (param != null && param.Length >= 1 && param[0] is CollectingModel.CollectingItem collectingItem && _collectingItem != null && _collectingItem.ID == collectingItem.ID)
			{
				_partialUpdates = true;
				Item = collectingItem;
				_partialUpdates = false;
			}
		}

		protected virtual void OnCollectionItemActivetedEvent(params object[] param)
		{
			if (param != null && param.Length >= 2 && (CollectingType)param[0] == CollectingType)
			{
				int num = (int)param[1];
				if (_collectingItem != null && _collectingItem.ID == num)
				{
					_collectingItem.SetStatus(CollectingStatus.Activated);
					ResetStatus();
					SetStatus();
				}
			}
		}
	}
}
