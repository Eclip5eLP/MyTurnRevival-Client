// Ported from the 2.1 arm64 build (Game.UI.Logic.UISkinActivating). All methods ported.
using System;
using Game.Controller;
using Game.Manager;
using Game.Model;
using Game.UI.UIMgr;
using Tools;
using UnityEngine;

namespace Game.UI.Logic
{
	public class UISkinActivating : UIHeroCardActivating
	{
		public Transform AvatarTrans;

		private const string RARITY_ICON_PATH = "UI_Lobby_Basic_Skin_Rarity";

		private PlayerAvatar _playerAvatar;

		public override void OnExit()
		{
			base.OnExit();
			if (_playerAvatar != null)
			{
				_playerAvatar.DoRecycle();
				_playerAvatar = null;
			}
		}

		protected override void InitUI()
		{
			base.InitUI();
			NewCardActivatingModel.SkinItem skinItem = _cardItem as NewCardActivatingModel.SkinItem;
			if (skinItem != null)
			{
				CreatePlayerAvatar(skinItem.AvatarIconPath, skinItem.AvatarFramePath);
			}
		}

		protected void CreatePlayerAvatar(string avatarPath, string avatarFramePath)
		{
			_playerAvatar = UxShareManager.CreateShareUI<PlayerAvatar>("Avatar", AvatarTrans);
			_playerAvatar.Init(avatarPath, avatarFramePath);
		}

		protected override string GetRarityIconPath(Constant.CardRarity cardRarity)
		{
			return string.Format(LoadConfigMgr.GetResourceCode("UI_Lobby_Basic_Skin_Rarity"), (int)cardRarity);
		}

		protected override string GetRarityDescription(Constant.CardRarity cardRarity)
		{
			NewCardActivatingModel.SkinItem skinItem = _cardItem as NewCardActivatingModel.SkinItem;
			string heroName = (skinItem != null) ? skinItem.HeroName : string.Empty;
			string skin = LanguageMgr.LanguageUI("UI_Skin_Activating_Prefab_1");
			return heroName + ((skin.Length > 0 && skin[0] < 128) ? " " : "") + skin; // REVIVAL: "Musician Skin", not "MusicianSkin"
		}

		public override void OnClose()
		{
			NewCardActivatingModel.SkinItem skinItem = _cardItem as NewCardActivatingModel.SkinItem;
			if (skinItem != null)
			{
				CardModel.BaseCard baseCard = Singleton<CardModel>.Ref().GetBaseCard(skinItem.HeroID);
				if (baseCard != null && baseCard.active)
				{
					string msg = string.Format(LanguageMgr.LanguageUI("UI_Skin_Activating_Prefab_2"), (_cardItem != null) ? _cardItem.Name : string.Empty);
					UITools.ShowConfirm(LanguageMgr.LanguageUI("system_1"), msg, LanguageMgr.LanguageUI("UI_Skin_Activating_Prefab_3"), UseSkin, null, CloseLayer, "");
					return;
				}
			}
			CloseLayer();
		}

		protected void UseSkin()
		{
			NewCardActivatingModel.SkinItem skinItem = _cardItem as NewCardActivatingModel.SkinItem;
			if (skinItem == null)
			{
				return;
			}
			CardModel.BaseCard baseCard = Singleton<CardModel>.Ref().GetBaseCard(skinItem.HeroID);
			if (baseCard != null)
			{
				CardModel.HeroCard heroCard = baseCard as CardModel.HeroCard;
				Singleton<CardController>.Ref().OnReq1304(heroCard.uid, skinItem.ID, null);
			}
		}

		protected void CloseLayer()
		{
			LayerManager.CloseLayerJustName(new Intent(LayerType.UI_Skin_Activating_Prefab), true);
		}
	}
}
