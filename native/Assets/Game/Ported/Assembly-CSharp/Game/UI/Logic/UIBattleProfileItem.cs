// Ported from the 2.1 arm64 build (Game.UI.Logic.UIBattleProfileItem). All methods ported (incl. ctor field initializers).
using System;
using Game.Controller;
using Game.Manager;
using Game.Model;
using Google.Protobuf.Collections;
using Protocol;
using Tools;
using UnityEngine;
using UnityEngine.UI;

namespace Game.UI.Logic
{
	public class UIBattleProfileItem : MonoBehaviour
	{
		public Color VictoryColor = Color.yellow;

		public Color DefeatColor = Color.red;

		public Text BattleResultTxt;

		public Text MatchTypeTxt;

		public Text OpponentNickNameTxt;

		public Text TimeTxt;

		public Button PlayVideoButton;

		public Transform LeftLineupTrans;

		public Transform RightLineupTrans;

		public Transform PlayerNameRoot;

		[HideInInspector]
		public int UserId;

		private float _clickTVTime;

		private PlayerNameBase _playerNameBase;

		private BattleRecord _itemProfile;

		public BattleRecord ItemProfile
		{
			get
			{
				return _itemProfile;
			}
			set
			{
				_itemProfile = value;
				Reset();
				UpdateItem();
			}
		}

		private int FightRecordValidDays
		{
			get
			{
				return int.Parse(LoadConfigMgr.GetGlobalConfig("fightRecordTimeLimit").value);
			}
		}

		public void OnPlayVideoButtonClicked()
		{
			if (_itemProfile == null || Singleton<Game.Model.PVP.PvpSceneModel>.Ref().IsTv)
			{
				return;
			}
			if (IsVideoForbidden(_itemProfile.Time))
			{
				AudioMgr.PlayEffect(UIPlaySound.CommonSoundType.UiCardError.ToString(), null, false, true);
				ToastManage.MakeUIText(string.Format(LanguageMgr.LanguageUI("UI_ProfileLayer_Prefab_18"), FightRecordValidDays));
				return;
			}
			int cooldown = int.Parse(LoadConfigMgr.GetGlobalConfig("friendWatchCooldownTime").value);
			if (Time.time - _clickTVTime > (float)cooldown)
			{
				_clickTVTime = Time.time;
				MomentModel.FightingADuelModel fightingADuel = new MomentModel.FightingADuelModel(_itemProfile, UserId);
				Singleton<FriendController>.Ref().ShowWatchTvDialog(fightingADuel, Singleton<PlayerModel>.Ref().AccountInfo.userId);
			}
		}

		private void OnDestroy()
		{
			// The original inlines the ItemProfile setter (null) here.
			_itemProfile = null;
			Reset();
			UpdateItem();
			OnReleasePlayerName();
			DoRecycle();
		}

		private void Reset()
		{
			_clickTVTime = 0f;
			BattleResultTxt.text = string.Empty;
			MatchTypeTxt.text = string.Empty;
			OpponentNickNameTxt.text = string.Empty;
			TimeTxt.text = string.Empty;
			DoRecycle();
		}

		private void DoRecycle()
		{
			CommonCardSimple[] componentsInChildren = base.transform.GetComponentsInChildren<CommonCardSimple>();
			if (componentsInChildren != null && componentsInChildren.Length != 0)
			{
				for (int i = 0; i < componentsInChildren.Length; i++)
				{
					componentsInChildren[i].DoRecycle();
				}
			}
		}

		private void UpdateItem()
		{
			if (_itemProfile != null)
			{
				SetBattleResult(_itemProfile.WinnerId);
				SetMatchType(_itemProfile.Ty);
				SetTime(_itemProfile.Time);
				BattleRecordLineup opponent = SetLineups(_itemProfile.Lineups);
				SetPlayVideoButton(!IsVideoForbidden(_itemProfile.Time));
				CreatePlayerName(opponent);
			}
		}

		private void SetBattleResult(int winnerId)
		{
			if (BattleResultTxt != null)
			{
				BattleResultTxt.text = LanguageMgr.LanguageUI((UserId == winnerId) ? "UI_ProfileLayer_Prefab_16" : "UI_ProfileLayer_Prefab_17");
				BattleResultTxt.color = (UserId == winnerId) ? VictoryColor : DefeatColor;
			}
		}

