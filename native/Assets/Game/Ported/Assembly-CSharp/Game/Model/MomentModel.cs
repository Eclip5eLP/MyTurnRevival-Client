// Ported from the 2.1 arm64 build (Game.Model.MomentModel incl. all nested classes, <>c and the <>c__DisplayClass closures,
// and the shared generic Match<T> bodies). All methods ported. Revival: none.
// Protocol note: our Protocol.proto has tweetType/battleType as int32 (the 2.1 client had enums), hence the casts.
using System;
using System.Collections.Generic;
using Game.Config;
using Game.Controller;
using Game.Manager;
using Game.Manager.RedMgr;
using Game.Model.PVP;
using Google.Protobuf.Collections;
using Google.Protobuf.WellKnownTypes;
using Protocol;
using Tools;

namespace Game.Model
{
	public class MomentModel : BaseModel
	{
		public enum CircleType
		{
			Friends = 0,
			Official = 1,
			Guild = 2,
			WorldChannel = 3,
			Mine = 4,
			Count = 5
		}

		public class MomentBaseModel : BaseModel
		{
			public string TweetId;

			public int PublisherId;

			public string Avatar;

			public int AvatarStars;

			public string NickName;

			public long Time;

			public RepeatedField<int> Likes;

			public TweetType Type;

			public List<Reply> Replys;

			public int LikeNum
			{
				get
				{
					if (Likes == null)
					{
						return 0;
					}
					return Likes.Count;
				}
			}

			public bool IsLike
			{
				get
				{
					if (Likes == null)
					{
						return false;
					}
					return Likes.Contains(Singleton<PlayerModel>.Ref().AccountInfo.userId);
				}
			}

			public MomentBaseModel()
			{
			}

			public MomentBaseModel(string tweetId, int publisherId, string avatar, int avatarStars, string nickName, long time, RepeatedField<int> likes, TweetType type, RepeatedField<Protocol.Reply> replys)
			{
				TweetId = tweetId;
				PublisherId = publisherId;
				Avatar = avatar;
				AvatarStars = avatarStars;
				NickName = nickName;
				Time = time;
				Likes = likes;
				Type = type;
				Format(ref Replys, replys);
			}

			public MomentBaseModel(string tweetId, int publisherId, string avatar, int avatarStars, string nickName, long time, RepeatedField<int> likes, TweetType type, List<Reply> replys)
			{
				TweetId = tweetId;
				PublisherId = publisherId;
				Avatar = avatar;
				AvatarStars = avatarStars;
				NickName = nickName;
				Time = time;
				Likes = likes;
				Type = type;
				Replys = replys;
			}

			public int IndexOfReply(string replyId)
			{
				if (string.IsNullOrEmpty(replyId) || Replys == null)
				{
					return -1;
				}
				return Replys.FindIndex((Reply r) => r != null && r.ReplyId == replyId);
			}

			public int RemoveIndex(string replyId)
			{
				if (string.IsNullOrEmpty(replyId) || Replys == null)
				{
					return -1;
				}
				int num = Replys.FindIndex((Reply r) => r != null && r.ReplyId == replyId);
				if (num != -1)
				{
					Replys.RemoveAt(num);
				}
				return num;
			}
		}

		public class Reply
		{
			public string ReplyId;

			public int Time;

			public int ReviewerId;

			public string ReviewerContent;

			public string Avatar;

			public int AvatarStars;

			public string NickName;

			public int AtId;

			public string AtNickName;

			public int Order;

			public Reply()
			{
			}

			public Reply(Protocol.Reply reply)
			{
				ReplyId = reply.ReplyId;
				Time = reply.Time;
				ReviewerId = reply.ReviewerId;
				ReviewerContent = reply.ReviewerContent;
				Avatar = reply.Avatar;
				AvatarStars = reply.AvatarStars;
				NickName = reply.NickName;
				AtId = reply.AtId;
				AtNickName = reply.AtNickName;
			}

			public Reply(Reply reply)
			{
				ReplyId = reply.ReplyId;
				Time = reply.Time;
				ReviewerId = reply.ReviewerId;
				ReviewerContent = reply.ReviewerContent;
				Avatar = reply.Avatar;
				AvatarStars = reply.AvatarStars;
				NickName = reply.NickName;
				AtId = reply.AtId;
				AtNickName = reply.AtNickName;
				Order = reply.Order;
			}
		}

		public class TweetModel : MomentBaseModel
		{
			public string Content;

			public TweetModel()
			{
			}

			public TweetModel(Tweet t)
			{
				TweetId = t.TweetId;
				PublisherId = t.PublisherId;
				Avatar = t.Avatar;
				AvatarStars = t.AvatarStars;
				NickName = t.NickName;
				Time = t.Time;
				Content = t.Content;
				Likes = t.Likes;
				Format(ref Replys, t.Replys);
				Type = (TweetType)t.TweetType;
			}

			public TweetModel(string tweetId, int publisherId, string avatar, int avatarStars, string nickName, long time, RepeatedField<int> likes, TweetType type, RepeatedField<Protocol.Reply> replys, string content)
				: base(tweetId, publisherId, avatar, avatarStars, nickName, time, likes, type, replys)
			{
				Content = content;
			}

