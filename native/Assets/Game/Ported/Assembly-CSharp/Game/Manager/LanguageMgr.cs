// Ported from the 2.1 arm64 IL2CPP code (Game.Manager.LanguageMgr incl. .cctor and the GetLanguage/GetVocalLanguage
// closures). All ported. REVIVAL: English voices next to Japanese (docs/PORT.md "Voice languages").
using System;
using System.Collections.Generic;
using Game.Config;
using Game.UI.UIMgr;
using Tools;
using UnityEngine;

namespace Game.Manager
{
	public class LanguageMgr
	{
		[Serializable]
		public enum LanguageType
		{
			Common = 0,
			UI = 1,
			Voice = 2,
			ErrorCode = 3
		}

		public static Dictionary<SystemLanguage, string> LanguageAudioMap = new Dictionary<SystemLanguage, string>
		{
			{ SystemLanguage.English, "EN" },
			{ SystemLanguage.Chinese, "CN" },
			{ SystemLanguage.ChineseTraditional, "CN" },
			{ SystemLanguage.ChineseSimplified, "CN" },
			{ SystemLanguage.Japanese, "JA" }
		};

		public static Dictionary<SystemLanguage, string> LanguageShortMap = new Dictionary<SystemLanguage, string>
		{
			{ SystemLanguage.English, "en" },
			{ SystemLanguage.Chinese, "zh" },
			{ SystemLanguage.ChineseTraditional, "zht" },
			{ SystemLanguage.ChineseSimplified, "zh" },
			{ SystemLanguage.Thai, "th" },
			{ SystemLanguage.Indonesian, "idn" },
			{ SystemLanguage.German, "de" },
			{ SystemLanguage.French, "fr" },
			{ SystemLanguage.Spanish, "es" },
			{ SystemLanguage.Russian, "ru" },
			{ SystemLanguage.Portuguese, "pt" },
			{ SystemLanguage.Italian, "it" },
			{ SystemLanguage.Vietnamese, "vi" },
			{ SystemLanguage.Japanese, "ja" }
		};

		// REVIVAL: Cfg_Language columns of the languages 2.1 did not have (content/lang/<column>.json). Which languages the player can
		// choose is Cfg_GlobalConfig supportLang, as in 2.1.
		public static readonly string[] MoreColumns = { "de", "fr", "es", "ru", "pt", "it", "idn", "vi" };

		/// <summary>REVIVAL: whether the text language separates words with spaces (2.1 asked "is it English").</summary>
		public static bool WordsHaveSpaces()
		{
			SystemLanguage language = Singleton<LanguageMgr>.Ref().GetLanguage();
			return language != SystemLanguage.Chinese && language != SystemLanguage.ChineseSimplified && language != SystemLanguage.ChineseTraditional && language != SystemLanguage.Japanese;
		}

		/// <summary>REVIVAL: a leaderboard's date box. The server sends "2026-11/" and "-All time" (split at '-'), written for the English
		/// text "{1}{0}".</summary>
		public static string MonthLabel(string year, string month)
		{
			// REVIVAL 2026-12-09: English no longer goes through UI_Lobby_PVPNew_14: once that text became "{1}/{0}" the entries
			// showed "12//2026" and "All time/". "-All time" (empty year) shows its own text in English.
			LanguageMgr mgr = Singleton<LanguageMgr>.Ref();
			month = month.TrimEnd('/');
			if (string.IsNullOrEmpty(year))
			{
				return mgr.GetLanguage() == SystemLanguage.English ? month : Language("team_total");
			}
			return WordsHaveSpaces() ? month + "/" + year : year + "/" + month;
		}

		public static List<SystemLanguage> SupportLanguages = new List<SystemLanguage>
		{
			SystemLanguage.English,
			SystemLanguage.Chinese,
			SystemLanguage.ChineseTraditional,
			SystemLanguage.ChineseSimplified,
			SystemLanguage.Thai,
			SystemLanguage.Indonesian,
			SystemLanguage.German,
			SystemLanguage.Japanese
		};

		private SystemLanguage _mDefaultLanguage;

		private SystemLanguage _mDefaultVocalLanguage;

