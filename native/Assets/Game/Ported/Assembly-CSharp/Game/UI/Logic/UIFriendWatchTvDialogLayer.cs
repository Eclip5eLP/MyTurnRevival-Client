// Ported from the 2.1 arm64 build (Game.UI.Logic.UIFriendWatchTvDialogLayer incl. <OnClickWatchTv>b__48_0 as a
// lambda). All methods ported (incl. ctor field initializers; [Header] strings read from the .so).
// SetMatchType follows the original jump table (BattleType 1..17; PVE, PVPTutorial, Trial and anything else show no
// match type, only the time).
using Tools;
using Game.Controller;
using Game.Manager;
using Game.Model;
using Game.Model.PVP;
using Game.UI.UIMgr;
using Google.Protobuf.Collections;
using Protocol;
using UnityEngine;
using UnityEngine.UI;

namespace Game.UI.Logic
{
	public class UIFriendWatchTvDialogLayer : BaseDialogLayer
	{
		public const string FightingInfoKey = "FightingInfo";

		public const string OnlookerUserIdKey = "OnlookerUserId";

		public Color VictoryColor = Color.yellow;

		public Color DefeatColor = Color.red;

		public Text TeamATextName;

		public Text TeamATextFlag;

		public Transform TeamAHead;

		public Transform[] TeamAItems;

		public Transform[] TeamAEquip;

		public Transform[] TeamAHeros;

		public Text TeamBTextName;

		public Text TeamBTextFlag;

		public Transform TeamBHead;

		public Transform[] TeamBItems;

		public Transform[] TeamBEquip;

		public Transform[] TeamBHeros;

		public GameObject TeamAImageBg;

		public GameObject TeamBImageBg;

		public Text TextInfo;

		[Header("分享")]
		public GameObject ShareButtonObj;

		public GameObject ShareOptionsObj;

		[Header("PlayerName")]
		public Transform APlayerNameRoot;

		public Transform BPlayerNameRoot;

		private MomentModel.FightingADuelModel fightingADuel;

		private int onlookerUserId;

		private ViewingAngle viewingAngle;

		private int userID;

		private float clickTVTime;

		private PlayerAvatar TeamAPlayerAvatar;

		private PlayerAvatar TeamBPlayerAvatar;

		private PlayerNameBase _aPlayerNameBase;

		private PlayerNameBase _bPlayerNameBase;

		public override void OnEnter(Intent intent)
		{
			base.OnEnter(intent);
			Bundle extras = intent.GetExtras();
			if (extras != null)
			{
				fightingADuel = extras.GetObject<MomentModel.FightingADuelModel>("FightingInfo");
				onlookerUserId = extras.GetInt("OnlookerUserId");
			}
			InitUI();
		}

		protected override void OnDestroy()
		{
			base.OnDestroy();
			OnReleasePlayerName();
		}

		public override void OnExit()
		{
			base.OnExit();
			DoRecycleAvatar();
			DoRecycleLineups();
		}

		private void InitUI()
		{
			if (fightingADuel != null)
			{
				InitViewingAngle();
				SetBattleResult(fightingADuel.Winner);
				SetMatchType(fightingADuel.BattleType);
				SetVSInfo();
				SetLineups();
				OnClickSelectTeamA();
			}
		}

		private void InitViewingAngle()
		{
			if (fightingADuel != null)
			{
				if (onlookerUserId == fightingADuel.PublisherId)
				{
					viewingAngle = ViewingAngle.Left;
				}
				else
				{
					viewingAngle = (onlookerUserId == fightingADuel.ReviewerId) ? ViewingAngle.Right : ViewingAngle.Left;
				}
			}
		}

		private void SetBattleResult(int winnerId)
		{
			int num = (viewingAngle == ViewingAngle.Right) ? fightingADuel.ReviewerId : fightingADuel.PublisherId;
			TeamATextFlag.text = LanguageMgr.LanguageUI((num == winnerId) ? "UI_ProfileLayer_Prefab_16" : "UI_ProfileLayer_Prefab_17");
			TeamATextFlag.color = (num == winnerId) ? VictoryColor : DefeatColor;
			TeamBTextFlag.text = LanguageMgr.LanguageUI((num == winnerId) ? "UI_ProfileLayer_Prefab_17" : "UI_ProfileLayer_Prefab_16");
			TeamBTextFlag.color = (num == winnerId) ? DefeatColor : VictoryColor;
		}

