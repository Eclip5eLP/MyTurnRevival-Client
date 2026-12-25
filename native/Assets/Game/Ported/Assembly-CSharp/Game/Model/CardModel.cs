// Ported from the 2.1 arm64 build (Game.Model.CardModel incl. BaseCard, HeroCard (+Skill), EquipCard, ItemCard, CardDetail,
// CardUpdateTipsCell, <>c, <>c__DisplayClass*, HeroCard.<>c, HeroCard.<>c__DisplayClass*). All methods ported.
// Revival: HeroCard.ResetSkins sets unowned skins Locked instead of Hide (docs/CLIENT_PATCHES.md).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Game.Config;
using Game.Manager;
using Game.Manager.RedMgr;
using Game.SDK;
using Google.Protobuf.Collections;
using Protocol;
using Tools;
using UnityEngine;

namespace Game.Model
{
	public class CardModel : BaseModel
	{
		[Serializable]
		public enum CardItemType
		{
			HeroCard = 0,
			EquipCard = 1,
			ItemCard = 2
		}

		[Serializable]
		public enum CardDetailType
		{
			SuperCard = 0,
			HeroCard = 1,
			AtkCard = 2,
			SkillCard = 3,
			EquipCard = 4,
			ItemCard = 5,
			ExtCard = 6
		}

		public enum CardUpgradeTipsItemTy
		{
			EquipAtk = 0,
			EquipHp = 1,
			HeroAtk = 2,
			HeroHp = 3,
			Skill = 4
		}

		public enum CardStarStatus
		{
			Get = -1,
			None = 0,
			StarFull = 1,
			StarOverflow = 2
		}

		[Serializable]
		public abstract class BaseCard
		{
			public string uid;

			public int id;

			public CardItemType ty;

			public int lv;

			public int num;

			public int colorTy;

			public int rare;

			public bool active;

			public int arenaWinCount;

			public int peakWinCount;

			public int flashCard;

			public int star
			{
				get
				{
					Card cardInfo = Singleton<CardModel>.Ref().GetCardInfo(id);
					if (cardInfo != null)
					{
						return cardInfo.Star;
					}
					return 0;
				}
			}

			public int maxStar
			{
				get
				{
					Card cardInfo = Singleton<CardModel>.Ref().GetCardInfo(id);
					if (cardInfo != null)
					{
						return cardInfo.MaxStar;
					}
					return 0;
				}
			}

			public CardStarStatus starStatus
			{
				get
				{
					Card cardInfo = Singleton<CardModel>.Ref().GetCardInfo(id);
					if (cardInfo != null)
					{
						return (CardStarStatus)cardInfo.StartRewardType;
					}
					return CardStarStatus.None;
				}
			}

			// The arm64 has FlashCardModel.GetTypeByItemID inlined here.
			public int flashCardType
			{
				get
				{
					return FlashCardModel.GetTypeByItemID(flashCard);
				}
			}

			public abstract bool IsMaxLevel { get; }

			public virtual void Refresh(int lv, int num)
			{
			}

			public virtual void RefreshSkins(List<SkinModel.Skin> skins)
			{
			}

			public virtual void UnlockItem()
			{
			}
		}

		[Serializable]
		public class HeroCard : BaseCard
		{
			public class Skill
			{
				public int id;

				public Cfg_SkillDefine_JsonData cfgSkill;

				public Skill(int id)
				{
					this.id = id;
					Cfg_SkillDefine_JsonData value = null;
					(Singleton<CfgMgr>.Ref().GetFile("Cfg_SkillDefine_Json.json") as Cfg_SkillDefine_JsonReader).DataInFile.TryGetValue(id, out value);
					cfgSkill = value;
				}
			}

			public Cfg_Hero_JsonData cfg;

			public Cfg_HeroLvUp_JsonData cfgLvUp;

			public int mp;

			public List<Skill> skills = new List<Skill>();

			public List<SkinModel.Skin> skins = new List<SkinModel.Skin>();

			public int activeSkinID;

			public int inUseTalentID;

			public override bool IsMaxLevel
			{
				get
				{
					if (cfgLvUp != null)
					{
						return cfgLvUp.consumeNum1 == -1;
					}
					return false;
				}
			}

			public HeroCard()
			{
			}

			public HeroCard(int id)
			{
				this.id = id;
				Cfg_Hero_JsonData value = null;
				(Singleton<CfgMgr>.Ref().GetFile("Cfg_Hero_Json.json") as Cfg_Hero_JsonReader).DataInFile.TryGetValue(id, out value);
				cfg = value;
				colorTy = cfg.heroType;
				rare = cfg.rare;
				foreach (int item in Cfg_Hero_JsonReader.GetOwerSkillIDList(id, true))
				{
					Skill skill = new Skill(item);
					skills.Add(skill);
					if (skill.cfgSkill.skill_type == 2)
					{
						mp += skill.cfgSkill.mp;
					}
				}
				InitSkin();
			}

			public override void Refresh(int lv, int num)
			{
				this.lv = lv;
				cfgLvUp = null;
				cfgLvUp = (Singleton<CfgMgr>.Ref().GetFile("Cfg_HeroLvUp_Json.json") as Cfg_HeroLvUp_JsonReader).GetHeroLvUpCfg(id, lv);
				Singleton<CardModel>.Ref().RefreshTotalCardLv();
			}

			public override void RefreshSkins(List<SkinModel.Skin> skins)
			{
				for (int i = 0; i < skins.Count; i++)
				{
					this.skins[i].status = skins[i].status;
				}
			}

			public void RefreshSkin(int skinID, int heroID, CollectingStatus status)
			{
				int cfgSkinID = SkinModel.GetCfgSkinID(skinID, heroID);
				SkinModel.Skin skin = skins.Find((SkinModel.Skin s) => s.id == cfgSkinID);
				if (skin != null)
				{
					skin.status = status;
					return;
				}
				Debug.LogWarningFormat("heroSkin cfg error cant not found skin id:{0}", skinID);
			}

			public void ResetSkins()
			{
				skins.ForEach(delegate(SkinModel.Skin s)
				{
					// REVIVAL: the non-base skins become Locked (4) instead of Hide (5), so unowned skins stay visible
					// (view only); see docs/CLIENT_PATCHES.md "Game.Model.CardModel.HeroCard.<ResetSkins>b__15_0".
					s.status = (s.id % s.cfg.heroId == 0) ? CollectingStatus.Activated : CollectingStatus.Locked;
				});
			}

			public void InitSkin()
			{
				List<Cfg_HeroSkin_JsonData> heroSkins = (Singleton<CfgMgr>.Ref().GetFile("Cfg_HeroSkin_Json.json") as Cfg_HeroSkin_JsonReader).GetHeroSkins(id);
				if (heroSkins == null)
				{
					return;
				}
				skins.Clear();
				heroSkins.ForEach(delegate(Cfg_HeroSkin_JsonData s)
				{
					SkinModel.Skin skin = new SkinModel.Skin(s.id, s);
					if (skin.id % skin.cfg.heroId == 0)
					{
						skin.status = CollectingStatus.InUse;
					}
					skins.Add(skin);
				});
			}

			public bool OwnSkin(int skinID)
			{
				SkinModel.Skin skin = FindSkin(skinID);
				if (skin == null)
				{
					return false;
				}
				if (skin.status != CollectingStatus.InUse)
				{
					return skin.status == CollectingStatus.Activated;
				}
				return true;
			}

			public SkinModel.Skin FindSkin(int skinID)
			{
				if (skins == null || skins.Count < 1)
				{
					return null;
				}
				return skins.Find((SkinModel.Skin s) => s.id == skinID);
			}

			public bool Exists(int skinID)
			{
				if (skins == null || skins.Count < 1)
				{
					return false;
				}
				return skins.Exists((SkinModel.Skin s) => s.id == skinID);
			}