		private SystemLanguage _mSystemLanguage;

		private SystemLanguage _mSystemVocalLanguage;

		private Cfg_Language_JsonReader _languageReader;

		private Cfg_LanguageVoice_JsonReader _languageVoiceReader;

		public List<string> SupportLangShot;

		public List<string> SupportLangName;

		public List<string> SupportVLangShot;

		public List<string> SupportVLangName;

		public void Init()
		{
			ParseSupportLang();
			ParseSupportVLang();
			SetDefaultLanguage();
			_mSystemLanguage = GetLanguage();
			_mSystemVocalLanguage = GetVocalLanguage();   // REVIVAL: read by GetLanguage(key); the original only sets it on a change
			LoadLanguageCfg();
		}

		public void LoadLanguageCfg()
		{
			_languageReader = Singleton<CfgMgr>.Ref().GetFile("Cfg_Language_Json.json") as Cfg_Language_JsonReader;
			_languageVoiceReader = Singleton<CfgMgr>.Ref().GetFile("Cfg_LanguageVoice_Json.json") as Cfg_LanguageVoice_JsonReader;
			LoadVoiceSubtitles();
		}

		// REVIVAL: the English recordings say other words than our translation of the Japanese lines. Their own subtitles
		// (content/lang/vlang_en.json) are Cfg_Language rows "<key>_vlang_en": key -> text, only for lines with a recording.
		private const string VoiceSubtitleSuffix = "_vlang_en";

		private Dictionary<string, string> _englishVoiceSubtitles;

		private void LoadVoiceSubtitles()
		{
			_englishVoiceSubtitles = new Dictionary<string, string>();
			if (_languageReader == null)
			{
				return;
			}
			foreach (KeyValuePair<string, Cfg_Language_JsonData> item in _languageReader.DataInFile)
			{
				if (item.Key.EndsWith(VoiceSubtitleSuffix, StringComparison.Ordinal))
				{
					_englishVoiceSubtitles[item.Key.Substring(0, item.Key.Length - VoiceSubtitleSuffix.Length)] = item.Value.en;
				}
			}
		}

		private string GetSupportLangStr()
		{
			// REVIVAL: the port's own list (content/cfg_patches), so that code without the new languages never offers them.
			return (LoadConfigMgr.GetGlobalConfig("supportLangPort") ?? LoadConfigMgr.GetGlobalConfig("supportLang")).value;
		}

		private string GetSupportVLangStr()
		{
			// REVIVAL: the port's own list (content/cfg_patches); 2.1's supportVLang only has Japanese.
			return (LoadConfigMgr.GetGlobalConfig("supportVLangPort") ?? LoadConfigMgr.GetGlobalConfig("supportVLang")).value;
		}

		// Format: "<name>,<short>|<name>,<short>|..."
		private void ParseSupportLang()
		{
			string[] array = GetSupportLangStr().Split('|');
			if (SupportLangName == null)
			{
				SupportLangName = new List<string>(array.Length);
			}
			if (SupportLangShot == null)
			{
				SupportLangShot = new List<string>(array.Length);
			}
			SupportLangName.Clear();
			SupportLangShot.Clear();
			for (int i = 0; i < array.Length; i++)
			{
				string text = array[i];
				if (!string.IsNullOrEmpty(text))
				{
					string[] array2 = text.Split(',');
					SupportLangName.Add(array2[0]);
					SupportLangShot.Add(array2[1]);
				}
			}
		}

		private void ParseSupportVLang()
		{
			string[] array = GetSupportVLangStr().Split('|');
			if (SupportVLangName == null)
			{
				SupportVLangName = new List<string>(array.Length);
			}
			if (SupportVLangShot == null)
			{
				SupportVLangShot = new List<string>(array.Length);
			}
			SupportVLangName.Clear();
			SupportVLangShot.Clear();
			for (int i = 0; i < array.Length; i++)
			{
				string text = array[i];
				if (!string.IsNullOrEmpty(text))
				{
					string[] array2 = text.Split(',');
					SupportVLangName.Add(array2[0]);
					SupportVLangShot.Add(array2[1]);
				}
			}
		}

