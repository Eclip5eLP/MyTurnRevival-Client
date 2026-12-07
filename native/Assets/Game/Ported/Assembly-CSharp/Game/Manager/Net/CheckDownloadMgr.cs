// Ported from the 2.1 arm64 build (Game.Manager.Net.CheckDownloadMgr incl. <Execute>d__7, <DownloadOneFileOc>d__14, <>c,
// <>c__DisplayClass10_0). All methods ported.
// The original in-app updater, running as in 2.1 against the native CDN (Revival.Game.Entry.ContentUrl, set as
// LoginModel.resUrl / resVersion). REVIVAL: Execute (checks that overlap, see _check); CheckResVersionError (APK content versions, see there); CheckObb (no OBB:
// the app ships its snapshot in StreamingAssets instead).
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Game.Controller;
using Game.Model;
using Game.UI.UIMgr;
using Tools;
using UnityEngine;
using UnityEngine.Networking;

namespace Game.Manager.Net
{
	public class CheckDownloadMgr
	{
		private Coroutine _coroutine;

		private MonoBehaviour _obj;

		private int _timeOut = 10;

		private static string[] resFileData;

		// REVIVAL: the number of the newest check; an older one that is still running gives up. A check can start while another
		// runs (GameRunner.WatchContent and the reconnect of an app that comes back from the background). Both downloaded into
		// updateFiles.tmp, so one could read the list the other had just emptied: "0KB" to update, which then counted as
		// installed. The list is now kept in memory and written at once.
		private static int _check;

		public bool Start(MonoBehaviour obj)
		{
			if (CheckUpgradeRes())
			{
				RunCoroutine(obj);
				return true;
			}
			return false;
		}

		private void RunCoroutine(MonoBehaviour obj)
		{
			_obj = obj;
			StopCoroutine();
			_coroutine = obj.StartCoroutine(Execute());
		}

		private void StopDownload()
		{
			StopCoroutine();
		}

		private void StopCoroutine()
		{
			if (_obj != null && _coroutine != null)
			{
				_obj.StopCoroutine(_coroutine);
			}
		}

		private IEnumerator Execute()
		{
			int check = ++_check;
			string text = DownloadMgr.UrlPathCombine(AssetBundleModel.PlatformPath, DownloadModel.VersionFileName);
			Debug.LogFormat("DownloadResVersion:{0}", text);
			using (UnityWebRequest webRequest = UnityWebRequest.Get(text))
			{
				string localResVersionPath = Path.Combine(DownloadModel.LocalPathBase, AssetBundleModel.PlatformPath, DownloadModel.VersionFileName + ".tmp");
				string directoryName = Path.GetDirectoryName(localResVersionPath);
				if (!Directory.Exists(directoryName))
				{
					Directory.CreateDirectory(directoryName);
				}
				webRequest.timeout = _timeOut;
				Singleton<LoginController>.Ref().LoginStep(LoginModel.LoginStep.HotUpdate);
				LoginController.LoginLog(602);
				yield return webRequest.SendWebRequest();
				if (check != _check)
				{
					Debug.Log("DownloadResVersion: a newer check runs");
					yield break;
				}
				// Unity 6: isNetworkError / isHttpError -> result.
				if (webRequest.result == UnityWebRequest.Result.ConnectionError || webRequest.result == UnityWebRequest.Result.ProtocolError
					|| webRequest.result == UnityWebRequest.Result.DataProcessingError)
				{
					string text2 = string.Format(LanguageMgr.LanguageUI("system_6"), webRequest.error, webRequest.responseCode);
					Debug.LogWarning(text2);
					ShowError(text2);
					StopCoroutine();
					LoginController.LoginLog(603, text2);
					yield return null;
					yield break;
				}
				// PORT?: the try range is not visible in the arm64; the catch logs the exception with Debug.LogWarning and
				// leaves the using block. Placed around the success branch (the only part without a yield).
				try
				{
					File.WriteAllBytes(localResVersionPath, webRequest.downloadHandler.data);
					Debug.Log("File successfully downloaded and saved to " + localResVersionPath);
					LoginController.LoginLog(604);
					ProcressUpdateFile();
				}
				catch (Exception message)
				{
					Debug.LogWarning(message);
				}
			}
		}

		private void ShowError(string msg)
		{
			UITools.ShowAlertBlock(msg, delegate
			{
				LayerManager.CloseLayer();
				RunCoroutine(_obj);
			});
		}

		private void ProcressUpdateFile()
		{
			List<DownloadModel.FileInfo> updateFiles = GetUpdateFiles();
			Singleton<DownloadModel>.Ref().FileInfos = updateFiles;
			ShowDownloadLayer(DownloadModel.GetByteStr(DownloadModel.GetUpdateFileSize(updateFiles)));
		}

