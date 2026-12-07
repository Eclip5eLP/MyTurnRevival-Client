// Ported: all. Nothing left PORT?.
using Game.Manager;
using UnityEngine;
using UnityEngine.UI;

namespace Tools
{
	public class AutoChangeTextFontByLang : MonoBehaviour
	{
		private const string _defaultBolbFont = "UI_Common_Font_Bold_SC";

		private const string _defaultMediumFont = "UI_Common_Font_Medium_SC";

		private const string _japanBolbFont = "UI_Common_Font_Bold_SC_JA";

		private const string _japanCardFont = "UI_Common_Font_Bold_CardText_JA";

		private const string _japanCardFontPath = "UI_Common_Font_Bold_CardText_JA";

		private const string _japanBolbFontPath = "UI_Common_Font_Bold_SC_JA";

		private static Font _fontJa;

		private static Font _fontCardJa;

		private void Start()
		{
			ChangeFont();
		}

		private void ChangeFont()
		{
			if (Singleton<LanguageMgr>.Ref().GetLanguage() != SystemLanguage.Japanese)
			{
				return;
			}
			Text[] componentsInChildren = base.gameObject.GetComponentsInChildren<Text>(true);
			for (int i = 0; i < componentsInChildren.Length; i++)
			{
				Text text = componentsInChildren[i];
				Font font;
				if (text.GetComponent<ChangeTextFont>() != null)
				{
					font = LoadFont(_fontCardJa, "UI_Common_Font_Bold_CardText_JA");
				}
				else
				{
					string name = text.font.name;
					if (!"UI_Common_Font_Bold_SC".Equals(name) && !"UI_Common_Font_Medium_SC".Equals(name))
					{
						continue;
					}
					font = LoadFont(_fontJa, "UI_Common_Font_Bold_SC_JA");
				}
				// REVIVAL: the Japanese fonts are in no build; the normal one has kana and kanji too.
				if (font != null)
				{
					text.font = font;
				}
			}
		}

		private Font LoadFont(Font font, string path)
		{
			// The original does not store the loaded font back into _fontJa/_fontCardJa (they stay null).
			if (font == null)
			{
				font = AssetBundleManager.Instance.LoadAsset<Font>(LoadConfigMgr.GetResourceCode(path), AssetBundleModel.LoadType.None);
			}
			return font;
		}
	}
}
