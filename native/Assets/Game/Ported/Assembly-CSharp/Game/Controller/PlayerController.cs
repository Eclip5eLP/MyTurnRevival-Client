// Ported from the 2.1 arm64 build (Game.Controller.PlayerController incl. <>c).
// All methods ported. Revival: none (SDK calls kept where the original makes them unconditionally, marked // SDK).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Game.Manager;
using Game.Model;
using Game.SDK;
using Game.UI.UIMgr;
using Game.UI.Logic;
using Google.Protobuf.Collections;
using Protocol;
using Tools;
using UnityEngine;

namespace Game.Controller
{
	public class PlayerController
	{
		public enum RedDotModule
		{
			Shop = 1,
			Count = 2
		}

		public const string ProtRsp1604 = "Rsp1604";

		public const string ProtRsp1602 = "Rsp1602";

		public const string ProtRsp1603 = "Rsp1603";

		public const string ProtRsp1606 = "Rsp1606";

		public const string ProtRsp1607 = "Rsp1607";

		public const string ProtRsp1608 = "Rsp1608";

		public const string ProtRsp1617 = "Rsp1617";

		private const int PID1602 = 1602;

		private const int PID1603 = 1603;

		private const int PID1604 = 1604;

		private const int PID1605 = 1605;

		private const int PID1606 = 1606;

		private const int PID1607 = 1607;

		private const int PID1608 = 1608;

		private const int PID1609 = 1609;

		private const int PID1614 = 1614;

		private const int PID1616 = 1616;

		private const int PID1617 = 1617;

		private const int PID1618 = 1618;

		private const int PID1619 = 1619;

		public const int PID2101 = 2101;

		public const int PID2102 = 2102;

		public const string ReddotRefresh = "ReddotRefresh";

		public const string RefreshPlayerInfo = "PlayerController.RefreshPlayerInfo";

		public const string ChangeNameEvent = "PlayerController.ChangeNameEvent";

		public const string ChangeSignEvent = "PlayerController.ChangeSignEvent";

		public const string ChangeAvatarEvent = "PlayerController.ChangeAvatarEvent";

		public const string RefreshPlayerCoin = "PlayerController.RefreshPlayerCoin";

		public const string RefreshPlayerDiamond = "PlayerController.RefreshPlayerDiamond";

		public const string RefreshPlayerStar = "PlayerController.RefreshPlayerStar";

		public const string RefreshPlayerCheese = "PlayerController.RefreshPlayerCheese";

		public const string RefreshPlayerAppearance = "PlayerController.RefreshPlayerAppearance";

		public const string ShowPlayerAppearance = "PlayerController.ShowPlayerAppearance";

		public const string RefreshStarInfo = "PlayerController.RefreshStarInfo";

		public const string FavouriteHeroChanged = "PlayerController.FavouriteHeroChanged";

		public const string RefreshProfileInfo = "PlayerController.RefreshProfileInfo";

		public const string RefreshUnlockFunc = "PlayerController.RefreshUnlockFunc";

		public const string RefreshPlayerNameEvent = "PlayerController.RefreshPlayerNameEvent";

		public const string RefreshPlayerSociaEvent = "PlayerController.RefreshPlayerSociaEvent";

		private PBNetMgr mPBNetMgr;

		private Constant.EnumGameModelType _lastGameModelType = Constant.EnumGameModelType.None;

		public PlayerController()
		{
			mPBNetMgr = Singleton<PBNetMgr>.Ref();
			mPBNetMgr.RegMessage(PID1602, OnRsp1602);
			mPBNetMgr.RegMessage(PID1604, OnRsp1604);
			mPBNetMgr.RegMessage(PID1606, OnRsp1606);
			mPBNetMgr.RegMessage(PID1607, OnRsp1607);
			mPBNetMgr.RegMessage(PID1608, OnRsp1608);
			mPBNetMgr.RegMessage(PID1603, OnRsp1603);
			mPBNetMgr.RegMessage(PID1609, OnRsp1609);
			mPBNetMgr.RegMessage(PID1614, OnRsp1614);
			mPBNetMgr.RegMessage(PID1616, OnRsp1616);
			mPBNetMgr.RegMessage(PID1617, OnRsp1617);
			mPBNetMgr.RegMessage(PID1619, OnRsp1619);
			mPBNetMgr.RegMessage(PID2101, OnRsp2101);
			mPBNetMgr.RegMessage(PID2102, OnRsp2102);
		}

