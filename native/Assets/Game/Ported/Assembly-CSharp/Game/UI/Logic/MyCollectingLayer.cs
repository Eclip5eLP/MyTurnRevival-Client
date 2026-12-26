// Ported from the 2.1 arm64 build (Game.UI.Logic.MyCollectingLayer, incl. <InitUICo>d__16). All methods ported.
using System.Collections;
using System.Collections.Generic;
using Game.Controller;
using Game.Manager;
using Game.Manager.RedMgr;
using Game.Model;
using Game.UI.UIMgr;
using Google.Protobuf.Collections;
using Protocol;
using SuperScrollView;
using Tools;
using UnityEngine;

namespace Game.UI.Logic
{
	public class MyCollectingLayer : BaseDialogLayer
	{
		public LoopListView LoopListView;

		public UIEmojiPanel UIEmojiPanel;

		[Header("下边边界")]
		public GameObject BottomBounds;

		[Header("红点")]
		public RectTransform CardBackRedPoint;

		public RectTransform EmojiRedPoint;

		public RectTransform MuRedPoint;

		private const int TYPE_COUNT = 3;

		private const int MAX_ITEMS_PER_LINE = 5;

		private CollectingModel _collectingModel;

		private CollectingType _collectingType;

		private UICollectingItem[] _inUsingItems = new UICollectingItem[(int)CollectingType.Map + 1]; // REVIVAL: TYPE_COUNT in 2.1

		private const float SCROLL_VELOCITY_THRESHOLD = 0.01f;

		private float _scrollBarValue;

		private Dictionary<int, List<int>> _addInViewPointDic = new Dictionary<int, List<int>>();

		public override void OnEnter(Intent intent)
		{
			base.OnEnter(intent);
			_collectingModel = Singleton<CollectingModel>.Ref();
			Singleton<CollectingModel>.Ref().Init();
			StartCoroutine(InitUICo());
			Singleton<PlayerController>.Ref().OnReq1605(Constant.EnumGameModelType.Collecting);
		}

		private void InitUISync()
		{
			StartCoroutine(InitUICo());
		}

		private IEnumerator InitUICo()
		{
			yield return Constant.WaitForEndOfFrame;
			InitUI();
			yield return 0;
		}

		protected override void OnDestroy()
		{
			base.OnDestroy();
			_addInViewPointDic.Clear();
		}

		public override void OnResume()
		{
			base.OnResume();
			Singleton<PlayerController>.Ref().OnReq1605(Constant.EnumGameModelType.Collecting);
		}

		public override void OnExit()
		{
			base.OnExit();
			RequestCollections();
			Singleton<CollectingModel>.Ref().ClearCache();
			SendServerRedState();
		}

		public override void OnRegisterEvent()
		{
			base.OnRegisterEvent();
			UITools.ReceiveMessage("UICollectingItem.OnSelectedEvent", OnSelectedItemEvent);
			UITools.ReceiveMessage("CollectingController.CollectionItemActivetedEvent", OnCollectionItemActivetedEvent);
		}

		private void InitUI()
		{
			// REVIVAL: no AddTab here: the maps tab is BattleMapPicker's (BattleMaps.AddTab, ServerMaps.cs, is upstream's)
			UITools.InitListView(LoopListView, TotalItemCount(_collectingType), OnGetItemByIndex);
			UIEmojiPanel.Init(TotalItemCount(CollectingType.Emoji), OnGetItemByIndex);
			// PORT?: the arm64 passes no array here (the handler ignores param); null vs an empty array is unobservable.
			OnRedPointRefreshEvent(null);
		}

		private void SetListActive(bool active)
		{
			LoopListView.gameObject.SetActive(active);
		}

		private void SetEmojiActive(bool active)
		{
			UIEmojiPanel.SetActive(active);
		}

		private void RequestCollections()
		{
			RepeatedField<int> repeatedField = new RepeatedField<int>();
			for (int i = 0; i < _inUsingItems.Length; i++)
			{
				if (i != (int)CollectingType.Emoji)
				{
					int inUsingID = _collectingModel.GetInUsingID((CollectingType)i);
					if (inUsingID >= 1 && (i < TYPE_COUNT || i == (int)CollectingType.Map)) // REVIVAL: + the map
					{
						repeatedField.Add(inUsingID);
					}
				}
			}
			repeatedField.AddRange(_collectingModel.EmojisInUsing());
			Singleton<CollectingController>.Ref().OnReq1613(repeatedField);
		}

		private void SendServerRedState()
		{
			foreach (KeyValuePair<int, List<int>> item in _addInViewPointDic)
			{
				Singleton<RedPointController>.Ref().OnSyncStateRedPosProto((RedPosType)item.Key, item.Value, Singleton<CollectingModel>.Ref().GetItemType((RedPosType)item.Key));
			}
		}

		public static int TotalItemCount(CollectingType collectingType)
		{
			return Singleton<CollectingModel>.Ref().Count(collectingType);
		}

		private LoopListViewItem OnGetItemByIndex(LoopListView listView, int index)
		{
			int maxItemsPerLine = MaxItemsPerLine(_collectingType);
			if (index < 0 || index >= _collectingModel.GetTotalLines(_collectingType, maxItemsPerLine))
			{
				return null;
			}
			int startIndex = maxItemsPerLine * index;
			int length = Mathf.Min(TotalItemCount(_collectingType) - startIndex, maxItemsPerLine);
			LoopListViewItem loopListViewItem = listView.NewListViewItem(UIGroupItemName(_collectingType));
			if (loopListViewItem != null)
			{
				UICollectingGroupItem uICollectingGroupItem = loopListViewItem as UICollectingGroupItem;
				uICollectingGroupItem.Init(startIndex, length, _collectingType != CollectingType.Emoji);
				AddItemInScrollRectView(uICollectingGroupItem);
			}
			return loopListViewItem;
		}