			public TweetModel(string tweetId, int publisherId, string avatar, int avatarStars, string nickName, long time, RepeatedField<int> likes, TweetType type, List<Reply> replys, string content)
				: base(tweetId, publisherId, avatar, avatarStars, nickName, time, likes, type, replys)
			{
				Content = content;
			}
		}

		public class OfficicalTweetModel : TweetModel
		{
			public class OfficialIDProfile
			{
				public string Name;

				public string Avatar;

				public string Description;

				public OfficialIDProfile(string name, string avatar, string description)
				{
					Name = name;
					Avatar = avatar;
					Description = description;
				}
			}

			public string ImagePath;

			public string Profile;

			// PORT?: both list ctors pass imagePath (not content) as the TweetModel content in the arm64 (content is unused);
			// kept as in the original.
			public OfficicalTweetModel(string tweetId, int publisherId, string avatar, int avatarStars, string nickName, long time, RepeatedField<int> likes, TweetType type, RepeatedField<Protocol.Reply> replys, string content, string imagePath, string profile)
				: base(tweetId, publisherId, avatar, avatarStars, nickName, time, likes, type, replys, imagePath)
			{
				ImagePath = imagePath;
				Profile = profile;
			}

			public OfficicalTweetModel(string tweetId, int publisherId, string avatar, int avatarStars, string nickName, long time, RepeatedField<int> likes, TweetType type, List<Reply> replys, string content, string imagePath, string profile)
				: base(tweetId, publisherId, avatar, avatarStars, nickName, time, likes, type, replys, imagePath)
			{
				ImagePath = imagePath;
				Profile = profile;
			}

			public OfficicalTweetModel(OfficeTweet officialTweet)
			{
				TweetId = officialTweet.TweetId;
				int configId = Cfg_OfficialCircle_JsonReader.GetConfigId(officialTweet.PublisherId);
				Cfg_OfficialCircle_JsonData config = Cfg_OfficialCircle_JsonReader.GetConfig(configId);
				if (config != null)
				{
					Time = officialTweet.Time;
					PublisherId = officialTweet.PublisherId;
					NickName = config.speaker;
					Content = config.content;
					Avatar = config.portrait + "_" + config.portraitFrame;
					Likes = officialTweet.Likes;
					Replys = Cfg_OfficialCircle_JsonReader.GetOfficialCommentList(config.groupID, configId);
					Format(ref Replys, officialTweet.Replys);
					Type = TweetType.Text;
					ImagePath = config.image;
					Profile = config.roleDescription;
				}
			}
		}

		public class FightModel : TweetModel
		{
			public FightingADuelModel FightInfo;

			public FightModel(Tweet t)
				: base(t)
			{
				if (t.BattleMsgs != null)
				{
					FightInfo = new FightingADuelModel(t.BattleMsgs);
				}
			}

			public FightModel(string tweetId, int publisherId, string avatar, int avatarStars, string nickName, long time, RepeatedField<int> likes, TweetType type, RepeatedField<Protocol.Reply> replys, string content, FightingADuelModel fightInfo)
				: base(tweetId, publisherId, avatar, avatarStars, nickName, time, likes, type, replys, content)
			{
				FightInfo = fightInfo;
			}

			public FightModel(string tweetId, int publisherId, string avatar, int avatarStars, string nickName, long time, RepeatedField<int> likes, TweetType type, List<Reply> replys, string content, FightingADuelModel fightInfo)
				: base(tweetId, publisherId, avatar, avatarStars, nickName, time, likes, type, replys, content)
			{
				FightInfo = fightInfo;
			}
		}

		public class LineUpModel : TweetModel
		{
			public LineUpModel(Tweet t)
				: base(t)
			{
			}
		}

		public class SwapInfoModel : MomentBaseModel
		{
			public int Status;

			public BagItem PublisherItem;

			public int ReviewerId;

			public BagItem ReviewerItem;

			public string ReviewerNickName;

			public SwapInfoModel(SwapInfo s)
			{
				TweetId = s.TweetId;
				PublisherId = s.PublisherId;
				Avatar = s.Avatar;
				AvatarStars = s.AvatarStars;
				NickName = s.NickName;
				Time = s.Time;
				Status = s.Status;
				PublisherItem = s.PublisherItem;
				ReviewerId = s.ReviewerId;
				ReviewerItem = s.ReviewerItem;
				ReviewerNickName = s.ReviewerNickName;
				Likes = s.Likes;
				Format(ref Replys, s.Replys);
				Type = TweetType.SwqpCard;
			}
		}

		public class FightingADuelModel : MomentBaseModel
		{
			public enum DuelStatus
			{
				Waiting = 1,
				SelectLineup = 2,
				Fighting = 3,
				End = 4
			}

			public int ReviewerId;

			public string ReviewerAvatar;

			public int ReviewerAvatarStars;

			public string ReviewerNickName;

			public RepeatedField<ShowLineupMember> PublisherLineup;

			public RepeatedField<int> PublisherLineupItem;

			public RepeatedField<ShowLineupMember> ReviewerLineup;

			public RepeatedField<int> ReviewerLineupItem;

			// REVIVAL: card frames of the heroes, then of the items (Revival/BattleLog.cs); null = none known
			public int[] PublisherFrames;

			public int[] ReviewerFrames;

			public BattleType BattleType;

			public DuelStatus Status;

			public int Winner;

			public string TVId;

			public string Content;

