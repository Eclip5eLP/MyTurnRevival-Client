// Ported from the 2.1 arm64 build (Game.Model.SkillDescExpression incl. <>c, <>c__DisplayClass3_0 as lambdas).
// All methods ported. Revival, for values that grow with the battle: curAnger (Energy), lostHp, curShield, curMana and cellStateAdd(id)
// (stacks of a state) are 0 in the "expected" value, so a raised number is green (cellStateStack counts in both and stays white).
// toDamage(x) = x with the damage bonus, rounded up and at least 1, for cards that round each part before they add it (judgeDamage MIN1).
using System;
using System.Collections.Generic;
using Game.Config;
using Game.Manager;
using Tools;
using UnityEngine;

namespace Game.Model
{
	public class SkillDescExpression
	{
		static SkillDescExpression()
		{
		}

		public static string RunParameterExpr(ExpressionParam exprParam)
		{
			string skillDesc = exprParam.Text ?? exprParam.CfgSkillDefine.skillDesc;   // REVIVAL: Text
			string value = LoadConfigMgr.GetGlobalConfig("atkNowRatio").value;
			exprParam.CurAtk = Mathf.FloorToInt(float.Parse(value) * (float)exprParam.CurAtk);
			string text = RunParameterExpr(exprParam.CfgSkillDefine.descPara1, exprParam);
			string text2 = RunParameterExpr(exprParam.CfgSkillDefine.descPara2, exprParam);
			string text3 = RunParameterExpr(exprParam.CfgSkillDefine.descPara3, exprParam);
			string text4 = RunParameterExpr(exprParam.CfgSkillDefine.descPara4, exprParam);
			return string.Format(skillDesc, text, text2, text3, text4);
		}

		public static string RunParameterExprExtra(ExpressionParam exprParam)
		{
			string skillDesc_extra = exprParam.CfgSkillDefine.skillDesc_extra;
			string value = LoadConfigMgr.GetGlobalConfig("atkNowRatio").value;
			exprParam.CurAtk = Mathf.FloorToInt(float.Parse(value) * (float)exprParam.CurAtk);
			string text = RunParameterExpr(exprParam.CfgSkillDefine.descPara1, exprParam);
			string text2 = RunParameterExpr(exprParam.CfgSkillDefine.descPara2, exprParam);
			string text3 = RunParameterExpr(exprParam.CfgSkillDefine.descPara3, exprParam);
			string text4 = RunParameterExpr(exprParam.CfgSkillDefine.descPara4, exprParam);
			return string.Format(skillDesc_extra, text, text2, text3, text4);
		}

