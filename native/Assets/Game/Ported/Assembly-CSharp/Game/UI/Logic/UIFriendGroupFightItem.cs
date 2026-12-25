// Ported from the 2.1 arm64 build (Game.UI.Logic.UIFriendGroupFightItem). All methods ported (incl. closures).
using System;
using System.Collections.Generic;
using Game.Controller;
using Game.Manager;
using Game.Model;
using Game.Model.PVP;
using Protocol;
using Tools;
using UnityEngine;
using UnityEngine.UI;

namespace Game.UI.Logic
{
	public class UIFriendGroupFightItem : UIFriendGroupMomentItem
	{
		public Text SponsorNicknameTxt;

		public Text ResponderNickNameTxt;

		public GameObject WaitingObj;

		public Image BattleTypeIcon;

		public Text BattleTypeTxt;

		public GameObject FightingObj;

		public Text BattleStateTxt;

		public Transform[] Heros;

		public Transform[] FriendLineUpHeros;

		public Button AcceptButton;

		public Text AcceptButtonTxt;

		public Color AcceptTxtNormalColor = Color.white;

		public Button WatchButton;

		public Text WatchButtonTxt;

		public Button ViewButton;

		public Color NormalColor = Color.white;

		public Color DisabledColor = Color.gray;

		public GameObject VictoryObj;

		public GameObject FriendVicotoryObj;

		public Transform FightPlayerNameRoot;

		public Transform FightOhterPlayerNameRoot;

		private const string BATTLE_ICON_PATH_FORMAT = "UI_Common_Community_ICON{0}";

		private float _clickWatchTime;

		private float _clickTVTime;

		private new PlayerNameBase _playerNameBase;

		private PlayerNameBase _otherPlayerNameBase;

		private MomentModel.FightingADuelModel fightingADuelModel
		{
			get
			{
				if (Moment == null)
				{
					return null;
				}
				return (Moment as MomentModel.FightModel).FightInfo;
			}
		}

		private int FightRecordValidDays
		{
			get
			{
				return int.Parse(LoadConfigMgr.GetGlobalConfig("fightRecordTimeLimit").value);
			}
		}

		public override void InitUI()
		{
			base.InitUI();
			MomentModel.FightingADuelModel fight = fightingADuelModel;
			if (fight == null)
			{
				return;
			}
			OnReqProtoPlayerNameList();
			SetPostTimeTxt(Moment.Time);
			MomentModel.FightingADuelModel.DuelStatus status = fight.Status;
			WaitingObj.SetActive(status == MomentModel.FightingADuelModel.DuelStatus.Waiting);
			FightingObj.SetActive(status != MomentModel.FightingADuelModel.DuelStatus.Waiting);
			SetAcceptButtonEnabled(Singleton<PlayerModel>.Ref().AccountInfo.userId != Moment.PublisherId || Revival.Game.BattleRooms.IsLobby(fight.BattleType)); // REVIVAL: one's own lobby opens
			if (status != MomentModel.FightingADuelModel.DuelStatus.Waiting)
			{
				if (fight.ReviewerId >= 1)
				{
					CreatePlayerName();
				}
				SetLineups();
				WatchButton.gameObject.SetActive(status == MomentModel.FightingADuelModel.DuelStatus.SelectLineup || status == MomentModel.FightingADuelModel.DuelStatus.Fighting);
				SetWatchButtonEnabled(status == MomentModel.FightingADuelModel.DuelStatus.Fighting);
				ViewButton.gameObject.SetActive(status == MomentModel.FightingADuelModel.DuelStatus.End);
				if (status == MomentModel.FightingADuelModel.DuelStatus.End)
				{
					SetViewButtonEnabled(!IsVideoForbidden(fight.Time));
					SetBattleState(fight.BattleType, MomentModel.FightingADuelModel.DuelStatus.End);
					SetFightResult(fight.Winner == fight.PublisherId);
				}
				else
				{
					SetViewButtonEnabled(false);
					SetBattleState(fight.BattleType, status);
				}
			}
			ForceRebuildLayoutImmediate();
			base.ParentListView.OnItemSizeChanged(base.ItemIndex);
		}

		protected override void OnDestroy()
		{
			base.OnDestroy();
			OnReleaseItemPlayerName();
		}