		public void OnReq1605(Constant.EnumGameModelType ty, Action<AddField> action = null)
		{
			if (_lastGameModelType == ty)
			{
				return;
			}
			_lastGameModelType = ty;
			request1605 request = new request1605();
			request.Ty = (int)ty;
			mPBNetMgr.SendMessage(PID1605, request, action, false, PBNetMgr.EnumLoadingStyle.CommonLoading);
		}

		public void OnReq1602(string newName, Action<AddField> action = null)
		{
			bool isNewbie = Singleton<PlayerModel>.Ref().BaseInfo.isNewbie;
			request1602 request = new request1602();
			request.NickName = newName;
			request.IsNewHandChangename = isNewbie;
			mPBNetMgr.SendMessage(PID1602, request, action, true, PBNetMgr.EnumLoadingStyle.CommonLoading);
		}

		public bool OnRsp1602(AddField extMessage, Stream stream)
		{
			response1602 response = response1602.Parser.ParseFrom(stream);
			Singleton<PlayerModel>.Ref().ParsePlayerInfoReNameData(response.NickName, response.Cd);
			Singleton<PlayerModel>.Ref().SetNewbie(false);
			Singleton<ItemModel>.Ref().ParseAward(response.Cost);
			SDKAppsFlyer.TrackEvent("mt_ChangeName"); // SDK
			UITools.DispatchMessage("PlayerController.ChangeNameEvent", Array.Empty<object>());
			UITools.DispatchMessage("PlayerController.RefreshPlayerInfo", Array.Empty<object>());
			return true;
		}

		public bool OnRsp1604(AddField extMessage, Stream stream)
		{
			response1604 response = response1604.Parser.ParseFrom(stream);
			if (response.IsAlert != 0)
			{
				AwardController.RefreshAward(response.Awards);
			}
			else
			{
				Singleton<AwardController>.Ref().ShowCommonAward(response.Awards, true, "", true, null);
			}
			UITools.DispatchMessage("PlayerController.RefreshPlayerInfo", Array.Empty<object>());
			return true;
		}

		public void OnReq1606(string sign, Action<AddField> action = null)
		{
			request1606 request = new request1606();
			request.Sign = sign;
			mPBNetMgr.SendMessage(PID1606, request, action, true, PBNetMgr.EnumLoadingStyle.CommonLoading);
		}

		public bool OnRsp1606(AddField extMessage, Stream stream)
		{
			response1606 response = response1606.Parser.ParseFrom(stream);
			Singleton<PlayerModel>.Ref().BaseInfo.sign = response.Sign;
			UITools.DispatchMessage("PlayerController.ChangeSignEvent", Array.Empty<object>());
			return true;
		}

		public void OnReq1607(string avatar, Action<AddField> action = null)
		{
			request1607 request = new request1607();
			request.AvatarID = avatar;
			mPBNetMgr.SendMessage(PID1607, request, action, true, PBNetMgr.EnumLoadingStyle.CommonLoading);
		}

		public bool OnRsp1607(AddField extMessage, Stream stream)
		{
			response1607 response = response1607.Parser.ParseFrom(stream);
			Singleton<PlayerModel>.Ref().BaseInfo.avatar = response.AvatarID;
			UITools.DispatchMessage("PlayerController.ChangeAvatarEvent", Array.Empty<object>());
			return true;
		}

		public void OnReq1608(int id, Action<AddField> action = null)
		{
			request1608 request = new request1608();
			request.UserId = id;
			mPBNetMgr.SendMessage(PID1608, request, action, false, PBNetMgr.EnumLoadingStyle.CommonLoading);
		}

		public void OnReq1609(Action<AddField> action = null)
		{
			request1609 request = new request1609();
			mPBNetMgr.SendMessage(PID1609, request, action, false, PBNetMgr.EnumLoadingStyle.CommonLoading);
		}

		public bool OnRsp1608(AddField extMessage, Stream stream)
		{
			response1608 response = response1608.Parser.ParseFrom(stream);
			PlayerModel.Profile profile = Singleton<PlayerModel>.Ref().ParseProfile(response);
			Singleton<PlayerModel>.Ref().ProfileData = profile;
			if (LayerManager.OnExitLayerName(new Intent(LayerType.ProfileMainLayer)) && !Revival.Game.ProfileTap.Replaces(profile.userId))   // REVIVAL: (original: no Replaces)
			{
				UITools.DispatchMessage("PlayerController.RefreshProfileInfo", Array.Empty<object>());
			}
			else
			{
				ShowProfileMainLayer(profile);
			}
			return true;
		}

		public void OnReq1603(Action<AddField> action = null)
		{
			request1603 request = new request1603();
			mPBNetMgr.SendMessage(PID1603, request, action, true, PBNetMgr.EnumLoadingStyle.CommonLoading);
		}

