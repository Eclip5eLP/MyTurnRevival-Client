// Ported: all (from the 2.1 arm64 build). Nothing left PORT?.
using System;
using System.IO;
using Game.Controller;
using Game.Manager.Net;
using Game.Model;
using Game.SDK;
using Game.UI.UIMgr;
using Protocol;
using Tools;
using UnityEngine;

namespace Game.Manager
{
	public class UpdateHeartbeat : MonoBehaviour
	{
		private PBNetMgr _mPBNetMgr;

		private int _heartbeatCount;

		private int _heartbeatFrequency = 1;

		private int _reconnectHeartbeatNum = 5;

		private int _weakNetWorkNum = 2;

		private int _applicationPauseTime = 20;

		private int _applicationPausePayTime = 300;

		private static UpdateHeartbeat instance;

		private static float beginTime;

		public static float PingTime;

		private float smallestPingTime = float.MaxValue;

		public const int PID1001 = 1001;

		private float _lastTime;

		private bool _isStopReconnect;

		private readonly request1001 _request1001 = new request1001();

		private bool _isPaused;

		private DateTime _lastPause;

		private bool _isShowWeakNetWorkError;

		public static UpdateHeartbeat Instance
		{
			get
			{
				if (instance != null)
				{
					return instance;
				}
				instance = UnityEngine.Object.FindFirstObjectByType<UpdateHeartbeat>();
				if (instance != null)
				{
					return instance;
				}
				Create();
				return instance;
			}
		}

		public static UpdateHeartbeat Create()
		{
			GameObject gameObject = new GameObject("UpdateHeartbeat");
			UnityEngine.Object.DontDestroyOnLoad(gameObject);
			instance = gameObject.AddComponent<UpdateHeartbeat>();
			return instance;
		}

		private void Awake()
		{
			if (Instance != this)
			{
				UnityEngine.Object.Destroy(base.gameObject);
				return;
			}
			_mPBNetMgr = Singleton<PBNetMgr>.Ref();
			_heartbeatFrequency = int.Parse(LoadConfigMgr.GetGlobalConfig("heartbeatFrequency").value);
			_reconnectHeartbeatNum = int.Parse(LoadConfigMgr.GetGlobalConfig("reconnectHeartbeatNum").value);
			_weakNetWorkNum = int.Parse(LoadConfigMgr.GetGlobalConfig("weakNetWorkNum").value);
			_applicationPauseTime = int.Parse(LoadConfigMgr.GetGlobalConfig("applicationPauseTime").value);
			_applicationPausePayTime = int.Parse(LoadConfigMgr.GetGlobalConfig("applicationPausePayTime").value);
			_mPBNetMgr.RegMessage(1001, OnRsp1001);
		}

		public void RunHeartbeat()
		{
			_lastTime = Time.realtimeSinceStartup;
			_nextHeartbeat = _lastTime + _heartbeatFrequency;
		}

		// REVIVAL: heartbeat and reconnect go by real time. The original's Invoke / InvokeRepeating follow Time.timeScale, which a
		// replay sets to its speed, and to almost 0 while it is paused: no heartbeat went out and no reconnect was tried.
		private float _nextHeartbeat = float.MaxValue;

		private float _reconnectAt = float.MaxValue;

		private void Update()
		{
			float now = Time.realtimeSinceStartup;
			if (now >= _nextHeartbeat)
			{
				_nextHeartbeat = now + _heartbeatFrequency;
				Heartbeat();
			}
			if (now >= _reconnectAt)
			{
				_reconnectAt = float.MaxValue;
				RunReConnect();
			}
		}

		private void Heartbeat()
		{
			if (!NeedHeartbeat() || Time.realtimeSinceStartup - _lastTime < (float)_heartbeatFrequency + -0.5f)
			{
				return;
			}
			_lastTime = Time.realtimeSinceStartup;
			if (!CheckHeartbeat())
			{
				return;
			}
			CheckWeakNetWorkError();
			IncreaseHeartbeatCount();
			float realtimeSinceStartup = Time.realtimeSinceStartup;
			if (_heartbeatCount > 1)
			{
				// No reply to the last 1001 yet: only the ping time grows, nothing is resent.
				PingTime = realtimeSinceStartup - beginTime;
				return;
			}
			beginTime = realtimeSinceStartup;
			_request1001.ClientTime = ((Singleton<TimeTools>.Ref().serverTimeMs != 0L) ? Singleton<TimeTools>.Ref().GetServerTimeMs() : 0L);
			_mPBNetMgr.SendMessage(1001, _request1001, null, false);
		}