			public FightingADuelModel(FightingADuel f)
			{
				TweetId = f.TweetId;
				PublisherId = f.PublisherId;
				Avatar = f.Avatar;
				AvatarStars = f.AvatarStars;
				NickName = f.NickName;
				Time = f.Time;
				ReviewerId = f.ReviewerId;
				ReviewerAvatar = f.ReviewerAvatar;
				ReviewerAvatarStars = f.ReviewerAvatarStars;
				ReviewerNickName = f.ReviewerNickName;
				PublisherLineup = f.PublisherLineup;
				PublisherLineupItem = f.PublisherLineupItem;
				ReviewerLineup = f.ReviewerLineup;
				ReviewerLineupItem = f.ReviewerLineupItem;
				BattleType = (BattleType)f.BattleType;
				Status = (DuelStatus)f.Status;
				Winner = f.Winner;
				TVId = f.Tvid;
				Content = f.Content;
				Likes = f.Likes;
				Format(ref Replys, f.Replys);
				Type = ((f.TweetType == 0) ? TweetType.Battle : ((TweetType)f.TweetType));
			}

			public FightingADuelModel(BattleRecord battleRecord, int viewingAngleUserId)
			{
				TweetId = string.Empty;
				Time = battleRecord.Time;
				BattleType = (BattleType)battleRecord.Ty;
				Status = DuelStatus.End;
				Winner = battleRecord.WinnerId;
				TVId = battleRecord.Tvid;
				Type = TweetType.Battle;
				if (battleRecord.Lineups != null && battleRecord.Lineups.Count >= 2)
				{
					int userId = battleRecord.Lineups[0].UserId;
					BattleRecordLineup publisher = battleRecord.Lineups[(userId != viewingAngleUserId) ? 1 : 0];
					BattleRecordLineup reviewer = battleRecord.Lineups[(userId == viewingAngleUserId) ? 1 : 0];
					PublisherId = publisher.UserId;
					Avatar = publisher.Avatar;
					NickName = publisher.NickName;
					Format(ref PublisherLineup, publisher);
					PublisherLineupItem = publisher.ItemIds;
					PublisherFrames = Revival.Game.BattleLog.Frames(publisher);
					ReviewerId = reviewer.UserId;
					ReviewerAvatar = reviewer.Avatar;
					ReviewerNickName = reviewer.NickName;
					Format(ref ReviewerLineup, reviewer);
					ReviewerLineupItem = reviewer.ItemIds;
					ReviewerFrames = Revival.Game.BattleLog.Frames(reviewer);
				}
			}

			public FightingADuelModel(PvpSceneModel pvp)
			{
				int result = 0;
				TweetId = string.Empty;
				Time = Singleton<TimeTools>.Ref().GetServerTime();
				BattleType = pvp.battleType;
				Status = DuelStatus.End;
				Type = TweetType.Battle;
				TVId = pvp.battleID;
				Team myTeam = pvp.GetMyTeam();
				Team otherTeam = pvp.GetOtherTeam();
				if (myTeam != null)
				{
					int.TryParse(myTeam.TeamId, out PublisherId);
					Avatar = myTeam.avatar;
					NickName = myTeam.Nickname;
				}
				else
				{
					Avatar = string.Empty;
					NickName = string.Empty;
				}
				result = 0;
				if (otherTeam != null)
				{
					int.TryParse(otherTeam.TeamId, out result);
				}
				Winner = (pvp.battleResult.IsWin ? PublisherId : result);
				Format(ref PublisherLineup, (myTeam != null) ? myTeam.Roles : null);
				PublisherLineupItem = new RepeatedField<int>();
				if (myTeam != null)
				{
					PublisherLineupItem.AddRange(myTeam.Items);
				}
				ReviewerId = result;
				Game.Model.PVP.Role[] roles;
				if (otherTeam != null)
				{
					ReviewerAvatar = otherTeam.avatar;
					ReviewerNickName = otherTeam.Nickname;
					roles = otherTeam.Roles;
				}
				else
				{
					ReviewerAvatar = string.Empty;
					ReviewerNickName = string.Empty;
					roles = null;
				}
				Format(ref ReviewerLineup, roles);
				ReviewerLineupItem = new RepeatedField<int>();
				// PORT?: the arm64 tests myTeam (not otherTeam) before adding otherTeam.Items; kept as in the original.
				if (myTeam != null)
				{
					ReviewerLineupItem.AddRange(otherTeam.Items);
				}
			}

