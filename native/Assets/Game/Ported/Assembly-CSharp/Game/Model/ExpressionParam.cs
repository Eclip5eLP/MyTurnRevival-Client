// Ported from the 2.1 arm64 build (Game.Model.ExpressionParam). All members ported (auto-properties; the ctor sets DiffFormat). Revival: CurAnger, CurShield (curAnger, curShield in a description).
using System;
using Game.Config;

namespace Game.Model
{
	public class ExpressionParam
	{
		public Cfg_SkillDefine_JsonData CfgSkillDefine { get; set; }

		public string Text { get; set; }   // REVIVAL: instead of the skill's own (StateCardText)

		public int SkillLv { get; set; }

		public int CurAtk { get; set; }

		public int MyAvgInitAtk { get; set; }

		public int OtherAvgInitAtk { get; set; }

		public int CurHp { get; set; }

		public int MaxHp { get; set; }

		public Func<float> Damage { get; set; }

		public Func<float> Heal { get; set; }

		public Func<float> Shield { get; set; }

		public Func<float> Energy { get; set; }

		public string DiffFormat { get; set; } = "<color=#00ff00ff>{0}</color>";

		public int PlayerLv { get; set; }

		public int EquipLv { get; set; }

		// Revival: the hero's Energy, for cards that spend it (curAnger).
		public int CurAnger { get; set; }

		// Revival: the hero's Shield (curShield).
		public int CurShield { get; set; }

		public int CurMp { get; set; }

		public int MaxMp { get; set; }

		public Func<float> CardsNowNum { get; set; }

		public Func<float> DeadAtkCellsNum { get; set; }

		public Func<float> DeadAllCellsNum { get; set; }

		public Func<int, int> FuncCardStateStack { get; set; }

		public Func<int, int> FuncCellStateStack { get; set; }
	}
}