		public bool OnRsp1603(AddField extMessage, Stream stream)
		{
			response1603 response = response1603.Parser.ParseFrom(stream);
			Singleton<PlayerModel>.Ref().BaseInfo.isQuestionnaire = response.Questionnaire == 1;
			Application.OpenURL(LoadConfigMgr.GetGlobalConfig("questionnaireUrl").value);
			UITools.DispatchMessage("Rsp1603", Array.Empty<object>());
			return true;
		}

		private bool OnRsp1609(AddField extMessage, Stream stream)
		{
			response1609 response = response1609.Parser.ParseFrom(stream);
			Singleton<PlayerModel>.Ref().ParseCheese(response.Cheese);
			UITools.DispatchMessage("PlayerController.RefreshPlayerInfo", Array.Empty<object>());
			return true;
		}

		public void OnReq1614(int cardId, Action<AddField> action = null)
		{
			request1614 request = new request1614();
			request.CardId = cardId;
			mPBNetMgr.SendMessage(PID1614, request, action, true, PBNetMgr.EnumLoadingStyle.CommonLoading);
		}

		private bool OnRsp1614(AddField extMessage, Stream stream)
		{
			response1614 response = response1614.Parser.ParseFrom(stream);
			Singleton<PlayerModel>.Ref().UpdateFavouriteCardId(response.CardId);
			UITools.DispatchMessage("PlayerController.FavouriteHeroChanged", response.CardId);
			return true;
		}

		private bool OnRsp1616(AddField extMessage, Stream stream)
		{
			response1616 response = response1616.Parser.ParseFrom(stream);
			if (response.Unlocks != null)
			{
				if (Singleton<PlayerModel>.Ref().functionSweitchMap == null)
				{
					Singleton<PlayerModel>.Ref().functionSweitchMap = new MapField<string, int>();
				}
				foreach (KeyValuePair<string, int> unlock in response.Unlocks)
				{
					Singleton<PlayerModel>.Ref().functionSweitchMap[unlock.Key] = unlock.Value;
				}
			}
			UITools.DispatchMessage("PlayerController.RefreshUnlockFunc", Array.Empty<object>());
			return true;
		}

		public void OnReq1617(int userId, Action<AddField> action = null)
		{
			if (userId >= 10000)
			{
				RepeatedField<int> userIds = new RepeatedField<int>();
				userIds.Add(userId);
				// the original drops `action` here (passes null)
				OnReq1617(userIds);
			}
		}

		public void OnReq1617(RepeatedField<int> userIds, Action<AddField> action = null)
		{
			if (userIds.Count != 0)
			{
				request1617 request = new request1617();
				request.UserId.AddRange(userIds);
				mPBNetMgr.SendMessage(PID1617, request, action, false, PBNetMgr.EnumLoadingStyle.CommonLoading);
			}
		}

		private bool OnRsp1617(AddField extMessage, Stream stream)
		{
			response1617 response = response1617.Parser.ParseFrom(stream);
			Singleton<PlayerNameModel>.Ref().SavePlayerNameData(response.UserId, response.Nickname, response.ActiveState, response.Attention);
			UITools.DispatchMessage("PlayerController.RefreshPlayerNameEvent", response.UserId, response.Nickname, response.Attention, response.ActiveState);
			return true;
		}

		public void OnReq1618(int stepId, Action<AddField> action = null)
		{
			if (!Singleton<PlayerModel>.Ref().BaseInfo.IsLogLimited)
			{
				request1618 request = new request1618();
				request.StepId = stepId;
				mPBNetMgr.SendMessage(PID1618, request, action, false, PBNetMgr.EnumLoadingStyle.CommonLoading);
				Singleton<PlayerModel>.Ref().BaseInfo.logCount++;
			}
		}

		public void OnReq1619(int userID, Action<AddField> action = null)
		{
			request1619 request = new request1619();
			request.LikeId = userID;
			mPBNetMgr.SendMessage(PID1619, request, action, false, PBNetMgr.EnumLoadingStyle.CommonLoading);
		}

		private bool OnRsp1619(AddField extMessage, Stream stream)
		{
			response1619 response = response1619.Parser.ParseFrom(stream);
			UITools.DispatchMessage("PlayerController.RefreshPlayerSociaEvent", response.LikeId, response.LikeNum);
			return true;
		}

		private bool OnRsp2101(AddField extMessage, Stream stream)
		{
			response2101 response = response2101.Parser.ParseFrom(stream);
			if (response.Awards.Count != 0)
			{
				Singleton<ItemModel>.Ref().ParseAwards(response.Awards);
			}
			UITools.DispatchMessage("PlayerController.RefreshPlayerInfo", Array.Empty<object>());
			return true;
		}