		public static bool RunParameterExpNum(string aExpression, ExpressionParam exprParam, ref int showVal, ref int expVal)
		{
			if (string.IsNullOrEmpty(aExpression))
			{
				return false;
			}
			try
			{
				ExpressionParser expressionParser = new ExpressionParser();
				// Defaults: the "expected" value is computed with these, the shown value with the real ones below.
				expressionParser.AddConst("Damage", () => 1f);
				expressionParser.AddConst("Energy", () => 1f);
				expressionParser.AddConst("Heal", () => 1f);
				expressionParser.AddConst("Shield", () => 1f);
				expressionParser.AddConst("cardsNowNum", () => 0f);
				expressionParser.AddConst("curAnger", () => 0f);
				expressionParser.AddConst("lostHp", () => 0f);
				expressionParser.AddConst("curShield", () => 0f);
				expressionParser.AddConst("curMana", () => 0f);
				expressionParser.AddFunc("toDamage", (float[] p) => ToDamage(p[0], 1f));
				expressionParser.AddFunc("cellStateAdd", (float[] p) => 0f);
				expressionParser.AddConst("deadAtkCellsNum", () => 0f);
				expressionParser.AddConst("deadAllCellsNum", () => 0f);
				expressionParser.AddFunc("cardStateStack", (float[] p) => 0f);
				expressionParser.AddFunc("cellStateStack", (float[] p) => 0f);
				expressionParser.AddFunc("toInt", (float[] p) => Mathf.FloorToInt(p[0]));
				expressionParser.AddFunc("toCeil", (float[] p) => Mathf.CeilToInt(p[0]));
				// The original clamps p[0] to [1, p[0]] (both bounds read p[0]); kept as is.
				expressionParser.AddFunc("toClamp", (float[] p) => Mathf.Clamp(p[0], 1f, p[0]));
				if (exprParam.FuncCardStateStack != null)
				{
					expressionParser.AddFunc("cardStateStack", (float[] p) => exprParam.FuncCardStateStack((int)p[0]));
				}
				if (exprParam.FuncCellStateStack != null)
				{
					expressionParser.AddFunc("cellStateStack", (float[] p) => exprParam.FuncCellStateStack((int)p[0]));
				}
				Expression expression = expressionParser.EvaluateExpression(aExpression);
				BindingParameters(expression, exprParam);
				expVal = RoundingRule(expression, expressionParser, exprParam);
				expressionParser.AddConst("curAnger", () => exprParam.CurAnger);
				expressionParser.AddConst("lostHp", () => Mathf.Max(0, exprParam.MaxHp - exprParam.CurHp));
				expressionParser.AddConst("curShield", () => exprParam.CurShield);
				expressionParser.AddConst("curMana", () => exprParam.CurMp);
				if (exprParam.Damage != null)
				{
					expressionParser.AddFunc("toDamage", (float[] p) => ToDamage(p[0], exprParam.Damage()));
				}
				if (exprParam.FuncCellStateStack != null)
				{
					expressionParser.AddFunc("cellStateAdd", (float[] p) => exprParam.FuncCellStateStack((int)p[0]));
				}
				if (exprParam.Damage != null)
				{
					expressionParser.AddConst("Damage", exprParam.Damage);
				}
				if (exprParam.Energy != null)
				{
					expressionParser.AddConst("Energy", exprParam.Energy);
				}
				if (exprParam.Heal != null)
				{
					expressionParser.AddConst("Heal", exprParam.Heal);
				}
				if (exprParam.Shield != null)
				{
					expressionParser.AddConst("Shield", exprParam.Shield);
				}
				if (exprParam.CardsNowNum != null)
				{
					expressionParser.AddConst("cardsNowNum", exprParam.CardsNowNum);
				}
				if (exprParam.DeadAtkCellsNum != null)
				{
					expressionParser.AddConst("deadAtkCellsNum", exprParam.DeadAtkCellsNum);
				}
				if (exprParam.DeadAllCellsNum != null)
				{
					expressionParser.AddConst("deadAllCellsNum", exprParam.DeadAllCellsNum);
				}
				Expression expression2 = expressionParser.EvaluateExpression(aExpression);
				BindingParameters(expression2, exprParam);
				showVal = RoundingRule(expression2, expressionParser, exprParam);
				return true;
			}
			catch (Exception ex)
			{
				// PORT?: second arg is the exception's vtable slot 7 (klass+0x198), read as get_StackTrace.
				Debug.LogWarningFormat("解析出错:{0},{1}", aExpression, ex.StackTrace);
				return false;
			}
		}

		public static string RunParameterExpr(string exprStr, ExpressionParam exprParam)
		{
			int showVal = 0;
			int expVal = 0;
			if (string.IsNullOrEmpty(exprStr))
			{
				return "";
			}
			showVal = 0;
			expVal = 0;
			if (!RunParameterExpNum(exprStr, exprParam, ref showVal, ref expVal))
			{
				return "";
			}
			if (showVal > expVal)
			{
				return string.Format("<color={0}>{1}</color>", Constant.COLOR_GREEN_16, showVal);
			}
			if (showVal < expVal)
			{
				return string.Format("<color={0}>{1}</color>", Constant.COLOR_RED_16, showVal);
			}
			return expVal.ToString();
		}

