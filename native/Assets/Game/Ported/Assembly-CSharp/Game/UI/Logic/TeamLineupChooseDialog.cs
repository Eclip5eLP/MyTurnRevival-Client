// Ported from the 2.1 arm64 build (Game.UI.Logic.TeamLineupChooseDialog incl. <>c__DisplayClass50_0). All methods
// ported, incl. the .ctor field initializers.
// REVIVAL: GetTitleName says "Ranked mode" for the Standard deck chooser while Ranked is picked (Revival.Game.RankedMode).
using Tools;
using System;
using System.Collections.Generic;
using Game.Controller;
using Game.Manager;
using Game.Manager.RedMgr;
using Game.Model;
using Game.UI.UIMgr;
using UnityEngine;
using UnityEngine.UI;

namespace Game.UI.Logic
{
	public class TeamLineupChooseDialog : BaseLayer
	{
		public RectTransform TopRoot;

		public Image ImgBackground;

		public Text TxtLineUpTitle;

		public Text TxtFight;

		public Button BtnFight;

		public Button BtnEditCard;

		public Button BtnEditSkin;

		public Toggle[] Toggles;

		public Vector2 HeroTalentPosOffset = Vector2.zero;

		public RectTransform[] BoxHeros;

		public RectTransform[] BoxEquips;

		public RectTransform[] BoxItems;

		public TeamLineupButton[] LineUpBtns;

		private UIMainUITopBars _topBars;

		private TeamLineupModel _teamLineupModel;

		private CardModel _cardModel;

		private string[] _colorAry = new string[2] { "#562606", "#c68451" };

		private bool _isAutoTouchToggle = true;

		private int _battleType = 1;

		private int _selectToggleIndex;

		private int _toggleSelectIndex = -1;

		private TeamLineupModel.TeamLineupChooseType _titleType;

		private Action _action;

		private Action _cancelAction;

		private string _titileName = "";

		private UITeamLineupTalent teamLineupTalent;

		private const string BACKGROUDN_PATH = "SglPic_ChooseLineupBG";

		private const float deltaTime = 1f;

		private float clickTime;

		public void Awake()
		{
			_teamLineupModel = Singleton<TeamLineupModel>.Ref();
			_cardModel = Singleton<CardModel>.Ref();
			teamLineupTalent = new UITeamLineupTalent();
			SetBackground();
		}

		public override void OnEnter(Intent intent)
		{
			base.OnEnter(intent);
			_titleType = (TeamLineupModel.TeamLineupChooseType)intent.GetExtras().GetInt("enterType");
			_action = intent.GetExtras().GetObject("action") as Action;
			_cancelAction = intent.GetExtras().GetObject("cancel") as Action;
			_titileName = intent.GetExtras().GetString("titileName");
			Singleton<PlayerController>.Ref().OnReq1605(Constant.EnumGameModelType.ChangeLineup);
			FullUI();
		}

		public override void OnResume()
		{
			base.OnResume();
			clickTime = 0f;
			Singleton<PlayerController>.Ref().OnReq1605(Constant.EnumGameModelType.ChangeLineup);
		}

		public override void OnExit()
		{
			base.OnExit();
			_action = null;
			_cancelAction = null;
			_toggleSelectIndex = -1;
		}

		protected override void OnDestroy()
		{
			base.OnDestroy();
			if (_topBars != null)
			{
				_topBars.DoRecycle();
				_topBars = null;
			}
			ClearTeamLineup(BoxHeros);
			ClearTeamLineup(BoxEquips);
			ClearTeamLineup(BoxItems);
			BoxEquips = null;
			BoxItems = null;
			BoxHeros = null;
		}

		private void FullUI()
		{
			if (_topBars == null)
			{
				_topBars = UILobbyMainUILayer.CreateUITopBars(this, TopRoot.transform, GetTitleName(), (UIMainUITopBars.StateMask)72, null, OnViewWillDismiss);
			}
			RefreshLineup();
			ShowButton();
			SetLineUpBtnBattleType();
		}

		private void OnViewWillDismiss()
		{
			Intent curLayerIntent = LayerManager.GetCurLayerIntent();
			if (curLayerIntent.LayerType != null && curLayerIntent.LayerType == LayerType.UI_Tutorial_Prefab)
			{
				Singleton<TutorialController>.Ref().CloseTutorial(false);
			}
			if (_cancelAction != null)
			{
				_cancelAction();
			}
			else
			{
				OnCloseLayer();
			}
		}

		private void SetLineUpBtnBattleType()
		{
			for (int i = 0; i < LineUpBtns.Length; i++)
			{
				LineUpBtns[i].SetBattleType(_titleType);
			}
		}

		private void Start()
		{
			CheckResetTeamLineup();
		}

