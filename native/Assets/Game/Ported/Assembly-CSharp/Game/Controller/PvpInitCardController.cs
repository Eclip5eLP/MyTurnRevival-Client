// Ported from the 2.1 arm64 build (Game.Controller.PvpInitCardController). All methods ported. Revival: ShowMaskDialog.
using System;
using System.Collections.Generic;
using Game.Model.PVP;
using Game.UI.UIMgr;
using Protocol;
using Tools;
using UnityEngine;

namespace Game.Controller
{
	public class PvpInitCardController
	{
		private PvpCardModel _cardModel;

		private PvpNCardController _cardController;

		public bool SelectCardFinish;

		public PvpInitCardController()
		{
			_cardModel = Singleton<PvpCardModel>.Ref();
			_cardController = Singleton<PvpNCardController>.Ref();
		}

		public bool InitCards()
		{
			if (Singleton<PvpSceneModel>.Ref().IsTv)
			{
				DoCardWithTeamForTV();
				ShowMaskDialog();
				return true;
			}
			if (Singleton<PvpSceneModel>.Ref().GetMyTeam() == null)
			{
				Debug.LogWarningFormat("ProcessBuff Error, Team not found, Team id == myTeam", Array.Empty<object>());
				return true;
			}
			bool my = InitCardWithTeam(TeamType.My);
			bool other = InitCardWithTeam(TeamType.Other);
			if (my && other)
			{
				ShowMaskDialog();
				return true;
			}
			return false;
		}

		private void CallShowMaskDialog()
		{
			InitCardWithTeam(TeamType.My);
			InitCardWithTeam(TeamType.Other);
			ShowMaskDialog();
		}

		public void ClearInitCard()
		{
			UITools.DispatchMessage(RoleEvent.ClearInitCard, Array.Empty<object>());
			CloseMaskDialog();
			SelectCardFinish = false;
			_cardModel.InitEndTime = 0;
			for (int i = 0; i < 2; i++)
			{
				if (_cardModel.InitCards[i] != null)
				{
					_cardModel.InitCards[i].Clear();
				}
				if (_cardModel.CheckInitCards[i] != null)
				{
					_cardModel.CheckInitCards[i].Clear();
				}
			}
			Singleton<PvpNCardController>.Ref().HideCardArea(false);
		}

		private bool JudgeCardWithTeam(TeamType ty)
		{
			List<BCard> list = _cardModel.InitCards[(int)ty];
			if (list == null)
			{
				return false;
			}
			return list.Count != 0;
		}

		public bool InitCardWithTeam(TeamType ty)
		{
			List<BCard> list = _cardModel.InitCards[(int)ty];
			if (list == null)
			{
				return false;
			}
			if (list.Count == 0)
			{
				return false;
			}
			List<BCard> cards = new List<BCard>(list.Count);
			cards.AddRange(list);
			_cardController.AddCard2Cache(cards, null, ty);
			_cardController.PlayCard();
			return true;
		}

		public void InitCardWithTeamForTV(TeamType ty)
		{
			List<BCard> list = _cardModel.InitCards[(int)ty];
			if (list != null && list.Count != 0)
			{
				List<BCard> cards = new List<BCard>(list.Count);
				cards.AddRange(list);
				_cardController.AddCard2Cache(cards, null, ty);
			}
		}

		public bool DoCardWithTeamForTV()
		{
			_cardController.PlayCard();
			return true;
		}

		public void ResetAllCardEventType()
		{
			ResetCardEventType(TeamType.My);
			ResetCardEventType(TeamType.Other);
		}

		public void ResetCardEventType(TeamType ty)
		{
			List<Game.Model.PVP.Card> cards = _cardModel.GetCards(ty);
			if (cards == null || cards.Count < 1)
			{
				return;
			}
			foreach (Game.Model.PVP.Card card in cards)
			{
				if (card != null && card.CardView != null)
				{
					card.Cety = CardEventType.NewCard;
					if (ty == TeamType.My)
					{
						card.CardView.ResetUiImgDisCard();
					}
				}
			}
		}

		public bool CheckInitSelectCard()
		{
			List<BCard>[] initCards = Singleton<PvpCardModel>.Ref().InitCards;
			if (initCards == null || initCards[0] == null)
			{
				return false;
			}
			return initCards[0].Count > 0;
		}

		public bool CheckInitSelectCardFinish()
		{
			List<BCard>[] initCards = Singleton<PvpCardModel>.Ref().InitCards;
			if (initCards == null || initCards[0] == null)
			{
				return false;
			}
			if (initCards[0].Count < 1)
			{
				return false;
			}
			return initCards[0][0].Ty == 5;
		}

		public void ShowHardBattleDialog(Action action = null)
		{
			Intent intent = new Intent(LayerType.HardBattleDialogLayer);
			intent.SetAction(Intent.ACTION_TOUCH_NONE | Intent.ACTION_BG_NONE | Intent.ACTION_ANIM_NONE);
			Bundle bundle = new Bundle().PutObject<Action>("action", action);
			intent.PutExtras(bundle);
			LayerManager.ShowLayer(intent);
		}

		public void ShowMaskDialog()
		{
			Intent intent = new Intent(LayerType.InitCardDialogLayer);
			// REVIVAL: ACTION_NOT_AUTO_CLOSE_LAYER. A popup opened just before this dialog (hand / deck info, status help, ...) closes
			// with CloseLayer(), which takes the top layer: that was this dialog, and the player had no Confirm button. With the
			// flag it takes the one below, the popup. This dialog itself is only ever closed by name (CloseMaskDialog).
			intent.SetAction(Intent.ACTION_TOUCH_NONE | Intent.ACTION_BG_NONE | Intent.ACTION_ANIM_NONE | Intent.ACTION_NOT_AUTO_CLOSE_LAYER);
			LayerManager.ShowLayer(intent);
		}

		public void CloseMaskDialog()
		{
			LayerManager.CloseLayerJustName(new Intent(LayerType.InitCardDialogLayer), true);
		}

		public void Clear()
		{
			SelectCardFinish = false;
		}
	}
}
