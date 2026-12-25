// Ported from the 2.1 arm64 build (Game.UI.Logic.UIMailInfo). All methods ported (incl. closures).
using System;
using System.Collections.Generic;
using Game.Config;
using Game.Controller;
using Game.Manager;
using Game.Model;
using Google.Protobuf.Collections;
using Protocol;
using SuperScrollView;
using Tools;
using UnityEngine;
using UnityEngine.UI;

namespace Game.UI.Logic
{
	public class UIMailInfo : MonoBehaviour
	{
		public const string PREFAB_MAIL_INFO = "UI_MailInfo_Prefab";

		public Button BtnRemoveMail;

		public Button BtnReceiveAttachment;

		public Text TitleTxt;

		public RectTransform ContentLayout;

		public Text ContentTxt;

		public GameObject PanelObj;

		public GameObject AttachmentObj;

		public LoopListView LoopListView;

		private const string MAIL_ATTACHMENT_ITEM = "UI_Mail_Attachments_GroupItem";

		private MailController _mailController;

		private MailModel.Mail _mail;

		private int ItemCount
		{
			get
			{
				if (_mail == null || _mail.attachments == null)
				{
					return 0;
				}
				return _mail.attachments.Count;
			}
		}

		private void Awake()
		{
			_mailController = Singleton<MailController>.Ref();
		}

		private void Start()
		{
			UITools.ReceiveMessage("Rsp1802", OnReceiveAttachment);
			UITools.ReceiveMessage("Rsp1803", OnRemoveMail);
		}

		private void OnDestroy()
		{
			UITools.RemoveMessage("Rsp1802", OnReceiveAttachment);
			UITools.RemoveMessage("Rsp1803", OnRemoveMail);
		}

		private void attachmentsAnimEvent()
		{
			if (_mail.attachments == null || _mail.attachments.Count != 1)
			{
				return;
			}
			foreach (MailModel.Attachment attachment in _mail.attachments)
			{
				switch (attachment.itemID)
				{
				case 120600:
					Singleton<ResourceAnimController>.Ref().AddEventID(14, true);
					break;
				case 120601:
					Singleton<ResourceAnimController>.Ref().AddEventID(15, true);
					break;
				case 120607:
					Singleton<ResourceAnimController>.Ref().AddEventID(22, true);
					break;
				}
			}
		}

		public void OnClickReceiveAttachment()
		{
			Singleton<MailModel>.Ref().IsAutoOpenMail = false;
			attachmentsAnimEvent();
			if (Revival.Game.MailChoice.Open(_mail.attachments, (id, anim) => _mailController.OnReq1802(_mail.id, id, anim, null)))   // REVIVAL
			{
				return;
			}
			Cfg_Item_JsonData cfgItem = Cfg_Item_JsonReader.GetConfigByItemType(ItemType.TargetedCard);
			if (cfgItem != null && _mail.attachments != null)
			{
				MailModel.Attachment attachment = _mail.attachments.Find((MailModel.Attachment a) => a != null && a.itemID == cfgItem.itemId);
				if (attachment != null)
				{
					UISelectAwardLayer.ResItemNum = attachment.itemNum;
					SelectTargetedCards(attachment.itemID, attachment.itemNum);
					return;
				}
			}
			_mailController.OnReq1802(_mail.id, 0, Constant.EnumAnimType.None, null);
		}

		public void OnClickRemoveMail()
		{
			Singleton<MailModel>.Ref().IsAutoOpenMail = false;
			if (CheckRemoveMail())
			{
				_mailController.OnReq1803(_mail.id, null);
			}
		}

		private void OnReceiveAttachment(object[] param)
		{
			MailModel.Mail mail = param[0] as MailModel.Mail;
			if (mail != null)
			{
				_mail = mail;
				RefreshUI();
			}
		}

		private void OnRemoveMail(object[] param)
		{
			PanelObj.SetActive(false);
		}

