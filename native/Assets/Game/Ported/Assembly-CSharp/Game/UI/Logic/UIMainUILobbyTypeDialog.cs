// Ported from the 2.1 arm64 build (Game.UI.Logic.UIMainUILobbyTypeDialog). All methods ported.
// REVIVAL: a fourth card, Ranked (Revival.Game.RankedMode), and the cards in one scrolling row (PatchRankedCard).
using Tools;
using Game.Controller;
using Game.Manager;
using Game.Manager.RedMgr;
using Game.Model;
using Game.UI.UIMgr;
using Protocol;
using UnityEngine;
using UnityEngine.UI;

namespace Game.UI.Logic
{
	public class UIMainUILobbyTypeDialog : BaseLayer
	{
		public RectTransform TopRoot;

		public GameObject[] UnOpenObj;

		public GameObject[] UnlockObj;

		public GameObject[] FuncOpenObj;

		public GameObject[] TextTipsObj;

		public GameObject[] PicObj;

		public Text[] TxtNeedStar;

		public Animator anim;

		public Image Background;

		public GameObject RankTips;

		public Text TextRankFreeTimes;

		private const string BACKGROUND_ASSET_PATH = "SglPic_Bg_ModeSelect";

		public GameObject[] BtnTipsObj;

		private UIMainUITopBars _topBars;

		private bool _unLockPreGroup;

		private bool _unLockPeak;

		public Sprite[] RankIcons;

		public Image RankIcon;

		public override void OnEnter(Intent intent)
		{
			base.OnEnter(intent);
			FillUI();
		}

		protected override void OnDestroy()
		{
			base.OnDestroy();
			if (_topBars != null)
			{
				_topBars.DoRecycle();
				_topBars = null;
			}
			_unLockPreGroup = false;
			_unLockPeak = false;
		}

		private void FillUI()
		{
			if (_topBars == null)
			{
				_topBars = UILobbyMainUILayer.CreateUITopBars(this, TopRoot.transform, LanguageMgr.LanguageUI("UI_NewMainUI_ModeSelect"), (UIMainUITopBars.StateMask)72, OnViewWillDismiss);
			}
			InitBackground();
			PatchRankedCard();   // REVIVAL
			RefreshUI();
			SetRankFreeTimes();
			SetRankIconBg();
		}

		private void InitBackground()
		{
			if (Background != null)
			{
				Background.sprite = AssetBundleManager.Instance.LoadAsset<Sprite>(LoadConfigMgr.GetResourceCode(BACKGROUND_ASSET_PATH));
			}
		}

		private void SetRankIconBg()
		{
			// REVIVAL: 2.1 shows the trophy picture from Monday to Friday and the hall picture on weekends. The trophy is the Ranked card's
			// now (PatchRankedCard), so the Draft card keeps the hall picture all week (it turned into the trophy every Monday).
			RankIcon.sprite = RankIcons[1];
		}

		private void SetRankFreeTimes()
		{
			if (Singleton<PlayerModel>.Ref().GetFunctionState(FunctionType.Func_PeakMode) == response1616.Types.state.Used)
			{
				int freeTimes = Singleton<NewArenaModel>.Ref().ranking.FreeTimes;
				RankTips.SetActive(freeTimes > 0);
				TextRankFreeTimes.text = string.Format(LanguageMgr.LanguageUI("UI_NewMainUI_DueCountTips"), freeTimes);
			}
		}

		private bool CheckIsOpen(FunctionType funcType)
		{
			if (funcType == FunctionType.Func_PeakMode && Singleton<RedPointModel>.Ref().GetRedPointNumByRedPosType(RedPosType.Ranking) >= 1)
			{
				anim.enabled = true;
				_unLockPeak = true;
				return true;
			}
			return false;
		}

		private void RefreshUI()
		{
			if (!CheckIsOpen(FunctionType.Func_PeakMode))
			{
				SetGameObjectActive(1, FunctionType.Func_PeakMode);
			}
		}

		private bool OnViewWillDismiss()
		{
			Singleton<PlayerController>.Ref().OnReq1618(1305);
			return false;
		}