			public int OwnSkinNum()
			{
				int num = 0;
				foreach (SkinModel.Skin skin in skins)
				{
					if (skin.status == CollectingStatus.InUse || skin.status == CollectingStatus.Activated)
					{
						num++;
					}
				}
				if (num <= 0)
				{
					return 0;
				}
				return num - 1;
			}
		}

		[Serializable]
		public class EquipCard : BaseCard
		{
			public Cfg_Equip_JsonData cfg;

			public Cfg_EquipLvUp_JsonData cfgLvUp;

			public Cfg_SkillDefine_JsonData cfgSkill;

			public Cfg_Item_JsonData cfgItem;

			public int mp;

			public override bool IsMaxLevel
			{
				get
				{
					if (cfgLvUp != null)
					{
						return cfgLvUp.consumeNum1 == -1;
					}
					return false;
				}
			}

			public EquipCard()
			{
			}

			public EquipCard(int id, int plv = 0, int flashCard = 0)
			{
				this.id = id;
				if (plv != 0)
				{
					lv = plv;
				}
				this.flashCard = flashCard;
				Cfg_Equip_JsonData value = null;
				(Singleton<CfgMgr>.Ref().GetFile("Cfg_Equip_Json.json") as Cfg_Equip_JsonReader).DataInFile.TryGetValue(id, out value);
				cfg = value;
				rare = cfg.rare;
				cfgLvUp = (Singleton<CfgMgr>.Ref().GetFile("Cfg_EquipLvUp_Json.json") as Cfg_EquipLvUp_JsonReader).GetEquipLvUpCfg(id, lv);
				Cfg_SkillDefine_JsonData value2 = null;
				(Singleton<CfgMgr>.Ref().GetFile("Cfg_SkillDefine_Json.json") as Cfg_SkillDefine_JsonReader).DataInFile.TryGetValue(id, out value2);
				cfgSkill = value2;
				cfgItem = (Singleton<CfgMgr>.Ref().GetFile("Cfg_Item_Json.json") as Cfg_Item_JsonReader).GetItemDataFromEquipCfgId(id);
				mp = cfgSkill.mp;
			}

			public override void Refresh(int lv, int num)
			{
				this.lv = lv;
				cfgLvUp = null;
				cfgLvUp = (Singleton<CfgMgr>.Ref().GetFile("Cfg_EquipLvUp_Json.json") as Cfg_EquipLvUp_JsonReader).GetEquipLvUpCfg(id, lv);
				Singleton<CardModel>.Ref().RefreshTotalCardLv();
			}

			public override void UnlockItem()
			{
				if (!Singleton<TutorialModel>.Ref().IsTutorialLevel())
				{
					SDKManager.AddSDKEvents("reportUnlockItem");
				}
			}
		}

		[Serializable]
		public class ItemCard : BaseCard
		{
			public Cfg_Item_JsonData cfg;

			public override bool IsMaxLevel
			{
				get
				{
					return true;
				}
			}

			public override void Refresh(int lv, int num)
			{
				this.lv = 0;
				this.num = num;
			}
		}

		[Serializable]
		public class CardDetail
		{
			public int id;

			public int num;

			public CardDetailType ty;

			public string icon;

			public string iconBig;

			public string name;

			public string desc;

			public int mp;

			public int lv;

			public int flashCardType;

			public int talentID;

			public int colorTy;

			public bool active;

			public bool isUpgrade;

			public Cfg_SkillDefine_JsonData cfgSkillDefine;

			public Cfg_EquipLvUp_JsonData cfgEquipLvUp;

			public Cfg_HeroLvUp_JsonData cfgHeroLvUp;

			public Cfg_Hero_JsonData cfgHero;
		}

		[Serializable]
		public class CardUpdateTipsCell
		{
			public int skillID;

			public CardUpgradeTipsItemTy ty;

			public string atkTips;

			public Cfg_SkillDefine_JsonData cfgSkillDefine;

			public Cfg_HeroLvUp_JsonData curCfgHeroLvUp;

			public Cfg_HeroLvUp_JsonData nextCfgHeroLvUp;

			public Cfg_EquipLvUp_JsonData curCfgEquipLvUp;

			public Cfg_EquipLvUp_JsonData nextCfgEquipLvUp;
		}

		private Dictionary<int, Card> _cardInfos = new Dictionary<int, Card>();

		private List<BaseCard> _allCards = new List<BaseCard>();

		private List<BaseCard> _addNewCards = new List<BaseCard>();

		private List<BaseCard> _allCardsUnavailable = new List<BaseCard>();

		private List<BaseCard> _allCardsNoActive = new List<BaseCard>();

		private List<BaseCard> _allCardsNoActive2 = new List<BaseCard>();

		public Dictionary<string, List<BaseCard>> QueryResultCards = new Dictionary<string, List<BaseCard>>();

		public Dictionary<string, Sprite> SpriteCaches = new Dictionary<string, Sprite>();

		public int cardDetailId;

		private int _totalCardLv;

		private List<int> CardLevels = new List<int>();

		public void Clear()
		{
			if (QueryResultCards != null)
			{
				QueryResultCards.Clear();
			}
			_addNewCards.Clear();
			_allCards.Clear();
			_allCardsUnavailable.Clear();
			_allCardsNoActive.Clear();
			_allCardsNoActive2.Clear();
			_cardInfos.Clear();
		}

		public void ClearSpriteCaches()
		{
			SpriteCaches.Clear();
		}

		public int GetTotalCardLv()
		{
			return _totalCardLv;
		}

		private void RefreshTotalCardLv()
		{
			int totalCardLv = _totalCardLv;
			_totalCardLv = 0;
			_allCards.ForEach(delegate(BaseCard s)
			{
				_totalCardLv += s.lv;
			});
			IsAddEventCardLevel(totalCardLv, _totalCardLv);
		}

		private void IsAddEventCardLevel(int oldCardLevel, int newCardLevel)
		{
			int result = 0;
			if (CardLevels.Count == 0)
			{
				string[] array = LoadConfigMgr.GetGlobalConfig("cardsLevel").value.Split(';');
				for (int i = 0; i < array.Length; i++)
				{
					int.TryParse(array[i], out result);
					CardLevels.Add(result);
				}
			}
			if (CardLevels.Find((int s) => oldCardLevel < s && newCardLevel >= s) != 0)
			{
				SDKManager.AddSDKEvents("reportCardLevel", newCardLevel);
			}
		}

		public void InitCardInfos(RepeatedField<Card> cards)
		{
			if (cards == null)
			{
				return;
			}
			foreach (Card card in cards)
			{
				if (!_cardInfos.ContainsKey(card.CardId))
				{
					_cardInfos.Add(card.CardId, card);
				}
			}
		}

		public void InitHeroCards(RepeatedField<Role> roles)
		{
			if (roles == null)
			{
				return;
			}
			foreach (Role role in roles)
			{
				HeroCard heroCard = ParseHeroCard(role);
				if (heroCard.active)
				{
					_allCards.Add(heroCard);
				}
				else
				{
					_allCardsUnavailable.Add(heroCard);
				}
			}
		}

		public void RefreshHeroCards(RepeatedField<Role> roles)
		{
			if (roles == null)
			{
				return;
			}
			foreach (Role role in roles)
			{
				Refresh(ParseHeroCard(role));
			}
			RefreshTotalCardLv();
		}

		public void InitEquipCards(RepeatedField<Equip> equips)
		{
			if (equips == null)
			{
				return;
			}
			foreach (Equip equip in equips)
			{
				EquipCard item = ParseEquipCard(equip);
				_allCards.Add(item);
			}
			RefreshTotalCardLv();
		}

		public void RefreshEquipCards(RepeatedField<Equip> equips)
		{
			if (equips == null)
			{
				return;
			}
			foreach (Equip equip in equips)
			{
				Refresh(ParseEquipCard(equip));
			}
		}

		public void InitItemCards(List<ItemModel.Item> items)
		{
			if (items == null)
			{
				return;
			}
			foreach (ItemModel.Item item in items)
			{
				ItemCard itemCard = ParseItemCard(item);
				_allCards.Add(itemCard);
			}
		}