		private void CheckResetTeamLineup()
		{
			if (!Singleton<ActiveTaskModel>.Ref().curActive.pState)
			{
				int id = _teamLineupModel.GetCurTeamLineup().id;
				if (id == 5 || id == 6)
				{
					Toggles[0].isOn = true;
				}
			}
		}

		private void ShowButton()
		{
			TeamLineupModel.TeamLineupChooseType titleType = _titleType;
			BtnFight.gameObject.SetActive(_action != null);
			BtnEditCard.gameObject.SetActive(titleType != TeamLineupModel.TeamLineupChooseType.Exchange);
			BtnEditSkin.gameObject.SetActive(titleType != TeamLineupModel.TeamLineupChooseType.Exchange);
			if (titleType != TeamLineupModel.TeamLineupChooseType.Exchange)
			{
				Singleton<TutorialController>.Ref().CheckTriggerTutorial(TutorialController.TutorialType.EditLineup, "");
			}
			TxtFight.text = LanguageMgr.LanguageUI((_titleType == TeamLineupModel.TeamLineupChooseType.Collect) ? "UI_TeamLineup_Prictice" : "UI_TeamLineup_Fight");
		}

		private string GetTitleName()
		{
			switch (_titleType)
			{
			case TeamLineupModel.TeamLineupChooseType.PreGroup:
				// REVIVAL: a caller's own title (the boss battle, Revival.Game.BossDeck)
				if (!string.IsNullOrEmpty(_titileName))
				{
					return _titileName;
				}
				// REVIVAL: "Ranked mode" while Ranked is picked (the Standard lobby's deck chooser)
				if (Revival.Game.RankedMode.IsRanked)
				{
					return Revival.Game.RankedTexts.RankedModeTitle;
				}
				return LanguageMgr.LanguageUI("UI_TeamLineup_PreGroup");
			case TeamLineupModel.TeamLineupChooseType.Peak:
				return LanguageMgr.LanguageUI("UI_TeamLineup_Peak");
			case TeamLineupModel.TeamLineupChooseType.Collect:
				return LanguageMgr.LanguageUI("UI_TeamLineup_Collect");
			case TeamLineupModel.TeamLineupChooseType.Exchange:
				return LanguageMgr.LanguageUI("UI_TeamLineup_Exchange");
			case TeamLineupModel.TeamLineupChooseType.TrialLevel:
				return _titileName;
			default:
				return "";
			}
		}

		private void SetBackground()
		{
			if (ImgBackground != null)
			{
				ImgBackground.sprite = AssetBundleManager.Instance.LoadAsset<Sprite>(LoadConfigMgr.GetResourceCode(BACKGROUDN_PATH));
			}
		}

		private void ResetToggles()
		{
			for (int i = 0; i < Toggles.Length; i++)
			{
				Toggles[i].isOn = false;
			}
		}

		private void RefreshLineup()
		{
			InitLineup();
			ResetToggles();
			_isAutoTouchToggle = true;
			_selectToggleIndex = _teamLineupModel.GetCurTeamLineup().id;
			Toggles[_selectToggleIndex].isOn = true;
		}

		private void ClearTeamLineup(RectTransform[] panels)
		{
			for (int i = 0; i < panels.Length; i++)
			{
				CommonCardItem componentInChildren = panels[i].GetComponentInChildren<CommonCardItem>();
				if (componentInChildren != null)
				{
					componentInChildren.DoRecycle();
				}
			}
		}