		private void SetGameObjectActive(int index, FunctionType funcType)
		{
			int functionParameter = Singleton<PlayerModel>.Ref().GetFunctionParameter(funcType);
			switch (Singleton<PlayerModel>.Ref().GetFunctionState(funcType))
			{
			case response1616.Types.state.Close:
				SetGameObjectActive(UnOpenObj[index], true);
				SetGameObjectActive(UnlockObj[index], false);
				SetGameObjectActive(FuncOpenObj[index], false);
				SetGameObjectActive(BtnTipsObj[index], false);
				break;
			case response1616.Types.state.Used:
				SetGameObjectActive(UnOpenObj[index], false);
				SetGameObjectActive(UnlockObj[index], true);
				SetGameObjectActive(FuncOpenObj[index], false);
				SetGameObjectActive(BtnTipsObj[index], true);
				SetGameObjectActive(TextTipsObj[index], true);
				SetGameObjectActive(PicObj[index], true);
				RefreshCanClick(true, funcType);
				break;
			case response1616.Types.state.Open:
				SetGameObjectActive(UnOpenObj[index], false);
				SetGameObjectActive(UnlockObj[index], true);
				SetGameObjectActive(FuncOpenObj[index], true);
				SetGameObjectActive(BtnTipsObj[index], true);
				SetGameObjectActive(TextTipsObj[index], false);
				SetGameObjectActive(PicObj[index], false);
				SetNeedCondition(functionParameter, index);
				break;
			}
		}

		private void RefreshCanClick(bool isUsed, FunctionType funcType)
		{
			switch (funcType)
			{
			case FunctionType.Func_DuelMode:
				_unLockPreGroup = isUsed;
				break;
			case FunctionType.Func_PeakMode:
				_unLockPeak = isUsed;
				break;
			}
		}

		private void SetNeedCondition(int need, int index)
		{
			string text = (need >= 1) ? string.Format("{0}/{1}", Singleton<AchieveTaskModel>.Ref().curMaxChapter, need) : "";
			TxtNeedStar[index].text = text;
		}

		private void SetGameObjectActive(GameObject go, bool isActive)
		{
			if (isActive)
			{
				if (!go.activeSelf)
				{
					go.SetActive(true);
				}
			}
			else if (go.activeSelf)
			{
				go.SetActive(false);
			}
		}

		public void OnCloseLayer()
		{
			LayerManager.CloseLayer();
		}

		private void SetCurLobbyType(MainUIModel.PVPType curLobbyType)
		{
			Singleton<MainUIController>.Ref().ShowMainUILayout(curLobbyType);
			OnCloseLayer();
		}

		public void OnClickLobbyNormal()
		{
			Revival.Game.RankedMode.Set(0);   // REVIVAL: the Standard card is casual Standard
			SetCurLobbyType(MainUIModel.PVPType.Normal);
		}

		// REVIVAL: the Ranked card: the Standard lobby, ranked
		public void OnClickLobbyRanked()
		{
			Revival.Game.RankedMode.Set(1);
			SetCurLobbyType(MainUIModel.PVPType.Normal);
		}

		public void OnClickLobbyArena()
		{
			if (_unLockPreGroup)
			{
				SetCurLobbyType(MainUIModel.PVPType.Arena);
			}
		}

		public void OnClickLobbyPvp()
		{
			if (_unLockPeak)
			{
				SetCurLobbyType(MainUIModel.PVPType.Rank);
			}
		}

		public void OnClickTips(int index)
		{
			switch (index)
			{
			case 0:
				// REVIVAL: the Standard card describes casual Standard (its rank rules moved to the Ranked card's popup)
				ShowStandardTips();
				break;
			case 1:
				Singleton<MainUIController>.Ref().OnShowLobbyTips(MainUIModel.PVPType.Arena);
				break;
			case 2:
				Singleton<MainUIController>.Ref().OnShowLobbyTips(MainUIModel.PVPType.Rank);
				break;
			}
		}

		// ---------------------------------------------------------------------------------------------------- REVIVAL: Ranked card
		// The Standard card (BtnNormal) is cloned into a Ranked card next to it; the grid layout is switched off and the four
		// cards (Standard, Ranked, Draft = BtnPvp, the "stay tuned" card = BtnArena) go into one row that a ScrollRect on the panel
		// root scrolls. Card art: Ranked takes the trophy picture the Draft card had, Draft gets the (unused) hall picture.
		private const string RankedCardName = "RevivalRankedCard";