		public override void UIUpdateOnce()
		{
			base.UIUpdateOnce();
			MomentModel.FightingADuelModel fight = fightingADuelModel;
			if (fight != null)
			{
				SetBattleType(fight.BattleType);
			}
		}

		public override void ResetOnce()
		{
			base.ResetOnce();
			_clickWatchTime = 0f;
			_clickTVTime = 0f;
			ResponderNickNameTxt.text = string.Empty;
			VictoryObj.SetActive(false);
			FriendVicotoryObj.SetActive(false);
		}

		public override string GetDeleteTips()
		{
			MomentModel.FightingADuelModel fight = fightingADuelModel;
			if (fight == null)
			{
				return string.Empty;
			}
			return LanguageMgr.LanguageUI((fight.Status == MomentModel.FightingADuelModel.DuelStatus.Waiting && !Revival.Game.BattleRooms.IsLobby(fight.BattleType)) ? "UI_Lobby_FriendGroup_Moments_Prefab_26" : "UI_Lobby_FriendGroup_Moments_Prefab_24");
		}

		public override void OnRequestDeleteMoment(Action callback)
		{
			MomentModel.FightingADuelModel fight = fightingADuelModel;
			if (fight == null)
			{
				return;
			}
			if (fight.Status != MomentModel.FightingADuelModel.DuelStatus.Waiting)
			{
				base.OnRequestDeleteMoment(callback);
				return;
			}
			// Withdrawing a waiting duel: callback is not used here (as in the original).
			Singleton<FriendController>.Ref().OnReq1955(Moment.TweetId, delegate
			{
				Singleton<PlayerController>.Ref().OnReq1605(Constant.EnumGameModelType.Moments);
			});
		}

		public override void DoRecycle()
		{
			base.DoRecycle();
			DoRecycleItems(Heros);
			DoRecycleItems(FriendLineUpHeros);
		}

		protected override bool IsInteractionForbbidden()
		{
			MomentModel.FightingADuelModel fight = fightingADuelModel;
			if (fight == null)
			{
				return true;
			}
			if (Singleton<PlayerModel>.Ref().AccountInfo.userId == Moment.PublisherId && fight.Status == MomentModel.FightingADuelModel.DuelStatus.Waiting)
			{
				return false;
			}
			return base.IsInteractionForbbidden();
		}

