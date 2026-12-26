// Ported from the 2.1 arm64 build (Game.Controller.NoticeController incl. <>c and <>c__DisplayClass0/1/2/12/13_0).
// All methods ported. Revival: ShowNoticeLayer opens the C# notice board (Revival.Game.Notice) instead of the Lua NoticeUIMgr.
using System;
using System.IO;
using System.Runtime.Serialization.Formatters.Binary;
using Game.Manager;
using Game.Manager.Net;
using Game.Model;
using Game.UI.UIMgr;
using Tools;
using UnityEngine;

namespace Game.Controller
{
	public class NoticeController
	{
		private Action _closeLayerCallback;

		public void GetNotice(MonoBehaviour obj, Action callback)
		{
			NoticeModel noticeModel = Singleton<NoticeModel>.Ref();
			Singleton<HttpMgr>.Ref().HttpPost(obj, Constant.DEFAULT_GETNOTICE_URL, noticeModel.CreateGetNoticeReq(), delegate(string data)
			{
				noticeModel.ParseNotice(data);
				ParseLocalNoticeEntity();
				Debug.LogWarning("GetNotice");
				callback?.Invoke();
			}, true, false, false);
		}

		public void RefreshNoticesStatus(int id)
		{
			Singleton<NoticeModel>.Ref().notices.ForEach(delegate(NoticeModel.Notice n)
			{
				n.status = (n.id == id) ? NoticeModel.NoticeStatus.On : NoticeModel.NoticeStatus.Off;
			});
			SetLocalNoticeEntity(Singleton<NoticeModel>.Ref().notices.Find((NoticeModel.Notice n) => n.id == id));
			Debug.LogWarning(string.Format("RefreshNoticesStatus {0}", id));
		}

		private void SaveDayFirstShow()
		{
			int userId = Singleton<PlayerModel>.Ref().AccountInfo.userId;
			long serverTime = Singleton<TimeTools>.Ref().GetServerTime();
			PlayerPrefs.SetString(string.Format("Notice_DayFirsShowTime_{0}", userId), serverTime.ToString());
		}

		private bool JudgeNoticeIsDayFirstShow()
		{
			long lastTime = 0L;
			int userId = Singleton<PlayerModel>.Ref().AccountInfo.userId;
			long serverTime = Singleton<TimeTools>.Ref().GetServerTime();
			long.TryParse(PlayerPrefs.GetString(string.Format("Notice_DayFirsShowTime_{0}", userId)), out lastTime);
			DateTime now = TimeTools.ConvertToDateTime(serverTime);
			DateTime last = TimeTools.ConvertToDateTime(lastTime);
			if (now.Year != last.Year || now.Month != last.Month)
			{
				return true;
			}
			return now.Day != last.Day;
		}

		public void AutoShowNoticeLayer(Action callback = null, Action tutorialCallback = null)
		{
			if (Singleton<NoticeModel>.Ref().noticeRedPointNum >= 1)
			{
				ShowNoticeLayer(callback);
			}
			else
			{
				tutorialCallback?.Invoke();
			}
		}

		public void ShowNoticeLayer(Action closeLayerCallback = null)
		{
			_closeLayerCallback = closeLayerCallback;
			// REVIVAL: the notice board is C# now (Revival.Game.Notice.NoticeBoard, was Lua NoticeUIMgr.OpenNoticePanel)
			Revival.Game.Notice.NoticeBoard.OpenNoticePanel();
		}

		public void ToDoCloseLayerCallback()
		{
			_closeLayerCallback?.Invoke();
		}

		private void SaveNoticeEntity(NoticeModel.LocalNoticeEntity pNoticeEntity = null)
		{
			BinaryFormatter binaryFormatter = new BinaryFormatter();
			FileStream fileStream = new FileStream(NoticeModel.LocalNoticeEntityFile, FileMode.Create);
			if (pNoticeEntity == null)
			{
				pNoticeEntity = Singleton<NoticeModel>.Ref().localNoticeEntity;
			}
			binaryFormatter.Serialize(fileStream, pNoticeEntity);
			fileStream.Close();
			Debug.Log("SaveGameData:" + NoticeModel.LocalNoticeEntityFile);
		}