		private const string BossCardName = "RevivalBossCard";

		private const string RankedPic = "Assets/HotRes/UI/UI_Lobby/UI_Lobby_Main/UI_Lobby_Main_ModeSelectImg2.png";

		private const string DraftPic = "Assets/HotRes/UI/UI_Lobby/UI_Lobby_Main/UI_Lobby_Main_ModeSelectImg3.png";

		private const float RowPad = 60f;   // left/right margin of the card row inside the scroll content

		private void PatchRankedCard()
		{
			Transform grid = transform.Find("Panel/Panel");
			Transform normal = (grid != null) ? grid.Find("BtnNormal") : null;
			Transform pvp = (grid != null) ? grid.Find("BtnPvp") : null;
			if (normal == null || pvp == null)
			{
				return;
			}
			Transform card = grid.Find(RankedCardName);
			if (card == null)
			{
				card = BuildRankedCard(grid, normal);
			}
			SetCardText(card, "Text", Revival.Game.RankedTexts.Ranked);
			SetCardText(card, "Tips", Revival.Game.RankedTexts.RankedTips);
			SetCardPic(card, "Pic", RankedPic);
			SetCardPic(pvp, "unLockObj/Pic", DraftPic);
			SetCardText(normal, "Text", Revival.Game.RankedTexts.Standard);
			SetCardText(normal, "Tips", Revival.Game.RankedTexts.StandardTips);
			Transform boss = grid.Find(BossCardName);
			if (boss != null && boss.gameObject.activeSelf)
			{
				SetCardText(boss, "Text", Revival.Game.BossMode.CardTitle);
				SetCardText(boss, "Tips", Revival.Game.BossMode.CardTips);
				RectTransform pic = boss.Find("Pic") as RectTransform;
				if (pic != null)
				{
					if (pic.GetComponent<Mask>() == null)
					{
						pic.gameObject.AddComponent<Mask>();   // the picture's rounded corners
					}
					Revival.Game.BossMode.Picture(pic, pic.rect.width, pic.rect.height, 1.15f, 0.5f);
				}
			}
		}

		private Transform BuildRankedCard(Transform grid, Transform normal)
		{
			GridLayoutGroup layout = grid.GetComponent<GridLayoutGroup>();
			float cellW = 352f, cellH = 486f;   // the prefab's grid cells
			if (layout != null)
			{
				cellW = layout.cellSize.x;
				cellH = layout.cellSize.y;
				layout.enabled = false;
			}
			// cards 40 apart (the grid itself overlaps them by 10, spacing -10; the row is as the live APK's Lua laid it out)
			float step = cellW + 40f;
			GameObject go = Instantiate(normal.gameObject, grid, false);
			go.name = RankedCardName;
			go.transform.SetSiblingIndex(normal.GetSiblingIndex() + 1);
			// LanguageTextTools keeps writing its language key into a Text: off on both cards, whose texts are ours now
			StripLanguageTools(go.transform);
			StripLanguageTools(normal);
			Button cardButton = go.GetComponent<Button>();
			cardButton.onClick = new Button.ButtonClickedEvent();   // the clone carries BtnNormal's OnClickLobbyNormal
			cardButton.onClick.AddListener(OnClickLobbyRanked);
			Transform info = go.transform.Find("BtnInfo");
			if (info != null)
			{
				Button infoButton = info.GetComponent<Button>();
				if (infoButton != null)
				{
					infoButton.onClick = new Button.ButtonClickedEvent();
					infoButton.onClick.AddListener(ShowRankedTips);
				}
				else
				{
					info.gameObject.SetActive(false);
				}
			}
			// boss battles (Revival.Game.BossMode): a card after Draft, which opens the boss window
			GameObject bossCard = Instantiate(go, grid, false);
			bossCard.name = BossCardName;
			bossCard.transform.SetSiblingIndex(grid.Find("BtnPvp").GetSiblingIndex() + 1);
			bossCard.SetActive(Revival.Game.BossMode.Active);
			Button bossButton = bossCard.GetComponent<Button>();
			bossButton.onClick = new Button.ButtonClickedEvent();
			bossButton.onClick.AddListener(Revival.Game.BossMode.Open);
			Transform bossInfo = bossCard.transform.Find("BtnInfo");
			Button bossInfoButton = (bossInfo != null) ? bossInfo.GetComponent<Button>() : null;
			if (bossInfoButton != null)
			{
				bossInfoButton.onClick = new Button.ButtonClickedEvent();
				bossInfoButton.onClick.AddListener(Revival.Game.BossMode.ShowInfo);
			}
			// one row in sibling order, vertically centred like the grid's own layout
			RectTransform grt = grid as RectTransform;
			float y = -grt.sizeDelta.y / 2f;
			int i = 0;
			for (int k = 0; k < grid.childCount; k++)
			{
				RectTransform rt = grid.GetChild(k) as RectTransform;
				if (rt != null && rt.gameObject.activeSelf)
				{
					rt.anchorMin = new Vector2(0f, 1f);
					rt.anchorMax = new Vector2(0f, 1f);
					rt.pivot = new Vector2(0.5f, 0.5f);
					rt.sizeDelta = new Vector2(cellW, cellH);
					rt.anchoredPosition = new Vector2(RowPad + cellW / 2f + i * step, y);
					i++;
				}
			}
			grt.sizeDelta = new Vector2(RowPad * 2f + cellW + (i - 1) * step, grt.sizeDelta.y);
			ScrollRect scroll = GetComponent<ScrollRect>();
			if (scroll == null)
			{
				scroll = gameObject.AddComponent<ScrollRect>();
			}
			scroll.content = grt;
			Transform view = transform.Find("Panel");
			if (view != null)
			{
				scroll.viewport = view as RectTransform;
			}
			scroll.horizontal = true;
			scroll.vertical = false;
			scroll.horizontalNormalizedPosition = 0f;
			return go.transform;
		}