		private void SetBattleType(BattleType battleType)
		{
			string iconPath;
			string label;
			switch (battleType)
			{
			case BattleType.UnlimitVs:
				iconPath = string.Format(BATTLE_ICON_PATH_FORMAT, 2);
				label = string.Format(LanguageMgr.LanguageUI("UI_Lobby_FriendGroup_Moments_Prefab_50"), LanguageMgr.LanguageUI("common_battleType_vs_standard_unlimited"));
				break;
			case BattleType.ArenaVs:
				iconPath = string.Format(BATTLE_ICON_PATH_FORMAT, 3);
				label = string.Format(LanguageMgr.LanguageUI("UI_Lobby_FriendGroup_Moments_Prefab_50"), LanguageMgr.LanguageUI("common_battleType_vs_arena"));
				break;
			case BattleType.Psw_FairVs:
				iconPath = string.Format(BATTLE_ICON_PATH_FORMAT, 1);
				label = string.Format(LanguageMgr.LanguageUI("UI_Lobby_FriendGroup_Moments_Prefab_50"), LanguageMgr.LanguageUI("common_battleType_psw_vs_fair"));
				break;
			case BattleType.Psw_UnlimitVs:
				iconPath = string.Format(BATTLE_ICON_PATH_FORMAT, 2);
				// PORT?: the 2.1 literals of the three Psw keys below start with U+2063 (invisible separator), unlike the
				// ones in SetBattleState; kept as in the original.
				label = string.Format(LanguageMgr.LanguageUI("UI_Lobby_FriendGroup_Moments_Prefab_50"), LanguageMgr.LanguageUI("\u2063common_battleType_psw_vs_unlimited"));
				break;
			case BattleType.Psw_ArenaVs:
				iconPath = string.Format(BATTLE_ICON_PATH_FORMAT, 3);
				label = string.Format(LanguageMgr.LanguageUI("UI_Lobby_FriendGroup_Moments_Prefab_50"), LanguageMgr.LanguageUI("\u2063common_battleType_psw_vs_arena"));
				break;
			case BattleType.Arena2Vs:
				iconPath = string.Format(BATTLE_ICON_PATH_FORMAT, 3);
				label = string.Format(LanguageMgr.LanguageUI("UI_Lobby_FriendGroup_Moments_Prefab_50"), LanguageMgr.LanguageUI("common_battleType_vs_arena2"));
				break;
			case BattleType.Psw_Arena2Vs:
				iconPath = string.Format(BATTLE_ICON_PATH_FORMAT, 3);
				label = string.Format(LanguageMgr.LanguageUI("UI_Lobby_FriendGroup_Moments_Prefab_50"), LanguageMgr.LanguageUI("\u2063common_battleType_psw_vs_arena2"));
				break;
			default:
				iconPath = string.Format(BATTLE_ICON_PATH_FORMAT, 1);
				label = string.Format(LanguageMgr.LanguageUI("UI_Lobby_FriendGroup_Moments_Prefab_50"), LanguageMgr.LanguageUI("common_battleType_vs_standard"));
				break;
			}
			// REVIVAL: a shared lobby: its mode and players; the button joins it
			bool lobby = Revival.Game.BattleRooms.IsLobby(battleType);
			if (lobby)
			{
				iconPath = string.Format(BATTLE_ICON_PATH_FORMAT, 2);
				label = Revival.Game.BattleRooms.LobbyTitle(fightingADuelModel);
			}
			LanguageTextTools fixedText = AcceptButtonTxt.GetComponent<LanguageTextTools>();
			if (fixedText != null) fixedText.enabled = false; // it writes "Accept" again each time the panel comes up
			AcceptButtonTxt.text = LanguageMgr.LanguageUI(lobby ? "lobbyPost_join" : "UI_Lobby_FriendGroup_Moments_Prefab_9"); // the cards are reused
			if (!string.IsNullOrEmpty(iconPath))
			{
				BattleTypeIcon.sprite = UITools.LoadObject<Sprite>(LoadConfigMgr.GetResourceCode(iconPath));
			}
			BattleTypeTxt.text = label;
		}

		private void SetBattleState(BattleType battleType, MomentModel.FightingADuelModel.DuelStatus status)
		{
			string text = LanguageMgr.LanguageUI("common_battleType_standard");
			switch (battleType)
			{
			case BattleType.PVPFriend:
				text = string.Format(BattleStateFormat(status), LanguageMgr.LanguageUI("common_battleType_vs_standard"));
				break;
			case BattleType.Standard:
				text = LanguageMgr.LanguageUI("common_battleType_standard");
				break;
			case BattleType.Peak:
				text = LanguageMgr.LanguageUI("common_battleType_arena");
				break;
			case BattleType.Ranking:
				text = LanguageMgr.LanguageUI("common_battleType_peak");
				break;
			case BattleType.UnlimitVs:
				text = string.Format(BattleStateFormat(status), LanguageMgr.LanguageUI("common_battleType_vs_standard_unlimited"));
				break;
			case BattleType.ArenaVs:
				text = string.Format(BattleStateFormat(status), LanguageMgr.LanguageUI("common_battleType_vs_arena"));
				break;
			case BattleType.Psw_FairVs:
				text = string.Format(BattleStateFormat(status), LanguageMgr.LanguageUI("common_battleType_psw_vs_fair"));
				break;
			case BattleType.Psw_UnlimitVs:
				text = string.Format(BattleStateFormat(status), LanguageMgr.LanguageUI("common_battleType_psw_vs_unlimited"));
				break;
			case BattleType.Psw_ArenaVs:
				text = string.Format(BattleStateFormat(status), LanguageMgr.LanguageUI("common_battleType_psw_vs_arena"));
				break;
			case BattleType.Activity_Battle:
				text = LanguageMgr.LanguageUI("UI_CommonActivity_Tip11");
				break;
			}
			BattleStateTxt.text = text;
		}

