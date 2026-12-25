// Ported from the 2.1 arm64 build (Game.UI.Logic.UIHeroDetailVoiceView incl. <>c). All methods ported (incl. ctor field
// initializers).
using Tools;
using System.Collections.Generic;
using Game.Config;
using Game.Manager;
using Game.Model;
using Game.UI.UIMgr;
using SuperScrollView;
using UnityEngine.UI;

namespace Game.UI.Logic
{
	[UIViewPath("UI_Lobby_Hero_Voice_View")]
	public class UIHeroDetailVoiceView : UIView<UIHeroDetailVoiceView>
	{
		public LoopListView LoopListView;

		public Text CV;

		private const string UI_HERO_VOICE_ITEM = "UI_HeroVoice_Item";

		private const string VOICE_UNLOCK_CONDITION = "voiceUnlockStars";

		private CardModel.HeroCard _heroCard;

		private int _skinID;

		private UIHeroVoiceItem _curPlayingHeroVoiceItem;

		private List<UIHeroVoiceItem.HeroVoice> _voiceList = new List<UIHeroVoiceItem.HeroVoice>();

		private Dictionary<int, Cfg_Hero_JsonData> _heroDic;

		private Dictionary<int, Cfg_HeroSkin_JsonData> _heroSkinDic;

		private Dictionary<int, Cfg_BattleChat_JsonData> _battleChatDic;

		protected override void Awake()
		{
			base.Awake();
			Init();
		}

		public override void OnEnter(Bundle bundle)
		{
			base.OnEnter(bundle);
			_heroCard = (bundle != null) ? bundle.GetObject<CardModel.HeroCard>("BaseCardKey") : null;
			Reset();
			_skinID = GetCurSkinID();
			if (_skinID >= 1)
			{
				SetCV();
				int itemCount = CreateHeroVoiceList(_skinID);
				LoopListView.SetListItemCount(itemCount);
				LoopListView.RefreshAllShownItem();
			}
		}

		protected override void OnDestroy()
		{
			base.OnDestroy();
			_heroCard = null;
			_skinID = 0;
			_curPlayingHeroVoiceItem = null;
			if (_voiceList != null)
			{
				_voiceList.Clear();
				_voiceList = null;
			}
			_heroDic = null;
		}

		private void Init()
		{
			_heroDic = GetHeroDic();
			_heroSkinDic = GetHeroSkinDic();
			_battleChatDic = GetBattleChatDic();
			LoopListView.ClearSnapData();
			LoopListView.InitListView(0, OnGetItemByIndex);
		}

		private void Reset()
		{
			if (_curPlayingHeroVoiceItem != null)
			{
				AudioMgr.FadeVocal(true);
				OnVoicePlayEnd();
			}
		}

		private LoopListViewItem OnGetItemByIndex(LoopListView listView, int index)
		{
			if (_voiceList == null)
			{
				return null;
			}
			int count = _voiceList.Count;
			// PORT?: the arm64 compares Count < index (not <=), as written here.
			if (count < index || count < 1 || index < 0)
			{
				return null;
			}
			LoopListViewItem item = listView.NewListViewItem(UI_HERO_VOICE_ITEM);
			UIHeroVoiceItem heroVoiceItem = item.GetComponent<UIHeroVoiceItem>();
			if (heroVoiceItem != null)
			{
				heroVoiceItem.Init(_voiceList[index], _heroCard.id, _heroCard.active, _heroCard.maxStar, OnClickPlayEvent);
			}
			return item;
		}

		private void OnClickPlayEvent(UIHeroVoiceItem heroVoiceItem)
		{
			if (heroVoiceItem == null || !heroVoiceItem.IsUnlocked)
			{
				return;
			}
			if (_curPlayingHeroVoiceItem != null)
			{
				if (_curPlayingHeroVoiceItem.playing && _curPlayingHeroVoiceItem == heroVoiceItem)
				{
					return;
				}
				_curPlayingHeroVoiceItem.playing = false;
			}
			heroVoiceItem.playing = true;
			float length = AudioMgr.PlayLine(heroVoiceItem.VoicePath, heroVoiceItem.VoiceWords, OnVoicePlayEnd);
			_curPlayingHeroVoiceItem = heroVoiceItem;
			UITools.DispatchMessage("UIHeroDetailInfoLayer.PlayVoiceWordsEvent", true, heroVoiceItem.VoiceWords, length);
		}

		private void OnVoicePlayEnd()
		{
			if (_curPlayingHeroVoiceItem != null)
			{
				_curPlayingHeroVoiceItem.playing = false;
				_curPlayingHeroVoiceItem = null;
			}
			UITools.DispatchMessage("UIHeroDetailInfoLayer.PlayVoiceWordsEvent", false);
		}

		private int GetCurSkinID()
		{
			if (_heroCard == null || _heroCard.skins == null)
			{
				return 0;
			}
			SkinModel.Skin skin = _heroCard.skins.Find((SkinModel.Skin s) => s.id % s.cfg.heroId == 0);
			if (skin == null)
			{
				return 0;
			}
			return skin.id;
		}

		private void SetCV()
		{
			Cfg_Hero_JsonData value = null;
			if (_heroCard != null && _heroDic != null)
			{
				_heroDic.TryGetValue(_heroCard.id, out value);
				CV.text = (value != null) ? value.GetHeroCV() : string.Empty;
			}
		}

