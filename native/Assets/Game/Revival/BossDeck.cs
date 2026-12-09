// REVIVAL: the boss window's Fight opens the deck chooser first, as the other modes' Start does (MainUIController
// .OnEnterTeamLineupChoose); only the chooser's own Fight starts the boss battle. Called from content/lua/Boss.lua.
// The chooser edits and selects the Standard decks (TeamLineup itype 1), which is what the server fights the boss with
// (bossmode.ts request9141).
using Game.Controller;
using Game.Manager;
using Game.Model;
using Game.UI.UIMgr;
using Tools;

namespace Revival.Game
{
    public static class BossDeck
    {
        /// <summary>Opens the deck chooser titled `title`; its Fight calls Lua Boss.StartFight (request9141).</summary>
        public static void Choose(string title)
        {
            Singleton<TeamLineupController>.Ref().ShowTeamLineupChooseDialog(TeamLineupModel.TeamLineupChooseType.PreGroup, delegate
            {
                LuaInterface.LuaFunction start = LuaManager.HasLua ? LuaManager.Instance.GetFunctionQuiet("Boss.StartFight") : null;
                start?.Call();
            }, Close, title ?? "");
        }

        /// <summary>Closes the deck chooser (the fight started, or Back).</summary>
        public static void Close()
        {
            LayerManager.CloseLayerJustName(new Intent(LayerType.TeamLineupChooseDialog), true);
        }
    }
}