		public void ParseCardInfo(RepeatedField<Card> cards)
		{
			if (cards == null)
			{
				return;
			}
			foreach (Card card in cards)
			{
				Card value = null;
				_cardInfos.TryGetValue(card.CardId, out value);
				CardDetailModel.CheckUnlock(value, card);
				_cardInfos[card.CardId] = card;
			}
		}

		public ItemCard ParseItemCard(ItemModel.Item item)
		{
			if (item == null)
			{
				return null;
			}
			ItemCard itemCard = new ItemCard();
			itemCard.ty = CardItemType.ItemCard;
			itemCard.id = item.id;
			itemCard.num = item.num;
			itemCard.flashCard = item.flashCard;
			itemCard.active = true;
			itemCard.cfg = item.cfg;
			return itemCard;
		}

		public HeroCard ParseHeroCard(Role role)
		{
			if (role == null)
			{
				return null;
			}
			HeroCard heroCard = new HeroCard(role.Rolecfgid);
			heroCard.ty = CardItemType.HeroCard;
			heroCard.uid = role.Roleuid;
			heroCard.id = role.Rolecfgid;
			heroCard.lv = role.Rolelv;
			heroCard.activeSkinID = role.Skin;
			heroCard.active = role.RoleState == 0;
			heroCard.arenaWinCount = role.ArenaWinCount;
			heroCard.peakWinCount = role.PeakWinCount;
			heroCard.flashCard = role.FlashCard;
			heroCard.ResetSkins();
			if (role.Skins != null)
			{
				foreach (int skin in role.Skins)
				{
					heroCard.RefreshSkin(skin, role.Rolecfgid, CollectingStatus.Activated);
				}
			}
			heroCard.RefreshSkin(heroCard.activeSkinID, heroCard.id, CollectingStatus.InUse);
			heroCard.inUseTalentID = Singleton<TalentModel>.Ref().Parse(role.Talents);
			heroCard.cfgLvUp = (Singleton<CfgMgr>.Ref().GetFile("Cfg_HeroLvUp_Json.json") as Cfg_HeroLvUp_JsonReader).GetHeroLvUpCfg(heroCard.id, heroCard.lv);
			return heroCard;
		}

		public EquipCard ParseEquipCard(Equip equip)
		{
			if (equip == null)
			{
				return null;
			}
			EquipCard equipCard = new EquipCard(equip.EquipId);
			equipCard.ty = CardItemType.EquipCard;
			equipCard.id = equip.EquipId;
			equipCard.lv = equip.EquipLv;
			equipCard.active = true;
			equipCard.flashCard = equip.FlashCard;
			equipCard.cfgLvUp = (Singleton<CfgMgr>.Ref().GetFile("Cfg_EquipLvUp_Json.json") as Cfg_EquipLvUp_JsonReader).GetEquipLvUpCfg(equipCard.id, equipCard.lv);
			return equipCard;
		}

		public List<BaseCard> Get()
		{
			return _allCards;
		}

		public List<BaseCard> GetWithSort()
		{
			_allCards.Sort(SortFunc);
			return _allCards;
		}

		public BaseCard Get(int id)
		{
			return _allCards.Find((BaseCard s) => s.id == id);
		}

		public BaseCard Get(string uid)
		{
			if (string.IsNullOrEmpty(uid))
			{
				return null;
			}
			return _allCards.Find((BaseCard s) => uid.Equals(s.uid));
		}

		public Card GetCardInfo(int id)
		{
			Card value = null;
			_cardInfos.TryGetValue(id, out value);
			return value;
		}

		public BaseCard GetBaseCard(int id)
		{
			BaseCard baseCard = Get(id);
			if (baseCard != null)
			{
				return baseCard;
			}
			baseCard = GetUnActive(id);
			if (baseCard != null)
			{
				return baseCard;
			}
			return GetUnActive2(id);
		}

		public BaseCard GetBaseCardByItemID(int itemID)
		{
			Cfg_Item_JsonData value = null;
			Cfg_Item_JsonReader reader = Singleton<CfgMgr>.Ref().GetFile("Cfg_Item_Json.json") as Cfg_Item_JsonReader;
			if (reader == null || !reader.DataInFile.TryGetValue(itemID, out value))
			{
				return null;
			}
			int para = value.para1;
			BaseCard baseCard = Get(para);
			if (baseCard != null)
			{
				return baseCard;
			}
			baseCard = GetUnActive(para);
			if (baseCard != null)
			{
				return baseCard;
			}
			return GetUnActive2(para);
		}

		public BaseCard GetActiveBaseCardByItemID(int itemID)
		{
			Cfg_Item_JsonData value = null;
			Cfg_Item_JsonReader reader = Singleton<CfgMgr>.Ref().GetFile("Cfg_Item_Json.json") as Cfg_Item_JsonReader;
			if (reader == null || !reader.DataInFile.TryGetValue(itemID, out value))
			{
				return null;
			}
			return Get(value.para1);
		}

		public int GetCardRarityByID(int id)
		{
			BaseCard baseCard = GetBaseCard(id);
			if (baseCard == null)
			{
				return 0;
			}
			return baseCard.rare;
		}

		public int GetCardRarity(int itemID)
		{
			BaseCard baseCardByItemID = GetBaseCardByItemID(itemID);
			if (baseCardByItemID == null)
			{
				return 0;
			}
			return baseCardByItemID.rare;
		}

		public int GetHeroCardNum()
		{
			return _allCards.FindAll((BaseCard s) => s.ty == CardItemType.HeroCard).Count;
		}

		public int GetTotalNumByCardItemType(CardItemType ty)
		{
			int num = 0;
			foreach (BaseCard allCard in _allCards)
			{
				if (allCard.ty == ty)
				{
					num++;
				}
			}
			return num;
		}

		public int GetTotalSkinNum()
		{
			int num = 0;
			foreach (BaseCard allCard in _allCards)
			{
				if (allCard.ty == CardItemType.HeroCard)
				{
					HeroCard heroCard = allCard as HeroCard;
					if (heroCard != null)
					{
						num += heroCard.OwnSkinNum();
					}
				}
			}
			return num;
		}

		public string GetCardName(int id)
		{
			BaseCard baseCard = GetBaseCard(id);
			if (baseCard != null)
			{
				switch (baseCard.ty)
				{
				case CardItemType.HeroCard:
				{
					HeroCard heroCard = baseCard as HeroCard;
					if (heroCard != null && heroCard.cfg != null)
					{
						return heroCard.cfg.hero_name;
					}
					break;
				}
				case CardItemType.EquipCard:
				{
					EquipCard equipCard = baseCard as EquipCard;
					if (equipCard != null && equipCard.cfgItem != null)
					{
						return equipCard.cfgItem.itemName;
					}
					break;
				}
				case CardItemType.ItemCard:
				{
					ItemCard itemCard = baseCard as ItemCard;
					if (itemCard != null && itemCard.cfg != null)
					{
						return itemCard.cfg.itemName;
					}
					break;
				}
				}
			}
			return string.Empty;
		}

		public BaseCard Refresh(BaseCard baseCard)
		{
			if (baseCard == null)
			{
				return null;
			}
			BaseCard baseCard2 = Get(baseCard.id);
			if (baseCard2 != null)
			{
				baseCard2.Refresh(baseCard.lv, baseCard.num);
				baseCard2.arenaWinCount = baseCard.arenaWinCount;
				baseCard2.peakWinCount = baseCard.peakWinCount;
				HeroCard heroCard = baseCard2 as HeroCard;
				if (heroCard != null)
				{
					HeroCard heroCard2 = baseCard as HeroCard;
					heroCard.activeSkinID = heroCard2.activeSkinID;
					heroCard.RefreshSkins(heroCard2.skins);
				}
				return baseCard2;
			}
			if (baseCard.active)
			{
				RemoveUnActive(baseCard.id);
				_allCards.Add(baseCard);
				RefreshTotalCardLv();
				baseCard.UnlockItem();
				if (!Singleton<TutorialModel>.Ref().IsTutorialLevel())
				{
					_addNewCards.Add(baseCard);
				}
			}
			else
			{
				ReplaceInactive(baseCard.id, baseCard);
			}
			return baseCard;
		}

