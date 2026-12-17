// REVIVAL: the battle map the player picked (our own feature). The choice is the player's own and stays on the device:
// the opponent sees their own board. PvpScene.InitBattleBg spawns Selected; BattleMapPicker offers All on the Cosmetics page.
using System;
using System.Linq;
using UnityEngine;
using AssetBundleManager = global::Game.Manager.AssetBundleManager;
using AssetBundleModel = global::Game.Manager.AssetBundleModel;

namespace Revival.Game.Battle
{
    public sealed class BattleMap
    {
        public readonly string Id;
        public readonly string Title;
        public readonly string ScenePath;
        public readonly string CurtainPath;   // empty: the board has no curtain of its own

        internal BattleMap(string id, string title, string folder, bool curtain)
        {
            Id = id;
            Title = title;
            string dir = "Assets/HotRes/Battleground/" + folder;
            ScenePath = dir + "/" + folder + ".prefab";
            CurtainPath = curtain ? dir + "/Curtain/" + folder + "Curtain.prefab" : "";
        }
    }

    public static class BattleMaps
    {
        public const string PrefsKey = "Revival.BattleMap";

        // the first one is the default
        public static readonly BattleMap[] All =
        {
            new BattleMap("basic", "Basic", "Battleground_Basic", true),
            new BattleMap("christmas", "Christmas", "Battleground_Christmas", true),
            new BattleMap("christmas_stage", "Christmas Stage", "Battleground_ChristmasStage", false),
        };

        public static BattleMap Find(string id)
        {
            return All.FirstOrDefault(m => m.Id == id) ?? All[0];
        }

        public static BattleMap Selected
        {
            get { return Find(PlayerPrefs.GetString(PrefsKey, "")); }
        }

        public static void Select(string id)
        {
            PlayerPrefs.SetString(PrefsKey, Find(id).Id);
            PlayerPrefs.Save();
        }

        /// <summary>The board (with its curtain) under parent. A map that cannot be loaded gives the default one instead.</summary>
        public static GameObject Spawn(BattleMap map, Transform parent)
        {
            string bundle = map.ScenePath.Substring(0, map.ScenePath.LastIndexOf('/')) + AssetBundleModel.AssetBundleSuffix;
            GameObject board = Load(bundle, map.ScenePath);
            if (board == null)
            {
                return map == All[0] ? null : Spawn(All[0], parent);
            }
            board.transform.SetParent(parent, false);
            if (map.CurtainPath.Length > 0)
            {
                Transform location = board.transform.Find("Location");
                GameObject curtain = Load(null, map.CurtainPath);
                if (curtain != null)
                {
                    curtain.transform.SetParent(location != null ? location : board.transform, false);
                }
            }
            return board;
        }

        static GameObject Load(string bundle, string path)
        {
            try
            {
                if (bundle != null)
                {
                    AssetBundleManager.Instance.LoadAssetBundle(bundle);
                }
                GameObject go = AssetBundleManager.Instance.LoadPrefabNotPool<GameObject>(path);
                if (go == null)
                {
                    Debug.LogWarning("[BattleMaps] " + "cannot load " + path);
                }
                return go;
            }
            catch (Exception e)
            {
                Debug.LogWarning("[BattleMaps] " + "cannot load " + path + ": " + e.Message);
                return null;
            }
        }
    }
}