		private List<DownloadModel.FileInfo> GetUpdateFiles()
		{
			List<DownloadModel.FileInfo> list = null;
			List<DownloadModel.FileInfo> resVersion = GetResVersion(DownloadModel.VersionFileName + ".tmp");
			List<DownloadModel.FileInfo> resVersion2 = GetResVersion(DownloadModel.VersionFileName);
			List<DownloadModel.FileInfo> lastDownloadFileInfos = DownloadMgr.GetLastDownloadFileInfos();
			if (resVersion != null)
			{
				list = new List<DownloadModel.FileInfo>();
				foreach (DownloadModel.FileInfo item in resVersion)
				{
					DownloadModel.FileInfo info = item;
					DownloadModel.FileInfo fileInfo = lastDownloadFileInfos.Find((DownloadModel.FileInfo p) => p.path.Equals(info.path));
					if (fileInfo != null)
					{
						if (!fileInfo.finish || !fileInfo.hash.Equals(info.hash))
						{
							list.Add(info);
						}
					}
					else if (resVersion2 != null)
					{
						DownloadModel.FileInfo fileInfo2 = resVersion2.Find((DownloadModel.FileInfo p) => p.path.Equals(info.path));
						if (fileInfo2 == null || !fileInfo2.hash.Equals(info.hash))
						{
							list.Add(info);
						}
					}
					else
					{
						list.Add(info);
					}
				}
				Debug.LogFormat("CompareUpdateFile:{0}, updateFile count:{1}", DownloadModel.VersionFileName, list.Count);
			}
			return list;
		}

		public static bool CheckNeedDownloadFile(string abName)
		{
			string path = Path.Combine(DownloadModel.LocalPathBase, AssetBundleModel.PlatformPath, DownloadModel.VersionFileName);
			if (!File.Exists(path))
			{
				return false;
			}
			string[] array = resFileData ?? File.ReadAllLines(path);   // the static cache is only read, never stored, in 2.1
			if (array == null || array.Length < 2)
			{
				return false;
			}
			for (int i = 1; i < array.Length; i++)
			{
				if (array[i].ToLower().Contains(abName.ToLower()))
				{
					string[] array2 = array[i].Split('|');
					DownloadModel.FileInfo fileInfo = new DownloadModel.FileInfo();
					fileInfo.path = array2[0];
					fileInfo.hash = array2[1];
					long result = 0L;
					long.TryParse(array2[2], out result);
					fileInfo.size = result;
					fileInfo.crc = array2[3];
					DownloadOneFile(fileInfo);
					return true;
				}
			}
			return false;
		}

		public static void DownloadOneFile(DownloadModel.FileInfo fileInfo)
		{
			if (GameSceneManager.Instance != null)
			{
				GameSceneManager.Instance.StartCoroutine(DownloadOneFileOc(fileInfo));
			}
		}

		public static IEnumerator DownloadOneFileOc(DownloadModel.FileInfo fileInfo)
		{
			string text = DownloadMgr.UrlPathCombine(AssetBundleModel.PlatformPath, fileInfo.path);
			string saveLocalPath = Path.Combine(DownloadModel.LocalPathBase, AssetBundleModel.PlatformPath, fileInfo.path);
			Debug.LogFormat("Download:{0} ===> {1}", text, saveLocalPath);
			UnityWebRequest uwr = UnityWebRequest.Get(text);
			uwr.downloadHandler = new DownloadHandlerFile(saveLocalPath);
			uwr.timeout = 600;
			yield return uwr.SendWebRequest();
			// Unity 6: isNetworkError / isHttpError -> result.
			if (uwr.result == UnityWebRequest.Result.ConnectionError || uwr.result == UnityWebRequest.Result.ProtocolError)
			{
				Debug.LogError(uwr.error);
			}
			else
			{
				if (FileTools.GetMD5(AssetBundleModel.GetResBasePath(fileInfo.path)) != fileInfo.crc)
				{
					FileTools.RemoveFile(saveLocalPath);
				}
				Debug.Log("File successfully downloaded and saved to " + saveLocalPath);
			}
			uwr.Dispose();
		}

		private List<DownloadModel.FileInfo> GetResVersion(string fileName)
		{
			string path = Path.Combine(DownloadModel.LocalPathBase, AssetBundleModel.PlatformPath, fileName);
			if (File.Exists(path))
			{
				return ReadResVersionFile(File.ReadAllLines(path));
			}
			return null;
		}

		private List<DownloadModel.FileInfo> ReadResVersionFile(string[] data)
		{
			List<DownloadModel.FileInfo> list = new List<DownloadModel.FileInfo>();
			try
			{
				if (data != null && data.Length >= 2)
				{
					for (int i = 1; i < data.Length; i++)
					{
						string[] array = data[i].Split('|');
						DownloadModel.FileInfo fileInfo = new DownloadModel.FileInfo();
						fileInfo.path = array[0];
						fileInfo.hash = array[1];
						long result = 0L;
						long.TryParse(array[2], out result);
						fileInfo.size = result;
						fileInfo.crc = array[3];
						list.Add(fileInfo);
					}
				}
			}
			catch (Exception ex)
			{
				Debug.LogError("ReadResVersionFile data error:" + ex.ToString());
			}
			return list;
		}

