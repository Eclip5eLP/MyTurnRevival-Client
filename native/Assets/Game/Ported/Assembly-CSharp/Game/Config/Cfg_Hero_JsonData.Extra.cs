// Ported from the 2.1 arm64 build (Game.Config.Cfg_Hero_JsonData, the members outside the generated config pattern). All members ported.
// Hand-port them here; tools/native_gen_cfg.py creates this file once and never overwrites it.
using System.Collections.Generic;

namespace Game.Config
{
	public partial class Cfg_Hero_JsonData
	{
		// Ported (2.1 arm64): .cctor.
		private static readonly string[] ms_RareName = new string[5] { "common_???", "common_normal", "common_rare", "common_epic", "common_legend" };

		private static readonly string[] ms_HeroTypeName = new string[6] { "common_???", "common_defense", "common_physic", "common_magic", "common_assist", "common_expert" };

		public HeroType eHeroType
		{
			get
			{
				// Ported (2.1 arm64).
				return (HeroType)heroType;
			}
		}

		// Ported (2.1 arm64).
		public string GetRareName()
		{
			if (rare < ms_RareName.Length && rare >= 1)
			{
				return Game.Manager.LanguageMgr.LanguageUI(ms_RareName[rare]);
			}
			return Game.Manager.LanguageMgr.LanguageUI("common_???");
		}

		// Ported (2.1 arm64).
		public string GetHeroTypeName()
		{
			if (heroType < ms_HeroTypeName.Length && heroType >= 1)
			{
				return Game.Manager.LanguageMgr.LanguageUI(ms_HeroTypeName[heroType]);
			}
			return Game.Manager.LanguageMgr.LanguageUI("common_???");
		}

		// Ported (2.1 arm64).
		public string GetHeroCV()
		{
			Game.Manager.LanguageMgr languageMgr = Tools.Singleton<Game.Manager.LanguageMgr>.Ref();
			string languageShort = languageMgr.GetLanguageShort(Tools.Singleton<Game.Manager.LanguageMgr>.Ref().GetVocalLanguage());
			string cv = Game.Manager.LanguageMgr.Language(hero_cv.Replace("{0}", languageShort));
			// REVIVAL: 2.1 only names the Japanese cast; with English voices they still speak every line without a recording.
			return string.IsNullOrEmpty(cv) ? Game.Manager.LanguageMgr.Language(hero_cv.Replace("{0}", languageMgr.SupportVLangShot[0])) : cv;
		}

		// Ported (2.1 arm64): fills SkillIdToUnlockLv from skills/skillUnlockLv. In the original only the Lua wrap calls it.
		public void Refresh()
		{
			int result = 0;
			if (string.IsNullOrEmpty(skills) || string.IsNullOrEmpty(skillUnlockLv))
			{
				return;
			}
			string[] array = skills.Split(';');
			string[] array2 = skillUnlockLv.Split(';');
			if (array.Length == array2.Length)
			{
				for (int i = 0; i < array.Length; i++)
				{
					int result2 = 0;
					if (int.TryParse(array[i], out result))
					{
						if (int.TryParse(array2[i], out result2))
						{
							if (SkillIdToUnlockLv.ContainsKey(result))
							{
								UnityEngine.Debug.LogWarningFormat("Hero Table Error at Hero name:{0}, skillID = {1} redefined!", hero_name, result);
							}
							else
							{
								SkillIdToUnlockLv.Add(result, result2);
							}
						}
						else
						{
							UnityEngine.Debug.LogWarningFormat("Hero Table Error at Hero name:{0}, TryParse skillUnlockLv error! skillID = {1}", hero_name, array2[i]);
						}
					}
					else
					{
						UnityEngine.Debug.LogWarningFormat("Hero Table Error at Hero name:{0}, TryParse skillID error! skillID = {1}", hero_name, array[i]);
					}
				}
			}
			else
			{
				UnityEngine.Debug.LogWarningFormat("Hero Table Error at Hero name:{0}, skills no match with skillUnlockLv", hero_name);
			}
		}

		// Ported (2.1 arm64): the skin getters below (no null check on the skin config, like the original).
		public string GetModel(int skinID)
		{
			return Game.Model.SkinModel.FindSkinCfgData(skinID, hero_id).model;
		}

		public string GetUIem(int skinID)
		{
			return Game.Model.SkinModel.FindSkinCfgData(skinID, hero_id).uiem;
		}

		public string GetSkinProtrait(int skinID)
		{
			return Game.Model.SkinModel.FindSkinCfgData(skinID, hero_id).skinProtrait;
		}

		public string GetThinkingVoice(int skinID)
		{
			return Game.Model.SkinModel.FindSkinCfgData(skinID, hero_id).thinkingVoice;
		}

		public string GetTimingVoice(int skinID)
		{
			return Game.Model.SkinModel.FindSkinCfgData(skinID, hero_id).timingVoice;
		}

		public string GetManaVoice(int skinID)
		{
			return Game.Model.SkinModel.FindSkinCfgData(skinID, hero_id).manaVoice;
		}

		public string GetBanningVoice(int skinID)
		{
			return Game.Model.SkinModel.FindSkinCfgData(skinID, hero_id).banningVoice;
		}

		public string GetReadyVoice(int skinID)
		{
			return Game.Model.SkinModel.FindSkinCfgData(skinID, hero_id).readyVoice;
		}

		public string GetThinkingWords(int skinID)
		{
			return Game.Model.SkinModel.FindSkinCfgData(skinID, hero_id).thinkingWords;
		}

		public string GetTimingWords(int skinID)
		{
			return Game.Model.SkinModel.FindSkinCfgData(skinID, hero_id).timingWords;
		}

		public string GetManaWords(int skinID)
		{
			return Game.Model.SkinModel.FindSkinCfgData(skinID, hero_id).manaWords;
		}

		public string GetBanningWords(int skinID)
		{
			return Game.Model.SkinModel.FindSkinCfgData(skinID, hero_id).banningWords;
		}

		public string GetReadyWords(int skinID)
		{
			return Game.Model.SkinModel.FindSkinCfgData(skinID, hero_id).readyWords;
		}

		public string GetDieVoice(int skinID)
		{
			return Game.Model.SkinModel.FindSkinCfgData(skinID, hero_id).dieVoice;
		}

		public string GetHitVoice1(int skinID)
		{
			return Game.Model.SkinModel.FindSkinCfgData(skinID, hero_id).hit1Voice;
		}

		public string GetHitVoice2(int skinID)
		{
			return Game.Model.SkinModel.FindSkinCfgData(skinID, hero_id).hit2Voice;
		}

		public string GetHitVoice3(int skinID)
		{
			return Game.Model.SkinModel.FindSkinCfgData(skinID, hero_id).hit3Voice;
		}

		public string GetSuperSkillPortrait(int skinID)
		{
			return Game.Model.SkinModel.FindSkinCfgData(skinID, hero_id).superSkillPortrait;
		}

		public string GetPeakPortrait(int skinID)
		{
			return Game.Model.SkinModel.FindSkinCfgData(skinID, hero_id).peakPortrait;
		}

		public string GetBattleLifeIcon(int skinID)
		{
			return Game.Model.SkinModel.FindSkinCfgData(skinID, hero_id).battleLifeIcon;
		}

		public string GetBattleSettlementIcon(int skinID)
		{
			return Game.Model.SkinModel.FindSkinCfgData(skinID, hero_id).battleSettlementIcon;
		}

		public string GetVsProtraitVoice(int skinID)
		{
			return Game.Model.SkinModel.FindSkinCfgData(skinID, hero_id).vsProtrait;
		}
	}
}
