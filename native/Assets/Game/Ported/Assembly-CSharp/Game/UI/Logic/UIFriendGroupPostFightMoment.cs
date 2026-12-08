// Ported from the 2.1 arm64 build (Game.UI.Logic.UIFriendGroupPostFightMoment incl. <OnSubmit>b__23_0 as a lambda).
// All methods ported. BattleTypeName follows the original jump table (Peak shows the arena name and Ranking the peak
// name, as in the original).
// Note: CreatePlayerName's fontSize/fontColor are propagated as constants (18, "#421B0A") in the arm64; its only
// caller (InitUI) passes those.
using Game.Controller;
using Game.Manager;
using Game.Model;
using Game.Model.PVP;
using Game.UI.UIMgr;
using System.Collections.Generic;
using Tools;
using UnityEngine;
using UnityEngine.UI;

namespace Game.UI.Logic
{
	public class UIFriendGroupPostFightMoment : UIFriendGroupPostMoment
	{
		public const string FightingInfoKey = "FightingInfo";

		public const string ViewingAngleKey = "ViewingAngle";

		public Text BattleTypeTxt;

		public Text NickNameTxt;

		public Text FriendNickNameTxt;

		public Transform[] Heros;

		public Transform[] FriendLineUpHeros;

		public GameObject VictoryObj;

		public GameObject FriendVicotoryObj;

		[Header("PlayerName")]
		public Transform PlayerNameRoot;

		public Transform OhterPlayerNameRoot;

		private MomentModel.FightingADuelModel fightingADuel;

		private ViewingAngle viewingAngle;

		private PlayerNameBase _playerNameBase;

		private PlayerNameBase _otherPlayerNameBase;

		public override void OnEnter(Intent intent)
		{
			Bundle extras = intent.GetExtras();
			if (extras != null)
			{
				fightingADuel = extras.GetObject<MomentModel.FightingADuelModel>("FightingInfo");
				viewingAngle = (ViewingAngle)extras.GetInt("ViewingAngle");
			}
			base.OnEnter(intent);
			Singleton<PlayerController>.Ref().OnReq1605(Constant.EnumGameModelType.PostAMoment);
		}

		public override void OnExit()
		{
			base.OnExit();
			DoRecycleLineups();
			OnReleasePlayerName();
		}

		protected override void OnClose()
		{
			LayerManager.CloseLayerJustName(new Intent(LayerType.FriendGroupPostFightMomentLayer));
		}

		protected override void InitUI()
		{
			if (fightingADuel == null)
			{
				return;
			}
			BattleTypeTxt.text = BattleTypeName(fightingADuel.BattleType);
			int playerId;
			int otherPlayerId;
			string name;
			string otherName;
			Google.Protobuf.Collections.RepeatedField<Protocol.ShowLineupMember> lineup;
			Google.Protobuf.Collections.RepeatedField<Protocol.ShowLineupMember> otherLineup;
			bool leftWin;
			if (viewingAngle == ViewingAngle.Right)
			{
				playerId = fightingADuel.ReviewerId;
				otherPlayerId = fightingADuel.PublisherId;
				name = fightingADuel.ReviewerNickName;
				otherName = fightingADuel.NickName;
				lineup = fightingADuel.ReviewerLineup;
				otherLineup = fightingADuel.PublisherLineup;
				leftWin = fightingADuel.Winner == fightingADuel.ReviewerId;
			}
			else
			{
				playerId = fightingADuel.PublisherId;
				otherPlayerId = fightingADuel.ReviewerId;
				name = fightingADuel.NickName;
				otherName = fightingADuel.ReviewerNickName;
				lineup = fightingADuel.PublisherLineup;
				otherLineup = fightingADuel.ReviewerLineup;
				leftWin = fightingADuel.Winner == fightingADuel.PublisherId;
			}
			OnReqProtoPlayerNameList(playerId, otherPlayerId);
			for (int i = 0; i < lineup.Count; i++)
			{
				Protocol.ShowLineupMember member = lineup[i];
				UIFriendGroupFightItem.CreateCardItem(member.Rolecfgid, member.TalentId, Heros[i], null, member.Skin);
			}
			for (int j = 0; j < otherLineup.Count; j++)
			{
				Protocol.ShowLineupMember member2 = otherLineup[j];
				UIFriendGroupFightItem.CreateCardItem(member2.Rolecfgid, member2.TalentId, FriendLineUpHeros[j], null, member2.Skin);
			}
			SetFightResult(leftWin);
			CreatePlayerName(name, playerId, otherName, otherPlayerId, 18, "#421B0A");
		}

