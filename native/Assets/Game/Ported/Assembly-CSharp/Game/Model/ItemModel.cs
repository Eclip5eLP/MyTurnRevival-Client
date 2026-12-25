// Ported from the 2.1 arm64 build (Game.Model.ItemModel incl. Item, <>c, <>c__DisplayClass28/33/34_0).
// All methods ported. Revival: none.
using System.Collections.Generic;
using System.Linq;
using Game.Manager;
using Game.Manager.RedMgr;
using Game.Config;
using Google.Protobuf.Collections;
using Protocol;
using Tools;

namespace Game.Model
{
	public class ItemModel : BaseModel
	{
		public class Item
		{
			public int id;

			public int num;

			public int flashCard;

			public Cfg_Item_JsonData cfg;

			public Item(int id, int num, int flashCard = 0)
			{
				this.id = id;
				this.num = num;
				this.flashCard = flashCard;
				(Singleton<CfgMgr>.Ref().GetFile("Cfg_Item_Json.json") as Cfg_Item_JsonReader).DataInFile.TryGetValue(id, out cfg);
			}
		}

		public Dictionary<int, Item> items;

		private Dictionary<int, List<Item>> _addNewItems;

		public ItemModel()
		{
			items = new Dictionary<int, Item>();
			_addNewItems = new Dictionary<int, List<Item>>();
		}

		public void Clear()
		{
			items.Clear();
			_addNewItems.Clear();
		}

		public bool Contains(int itemID, bool includeRelatedItem = false)
		{
			Item item = GetItem(itemID);
			bool result = item != null;
			if (item == null && includeRelatedItem)
			{
				Cfg_Item_JsonData config = Cfg_Item_JsonReader.GetConfig(itemID);
				if (config != null)
				{
					if (config.itemType == 8)
					{
						return SkinModel.OwnSkin(config.para1);
					}
					if (config.itemType == 3)
					{
						return Singleton<CardModel>.Ref().Get(config.para1) != null;
					}
					return false;
				}
			}
			return result;
		}

		public Item GetItem(int id)
		{
			Item value = null;
			items.TryGetValue(id, out value);
			return value;
		}

		public Item GetItem(CardModel.BaseCard baseCard)
		{
			switch (baseCard.ty)
			{
			case CardModel.CardItemType.HeroCard:
			{
				CardModel.HeroCard heroCard = baseCard as CardModel.HeroCard;
				if (heroCard == null)
				{
					return null;
				}
				return GetItem(heroCard.cfgLvUp.consumeId1);
			}
			case CardModel.CardItemType.EquipCard:
			{
				CardModel.EquipCard equipCard = baseCard as CardModel.EquipCard;
				if (equipCard == null)
				{
					return null;
				}
				return GetItem(equipCard.cfgLvUp.consumeId1);
			}
			default:
				return null;
			}
		}

		public void AddItem(Item item)
		{
			if (!items.ContainsKey(item.id))
			{
				items.Add(item.id, item);
			}
		}

		public bool CheckItemConsume(int consumeId, int consumeNum)
		{
			if (consumeNum == -1)
			{
				return false;
			}
			Item item = GetItem(consumeId);
			if (item == null)
			{
				return false;
			}
			return item.num >= consumeNum;
		}

		public void InitItems(RepeatedField<BagItem> bagItems)
		{
			Clear();
			if (bagItems == null)
			{
				return;
			}
			foreach (BagItem bagItem in bagItems)
			{
				AddItem(ParseItem(bagItem));
			}
			Singleton<CardModel>.Ref().InitItemCards(GetBattleItem());
		}

		public Item ParseItem(BagItem bagItem)
		{
			return new Item(bagItem.Itemid, bagItem.Itemnum, bagItem.FlashCard);
		}

		public void ParseAwards(RepeatedField<CAwardMsg> awardMsgs)
		{
			foreach (CAwardMsg awardMsg in awardMsgs)
			{
				ParseAward(awardMsg);
			}
		}

		public void ParseAward(CAwardMsg award)
		{
			if (award != null)
			{
				ParseAward(award.RealAward);
				ParseAward(award.ConvertMsg);
			}
		}

		public void ParseAward(ConvertMsg convertMsg)
		{
			if (convertMsg != null)
			{
				ParseAward(convertMsg.RealAward);
				ParseAward(convertMsg.ToRealAward);
			}
		}

		private void ParseAward(AwardMsg award)
		{
			if (award != null)
			{
				ParseItemAward(award);
				ParseHeroAward(award);
				ParseEquipAward(award);
				Singleton<ActiveTaskModel>.Ref().MonitorActiveTaskEvent(award);
			}
		}

		public Item ParseItemAward(AwardMsg awardMsg)
		{
			if (awardMsg.Bagitem == null)
			{
				return null;
			}
			Item item = ParseItem(awardMsg.Bagitem);
			if (item == null || item.cfg == null)
			{
				return null;
			}
			if (item.cfg.itemType == 16)
			{
				Singleton<FlashCardModel>.Ref().Add(awardMsg.Bagitem);
			}
			return Refresh(item);
		}

