// Ported from the 2.1 arm64 build (Game.Controller.MailController incl. <>c, <>c__DisplayClass12_0/12_1/17_0).
// All methods ported (incl. .ctor message registration and .cctor). Revival: none needed.
using System;
using System.Collections.Generic;
using System.IO;
using Game.Config;
using Game.Manager;
using Game.Manager.RedMgr;
using Game.Model;
using Game.UI.UIMgr;
using Google.Protobuf.Collections;
using Protocol;
using Tools;

namespace Game.Controller
{
	public class MailController
	{
		private PBNetMgr mPBNetMgr;

		public static readonly string MailRedPoint = "MailController.MailRedPoint";

		public static readonly string ProtRsp1801 = "Rsp1801";

		public const string ProtRsp1802 = "Rsp1802";

		public const string ProtRsp1803 = "Rsp1803";

		public const string ProtRsp1804 = "Rsp1804";

		public static readonly int PID1801 = 1801;

		public static readonly int PID1802 = 1802;

		public static readonly int PID1803 = 1803;

		public static readonly int PID1804 = 1804;

		public MailController()
		{
			mPBNetMgr = Singleton<PBNetMgr>.Ref();
			mPBNetMgr.RegMessage(PID1801, OnRsp1801);
			mPBNetMgr.RegMessage(PID1802, OnRsp1802);
			mPBNetMgr.RegMessage(PID1803, OnRsp1803);
			mPBNetMgr.RegMessage(PID1804, OnRsp1804);
		}

		public bool CheckHaveAttachment()
		{
			List<MailModel.Mail> all = Singleton<MailModel>.Ref().GetAll();
			if (all == null || all.Count == 0)
			{
				return false;
			}
			return all.Exists((MailModel.Mail m) => m.HaveAttachment());
		}

		public void AutoReadAllMail()
		{
			if (!Singleton<MailModel>.Ref().IsAutoOpenMail)
			{
				return;
			}
			List<MailModel.Mail> all = Singleton<MailModel>.Ref().GetAll();
			if (all != null && all.Count != 0)
			{
				// PORT?: the predicate calls HaveAttachment() twice in the original (true -> true, else status == 1).
				MailModel.Mail mail = all.Find((MailModel.Mail m) => m.HaveAttachment() || (!m.HaveAttachment() && m.status == MailModel.EnumMailStatus.UnRead));
				if (mail != null)
				{
					Action<int> selectCallback = null;
					OnReq1801(mail.id, delegate
					{
						if (mail.attachments != null && mail.attachments.Count >= 1)
						{
							if (Revival.Game.MailChoice.Open(mail.attachments, (id, anim) => OnReq1802(mail.id, id, anim)))   // REVIVAL
							{
								return;
							}
							Cfg_Item_JsonData cfgItem = Cfg_Item_JsonReader.GetConfigByItemType(ItemType.TargetedCard);
							if (cfgItem != null && mail.attachments != null)
							{
								MailModel.Attachment attachment = mail.attachments.Find((MailModel.Attachment a) => a != null && a.itemID == cfgItem.itemId);
								if (attachment != null)
								{
									UISelectAwardLayer.ResItemNum = attachment.itemNum;
									RepeatedField<ItemRecord> targetedItems = Singleton<ItemModel>.Ref().GetTargetedItems(attachment.itemID, attachment.itemNum);
									if (targetedItems != null && targetedItems.Count >= 1)
									{
										int itemID = attachment.itemID;
										if (selectCallback == null)
										{
											selectCallback = delegate(int selectId)
											{
												OnReq1802(mail.id, selectId, Constant.EnumAnimType.Merge);
											};
										}
										AwardController.ShowSelectAwardLayer(itemID, targetedItems, null, selectCallback, "", true, true);
									}
									return;
								}
							}
							OnReq1802(mail.id);
						}
						else
						{
							AutoReadAllMail();
						}
					});
					return;
				}
			}
			Singleton<MailModel>.Ref().IsAutoOpenMail = false;
		}

		public void OnReq1801(string id, Action<AddField> action = null)
		{
			request1801 request = new request1801();
			request.MailID = id;
			mPBNetMgr.SendMessage(PID1801, request, action, false, PBNetMgr.EnumLoadingStyle.CommonLoading);
		}

		private bool OnRsp1801(AddField extMessage, Stream stream)
		{
			response1801 response = response1801.Parser.ParseFrom(stream);
			MailModel.Mail mail = Singleton<MailModel>.Ref().ParseMail(response.Mail);
			mail = Singleton<MailModel>.Ref().RefreshMail(mail);
			UITools.DispatchMessage(ProtRsp1801, mail);
			return true;
		}