		public void Bind(int itemID, int target)
		{
			BaseCard baseCard = GetBaseCard(target);
			if (baseCard != null)
			{
				baseCard.flashCard = itemID;
			}
		}

		public List<BaseCard> Query(string queryKey, bool needShowActive, HeroType[] heroTypes, params CardItemType[] cardItemTypes)
		{
			return Query(queryKey, false, needShowActive, heroTypes, cardItemTypes);
		}

		public List<BaseCard> Query(string queryKey, bool isFilterLineup, bool needShowActive, HeroType[] heroTypes, params CardItemType[] cardItemTypes)
		{
			Predicate<BaseCard> match = delegate(BaseCard s)
			{
				if (heroTypes != null && s.ty == CardItemType.HeroCard && heroTypes.Contains((s as HeroCard).cfg.eHeroType))
				{
					return true;
				}
				return cardItemTypes != null && cardItemTypes.Contains(s.ty);
			};
			List<BaseCard> list = _allCards.FindAll(match);
			if (isFilterLineup)
			{
				list = QueryFilterLineup(list);
			}
			list.Sort(SortFunc);
			if (needShowActive)
			{
				List<BaseCard> list2 = _allCardsNoActive.FindAll(match);
				list2.Sort(SortFunc);
				AddQueryResult(queryKey, list, list2);
			}
			else
			{
				AddQueryResult(queryKey, list);
			}
			return QueryResultCards[queryKey];
		}

		public List<BaseCard> Query(string queryKey, params CardItemType[] tys)
		{
			return Query(queryKey, false, false, tys);
		}

		public List<BaseCard> Query(string queryKey, bool needShowActive, params CardItemType[] tys)
		{
			return Query(queryKey, false, needShowActive, tys);
		}

		public List<BaseCard> Query(string queryKey, bool isFilterLineup, bool needShowActive, params CardItemType[] tys)
		{
			List<BaseCard> list = _allCards.FindAll((BaseCard s) => tys.Contains(s.ty));
			if (isFilterLineup)
			{
				list = QueryFilterLineup(list);
			}
			list.Sort(SortFunc);
			if (needShowActive)
			{
				List<BaseCard> list2 = _allCardsNoActive.FindAll((BaseCard s) => tys.Contains(s.ty));
				list2.Sort(SortFunc);
				AddQueryResult(queryKey, list, list2);
			}
			else
			{
				AddQueryResult(queryKey, list);
			}
			return QueryResultCards[queryKey];
		}

		public List<BaseCard> Query(string queryKey, params HeroType[] tys)
		{
			return Query(queryKey, false, false, tys);
		}

		public List<BaseCard> Query(string queryKey, bool needShowActive, params HeroType[] tys)
		{
			return Query(queryKey, false, needShowActive, tys);
		}

		public List<BaseCard> Query(string queryKey, bool isFilterLineup, bool needShowActive, params HeroType[] tys)
		{
			List<BaseCard> list = _allCards.FindAll((BaseCard s) => s.ty == CardItemType.HeroCard && tys.Contains((s as HeroCard).cfg.eHeroType));
			if (isFilterLineup)
			{
				list = QueryFilterLineup(list);
			}
			list.Sort(SortFunc);
			if (needShowActive)
			{
				List<BaseCard> list2 = _allCardsNoActive.FindAll((BaseCard s) => s.ty == CardItemType.HeroCard && tys.Contains((s as HeroCard).cfg.eHeroType));
				list2.Sort(SortFunc);
				AddQueryResult(queryKey, list, list2);
			}
			else
			{
				AddQueryResult(queryKey, list);
			}
			return QueryResultCards[queryKey];
		}

		public List<BaseCard> Query(string queryKey)
		{
			return Query(queryKey, false, false);
		}

		public List<BaseCard> Query(string queryKey, bool needShowActive)
		{
			return Query(queryKey, false, needShowActive);
		}

		public List<BaseCard> Query(string queryKey, bool isFilterLineup, bool needShowActive)
		{
			// Sorts _allCards / _allCardsNoActive in place (no copy), like the original.
			List<BaseCard> list = _allCards;
			if (isFilterLineup)
			{
				list = QueryFilterLineup(list);
			}
			list.Sort(SortFunc);
			if (needShowActive)
			{
				_allCardsNoActive.Sort(SortFunc);
				AddQueryResult(queryKey, list, _allCardsNoActive);
			}
			else
			{
				AddQueryResult(queryKey, list);
			}
			return QueryResultCards[queryKey];
		}

		public void ClearQueryResult(string queryKey)
		{
			List<BaseCard> value = null;
			if (QueryResultCards.TryGetValue(queryKey, out value))
			{
				value.Clear();
			}
		}

		private void AddQueryResult(string queryKey, params List<BaseCard>[] lists)
		{
			if (lists == null)
			{
				return;
			}
			List<BaseCard> value = null;
			if (!QueryResultCards.TryGetValue(queryKey, out value))
			{
				value = new List<BaseCard>();
				QueryResultCards.Add(queryKey, value);
			}
			value.Clear();
			for (int i = 0; i < lists.Length; i++)
			{
				value.AddRange(lists[i]);
			}
		}

		private List<BaseCard> QueryFilterLineup(List<BaseCard> list)
		{
			int[] filterIDs = Singleton<TeamLineupModel>.Ref().GetTeamLineupBaseCardIDs();
			string[] filterUIDs = Singleton<TeamLineupModel>.Ref().GetTeamLineupBaseCardUIDs();
			return list.FindAll((BaseCard s) => !filterIDs.Contains(s.id) && !filterUIDs.Contains(s.uid));
		}

		private int SortFunc(BaseCard a, BaseCard b)
		{
			int num = a.ty.CompareTo(b.ty);
			if (num != 0)
			{
				return num;
			}
			num = a.colorTy.CompareTo(b.colorTy);
			if (num != 0)
			{
				return num;
			}
			num = b.lv.CompareTo(a.lv);
			if (num != 0)
			{
				return num;
			}
			num = b.rare.CompareTo(a.rare);
			if (num != 0)
			{
				return num;
			}
			return a.id.CompareTo(b.id);
		}