		private void SetMatchType(BattleType type)
		{
			string text = string.Empty;
			switch (type)
			{
			case BattleType.Training:
				text = LanguageMgr.LanguageUI("UI_BattleType_Info1");
				break;
			case BattleType.PVPFriend:
				text = string.Format(LanguageMgr.LanguageUI("common_vs_match_format"), LanguageMgr.LanguageUI("common_battleType_vs_standard"));
				break;
			case BattleType.Standard:
				text = LanguageMgr.LanguageUI("UI_BattleType_Info2");
				break;
			case BattleType.Peak:
				text = LanguageMgr.LanguageUI("UI_BattleType_Info3");
				break;
			case BattleType.Ranking:
				text = LanguageMgr.LanguageUI("UI_BattleType_Info4");
				break;
			case BattleType.PracticeTraninig:
				text = LanguageMgr.LanguageUI("UI_BattleType_Info6");
				break;
			case BattleType.UnlimitVs:
				text = string.Format(LanguageMgr.LanguageUI("common_vs_match_format"), LanguageMgr.LanguageUI("common_battleType_vs_standard_unlimited"));
				break;
			case BattleType.ArenaVs:
				text = string.Format(LanguageMgr.LanguageUI("common_vs_match_format"), LanguageMgr.LanguageUI("common_battleType_vs_arena"));
				break;
			case BattleType.Psw_FairVs:
				text = string.Format(LanguageMgr.LanguageUI("common_vs_match_format"), LanguageMgr.LanguageUI("common_battleType_psw_vs_fair"));
				break;
			case BattleType.Psw_UnlimitVs:
				text = string.Format(LanguageMgr.LanguageUI("common_vs_match_format"), LanguageMgr.LanguageUI("common_battleType_psw_vs_unlimited"));
				break;
			case BattleType.Psw_ArenaVs:
				text = string.Format(LanguageMgr.LanguageUI("common_vs_match_format"), LanguageMgr.LanguageUI("common_battleType_psw_vs_arena"));
				break;
			case BattleType.Activity_Battle:
				text = string.Format(LanguageMgr.LanguageUI("UI_CommonActivity_Tip11"));
				break;
			case BattleType.Arena2Vs:
				text = string.Format(LanguageMgr.LanguageUI("common_vs_match_format"), LanguageMgr.LanguageUI("common_battleType_vs_arena2"));
				break;
			case BattleType.Psw_Arena2Vs:
				text = string.Format(LanguageMgr.LanguageUI("common_vs_match_format"), LanguageMgr.LanguageUI("common_battleType_psw_vs_arena2"));
				break;
			}
			string text2 = TimeTools.ConvertToDateTime(fightingADuel.Time).ToString("HH:mm");
			TextInfo.text = text + " <color=#c47f41> <size=38>" + text2 + " </size></color>";
		}

		private void SetVSInfo()
		{
			if (fightingADuel == null)
			{
				return;
			}
			bool flag = viewingAngle == ViewingAngle.Right;
			int num = flag ? fightingADuel.ReviewerId : fightingADuel.PublisherId;
			int num2 = flag ? fightingADuel.PublisherId : fightingADuel.ReviewerId;
			string avatar = flag ? fightingADuel.ReviewerAvatar : fightingADuel.Avatar;
			string avatar2 = flag ? fightingADuel.Avatar : fightingADuel.ReviewerAvatar;
			string text = flag ? fightingADuel.ReviewerNickName : fightingADuel.NickName;
			string text2 = flag ? fightingADuel.NickName : fightingADuel.ReviewerNickName;
			TeamATextName.text = text;
			TeamBTextName.text = text2;
			OnReqProtoPlayerNameList(num, num2);
			int avatarID = 0;
			int avatarFrameID = 0;
			CollectingModel.ParseAvatar(avatar, ref avatarID, ref avatarFrameID);
			TeamAPlayerAvatar = UxShareManager.CreateShareUI<PlayerAvatar>("Avatar", TeamAHead);
			TeamAPlayerAvatar.Init(avatarID, avatarFrameID);
			int avatarID2 = 0;
			int avatarFrameID2 = 0;
			CollectingModel.ParseAvatar(avatar2, ref avatarID2, ref avatarFrameID2);
			TeamBPlayerAvatar = UxShareManager.CreateShareUI<PlayerAvatar>("Avatar", TeamBHead);
			TeamBPlayerAvatar.Init(avatarID2, avatarFrameID2);
			Revival.Game.ProfileTap.Attach(TeamAPlayerAvatar.transform as RectTransform, num, APlayerNameRoot.parent.parent);   // REVIVAL: a tap opens the profile
			Revival.Game.ProfileTap.Attach(TeamBPlayerAvatar.transform as RectTransform, num2, BPlayerNameRoot.parent.parent);
			CreatePlayerName(text, num, text2, num2, "#D5C09E");
		}

