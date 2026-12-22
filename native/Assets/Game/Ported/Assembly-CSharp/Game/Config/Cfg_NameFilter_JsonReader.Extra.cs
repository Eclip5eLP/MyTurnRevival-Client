// Members of Cfg_NameFilter_JsonReader outside the generated config pattern.
// Revival: matching rewritten for the new word list (content: tools/word_filter.py). The original looked for every entry anywhere
// ("gm" blocked "judgment") and starred only what was typed in lower case.
using System.Text;
using Game.Manager;
using Tools;

namespace Game.Config
{
	public partial class Cfg_NameFilter_JsonReader
	{
		public bool CheckName(string Name)
		{
			return !Mask(new StringBuilder(Name), '*');
		}

		public static bool Replace(string src, out string dest, char newChar = '*')
		{
			dest = src;
			if (string.IsNullOrEmpty(src))
			{
				return false;
			}
			StringBuilder text = new StringBuilder(src);
			bool result = (Singleton<CfgMgr>.Ref().GetFile("Cfg_NameFilter_Json.json") as Cfg_NameFilter_JsonReader).Mask(text, newChar);
			dest = text.ToString();
			return result;
		}

		// Covers every listed word in the text; true when there was one. A Latin entry is a whole word, '*' at an end of it lets
		// the word go on there. Other scripts have no spaces between words: found anywhere.
		private bool Mask(StringBuilder text, char cover)
		{
			string low = text.ToString().ToLowerInvariant();
			bool found = false;
			foreach (Cfg_NameFilter_JsonData value in mDataInFile.Values)
			{
				string word = value.filter.Trim('*');
				if (word.Length == 0)
				{
					continue;
				}
				bool openStart = value.filter[0] == '*' || !IsLatin(word[0]);
				bool openEnd = value.filter[value.filter.Length - 1] == '*' || !IsLatin(word[word.Length - 1]);
				for (int i = low.IndexOf(word, System.StringComparison.Ordinal); i >= 0; i = low.IndexOf(word, i + 1, System.StringComparison.Ordinal))
				{
					int end = i + word.Length;
					if ((!openStart && i > 0 && IsLatin(low[i - 1])) || (!openEnd && end < low.Length && IsLatin(low[end])))
					{
						continue;
					}
					for (int j = i; j < end; j++)
					{
						text[j] = cover;
					}
					found = true;
				}
			}
			return found;
		}

		private static bool IsLatin(char c)
		{
			return c < 0x250 && char.IsLetter(c);
		}
	}
}