			public string GenerateALink()
			{
				if (string.IsNullOrEmpty(TVId))
				{
					return string.Empty;
				}
				CardModel cardModel = Singleton<CardModel>.Ref();
				string[] lineUpMemberNames = GetLineUpMemberNames(PublisherLineup);
				RepeatedField<int> publisherLineupItem = PublisherLineupItem;
				string[] lineUpMemberNames2 = GetLineUpMemberNames(ReviewerLineup);
				RepeatedField<int> reviewerLineupItem = ReviewerLineupItem;
				string format = LanguageMgr.LanguageUI("UI_Share_Format");
				object[] array = new object[25];
				array[0] = SecurityTool.Base64.Encrypt(string.Format("{0}:{1}:{2}", PublisherId, TVId, ReviewerId));
				array[1] = Singleton<PlayerModel>.Ref().AccountInfo.nickname;
				array[2] = Singleton<PlayerModel>.Ref().AccountInfo.userId;
				array[3] = NickName;
				array[4] = lineUpMemberNames[0];
				array[5] = lineUpMemberNames[1];
				array[6] = lineUpMemberNames[2];
				array[7] = lineUpMemberNames[3];
				array[8] = lineUpMemberNames[4];
				array[9] = lineUpMemberNames[5];
				array[10] = lineUpMemberNames[6];
				array[11] = lineUpMemberNames[7];
				array[12] = ((publisherLineupItem != null && publisherLineupItem.Count > 0) ? cardModel.GetCardName(publisherLineupItem[0]) : string.Empty);
				array[13] = ((publisherLineupItem != null && publisherLineupItem.Count > 1) ? cardModel.GetCardName(publisherLineupItem[1]) : string.Empty);
				array[14] = ReviewerNickName;
				array[15] = lineUpMemberNames2[0];
				array[16] = lineUpMemberNames2[1];
				array[17] = lineUpMemberNames2[2];
				array[18] = lineUpMemberNames2[3];
				array[19] = lineUpMemberNames2[4];
				array[20] = lineUpMemberNames2[5];
				array[21] = lineUpMemberNames2[6];
				array[22] = lineUpMemberNames2[7];
				array[23] = ((reviewerLineupItem != null && reviewerLineupItem.Count > 0) ? cardModel.GetCardName(reviewerLineupItem[0]) : string.Empty);
				array[24] = ((reviewerLineupItem != null && reviewerLineupItem.Count > 1) ? cardModel.GetCardName(reviewerLineupItem[1]) : string.Empty);
				return string.Format(format, array);
			}

			public static string[] GetLineUpMemberNames(RepeatedField<ShowLineupMember> lineup)
			{
				string[] array = new string[8];
				// <>c.<GetLineUpMemberNames>b__18_0: has no effect in the arm64 (assigns its own parameter).
				Array.ForEach(array, delegate(string m)
				{
					m = string.Empty;
				});
				if (lineup == null || lineup.Count < 1)
				{
					return array;
				}
				CardModel cardModel = Singleton<CardModel>.Ref();
				for (int i = 0; i < lineup.Count; i++)
				{
					ShowLineupMember showLineupMember = lineup[i];
					string cardName = cardModel.GetCardName(showLineupMember.Rolecfgid);
					Cfg_HeroTalent_JsonData config = Cfg_HeroTalent_JsonReader.GetConfig(showLineupMember.TalentId);
					array[i] = cardName + ((config != null) ? string.Format(" [{0}]", config.name) : string.Empty);
					array[i + 4] = cardModel.GetCardName(showLineupMember.EquipId);
				}
				return array;
			}
		}

		public class Moments
		{
			public int PageIndex;

			public int InsertedMsgNum;

			public int DeletedMsgNum;

			public int NewMsgNum;

			private readonly List<MomentBaseModel> _momentList = new List<MomentBaseModel>();

			private int total;

			public int Total
			{
				get
				{
					return InsertedMsgNum + total - DeletedMsgNum;
				}
				set
				{
					total = value;
				}
			}

			public int Count
			{
				get
				{
					if (_momentList == null)
					{
						return 0;
					}
					return _momentList.Count;
				}
			}

			public MomentBaseModel Get(int index)
			{
				if (index >= 0 && index < Count)
				{
					return _momentList[index];
				}
				return null;
			}

			public MomentBaseModel Get(string tweetId)
			{
				return _momentList.Find((MomentBaseModel c) => c.TweetId.Equals(tweetId));
			}

			public int GetMomentListIndex(string tweetId)
			{
				return _momentList.FindIndex((MomentBaseModel c) => c.TweetId.Equals(tweetId));
			}

			public int RemoveReply(string tweetId, string replyId)
			{
				MomentBaseModel momentBaseModel = Get(tweetId);
				if (momentBaseModel == null)
				{
					return -1;
				}
				return momentBaseModel.RemoveIndex(replyId);
			}

			public T[] Match<T>(int count) where T : MomentBaseModel
			{
				if (_momentList == null)
				{
					return null;
				}
				int count2 = _momentList.Count;
				if (count < 1 || count2 < 1)
				{
					return null;
				}
				T[] array = new T[count];
				int num = 0;
				for (int i = 0; i < _momentList.Count; i++)
				{
					MomentBaseModel momentBaseModel = _momentList[i];
					if (momentBaseModel is T)
					{
						array[num++] = momentBaseModel as T;
						if (num >= count)
						{
							break;
						}
					}
				}
				return array;
			}

			public void Set(int pageIndex, int total)
			{
				PageIndex = pageIndex;
				this.total = total;
			}

			public MomentBaseModel Insert(Any any)
			{
				MomentBaseModel momentBaseModel = Parse(any);
				if (momentBaseModel != null)
				{
					_momentList.Insert(0, momentBaseModel);
					InsertedMsgNum++;
				}
				return momentBaseModel;
			}

			public MomentBaseModel Add(Any any)
			{
				MomentBaseModel momentBaseModel = Parse(any);
				if (momentBaseModel != null)
				{
					_momentList.Add(momentBaseModel);
				}
				return momentBaseModel;
			}