		public void InitUnActiveCardItem()
		{
			_allCardsNoActive.Clear();
			_allCardsNoActive2.Clear();
			Cfg_Hero_JsonReader heroReader = Singleton<CfgMgr>.Ref().GetFile("Cfg_Hero_Json.json") as Cfg_Hero_JsonReader;
			Cfg_Equip_JsonReader equipReader = Singleton<CfgMgr>.Ref().GetFile("Cfg_Equip_Json.json") as Cfg_Equip_JsonReader;
			Cfg_Item_JsonReader itemReader = Singleton<CfgMgr>.Ref().GetFile("Cfg_Item_Json.json") as Cfg_Item_JsonReader;
			foreach (KeyValuePair<int, Cfg_Hero_JsonData> item in heroReader.DataInFile)
			{
				if (_allCards.Exists((BaseCard s) => s.id == item.Value.hero_id))
				{
					continue;
				}
				BaseCard baseCard = _allCardsUnavailable.Find((BaseCard s) => s.id == item.Value.hero_id);
				if (baseCard != null)
				{
					_allCardsNoActive.Add(baseCard);
					continue;
				}
				HeroCard heroCard = new HeroCard(item.Value.hero_id);
				heroCard.ty = CardItemType.HeroCard;
				heroCard.active = false;
				heroCard.lv = item.Value.initLevel;
				heroCard.cfgLvUp = (Singleton<CfgMgr>.Ref().GetFile("Cfg_HeroLvUp_Json.json") as Cfg_HeroLvUp_JsonReader).GetHeroLvUpCfg(heroCard.id, heroCard.lv);
				if (item.Value.active == 1 && Singleton<TimeTools>.Ref().IsEqualOrGreaterThan(item.Value.beginDate))
				{
					_allCardsNoActive.Add(heroCard);
				}
				else
				{
					_allCardsNoActive2.Add(heroCard);
				}
			}
			foreach (KeyValuePair<int, Cfg_Equip_JsonData> item2 in equipReader.DataInFile)
			{
				if (_allCards.Exists((BaseCard s) => s.id == item2.Value.id))
				{
					continue;
				}
				EquipCard equipCard = new EquipCard(item2.Value.id);
				equipCard.ty = CardItemType.EquipCard;
				equipCard.active = false;
				equipCard.lv = item2.Value.initLevel;
				equipCard.cfgLvUp = (Singleton<CfgMgr>.Ref().GetFile("Cfg_EquipLvUp_Json.json") as Cfg_EquipLvUp_JsonReader).GetEquipLvUpCfg(equipCard.id, equipCard.lv);
				if (item2.Value.isActive == 1 && Singleton<TimeTools>.Ref().IsEqualOrGreaterThan(item2.Value.beginDate))
				{
					_allCardsNoActive.Add(equipCard);
				}
				else
				{
					_allCardsNoActive2.Add(equipCard);
				}
			}
			foreach (KeyValuePair<int, Cfg_Item_JsonData> item3 in itemReader.GetAllBattleItems())
			{
				if (_allCards.Exists((BaseCard s) => s.id == item3.Value.itemId))
				{
					continue;
				}
				ItemCard itemCard = new ItemCard();
				itemCard.ty = CardItemType.ItemCard;
				itemCard.id = item3.Value.itemId;
				itemCard.cfg = item3.Value;
				itemCard.active = false;
				if (Singleton<TimeTools>.Ref().IsEqualOrGreaterThan(item3.Value.beginDate))
				{
					_allCardsNoActive.Add(itemCard);
				}
				else
				{
					_allCardsNoActive2.Add(itemCard);
				}
			}
		}

		public void RemoveUnActive(int id)
		{
			BaseCard unActive = GetUnActive(id);
			if (unActive != null)
			{
				_allCardsNoActive.Remove(unActive);
			}
			int num = _allCardsUnavailable.FindIndex((BaseCard s) => s.id == id);
			if (num != -1)
			{
				_allCardsUnavailable.RemoveAt(num);
			}
		}

		public BaseCard GetAddNewCard(int id)
		{
			return _addNewCards.Find((BaseCard s) => s.id == id);
		}

		public BaseCard GetUnActive(int id)
		{
			return _allCardsNoActive.Find((BaseCard s) => s.id == id);
		}

		private bool ReplaceInactive(int id, BaseCard baseCard)
		{
			int num = _allCardsNoActive.FindIndex((BaseCard s) => s.id == id);
			if (num != -1)
			{
				_allCardsNoActive[num] = baseCard;
			}
			int num2 = _allCardsUnavailable.FindIndex((BaseCard s) => s.id == id);
			if (num2 != -1)
			{
				_allCardsUnavailable[num2] = baseCard;
			}
			return num != -1;
		}

		public BaseCard GetUnActive2(int id)
		{
			return _allCardsNoActive2.Find((BaseCard s) => s.id == id);
		}

		public List<BaseCard> GetUnActive()
		{
			return _allCardsNoActive;
		}

		public void ActiveCardItem(int id)
		{
			BaseCard unActive = GetUnActive(id);
			if (unActive != null)
			{
				_allCardsNoActive.Remove(unActive);
			}
		}

		public int GetNewAddCardNum()
		{
			return _addNewCards.Count;
		}

		public bool RemoveNewAddCard(int id)
		{
			BaseCard addNewCard = GetAddNewCard(id);
			if (addNewCard != null)
			{
				_addNewCards.Remove(addNewCard);
				return true;
			}
			return false;
		}

		public int GetRedPointNum()
		{
			int num = 0;
			foreach (BaseCard allCard in _allCards)
			{
				switch (allCard.ty)
				{
				case CardItemType.HeroCard:
					num += HeroCardRedPoint(allCard as HeroCard);
					break;
				case CardItemType.EquipCard:
					num += EquipCardRedPoint(allCard as EquipCard);
					break;
				case CardItemType.ItemCard:
					num += ItemCardRedPoint(allCard as ItemCard);
					break;
				}
			}
			return num;
		}

		public int[] GetRedPointParams()
		{
			int[] array = new int[2];
			int num = Singleton<CardModel>.Ref().GetNewAddCardNum();
			num += Singleton<ItemModel>.Ref().GetNewAddItemNum(ItemType.CardBack);
			num += Singleton<ItemModel>.Ref().GetNewAddItemNum(ItemType.Emotion);
			num += Singleton<ItemModel>.Ref().GetNewAddItemNum(ItemType.Monument);
			num += Singleton<RedPointModel>.Ref().GetRedPointNumByRedPosType(RedPosType.Collection);
			num += Singleton<RedPointModel>.Ref().GetRedPointNumByRedPosType(RedPosType.CardBg);
			num += Singleton<RedPointModel>.Ref().GetRedPointNumByRedPosType(RedPosType.Face);
			num += Singleton<RedPointModel>.Ref().GetRedPointNumByRedPosType(RedPosType.Monument);
			// PORT?: 3 / 2 are plain ints in the arm64 (likely a red point style enum: 3 = "new", 2 = number).
			array[0] = (num > 0) ? 3 : 2;
			if (num <= 0)
			{
				num = Singleton<CardModel>.Ref().GetRedPointNum();
			}
			array[1] = num;
			return array;
		}

		private int HeroCardRedPoint(HeroCard heroCard)
		{
			bool flag = Singleton<ItemModel>.Ref().CheckItemConsume(heroCard.cfgLvUp.consumeId1, heroCard.cfgLvUp.consumeNum1);
			bool flag2 = Singleton<ItemModel>.Ref().CheckItemConsume(heroCard.cfgLvUp.consumeId2, heroCard.cfgLvUp.consumeNum2);
			if (flag && flag2 && _totalCardLv >= heroCard.cfgLvUp.needCardTotalLevel)
			{
				return 1;
			}
			if (Singleton<TalentModel>.Ref().GetHeroUnlockableTalentNum(heroCard.id) > 0)
			{
				return 1;
			}
			if (Singleton<FlashCardModel>.Ref().GetUnlockableFlashCardNum(heroCard.id) <= 0)
			{
				return 0;
			}
			return 1;
		}

		private int EquipCardRedPoint(EquipCard equipCard)
		{
			if (Singleton<FlashCardModel>.Ref().GetUnlockableFlashCardNum(equipCard.id) <= 0)
			{
				return 0;
			}
			return 1;
		}

		private int ItemCardRedPoint(ItemCard itemCard)
		{
			if (Singleton<FlashCardModel>.Ref().GetUnlockableFlashCardNum(itemCard.id) <= 0)
			{
				return 0;
			}
			return 1;
		}

		public CardDetail CreateSingleCardDetail(int id, int skinID = 0, int flashCard = -1, int lv = 0, int num = 1)
		{
			BaseCard card = Get(id);
			if (card == null)
			{
				card = GetUnActive(id);
				if (card == null)
				{
					card = GetUnActive2(id);
					if (card == null)
					{
						return null;
					}
				}
			}
			switch (card.ty)
			{
			case CardItemType.HeroCard:
			{
				HeroCard heroCard = card as HeroCard;
				if (skinID <= 0)
				{
					skinID = heroCard.activeSkinID;
				}
				return CreateSingleHeroCardDetail(in card, skinID, flashCard, lv, num);
			}
			case CardItemType.EquipCard:
				return CreateSingleEquipCardDetail(in card, flashCard, lv, num);
			case CardItemType.ItemCard:
				return CreateSingleItemCardDetail(in card, flashCard, num);
			default:
				return null;
			}
		}