		private bool OnRsp1001(AddField extMessage, Stream stream)
		{
			TimeTools timeTools = Singleton<TimeTools>.Ref();
			response1001 response = response1001.Parser.ParseFrom(stream);
			ResetHeartbeatCount();
			PingTime = Time.realtimeSinceStartup - beginTime;
			if (smallestPingTime >= PingTime)
			{
				smallestPingTime = PingTime;
				timeTools.UpdateServerTime(response.ServerTime + (long)(PingTime * 0.5f));
			}
			return true;
		}

		private void IncreaseHeartbeatCount()
		{
			_heartbeatCount++;
		}

		public void ResetHeartbeatCount()
		{
			_heartbeatCount = 0;
			_lastTime = Time.realtimeSinceStartup;
		}

		private bool CheckHeartbeat()
		{
			if (Singleton<LoginController>.Ref().IsReconnectTimeOut() || Singleton<LoginController>.Ref().IsReconnectIng())
			{
				return false;
			}
			if (_mPBNetMgr == null)
			{
				_mPBNetMgr = Singleton<PBNetMgr>.Ref();
			}
			if (_heartbeatCount >= _reconnectHeartbeatNum)
			{
				ReConnect();
			}
			return true;
		}

		public void StopReConnect()
		{
			_reconnectAt = float.MaxValue;
			_isStopReconnect = true;
		}

		private void ReConnect()
		{
			_isStopReconnect = false;
			_reconnectAt = Time.realtimeSinceStartup + 1f;
		}

		private void RunReConnect()
		{
			if (!Singleton<DownloadModel>.Ref().UpgradeResFinish)
			{
				ResetHeartbeatCount();
				// <RunReConnect>b__27_0
				Singleton<LoginController>.Ref().ReConnect(delegate(LoginModel.ReconnectStatus status)
				{
					if (status == LoginModel.ReconnectStatus.RECON_FAIL && !_isStopReconnect)
					{
						ReConnect();
					}
				});
			}
		}

		private bool NeedHeartbeat()
		{
			if (GameSceneManager.Instance.CurSceneType() == SceneType.LoginScene || Singleton<LoginModel>.Ref().IsAccountError)
			{
				return false;
			}
			return true;
		}

		private void OnEnable()
		{
			_isPaused = false;
		}

		private void OnApplicationFocus(bool hasFocus)
		{
			_isPaused = !hasFocus;
		}

		private void OnApplicationPause(bool pauseStatus)
		{
			_isPaused = pauseStatus;
			Debug.LogWarningFormat("{0}, {1}, {2}, {3}", Singleton<PlayerModel>.Ref().AccountInfo.userId, TimeTools.ConvertMsToDateTime(Singleton<TimeTools>.Ref().GetServerTimeMs()), DateTime.UtcNow, _isPaused);
			if (!_isPaused)
			{
				Singleton<SettingsController>.Ref().ResetResolution();
				double totalSeconds = (DateTime.UtcNow - _lastPause).TotalSeconds;
				int num = _applicationPauseTime;
				// REVIVAL: the SDK state check (paying through the SDK allows a longer pause) only runs with an SDK.
				if (SysPlatform.IsUsingSDK() && SDKManager.GetInstance().GetState() == SDKState2.PayBegin)
				{
					num = _applicationPausePayTime;
					SDKManager.GetInstance().SetState(SDKState2.LoginSucc);
				}
				Debug.LogWarningFormat("OnApplicationPause  pauseSec:{0}", totalSeconds);
				if (totalSeconds > (double)num && NeedHeartbeat())
				{
					_heartbeatCount = 0;
					Debug.LogWarningFormat("OnApplicationPause too long reconnect...", Array.Empty<object>());
					ReConnect();
				}
			}
			_lastPause = DateTime.UtcNow;
		}

		private void OnApplicationQuit()
		{
			Debug.LogWarning("OnApplicationQuit....");
			if (_mPBNetMgr != null)
			{
				_mPBNetMgr.DisConnect();
			}
		}

		private void CheckWeakNetWorkError()
		{
			if (_heartbeatCount >= _weakNetWorkNum)
			{
				ShowNetWorkError();
			}
			else
			{
				HideNetWorkError();
			}
		}

		private void ShowNetWorkError()
		{
			if (!UITools.IsCommonLoadingIcon())
			{
				_isShowWeakNetWorkError = true;
				UITools.ShowCommonWeakNetError();
			}
		}

		private void HideNetWorkError()
		{
			if (_isShowWeakNetWorkError)
			{
				UITools.HideCommonWeakNetError();
			}
			_isShowWeakNetWorkError = false;
		}
	}
}