		public void OnReq1802(string mailID, int itemID = 0, Constant.EnumAnimType animType = Constant.EnumAnimType.None, Action<AddField> action = null)
		{
			request1802 request = new request1802();
			request.MailID = mailID;
			request.SelectId = itemID;
			request.AnimType = (int)animType;
			mPBNetMgr.SendMessage(PID1802, request, action, true, PBNetMgr.EnumLoadingStyle.CommonLoading);
		}

		private bool OnRsp1802(AddField extMessage, Stream stream)
		{
			response1802 response = response1802.Parser.ParseFrom(stream);
			MailModel.Mail mail = Singleton<MailModel>.Ref().ParseMail(response.Mail);
			mail = Singleton<MailModel>.Ref().RefreshMail(mail);
			ShowMailAward(response.ItemId, response.Awards, response.MagicDustAwards);
			UITools.DispatchMessage("Rsp1802", mail);
			UITools.DispatchMessage("CardController.OnRefreshCard");
			Singleton<RedPointController>.Ref().SetRedPointNodeData("Lobby.Collect");
			Singleton<RedPointController>.Ref().SetRedPointNodeData("Lobby.Shop");
			return true;
		}

		private void ShowMailAward(int itemId, RepeatedField<CAwardMsg> awards, RepeatedField<CAwardMsg> magicDustAwards)
		{
			if (Singleton<MailModel>.Ref().IsAutoOpenMail)
			{
				Action autoReadCallback = null;
				Singleton<AwardController>.Ref().ShowMergeAward(itemId, magicDustAwards, false, delegate
				{
					AwardController awardController = Singleton<AwardController>.Ref();
					if (autoReadCallback == null)
					{
						autoReadCallback = delegate
						{
							AutoReadAllMail();
						};
					}
					awardController.ShowCommonAward(awards, true, "", true, autoReadCallback);
				});
				return;
			}
			Singleton<AwardController>.Ref().ShowMergeAward(itemId, magicDustAwards, false, delegate
			{
				if (awards != null && awards.Count == 1 && IsCurrencyAward(awards[0]))
				{
					switch (awards[0].RealAward.Bagitem.Itemid)
					{
					case 120607:
						Singleton<ResourceAnimController>.Ref().AddEventID(22);
						break;
					case 120601:
						Singleton<ResourceAnimController>.Ref().AddEventID(15);
						break;
					case 120600:
						Singleton<ResourceAnimController>.Ref().AddEventID(14);
						break;
					}
					AwardController.RefreshAwardNotDispatchMessage(awards);
					Singleton<ResourceAnimController>.Ref().Play(awards[0]);
				}
				else
				{
					Singleton<AwardController>.Ref().ShowCommonAward(awards, true, "", true, null);
				}
			});
		}

		private static bool IsCurrencyAward(CAwardMsg award)
		{
			if (award == null || award.RealAward == null || award.RealAward.Bagitem == null)
			{
				return false;
			}
			if (award.RealAward.Bagitem.Itemid == 120600 || award.RealAward.Bagitem.Itemid == 120601)
			{
				return true;
			}
			return award.RealAward.Bagitem.Itemid == 120607;
		}

		public void OnReq1803(string id, Action<AddField> action = null)
		{
			request1803 request = new request1803();
			request.MailID = id;
			mPBNetMgr.SendMessage(PID1803, request, action, true, PBNetMgr.EnumLoadingStyle.CommonLoading);
		}

		private bool OnRsp1803(AddField extMessage, Stream stream)
		{
			response1803 response = response1803.Parser.ParseFrom(stream);
			MailModel.Mail mail = Singleton<MailModel>.Ref().RemoveMail(response.Mail.MailID);
			UITools.DispatchMessage("Rsp1803", mail);
			return true;
		}

		private bool OnRsp1804(AddField extMessage, Stream stream)
		{
			response1804 response = response1804.Parser.ParseFrom(stream);
			List<MailModel.Mail> mails = Singleton<MailModel>.Ref().ParseMails(response.Mail);
			UITools.DispatchMessage("Rsp1804", mails);
			UITools.DispatchMessage(MailRedPoint);
			return true;
		}

		public void ShowMailLayer()
		{
			Intent intent = new Intent(LayerType.Ux_MailLayer_Prefab);
			intent.SetAction(Intent.ACTION_TOUCH_BLOCK | Intent.ACTION_MASK_ALL);
			LayerManager.ShowLayer(intent);
		}
	}
}