		private static string BattleStateFormat(MomentModel.FightingADuelModel.DuelStatus status)
		{
			switch (status)
			{
			case MomentModel.FightingADuelModel.DuelStatus.SelectLineup:
				return LanguageMgr.LanguageUI("UI_Lobby_FriendGroup_Moments_Prefab_52");
			case MomentModel.FightingADuelModel.DuelStatus.Fighting:
				return LanguageMgr.LanguageUI("UI_Lobby_FriendGroup_Moments_Prefab_53");
			case MomentModel.FightingADuelModel.DuelStatus.End:
				return LanguageMgr.LanguageUI("UI_Lobby_FriendGroup_Moments_Prefab_49");
			default:
				return string.Empty;
			}
		}

		private void SetLineups()
		{
			MomentModel.FightingADuelModel fight = fightingADuelModel;
			if (fight == null)
			{
				return;
			}
			for (int i = 0; i < fight.PublisherLineup.Count; i++)
			{
				ShowLineupMember member = fight.PublisherLineup[i];
				CreateCardItem(member.Rolecfgid, member.TalentId, Heros[i], null, member.Skin);
			}
			for (int j = 0; j < fight.ReviewerLineup.Count; j++)
			{
				ShowLineupMember member2 = fight.ReviewerLineup[j];
				CreateCardItem(member2.Rolecfgid, member2.TalentId, FriendLineUpHeros[j], null, member2.Skin);
			}
		}

		private void DoRecycleLineups()
		{
			DoRecycleItems(Heros);
			DoRecycleItems(FriendLineUpHeros);
		}

		private void DoRecycleItems(Transform[] items)
		{
			for (int i = 0; i < items.Length; i++)
			{
				CommonCardSimple card = items[i].GetComponentInChildren<CommonCardSimple>();
				if (card != null)
				{
					card.DoRecycle();
				}
			}
		}

		private bool IsVideoForbidden(long time)
		{
			long serverTime = Singleton<TimeTools>.Ref().GetServerTime();
			DateTime postTime = TimeTools.ConvertToDateTime(time);
			// The arm64 sign-extends the low 32 bits of the server time (an int cast) before converting it.
			return (TimeTools.ConvertToDateTime((int)serverTime) - postTime).Days > FightRecordValidDays;
		}

		public static CommonCardSimple CreateCardItem(int id, int talentID, Transform parent, Action<CommonCardItem> onClick = null, int skin = 0)
		{
			if (id < 1)
			{
				return null;
			}
			CommonCardSimple card = UxShareManager.CreateShareUI<CommonCardSimple>("CommonCardSimple", parent);
			if (card != null)
			{
				card.Init(id, -1, Revival.Game.BattleLog.SkinOr(skin, id), 0, talentID);   // REVIVAL: skin (the original: the viewer's own)
				card.HideRarity(true);
			}
			return card;
		}

		// SpriteState of this Unity version is { highlighted, pressed, disabled }; the arm64 reads those fields.
		private void SetAcceptButtonEnabled(bool enabled = true)
		{
			if (AcceptButton != null)
			{
				AcceptButton.interactable = enabled; // REVIVAL: 2.1 only painted it grey; one's own post answered a tap with an error
				AcceptButton.image.sprite = enabled ? AcceptButton.spriteState.highlightedSprite : AcceptButton.spriteState.disabledSprite;
			}
			if (AcceptButtonTxt != null)
			{
				AcceptButtonTxt.color = enabled ? AcceptTxtNormalColor : DisabledColor;
			}
		}

		private void SetWatchButtonEnabled(bool enabled = true)
		{
			if (WatchButton != null)
			{
				WatchButton.image.sprite = enabled ? WatchButton.spriteState.pressedSprite : WatchButton.spriteState.disabledSprite;
			}
			if (WatchButtonTxt != null)
			{
				WatchButtonTxt.color = enabled ? NormalColor : DisabledColor;
			}
		}

		private void SetViewButtonEnabled(bool enabled = true)
		{
			if (ViewButton != null)
			{
				ViewButton.image.sprite = enabled ? ViewButton.spriteState.pressedSprite : ViewButton.spriteState.disabledSprite;
			}
		}

		private void SetFightResult(bool sponsorWin = true)
		{
			VictoryObj.SetActive(sponsorWin);
			FriendVicotoryObj.SetActive(!sponsorWin);
		}