		public void ParseHeroAward(AwardMsg awardMsg)
		{
			if (awardMsg.Role != null)
			{
				CardModel.HeroCard baseCard = Singleton<CardModel>.Ref().ParseHeroCard(awardMsg.Role);
				Singleton<CardModel>.Ref().Refresh(baseCard);
			}
		}

		public void ParseEquipAward(AwardMsg awardMsg)
		{
			if (awardMsg.Equip != null)
			{
				CardModel.EquipCard baseCard = Singleton<CardModel>.Ref().ParseEquipCard(awardMsg.Equip);
				Singleton<CardModel>.Ref().Refresh(baseCard);
			}
		}

		private Item Refresh(Item pItem)
		{
			Item item = GetItem(pItem.id);
			if (item != null)
			{
				item.num = pItem.num;
				pItem = item;
			}
			else
			{
				AddItem(pItem);
				if (!Singleton<TutorialModel>.Ref().IsTutorialLevel())
				{
					AddNewItemToNewItemDic(pItem);
					Singleton<RedPointController>.Ref().OnNewCosmetic(pItem.cfg.GetItemType()); // REVIVAL
					CardDetailModel.CheckUnlock(pItem);
				}
			}
			if (pItem.cfg.itemType == 6)
			{
				CardModel cardModel = Singleton<CardModel>.Ref();
				cardModel.Refresh(Singleton<CardModel>.Ref().ParseItemCard(pItem));
			}
			return pItem;
		}

		private void AddNewItemToNewItemDic(Item item)
		{
			List<Item> value = null;
			if (_addNewItems.TryGetValue(item.cfg.itemType, out value))
			{
				value.Add(item);
				_addNewItems[item.cfg.itemType] = value;
			}
			else
			{
				value = new List<Item>();
				value.Add(item);
				_addNewItems.Add(item.cfg.itemType, value);
			}
		}

		public int GetMyCoin()
		{
			Item item = GetItem(120600);
			if (item == null)
			{
				return 0;
			}
			return item.num;
		}

		public int GetMyDiamond()
		{
			Item item = GetItem(120601);
			if (item == null)
			{
				return 0;
			}
			return item.num;
		}

		public int GetMyArenaTick()
		{
			Item item = GetItem(120606);
			if (item == null)
			{
				return 0;
			}
			return item.num;
		}

		public int GetFlashCardTotalNumByItemType(ItemType itemType, int param)
		{
			int num = 0;
			foreach (KeyValuePair<int, Item> item in items)
			{
				if (item.Value.cfg != null && param >= 1 && item.Value.cfg.itemType == (int)itemType && item.Value.cfg.para1 / 1000 == param)
				{
					num++;
				}
			}
			return num;
		}

		public int GetTotalNumByItemType(ItemType itemType)
		{
			int num = 0;
			foreach (KeyValuePair<int, Item> item in items)
			{
				if (item.Value.cfg != null && item.Value.cfg.itemType == (int)itemType)
				{
					num++;
				}
			}
			return num;
		}

		public bool IsEnough(int itemId, int costNum)
		{
			if (costNum < 1)
			{
				return true;
			}
			Item item = GetItem(itemId);
			if (item == null)
			{
				return false;
			}
			return item.num >= costNum;
		}

		public List<Item> GetBattleItem()
		{
			List<Item> list = new List<Item>();
			foreach (KeyValuePair<int, Item> item in items)
			{
				if (item.Value.cfg != null && item.Value.cfg.itemType == 6)
				{
					list.Add(item.Value);
				}
			}
			return list;
		}

		/// <summary>REVIVAL: a hero or gear card is owned when the hero / gear is (as AchieveTaskModel.GetMultiSelectAwardItems and the
		/// server's ownsItem). The original asked for the card's entry in the bag, which is gone once the copies are used up: the Madust
		/// list had only 38 of a player's 50 heroes.</summary>
		private bool OwnsCard(int itemId)
		{
			Cfg_Item_JsonData config = Cfg_Item_JsonReader.GetConfig(itemId);
			if (config != null && (config.GetItemType() == ItemType.Hero || config.GetItemType() == ItemType.Equip))
			{
				return Singleton<CardModel>.Ref().GetActiveBaseCardByItemID(itemId) != null;
			}
			if (config != null && config.GetItemType() == ItemType.Skin && SkinModel.OwnSkin(config.para1))   // REVIVAL: skin selector
			{
				return true;
			}
			return GetItem(itemId) != null;
		}

