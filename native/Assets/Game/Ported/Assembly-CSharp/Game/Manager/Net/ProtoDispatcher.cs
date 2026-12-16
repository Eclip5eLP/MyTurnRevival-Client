// Ported: all (from the 2.1 arm64 build). Nothing left PORT?.
// Wire: frame = [int32 big-endian length incl. the 4 length bytes][Lv1Msg { AddField fields = 1; bytes lv2Msg = 2; }].
// uid = _messageCount++ | (DateTime.UtcNow.Ticks << 32); the reply carries the same uid and fires the send action.
// OnDispatch runs on whatever thread PBNetMgr calls it from (the original: the main thread, from DoOnMainThread).
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using Game.UI.UIMgr;
using Google.Protobuf;
using LZ4;
using Protocol;
using Tool;
using Tools;
using UnityEngine;

namespace Game.Manager.Net
{
	public class ProtoDispatcher
	{
		public delegate bool OnMessage(AddField extMessage, Stream stream);

		public class MessageCache
		{
			public long uid;

			public byte[] buffer;
		}

		public static byte[] defaultEmptyMsg = new byte[0];

		public static byte[] cacheBuffer = new byte[524288];

		private long _messageCount;

		private Dictionary<int, OnMessage> _messages = new Dictionary<int, OnMessage>();

		private Dictionary<long, Action<AddField>> _sendActions = new Dictionary<long, Action<AddField>>();

		public ProtoDispatcher()
		{
			_messageCount = 0L;
		}

		public void RegMessage(int messageID, OnMessage onMessage)
		{
			_messages[messageID] = onMessage;
		}

		public byte[] BuildMessage<T>(int messageID, T lv2, Action<AddField> action) where T : IMessage
		{
			Lv1Msg lv1Msg = new Lv1Msg();
			AddField addField = new AddField
			{
				Cmdid = messageID,
				Iszip = false,
				Secretkey = 0,
				Errcode = 0
			};
			addField.Pyrid = 0;
			addField.Tm = (int)Singleton<TimeTools>.Ref().GetServerTimePb();
			addField.Uid = _messageCount++ | (DateTime.UtcNow.Ticks << 32);
			lv1Msg.Fields = addField;
			lv1Msg.Lv2Msg = ByteString.CopyFrom(lv2.ToByteArray());
			return Frame(lv1Msg, action);
		}

		public byte[] BuildRawMessage(int messageID, byte[] lv2, Action<AddField> action)
		{
			Lv1Msg lv1Msg = new Lv1Msg();
			AddField addField = new AddField
			{
				Cmdid = messageID,
				Iszip = false,
				Secretkey = 0,
				Errcode = 0
			};
			addField.Pyrid = 0;
			addField.Tm = (int)Singleton<TimeTools>.Ref().GetServerTimePb();
			addField.Uid = _messageCount++ | (DateTime.UtcNow.Ticks << 32);
			lv1Msg.Fields = addField;
			lv1Msg.Lv2Msg = ByteString.CopyFrom(lv2);
			return Frame(lv1Msg, action);
		}

		// Shared tail of BuildMessage/BuildRawMessage (inlined twice in the original).
		private byte[] Frame(Lv1Msg lv1Msg, Action<AddField> action)
		{
			byte[] body = lv1Msg.ToByteArray();
			byte[] head = BitConverter.GetBytes(IPAddress.HostToNetworkOrder(body.Length + 4));
			byte[] array = new byte[body.Length + head.Length];
			Buffer.BlockCopy(head, 0, array, 0, head.Length);
			Buffer.BlockCopy(body, 0, array, head.Length, body.Length);
			if (action != null)
			{
				_sendActions.Add(lv1Msg.Fields.Uid, action);
			}
			return array;
		}

		public bool OnDispatch(byte[] buffer, out int messageID, out int errorID)
		{
			errorID = 0;
			messageID = 0;
			bool result = false;
			try
			{
				if (buffer == null)
				{
					Debug.LogWarning("Get a empty package! TODO");
					return false;
				}
				Lv1Msg lv1Msg = Lv1Msg.Parser.ParseFrom(buffer);
				messageID = lv1Msg.Fields.Cmdid;
				errorID = lv1Msg.Fields.Errcode;
				if (CheckErrorCode(lv1Msg.Fields.Errcode))
				{
					DoOnMainThread.HideNetWorkLoading(messageID);
					return false;
				}
				DoOnMainThread.HideNetWorkLoading(messageID);
				ByteString lv2Msg = lv1Msg.Lv2Msg;
				byte[] array = lv1Msg.Lv2Msg.ToByteArray();
				if (lv1Msg.Fields.Iszip)
				{
					// The server never zips; kept as the original calls it (outputLength = secretkey).
					array = LZ4Codec.Decode(lv1Msg.Lv2Msg.ToByteArray(), 0, lv1Msg.Lv2Msg.Length, lv1Msg.Fields.Secretkey);
				}
				if (_messages.TryGetValue(lv1Msg.Fields.Cmdid, out OnMessage onMessage))
				{
					using (MemoryStream stream = new MemoryStream(array))
					{
						result = onMessage(lv1Msg.Fields, stream);
					}
				}
				if (_sendActions.ContainsKey(lv1Msg.Fields.Uid))
				{
					_sendActions[lv1Msg.Fields.Uid](lv1Msg.Fields);
					_sendActions.Remove(lv1Msg.Fields.Uid);
				}
				return result;
			}
			catch (Exception ex)
			{
				DoOnMainThread.HideNetWorkLoading(messageID);
				Debug.LogFormat("协议解析异常:{0}", ex);
				return result;
			}
		}

		private bool CheckErrorCode(int errorID)
		{
			if (errorID == 0)
			{
				return false;
			}
			Debug.LogWarningFormat("server error code :{0}", errorID);
			if (errorID == 195002 || errorID == 195003)
			{
				ToastManage.MakeUIText(LanguageMgr.LanguageErrorCode(errorID));
			}
			else
			{
				string text = LanguageMgr.LanguageErrorCode(errorID);
				if (string.IsNullOrEmpty(text))
				{
					text = string.Format("Error code {0}", errorID);
				}
				// <>c__DisplayClass11_0.<CheckErrorCode>b__0
				UITools.ShowAlert(string.Format("{0}", text), delegate
				{
					if (errorID == 111401)
					{
						LayerManager.CloseLayer();
						GameSceneManager.Instance.EnterLoginScene(true);
					}
					else
					{
						LayerManager.CloseLayer();
					}
				}, "");
			}
			return true;
		}
	}
}