		private void SetLineups()
		{
			if (fightingADuel == null)
			{
				return;
			}
			bool flag = viewingAngle == ViewingAngle.Right;
			RepeatedField<ShowLineupMember> repeatedField = flag ? fightingADuel.ReviewerLineup : fightingADuel.PublisherLineup;
			RepeatedField<int> repeatedField2 = flag ? fightingADuel.ReviewerLineupItem : fightingADuel.PublisherLineupItem;
			RepeatedField<ShowLineupMember> repeatedField3 = flag ? fightingADuel.PublisherLineup : fightingADuel.ReviewerLineup;
			RepeatedField<int> repeatedField4 = flag ? fightingADuel.PublisherLineupItem : fightingADuel.ReviewerLineupItem;
			// REVIVAL: the skins and frames of the battle, not the viewer's (Revival/BattleLog.cs)
			int[] framesA = flag ? fightingADuel.ReviewerFrames : fightingADuel.PublisherFrames;
			int[] framesB = flag ? fightingADuel.PublisherFrames : fightingADuel.ReviewerFrames;
			for (int i = 0; i < repeatedField.Count; i++)
			{
				ShowLineupMember showLineupMember = repeatedField[i];
				CreateCardItem(showLineupMember.Rolecfgid, showLineupMember.TalentId, TeamAHeros[i], showLineupMember.Skin, Revival.Game.BattleLog.Frame(framesA, i));
				CommonCardSimple commonCard = CreateCardItem(showLineupMember.EquipId, 0, TeamAEquip[i]);
				// PORT?: the original fetches the hero's BaseCard here but passes a constant 0 as colorTy (the BaseCard
				// result is not used).
				Singleton<CardModel>.Ref().GetBaseCard(showLineupMember.Rolecfgid);
				SetEquipCardColor(commonCard, 0);
			}
			for (int j = 0; j < repeatedField2.Count; j++)
			{
				CreateCardItem(repeatedField2[j], 0, TeamAItems[j], 0, Revival.Game.BattleLog.Frame(framesA, repeatedField.Count + j));
			}
			for (int k = 0; k < repeatedField3.Count; k++)
			{
				ShowLineupMember showLineupMember2 = repeatedField3[k];
				CreateCardItem(showLineupMember2.Rolecfgid, showLineupMember2.TalentId, TeamBHeros[k], showLineupMember2.Skin, Revival.Game.BattleLog.Frame(framesB, k));
				CommonCardSimple commonCard2 = CreateCardItem(showLineupMember2.EquipId, 0, TeamBEquip[k]);
				Singleton<CardModel>.Ref().GetBaseCard(showLineupMember2.Rolecfgid);
				SetEquipCardColor(commonCard2, 0);
			}
			for (int l = 0; l < repeatedField4.Count; l++)
			{
				CreateCardItem(repeatedField4[l], 0, TeamBItems[l], 0, Revival.Game.BattleLog.Frame(framesB, repeatedField3.Count + l));
			}
		}

		private CommonCardSimple CreateCardItem(int id, int talentID, Transform parent, int skin = 0, int frame = 0)
		{
			if (id < 1)
			{
				return null;
			}
			CommonCardSimple commonCardSimple = UxShareManager.CreateShareUI<CommonCardSimple>("CommonCardSimple", parent);
			if (commonCardSimple != null)
			{
				commonCardSimple.Init(id, -1, Revival.Game.BattleLog.SkinOr(skin, id), frame, talentID);
				commonCardSimple.HideRarity(true);
			}
			Transform transform = commonCardSimple.transform;
			transform.localScale = transform.localScale * 0.8f;
			return commonCardSimple;
		}

		private void SetEquipCardColor(CommonCardSimple commonCard, int colorTy)
		{
			if (!(commonCard == null))
			{
				commonCard.RefreshImgFrameBg(colorTy);
			}
		}

		private void SetShareButtonActive(bool active)
		{
			if (ShareButtonObj != null && ShareButtonObj.activeSelf != active)
			{
				ShareButtonObj.SetActive(active);
			}
		}

