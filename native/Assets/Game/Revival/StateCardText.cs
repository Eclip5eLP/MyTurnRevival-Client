// REVIVAL: a card that a state on its hero turns into a whole-side card (stateSkillTarget, e.g. Sue's melodies after her EX) says so while the
// state lasts: the text "<skillDesc_language>_<state id>", if there is one. The original only changes numbers.
using Game.Config;
using Game.Controller;
using Game.Manager;
using Game.Model.PVP;

namespace Revival.Game
{
    public static class StateCardText
    {
        /// <summary>The text for the state the hero has now, or null.</summary>
        public static string Of(Cfg_SkillDefine_JsonData cfg, Role role)
        {
            if (cfg == null || cfg.stateSkillTarget == null || role == null || role.GetStateTypeCount("LE109") != 0) return null;
            for (int i = 0; i < cfg.stateSkillTarget.Count; i += 2)
            {
                if (PvpBuffController.GetBuffsStateID(role.Buffs, cfg.stateSkillTarget[i]) == null) continue;
                string text = LanguageMgr.Language(cfg.skillDesc_language + "_" + cfg.stateSkillTarget[i]);
                if (!string.IsNullOrEmpty(text)) return text;
            }
            return null;
        }
    }
}