		public CardDetail CreateSingleSkillCardDetail(int id, int skilID, int heroLv = 0, int flashCard = -1, int talentId = -1)
		{
			BaseCard baseCard = Get(id);
			if (baseCard == null)
			{
				baseCard = GetUnActive(id);
				if (baseCard == null)
				{
					baseCard = GetUnActive2(id);
					if (baseCard == null)
					{
						return null;
					}
				}
			}
			HeroCard heroCard = baseCard as HeroCard;
			Cfg_SkillDefine_JsonData config = Cfg_SkillDefine_JsonReader.GetConfig(skilID);
			CardDetail cardDetail = new CardDetail();
			cardDetail.id = skilID;
			cardDetail.lv = 1;
			cardDetail.flashCardType = (flashCard != -1) ? FlashCardModel.GetTypeByItemID(flashCard) : baseCard.flashCardType;
			cardDetail.talentID = talentId;
			cardDetail.colorTy = baseCard.colorTy;
			cardDetail.active = baseCard.active;
			cardDetail.name = config.name;
			cardDetail.icon = config.image;
			cardDetail.mp = config.mp;
			switch (config.skill_type)
			{
			case 1:
				cardDetail.ty = CardDetailType.AtkCard;
				break;
			case 2:
				cardDetail.ty = CardDetailType.SkillCard;
				break;
			case 3:
				cardDetail.ty = CardDetailType.SuperCard;
				break;
			case 4:
			case 7:   // REVIVAL: the options of a Choose card
				cardDetail.ty = CardDetailType.ExtCard;
				break;
			}
			cardDetail.cfgHeroLvUp = (heroLv != 0) ? GetHeroLvUp(heroCard.id, heroLv) : heroCard.cfgLvUp;
			cardDetail.cfgSkillDefine = config;
			cardDetail.cfgHero = heroCard.cfg;
			cardDetail.desc = GetCardDetailDesc(in cardDetail);
			return cardDetail;
		}

		public List<CardDetail> CreateCardDetail(int id, int flashCard = -1, int talentId = 0, bool isExtra = false)
		{
			BaseCard card = Get(id);
			if (card == null)
			{
				card = GetUnActive(id);
				if (card == null)
				{
					card = GetUnActive2(id);
					if (card == null)
					{
						return null;
					}
				}
			}
			switch (card.ty)
			{
			case CardItemType.HeroCard:
				return CreateHeroCardDetail(in card, flashCard, talentId, isExtra);
			case CardItemType.EquipCard:
				return CreateEquipCardDetail(in card, flashCard);
			case CardItemType.ItemCard:
				return CreateItemCardDetail(in card, flashCard);
			default:
				return null;
			}
		}

		public static CardDetail CreateSingleItemCardDetail(in BaseCard card, int flashCard = -1, int num = 1)
		{
			ItemCard itemCard = card as ItemCard;
			CardDetail cardDetail = new CardDetail();
			cardDetail.id = card.id;
			cardDetail.num = num;
			cardDetail.lv = card.lv;
			cardDetail.flashCardType = (flashCard != -1) ? FlashCardModel.GetTypeByItemID(flashCard) : card.flashCardType;
			cardDetail.colorTy = card.colorTy;
			cardDetail.active = card.active;
			cardDetail.name = itemCard.cfg.itemName;
			Cfg_SkillDefine_JsonData value = null;
			(Singleton<CfgMgr>.Ref().GetFile("Cfg_SkillDefine_Json.json") as Cfg_SkillDefine_JsonReader).DataInFile.TryGetValue(itemCard.cfg.para1, out value);
			cardDetail.ty = CardDetailType.ItemCard;
			cardDetail.icon = value.image;
			cardDetail.cfgSkillDefine = value;
			cardDetail.desc = GetCardDetailDesc(in cardDetail);
			return cardDetail;
		}

		public static List<CardDetail> CreateItemCardDetail(in BaseCard card, int flashCard = -1)
		{
			List<CardDetail> list = new List<CardDetail>();
			list.Add(CreateSingleItemCardDetail(in card, flashCard));
			return list;
		}

		public CardDetail CreateSingleEquipCardDetail(in BaseCard card, int flashCard = -1, int lv = 0, int num = 1)
		{
			EquipCard equipCard = card as EquipCard;
			CardDetail cardDetail = new CardDetail();
			cardDetail.id = card.id;
			cardDetail.lv = (lv != 0) ? lv : card.lv;
			cardDetail.num = num;
			cardDetail.flashCardType = (flashCard != -1) ? FlashCardModel.GetTypeByItemID(flashCard) : card.flashCardType;
			cardDetail.colorTy = card.colorTy;
			cardDetail.active = card.active;
			cardDetail.name = equipCard.cfgSkill.name;
			cardDetail.icon = equipCard.cfgSkill.image;
			cardDetail.ty = CardDetailType.EquipCard;
			cardDetail.mp = equipCard.mp;
			cardDetail.cfgEquipLvUp = (lv != 0) ? GetEquipLvUp(equipCard.id, lv) : equipCard.cfgLvUp;
			cardDetail.cfgSkillDefine = equipCard.cfgSkill;
			cardDetail.desc = GetCardDetailDesc(in cardDetail);
			return cardDetail;
		}

		public List<CardDetail> CreateEquipCardDetail(in BaseCard card, int flashCard = -1)
		{
			List<CardDetail> list = new List<CardDetail>();
			list.Add(CreateSingleEquipCardDetail(in card, flashCard));
			return list;
		}

		public static CardDetail CreateSingleHeroCardDetail(in BaseCard card, int skinID = 0, int flashCard = -1, int lv = 0, int num = 1)
		{
			HeroCard heroCard = card as HeroCard;
			CardDetail cardDetail = new CardDetail();
			cardDetail.id = card.id;
			cardDetail.lv = (lv != 0) ? lv : card.lv;
			cardDetail.num = num;
			cardDetail.flashCardType = (flashCard != -1) ? FlashCardModel.GetTypeByItemID(flashCard) : card.flashCardType;
			cardDetail.colorTy = card.colorTy;
			cardDetail.active = card.active;
			cardDetail.name = heroCard.cfg.hero_name;
			cardDetail.icon = heroCard.cfg.GetUIem(skinID);
			cardDetail.iconBig = heroCard.cfg.GetPeakPortrait(skinID);
			cardDetail.ty = CardDetailType.HeroCard;
			cardDetail.mp = heroCard.mp;
			cardDetail.cfgHeroLvUp = (lv != 0) ? GetHeroLvUp(heroCard.id, lv) : heroCard.cfgLvUp;
			cardDetail.cfgHero = heroCard.cfg;
			return cardDetail;
		}

		public static List<CardDetail> CreateHeroCardDetail(in BaseCard card, int flashCard = -1, int talentId = 0, bool isExtra = false)
		{
			List<CardDetail> list = new List<CardDetail>();
			HeroCard heroCard = card as HeroCard;
			List<HeroCard.Skill> list2 = (talentId > 0) ? Cfg_HeroTalent_JsonReader.GetSkillList(talentId) : heroCard.skills;
			foreach (HeroCard.Skill item in list2)
			{
				CardDetail cardDetail = new CardDetail();
				cardDetail.id = item.id;
				cardDetail.lv = card.lv;
				cardDetail.flashCardType = (flashCard != -1) ? FlashCardModel.GetTypeByItemID(flashCard) : card.flashCardType;
				cardDetail.talentID = talentId;
				cardDetail.colorTy = card.colorTy;
				cardDetail.active = card.active;
				cardDetail.name = item.cfgSkill.name;
				cardDetail.icon = item.cfgSkill.image;
				cardDetail.ty = CardDetailType.HeroCard;
				cardDetail.mp = item.cfgSkill.mp;
				cardDetail.cfgHeroLvUp = heroCard.cfgLvUp;
				cardDetail.cfgHero = heroCard.cfg;
				if (item.cfgSkill.skill_type == 4 || item.cfgSkill.skill_type == 7)   // REVIVAL: 7, the options of a Choose card
				{
					cardDetail.ty = CardDetailType.ExtCard;
				}
				else if (item.cfgSkill.skill_type == 3)
				{
					cardDetail.ty = CardDetailType.SuperCard;
				}
				else if (item.cfgSkill.skill_type == 2)
				{
					cardDetail.ty = CardDetailType.SkillCard;
				}
				else if (item.cfgSkill.skill_type == 1)
				{
					cardDetail.ty = CardDetailType.AtkCard;
				}
				cardDetail.cfgSkillDefine = item.cfgSkill;
				cardDetail.desc = GetCardDetailDesc(in cardDetail, isExtra);
				list.Add(cardDetail);
			}
			list.Add(CreateSingleHeroCardDetail(in card, heroCard.activeSkinID, flashCard));
			list.Sort((CardDetail a, CardDetail b) => a.ty.CompareTo(b.ty));
			return list;
		}