		private int CreateHeroVoiceList(int skinId)
		{
			_voiceList.Clear();
			Cfg_HeroSkin_JsonData value = null;
			if (!_heroSkinDic.TryGetValue(skinId, out value))
			{
				return 0;
			}
			string[] unlockStars = LoadConfigMgr.GetGlobalConfig(VOICE_UNLOCK_CONDITION).value.Split(';');
			for (int i = 1; i < 20; i++)
			{
				switch (i)
				{
				case 3:
				case 8:
				case 9:
				case 10:
					continue;
				}
				string voiceType = LanguageMgr.LanguageUI("UI_Lobby_AudioContent_Prefab_" + i.ToString());
				CardDetailModel.HeroVoices.GetVoice(value, (CardDetailModel.VoiceType)i, out string voiceWords, out string voicePath);
				int unlockStar = 0;
				int starIndex = i - 15;
				if (starIndex >= 0 && starIndex <= 4 && starIndex < unlockStars.Length)
				{
					int.TryParse(unlockStars[starIndex], out unlockStar);
				}
				_voiceList.Add(new UIHeroVoiceItem.HeroVoice(voiceType, voiceWords, voicePath, (CardDetailModel.VoiceType)i, unlockStar));
			}
			List<UIHeroVoiceItem.HeroVoice> chatVoices = new List<UIHeroVoiceItem.HeroVoice>();
			List<UIHeroVoiceItem.HeroVoice> dialogueVoices = new List<UIHeroVoiceItem.HeroVoice>();
			List<UIHeroVoiceItem.HeroVoice> otherVoices = new List<UIHeroVoiceItem.HeroVoice>();
			foreach (Cfg_BattleChat_JsonData battleChat in _battleChatDic.Values)
			{
				if (battleChat.isVisable == 0 || !Singleton<TimeTools>.Ref().IsEqualOrGreaterThan(battleChat.beginDate))
				{
					continue;
				}
				switch (battleChat.dialogueType)
				{
				case 2:
					if (battleChat.leftSkin == skinId && !string.IsNullOrEmpty(battleChat.voice1))
					{
						chatVoices.Add(new UIHeroVoiceItem.HeroVoice(LanguageMgr.LanguageUI("UI_Lobby_AudioContent_Prefab_8"), battleChat.content1, battleChat.voice1, (CardDetailModel.VoiceType)8));
					}
					break;
				case 1:
					if (battleChat.skinID1 == skinId && !string.IsNullOrEmpty(battleChat.voice1))
					{
						dialogueVoices.Add(new UIHeroVoiceItem.HeroVoice(string.Format(LanguageMgr.LanguageUI("UI_Lobby_AudioContent_Prefab_9"), GetHeroName(battleChat.skinID2)), battleChat.content1, battleChat.voice1, (CardDetailModel.VoiceType)9));
					}
					else if (battleChat.skinID2 == skinId && !string.IsNullOrEmpty(battleChat.voice2))
					{
						dialogueVoices.Add(new UIHeroVoiceItem.HeroVoice(string.Format(LanguageMgr.LanguageUI("UI_Lobby_AudioContent_Prefab_10"), GetHeroName(battleChat.skinID1)), battleChat.content2, battleChat.voice2, (CardDetailModel.VoiceType)10));
					}
					break;
				}
			}
			_voiceList.AddRange(chatVoices);
			_voiceList.AddRange(dialogueVoices);
			_voiceList.AddRange(otherVoices);
			_voiceList.Sort((UIHeroVoiceItem.HeroVoice a, UIHeroVoiceItem.HeroVoice b) => a.type.CompareTo(b.type));
			return _voiceList.Count;
		}

		private string GetHeroName(int skinId)
		{
			int heroId = GetHeroId(skinId);
			Cfg_Hero_JsonData value = null;
			if (heroId > 0 && _heroDic != null && _heroDic.TryGetValue(heroId, out value))
			{
				return value.hero_name;
			}
			return string.Empty;
		}

		private int GetHeroId(int skinId)
		{
			Cfg_HeroSkin_JsonData value = null;
			if (_heroSkinDic == null)
			{
				return 0;
			}
			if (_heroSkinDic.TryGetValue(skinId, out value))
			{
				return value.heroId;
			}
			return 0;
		}

		private static Dictionary<int, Cfg_Hero_JsonData> GetHeroDic()
		{
			return (Singleton<CfgMgr>.Ref().GetFile("Cfg_Hero_Json.json") as Cfg_Hero_JsonReader).DataInFile;
		}

		private static Dictionary<int, Cfg_HeroSkin_JsonData> GetHeroSkinDic()
		{
			return (Singleton<CfgMgr>.Ref().GetFile("Cfg_HeroSkin_Json.json") as Cfg_HeroSkin_JsonReader).DataInFile;
		}

		private static Dictionary<int, Cfg_BattleChat_JsonData> GetBattleChatDic()
		{
			return (Singleton<CfgMgr>.Ref().GetFile("Cfg_BattleChat_Json.json") as Cfg_BattleChat_JsonReader).DataInFile;
		}

		[EventMethod("UIHeroDetailInfoLayer.SyncPlayVoiceEvent")]
		private void OnSyncPlayVoiceEvent(params object[] param)
		{
			if (_curPlayingHeroVoiceItem != null && _curPlayingHeroVoiceItem.playing)
			{
				_curPlayingHeroVoiceItem.playing = false;
			}
		}
	}
}