		public string GetLanguageAudioShort(SystemLanguage lang)
		{
			string value = null;
			if (LanguageAudioMap.TryGetValue(lang, out value))
			{
				return value;
			}
			return lang.ToString();
		}

		public string GetLanguageShort(SystemLanguage lang)
		{
			string value = null;
			if (LanguageShortMap.TryGetValue(lang, out value))
			{
				return value;
			}
			return lang.ToString();
		}

		public SystemLanguage GetLanguageByShort(string langShort)
		{
			foreach (KeyValuePair<SystemLanguage, string> item in LanguageShortMap)
			{
				if (item.Value == langShort)
				{
					return item.Key;
				}
			}
			return SystemLanguage.English;
		}

		public void SetDefaultLanguage(SystemLanguage lang)
		{
			_mDefaultLanguage = lang;
		}

		public void SetDefaultVocalLanguage(SystemLanguage lang)
		{
			if (lang == SystemLanguage.Chinese || lang == SystemLanguage.ChineseSimplified || lang == SystemLanguage.ChineseTraditional)
			{
				lang = SupportLanguages[1];
			}
			_mDefaultVocalLanguage = lang;
		}

		public void SetDefaultLanguage()
		{
			SystemLanguage systemLanguage = Application.systemLanguage;
			string languageShort = GetLanguageShort(systemLanguage);
			_mDefaultLanguage = (SupportLangShot.Contains(languageShort) ? systemLanguage : GetLanguageByShort(SupportLangShot[0]));
			// REVIVAL: the voices start in the first language offered (Japanese: complete, and what everyone had). The
			// original starts in the device's language if offered, which would switch every English device to English.
			SetDefaultVocalLanguage(GetLanguageByShort(SupportVLangShot[0]));
		}

		public void SetLanguage(string lang)
		{
			PlayerPrefs.SetString("Language", lang);
			PlayerPrefs.Save();
			_mSystemLanguage = GetLanguage();
			SceneType sceneType = GameSceneManager.Instance.CurSceneType();
			if (sceneType == SceneType.LoginScene || sceneType == SceneType.HomeScene)
			{
				LayerManager.RefreshAllLayer();
			}
		}

		public SystemLanguage GetLanguage()
		{
			SystemLanguage systemLanguage = (SystemLanguage)Enum.Parse(typeof(SystemLanguage), PlayerPrefs.GetString("Language", _mDefaultLanguage.ToString()), true);
			string langShort = GetLanguageShort(systemLanguage);
			if (SupportLangShot.Exists((string s) => s == langShort))
			{
				return systemLanguage;
			}
			return GetLanguageByShort(SupportLangShot[0]);
		}

		public void SetVocalLanguage(string lang)
		{
			PlayerPrefs.SetString("VocalLanguage", lang);
			PlayerPrefs.Save();
			_mSystemVocalLanguage = GetVocalLanguage();
		}

		public SystemLanguage GetVocalLanguage()
		{
			SystemLanguage systemLanguage = (SystemLanguage)Enum.Parse(typeof(SystemLanguage), PlayerPrefs.GetString("VocalLanguage", _mDefaultVocalLanguage.ToString()), true);
			string langShort = GetLanguageShort(systemLanguage);
			if (SupportVLangShot.Exists((string s) => s == langShort))
			{
				return systemLanguage;
			}
			return GetLanguageByShort(SupportVLangShot[0]);
		}

		public string GetLanguageSuffix()
		{
			SystemLanguage language = GetLanguage();
			if (language.Equals(SystemLanguage.Chinese) || SystemLanguage.ChineseSimplified.Equals(language))
			{
				return "";
			}
			return GetLanguageShort(language);
		}

		public static string GetFieldNameByLang(string field)
		{
			LanguageMgr languageMgr = Singleton<LanguageMgr>.Ref();
			return field + "_lang_" + languageMgr.GetLanguageShort(languageMgr.GetLanguage());
		}

		public static string GetFieldNameByVocalLang(string field)
		{
			LanguageMgr languageMgr = Singleton<LanguageMgr>.Ref();
			return field + "_vlang_" + languageMgr.GetLanguageShort(languageMgr.GetVocalLanguage());
		}