		private void InitLineup()
		{
			ClearTeamLineup(BoxHeros);
			ClearTeamLineup(BoxEquips);
			ClearTeamLineup(BoxItems);
			TeamLineupModel.TeamLineup curTeamLineup = _teamLineupModel.GetCurTeamLineup();
			if (curTeamLineup == null)
			{
				return;
			}
			Debug.LogWarning(string.Format("InitLineup {0}", curTeamLineup.teamLineupMembers[0].talentID));
			List<int> itemIDs = curTeamLineup.itemIDs;
			for (int i = 0; i < itemIDs.Count; i++)
			{
				if (itemIDs[i] != 0)
				{
					CommonCardItem commonCardItem = UxShareManager.CreateShareUI<CommonCardItem>("CommonCardItem", BoxItems[i]);
					commonCardItem.Init(itemIDs[i], -1, -1, -1, -1);
					commonCardItem.ShowTaskImg();
					commonCardItem.transform.localScale = Vector3.one;
					commonCardItem.SetClickAction(OnLongClick);
					commonCardItem.SetLongClickAction(OnLongClick);
				}
			}
			for (int num = curTeamLineup.teamLineupMembers.Count - 1; num >= 0; num--)
			{
				if (!string.IsNullOrEmpty(curTeamLineup.teamLineupMembers[num].roleUid))
				{
					CommonCardItem commonCardItem2 = UxShareManager.CreateShareUI<CommonCardItem>("CommonCardItem", BoxHeros[num]);
					commonCardItem2.Init(curTeamLineup.teamLineupMembers[num].roleUid, -1, -1, -1);
					commonCardItem2.HideRarity();
					commonCardItem2.ShowTaskImg();
					commonCardItem2.SetTalentPositionOffset(HeroTalentPosOffset, 1f);
					commonCardItem2.SetTalentIcon(curTeamLineup.teamLineupMembers[num].talentID);
					commonCardItem2.SetAutoRefreshTalent(false);
					commonCardItem2.transform.localScale = Vector3.one;
					commonCardItem2.SetClickAction(OnClickHeroCard);
					commonCardItem2.SetLongClickAction(OnLongClick);
					curTeamLineup.teamLineupMembers[num].roleID = commonCardItem2.GetBaseCard().id;
				}
				if (curTeamLineup.teamLineupMembers[num].equipID != 0)
				{
					CommonCardItem commonCardItem3 = UxShareManager.CreateShareUI<CommonCardItem>("CommonCardItem", BoxEquips[num]);
					commonCardItem3.Init(curTeamLineup.teamLineupMembers[num].equipID, -1, -1, -1, -1);
					commonCardItem3.HideRarity();
					commonCardItem3.ShowTaskImg();
					commonCardItem3.transform.localScale = Vector3.one;
					commonCardItem3.SetClickAction(OnLongClick);
					commonCardItem3.SetLongClickAction(OnLongClick);
				}
			}
			RefreshEquipCardColor();
			SetTeamlineupName(curTeamLineup.name);
		}

		private void OnLongClick(CommonCardSimple commonCardItem)
		{
			Debug.LogFormat("OnLongClick:{0}", commonCardItem.name);
			Singleton<CardController>.Ref().ShowCardDetailInfoLayer(commonCardItem.GetBaseCard());
		}

		private void OnLongClick(CommonCardItem commonCardItem)
		{
			if (_titleType == TeamLineupModel.TeamLineupChooseType.Exchange)
			{
				ToastManage.MakeUIText(LanguageMgr.LanguageUI("UI_TeamLineup_Tips"));
				return;
			}
			Debug.LogFormat("OnLongClick:{0}", commonCardItem.name);
			Singleton<CardController>.Ref().ShowCardDetailInfoLayer(commonCardItem.GetBaseCard());
		}

		private void OnClickHeroCard(CommonCardItem commonCardItem)
		{
			if (_titleType == TeamLineupModel.TeamLineupChooseType.Exchange)
			{
				ToastManage.MakeUIText(LanguageMgr.LanguageUI("UI_TeamLineup_Tips"));
				return;
			}
			Debug.LogFormat("OnLongClick:{0}", commonCardItem.name);
			teamLineupTalent.ShowTalentDialog(commonCardItem.GetBaseCard());
		}

		private void ShowStar(CommonCardSimple item)
		{
			if (_titleType == TeamLineupModel.TeamLineupChooseType.Peak || _titleType == TeamLineupModel.TeamLineupChooseType.Exchange)
			{
				item.HideStar();
			}
			else
			{
				item.ShowStar();
			}
		}

		private void SetTeamlineupName(string name)
		{
			TxtLineUpTitle.text = string.IsNullOrEmpty(name) ? LanguageMgr.LanguageUI("UI_TeamLineup_MyCardName") : name;
		}

		private void RefreshEquipCardColor()
		{
			if (BoxEquips == null)
			{
				return;
			}
			for (int i = 0; i < BoxEquips.Length; i++)
			{
				CommonCardItem componentInChildren = BoxEquips[i].GetComponentInChildren<CommonCardItem>();
				if (componentInChildren == null)
				{
					continue;
				}
				CommonCardItem componentInChildren2 = BoxEquips[i].GetComponentInChildren<CommonCardItem>();
				if (componentInChildren2 != null)
				{
					// As in the original: only a HeroCard behind the equip slot passes its colour, anything else is skipped.
					CardModel.HeroCard heroCard = componentInChildren2.GetBaseCard() as CardModel.HeroCard;
					if (heroCard != null)
					{
						componentInChildren.RefreshImgFrameBg(heroCard.colorTy);
					}
				}
				else
				{
					componentInChildren.RefreshImgFrameBg(0);
				}
			}
		}

		private void SaveCurTeamLineup(int index, Action callback)
		{
			if (index < 0)
			{
				return;
			}
			TeamLineupModel.TeamLineup teamLineup = _teamLineupModel.Get(_battleType, index);
			if (teamLineup != null)
			{
				Protocol.Lineup lineup = _teamLineupModel.ChangeTeamLineup2Protocol(teamLineup);
				string errorMsg;
				if (_teamLineupModel.CheckTeamLineup(out errorMsg, teamLineup))
				{
					Singleton<TeamLineupController>.Ref().OnReq1201(lineup, delegate
					{
						if (callback != null)
						{
							callback();
						}
					});
				}
			}
		}