			public void Add(RepeatedField<Any> twitters)
			{
				if (twitters.Count < 1)
				{
					return;
				}
				foreach (Any twitter in twitters)
				{
					MomentBaseModel momentBaseModel = Parse(twitter);
					if (momentBaseModel != null)
					{
						_momentList.Add(momentBaseModel);
					}
				}
			}

			public void Remove(string tweetId)
			{
				for (int i = 0; i < Count; i++)
				{
					if (_momentList[i].TweetId.Equals(tweetId))
					{
						_momentList.RemoveAt(i);
						DeletedMsgNum++;
						break;
					}
				}
			}

			public MomentBaseModel Update(Any any)
			{
				MomentBaseModel momentBaseModel = Parse(any);
				if (momentBaseModel != null)
				{
					for (int i = 0; i < Count; i++)
					{
						if (_momentList[i].TweetId.Equals(momentBaseModel.TweetId))
						{
							_momentList[i] = momentBaseModel;
							break;
						}
					}
				}
				return momentBaseModel;
			}

			public static bool IsMyMoment(Any any)
			{
				MomentBaseModel momentBaseModel = Parse(any);
				if (momentBaseModel == null)
				{
					return false;
				}
				return momentBaseModel.PublisherId == Singleton<PlayerModel>.Ref().AccountInfo.userId;
			}

			public void Parse(RepeatedField<Any> twitters)
			{
				_momentList.Clear();
				InsertedMsgNum = 0;
				DeletedMsgNum = 0;
				NewMsgNum = 0;
				Add(twitters);
			}

			private static MomentBaseModel Parse(Any any)
			{
				if (any == null)
				{
					return null;
				}
				if (any.Is(Tweet.Descriptor))
				{
					return Parse(any.Unpack<Tweet>());
				}
				if (any.Is(SwapInfo.Descriptor))
				{
					return new SwapInfoModel(any.Unpack<SwapInfo>());
				}
				if (any.Is(FightingADuel.Descriptor))
				{
					FightingADuelModel fightingADuelModel = new FightingADuelModel(any.Unpack<FightingADuel>());
					return new FightModel(fightingADuelModel.TweetId, fightingADuelModel.PublisherId, fightingADuelModel.Avatar, fightingADuelModel.AvatarStars, fightingADuelModel.NickName, fightingADuelModel.Time, fightingADuelModel.Likes, fightingADuelModel.Type, fightingADuelModel.Replys, fightingADuelModel.Content, fightingADuelModel);
				}
				if (any.Is(OfficeTweet.Descriptor))
				{
					return new OfficicalTweetModel(any.Unpack<OfficeTweet>());
				}
				return null;
			}

			private static MomentBaseModel Parse(Tweet tweet)
			{
				switch ((TweetType)tweet.TweetType)
				{
				case TweetType.Battle:
				case TweetType.QeiCuo:
					return new FightModel(tweet);
				case TweetType.LineUp:
					return new LineUpModel(tweet);
				default:
					return new TweetModel(tweet);
				}
			}

			public void Clear()
			{
				PageIndex = 0;
				InsertedMsgNum = 0;
				DeletedMsgNum = 0;
				total = 0;
				_momentList.Clear();
			}
		}

		public class CardExchangeData
		{
			public class ExchangeRecord
			{
				public string Id;

				public long Time;

				public int FriendId;

				public string NickName;

				public int MyCardItemId;

				public int TargetItemId;

				public int Status;

				public int Rarity;

				public ExchangeRecord(SwapInfo s)
				{
					Id = s.TweetId;
					Time = s.Time;
					Status = s.Status;
					int userId = Singleton<PlayerModel>.Ref().AccountInfo.userId;
					if (userId == s.PublisherId)
					{
						FriendId = s.ReviewerId;
						NickName = s.ReviewerNickName;
						MyCardItemId = ((s.PublisherItem != null) ? s.PublisherItem.Itemid : 0);
						TargetItemId = ((s.ReviewerItem != null) ? s.ReviewerItem.Itemid : 0);
					}
					else
					{
						FriendId = s.PublisherId;
						NickName = s.NickName;
						MyCardItemId = ((s.ReviewerItem != null) ? s.ReviewerItem.Itemid : 0);
						TargetItemId = ((s.PublisherItem != null) ? s.PublisherItem.Itemid : 0);
					}
					Rarity = Singleton<CardModel>.Ref().GetCardRarity(MyCardItemId);
				}

				public ExchangeRecord(SwapInfoModel s)
				{
					Id = s.TweetId;
					Time = s.Time;
					Status = s.Status;
					if (Singleton<PlayerModel>.Ref().AccountInfo.userId == s.PublisherId)
					{
						FriendId = s.ReviewerId;
						NickName = s.ReviewerNickName;
						MyCardItemId = ((s.PublisherItem != null) ? s.PublisherItem.Itemid : 0);
						TargetItemId = ((s.ReviewerItem != null) ? s.ReviewerItem.Itemid : 0);
					}
					else
					{
						FriendId = s.PublisherId;
						NickName = s.NickName;
						MyCardItemId = ((s.ReviewerItem != null) ? s.ReviewerItem.Itemid : 0);
						TargetItemId = ((s.PublisherItem != null) ? s.PublisherItem.Itemid : 0);
					}
					Rarity = Singleton<CardModel>.Ref().GetCardRarity(MyCardItemId);
				}
			}

			public enum State
			{
				SelectTarget = 0,
				SelectMycard = 1
			}

			public State ExchangeState;