		public void OnReq2102(MapField<int, RedPosMessage> redPos, Action<AddField> action = null)
		{
			request2102 request = new request2102();
			request.RedPos.Add(redPos);
			mPBNetMgr.SendMessage(PID2102, request, action, false, PBNetMgr.EnumLoadingStyle.CommonLoading);
		}

		public bool OnRsp2102(AddField extMessage, Stream stream)
		{
			response2102 response = response2102.Parser.ParseFrom(stream);
			Singleton<Game.Manager.RedMgr.RedPointModel>.Ref().ParseRedPos(response.RedPos);
			return true;
		}

		public void ShowPlayerUpAlterLayer()
		{
			Intent intent = new Intent(LayerType.Ux_Team_PlayerUpAlterLayer_Prefab);
			intent.SetAction(148);
			LayerManager.ShowLayer(intent);
		}

		public void ShowProfile(int userId)
		{
			OnReq1608(userId);
		}

		public void ShowProfileMainLayer(PlayerModel.Profile profile)
		{
			Intent intent = new Intent(LayerType.ProfileMainLayer);
			intent.SetAction(1034);
			intent.PutExtras(new Bundle().PutObject("profile", profile));
			LayerManager.ShowLayer(intent);
		}

		public void ShowProfile(PlayerModel.Profile profile)
		{
			Intent intent = new Intent(LayerType.UI_ProfileLayer_Prefab);
			intent.SetAction(1034);
			intent.PutExtras(new Bundle().PutObject("profile", profile));
			LayerManager.ShowLayer(intent);
		}

		public void ShowReNameLayer(string name)
		{
			Intent intent = new Intent(LayerType.UI_Profile_RenameLayer_Prefab);
			intent.SetAction(148);
			intent.PutExtras(new Bundle().PutString("name", name));
			LayerManager.ShowLayer(intent);
		}

		public void ShowSignLayer(string sign)
		{
			Intent intent = new Intent(LayerType.UI_Profile_SignLayer_Prefab);
			intent.SetAction(148);
			intent.PutExtras(new Bundle().PutString("sign", sign));
			LayerManager.ShowLayer(intent);
		}

		public void ShowQuestionnaireLayer()
		{
			Intent intent = new Intent(LayerType.Ux_QuestionLayer_Prefab);
			intent.SetAction(148);
			LayerManager.ShowLayer(intent);
		}

		public void ShowSettingsLayer(bool isFight = false)
		{
			Intent intent = new Intent(LayerType.UI_SettingsLayer_Prefab);
			intent.PutExtras(new Bundle().PutBool("IsFight", isFight));
			intent.SetAction(148);
			LayerManager.ShowLayer(intent);
		}

		public void ShowDebugLayer()
		{
			Intent intent = new Intent(LayerType.UI_Debug_Dialog_Prefab);
			intent.SetAction(148);
			LayerManager.ShowLayer(intent);
		}

		public void ShowUserCenter()
		{
			PlayerModel playerModel = Singleton<PlayerModel>.Ref();
			string roleName = "";
			int roleId;
			if (playerModel.AccountInfo != null)
			{
				roleId = playerModel.AccountInfo.userId;
				roleName = playerModel.AccountInfo.nickname;
			}
			else
			{
				roleId = 0;
			}
			SDKManager.GetInstance().DoUserCenter(roleId, roleName); // SDK
		}

		public void ShowCustomer(bool enterGame)
		{
			PlayerModel playerModel = Singleton<PlayerModel>.Ref();
			string gameVersion = AppInfo.BundleVersion;
			int serverId = Singleton<LoginModel>.Ref().serverID;
			string playerName = "";
			string uuid = Singleton<SDKData>.Ref().Uuid;
			int playerId;
			int playerLevel;
			int vipLevel;
			if (playerModel.BaseInfo != null && playerModel.AccountInfo != null)
			{
				playerId = playerModel.AccountInfo.userId;
				playerName = playerModel.AccountInfo.nickname;
				playerLevel = playerModel.BaseInfo.playerLv;
				vipLevel = playerModel.BaseInfo.vipLevel;
			}
			else
			{
				vipLevel = 0;
				playerLevel = 0;
				playerId = 0;
			}
			SDKManager.GetInstance().ServiceShowService(serverId, playerId, playerName, playerLevel, vipLevel, gameVersion, uuid, enterGame); // SDK
		}