		// Uses the vocal language, as in the original.
		public static string GetFieldNameByShort(string field)
		{
			LanguageMgr languageMgr = Singleton<LanguageMgr>.Ref();
			return field + languageMgr.GetLanguageShort(languageMgr.GetVocalLanguage());
		}

		public static string Language(string key, LanguageType languageType = LanguageType.Common)
		{
			return Singleton<LanguageMgr>.Ref().LanguageBase(key, languageType);
		}

		public static string LanguageUI(string key)
		{
			return Language(key, LanguageType.UI);
		}

		public static string LanguageVoice(string key)
		{
			return Language(key, LanguageType.Voice);
		}

		public static string LanguageErrorCode(int key)
		{
			return Language(key.ToString(), LanguageType.ErrorCode);
		}

		private string LanguageBase(string key, LanguageType languageType = LanguageType.Common)
		{
			switch (languageType)
			{
			case LanguageType.Common:
			case LanguageType.UI:
			case LanguageType.ErrorCode:
				return GetLanguage(key);
			case LanguageType.Voice:
				return GetLanguageVoice(key);
			default:
				return "";
			}
		}

		// Column by _mSystemLanguage (set in Init/SetLanguage): zht, en, ja, else zh. Unknown key -> "".
		private string GetLanguage(string key)
		{
			if (_languageReader == null)
			{
				return null;
			}
			string result = "";
			Cfg_Language_JsonData value = null;
			if (_languageReader.DataInFile.TryGetValue(key, out value))
			{
				if (SystemLanguage.ChineseTraditional.Equals(_mSystemLanguage))
				{
					result = value.zht;
				}
				else if (SystemLanguage.English.Equals(_mSystemLanguage))
				{
					result = value.en;
					// REVIVAL: English game + English voices: what the recording says
					if (_mSystemVocalLanguage == SystemLanguage.English && _englishVoiceSubtitles.TryGetValue(key, out string subtitle))
					{
						result = subtitle;
					}
				}
				else if (SystemLanguage.Chinese.Equals(_mSystemLanguage) || SystemLanguage.ChineseSimplified.Equals(_mSystemLanguage))
				{
					result = value.zh;
				}
				else
				{
					// REVIVAL: Japanese and the languages 2.1 did not have: English where there is no text. Pictures (rows that hold an
					// asset path) too, unless there is one made for the language (..._de.png): many rows name the Chinese picture.
					result = value.en;
					string langShort = GetLanguageShort(_mSystemLanguage);
					int column = Array.IndexOf(MoreColumns, langShort);
					string text = SystemLanguage.Japanese.Equals(_mSystemLanguage) ? value.ja : (column >= 0 && value.more != null ? value.more[column] : null);
					bool picture = !string.IsNullOrEmpty(result) && result.StartsWith("Assets/", StringComparison.Ordinal);
					if (!string.IsNullOrEmpty(text) && (!picture || (text.EndsWith("_" + langShort + ".png", StringComparison.Ordinal) && AssetBundleManager.RevivalInContent(text))))
					{
						result = text;
					}
				}
			}
			return result;
		}

		private string GetLanguageVoice(string key)
		{
			if (_languageVoiceReader == null)
			{
				return null;
			}
			string result = "";
			string languageAudioShort = GetLanguageAudioShort(GetVocalLanguage());
			Cfg_LanguageVoice_JsonData value = null;
			if (_languageVoiceReader.DataInFile.TryGetValue(key, out value))
			{
				result = value.voice_path;
				if (result != null && result.Contains("{0}"))
				{
					// REVIVAL: English has recordings for only part of the lines; the others play in the first language
					// (Japanese). The original has every line in every language it offers.
					string path = result.Replace("{0}", languageAudioShort);
					string first = GetLanguageAudioShort(GetLanguageByShort(SupportVLangShot[0]));
					if (languageAudioShort != first && !AssetBundleManager.RevivalInContent(path))
					{
						path = result.Replace("{0}", first);
					}
					result = path;
				}
			}
			return result;
		}
	}
}