			public CardModel.BaseCard TargetCard;

			public int SelectedCardId;

			private const string FriendMoments = "FriendMoments";

			private string _exchangeNumConfig = string.Empty;

			private List<CardModel.BaseCard> _cardList;

			private List<ExchangeRecord> _onGoingExchangeList = new List<ExchangeRecord>();

			private List<ExchangeRecord> _exchangeHistoryList;

			public List<ExchangeRecord> OnGoingExchangeList
			{
				get
				{
					return _onGoingExchangeList;
				}
			}

			public List<ExchangeRecord> ExchangeHistoryList
			{
				get
				{
					return _exchangeHistoryList;
				}
			}

			public List<CardModel.BaseCard> CardList
			{
				get
				{
					return _cardList;
				}
			}

			public List<CardModel.BaseCard> GetCardList(bool includeUnactive, HeroType[] heroTypes, bool includeEquip, int filterRare = -1, int filterId = -1, bool checkNum = false, bool limitMaxLevel = false)
			{
				CardModel cardModel = Singleton<CardModel>.Ref();
				if (includeEquip)
				{
					CardModel.CardItemType[] cardItemTypes = new CardModel.CardItemType[1] { CardModel.CardItemType.EquipCard };
					_cardList = cardModel.Query("FriendMoments", includeUnactive, heroTypes, cardItemTypes);
				}
				else
				{
					_cardList = cardModel.Query("FriendMoments", includeUnactive, heroTypes);
				}
				// PORT?: filterRare only gates the reordering below (it is never compared with a card's rarity in the arm64).
				if (filterRare >= 1)
				{
					int num = _cardList.Count;
					if (num >= 1)
					{
						int i = 0;
						int num2 = 0;
						while (i < num)
						{
							CardModel.BaseCard baseCard = _cardList[i];
							int id = baseCard.id;
							_cardList.RemoveAt(i);
							if (id != filterId)
							{
								int num3 = (checkNum ? GetExchangedCardNum(baseCard.rare) : 0);
								ItemModel.Item item = Singleton<ItemModel>.Ref().GetItem(baseCard);
								if (((item != null) ? item.num : 0) >= num3 && (!limitMaxLevel || !baseCard.IsMaxLevel))
								{
									_cardList.Insert(num2, baseCard);
									num2++;
									i++;
									continue;
								}
								_cardList.Add(baseCard);
							}
							num--;
						}
					}
				}
				return _cardList;
			}

			public int GetExchangedCardNum(int rare)
			{
				int result = 0;
				if (rare < 1)
				{
					return 0;
				}
				if (string.IsNullOrEmpty(_exchangeNumConfig))
				{
					Cfg_GlobalConfig_JsonData globalConfig = LoadConfigMgr.GetGlobalConfig("friendCardChangeNum");
					if (globalConfig != null)
					{
						_exchangeNumConfig = globalConfig.value;
					}
				}
				if (string.IsNullOrEmpty(_exchangeNumConfig))
				{
					return 0;
				}
				string[] array = _exchangeNumConfig.Split(';');
				if (array.Length < rare)
				{
					return 0;
				}
				int.TryParse(array[rare - 1], out result);
				return result;
			}

			public bool CheckIfCanSelect(CardModel.BaseCard card)
			{
				if (ExchangeState != State.SelectTarget && TargetCard != null)
				{
					if (card == null)
					{
						return false;
					}
					ItemModel.Item item = Singleton<ItemModel>.Ref().GetItem(card);
					return ((item != null) ? item.num : 0) >= GetExchangedCardNum(card.rare);
				}
				if (card == null)
				{
					return false;
				}
				return card.active;
			}

			public bool CheckIfSelected(int id)
			{
				return SelectedCardId == id;
			}

			public void Insert(SwapInfoModel s)
			{
				if (s != null)
				{
					int userId = Singleton<PlayerModel>.Ref().AccountInfo.userId;
					if (s.PublisherId == userId || s.ReviewerId == userId)
					{
						if (_exchangeHistoryList == null)
						{
							_exchangeHistoryList = new List<ExchangeRecord>();
						}
						Remove(s.TweetId);
						_exchangeHistoryList.Insert(0, new ExchangeRecord(s));
					}
				}
			}

			public void Remove(string swapId)
			{
				if (_onGoingExchangeList != null)
				{
					_onGoingExchangeList.RemoveAll((ExchangeRecord e) => e.Id != null && e.Id.Equals(swapId));
				}
				if (_exchangeHistoryList != null)
				{
					_exchangeHistoryList.RemoveAll((ExchangeRecord e) => e.Id != null && e.Id.Equals(swapId));
				}
			}

			public void UpdateStatus(string swapId, int status = 2)
			{
				ExchangeRecord exchangeRecord = _exchangeHistoryList.Find((ExchangeRecord e) => e.Id != null && e.Id.Equals(swapId));
				if (exchangeRecord != null)
				{
					exchangeRecord.Status = status;
				}
				if (_onGoingExchangeList != null)
				{
					_onGoingExchangeList.RemoveAll((ExchangeRecord e) => e.Id != null && e.Id.Equals(swapId));
				}
			}

			public bool HasUncollectedCard()
			{
				if (_exchangeHistoryList == null)
				{
					return false;
				}
				return _exchangeHistoryList.Exists((ExchangeRecord e) => e.Status == 1);
			}