		private static string GetCardDetailDesc(in CardDetail cardDetail, bool isExtra = false)
		{
			ExpressionParam expressionParam = new ExpressionParam();
			expressionParam.CfgSkillDefine = cardDetail.cfgSkillDefine;
			expressionParam.EquipLv = cardDetail.lv;
			expressionParam.FuncCardStateStack = (int s) => 0;
			expressionParam.FuncCellStateStack = (int s) => 0;
			int curAtk;
			int curHp;
			int maxHp;
			GetAttr(in cardDetail, out curAtk, out curHp, out maxHp);
			expressionParam.CurAtk = curAtk;
			expressionParam.CurHp = curHp;
			expressionParam.MaxHp = maxHp;
			if (isExtra)
			{
				return SkillDescExpression.RunParameterExprExtra(expressionParam);
			}
			return SkillDescExpression.RunParameterExpr(expressionParam);
		}

		private static void GetAttr(in CardDetail cardDetail, out int curAtk, out int curHp, out int maxHp)
		{
			curAtk = 0;
			curHp = 0;
			maxHp = 0;
			if (cardDetail.ty == CardDetailType.EquipCard)
			{
				if (cardDetail.cfgEquipLvUp != null)
				{
					curAtk = cardDetail.cfgEquipLvUp.equipStdAtk;
					curHp = cardDetail.cfgEquipLvUp.hpMaxAdd;
					maxHp = cardDetail.cfgEquipLvUp.hpMaxAdd;
				}
			}
			else if (cardDetail.ty != CardDetailType.ItemCard && cardDetail.cfgHeroLvUp != null)
			{
				curAtk = cardDetail.cfgHeroLvUp.attack;
				curHp = cardDetail.cfgHeroLvUp.hpMax;
				maxHp = cardDetail.cfgHeroLvUp.hpMax;
			}
		}

		public List<CardUpdateTipsCell> CreateCardUpgradeTipsCells(int id)
		{
			BaseCard baseCard = Get(id);
			if (baseCard == null)
			{
				return null;
			}
			switch (baseCard.ty)
			{
			case CardItemType.HeroCard:
				return CreateCardUpgradeTipsCellForHeroCard(baseCard as HeroCard);
			case CardItemType.EquipCard:
				return CreateCardUpgradeTipsCellForEquipCard(baseCard as EquipCard);
			default:
				return null;
			}
		}

		public static List<CardUpdateTipsCell> CreateHeroCardUpgradeTipsCells(int cardID, int level, in List<CardDetail> cardDetailList)
		{
			if (cardDetailList == null || cardDetailList.Count < 1)
			{
				return null;
			}
			Cfg_HeroLvUp_JsonData heroLvUp = GetHeroLvUp(cardID, level);
			Cfg_HeroLvUp_JsonData heroLvUp2 = GetHeroLvUp(cardID, level + 1);
			List<CardUpdateTipsCell> list = new List<CardUpdateTipsCell>();
			foreach (CardDetail cardDetail in cardDetailList)
			{
				CardUpdateTipsCell cardUpdateTipsCell = new CardUpdateTipsCell();
				cardUpdateTipsCell.skillID = cardDetail.id;
				cardUpdateTipsCell.ty = CardUpgradeTipsItemTy.Skill;
				cardUpdateTipsCell.cfgSkillDefine = cardDetail.cfgSkillDefine;
				cardUpdateTipsCell.curCfgHeroLvUp = heroLvUp;
				cardUpdateTipsCell.nextCfgHeroLvUp = heroLvUp2;
				cardUpdateTipsCell.atkTips = cardDetail.cfgSkillDefine.atkTips1;
				list.Add(cardUpdateTipsCell);
			}
			return list;
		}

		public static CardUpdateTipsCell CreateEquipCardUpgradeTipsCell(int cardID, int level, in Cfg_SkillDefine_JsonData skillCfg)
		{
			if (skillCfg == null)
			{
				return null;
			}
			Cfg_EquipLvUp_JsonData equipLvUp = GetEquipLvUp(cardID, level);
			Cfg_EquipLvUp_JsonData equipLvUp2 = GetEquipLvUp(cardID, level + 1);
			CardUpdateTipsCell cardUpdateTipsCell = new CardUpdateTipsCell();
			cardUpdateTipsCell.skillID = skillCfg.skill_id;
			cardUpdateTipsCell.ty = CardUpgradeTipsItemTy.Skill;
			cardUpdateTipsCell.cfgSkillDefine = skillCfg;
			cardUpdateTipsCell.curCfgEquipLvUp = equipLvUp;
			cardUpdateTipsCell.nextCfgEquipLvUp = equipLvUp2;
			cardUpdateTipsCell.atkTips = skillCfg.atkTips1;
			return cardUpdateTipsCell;
		}

		public static List<CardUpdateTipsCell> CreateCardUpgradeTipsCellForHeroCard(HeroCard card)
		{
			List<CardUpdateTipsCell> list = new List<CardUpdateTipsCell>();
			Cfg_HeroLvUp_JsonData cfgLvUp = card.cfgLvUp;
			Cfg_HeroLvUp_JsonData heroLvUp = GetHeroLvUp(card.id, card.lv + 1);
			list.Add(new CardUpdateTipsCell
			{
				ty = CardUpgradeTipsItemTy.HeroHp,
				curCfgHeroLvUp = cfgLvUp,
				nextCfgHeroLvUp = heroLvUp
			});
			if (cfgLvUp != null && heroLvUp != null && heroLvUp.attack - cfgLvUp.attack >= 1)
			{
				list.Add(new CardUpdateTipsCell
				{
					ty = CardUpgradeTipsItemTy.HeroAtk,
					curCfgHeroLvUp = cfgLvUp,
					nextCfgHeroLvUp = heroLvUp
				});
			}
			foreach (HeroCard.Skill skill in card.skills)
			{
				if (skill.cfgSkill.skill_type != 2 && skill.cfgSkill.skill_type != 3)
				{
					continue;
				}
				string[] array = new string[2]
				{
					skill.cfgSkill.atkTips1,
					skill.cfgSkill.atkTips2
				};
				for (int i = 0; i < array.Length; i++)
				{
					string text = array[i];
					if (!string.IsNullOrEmpty(text))
					{
						list.Add(new CardUpdateTipsCell
						{
							skillID = skill.id,
							ty = CardUpgradeTipsItemTy.Skill,
							cfgSkillDefine = skill.cfgSkill,
							curCfgHeroLvUp = cfgLvUp,
							nextCfgHeroLvUp = heroLvUp,
							atkTips = text
						});
					}
				}
			}
			return list;
		}

