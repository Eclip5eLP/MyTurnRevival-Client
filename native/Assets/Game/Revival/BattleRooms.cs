// REVIVAL: battle posts and custom lobbies, the C# side of content/lua/Lobby.lua (server: server/src/circle.ts, lobbies.ts).
//   * battle posts: the original has the whole flow (UIFriendGroupInviteFight, requests 1950 / 1951, the post in the Circle), but nothing
//     opened its window any more; WritePost does.
//   * a shared lobby is a Circle post with battle type 100 + the lobby's mode: name = the text, players = the TV id ("3/16");
//     UIFriendGroupFightItem draws it with DrawLobby, its button joins (Lua event LobbyJoin).
using Game;
using Game.Controller;
using Game.Manager;
using Game.Model;
using Game.Model.PVP;
using Game.UI.Logic;
using Game.UI.UIMgr;
using Tools;
using UnityEngine;

namespace Revival.Game
{
    public static class BattleRooms
    {
        const int LobbyTypes = 100;

        /// <summary>Opens the text window of a battle post (3 Fair Decks, 10 Duel Decks).</summary>
        public static void WritePost(int battleType)
        {
            Singleton<FriendController>.Ref().chooseBattleType = battleType;
            Intent intent = new Intent(LayerType.FriendGroupInviteFight);
            intent.SetAction(Intent.ACTION_TOUCH_BLOCK | Intent.ACTION_BG_BLUR | Intent.ACTION_ANIM_SCALE);
            LayerManager.ShowLayer(intent);
        }

        public static void CancelPost()
        {
            Singleton<FriendController>.Ref().OnReq1950(2);
        }

        public static void Watch(int userId)
        {
            Singleton<PvpSceneController>.Ref().Req1130(userId, 1);
        }

        public static void Copy(string text)
        {
            GUIUtility.systemCopyBuffer = text;
        }

        public static string MyName()
        {
            return Singleton<PlayerModel>.Ref().AccountInfo.nickname ?? string.Empty;
        }

        /// <summary>
        /// Sorting order for the small bar (waiting battle post, my lobby): over the topmost full screen, under every window on it; -1 outside
        /// the menus.
        /// </summary>
        public static int BarOrder()
        {
            if (GameSceneManager.Instance.CurSceneType() != SceneType.HomeScene) return -1;
            Transform root = LayerManager.GetInstance().GetRootCanvas();
            int order = -1;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform layer = root.GetChild(i);
                Canvas canvas = layer.GetComponent<Canvas>();
                if (canvas == null || !layer.gameObject.activeInHierarchy || canvas.sortingOrder < order) continue;
                if (layer.GetComponentInChildren<UIMainUITopBars>() == null) continue;
                order = canvas.sortingOrder;
                // the screen's own inner canvases (the home screen's buttons) lie above it, below the next window (10 further)
                foreach (Canvas inner in layer.GetComponentsInChildren<Canvas>())
                    if (inner.overrideSorting && inner.sortingOrder < canvas.sortingOrder + 9) order = Mathf.Max(order, inner.sortingOrder);
                _home = layer.name.StartsWith("UI_Lobby_Main_Prefab");
            }
            return order < 0 ? -1 : order + 1;
        }

        static bool _home;

        /// <summary>The home screen is the topmost full screen (of the last BarOrder): room for the bar's lines; else they are small.</summary>
        public static bool OnHome() => _home;

        public static bool IsLobby(BattleType type) => (int)type >= LobbyTypes;

        public static string LobbyTitle(MomentModel.FightingADuelModel post)
        {
            string mode = LanguageMgr.LanguageUI((int)post.BattleType - LobbyTypes == 10 ? "common_battleType_vs_standard_unlimited" : "common_battleType_vs_standard");
            return string.Format(LanguageMgr.LanguageUI("lobbyPost_title"), mode, post.TVId);
        }

        public static void Join(string postId)
        {
            LuaHooks.Fire("LobbyJoin", postId, null);
        }
    }
}
