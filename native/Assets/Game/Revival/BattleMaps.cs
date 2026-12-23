// REVIVAL: battle maps as a cosmetic (server/src/maps.ts has the rules). 2.1 had a table of battle scenes (Cfg_BattleScene) but always
// loaded its first active row. Here a map is an item of type 19 (Cfg_Item.para1 = the scene row): the server picks one per battle
// and sends it as a map item in both teams' BTeam.myCollects, so both players, spectators and replays show the same map. The
// Cosmetics window gets a "Maps" tab, built at runtime from its own card back row and tab button. A new map needs no code.
using System.Collections.Generic;
using Game.Config;
using Game.Manager;
using Game.Model;
using Game.UI.Logic;
using Google.Protobuf.Collections;
using SuperScrollView;
using Tools;
using UnityEngine;
using UnityEngine.UI;

namespace Revival.Game
{
    public static class BattleMaps
    {
        /// <summary>The "Default" map item: everyone's, and what counts as equipped when no other map is.</summary>
        public const int DefaultItem = 128001;

        /// <summary>Cfg_BattleScene row of the current battle; 0 = not said (tutorial, old replay, older server): the active row.</summary>
        static int _scene;

        // ---------------------------------------------------------------- battle

        public static void NewBattle()
        {
            _scene = 0;
        }

        /// <summary>A team's cosmetics from the battle start: keeps the map among them.</summary>
        public static void FromTeam(RepeatedField<int> collects)
        {
            if (collects == null) return;
            foreach (int id in collects)
            {
                Cfg_Item_JsonData item = Cfg_Item_JsonReader.GetConfig(id);
                if (item != null && item.GetItemType() == ItemType.Map) _scene = item.para1;
            }
        }

        /// <summary>The scene to load for this battle.</summary>
        public static Cfg_BattleScene_JsonData Scene()
        {
            var table = (Singleton<CfgMgr>.Ref().GetFile("Cfg_BattleScene_Json.json") as Cfg_BattleScene_JsonReader).DataInFile;
            if (_scene != 0 && table.TryGetValue(_scene, out Cfg_BattleScene_JsonData row)) return row;
            foreach (Cfg_BattleScene_JsonData r in table.Values)
            {
                if (r.isActive == 1) return r;
            }
            return null;
        }

        // ---------------------------------------------------------------- Cosmetics window

        /// <summary>All maps: the player's own and the default one to pick, the others locked (CosmeticLocks).</summary>
        public static List<CollectingModel.CollectingItem> List()
        {
            var list = new List<CollectingModel.CollectingItem>();
            List<int> owned = Singleton<ItemModel>.Ref().GetOwnedItemList(ItemType.Map); // para1 = the scene
            foreach (Cfg_Item_JsonData cfg in (Singleton<CfgMgr>.Ref().GetFile("Cfg_Item_Json.json") as Cfg_Item_JsonReader).DataInFile.Values)
            {
                if (cfg.GetItemType() != ItemType.Map) continue;
                bool mine = cfg.itemId == DefaultItem || owned.Contains(cfg.para1);
                if (!mine && !Singleton<TimeTools>.Ref().IsEqualOrGreaterThan(cfg.beginDate)) continue;
                list.Add(new CollectingModel.CollectingItem(cfg.itemId, cfg.itemName, cfg.icon2, cfg.itemUnlock, 0, 0, 0, 0, null, cfg.itemId,
                    cfg.itemId, 0, mine ? CollectingStatus.Activated : CollectingStatus.Locked));
            }
            list.Sort(CollectingModel.Sort);
            return list;
        }

        public const int PerLine = 3;
        /// <summary>The maps' own red dot: its kind (after the game's RedPosType values) and its place in the red dot tree.</summary>
        public const Protocol.RedPosType RedPos = (Protocol.RedPosType)100;
        public const string RedNode = "Lobby.Collect.CardCollet.Map";

        const string RowName = "UIMapGroupItem"; // MyCollectingLayer.UIGroupItemName(CollectingType.Map)

