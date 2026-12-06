// Ported from the 2.1 arm64 build (Game.Model.AwardModel incl. <>c__DisplayClass*). All methods ported.
using System;
using System.Collections.Generic;
using Game.Config;
using Game.Manager;
using Google.Protobuf.Collections;
using Protocol;
using Tools;

namespace Game.Model
{
	public class AwardModel
	{
		public List<CardModel.ItemCard> OriginBagItemList = new List<CardModel.ItemCard>();

		public List<CardModel.ItemCard> OverviewItemList = new List<CardModel.ItemCard>();

		private List<CardModel.ItemCard> activatingItemList = new List<CardModel.ItemCard>();

		private List<AwardItem> originItemList = new List<AwardItem>();

		private int minActivatingRarity = 1;

		public AwardModel()
		{
			Cfg_GlobalConfig_JsonData globalConfig = LoadConfigMgr.GetGlobalConfig("newShowHeroMinRare");
			if (globalConfig != null)
			{
				int.TryParse(globalConfig.value, out minActivatingRarity);
			}
		}

		// Item types whose AwardItem param is the item's para1 (Hero, Equip, TalentStone).
		private static bool UsesPara1(ItemType itemType)
		{
			return (uint)itemType <= 12u && ((1 << (int)itemType) & 0x1028) != 0;
		}

		// Item types that are kept in originItemList (Hero, Equip, Battle, TalentStone).
		private static bool IsCardAward(ItemType itemType)
		{
			return (uint)itemType <= 12u && ((1 << (int)itemType) & 0x1068) != 0;
		}

		private void AddOriginItem(int awardId, int itemId, int param, ItemType itemType, CAwardMsg award)
		{
			AwardMsg awardMsg = (award.RealAward != null && award.RealAward.Bagitem != null) ? award.RealAward : award.OriginAward;
			int itemNum = awardMsg.Bagitem.Itemnum;
			originItemList.Add(new AwardItem
			{
				AwardId = awardId,
				ItemId = itemId,
				Param = param,
				ItemAddedNum = award.OriginAward.Bagitem.Itemnum,
				ItemNum = itemNum,
				ItemType = itemType
			});
		}

		public void Init(CAwardMsg awardMsg)
		{
			originItemList.Clear();
			if (awardMsg == null)
			{
				return;
			}
			Cfg_Item_JsonReader reader = Singleton<CfgMgr>.Ref().GetFile("Cfg_Item_Json.json") as Cfg_Item_JsonReader;
			if (awardMsg.OriginAward == null || awardMsg.OriginAward.Bagitem == null)
			{
				return;
			}
			int itemId = awardMsg.OriginAward.Bagitem.Itemid;
			CardModel.ItemCard itemCard = new CardModel.ItemCard();
			itemCard.id = itemId;
			itemCard.num = awardMsg.OriginAward.Bagitem.Itemnum;
			OriginBagItemList.Add(itemCard);
			reader.DataInFile.TryGetValue(itemId, out Cfg_Item_JsonData cfg);
			if (cfg == null)
			{
				return;
			}
			ItemType itemType = (ItemType)cfg.itemType;
			int param = UsesPara1(itemType) ? cfg.para1 : itemId;
			if (!CheckIfActivated(itemId, param, itemType))
			{
				activatingItemList.Add(itemCard);
			}
			OverviewItemList.Add(itemCard);
			if (IsCardAward(itemType))
			{
				AddOriginItem(0, itemId, param, itemType, awardMsg);
			}
		}

