// Ported from the 2.1 arm64 IL2CPP code (Game.UI.Logic.UIFriendGroupMomentReplyItem incl. <SetAtPlayerNameRootPos>d__19
// and the OnItemClicked lambda). All ported.
using System.Collections;
using System.Text;
using Game.Config;
using Game.Controller;
using Game.Manager;
using Game.Model;
using Protocol;
using Tools;
using UnityEngine;
using UnityEngine.UI;

namespace Game.UI.Logic
{
	public class UIFriendGroupMomentReplyItem : RecycleAsset
	{
		public Text ContentTxt;

		[HideInInspector]
		public string TweetId = string.Empty;

		[HideInInspector]
		public int PublisherId;

		[HideInInspector]
		public TweetType TweetType;

		[HideInInspector]
		public MomentModel.CircleType CircleType;

		public RectTransform PlayerNameRoot;

		public RectTransform PlayerAtNameRoot;

		private PlayerNameBase _playerNameBase;

		public PlayerNameBase _atPlayerNameBase;

		private MomentModel.Reply _reply;

		public MomentModel.Reply Reply
		{
			get
			{
				return _reply;
			}
			set
			{
				OnReleasePlayerName(ref _playerNameBase);
				OnReleasePlayerName(ref _atPlayerNameBase);
				_reply = value;
				InitUI();
			}
		}

		private void OnResetUI()
		{
			OnReleasePlayerName(ref _playerNameBase);
			OnReleasePlayerName(ref _atPlayerNameBase);
		}

		private void OnDestroy()
		{
			OnReleasePlayerName(ref _playerNameBase);
			OnReleasePlayerName(ref _atPlayerNameBase);
		}

		public override void OnRecycle()
		{
			base.OnRecycle();
		}

		private void InitUI()
		{
			if (_reply == null)
			{
				return;
			}
			CreatePlayerName(ref _playerNameBase, PlayerNameRoot, UIFriendGroupMomentItemBase.GetNickNameById(_reply.ReviewerId, _reply.NickName), _reply.ReviewerId);
			UITools.ForceRebuildLayoutImmediate(PlayerNameRoot);
			if (_reply.AtId >= 1)
			{
				CreatePlayerName(ref _atPlayerNameBase, PlayerAtNameRoot, UIFriendGroupMomentItemBase.GetNickNameById(_reply.AtId, _reply.AtNickName), _reply.AtId);
				UITools.ForceRebuildLayoutImmediate(PlayerAtNameRoot);
			}
			SetContentTxt();
			if (base.isActiveAndEnabled)
			{
				StartCoroutine(SetAtPlayerNameRootPos());
			}
		}

		private string GetNameEmptySpace(PlayerNameBase playerNameBase)
		{
			StringBuilder stringBuilder = new StringBuilder();
			if (playerNameBase != null && playerNameBase.PlayerNameData != null)
			{
				if (playerNameBase.PlayerNameData.battlePassFlag)
				{
					stringBuilder.Append("      ");
				}
				if (playerNameBase.PlayerNameData.attentionFlag)
				{
					stringBuilder.Append("      ");
				}
				// REVIVAL: || HasBadge: a name badge sits on the same icon (Revival.Game.NameBadges); original: Official only
				if (playerNameBase.PlayName.Official || playerNameBase.PlayName.HasBadge)
				{
					stringBuilder.Append("      ");
				}
			}
			return stringBuilder.ToString();
		}

		public void SetContentTxt()
		{
			string nickNameById = UIFriendGroupMomentItemBase.GetNickNameById(_reply.ReviewerId, _reply.NickName);
			string text = string.Format("<color=#421B0A00>{0}{1}</color>：{2}", nickNameById, GetNameEmptySpace(_playerNameBase), _reply.ReviewerContent);
			if (_reply.AtId >= 1)
			{
				text = string.Format(LanguageMgr.LanguageUI("UI_Lobby_FriendGroup_Moments_Prefab_6"), nickNameById, GetNameEmptySpace(_playerNameBase), UIFriendGroupMomentItemBase.GetNickNameById(_reply.AtId, _reply.AtNickName), GetNameEmptySpace(_atPlayerNameBase), _reply.ReviewerContent);
			}
			ContentTxt.text = text;
		}

		private IEnumerator SetAtPlayerNameRootPos()
		{
			yield return new WaitForEndOfFrame();
			if (_reply != null && _reply.AtId >= 1 && _playerNameBase != null && _playerNameBase.PlayName != null && PlayerAtNameRoot != null)
			{
				RectTransform component = _playerNameBase.PlayName.transform.GetComponent<RectTransform>();
				int num = Utility.CalculatePlaces(LanguageMgr.Language("UI_Lobby_FriendGroup_Moments_Prefab_54"));
				int fontSize = ContentTxt.fontSize;
				float num2 = (float)num * 0.5f * (float)fontSize + (float)(LanguageMgr.WordsHaveSpaces() ? (-fontSize) : fontSize) * 0.5f;
				Vector2 sizeDelta = component.sizeDelta;
				Vector3 localPosition = PlayerNameRoot.transform.localPosition;
				PlayerAtNameRoot.localPosition = new Vector3(num2 + sizeDelta.x, localPosition.y, 0f);
			}
		}

		protected virtual bool IsInteractionForbbidden()
		{
			return false;
		}

		public void OnItemClicked()
		{
			if (IsInteractionForbbidden())
			{
				return;
			}
			if (_reply.ReviewerId == Singleton<PlayerModel>.Ref().AccountInfo.userId)
			{
				UITools.ShowConfirm(LanguageMgr.LanguageUI("system_1"), LanguageMgr.LanguageUI("UI_Lobby_FriendGroup_Moments_Prefab_27"), LanguageMgr.LanguageUI("system_11"), delegate
				{
					Singleton<FriendController>.Ref().OnReq1937(TweetId, _reply.ReplyId, PublisherId, TweetType, CircleType, null);
					ToastManage.MakeUIText(LanguageMgr.LanguageUI("UI_Lobby_FriendGroup_Moments_Prefab_28"));
				}, null, null, "");
			}
			else
			{
				UIFriendGroupMomentItemBase.ShowMomentReplyLayer(TweetId, PublisherId, _reply.Avatar, UIFriendGroupMomentItemBase.GetNickNameById(_reply.ReviewerId, _reply.NickName), _reply.ReviewerContent, TweetType, CircleType, _reply.ReviewerId);
			}
		}

		private void CreatePlayerName(ref PlayerNameBase playerNameBase, Transform root, string name, int userId)
		{
			PlayerNameFactory.OnCreatePlayerName(ref playerNameBase, root, name, userId, 18, "#421B0A");
			Revival.Game.ProfileTap.Attach(playerNameBase, userId, base.transform);   // REVIVAL: a tap opens the profile (the rest of the row still answers the reply)
			if (playerNameBase != null && playerNameBase.PlayName != null)
			{
				playerNameBase.PlayName.Official = Cfg_OfficialCircle_JsonReader.IsOfficial(userId);
			}
		}

		private void OnReleasePlayerName(ref PlayerNameBase playerNameBase)
		{
			PlayerNameFactory.OnReleasePlayerName(ref playerNameBase);
			playerNameBase = null;
		}
	}
}