		public RepeatedField<ItemRecord> GetTargetedItems(int itemId, int itemNum)
		{
			int result = 0;
			if (itemId < 1)
			{
				return null;
			}
			Cfg_Item_JsonData config = Cfg_Item_JsonReader.GetConfig(itemId);
			if (config == null)
			{
				return null;
			}
			if (config.GetItemType() != ItemType.TargetedCard && config.GetItemType() != ItemType.Optional)
			{
				return null;
			}
			List<Cfg_SelectAward_JsonData> selectAwards = (Singleton<CfgMgr>.Ref().GetFile("Cfg_SelectAward_Json.json") as Cfg_SelectAward_JsonReader).GetSelectAwards(config.para1);
			if (selectAwards == null || selectAwards.Count < 1)
			{
				return null;
			}
			// REVIVAL: heroes, gear, then the Soul Prisms of owned heroes: the order of the original lists, also for the rows added to them
			selectAwards = selectAwards.OrderBy(x => x.needOwnItem >= 1 ? 2 : Cfg_Item_JsonReader.GetConfig(x.itemId)?.GetItemType() == ItemType.Equip ? 1 : 0).ToList();
			int.TryParse(LoadConfigMgr.GetGlobalConfig("dustNumOfGoldCard").value, out result);
			RepeatedField<ItemRecord> repeatedField = new RepeatedField<ItemRecord>();
			for (int i = 0; i < selectAwards.Count; i++)
			{
				Cfg_SelectAward_JsonData cfg = selectAwards[i];
				if (cfg.needOwnItem < 0)
				{
					continue;   // REVIVAL: only when nothing else is left, below
				}
				bool owned = OwnsCard(cfg.itemId);
				int num = cfg.itemNum;
				if (itemNum != -1)
				{
					num = num * itemNum / result;
				}
				if (num < 1)
				{
					continue;
				}
				// ownFilter 1: only while not owned, 2: only while owned
				if (owned ? cfg.ownFilter == 1 : cfg.ownFilter == 2)
				{
					continue;
				}
				if (cfg.needOwnItem >= 1 && !OwnsCard(cfg.needOwnItem))
				{
					continue;
				}
				ItemRecord itemRecord = new ItemRecord();
				itemRecord.ItemId = cfg.itemId;
				itemRecord.ItemNum = num;
				itemRecord.AwardSelectId = cfg.id;
				repeatedField.Add(itemRecord);
			}
			// REVIVAL: every skin owned already: what the skin selector gives instead (needOwnItem -1)
			if (repeatedField.Count == 0)
			{
				foreach (Cfg_SelectAward_JsonData cfg in selectAwards.Where(x => x.needOwnItem < 0))
				{
					repeatedField.Add(new ItemRecord { ItemId = cfg.itemId, ItemNum = cfg.itemNum, AwardSelectId = cfg.id });
				}
			}
			return repeatedField;
		}

		public List<int> GetOwnedItemList(ItemType itemType)
		{
			return (from a in items.Values.ToList()
				where a.cfg.itemType == (int)itemType
				select a.cfg.para1).ToList();
		}

		public int GetOwnedItemCount(ItemType itemType)
		{
			int num = 0;
			foreach (Item value in items.Values)
			{
				if (value.cfg != null && value.cfg.GetItemType() == itemType)
				{
					num++;
				}
			}
			return num;
		}

		public int GetOwnedItemTypeTotalNum(ItemType itemType, int rare)
		{
			switch (itemType)
			{
			case ItemType.Hero:
				return Singleton<CardModel>.Ref().GetTotalNumByCardItemType(CardModel.CardItemType.HeroCard);
			case ItemType.Equip:
				return Singleton<CardModel>.Ref().GetTotalNumByCardItemType(CardModel.CardItemType.EquipCard);
			case ItemType.Battle:
				return Singleton<CardModel>.Ref().GetTotalNumByCardItemType(CardModel.CardItemType.ItemCard);
			case ItemType.Skin:
				return Singleton<CardModel>.Ref().GetTotalSkinNum();
			case ItemType.Normal:
			case ItemType.Coin:
				return GetTotalNumByItemType(itemType);
			case ItemType.FlashCard:
				return GetFlashCardTotalNumByItemType(ItemType.FlashCard, rare);
			default:
				return GetTotalNumByItemType(itemType);
			}
		}

		public int GetNewAddItemNum(ItemType type)
		{
			List<Item> value = null;
			if (_addNewItems.TryGetValue((int)type, out value))
			{
				return value.Count;
			}
			return 0;
		}

		public int GetNewAddItemNum(ItemType type, int param)
		{
			List<Item> value = null;
			int num = 0;
			if (_addNewItems.TryGetValue((int)type, out value) && value != null && value.Count >= 1)
			{
				for (int i = 0; i < value.Count; i++)
				{
					if (type == ItemType.FlashCard && value[i].cfg != null && Cfg_FlashCard_JsonReader.GetConfig(value[i].cfg.para1).cardId == param)
					{
						num++;
					}
				}
			}
			return num;
		}

		public bool ExistsNewAddItem(int id)
		{
			foreach (KeyValuePair<int, List<Item>> addNewItem in _addNewItems)
			{
				if (addNewItem.Value.Exists((Item s) => s.id == id))
				{
					return true;
				}
			}
			return false;
		}

		public void RemoveNewAddCard(ItemType type, int id)
		{
			List<Item> value = null;
			if (_addNewItems.TryGetValue((int)type, out value))
			{
				int num = value.FindIndex((Item s) => s.id == id);
				if (num != -1)
				{
					value.RemoveAt(num);
				}
			}
		}
	}
}