		private void SelectTargetedCards(int itemId, int itemNum)
		{
			RepeatedField<ItemRecord> targetedItems = Singleton<ItemModel>.Ref().GetTargetedItems(itemId, itemNum);
			if (targetedItems != null && targetedItems.Count >= 1)
			{
				AwardController.ShowSelectAwardLayer(itemId, targetedItems, null, delegate(int selectId)
				{
					_mailController.OnReq1802(_mail.id, selectId, Constant.EnumAnimType.Merge, null);
				}, "", true, true);
			}
		}

		public void Init(MailModel.Mail mail)
		{
			_mail = mail;
			InitUI();
		}

		public void InitEmpty()
		{
			PanelObj.SetActive(false);
		}

		private void InitUI()
		{
			PanelObj.SetActive(true);
			TitleTxt.text = _mail.title;
			ContentTxt.text = _mail.content;
			ResetContentLayout();
			RefreshBtnReceive();
			CreateAttachment();
			ChekcMainExpired();
		}

		private void RefreshUI()
		{
			RefreshBtnReceive();
			InitMailAttachmentList(false);
		}

		private void ChekcMainExpired()
		{
			if (_mail.isExpired)
			{
				DisableButton();
			}
		}

		private void ResetContentLayout()
		{
			if (ContentLayout != null)
			{
				ContentLayout.anchoredPosition = Vector2.zero;
			}
		}

		private void DisableButton()
		{
			BtnRemoveMail.interactable = false;
			BtnReceiveAttachment.interactable = false;
		}

		private void RefreshBtnReceive()
		{
			BtnReceiveAttachment.interactable = !CheckAttachmentReceived();
		}

		private bool CheckAttachmentReceived()
		{
			if (_mail.attachments == null || _mail.attachments.Count < 1)
			{
				return true;
			}
			return _mail.attachmentStatus == MailModel.EnumAttachmentStatus.Received;
		}

		private void CreateAttachment()
		{
			if (AttachmentObj != null)
			{
				AttachmentObj.SetActive(_mail.attachments != null && _mail.attachments.Count > 0);
			}
			InitMailAttachmentList(false);
		}

		private bool CheckRemoveMail()
		{
			if (_mail.attachments == null || _mail.attachments.Count == 0 || _mail.attachmentStatus == MailModel.EnumAttachmentStatus.Received)
			{
				return true;
			}
			string text = LanguageMgr.LanguageUI("mail_4");
			GameManaTips gameManaTips = ToastManage.Play(ToastManage.ToastType.GameManaTips, null) as GameManaTips;
			if (gameManaTips != null)
			{
				gameManaTips.text.text = text;
			}
			return false;
		}

		private int GetTotalItemDataCount()
		{
			if (_mail == null)
			{
				return 0;
			}
			if (_mail.attachments == null)
			{
				return 0;
			}
			return (_mail.attachments.Count + 5) / 6;
		}

		private void InitMailAttachmentList(bool resetPos = false)
		{
			if (LoopListView != null)
			{
				int totalItemDataCount = GetTotalItemDataCount();
				if (LoopListView.IsListViewInited)
				{
					UITools.RefreshListView(LoopListView, totalItemDataCount, resetPos);
				}
				else
				{
					UITools.InitListView(LoopListView, totalItemDataCount, OnGetItemByIndex);
				}
			}
		}

		private LoopListViewItem OnGetItemByIndex(LoopListView listView, int index)
		{
			if (index < 0 || index >= GetTotalItemDataCount())
			{
				return null;
			}
			int startIndex = index * 6;
			int length = Mathf.Min(ItemCount - startIndex, 6);
			LoopListViewItem item = listView.NewListViewItem("UI_Mail_Attachments_GroupItem");
			if (item != null)
			{
				UIMailAttachmentGroupItem groupItem = item as UIMailAttachmentGroupItem;
				groupItem.ReceiveAwardState = _mail.attachmentStatus == MailModel.EnumAttachmentStatus.Received;
				groupItem.Init(startIndex, length, in _mail.attachments, ItemCount < 7);
			}
			return item;
		}
	}
}