		private void ShowStandardTips()
		{
			string[] tips = Singleton<MainUIModel>.Ref().GetTipsFromLobbyType(MainUIModel.PVPType.Normal);
			string title = (tips != null && tips.Length >= 1) ? tips[0] : Revival.Game.RankedTexts.Standard;
			UITools.ShowScrollDialog(title, Revival.Game.RankedTexts.StandardInfo, null, "");
		}

		private void ShowRankedTips()
		{
			UITools.ShowScrollDialog(Revival.Game.RankedTexts.RankedTitle, Revival.Game.RankedTexts.RankedInfo, null, "");
		}

		// direct child by name; the client renames Texts at runtime ("Text" -> "Text_AutoReSize", its auto-fit), so a child named
		// like it with a "_" suffix counts too
		private static Transform FindCardChild(Transform tr, string name)
		{
			Transform c = tr.Find(name);
			if (c != null)
			{
				return c;
			}
			string prefix = name + "_";
			for (int k = 0; k < tr.childCount; k++)
			{
				Transform x = tr.GetChild(k);
				if (x.name.StartsWith(prefix))
				{
					return x;
				}
			}
			return null;
		}

		private static void StripLanguageTools(Transform card)
		{
			foreach (string name in new string[2] { "Text", "Tips" })
			{
				Transform t = FindCardChild(card, name);
				LanguageTextTools tools = (t != null) ? t.GetComponent<LanguageTextTools>() : null;
				if (tools != null)
				{
					DestroyImmediate(tools);
				}
			}
		}

		private static void SetCardText(Transform card, string name, string text)
		{
			Transform t = FindCardChild(card, name);
			Text txt = (t != null) ? t.GetComponent<Text>() : null;
			if (txt != null && txt.text != text)
			{
				txt.text = text;
			}
		}

		private static void SetCardPic(Transform card, string path, string spritePath)
		{
			Transform t = card.Find(path);
			Image img = (t != null) ? t.GetComponent<Image>() : null;
			if (img != null)
			{
				Sprite sprite = AssetBundleManager.Instance.LoadAsset<Sprite>(spritePath);
				if (sprite != null)
				{
					img.sprite = sprite;
				}
			}
		}

		[EventMethod("PlayerController.RefreshUnlockFunc")]
		private void OnRefreshUnlockFuncEvent(params object[] param)
		{
			RefreshUI();
		}
	}
}