		private void DoRecycleAvatar()
		{
			if (TeamAPlayerAvatar != null)
			{
				TeamAPlayerAvatar.DoRecycle();
			}
			if (TeamBPlayerAvatar != null)
			{
				TeamBPlayerAvatar.DoRecycle();
			}
		}

		private void DoRecycleLineups()
		{
			DoRecycleItems(TeamAItems);
			DoRecycleItems(TeamAEquip);
			DoRecycleItems(TeamAHeros);
			DoRecycleItems(TeamBItems);
			DoRecycleItems(TeamBEquip);
			DoRecycleItems(TeamBHeros);
		}

		private void DoRecycleItems(Transform[] items)
		{
			if (items == null || items.Length < 1)
			{
				return;
			}
			for (int i = 0; i < items.Length; i++)
			{
				CommonCardSimple componentInChildren = items[i].GetComponentInChildren<CommonCardSimple>();
				if (componentInChildren != null)
				{
					componentInChildren.DoRecycle();
				}
			}
		}

		public void OnClickClose()
		{
			LayerManager.CloseLayerJustName(new Intent(LayerType.WatchTvLayer), true);
		}

		public void OnClickWatchTv()
		{
			if (fightingADuel != null && !Singleton<PvpSceneModel>.Ref().IsTv && Time.time - clickTVTime > (float)int.Parse(LoadConfigMgr.GetGlobalConfig("friendWatchCooldownTime").value))
			{
				clickTVTime = Time.time;
				string battleID = string.Format("{0}_{1}_{2}", PlayerPrefs.GetInt("ServerID"), fightingADuel.Time, fightingADuel.TVId);
				Singleton<PvpSceneController>.Ref().Req1140(battleID, userID, delegate
				{
					OnClickClose();
				});
				Singleton<PlayerController>.Ref().OnReq1605(Constant.EnumGameModelType.TvBattle, null);
			}
		}

		public void OnClickSelectTeamA()
		{
			userID = (fightingADuel != null) ? fightingADuel.PublisherId : 0;
			TeamAImageBg.SetActive(true);
			TeamBImageBg.SetActive(false);
		}

		public void OnClickSelectTeamB()
		{
			userID = (fightingADuel != null) ? fightingADuel.ReviewerId : 0;
			TeamAImageBg.SetActive(false);
			TeamBImageBg.SetActive(true);
		}

		public void OnShareClicked()
		{
			SetShareButtonActive(false);
			ShareOptionsObj.SetActive(true);
		}

		public void OnGenerateLinkButtonClicked()
		{
			if (fightingADuel != null)
			{
				string text = fightingADuel.GenerateALink();
				if (!string.IsNullOrEmpty(text))
				{
					UniClipboard.SetText(text);
					ToastManage.MakeUIText(LanguageMgr.LanguageUI("UI_Lobby_Friend_TV_4"));
				}
			}
		}

		public void OnShareMomentButtonClicked()
		{
			Singleton<FriendController>.Ref().ShowPostFightingMomentDialog(fightingADuel);
		}

		public void OnShareToGuildButtonClicked()
		{
		}

		private void OnReqProtoPlayerNameList(int userId, int otherUserId)
		{
			PlayerNameFactory.OnReqProtePlayerName(new System.Collections.Generic.List<int> { userId, otherUserId });
		}

		private void CreatePlayerName(string name, int userId, string ohterName, int otherUserId, string fontColor)
		{
			PlayerNameFactory.OnCreatePlayerName(ref _aPlayerNameBase, APlayerNameRoot, name, userId, 22, fontColor);
			PlayerNameFactory.OnCreatePlayerName(ref _bPlayerNameBase, BPlayerNameRoot, ohterName, otherUserId, 22, fontColor);
			Revival.Game.ProfileTap.Attach(_aPlayerNameBase, userId, APlayerNameRoot.parent.parent);   // REVIVAL: a tap opens the profile
			Revival.Game.ProfileTap.Attach(_bPlayerNameBase, otherUserId, BPlayerNameRoot.parent.parent);
		}

		private void OnReleasePlayerName()
		{
			PlayerNameFactory.OnReleasePlayerName(ref _aPlayerNameBase);
			PlayerNameFactory.OnReleasePlayerName(ref _bPlayerNameBase);
			_aPlayerNameBase = null;
			_bPlayerNameBase = null;
		}
	}
}
