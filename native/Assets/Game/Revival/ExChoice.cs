// REVIVAL: an EX that offers a choice (Sue's Ambush on All Sides: afterChooseEffect on an EX) asks at once. The original first had the player
// pick a side on the board, which such an EX does not need: the option says who it is for. The server sends the options and plays the
// EX with the answer (engine.ts choose). An EX with a target keeps the original way (the Soul Reaper's with talent 3 has the
// field, too, but offers nothing).
using Game.Model.PVP;
using UnityEngine;

namespace Revival.Game
{
    public static class ExChoice
    {
        static float _asked = -10f;

        /// <summary>True: the EX was asked for, no target selection.</summary>
        public static bool Ask(Role role)
        {
            var skill = role != null ? role.SuperSkillData : null;
            var cfg = skill != null && skill.CardData != null ? skill.CardData.Cfg : null;
            if (cfg == null || cfg.afterChooseEffect == 0 || cfg.skillTarget != 0) return false;
            if (Time.unscaledTime - _asked > 1.5f)   // a double tap asks once
            {
                _asked = Time.unscaledTime;
                skill.ExecuteSuperSkill();
            }
            return true;
        }
    }
}