		private NoticeModel.LocalNoticeEntity LoadNoticeEntity()
		{
			Debug.Log("LoadGameData:" + NoticeModel.LocalNoticeEntityFile);
			if (File.Exists(NoticeModel.LocalNoticeEntityFile))
			{
				BinaryFormatter binaryFormatter = new BinaryFormatter();
				FileStream fileStream = new FileStream(NoticeModel.LocalNoticeEntityFile, FileMode.Open);
				// REVIVAL: the live APK (Unity 2018, the game types in Assembly-CSharp) wrote this file with the same
				// BinaryFormatter; the port's types live in another assembly, so after the app update the old file cannot be
				// read (SerializationException on every login, news red points not set). An unreadable file is dropped and
				// started anew, as on a first start: the news show as unread once.
				object obj = null;
				try
				{
					obj = binaryFormatter.Deserialize(fileStream);
				}
				catch (Exception e)
				{
					Debug.LogWarning("LoadGameData: " + NoticeModel.LocalNoticeEntityFile + " unreadable, started anew: " + e.Message);
				}
				finally
				{
					fileStream.Close();
				}
				if (obj is NoticeModel.LocalNoticeEntity entity)
				{
					return entity;
				}
				File.Delete(NoticeModel.LocalNoticeEntityFile);
			}
			Debug.LogWarning("Save file not found in  " + NoticeModel.LocalNoticeEntityFile);
			NoticeModel.LocalNoticeEntity localNoticeEntity = new NoticeModel.LocalNoticeEntity();
			SaveNoticeEntity(localNoticeEntity);
			return localNoticeEntity;
		}

		private NoticeModel.LocalNoticeEntity GetLocalNoticeEntity()
		{
			if (Singleton<NoticeModel>.Ref().localNoticeEntity == null)
			{
				Singleton<NoticeModel>.Ref().localNoticeEntity = LoadNoticeEntity();
			}
			return Singleton<NoticeModel>.Ref().localNoticeEntity;
		}

		public int ParseLocalNoticeEntity()
		{
			NoticeModel.LocalNoticeEntity localNoticeEntity = GetLocalNoticeEntity();
			localNoticeEntity.localNoticeEntitys.ForEach(delegate(NoticeModel.LocalNoticeEntity.LocalNoticeInfo info)
			{
				info.ty = 0;
			});
			int redPointNum = 0;
			foreach (NoticeModel.Notice notice in Singleton<NoticeModel>.Ref().notices)
			{
				NoticeModel.LocalNoticeEntity.LocalNoticeInfo localNoticeInfo = localNoticeEntity.localNoticeEntitys.Find((NoticeModel.LocalNoticeEntity.LocalNoticeInfo info) => string.Equals(info.title, notice.title));
				if (localNoticeInfo != null)
				{
					localNoticeInfo.ty = 1;
					notice.read = 1;
				}
				else
				{
					redPointNum++;
				}
			}
			localNoticeEntity.localNoticeEntitys.RemoveAll((NoticeModel.LocalNoticeEntity.LocalNoticeInfo info) => info.ty == 0);
			SaveNoticeEntity(localNoticeEntity);
			Singleton<NoticeModel>.Ref().noticeRedPointNum = redPointNum;
			Debug.LogWarning(string.Format("ParseLocalNoticeEntity redPointNum:{0}", redPointNum));
			UITools.DispatchMessage("NoticeModel.NoticeRedPoint", Array.Empty<object>());
			return redPointNum;
		}

		public void SetLocalNoticeEntity(NoticeModel.Notice notice)
		{
			NoticeModel.LocalNoticeEntity localNoticeEntity = GetLocalNoticeEntity();
			if (localNoticeEntity.localNoticeEntitys.Find((NoticeModel.LocalNoticeEntity.LocalNoticeInfo info) => string.Equals(info.title, notice.title)) == null)
			{
				notice.read = 1;
				NoticeModel.LocalNoticeEntity.LocalNoticeInfo localNoticeInfo = new NoticeModel.LocalNoticeEntity.LocalNoticeInfo();
				localNoticeInfo.title = notice.title;
				localNoticeInfo.ty = 1;
				localNoticeEntity.localNoticeEntitys.Add(localNoticeInfo);
				SaveNoticeEntity(localNoticeEntity);
			}
			ParseLocalNoticeEntity();
		}
	}
}
