// Ported from the 2.1 arm64 build (Game.UI.Logic.UISkinOverviewLayer). All methods ported. Revival: GenerateDataSet lists unowned (Locked) skins too (docs/CLIENT_PATCHES.md),
// and every skin has a Try button (a training battle with it, as the shop's Try).
using Game.Config;
using Game.Controller;
using Game.Model;
using Game.UI.UIMgr;
using Tools;
using UnityEngine;
using UnityEngine.UI;

namespace Game.UI.Logic
{
	public class UISkinOverviewLayer : UICollectionOverviewLayer
	{
		public static string IconPath(int skinId, bool defaultSkin = false)
		{
			if (!defaultSkin)
			{
				Cfg_HeroSkin_JsonData skinCfg = Cfg_HeroSkin_JsonReader.GetConfig(skinId);
				skinId = skinCfg != null ? skinCfg.itemId : 0;
			}
			Cfg_Item_JsonData itemCfg = Cfg_Item_JsonReader.GetConfig(skinId);
			return itemCfg != null ? itemCfg.avatarIcon : null;
		}

		// REVIVAL: Try (owned or not): a copy of the Use button, next to it; alone in its place for a skin that is not owned.
		private GameObject _tryButton;

		private float _clickTime;

		private const float TRY_OFFSET = 130f;

		protected override void InitUI()
		{
			if (_tryButton == null && ReplaceButton != null)
			{
				_tryButton = Object.Instantiate(ReplaceButton, ReplaceButton.transform.parent, false);
				_tryButton.name = "TryButton";
				Button button = _tryButton.GetComponent<Button>();
				button.onClick = new Button.ButtonClickedEvent(); // the copy would Use the skin too
				button.onClick.AddListener(OnTryClicked);
				LanguageTextTools label = _tryButton.GetComponentInChildren<LanguageTextTools>(true);
				if (label != null)
				{
					label.key = "UI_Lobby_Shop_Buy_Confirm_Prefab_1"; // "Try"
				}
			}
			base.InitUI();
		}

		protected override void SetCollectionButtonState(CollectingStatus status)
		{
			base.SetCollectionButtonState(status);
			if (_tryButton == null)
			{
				return;
			}
			bool owned = status == CollectingStatus.Activated || status == CollectingStatus.InUse;
			Place(_tryButton, owned ? -TRY_OFFSET : 0f);
			Place(ReplaceButton, owned ? TRY_OFFSET : 0f);
			Place(InUsingObj, owned ? TRY_OFFSET : 0f);
			_tryButton.SetActive(_selectedItem != null && _selectedItem.Item != null);
		}

		private static void Place(GameObject obj, float x)
		{
			RectTransform rect = obj != null ? obj.transform as RectTransform : null;
			if (rect != null)
			{
				rect.anchoredPosition = new Vector2(x, rect.anchoredPosition.y);
			}
		}

		private void OnTryClicked()
		{
			int skinId = _selectedItem != null && _selectedItem.Item != null ? _selectedItem.Item.ID : 0;
			Cfg_HeroSkin_JsonData config = skinId > 0 ? Cfg_HeroSkin_JsonReader.GetConfig(skinId) : null;
			if (config == null || Time.time - _clickTime <= 1f)
			{
				return;
			}
			_clickTime = Time.time;
			Singleton<PvpSceneController>.Ref().Req1501(config.heroId, skinId);
			Singleton<PlayerController>.Ref().OnReq1605(Constant.EnumGameModelType.Trial);
		}

		public override void OnClose()
		{
			LayerManager.CloseLayerJustName(new Intent(LayerType.UI_Lobby_Skin_Layer), true);
		}

		public override void GenerateDataSet()
		{
			if (_baseCard == null)
			{
				return;
			}
			CardModel.HeroCard heroCard = (CardModel.HeroCard)_baseCard;
			if (heroCard.skins == null || heroCard.skins.Count < 1)
			{
				return;
			}
			for (int i = 0; i < heroCard.skins.Count; i++)
			{
				SkinModel.Skin skin = heroCard.skins[i];
				// REVIVAL: every skin but Hide (5) is listed, unowned ones as Locked (4, view only); the original took only
				// InUse/Activated (1-2) (docs/CLIENT_PATCHES.md, UISkinOverviewLayer.GenerateDataSet: status 1-4).
				if (skin.status < CollectingStatus.InUse || skin.status >= CollectingStatus.Hide)
				{
					continue;
				}
				// REVIVAL: a skin that was never released is not listed unless owned, as the other collection lists do it (the
				// Machine Emperor has no art and no model in this version).
				Cfg_Item_JsonData skinItem = skin.status == CollectingStatus.Locked ? Cfg_Item_JsonReader.GetConfig(skin.cfg.itemId) : null;
				if (skinItem != null && !Singleton<TimeTools>.Ref().IsEqualOrGreaterThan(skinItem.beginDate))
				{
					continue;
				}
				// The default skin (id a multiple of the hero id) shows the hero's level-up item icon.
				bool defaultSkin = skin.id % skin.cfg.heroId == 0;
				int iconId = defaultSkin ? heroCard.cfgLvUp.consumeId1 : skin.id;
				CardDetailModel.CollectingItem item = new CardDetailModel.CollectingItem(SkinModel.GetCfgSkinID(skin.id, heroCard.id), skin.cfg.itemId, IconPath(iconId, defaultSkin), skin.cfg.skinName, skin.cfg.tips, 0, skin.status, skin.cfg.order);
				_collectingItemList.Add(item);
			}
			_collectingItemList.Sort(Sort);
		}

		public override void OnUsingItemEvent(params object[] param)
		{
			if (param == null || param.Length < 2)
			{
				return;
			}
			object type = param[0];
			int id = (int)param[1];
			if ((CollectingType)type != CollectingType.Skin)
			{
				return;
			}
			if (UICollectingGroupItem != null)
			{
				UICollectingGroupItem.SetInUsingItemByID(id);
			}
			if (_selectedItem != null && _selectedItem.Item != null && _selectedItem.Item.ID == id)
			{
				SetCollectionButtonState(CollectingStatus.InUse);
			}
		}
	}
}