		public void OnClickSwitchTeam(int index)
		{
			TeamLineupButton component = Toggles[index].GetComponent<TeamLineupButton>();
			if (component != null)
			{
				component.TeamLineupButtonRedPoint();
			}
			ChangeToggleTextColor(index);
			if (_isAutoTouchToggle)
			{
				_isAutoTouchToggle = false;
			}
			else if (Toggles[index].isOn && _toggleSelectIndex != index)
			{
				_toggleSelectIndex = index;
				if (base.transform.GetComponent<Canvas>().enabled)
				{
					PlayToggleAudio();
					SaveCurTeamLineup(index, InitLineup);
				}
			}
		}

		private void PlayToggleAudio()
		{
			AudioMgr.PlayEffect(UIPlaySound.CommonSoundType.Btn001.ToString(), null, false, true);
		}

		private void ChangeToggleTextColor(int index)
		{
			Toggle toggle = Toggles[index];
			Color color;
			ColorUtility.TryParseHtmlString(toggle.isOn ? _colorAry[0] : _colorAry[1], out color);
			toggle.GetComponentInChildren<Text>().color = color;
		}

		public void OnClickEditCard()
		{
			Singleton<TeamLineupController>.Ref().ShowTeamLineupMainLayer(_battleType, TxtLineUpTitle.text);
		}

		public void OnClickSkinEdit()
		{
			CollectingController.ShowMyCollectingLayer();
		}

		public void OnClickFight()
		{
			if (Time.time - clickTime > deltaTime)
			{
				clickTime = Time.time;
				if (_action != null)
				{
					_action();
				}
				Singleton<ResourceAnimController>.Ref().Clear();
				Singleton<TutorialController>.Ref().CloseTutorial(true);
			}
		}

		public void OnClickLeftChoose()
		{
			_selectToggleIndex = (_selectToggleIndex - 1 < 0) ? 4 : (_selectToggleIndex - 1);
			Toggles[_selectToggleIndex].isOn = true;
		}

		public void OnClickRightChoose()
		{
			_selectToggleIndex = (_selectToggleIndex + 1 <= 4) ? (_selectToggleIndex + 1) : 0;
			Toggles[_selectToggleIndex].isOn = true;
		}

		public void OnClickEditTeamLineupName()
		{
			Singleton<TeamLineupController>.Ref().ShowTeamLineupReNameDialog(_teamLineupModel.GetCurTeamLineup().id);
		}

		private void OnCloseLayer()
		{
			LayerManager.CloseLayerByName(new Intent(LayerType.TeamLineupChooseDialog));
		}

		[EventMethod("TeamLineupModel.OnEventExitAndSaveTeamLineup", "TeamLineupModel.OnSaveTeamLineup", "CardController.OnCardUpgrade", "BattleReconnectController.ReconnectEvent", "Rsp1441", "CardController.OnRefreshSkin", "CardController.OnRefreshCard")]
		private void OnRefreshTeamLineup(params object[] Params)
		{
			RefreshLineup();
		}

		[EventMethod("FriendController.FriendFightEvent")]
		private void OnFriendFightEvent(object[] param)
		{
			if (param == null || param.Length < 1)
			{
				return;
			}
			switch ((FriendModel.EnumFriendFight)param[1])
			{
			case FriendModel.EnumFriendFight.Cancel:
				ToastManage.MakeUIText(LanguageMgr.LanguageUI("friend_42"));
				break;
			case FriendModel.EnumFriendFight.Refuse:
				ToastManage.MakeUIText(LanguageMgr.LanguageUI("friend_49"));
				break;
			case FriendModel.EnumFriendFight.MatchEnd:
				break;
			default:
				return;
			}
			OnCloseLayer();
		}

		[EventMethod("CollectingController.CollectionItemActivetedEvent")]
		private void OnCollectionItemActivetedEvent(params object[] param)
		{
			if (param != null && param.Length != 0 && (CollectingType)param[0] == CollectingType.Talent)
			{
				UITeamLineupTalent.SyncHeroTalentConsumeNum((int)param[2]);
				Singleton<RedPointController>.Ref().SetRedPointNodeData("Lobby.Collect");
			}
		}

		[EventMethod("CollectingController.CollectionItemRelockedEvent")]
		private void OnCollectionItemRelockedEvent(object[] param)
		{
			if (param != null && param.Length != 0 && (CollectingType)param[0] == CollectingType.Talent)
			{
				object obj = param[1];
				InitLineup();
				UITeamLineupTalent.SyncHeroTalentConsumeNum((int)obj);
				Singleton<RedPointController>.Ref().SetRedPointNodeData("Lobby.Collect");
			}
		}
	}
}
