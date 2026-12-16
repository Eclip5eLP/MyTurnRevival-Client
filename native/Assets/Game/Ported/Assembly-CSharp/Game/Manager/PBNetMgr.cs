// Ported: all (from the 2.1 arm64 build). Nothing left PORT?.
using System;
using Game.Manager.Net;
using Google.Protobuf;
using Protocol;
using Tool;
using Game.UI.UIMgr;
using UnityEngine;

namespace Game.Manager
{
	public class PBNetMgr
	{
		public delegate void OnResult(ClientSocket.EStatus status);

		public enum EnumLoadingStyle
		{
			CommonLoading = 0,
			WeakNetWorkLoading = 1
		}

		private int _port;

		private string _host;

		private OnResult _onNetResult;

		private OnResult _onNetRecvOne;

		private ClientSocket _clientSocket;

		private ProtoDispatcher _protoDispatcher;

		public PBNetMgr()
		{
			_clientSocket = new ClientSocket();
			_protoDispatcher = new ProtoDispatcher();
		}

		~PBNetMgr()
		{
		}

		public void Connect(string host, int port, OnResult onResult)
		{
			_host = host;
			_onNetResult = onResult;
			_port = port;
			_clientSocket.Connect(host, port, OnNetResult);
		}

		public void DisConnect()
		{
			_clientSocket.CloseSocket();
		}

		public bool IsConnected()
		{
			if (_clientSocket != null)
			{
				return _clientSocket.IsConnected();
			}
			return false;
		}

		public void SendMessage<T>(int messageID, T proto, Action<AddField> action = null, bool showLoading = true, EnumLoadingStyle loadingStyle = EnumLoadingStyle.CommonLoading) where T : IMessage
		{
			if (showLoading)
			{
				DoOnMainThread.ShowNetWorkLoading(messageID, loadingStyle);
			}
			_clientSocket.SendMessage(_protoDispatcher.BuildMessage(messageID, proto, action));
		}

		public void SendRawMessage(int messageID, byte[] buffer, Action<AddField> action = null, bool showLoading = true, EnumLoadingStyle loadingStyle = EnumLoadingStyle.CommonLoading)
		{
			if (showLoading)
			{
				DoOnMainThread.ShowNetWorkLoading(messageID, loadingStyle);
			}
			_clientSocket.SendMessage(_protoDispatcher.BuildRawMessage(messageID, buffer, action));
		}

		public void RegMessage(int messageID, ProtoDispatcher.OnMessage onMessage)
		{
			_protoDispatcher.RegMessage(messageID, onMessage);
		}

		private void SendCacheMessage(ClientSocket.EStatus status)
		{
			Debug.Log("auto reconnect success!!!");
			LayerManager.CloseLayer();
		}

		// Called on socket threads. A received frame (RECV_END) is dispatched on the main thread through
		// DoOnMainThread.ExecuteOnMainThread; _onNetResult itself is invoked right here, on the socket thread, for every status.
		private void OnNetResult(ClientSocket.EStatus status, byte[] buffer)
		{
			try
			{
				if (status == ClientSocket.EStatus.RECV_END)
				{
					// <>c__DisplayClass11_0.<OnNetResult>b__0
					DoOnMainThread.ExecuteOnMainThread.Enqueue(delegate
					{
						int messageID;
						int errorID = 0;
						_protoDispatcher.OnDispatch(buffer, out messageID, out errorID);
						UpdateHeartbeat.Instance.ResetHeartbeatCount();
						if (_onNetRecvOne != null)
						{
							_onNetRecvOne(status);
							_onNetRecvOne = null;
						}
					});
				}
			}
			catch (Exception ex)
			{
				Debug.LogWarning(ex.ToString());
			}
			_onNetResult(status);
		}
	}
}