		private void SetFightResult(bool leftWin = true)
		{
			VictoryObj.SetActive(leftWin);
			FriendVicotoryObj.SetActive(!leftWin);
		}

		private static string BattleTypeName(BattleType battleType)
		{
			string result = LanguageMgr.LanguageUI("common_battleType_standard");
			switch (battleType)
			{
			case BattleType.PVPFriend:
				return string.Format(LanguageMgr.LanguageUI("common_vs_match_format"), LanguageMgr.LanguageUI("common_battleType_vs_standard"));
			case BattleType.Standard:
				return LanguageMgr.LanguageUI("common_battleType_standard");
			case BattleType.Peak:
				return LanguageMgr.LanguageUI("common_battleType_arena");
			case BattleType.Ranking:
				return LanguageMgr.LanguageUI("common_battleType_peak");
			case BattleType.UnlimitVs:
				return string.Format(LanguageMgr.LanguageUI("common_vs_match_format"), LanguageMgr.LanguageUI("common_battleType_vs_standard_unlimited"));
			case BattleType.ArenaVs:
				return string.Format(LanguageMgr.LanguageUI("common_vs_match_format"), LanguageMgr.LanguageUI("common_battleType_vs_arena"));
			case BattleType.Psw_FairVs:
				return string.Format(LanguageMgr.LanguageUI("common_vs_match_format"), LanguageMgr.LanguageUI("common_battleType_psw_vs_fair"));
			case BattleType.Psw_UnlimitVs:
				return string.Format(LanguageMgr.LanguageUI("common_vs_match_format"), LanguageMgr.LanguageUI("common_battleType_psw_vs_unlimited"));
			case BattleType.Psw_ArenaVs:
				return string.Format(LanguageMgr.LanguageUI("common_vs_match_format"), LanguageMgr.LanguageUI("common_battleType_psw_vs_arena"));
			case BattleType.Activity_Battle:
				return LanguageMgr.LanguageUI("UI_CommonActivity_Tip11");
			default:
				return result;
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

		public override void OnSubmit()
		{
			if (fightingADuel == null)
			{
				return;
			}
			string content = string.IsNullOrEmpty(Content) ? LanguageMgr.LanguageUI("UI_Common_Share_FightMoment_Prefab_3") : Content;
			Singleton<FriendController>.Ref().OnReq1931(content, fightingADuel.Type, fightingADuel.PublisherId, fightingADuel.TVId, fightingADuel.ReviewerId, delegate
			{
				AudioMgr.PlayEffect(UIPlaySound.CommonSoundType.Btn002.ToString(), null, false, true);
				ToastManage.MakeUIText(LanguageMgr.LanguageUI("UI_Common_Share_FightMoment_Prefab_5"));
				OnClose();
			});
		}

		private void OnReqProtoPlayerNameList(int playerId, int otherPlayerId)
		{
			List<int> userIds = new List<int>();
			userIds.Add(playerId);
			userIds.Add(otherPlayerId);
			PlayerNameFactory.OnReqProtePlayerName(userIds);
		}

		private void CreatePlayerName(string name, int playerId, string otherName, int otherPlayerId, int fontSize, string fontColor)
		{
			PlayerNameFactory.OnCreatePlayerName(ref _playerNameBase, PlayerNameRoot, name, playerId, fontSize, fontColor);
			PlayerNameFactory.OnCreatePlayerName(ref _otherPlayerNameBase, OhterPlayerNameRoot, otherName, otherPlayerId, fontSize, fontColor);
		}

		private void OnReleasePlayerName()
		{
			PlayerNameFactory.OnReleasePlayerName(ref _playerNameBase);
			PlayerNameFactory.OnReleasePlayerName(ref _otherPlayerNameBase);
			_playerNameBase = null;
			_otherPlayerNameBase = null;
		}
	}
}