		public static List<CardUpdateTipsCell> CreateCardUpgradeTipsCellForEquipCard(EquipCard card)
		{
			List<CardUpdateTipsCell> list = new List<CardUpdateTipsCell>();
			Cfg_EquipLvUp_JsonData cfgLvUp = card.cfgLvUp;
			Cfg_EquipLvUp_JsonData equipLvUp = GetEquipLvUp(card.id, card.lv + 1);
			list.Add(new CardUpdateTipsCell
			{
				ty = CardUpgradeTipsItemTy.EquipHp,
				curCfgEquipLvUp = cfgLvUp,
				nextCfgEquipLvUp = equipLvUp
			});
			if (cfgLvUp != null && equipLvUp != null && equipLvUp.atkAdd - cfgLvUp.atkAdd >= 1)
			{
				list.Add(new CardUpdateTipsCell
				{
					ty = CardUpgradeTipsItemTy.EquipAtk,
					curCfgEquipLvUp = cfgLvUp,
					nextCfgEquipLvUp = equipLvUp
				});
			}
			string[] array = new string[2]
			{
				card.cfgSkill.atkTips1,
				card.cfgSkill.atkTips2
			};
			for (int i = 0; i < array.Length; i++)
			{
				string text = array[i];
				if (!string.IsNullOrEmpty(text))
				{
					list.Add(new CardUpdateTipsCell
					{
						skillID = card.cfgSkill.skill_id,
						ty = CardUpgradeTipsItemTy.Skill,
						cfgSkillDefine = card.cfgSkill,
						curCfgEquipLvUp = cfgLvUp,
						nextCfgEquipLvUp = equipLvUp,
						atkTips = text
					});
				}
			}
			return list;
		}

		public bool CheckNeedCardTotalLevel(int needCardTotalLevel)
		{
			return _totalCardLv >= needCardTotalLevel;
		}

		public static int GetSkillAddedAttack(CardUpdateTipsCell cardUpdateTipsCell)
		{
			int index = 0;
			string attr = null;
			if (cardUpdateTipsCell == null)
			{
				return 0;
			}
			ParseAttackTips(cardUpdateTipsCell.atkTips, out index, out attr);
			int skillNextAttack = GetSkillNextAttack(cardUpdateTipsCell, index);
			int skillAttack = GetSkillAttack(cardUpdateTipsCell, index);
			return Mathf.Max(0, skillNextAttack - skillAttack);
		}

		public static int GetSkillAttack(CardUpdateTipsCell cardUpdateTipsCell)
		{
			int index = 0;
			string attr = null;
			if (cardUpdateTipsCell == null)
			{
				return 0;
			}
			ParseAttackTips(cardUpdateTipsCell.atkTips, out index, out attr);
			return GetSkillAttack(cardUpdateTipsCell, index);
		}

		public static int GetSkillNextAttack(CardUpdateTipsCell cardUpdateTipsCell)
		{
			int index = 0;
			string attr = null;
			if (cardUpdateTipsCell == null)
			{
				return 0;
			}
			ParseAttackTips(cardUpdateTipsCell.atkTips, out index, out attr);
			return GetSkillNextAttack(cardUpdateTipsCell, index);
		}

		public static int GetSkillAttack(CardUpdateTipsCell cardUpdateTipsCell, int index)
		{
			int showVal = 0;
			int expVal = 0;
			if (cardUpdateTipsCell == null)
			{
				return 0;
			}
			if ((uint)index > 3u || cardUpdateTipsCell.cfgSkillDefine == null)
			{
				return 0;
			}
			string[] array = new string[4]
			{
				cardUpdateTipsCell.cfgSkillDefine.descPara1,
				cardUpdateTipsCell.cfgSkillDefine.descPara2,
				cardUpdateTipsCell.cfgSkillDefine.descPara3,
				cardUpdateTipsCell.cfgSkillDefine.descPara4
			};
			ExpressionParam expressionParam = new ExpressionParam();
			expressionParam.SkillLv = 1;
			expressionParam.CfgSkillDefine = cardUpdateTipsCell.cfgSkillDefine;
			expressionParam.PlayerLv = Singleton<PlayerModel>.Ref().BaseInfo.playerLv;
			expressionParam.CurAtk = (cardUpdateTipsCell.curCfgHeroLvUp != null) ? cardUpdateTipsCell.curCfgHeroLvUp.attack : cardUpdateTipsCell.curCfgEquipLvUp.equipStdAtk;
			expressionParam.CurHp = (cardUpdateTipsCell.curCfgHeroLvUp != null) ? cardUpdateTipsCell.curCfgHeroLvUp.hpMax : 1;
			expressionParam.MaxHp = (cardUpdateTipsCell.curCfgHeroLvUp != null) ? cardUpdateTipsCell.curCfgHeroLvUp.hpMax : 1;
			if (cardUpdateTipsCell.curCfgEquipLvUp != null)
			{
				expressionParam.EquipLv = cardUpdateTipsCell.curCfgEquipLvUp.id % 100;
			}
			SkillDescExpression.RunParameterExpNum(array[index], expressionParam, ref showVal, ref expVal);
			return showVal;
		}

		public static int GetSkillNextAttack(CardUpdateTipsCell cardUpdateTipsCell, int index)
		{
			int showVal = 0;
			int expVal = 0;
			if (cardUpdateTipsCell == null)
			{
				return 0;
			}
			if ((uint)index > 3u || cardUpdateTipsCell.cfgSkillDefine == null)
			{
				return 0;
			}
			string[] array = new string[4]
			{
				cardUpdateTipsCell.cfgSkillDefine.descPara1,
				cardUpdateTipsCell.cfgSkillDefine.descPara2,
				cardUpdateTipsCell.cfgSkillDefine.descPara3,
				cardUpdateTipsCell.cfgSkillDefine.descPara4
			};
			ExpressionParam expressionParam = new ExpressionParam();
			expressionParam.SkillLv = 1;
			expressionParam.CfgSkillDefine = cardUpdateTipsCell.cfgSkillDefine;
			expressionParam.PlayerLv = Singleton<PlayerModel>.Ref().BaseInfo.playerLv;
			expressionParam.CurAtk = (cardUpdateTipsCell.nextCfgHeroLvUp != null) ? cardUpdateTipsCell.nextCfgHeroLvUp.attack : cardUpdateTipsCell.nextCfgEquipLvUp.equipStdAtk;
			expressionParam.CurHp = (cardUpdateTipsCell.nextCfgHeroLvUp != null) ? cardUpdateTipsCell.nextCfgHeroLvUp.hpMax : 1;
			expressionParam.MaxHp = (cardUpdateTipsCell.nextCfgHeroLvUp != null) ? cardUpdateTipsCell.nextCfgHeroLvUp.hpMax : 1;
			if (cardUpdateTipsCell.nextCfgEquipLvUp != null)
			{
				expressionParam.EquipLv = cardUpdateTipsCell.nextCfgEquipLvUp.id % 100;
			}
			SkillDescExpression.RunParameterExpNum(array[index], expressionParam, ref showVal, ref expVal);
			return showVal;
		}

		public static void ParseAttackTips(string tips, out int index, out string attr)
		{
			int result = 0;
			index = -1;
			attr = string.Empty;
			if (string.IsNullOrEmpty(tips))
			{
				return;
			}
			string[] array = tips.Split('}');
			if (array == null || array.Length == 0)
			{
				return;
			}
			if (!string.IsNullOrEmpty(array[0]) && array[0].Length >= 2)
			{
				int.TryParse(array[0].Substring(1), out result);
				index = result;
			}
			if (array.Length >= 2)
			{
				attr = array[1].Trim();
			}
		}

		private static Cfg_EquipLvUp_JsonData GetEquipLvUp(int id, int lv)
		{
			return (Singleton<CfgMgr>.Ref().GetFile("Cfg_EquipLvUp_Json.json") as Cfg_EquipLvUp_JsonReader).GetEquipLvUpCfg(id, lv);
		}

		private static Cfg_HeroLvUp_JsonData GetHeroLvUp(int id, int lv)
		{
			return (Singleton<CfgMgr>.Ref().GetFile("Cfg_HeroLvUp_Json.json") as Cfg_HeroLvUp_JsonReader).GetHeroLvUpCfg(id, lv);
		}
	}
}