			public bool HasOngoingExchange()
			{
				if (_onGoingExchangeList != null)
				{
					return _onGoingExchangeList.Count > 0;
				}
				return false;
			}

			public bool HasOngoingExchange(int rarity)
			{
				if (_onGoingExchangeList == null)
				{
					return false;
				}
				return _onGoingExchangeList.Exists((ExchangeRecord e) => e.Rarity == rarity);
			}

			public void UpdateOngoingExchange(SwapInfo swap)
			{
				if (swap != null && !string.IsNullOrEmpty(swap.TweetId))
				{
					int num = _onGoingExchangeList.FindIndex((ExchangeRecord e) => swap.TweetId.Equals(e.Id));
					if (num != -1)
					{
						_onGoingExchangeList.RemoveAt(num);
					}
					else
					{
						_onGoingExchangeList.Add(new ExchangeRecord(swap));
					}
				}
			}

			public void Parse(RepeatedField<SwapInfo> swaps)
			{
				if (swaps == null || swaps.Count < 1)
				{
					return;
				}
				if (_exchangeHistoryList == null)
				{
					_exchangeHistoryList = new List<ExchangeRecord>(swaps.Count);
				}
				_onGoingExchangeList.Clear();
				_exchangeHistoryList.Clear();
				foreach (SwapInfo swap in swaps)
				{
					ExchangeRecord exchangeRecord = new ExchangeRecord(swap);
					if (exchangeRecord.Status != 0)
					{
						_exchangeHistoryList.Add(exchangeRecord);
					}
					else
					{
						_onGoingExchangeList.Add(exchangeRecord);
					}
				}
				_exchangeHistoryList.Sort((ExchangeRecord a, ExchangeRecord b) => -a.Time.CompareTo(b.Time));
			}

			public void Clear()
			{
				Singleton<CardModel>.Ref().ClearQueryResult("FriendMoments");
				_cardList = null;
				TargetCard = null;
				SelectedCardId = 0;
				_exchangeNumConfig = string.Empty;
			}

			public int GetCardExchangeLeftCount()
			{
				return Math.Max(GetCardExchangeLimitCount() - Singleton<PlayerModel>.Ref().GetCardExchangeCount(), 0);
			}

			public int GetCardExchangeLeftCount(int rarity)
			{
				if (rarity < 1)
				{
					return 0;
				}
				int cardExchangeLimitCount = GetCardExchangeLimitCount(rarity);
				int cardExchangeCount = Singleton<PlayerModel>.Ref().GetCardExchangeCount(rarity);
				return Math.Max(cardExchangeLimitCount - cardExchangeCount, 0);
			}

			/// <summary>REVIVAL: whether today's trade offers of this rarity are used up (the server's count, until its NextTime).</summary>
			public bool NoOffersLeft(int rarity)
			{
				string key = rarity == 1 ? "friendCopperCardExchangeCount" : rarity == 2 ? "friendSilverCardExchangeCount" : "friendGoldCardExchangeCount";
				PlayerModel.CoolDown cool = Singleton<PlayerModel>.Ref().GetCoolDownByKey(key);
				return cool != null && cool.nextTime > Singleton<TimeTools>.Ref().GetServerTime() && GetCardExchangeLeftCount(rarity) < 1;
			}

			public static int GetCardExchangeLimitCount()
			{
				return 1;
			}

			public int GetCardExchangeLimitCount(int rarity)
			{
				int result = 0;
				string text;
				switch (rarity)
				{
				case 1:
					text = "friendCopperCardExchangeCount";
					break;
				case 2:
					text = "friendSilverCardExchangeCount";
					break;
				case 3:
					text = "friendGoldCardExchangeCount";
					break;
				default:
					text = string.Empty;
					break;
				}
				if (string.IsNullOrEmpty(text))
				{
					return 0;
				}
				int.TryParse(LoadConfigMgr.GetGlobalConfig(text).value, out result);
				return result;
			}
		}

		public class FightingADuelData
		{
			public long TimeTicks;

			public FightingADuelModel Current;

			private string _id;

			public string Id
			{
				get
				{
					return _id ?? string.Empty;
				}
				set
				{
					_id = value;
				}
			}

			public void SetLaunchData(string id, int time)
			{
				_id = id;
				TimeTicks = time;
			}

			public void Parse(RepeatedField<FightingADuel> fightings)
			{
				if (fightings == null || fightings.Count < 1)
				{
					return;
				}
				foreach (FightingADuel fighting in fightings)
				{
					if (fighting.Status == 1 || fighting.Status == 2)
					{
						Current = new FightingADuelModel(fighting);
						Singleton<FriendController>.Ref().OnReq1955(Current.TweetId);
						break;
					}
				}
			}

			public void Clear()
			{
				TimeTicks = 0L;
				Current = null;
				_id = string.Empty;
			}
		}

		private Moments[] MomentsArr;

		public CardExchangeData CardExchangeModel = new CardExchangeData();

		public FightingADuelData FightingOneDuel = new FightingADuelData();

		public MomentModel()
		{
			MomentsArr = new Moments[5];
			for (int i = 0; i < 5; i++)
			{
				MomentsArr[i] = new Moments();
			}
		}

		public Moments Get(CircleType type)
		{
			return MomentsArr[(int)type];
		}