		public void Init(RepeatedField<CAwardMsg> awardMsg)
		{
			originItemList.Clear();
			Cfg_Item_JsonReader reader = Singleton<CfgMgr>.Ref().GetFile("Cfg_Item_Json.json") as Cfg_Item_JsonReader;
			for (int i = 0; i < awardMsg.Count; i++)
			{
				CAwardMsg award = awardMsg[i];
				if (award.OriginAward == null || award.OriginAward.Bagitem == null)
				{
					continue;
				}
				int itemId = award.OriginAward.Bagitem.Itemid;
				CardModel.ItemCard newItemCard = new CardModel.ItemCard();
				newItemCard.id = itemId;
				newItemCard.num = award.OriginAward.Bagitem.Itemnum;
				CardModel.ItemCard existing = OriginBagItemList.Find((CardModel.ItemCard c) => c.id == itemId);
				if (existing != null)
				{
					existing.num += award.OriginAward.Bagitem.Itemnum;
				}
				else
				{
					OriginBagItemList.Add(newItemCard);
				}
				reader.DataInFile.TryGetValue(itemId, out Cfg_Item_JsonData cfg);
				if (cfg == null)
				{
					continue;
				}
				ItemType itemType = (ItemType)cfg.itemType;
				int param = UsesPara1(itemType) ? cfg.para1 : itemId;
				if (!CheckIfActivated(itemId, param, itemType))
				{
					activatingItemList.Add(newItemCard);
				}
				if (!OverviewItemList.Exists((CardModel.ItemCard s) => s.id == newItemCard.id))
				{
					OverviewItemList.Add(newItemCard);
				}
				if (IsCardAward(itemType))
				{
					AddOriginItem(0, itemId, param, itemType, award);
				}
			}
		}

		public void Init(RepeatedField<AwardResult> awardMsg)
		{
			originItemList.Clear();
			Cfg_Item_JsonReader reader = Singleton<CfgMgr>.Ref().GetFile("Cfg_Item_Json.json") as Cfg_Item_JsonReader;
			for (int i = 0; i < awardMsg.Count; i++)
			{
				AwardResult awardResult = awardMsg[i];
				if (awardResult.Award.OriginAward == null || awardResult.Award.OriginAward.Bagitem == null)
				{
					continue;
				}
				int awardId = awardResult.AwardId;
				int itemId = awardResult.Award.OriginAward.Bagitem.Itemid;
				CardModel.ItemCard newItemCard = new CardModel.ItemCard();
				newItemCard.id = itemId;
				newItemCard.num = awardResult.Award.OriginAward.Bagitem.Itemnum;
				CardModel.ItemCard existing = OriginBagItemList.Find((CardModel.ItemCard c) => c.id == itemId);
				if (existing != null)
				{
					existing.num += awardResult.Award.OriginAward.Bagitem.Itemnum;
				}
				else
				{
					OriginBagItemList.Add(newItemCard);
				}
				reader.DataInFile.TryGetValue(itemId, out Cfg_Item_JsonData cfg);
				if (cfg == null)
				{
					continue;
				}
				ItemType itemType = (ItemType)cfg.itemType;
				int param = UsesPara1(itemType) ? cfg.para1 : itemId;
				if (!CheckIfActivated(itemId, param, itemType))
				{
					activatingItemList.Add(newItemCard);
				}
				if (!OverviewItemList.Exists((CardModel.ItemCard s) => s.id == newItemCard.id))
				{
					OverviewItemList.Add(newItemCard);
				}
				if (IsCardAward(itemType))
				{
					AddOriginItem(awardId, itemId, param, itemType, awardResult.Award);
				}
			}
		}

		public bool Exists(Predicate<CardModel.ItemCard> match)
		{
			return activatingItemList.Exists((CardModel.ItemCard i) => match(i));
		}

		public bool Exists(Predicate<AwardItem> match)
		{
			return originItemList.Exists((AwardItem i) => match(i));
		}

		public List<CardModel.CardDetail> CreateCardDetailList()
		{
			List<CardModel.CardDetail> list = new List<CardModel.CardDetail>();
			for (int i = 0; i < originItemList.Count; i++)
			{
				AwardItem awardItem = originItemList[i];
				CardModel.CardDetail cardDetail = Singleton<CardModel>.Ref().CreateSingleCardDetail(awardItem.Param, 0, -1, 0, awardItem.ItemAddedNum);
				if (cardDetail != null)
				{
					list.Add(cardDetail);
				}
			}
			return list;
		}

		public List<AwardDetail> CreateCardAwardDetailList(bool defaulSkin = false)
		{
			List<AwardDetail> list = new List<AwardDetail>();
			for (int i = 0; i < originItemList.Count; i++)
			{
				AwardItem awardItem = originItemList[i];
				CardModel cardModel = Singleton<CardModel>.Ref();
				int skinID = (defaulSkin && awardItem.ItemType == ItemType.Hero) ? SkinModel.GetCfgSkinID(0, awardItem.Param) : 0;
				CardModel.CardDetail cardDetail = cardModel.CreateSingleCardDetail(awardItem.Param, skinID, -1, 0, awardItem.ItemAddedNum);
				if (cardDetail != null)
				{
					list.Add(new AwardDetail
					{
						AwardId = awardItem.AwardId,
						ItemID = awardItem.ItemId,
						ItemType = awardItem.ItemType,
						ItemAddedNum = awardItem.ItemAddedNum,
						ItemNum = awardItem.ItemNum,
						CardDetail = cardDetail
					});
				}
			}
			return list;
		}

