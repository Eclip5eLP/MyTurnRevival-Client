// Ported from the 2.1 arm64 build (Game.Config.Cfg_SkillState_JsonData, the members outside the generated config pattern). All members ported.
// Hand-port them here; tools/native_gen_cfg.py creates this file once and never overwrites it.
using System.Collections.Generic;

namespace Game.Config
{
	public partial class Cfg_SkillState_JsonData
	{
		// Ported (2.1 arm64): empty in the original; only the Lua wrap calls it.
		public void Refresh()
		{
		}

		// Revival: mark 7 = a special rule of an event opponent (Cfg_SkillState_Json), labelled as one.
		public bool IsEventRule
		{
			get
			{
				return mark == 7;
			}
		}

		public static string EventRuleText(string text)
		{
			return string.Format(Game.Manager.LanguageMgr.LanguageUI("eventRule"), text);
		}

		// Ported (2.1 arm64).
		public string GetLastingFx(int skinID, int specialStateFlag = -1)
		{
			return Game.Model.SkinModel.FindSkinForCfg(skinID, lastingFx, specialStateFlag);
		}
	}
}