		public T[] Match<T>(CircleType type, int count) where T : MomentBaseModel
		{
			Moments moments = Get(type);
			if (moments == null)
			{
				return null;
			}
			return moments.Match<T>(count);
		}

		public void Set(int pageIndex, int total, CircleType type)
		{
			Moments moments = Get(type);
			if (moments != null)
			{
				moments.Set(pageIndex, total);
			}
		}

		public MomentBaseModel Insert(Any any, CircleType type)
		{
			Moments moments = Get(type);
			if (moments == null)
			{
				return null;
			}
			return moments.Insert(any);
		}

		public MomentBaseModel Add(Any any, CircleType type)
		{
			Moments moments = Get(type);
			if (moments == null)
			{
				return null;
			}
			return moments.Add(any);
		}

		public void Add(RepeatedField<Any> twitters, CircleType type)
		{
			Moments moments = Get(type);
			if (moments != null)
			{
				moments.Add(twitters);
			}
		}

		public void Remove(string tweetId, CircleType type)
		{
			Moments moments = Get(type);
			if (moments != null)
			{
				moments.Remove(tweetId);
			}
		}

		public void Remove(string tweetId)
		{
			Array.ForEach(MomentsArr, delegate(Moments m)
			{
				if (m != null)
				{
					m.Remove(tweetId);
				}
			});
		}

		public int RemoveReply(string tweetId, CircleType type, string replyId)
		{
			Moments moments = Get(type);
			if (moments == null)
			{
				return -1;
			}
			return moments.RemoveReply(tweetId, replyId);
		}

		public MomentBaseModel Update(Any any, CircleType type)
		{
			Moments moments = Get(type);
			if (moments == null)
			{
				return null;
			}
			return moments.Update(any);
		}

		public int AddNewMsg(CircleType type)
		{
			Moments moments = Get(type);
			if (moments == null)
			{
				return 0;
			}
			return ++moments.NewMsgNum;
		}

		public void Parse(RepeatedField<Any> twitters, CircleType type)
		{
			Moments moments = Get(type);
			if (moments != null)
			{
				moments.Parse(twitters);
			}
		}

		public int GetRedPointNum()
		{
			if (Array.Exists(MomentsArr, (Moments m) => m != null && m.NewMsgNum > 0))
			{
				return 1;
			}
			return Singleton<RedPointModel>.Ref().GetRedPointNumByRedPosType(RedPosType.Officered);
		}

		public void Clear()
		{
			Array.ForEach(MomentsArr, delegate(Moments m)
			{
				m.Clear();
				m.NewMsgNum = 0;
			});
			CardExchangeModel.Clear();
			if (CardExchangeModel.OnGoingExchangeList != null)
			{
				CardExchangeModel.OnGoingExchangeList.Clear();
			}
			if (CardExchangeModel.ExchangeHistoryList != null)
			{
				CardExchangeModel.ExchangeHistoryList.Clear();
			}
			FightingOneDuel.Clear();
		}

		public static void Format(ref RepeatedField<ShowLineupMember> lineupMembers, BattleRecordLineup recordLineup)
		{
			if (lineupMembers == null)
			{
				lineupMembers = new RepeatedField<ShowLineupMember>();
			}
			for (int i = 0; i < recordLineup.RoleIds.Count; i++)
			{
				ShowLineupMember lineupM = new ShowLineupMember();
				lineupM.Rolecfgid = recordLineup.RoleIds[i];
				int talentId = 0;
				if (recordLineup.HeroTalents != null)
				{
					HeroTalent heroTalent = Utility.Find(recordLineup.HeroTalents, (HeroTalent t) => t != null && t.HeroId == lineupM.Rolecfgid);
					talentId = ((heroTalent != null) ? heroTalent.TalentId : 0);
				}
				lineupM.TalentId = talentId;
				lineupM.Skin = Revival.Game.BattleLog.Skin(recordLineup, i);   // REVIVAL
				lineupM.EquipId = ((i < recordLineup.EquipIds.Count) ? recordLineup.EquipIds[i] : 0);
				lineupMembers.Add(lineupM);
			}
		}

		public static void Format(ref RepeatedField<ShowLineupMember> lineupMembers, Game.Model.PVP.Role[] roles)
		{
			if (lineupMembers == null)
			{
				lineupMembers = new RepeatedField<ShowLineupMember>();
			}
			if (roles == null || roles.Length < 1)
			{
				return;
			}
			for (int i = 0; i < roles.Length; i++)
			{
				Game.Model.PVP.Role role = roles[i];
				ShowLineupMember showLineupMember = new ShowLineupMember();
				showLineupMember.Rolecfgid = role.Id;
				showLineupMember.TalentId = role.TalentID;
				showLineupMember.Skin = role.SkinID;   // REVIVAL
				CardModel.EquipCard equipCard = role.HaveEquip();
				showLineupMember.EquipId = ((equipCard != null) ? equipCard.id : 0);
				lineupMembers.Add(showLineupMember);
			}
		}

		public static void Format(ref List<Reply> replyList, RepeatedField<Protocol.Reply> replies)
		{
			if (replyList == null)
			{
				replyList = new List<Reply>();
			}
			if (replies == null || replies.Count < 1)
			{
				return;
			}
			for (int i = 0; i < replies.Count; i++)
			{
				replyList.Add(new Reply(replies[i]));
			}
		}
	}
}