        // The card back's frame (UI_Lobby_Card_Card_back, 163 x 285) is 6 thick left and right and 9 at the top, its name strip 49 high. Those keep
        // their size (9-slice) and only the opening grows, to 16:9 as the pictures are.
        static readonly Vector2 Picture = new Vector2(268f, 151f);
        static readonly Vector4 Border = new Vector4(6f, 49f, 6f, 9f); // left, bottom, right, top
        static readonly Vector2 Cell = new Vector2(Border.x + Picture.x + Border.z, Border.w + Picture.y + Border.y);
        static Sprite _frame;

        /// <summary>Adds the tab (with its red dot) and the row prefab; before the list view is set up.</summary>
        public static void AddTab(MyCollectingLayer layer)
        {
            LoopListView view = layer.LoopListView;
            ToggleButton last = null;
            foreach (ToggleButton t in layer.GetComponentsInChildren<ToggleButton>(true))
            {
                if (t.name == "Toggle_3") return;
                if (t.name == "Toggle_2") last = t;
            }
            UICollectingGroupItem source = view.ItemPrefab("UICardBackGroupItem")?.GetComponent<UICollectingGroupItem>();
            if (last == null || source == null) return;

            // the row: three landscape cells instead of five card backs
            var row = Object.Instantiate(source, source.transform.parent, false);
            row.name = RowName;
            row.CollectingType = CollectingType.Map;
            var rt = (RectTransform)row.transform;
            rt.sizeDelta = new Vector2(rt.sizeDelta.x, Cell.y + 24f);
            for (int i = PerLine; i < row.Items.Length; i++) Object.DestroyImmediate(row.Items[i].gameObject);
            System.Array.Resize(ref row.Items, PerLine);
            foreach (UICollectingItem item in row.Items)
            {
                item.CollectingType = CollectingType.Map;
                var c = (RectTransform)item.transform;
                Vector2 grow = Cell - c.sizeDelta;
                c.sizeDelta = Cell;
                var cell = (UICardBackItem)item;
                Image frame = item.GetComponent<Image>();
                if (_frame == null || _frame.texture == null)
                {
                    Canvas canvas = layer.GetComponentInParent<Canvas>();
                    _frame = Sprite.Create(frame.sprite.texture, frame.sprite.textureRect, new Vector2(0.5f, 0.5f),
                        canvas != null ? canvas.referencePixelsPerUnit : 100f, 0, SpriteMeshType.FullRect, Border);
                }
                frame.sprite = _frame;
                frame.type = Image.Type.Sliced;
                Place(cell.Icon.rectTransform);
                Place((RectTransform)cell.DisabledMask.transform);
                ((RectTransform)cell.Highlight.transform).sizeDelta += grow;
                cell.Name.rectTransform.sizeDelta = new Vector2(Picture.x, cell.Name.rectTransform.sizeDelta.y);
                cell.Name.resizeTextForBestFit = false;
                cell.Name.horizontalOverflow = HorizontalWrapMode.Overflow;
            }
            row.gameObject.SetActive(false);
            view.AddItemPrefab(row.gameObject, -12f, 2);

            // the tab: its click handler and toggle group come with the copy; the name carries its number
            ToggleButton tab = Object.Instantiate(last, last.transform.parent, false);
            tab.name = "Toggle_3";
            var from = (RectTransform)last.transform;
            ((RectTransform)tab.transform).anchoredPosition = from.anchoredPosition - new Vector2(0f, from.rect.height);
            foreach (LanguageTextTools text in tab.GetComponentsInChildren<LanguageTextTools>(true))
            {
                text.key = "UI_Lobby_MyCollecting_Maps";
                text.GetComponent<Text>().text = LanguageMgr.LanguageUI(text.key);
            }
            if (tab.transform.Find(layer.MuRedPoint.name) is RectTransform dot)
                Singleton<global::Game.Manager.RedMgr.RedPointController>.Ref().CreateRedPoint(dot, RedNode);
        }

        static void Place(RectTransform rt)
        {
            rt.localScale = Vector3.one;
            rt.sizeDelta = Picture;
            rt.anchoredPosition = new Vector2(0f, -Border.w);
        }
    }
}