		public void OnAcceptButtonClicked()
		{
			// Non-virtual call to the base check in the arm64.
			if (Moment != null && Revival.Game.BattleRooms.IsLobby(fightingADuelModel.BattleType)) // REVIVAL
			{
				Revival.Game.BattleRooms.Join(Moment.TweetId);
				return;
			}
			if (!base.IsInteractionForbbidden() && Moment != null)
			{
				Singleton<FriendController>.Ref().OnReq1951(Moment.PublisherId, 1, Moment.TweetId, Moment.PublisherId);
			}
		}

		public void OnWatchButtonClicked()
		{
			if (!base.IsInteractionForbbidden())
			{
				MomentModel.FightingADuelModel fight = fightingADuelModel;
				if (fight != null && fight.Status == MomentModel.FightingADuelModel.DuelStatus.Fighting)
				{
					OnWatch(fight.PublisherId);
				}
			}
		}

		public void OnViewButtonClicked()
		{
			if (base.IsInteractionForbbidden())
			{
				return;
			}
			MomentModel.FightingADuelModel fight = fightingADuelModel;
			if (fight != null && fight.Status == MomentModel.FightingADuelModel.DuelStatus.End)
			{
				if (IsVideoForbidden(fight.Time))
				{
					AudioMgr.PlayEffect(UIPlaySound.CommonSoundType.UiCardError.ToString(), null, false, true);
					ToastManage.MakeUIText(string.Format(LanguageMgr.LanguageUI("UI_Lobby_FriendGroup_Moments_Prefab_32"), FightRecordValidDays));
				}
				else
				{
					OnViewVideo();
				}
			}
		}

		private void OnWatch(int friendId)
		{
			int cooldown = int.Parse(LoadConfigMgr.GetGlobalConfig("friendWatchCooldownTime").value);
			if (Time.time - _clickWatchTime > (float)cooldown)
			{
				_clickWatchTime = Time.time;
				Singleton<PvpSceneController>.Ref().Req1130(friendId, 1);
				Singleton<PlayerController>.Ref().OnReq1605(Constant.EnumGameModelType.WatchBattle);
			}
		}

		private void OnViewVideo()
		{
			int cooldown = int.Parse(LoadConfigMgr.GetGlobalConfig("friendWatchCooldownTime").value);
			if (Time.time - _clickTVTime > (float)cooldown)
			{
				_clickTVTime = Time.time;
				Singleton<FriendController>.Ref().ShowWatchTvDialog(fightingADuelModel);
			}
		}

		private void OnReqProtoPlayerNameList()
		{
			MomentModel.FightingADuelModel fight = fightingADuelModel;
			if (fight != null)
			{
				List<int> userIds = new List<int>();
				userIds.Add(fight.PublisherId);
				userIds.Add(fight.ReviewerId);
				PlayerNameFactory.OnReqProtePlayerName(userIds);
			}
		}

		private new void CreatePlayerName()
		{
			MomentModel.FightingADuelModel fight = fightingADuelModel;
			if (fight != null)
			{
				// REVIVAL: into the battle panel's own spot. 2.1 uses PlayerNameRoot, the post's header, whose label the base class already
				// owns: one label with two owners went back to the pool twice and was then handed to two posts, one of which lost
				// its name (every few openings of the Circle; in 2.1's Unity pooled labels died with the screen). It also left the
				// panel without its left name.
				if (FightPlayerNameRoot != null)
				{
					PlayerNameFactory.OnCreatePlayerName(ref _playerNameBase, FightPlayerNameRoot, fight.NickName, fight.PublisherId, 18, "#421B0A");
					Revival.Game.ProfileTap.Attach(_playerNameBase, fight.PublisherId, base.transform);
				}
				PlayerNameFactory.OnCreatePlayerName(ref _otherPlayerNameBase, FightOhterPlayerNameRoot, fight.ReviewerNickName, fight.ReviewerId, 18, "#421B0A");
				Revival.Game.ProfileTap.Attach(_otherPlayerNameBase, fight.ReviewerId, base.transform);   // REVIVAL: a tap opens the profile
			}
		}

		private void OnReleaseItemPlayerName()
		{
			PlayerNameFactory.OnReleasePlayerName(ref _playerNameBase);
			PlayerNameFactory.OnReleasePlayerName(ref _otherPlayerNameBase);
			_playerNameBase = null;
			_otherPlayerNameBase = null;
		}
	}
}