		public void ShowPlayerName(ref PlayerName playerName, PlayerNameModel.PlayerNickName nameData, Transform parent, int fontSize = 22, string fontColor = "#EED0B2")
		{
			playerName = parent.GetComponentInChildren<PlayerName>();
			if (playerName == null)
			{
				playerName = UxShareManager.CreateShareUI<PlayerName>("PlayerName", parent);
				playerName.FontSize = fontSize;
				playerName.FontColor = fontColor;
			}
			playerName.NickNameData = nameData;
		}

		public void ChangePlayNameData(PlayerName playerName, string name, bool battlePass, bool attention)
		{
			if (!(playerName == null))
			{
				playerName.ChangeNickName(name);
				playerName.ChangeBattlePass(battlePass);
				playerName.ChangeFriendAttention(attention);
			}
		}

		public void Clear()
		{
		}

		public string GetCheeseString()
		{
			PlayerModel.Cheese cheeseData = Singleton<PlayerModel>.Ref().CheeseData;
			Singleton<PlayerModel>.Ref().RefreshCheese();
			return cheeseData.cheeseNum.ToString() ?? "";
		}

		public string GetCheeseTipsInfo()
		{
			StringBuilder stringBuilder = new StringBuilder();
			PlayerModel.Cheese cheeseData = Singleton<PlayerModel>.Ref().CheeseData;
			stringBuilder.Append(string.Format(LanguageMgr.LanguageUI("UI_Lobby_MainLayer_TopBars_Prefab_1"), (cheeseData.cheeseIncreaseInterval / 3600).ToString()));
			int missing = cheeseData.cheeseMaxNum - cheeseData.cheeseNum;
			if (missing > 0)
			{
				DateTime fullTime = TimeTools.ConvertToDateTime(cheeseData.cheeseUpdateTime + cheeseData.cheeseIncreaseInterval / 10 * missing);
				TimeSpan timeSpan = fullTime - TimeTools.ConvertToDateTime(Singleton<TimeTools>.Ref().GetServerTime());
				// PORT?: the three TimeSpan getters are unnamed in the dump; Hours/Minutes/Seconds fits the 60-minute carry below
				int hours = (timeSpan.Hours >= 0) ? timeSpan.Hours : 0;
				int minutes = (timeSpan.Minutes >= 0) ? timeSpan.Minutes : 0;
				if (timeSpan.Seconds >= 0 && timeSpan.Seconds >= 1)
				{
					if (minutes + 1 == 60)
					{
						minutes = 0;
						hours++;
					}
					else
					{
						minutes++;
					}
				}
				stringBuilder.Append("\n");
				if (hours > 0)
				{
					stringBuilder.Append(hours).Append(LanguageMgr.LanguageUI("UI_Lobby_MainLayer_TopBars_Prefab_2"));
					stringBuilder.Append(minutes).Append(LanguageMgr.LanguageUI("UI_Lobby_MainLayer_TopBars_Prefab_3"));
				}
				else
				{
					stringBuilder.Append(minutes).Append(LanguageMgr.LanguageUI("UI_Lobby_MainLayer_TopBars_Prefab_3"));
				}
				stringBuilder.Append(LanguageMgr.LanguageUI("UI_Lobby_MainLayer_TopBars_Prefab_4"));
			}
			return stringBuilder.ToString();
		}

		public void SendRefreshCheese()
		{
			PlayerModel.Cheese cheeseData = Singleton<PlayerModel>.Ref().CheeseData;
			if (cheeseData.cheeseNum < cheeseData.cheeseMaxNum && Singleton<TimeTools>.Ref().GetServerTime() - cheeseData.cheeseUpdateTime > cheeseData.cheeseIncreaseInterval)
			{
				Singleton<PlayerController>.Ref().OnReq1609();
				Debug.Log("SendRefreshCheese...");
			}
		}

		public void AddPreLoadCommonCardSimple()
		{
			GameSceneManager.Instance.AddPreLoadFunc(delegate
			{
				// <>c.<AddPreLoadCommonCardSimple>b__86_0: warm the CommonCardSimple pool with 64 instances
				List<CardModel.BaseCard> cards = Singleton<CardModel>.Ref().Get();
				if (cards == null)
				{
					return;
				}
				int id = cards.Find((CardModel.BaseCard c) => c.ty == CardModel.CardItemType.HeroCard).id;
				if (id == 0)
				{
					return;
				}
				List<CommonCardSimple> list = new List<CommonCardSimple>(64);
				for (int i = 0; i < 64; i++)
				{
					CommonCardSimple card = UxShareManager.CreateShareUI<CommonCardSimple>("CommonCardSimple");
					card.Init(id, -1, -1, -1, -1);
					list.Add(card);
				}
				list.ForEach(delegate(CommonCardSimple c)
				{
					c.DoRecycle();
				});
				list.Clear();
			});
		}
	}
}