		private void ShowDownloadLayer(string downloadSize)
		{
			Singleton<DownloadModel>.Ref().UpgradeResFinish = true;
			UITools.ShowConfirmBlock(string.Format(LanguageMgr.LanguageUI("system_7"), downloadSize), delegate
			{
				_check++;   // REVIVAL: a check still running must not change the list that is about to be downloaded
				Singleton<DownloadModel>.Ref().UpgradeResFinish = false;
				LayerManager.CloseLayer();
				Singleton<PvpSceneController>.Ref().ExitFight();
				GameSceneManager.Instance.EnterUpgradeScene();
			}, delegate
			{
				LoginController.LoginLog(605);
				Singleton<DownloadModel>.Ref().UpgradeResFinish = false;
				Singleton<DownloadModel>.Ref().Clear();
				if (!Singleton<LoginController>.Ref().ReturnToLoginScene())
				{
					LayerManager.CloseLayer();
				}
			});
		}

		private bool CheckUpgradeRes()
		{
			string text = PlayerPrefs.GetString("ResVersion");
			string resVersion = Singleton<LoginModel>.Ref().resVersion;
			Debug.LogFormat("resVersion:{0}, serverResVersion:{1}", text, resVersion);
			if (string.IsNullOrEmpty(resVersion) || text.Equals(resVersion))
			{
				return CheckResVersionError();
			}
			return true;
		}

		private bool CheckResVersionError()
		{
			// REVIVAL: this safety check compares the config table's version with the server's resVersion, both the APK
			// clients' content version (3.0.x), not the native content's (3.1.0-pN): it would clear the downloads on every
			// start. The native updater compares ResVersion with the CDN's content version only (CheckUpgradeRes).
			return false;
#pragma warning disable CS0162

			string value = LoadConfigMgr.GetGlobalConfig("version").value;
			string resVersion = Singleton<LoginModel>.Ref().resVersion;
			string text = PlayerPrefs.GetString("ResVersion");
			Debug.LogFormat("cfgResVersion:{0}, serverResVersion:{1}", value, resVersion);
			if (string.IsNullOrEmpty(value) || string.IsNullOrEmpty(resVersion))
			{
				return false;
			}
			if (value.Equals(resVersion) && (string.IsNullOrEmpty(text) || value.Equals(text)))
			{
				return false;
			}
			ClearDownLoadRes();
			return true;
#pragma warning restore CS0162
		}

		private static bool CheckPlatform()
		{
			return false;
		}

		public static void CheckAndClearAppVersion()
		{
			string text = PlayerPrefs.GetString("AppVersionCode");
			Debug.LogWarningFormat("CheckAppVersion appVer:{0},SvnVersion:{1} ", text, AppInfo.SvnVersion);
			if (!AppInfo.SvnVersion.Equals(text))
			{
				if (!string.IsNullOrEmpty(text))
				{
					ClearDownLoadRes();
					ClearPlayerPrefs();
				}
				PlayerPrefs.SetString("AppVersionCode", AppInfo.SvnVersion);
				PlayerPrefs.Save();
			}
		}

		private static void ClearPlayerPrefs()
		{
			PlayerPrefs.DeleteKey("ServerName");
			PlayerPrefs.DeleteKey("ServerID");
			PlayerPrefs.DeleteKey("UserName");
		}

		private static void ClearDownLoadRes()
		{
			string text = Path.Combine(DownloadModel.LocalPathBase, AssetBundleModel.PlatformPath);
			Debug.LogWarning("ClearDownLoadRes start");
			if (Directory.Exists(text))
			{
				Directory.Delete(text, true);
				Debug.LogWarningFormat("CheckAppVersion del {0} finish", text);
			}
			PlayerPrefs.DeleteKey("ResVersion");
			DownloadAsset.ClearDownLoadRes();
			DownloadAsset.ClearVersionMd5File();
			Debug.LogWarning("ClearDownLoadRes end");
		}

		public static string DownloadDebugInfo()
		{
			StringBuilder stringBuilder = new StringBuilder();
			string path = Path.Combine(DownloadModel.LocalPathBase, AssetBundleModel.PlatformPath, DownloadModel.VersionFileName + ".tmp");
			string path2 = Path.Combine(DownloadModel.LocalPathBase, AssetBundleModel.PlatformPath, DownloadModel.VersionFileName);
			if (File.Exists(path))
			{
				stringBuilder.Append(DownloadModel.VersionFileName).Append(".tmp").Append(" exit.  \n");
			}
			if (File.Exists(path2))
			{
				stringBuilder.Append(DownloadModel.VersionFileName).Append(" exit.  \n");
				stringBuilder.Append(File.ReadAllText(path2));
			}
			return stringBuilder.ToString();
		}

		public bool CheckObb()
		{
			Debug.Log("CheckObb obb:" + AppInfo.obb);
			// REVIVAL: the shell already updated everything; no OBB download. Original: if ("0".Equals(AppInfo.obb)) return false;
			// path = LocalPathBase + "/Assetbundles/" + DownloadModel.GetVersionMd5File(); the OBB is needed unless that file
			// exists and contains md5 + "_1"; if needed: LoginController.LoginStep(DownloadObb), GameSceneManager.EnterObbScene(),
			// result true; then Debug.Log(string.Format("CheckObb versionMd5FilePath:{0}, needDownloadObb:{1}", path, need)).
			return false;
		}
	}
}