		private void SetMatchType(int type)
		{
			if (MatchTypeTxt == null)
			{
				return;
			}
			string text = string.Empty;
			switch (type)
			{
			case 1:
				text = LanguageMgr.LanguageUI("UI_BattleType_Info1");
				break;
			case 3:
				text = string.Format(LanguageMgr.LanguageUI("common_vs_match_format"), LanguageMgr.LanguageUI("common_battleType_vs_standard"));
				break;
			case 5:
				text = LanguageMgr.LanguageUI("UI_BattleType_Info2");
				break;
			case 6:
				text = LanguageMgr.LanguageUI("UI_BattleType_Info3");
				break;
			case 7:
				text = LanguageMgr.LanguageUI("UI_BattleType_Info4");
				break;
			case 8:
				text = LanguageMgr.LanguageUI("UI_BattleType_Info6");
				break;
			case 10:
				text = string.Format(LanguageMgr.LanguageUI("common_vs_match_format"), LanguageMgr.LanguageUI("common_battleType_vs_standard_unlimited"));
				break;
			case 11:
				text = string.Format(LanguageMgr.LanguageUI("common_vs_match_format"), LanguageMgr.LanguageUI("common_battleType_vs_arena"));
				break;
			case 12:
				text = LanguageMgr.LanguageUI("common_battleType_psw_vs_fair");
				break;
			case 13:
				text = LanguageMgr.LanguageUI("common_battleType_psw_vs_unlimited");
				break;
			case 14:
				text = LanguageMgr.LanguageUI("common_battleType_psw_vs_arena");
				break;
			case 15:
				text = LanguageMgr.LanguageUI("UI_CommonActivity_Tip11");
				break;
			case 16:
				text = string.Format(LanguageMgr.LanguageUI("common_vs_match_format"), LanguageMgr.LanguageUI("common_battleType_vs_arena2"));
				break;
			case 17:
				text = LanguageMgr.LanguageUI("common_battleType_psw_vs_arena2");
				break;
			}
			MatchTypeTxt.text = text;
		}

		private void SetTime(long time)
		{
			if (TimeTxt != null)
			{
				TimeTools.SetTimeText(TimeTxt, time);
			}
		}

		private BattleRecordLineup SetLineups(RepeatedField<BattleRecordLineup> lineups)
		{
			if (lineups == null)
			{
				return null;
			}
			BattleRecordLineup opponent = null;
			BattleRecordLineup mine = null;
			// The original iterates _itemProfile.Lineups (not the parameter).
			foreach (BattleRecordLineup lineup in _itemProfile.Lineups)
			{
				if (UserId == lineup.UserId)
				{
					mine = lineup;
				}
				else
				{
					opponent = lineup;
				}
			}
			if (mine != null)
			{
				CreateLineup(mine, LeftLineupTrans);
			}
			if (opponent != null)
			{
				CreateLineup(opponent, RightLineupTrans);
			}
			return opponent;
		}

		private void SetPlayVideoButton(bool enable)
		{
			if (PlayVideoButton != null)
			{
				Image image = PlayVideoButton.targetGraphic as Image;
				if (image != null)
				{
					image.sprite = enable ? PlayVideoButton.spriteState.pressedSprite : PlayVideoButton.spriteState.disabledSprite;
				}
			}
		}

		private bool IsVideoForbidden(int time)
		{
			long serverTime = Singleton<TimeTools>.Ref().GetServerTime();
			DateTime recordTime = TimeTools.ConvertToDateTime(time);
			return TimeTools.ConvertToDateTime((int)serverTime).Subtract(recordTime).Days > FightRecordValidDays;
		}

		private static void CreateLineup(BattleRecordLineup lineup, Transform parent)
		{
			if (lineup.RoleIds == null)
			{
				return;
			}
			// REVIVAL: the skins and frames of the battle, not the viewer's (Revival/BattleLog.cs)
			int[] frames = Revival.Game.BattleLog.Frames(lineup);
			for (int i = 0; i < lineup.RoleIds.Count; i++)
			{
				CommonCardSimple commonCardSimple = UxShareManager.CreateShareUI<CommonCardSimple>("CommonCardSimple", parent);
				commonCardSimple.Init(lineup.RoleIds[i], -1, Revival.Game.BattleLog.Skin(lineup, i), Revival.Game.BattleLog.Frame(frames, i), -1);
				commonCardSimple.HideRarity(true);
				commonCardSimple.SetTalentActive(false);
			}
		}

		private void CreatePlayerName(BattleRecordLineup opponent)
		{
			if (opponent != null)
			{
				PlayerNameFactory.OnCreatePlayerName(ref _playerNameBase, PlayerNameRoot, opponent.NickName, opponent.UserId, 16, "#7C421F");
				Revival.Game.ProfileTap.Attach(_playerNameBase, opponent.UserId, base.transform);   // REVIVAL: a tap opens the profile
			}
		}

		private void OnReleasePlayerName()
		{
			PlayerNameFactory.OnReleasePlayerName(ref _playerNameBase);
			_playerNameBase = null;
		}
	}
}
