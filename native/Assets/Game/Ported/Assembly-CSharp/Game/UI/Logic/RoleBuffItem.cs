// Ported from the 2.1 arm64 build (Game.UI.Logic.RoleBuffItem). All methods ported.
using Game.Config;
using Game.Manager;
using Tools;
using UnityEngine;
using UnityEngine.UI;

namespace Game.UI.Logic
{
	public class RoleBuffItem : RecycleAsset
	{
		public RectTransform RootRectTransform;

		public Image BuffFrame;

		public Image BuffIcon;

		public Text TextStacknum;

		public Text TextBuffName;

		public Text TextBuff;

		public float BuffItemHeight;

		public void FillUI(int stacknum, int duration, int buffCfgID, float value, string showValue, int atk)
		{
			Cfg_SkillState_JsonData cfg = GetCfg(buffCfgID);
			if (cfg != null)
			{
				Sprite sprite = AssetBundleManager.Instance.LoadAsset<Sprite>(cfg.icon);
				if (sprite != null)
				{
					BuffIcon.sprite = sprite;
				}
				BuffFrame.gameObject.SetActive(cfg.remove == 0);
				string text = string.Format(cfg.desc, (int)value, stacknum, atk);   // REVIVAL: {2} is the hero's Attack (White Tiger)
				if (cfg.IsEventRule)
				{
					// Revival: some of these names are longer than the line and ran into the text below.
					TextBuffName.resizeTextMaxSize = TextBuffName.fontSize;
					TextBuffName.resizeTextMinSize = 10;
					TextBuffName.resizeTextForBestFit = true;
					TextBuffName.verticalOverflow = VerticalWrapMode.Truncate;
					text = Cfg_SkillState_JsonData.EventRuleText(text);
				}
				TextBuffName.text = cfg.name;
				TextBuff.text = text;
				RefreshBuff(cfg, stacknum, duration, showValue);
				RefreshSize();
			}
		}

		public void RefreshSize()
		{
			BuffItemHeight = TextBuff.preferredHeight * TextBuff.transform.localScale.y + 30f;
			RootRectTransform.sizeDelta = new Vector2(RootRectTransform.sizeDelta.x, BuffItemHeight);
		}

		public void RefreshBuff(Cfg_SkillState_JsonData cfg, int num, int duration, string showValue)
		{
			if (string.IsNullOrEmpty(showValue))
			{
				int num2 = num;
				if (cfg != null && cfg.stack_effet == 1)
				{
					num2 = duration;
				}
				TextStacknum.gameObject.SetActive(num2 > 1);
				TextStacknum.text = num2.ToString();
			}
			else
			{
				TextStacknum.gameObject.SetActive(true);
				TextStacknum.text = showValue;
			}
		}

		private Cfg_SkillState_JsonData GetCfg(int buffCfgID)
		{
			Cfg_SkillState_JsonData value = null;
			(Singleton<CfgMgr>.Ref().GetFile("Cfg_SkillState_Json.json") as Cfg_SkillState_JsonReader).DataInFile.TryGetValue(buffCfgID, out value);
			return value;
		}
	}
}