		private void AddItemInScrollRectView(UICollectingGroupItem item)
		{
			if (item == null)
			{
				return;
			}
			if (item.GetComponent<RectTransform>().position.y < BottomBounds.transform.position.y)
			{
				return;
			}
			UICollectingItem[] items = item.Items;
			for (int i = 0; i < items.Length; i++)
			{
				UICollectingItem uICollectingItem = items[i];
				if (uICollectingItem.gameObject.activeSelf && uICollectingItem.IsNew)
				{
					if (item.CollectingType == CollectingType.Map)
					{
						continue; // REVIVAL: the server keeps no red dots for maps; a tap clears the mark (UICollectingItem)
					}
					InViewPointDic(uICollectingItem.Item.ActivateItemID, uICollectingItem.GetRedPosType());
				}
			}
		}

		private int MaxItemsPerLine(CollectingType collectingType)
		{
			if (collectingType == CollectingType.Map)
			{
				return Revival.Game.BattleMaps.PerLine; // REVIVAL
			}
			if (collectingType != CollectingType.Emoji)
			{
				return MAX_ITEMS_PER_LINE;
			}
			return 4;
		}

		private string UIGroupItemName(CollectingType collectingType)
		{
			return "UI" + collectingType.ToString() + "GroupItem";
		}

		private void InViewPointDic(int shopId, RedPosType type)
		{
			List<int> value;
			if (_addInViewPointDic.TryGetValue((int)type, out value))
			{
				if (!value.Contains(shopId))
				{
					value.Add(shopId);
				}
			}
			else
			{
				value = new List<int>();
				value.Add(shopId);
				_addInViewPointDic.Add((int)type, value);
			}
		}

		public void OnToggleValueChanged(ToggleButton toggleButton)
		{
			AudioMgr.PlayEffect(UIPlaySound.CommonSoundType.Btn001.ToString(), null, false, true);
			string name = toggleButton.name;
			string text = name.Substring(toggleButton.name.IndexOf('_') + 1, 1);
			int result;
			if (string.IsNullOrEmpty(text) || !int.TryParse(text, out result))
			{
				return;
			}
			if (result == TYPE_COUNT)
			{
				result = (int)CollectingType.Map; // REVIVAL: the fourth tab
			}
			if ((int)_collectingType == result)
			{
				return;
			}
			_collectingType = (CollectingType)result;
			switch (_collectingType)
			{
			case CollectingType.CardBack:
			case CollectingType.Tombstone:
			case CollectingType.Map: // REVIVAL
				SetListActive(true);
				UIEmojiPanel.SetActive(false);
				UITools.RefreshListView(LoopListView, TotalItemCount(_collectingType), true);
				break;
			case CollectingType.Emoji:
				SetListActive(false);
				SetEmojiActive(true);
				break;
			}
		}

		public void OnClose()
		{
			LayerManager.CloseLayerJustName(new Intent(LayerType.UI_MyCollecting_Layer), true);
		}

		private void OnSelectedItemEvent(params object[] param)
		{
			CollectingType collectingType = (CollectingType)param[0];
			if ((int)collectingType > 2 && collectingType != CollectingType.Map)
			{
				return;
			}
			UICollectingItem uICollectingItem = param[1] as UICollectingItem;
			UICollectingItem uICollectingItem2 = _inUsingItems[(int)collectingType];
			if (uICollectingItem2 != null)
			{
				uICollectingItem2.SetHighlight(false);
			}
			_inUsingItems[(int)collectingType] = uICollectingItem;
			if (uICollectingItem != null && uICollectingItem.Item != null)
			{
				_collectingModel.SetInUsingID(_collectingType, uICollectingItem.Item.ActivateItemID);
			}
			uICollectingItem.SetHighlight(true);
		}

		private void OnCollectionItemActivetedEvent(params object[] param)
		{
			CollectingType collectingType = (CollectingType)param[0];
			if ((int)collectingType <= 2)
			{
				int id = (int)param[1];
				_collectingModel.SetStatus(collectingType, id, CollectingStatus.Activated);
			}
		}

		private void OnRedPointRefreshEvent(params object[] param)
		{
			Singleton<RedPointController>.Ref().CreateRedPoint(CardBackRedPoint, "Lobby.Collect.CardCollet.CardBack");
			Singleton<RedPointController>.Ref().CreateRedPoint(EmojiRedPoint, "Lobby.Collect.CardCollet.Emoji");
			Singleton<RedPointController>.Ref().CreateRedPoint(MuRedPoint, "Lobby.Collect.CardCollet.Monument");
			Singleton<RedPointController>.Ref().SetRedPointLeafNodeData("Lobby.Collect.CardCollet.CardBack");
			Singleton<RedPointController>.Ref().SetRedPointLeafNodeData("Lobby.Collect.CardCollet.Emoji");
			Singleton<RedPointController>.Ref().SetRedPointLeafNodeData("Lobby.Collect.CardCollet.Monument");
		}
	}
}
