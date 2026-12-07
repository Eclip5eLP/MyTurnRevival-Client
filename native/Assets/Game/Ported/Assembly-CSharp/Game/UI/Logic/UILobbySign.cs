// Ported from the 2.1 arm64 build (Game.UI.Logic.UILobbySign). All methods ported.
using System.Collections.Generic;
using Game.Config;
using Game.Manager;
using Game.Manager.RedMgr;
using Tools;
using Game.Model;
using Game.UI.UIMgr;
using Protocol;
using UnityEngine;
using UnityEngine.UI;

namespace Game.UI.Logic
{
	[UIViewPath("UIActive_Sign_Prefab")]
	public class UILobbySign : UIView<UILobbySign>
	{
		public Image ImgTitle;

		public Image ImgBtnBg;

		public Text TxtBtn;

		public UISignItem[] signItem;

		public RectTransform RedPoint;

		public CommonHeroVoice CommonHero;

		private const string NORMAL_SIGNBTN_PATH = "Activity_SIGN_btn";

		private const string NONE_SIGNBTN_PATH = "Activity_SIGN_btn1";

		private ActiveTaskModel.SignStats _signstats;

		protected ActivityModel.ActivityItem _activityItem;

		public override void OnEnter(Bundle bundle)
		{
			base.OnEnter(bundle);
			if (bundle != null)
			{
				_activityItem = bundle.GetObject<ActivityModel.ActivityItem>("activityItem");
			}
			OnRefreshUI();
			SetHeroVoice();
		}

		protected override void OnDestroy()
		{
			base.OnDestroy();
			_signstats = null;
		}

		public override void OnLeave()
		{
			base.OnLeave();
			_signstats = null;
			if (CommonHero != null)
			{
				CommonHero.StopVoice();
			}
		}

		private void OnInitUI()
		{
			OnRefreshUI();
			SetHeroVoice();
		}

		private void OnRefreshUI()
		{
			SetTitleBg();
			SetHint();
			SetSevenDayData();
			SetEnableBtn();
		}

		private void SetTitleBg()
		{
			Cfg_SignInReward_JsonData value = null;
			_signstats = _activityItem.signStats;
			if (_signstats == null)
			{
				return;
			}
			Dictionary<int, Cfg_SignInReward_JsonData> dataInFile = (Singleton<CfgMgr>.Ref().GetFile("Cfg_SignInReward_Json.json") as Cfg_SignInReward_JsonReader).DataInFile;
			if (dataInFile.TryGetValue(_signstats.signId, out value))
			{
				ImgTitle.sprite = AssetBundleManager.Instance.LoadAsset<Sprite>(value.title);
				ImgTitle.SetNativeSize();
			}
		}

		// Revival: the repeating Daily Check-in (section 3) has its own hint line; the title picture is week 2's.
		private void SetHint()
		{
			if (_activityItem.signStats == null || (int)_activityItem.signStats.section < 3)
			{
				return;
			}
			foreach (LanguageTextTools tip in GetComponentsInChildren<LanguageTextTools>(true))
			{
				if (tip.key == "UI_Sign_Tips06")
				{
					tip.key = "UI_Sign_Tips06_Daily";
					tip.GetComponent<Text>().text = LanguageMgr.LanguageUI(tip.key);
				}
			}
		}

		private void SetSevenDayData()
		{
			_signstats = _activityItem.signStats;
			if (_signstats == null)
			{
				return;
			}
			int num = 7 * (Mathf.Max(1, (int)_signstats.section) - 1);   // Revival: 2.1 knew two weeks, the third is the Daily Check-in
			for (int i = 0; i < 7; i++)
			{
				ActiveTaskModel.SignStats signStats = new ActiveTaskModel.SignStats();
				int num2 = num + i;
				if (num2 >= _signstats.signId)
				{
					signStats.signStats = 0;
				}
				else if (num2 + 1 >= _signstats.signId)
				{
					signStats.signStats = _signstats.signStats;
				}
				else
				{
					signStats.signStats = 2;
				}
				signStats.signId = num2 + 1;
				signStats.activityId = _activityItem.id;
				signItem[i].signStats = signStats;
			}
		}

		private void SetEnableBtn()
		{
			Color color = default(Color);
			_signstats = _activityItem.signStats;
			if (_signstats == null)
			{
				return;
			}
			bool flag = _signstats.signStats == 1;
			string htmlString = flag ? "#ffeed4" : "#cdcdcd";
			string resourceCode = LoadConfigMgr.GetResourceCode(flag ? "Activity_SIGN_btn" : "Activity_SIGN_btn1");
			ColorUtility.TryParseHtmlString(htmlString, out color);
			ImgBtnBg.sprite = AssetBundleManager.Instance.LoadAsset<Sprite>(resourceCode);
			TxtBtn.color = color;
		}

		private void SetHeroVoice()
		{
			if (_activityItem != null && _activityItem.eventCfg != null)
			{
				CommonHero.HeroIcon = _activityItem.eventCfg.roleImage;
				CommonHero.LayerType = _activityItem.eventCfg.triggerVoice;
				CommonHero.PlayHeroVoice(GetHeroVoiceCondition());
			}
		}

		private void PlayerHeroVoice(VoiceModel.ConditionType condition)
		{
			if (CommonHero != null)
			{
				CommonHero.PlayHeroVoice(condition);
			}
		}

		private VoiceModel.ConditionType GetHeroVoiceCondition()
		{
			_signstats = _activityItem.signStats;
			if (_signstats == null)
			{
				return VoiceModel.ConditionType.Condtn_1002;
			}
			return (_signstats.signStats == 1) ? VoiceModel.ConditionType.Condtn_1002 : VoiceModel.ConditionType.Condtn_1003;
		}

		public void OnClickAward()
		{
			if (_signstats != null && _signstats.signId - 1 <= signItem.Length && signItem[_signstats.signId - 1].signStats != null && signItem[_signstats.signId - 1].signStats.signStats != 2)
			{
				signItem[_signstats.signId - 1].OnClickAward();
			}
		}

		[EventMethod("ActiveTaskController.OnRefreshSignData")]
		private void OnRefreshEvent(params object[] param)
		{
			OnRefreshUI();
			PlayerHeroVoice(VoiceModel.ConditionType.Condtn_3001);
		}

		private void RefreshSignRedPoint()
		{
			Singleton<RedPointController>.Ref().CreateRedPoint(RedPoint, RedPointType.Img, (_signstats.signStats == 1) ? 1 : 0, null);
		}
	}
}