		// Revival: 45 * 1.2 is 54.000004 in floats; without this the card showed 55 where the hit did 54.
		private const float Noise = 0.0001f;

		private static float ToDamage(float value, float bonus)
		{
			return Mathf.Max(1, Mathf.CeilToInt(value * bonus - Noise));
		}

		private static int RoundingRule(Expression expression, ExpressionParser parser, ExpressionParam exprParam)
		{
			float num = 1f;
			Func<float> func = null;
			if (parser.ContainsConst("Damage") && exprParam.Damage != null)
			{
				func = exprParam.Damage;
			}
			else if (parser.ContainsConst("Energy") && exprParam.Energy != null)
			{
				func = exprParam.Energy;
			}
			else if (parser.ContainsConst("Heal") && exprParam.Heal != null)
			{
				func = exprParam.Heal;
			}
			else if (parser.ContainsConst("Shield") && exprParam.Shield != null)
			{
				func = exprParam.Shield;
			}
			if (func != null)
			{
				num = func();
			}
			float value = expression.Value;
			if (num >= 1f)
			{
				return Mathf.CeilToInt(value - Noise);
			}
			return Mathf.FloorToInt(value + Noise);
		}

		private static void BindingParameters(Expression expr, ExpressionParam expParam)
		{
			Cfg_PlayerLevel_JsonData value = null;
			Dictionary<int, Cfg_PlayerLevel_JsonData> dataInFile = (Singleton<CfgMgr>.Ref().GetFile("Cfg_PlayerLevel_Json.json") as Cfg_PlayerLevel_JsonReader).DataInFile;
			dataInFile.TryGetValue(expParam.PlayerLv, out value);
			int playerStdAtk = (value != null) ? value.playerStdAtk : 0;
			CfgFileBase file = Singleton<CfgMgr>.Ref().GetFile("Cfg_EquipLvUp_Json.json");
			Cfg_EquipLvUp_JsonData equipLvUpCfg = (file as Cfg_EquipLvUp_JsonReader).GetEquipLvUpCfg(expParam.CfgSkillDefine.skill_id, expParam.EquipLv);
			int equipStdAtk = (equipLvUpCfg != null) ? equipLvUpCfg.equipStdAtk : 0;
			Dictionary<string, int> dictionary = new Dictionary<string, int>();
			dictionary.Add("attacker.curAtk", expParam.CurAtk);
			dictionary.Add("curHp", expParam.CurHp);
			dictionary.Add("maxHp", expParam.MaxHp);
			dictionary.Add("myTeam.avgInitAtk", expParam.MyAvgInitAtk);
			dictionary.Add("otherTeam.avgInitAtk", expParam.OtherAvgInitAtk);
			dictionary.Add("playerLv", expParam.PlayerLv);
			dictionary.Add("playerStdAtk", playerStdAtk);
			dictionary.Add("equipStdAtk", equipStdAtk);
			dictionary.Add("curMp", expParam.CurMp);
			dictionary.Add("maxMp", expParam.MaxMp);
			Dictionary<string, string> dictionary2 = new Dictionary<string, string>();
			dictionary2.Add("A", expParam.CfgSkillDefine.A);
			dictionary2.Add("B", expParam.CfgSkillDefine.B);
			dictionary2.Add("C", expParam.CfgSkillDefine.C);
			dictionary2.Add("D", expParam.CfgSkillDefine.D);
			foreach (KeyValuePair<string, int> item in dictionary)
			{
				if (expr.Parameters.ContainsKey(item.Key))
				{
					expr.Parameters[item.Key].Value = item.Value;
				}
			}
			foreach (KeyValuePair<string, string> item2 in dictionary2)
			{
				if (expr.Parameters.ContainsKey(item2.Key))
				{
					float result = 1f;
					float.TryParse(item2.Value, out result);
					expr.Parameters[item2.Key].Value = result;
				}
			}
		}
	}
}