		public List<NewCardActivatingModel.NewCardItem> CreateNewCardActivatingList()
		{
			if (activatingItemList == null || activatingItemList.Count < 1)
			{
				return null;
			}
			List<NewCardActivatingModel.NewCardItem> list = new List<NewCardActivatingModel.NewCardItem>();
			for (int i = 0; i < activatingItemList.Count; i++)
			{
				NewCardActivatingModel.NewCardItem newCardItem = NewCardActivatingModel.CreateCardItem(activatingItemList[i]);
				if (newCardItem != null)
				{
					list.Add(newCardItem);
				}
			}
			return list;
		}

		public static List<T> Random<T>(List<T> list)
		{
			if (list == null)
			{
				return null;
			}
			if (list.Count < 2)
			{
				return list;
			}
			System.Random random = new System.Random();
			List<T> newList = new List<T>();
			foreach (T item in list)
			{
				// PORT?: the index bound is newList.Count as read (no +1 seen in the arm64)
				newList.Insert(random.Next(newList.Count), item);
			}
			return newList;
		}

		public bool ExistsActivatingItem(int itemID)
		{
			return activatingItemList.Exists((CardModel.ItemCard a) => a.id == itemID);
		}

		public NewCardActivatingModel.NewCardItem FindActivatingItem(int itemID)
		{
			CardModel.ItemCard itemCard = activatingItemList.Find((CardModel.ItemCard a) => a.id == itemID);
			if (itemCard == null)
			{
				return null;
			}
			return NewCardActivatingModel.CreateCardItem(itemCard);
		}

		public void RemoveActivatedItem(int itemID)
		{
			int index = activatingItemList.FindIndex((CardModel.ItemCard a) => a.id == itemID);
			if (index != -1)
			{
				activatingItemList.RemoveAt(index);
			}
		}

		private bool CheckIfActivated(int itemID, int param, ItemType itemType)
		{
			// Hero, Equip, Battle, Skin
			if ((uint)itemType <= 8u && ((1 << (int)itemType) & 0x168) != 0 && activatingItemList.Exists((CardModel.ItemCard a) => a.id == itemID))
			{
				return true;
			}
			if ((itemType == ItemType.Equip || itemType == ItemType.Battle) && Singleton<ItemModel>.Ref().Contains(itemID))
			{
				return true;
			}
			if (itemType == ItemType.Skin)
			{
				return Singleton<ItemModel>.Ref().Contains(itemID, true);
			}
			if (itemType == ItemType.Hero)
			{
				CardModel.BaseCard baseCard = Singleton<CardModel>.Ref().GetBaseCard(param);
				int rare = (baseCard != null) ? baseCard.rare : 0;
				if (rare < minActivatingRarity)
				{
					return true;
				}
				// 0xf72fd8: a hero at or above newShowHeroMinRare falls through to the skin check, so only a hero the player
				// does not have yet (card in the bag or hero in the collection) gets the full-art "new hero" splash. The port
				// had returned here, which showed the splash on every hero pull.
				return Singleton<ItemModel>.Ref().Contains(itemID, true);
			}
			return false;
		}

		public static List<AwardResult> Filter(RepeatedField<AwardResult> awards, params ItemType[] itemTypes)
		{
			if (awards == null || awards.Count < 1)
			{
				return null;
			}
			List<AwardResult> list = new List<AwardResult>();
			foreach (AwardResult award in awards)
			{
				if (award.Award != null && award.Award.RealAward != null && award.Award.RealAward.Bagitem != null)
				{
					Cfg_Item_JsonData cfg = Cfg_Item_JsonReader.GetConfig(award.Award.RealAward.Bagitem.Itemid);
					if (Array.Exists(itemTypes, (ItemType type) => cfg.GetItemType() == type))
					{
						list.Add(award);
					}
				}
			}
			return list;
		}
	}
}
