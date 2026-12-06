// Ported from the 2.1 arm64 IL2CPP code (Game.Manager.AssetBundleManager, incl. <>c, <>c__DisplayClass27_0/29_0/32_0 and
// the LoadAtlasCo/LoadManifestEnumerator/LoadAssetBundleCo/LoadAssetCo/PreLoadPrefabCo/DownSprite iterators).
// All methods ported. No revival changes here: where bundles are read from is AssetBundleModel.InitResourcePath.
//
// How assets are found (unchanged from the original):
// - LoadMainManifestAsync loads the main manifest bundle (AssetBundleModel.GetGlobeManifestPath(): <ResAddPath>/Android if
//   that file exists and is not empty, else <streamingAssets>/Assetbundles/Android), reads its AssetBundleManifest and
//   registers one AssetBundleInfo per bundle name (lowercase relative path such as "assets/hotres/cfg.bundle") with its
//   dependencies. Bundles under assets/hotres/ Cfg, Shaders, UI/UI_Common, UI/UI_MainCommon, Audio, Materials, Lua get
//   LoadType.Keep. The manifest bundle is then unloaded.
// - Loading a bundle (sync or async) loads its dependencies first, from AssetBundleModel.GetResBasePath(name) (hot dir if
//   the file exists there, else streaming assets), and adds every name of AssetBundle.GetAllAssetNames() (lowercase full
//   asset paths, "assets/hotres/.../x.prefab") to AssetPathMap -> bundle name.
// - LoadAsset<T>(name): name is lowercased; "path|N" (or a name containing "multiple") selects sub-asset N of
//   LoadAllAssets<T>. The bundle comes from AssetPathMap; if the asset is not mapped, the bundle name is derived:
//   <path without extension>.bundle, or <parent folder>.bundle when the path contains "hero_com".
using System;
using System.Collections;
using Game.Manager.Net;
using Game.UI.Logic;
using Game.UI.UIMgr;
using Tools;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.U2D;
using UnityEngine.UI;

namespace Game.Manager
{
	public class AssetBundleManager : MonoBehaviour
	{
		private AssetBundleModel _assetBundleModel;

		private GameObject RecycleObjRoot;

		public static AssetBundleManager Instance;

		public Transform RecycleRootTranform
		{
			get
			{
				if (Instance == null)
				{
					return null;
				}
				if (RecycleObjRoot == null)
				{
					RecycleObjRoot = new GameObject("RecycleObjRoot");
					RecycleObjRoot.transform.SetParent(base.transform);
				}
				return RecycleObjRoot.transform;
			}
		}

		public static AssetBundleManager Create()
		{
			if (Instance == null)
			{
				new GameObject("AssetBundleManager").AddComponent<AssetBundleManager>();
				Debug.Log("AssetBundleManager Created!");
			}
			return Instance;
		}

		private void Awake()
		{
			if (Instance != null)
			{
				UnityEngine.Object.Destroy(base.gameObject);
				return;
			}
			UnityEngine.Object.DontDestroyOnLoad(base.gameObject);
			_assetBundleModel = Singleton<AssetBundleModel>.Ref();
			Instance = this;
			SpriteAtlasManager.atlasRequested += RequestAtlas;
		}

		private void OnDestroy()
		{
			_assetBundleModel.Clear();
			_assetBundleModel = null;
			SpriteAtlasManager.atlasRequested -= RequestAtlas;
			RecycleObjRoot = null;
			Instance = null;
		}

		public void ReleaseForRestartGame()
		{
			foreach (AssetBundleModel.AssetBundleInfo keepAb in _assetBundleModel.KeepAbList)
			{
				UnloadAssetbundle(keepAb);
			}
			foreach (AssetBundleModel.AssetBundleInfo releaseAb in _assetBundleModel.ReleaseAbList)
			{
				UnloadAssetbundle(releaseAb);
			}
			ReleaseManualReleaseAb();
			_assetBundleModel.Clear();
		}

		public void Release()
		{
			_assetBundleModel.ClearAssetRecyclePools(false);
			foreach (AssetBundleModel.AssetBundleInfo releaseAb in _assetBundleModel.ReleaseAbList)
			{
				UnloadAssetbundle(releaseAb);
			}
			_assetBundleModel.ReleaseAbList.RemoveAll((AssetBundleModel.AssetBundleInfo x) => x.AB == null);
		}

		public void UnloadAssetbundle(AssetBundleModel.AssetBundleInfo abInfo)
		{
			_assetBundleModel.ReleaseAssetBundleInfo(abInfo);
		}

		public void UnloadAssetbundle(string abName)
		{
			abName = abName.ToLower();
			AssetBundleModel.AssetBundleInfo abInfo = _assetBundleModel.GetAssetBundleInfo(abName);
			_assetBundleModel.ReleaseAssetBundleInfo(abInfo);
		}

		public void ReleaseManualReleaseAb()
		{
			_assetBundleModel.ReleaseManualReleaseAb();
		}

		private void RequestAtlas(string tag, Action<SpriteAtlas> action)
		{
			StartCoroutine(LoadAtlasCo(tag, action));
		}

		private IEnumerator LoadAtlasCo(string tag, Action<SpriteAtlas> action)
		{
			Debug.LogFormat("LoadAtlasCo:{0}", tag);
			// The original only loads the bundle named after the atlas tag; action is never called.
			yield return LoadAssetBundleCo(tag);
		}

		public void LoadMainManifestAsync(Action callback = null)
		{
			if (AssetBundleModel.USE_ASSET_BUNDLE)
			{
				StartCoroutine(LoadManifestEnumerator(AssetBundleModel.GetGlobeManifestPath(), callback));
			}
			else
			{
				callback?.Invoke();
			}
		}

		private IEnumerator LoadManifestEnumerator(string mainPath, Action callback = null)
		{
			AssetBundleCreateRequest rRequest = AssetBundle.LoadFromFileAsync(mainPath);
			yield return rRequest;
			if (!rRequest.isDone)
			{
				Debug.LogWarningFormat("{0} Mainmanifest load faid ", mainPath);
				callback?.Invoke();
				yield break;
			}
			if (rRequest.assetBundle == null)
			{
				rRequest = AssetBundle.LoadFromFileAsync(AssetBundleModel.GlobeManifestPath);
				yield return rRequest;
				if (!rRequest.isDone)
				{
					Debug.LogWarningFormat("{0} Mainmanifest load faid ", mainPath);
					callback?.Invoke();
					yield break;
				}
			}
			if (!(rRequest.assetBundle != null))
			{
				Debug.LogWarningFormat("Fail load Mainmanifest's  all assets at {0}", mainPath);
				callback?.Invoke();
				yield break;
			}
			AssetBundleRequest rABReq = rRequest.assetBundle.LoadAllAssetsAsync();
			yield return rABReq;
			if (rABReq.isDone)
			{
				AssetBundleManifest manifest = rABReq.asset as AssetBundleManifest;
				string[] allAssetBundles = manifest.GetAllAssetBundles();
				foreach (string abName in allAssetBundles)
				{
					string[] dependencies = manifest.GetAllDependencies(abName);
					AssetBundleModel.AssetBundleInfo abInfo = new AssetBundleModel.AssetBundleInfo();
					abInfo.ABName = abName;
					abInfo.DependenceAB = dependencies;
					if (abName.StartsWith(AssetBundleModel.AssetBundleDirCfg.ToLower()) || abName.StartsWith(AssetBundleModel.AssetBundleDirShaders.ToLower()) || abName.StartsWith(AssetBundleModel.AssetBundleDirUICommon.ToLower()) || abName.StartsWith(AssetBundleModel.AssetBundleDirUIMainCommon.ToLower()) || abName.StartsWith(AssetBundleModel.AssetBundleDirAudio.ToLower()) || abName.StartsWith(AssetBundleModel.AssetBundleDirMaterials.ToLower()) || abName.StartsWith(AssetBundleModel.AssetBundleDirLua.ToLower()))
					{
						abInfo.Lty = AssetBundleModel.LoadType.Keep;
					}
					_assetBundleModel.AddAssetBundleInfo(abName, abInfo);
				}
			}
			rRequest.assetBundle.Unload(true);
			rABReq = null;
			callback?.Invoke();
			yield return null;
		}

		public void LoadAssetBundleAsync(string[] abNames, Action callback = null)
		{
			if (AssetBundleModel.USE_ASSET_BUNDLE && abNames != null && abNames.Length != 0)
			{
				StartCoroutine(LoadAssetBundleCo(abNames, callback));
			}
			else
			{
				callback?.Invoke();
			}
		}

		public IEnumerator LoadAssetBundleCo(string[] abNames, Action callback = null)
		{
			if (!AssetBundleModel.USE_ASSET_BUNDLE)
			{
				callback?.Invoke();
				yield break;
			}
			foreach (string abName in abNames)
			{
				yield return LoadAssetBundleCo(abName);
			}
			callback?.Invoke();
			yield return null;
		}

		public void LoadAssetBundleAsync(string abName, Action callback = null)
		{
			if (AssetBundleModel.USE_ASSET_BUNDLE)
			{
				StartCoroutine(LoadAssetBundleCo(abName, callback));
			}
			else
			{
				callback?.Invoke();
			}
		}

		public IEnumerator LoadAssetBundleCo(string abName, Action callback = null)
		{
			if (!AssetBundleModel.USE_ASSET_BUNDLE)
			{
				callback?.Invoke();
				yield break;
			}
			abName = abName.ToLower();
			AssetBundleModel.AssetBundleInfo abInfo = _assetBundleModel.GetAssetBundleInfo(abName);
			if (abInfo == null)
			{
				Debug.LogWarningFormat("{0} assetbundle not found", abName);
				callback?.Invoke();
				yield break;
			}
			if (abInfo.DependenceAB != null)
			{
				string[] dependenceAB = abInfo.DependenceAB;
				foreach (string dependenceABName in dependenceAB)
				{
					AssetBundleModel.AssetBundleInfo dependenceABInfo = _assetBundleModel.GetAssetBundleInfo(dependenceABName);
					if (dependenceABInfo == null || !(dependenceABInfo.AB == null))
					{
						continue;
					}
					AssetBundleCreateRequest reqDependence = AssetBundle.LoadFromFileAsync(AssetBundleModel.GetResBasePath(dependenceABName));
					yield return reqDependence;
					if (!reqDependence.isDone)
					{
						// The original stops here without calling callback.
						Debug.LogWarningFormat("{0} assetbundle load faid ", abName);
						yield break;
					}
					if (reqDependence.assetBundle != null)
					{
						dependenceABInfo.AB = reqDependence.assetBundle;
						_assetBundleModel.AddReleaseAb(dependenceABInfo);
						string[] allAssetNames = dependenceABInfo.AB.GetAllAssetNames();
						foreach (string key in allAssetNames)
						{
							if (!_assetBundleModel.AssetPathMap.ContainsKey(key))
							{
								_assetBundleModel.AssetPathMap.Add(key, dependenceABName);
							}
						}
					}
				}
			}
			if (abInfo.AB != null)
			{
				Debug.LogWarningFormat("{0} assetbundle have loaded", abName);
				callback?.Invoke();
				yield break;
			}
			AssetBundleCreateRequest req = AssetBundle.LoadFromFileAsync(AssetBundleModel.GetResBasePath(abName));
			yield return req;
			if (!req.isDone)
			{
				Debug.LogWarningFormat("{0} assetbundle load faid ", abName);
				callback?.Invoke();
				yield break;
			}
			if (req.assetBundle != null)
			{
				abInfo.AB = req.assetBundle;
				_assetBundleModel.AddReleaseAb(abInfo);
				string[] allAssetNames2 = abInfo.AB.GetAllAssetNames();
				foreach (string key2 in allAssetNames2)
				{
					if (!_assetBundleModel.AssetPathMap.ContainsKey(key2))
					{
						_assetBundleModel.AssetPathMap.Add(key2, abName);
					}
				}
			}
			callback?.Invoke();
			yield return null;
		}

		public void LoadAssetAsync<T>(string[] assetNames, Action callback = null) where T : UnityEngine.Object
		{
			if (assetNames != null && assetNames.Length != 0)
			{
				StartCoroutine(LoadAssetCo<T>(assetNames, callback));
			}
			else
			{
				callback?.Invoke();
			}
		}

		public IEnumerator LoadAssetCo<T>(string[] assetNames, Action callback = null) where T : UnityEngine.Object
		{
			foreach (string assetName in assetNames)
			{
				yield return LoadAssetCo<T>(assetName);
			}
			callback?.Invoke();
			yield return null;
		}

		public void LoadAssetAsync<T>(string assetName, Action<T> callback) where T : UnityEngine.Object
		{
			if (string.IsNullOrEmpty(assetName))
			{
				callback?.Invoke(null);
			}
			else
			{
				StartCoroutine(LoadAssetCo(assetName, callback));
			}
		}

		public IEnumerator LoadAssetCo<T>(string assetName, Action<T> callback = null) where T : UnityEngine.Object
		{
			assetName = assetName.ToLower();
			string newName;
			int index;
			ParseAssetFileName(assetName, out newName, out index);
			assetName = newName;
			string abName;
			_assetBundleModel.AssetPathMap.TryGetValue(assetName, out abName);
			if (string.IsNullOrEmpty(abName)) abName = RevivalBundleOf(assetName);   // REVIVAL: see RevivalBundleOf
			if (string.IsNullOrEmpty(abName) && RevivalNotInContent(assetName))
			{
				yield break;   // as a failed load below: no callback
			}
			if (string.IsNullOrEmpty(abName))
			{
				string heroCom = "Hero_Com".ToLower();
				int length = assetName.Contains(heroCom) ? assetName.LastIndexOf('/') : assetName.LastIndexOf('.');
				abName = assetName.Substring(0, length) + AssetBundleModel.AssetBundleSuffix;
				yield return LoadAssetBundleCo(abName);
			}
			AssetBundleModel.AssetBundleInfo abInfo = _assetBundleModel.GetAssetBundleInfo(abName);
			if (abInfo.AB == null && !string.IsNullOrEmpty(abInfo.ABName))
			{
				abName = abInfo.ABName;
				yield return LoadAssetBundleCo(abInfo.ABName);
			}
			if (abInfo.AB == null)
			{
				int length2 = assetName.LastIndexOf('.');
				abName = assetName.Substring(0, length2) + AssetBundleModel.AssetBundleSuffix;
				yield return LoadAssetBundleCo(abName);
			}
			if (abInfo.AB == null)
			{
				Debug.LogWarningFormat(" LoadAssetBundle {0} faid ", abName);
				yield break;
			}
			AssetBundleRequest req = null;
			if (index != -1)
			{
				req = abInfo.AB.LoadAllAssetsAsync<T>();
				yield return req;
				if (!req.isDone)
				{
					Debug.LogWarning("fail load ");
				}
				else if (index < req.allAssets.Length && callback != null)
				{
					callback(req.allAssets[index] as T);
				}
			}
			else
			{
				req = abInfo.AB.LoadAssetAsync<T>(assetName);
				yield return req;
				if (!req.isDone)
				{
					Debug.LogWarning("fail load ");
				}
				else if (callback != null)
				{
					callback(req.asset as T);
				}
			}
			yield return null;
		}

		public void PreLoadPrefabAsync<T>(string assetName, Action<T> callback) where T : RecycleAsset
		{
			LoadPrefabAsync(assetName, true, callback);
		}

		public void LoadPrefabAsync<T>(string assetName, Action<T> callback) where T : RecycleAsset
		{
			LoadPrefabAsync(assetName, false, callback);
		}

		private void LoadPrefabAsync<T>(string assetName, bool isPreLoad, Action<T> callback) where T : RecycleAsset
		{
			assetName = assetName.ToLower();
			T ret = null;
			if (string.IsNullOrEmpty(assetName))
			{
				// PORT?: the original calls callback here and then carries on (no return).
				callback?.Invoke(ret);
			}
			RecycleAsset recycleAsset = _assetBundleModel.GetAssetRecyclePool(assetName).GetRecycleAsset();
			if (recycleAsset == null)
			{
				LoadAssetAsync(assetName, delegate(GameObject go)
				{
					if (go == null)
					{
						Debug.LogWarningFormat("LoadRecycleObject Error: {0} LoadAsset Failed!", assetName);
						// PORT?: no return in the original; Instantiate(null) below then throws.
						callback?.Invoke(ret);
					}
					GameObject gameObject = UnityEngine.Object.Instantiate(go);
					AddSpecialComponent(gameObject);
					ret = gameObject.GetComponent<T>();
					if (ret == null)
					{
						ret = gameObject.AddComponent<T>();
					}
					ret.SetAssetKey(assetName);
					if (isPreLoad)
					{
						ret.DoRecycle();
					}
					else
					{
						ret.OnReset();
						ret.gameObject.SetActive(true);
					}
					callback?.Invoke(ret);
				});
				return;
			}
			ret = recycleAsset as T;
			if (isPreLoad)
			{
				ret.DoRecycle();
			}
			else
			{
				ret.OnReset();
				ret.gameObject.SetActive(true);
			}
			callback?.Invoke(ret);
		}

		public IEnumerator PreLoadPrefabCo<T>(string[] assetNames, Action callback = null) where T : RecycleAsset
		{
			foreach (string assetName in assetNames)
			{
				yield return PreLoadPrefabCo<T>(assetName);
			}
			callback?.Invoke();
			yield return null;
		}

		public IEnumerator PreLoadPrefabCo<T>(string assetName, Action<T> callback = null) where T : RecycleAsset
		{
			assetName = assetName.ToLower();
			T ret = null;
			if (string.IsNullOrEmpty(assetName))
			{
				callback?.Invoke(ret);
				yield break;
			}
			RecycleAsset recycleAsset = _assetBundleModel.GetAssetRecyclePool(assetName).GetRecycleAsset();
			if (recycleAsset == null)
			{
				yield return LoadAssetCo(assetName, delegate(GameObject go)
				{
					if (go == null)
					{
						Debug.LogWarningFormat("LoadRecycleObject Error: {0} LoadAsset Failed!", assetName);
					}
					else
					{
						GameObject gameObject = UnityEngine.Object.Instantiate(go);
						AddSpecialComponent(gameObject);
						ret = gameObject.GetComponent<T>();
						if (ret == null)
						{
							ret = gameObject.AddComponent<T>();
						}
						ret.SetAssetKey(assetName);
						ret.DoRecycle();
					}
					callback?.Invoke(ret);
				});
			}
			else
			{
				ret = recycleAsset as T;
				ret.DoRecycle();
				callback?.Invoke(ret);
			}
			yield return null;
		}

		public void LoadAssetBundle(string[] abNames)
		{
			for (int i = 0; i < abNames.Length; i++)
			{
				LoadAssetBundle(abNames[i]);
			}
		}

		public void LoadAssetBundle(string abName)
		{
			if (!AssetBundleModel.USE_ASSET_BUNDLE)
			{
				return;
			}
			abName = abName.ToLower();
			AssetBundleModel.AssetBundleInfo abInfo = _assetBundleModel.GetAssetBundleInfo(abName);
			if (abInfo == null)
			{
				Debug.LogWarningFormat("{0} assetbundle not found", abName);
				return;
			}
			string[] dependenceAB = abInfo.DependenceAB;
			if (dependenceAB != null && dependenceAB.Length >= 1)
			{
				for (int i = 0; i < dependenceAB.Length; i++)
				{
					string dependenceABName = dependenceAB[i];
					AssetBundleModel.AssetBundleInfo dependenceABInfo = _assetBundleModel.GetAssetBundleInfo(dependenceABName);
					if (!(dependenceABInfo.AB == null))
					{
						continue;
					}
					AssetBundle assetBundle = AssetBundle.LoadFromFile(AssetBundleModel.GetResBasePath(dependenceABName));
					if (assetBundle != null)
					{
						dependenceABInfo.AB = assetBundle;
						_assetBundleModel.AddReleaseAb(dependenceABInfo);
						string[] allAssetNames = dependenceABInfo.AB.GetAllAssetNames();
						for (int j = 0; j < allAssetNames.Length; j++)
						{
							string key = allAssetNames[j];
							if (!_assetBundleModel.AssetPathMap.ContainsKey(key))
							{
								_assetBundleModel.AssetPathMap.Add(key, dependenceABName);
							}
						}
					}
				}
			}
			if (!(abInfo.AB == null))
			{
				return;
			}
			AssetBundle assetBundle2 = AssetBundle.LoadFromFile(AssetBundleModel.GetResBasePath(abName));
			if (assetBundle2 == null)
			{
				return;
			}
			abInfo.AB = assetBundle2;
			_assetBundleModel.AddReleaseAb(abInfo);
			string[] allAssetNames2 = abInfo.AB.GetAllAssetNames();
			for (int k = 0; k < allAssetNames2.Length; k++)
			{
				string key2 = allAssetNames2[k];
				if (!_assetBundleModel.AssetPathMap.ContainsKey(key2))
				{
					_assetBundleModel.AssetPathMap.Add(key2, abName);
				}
			}
		}

		public T LoadAsset<T>(string assetName, AssetBundleModel.LoadType loadType = AssetBundleModel.LoadType.None) where T : UnityEngine.Object
		{
			if (string.IsNullOrEmpty(assetName))
			{
				return null;
			}
			assetName = assetName.ToLower();
			string newName;
			int index;
			ParseAssetFileName(assetName, out newName, out index);
			string abName;
			_assetBundleModel.AssetPathMap.TryGetValue(newName, out abName);
			if (string.IsNullOrEmpty(abName)) abName = RevivalBundleOf(newName);   // REVIVAL: see RevivalBundleOf
			if (string.IsNullOrEmpty(abName) && RevivalNotInContent(newName))
			{
				return null;
			}
			AssetBundle assetBundle = null;
			if (string.IsNullOrEmpty(abName))
			{
				string heroCom = "Hero_Com".ToLower();
				int length = newName.Contains(heroCom) ? newName.LastIndexOf('/') : newName.LastIndexOf('.');
				abName = newName.Substring(0, length) + AssetBundleModel.AssetBundleSuffix;
				assetBundle = AssetBundle.LoadFromFile(AssetBundleModel.GetResBasePath(abName));
				if (assetBundle == null)
				{
					Debug.LogError("LoadABFromFile " + abName + " fail");
					CheckDownloadMgr.CheckNeedDownloadFile(abName);
					return null;
				}
			}
			AssetBundleModel.AssetBundleInfo abInfo = _assetBundleModel.GetAssetBundleInfo(abName);
			if (abInfo == null)
			{
				Debug.LogWarningFormat("GetAssetBundleInfo() abName:{0} is not Exist!", abName);
				return null;
			}
			if (abInfo.AB == null)
			{
				if (assetBundle == null && !string.IsNullOrEmpty(abInfo.ABName))
				{
					assetBundle = AssetBundle.LoadFromFile(AssetBundleModel.GetResBasePath(abInfo.ABName));
					Debug.LogWarningFormat("load ab immediately :{0}", abInfo.ABName);
					abName = abInfo.ABName;
				}
				if (assetBundle == null)
				{
					int length2 = newName.LastIndexOf('.');
					abName = newName.Substring(0, length2) + AssetBundleModel.AssetBundleSuffix;
					assetBundle = AssetBundle.LoadFromFile(AssetBundleModel.GetResBasePath(abName));
				}
				if (assetBundle != null)
				{
					abInfo.AB = assetBundle;
					_assetBundleModel.AddReleaseAb(abInfo);
					string[] allAssetNames = abInfo.AB.GetAllAssetNames();
					foreach (string key in allAssetNames)
					{
						if (!_assetBundleModel.AssetPathMap.ContainsKey(key))
						{
							_assetBundleModel.AssetPathMap.Add(key, abName);
						}
					}
				}
			}
			if (loadType == AssetBundleModel.LoadType.ManualRelease)
			{
				abInfo.Lty = loadType;
				_assetBundleModel.ReleaseAbList.RemoveAll((AssetBundleModel.AssetBundleInfo x) => x.ABName.Equals(abName));
				_assetBundleModel.AddManualReleaseAb(abInfo);
			}
			// As in the original: if the bundle could not be loaded, abInfo.AB is null and this throws.
			if (index != -1)
			{
				return LoadMultipleAsset<T>(abInfo.AB, index);
			}
			return abInfo.AB.LoadAsset<T>(newName);
		}

		public T LoadPrefab<T>(string assetName, bool isPreLoad = false) where T : RecycleAsset
		{
			if (string.IsNullOrEmpty(assetName))
			{
				return null;
			}
			assetName = assetName.ToLower();
			RecycleAsset recycleAsset = _assetBundleModel.GetAssetRecyclePool(assetName).GetRecycleAsset();
			T ret;
			if (recycleAsset == null)
			{
				GameObject go = LoadAsset<GameObject>(assetName);
				if (go == null)
				{
					Debug.LogWarningFormat("LoadPrefab Error: {0} LoadAsset Failed!", assetName);
					return null;
				}
				GameObject gameObject = UnityEngine.Object.Instantiate(go);
				AddSpecialComponent(gameObject);
				ret = gameObject.GetComponent<T>();
				if (ret == null)
				{
					ret = gameObject.AddComponent<T>();
				}
				ret.SetAssetKey(assetName);
			}
			else
			{
				ret = recycleAsset as T;
			}
			if (isPreLoad)
			{
				ret.DoRecycle();
			}
			else
			{
				ret.OnReset();
				ret.gameObject.SetActive(true);
			}
			return ret;
		}

		public T LoadPrefabNotPool<T>(string assetName) where T : UnityEngine.Object
		{
			if (string.IsNullOrEmpty(assetName))
			{
				return null;
			}
			assetName = assetName.ToLower();
			GameObject go = LoadAsset<GameObject>(assetName);
			if (go == null)
			{
				Debug.LogWarningFormat("LoadPrefab Error: {0} LoadAsset Failed!", assetName);
				return null;
			}
			GameObject gameObject = UnityEngine.Object.Instantiate(go);
			AddSpecialComponent(gameObject);
			return (T)(UnityEngine.Object)gameObject;
		}

		private T LoadMultipleAsset<T>(AssetBundle ab, int i) where T : UnityEngine.Object
		{
			if (ab == null)
			{
				return null;
			}
			T[] array = ab.LoadAllAssets<T>();
			if (array.Length > i)
			{
				return array[i];
			}
			return null;
		}

		private T LoadMultipleAssetByEditor<T>(string name, int i) where T : UnityEngine.Object
		{
			// Editor-only (AssetDatabase) in the original; the player build only keeps the IsNullOrEmpty check.
			string.IsNullOrEmpty(name);
			return null;
		}

		private void ParseAssetFileName(string name, out string newName, out int index)
		{
			int result = 0;
			newName = name;
			index = -1;
			if (string.IsNullOrEmpty(name) || (!name.Contains(AssetBundleModel.AssetBundNameMultiple) && !name.Contains("|")))
			{
				newName = AliasByExtension(newName);
				return;
			}
			string[] array = name.Split('|');
			if (array.Length == 2)
			{
				newName = array[0];
				int.TryParse(array[1], out result);
				index = result;
			}
			newName = AliasByExtension(newName);
		}

		// REVIVAL: the game learns which bundle holds an asset only once that bundle has been loaded (AssetPathMap is filled
		// from loaded bundles' asset names); for an asset no earlier step loaded it guesses a bundle named after the file,
		// which fails (e.g. the battle's idle tutorial tip outside tutorial levels). The content ships the full index
		// (assetmap.tsv: asset path, tab, bundle; written by NativeBuild from the bundle map): consulted only when the
		// map has no entry, so everything that already resolved resolves as before.
		private static System.Collections.Generic.Dictionary<string, string> _revivalAssetIndex;

		private static string RevivalBundleOf(string assetName)
		{
			if (_revivalAssetIndex == null)
			{
				_revivalAssetIndex = new System.Collections.Generic.Dictionary<string, string>();
				string file = System.IO.Path.Combine(Revival.Game.Entry.HotDir ?? string.Empty, "assetmap.tsv");
				if (System.IO.File.Exists(file))
				{
					foreach (string line in System.IO.File.ReadAllLines(file))
					{
						int tab = line.IndexOf('	');
						if (tab > 0) _revivalAssetIndex[line.Substring(0, tab)] = line.Substring(tab + 1);
					}
				}
			}
			return assetName != null && _revivalAssetIndex.TryGetValue(assetName, out string b) ? b : null;
		}

		// REVIVAL: is this asset in the content? (The voice fallback, LanguageMgr.GetLanguageVoice.) Without an index: yes.
		public static bool RevivalInContent(string assetPath)
		{
			return RevivalBundleOf(assetPath.ToLowerInvariant()) != null || _revivalAssetIndex.Count == 0;
		}

		// REVIVAL: when neither the loaded bundles nor the full index know an asset, the game guesses a bundle named after
		// the file. If that bundle is not one of the content's bundles either, the guess can only fail (three errors per
		// try, every time the asset is asked for): seen with the Circle's Official posts 69-73, which name pictures
		// (sglpic_officialcircle_image69..73) that no copy of the game has; the post shows without its picture either way,
		// as on the old APK. Noted once per asset. Without an index (old content) the game guesses as before.
		private static System.Collections.Generic.HashSet<string> _revivalBundles;
		private static readonly System.Collections.Generic.HashSet<string> _revivalMissing = new System.Collections.Generic.HashSet<string>();

		private static bool RevivalNotInContent(string assetName)
		{
			if (string.IsNullOrEmpty(assetName) || RevivalBundleOf(assetName) != null || _revivalAssetIndex.Count == 0)
			{
				return false;
			}
			if (_revivalBundles == null)
			{
				_revivalBundles = new System.Collections.Generic.HashSet<string>(_revivalAssetIndex.Values);
			}
			// the guess LoadAsset / LoadAssetCo make
			string heroCom = "Hero_Com".ToLower();
			int length = assetName.Contains(heroCom) ? assetName.LastIndexOf('/') : assetName.LastIndexOf('.');
			if (length <= 0 || _revivalBundles.Contains(assetName.Substring(0, length) + AssetBundleModel.AssetBundleSuffix))
			{
				return false;
			}
			if (_revivalMissing.Add(assetName))
			{
				Debug.Log("[AssetBundleManager] not in the content: " + assetName);
			}
			return true;
		}

		// REVIVAL: the rebuilt bundles keep the original asset paths, but AssetRipper exported some assets under another
		// extension (a sprite the game asks for as ".../x.png" is ".../x.asset" in the bundle). If the exact path is not
		// mapped but the same path with another extension is, use that one.
		private System.Collections.Generic.Dictionary<string, string> _pathNoExt = new System.Collections.Generic.Dictionary<string, string>();
		private int _pathNoExtCount = -1;

		private string AliasByExtension(string name)
		{
			if (string.IsNullOrEmpty(name) || _assetBundleModel == null || _assetBundleModel.AssetPathMap.ContainsKey(name))
			{
				return name;
			}
			var map = _assetBundleModel.AssetPathMap;
			if (_pathNoExtCount != map.Count)
			{
				_pathNoExt.Clear();
				foreach (string key in map.Keys)
				{
					int dot = key.LastIndexOf('.');
					string k = dot > key.LastIndexOf('/') ? key.Substring(0, dot) : key;
					if (!_pathNoExt.ContainsKey(k)) _pathNoExt.Add(k, key);
				}
				_pathNoExtCount = map.Count;
			}
			int d = name.LastIndexOf('.');
			string noExt = d > name.LastIndexOf('/') ? name.Substring(0, d) : name;
			return _pathNoExt.TryGetValue(noExt, out string real) ? real : name;
		}

		public void AddSpecialComponent(GameObject go)
		{
			AddAutoScaleTextComponent(go);
		}

		private void AddAutoScaleTextComponent(GameObject go)
		{
			if (Constant.AutoScaleTextComponent && !(go == null) && go.GetComponent<AutoScaleText>() == null)
			{
				go.AddComponent<AutoScaleText>();
			}
		}

		private void AddAutoChangeTextFontByLangComponent(GameObject go)
		{
			if (!(go == null) && go.GetComponent<AutoChangeTextFontByLang>() == null)
			{
				go.AddComponent<AutoChangeTextFontByLang>();
			}
		}

		public GameObject LoadWindow(string assetName)
		{
			Intent intent = new Intent(new LayerType(assetName));
			// 0x92 = ACTION_ANIM_SCALE | ACTION_BG_GRAY | ACTION_TOUCH_BLOCK
			intent.SetAction(146);
			BaseLayer baseLayer = LayerManager.GetInstance().ShowLayerObj(intent);
			if (baseLayer == null)
			{
				Debug.LogErrorFormat("打开lua界面:{0}失败！", assetName);
				return null;
			}
			return baseLayer.transform.gameObject;
		}

		public GameObject LuaLoadPrefabNotPool(string assetName)
		{
			GameObject gameObject = Instance.LoadPrefabNotPool<GameObject>(assetName);
			if (gameObject == null)
			{
				Debug.LogFormat("LuaLoadPrefabNotPool {0} failed !", assetName);
				return null;
			}
			return gameObject;
		}

		public AudioClip LuaLoadAudio(string assetNuame)
		{
			return Instance.LoadAsset<AudioClip>(assetNuame);
		}

		public Texture2D LuaLoadTexture(string assetName)
		{
			return Instance.LoadAsset<Texture2D>(assetName);
		}

		public Sprite LuaLoadSprite(string assetName)
		{
			// PORT?: the original calls GetResourceCode and discards the result; the sprite is loaded by assetName.
			LoadConfigMgr.GetResourceCode(assetName);
			return Instance.LoadAsset<Sprite>(assetName);
		}

		public Sprite LuaLoadSpriteFormResources(string assetName)
		{
			return Resources.Load<Sprite>(assetName);
		}

		public Font LuaLoadFont(string assetName)
		{
			return Instance.LoadAsset<Font>(assetName);
		}

		public TextAsset LuaLoadTextAsset(string assetName)
		{
			return Instance.LoadAsset<TextAsset>(assetName);
		}

		public byte[] LoadCode(string assetName)
		{
			TextAsset textAsset = Instance.LoadAsset<TextAsset>(assetName);
			if (textAsset != null)
			{
				return textAsset.bytes;
			}
			return null;
		}

		public void DownFromURLSprite(string url, Image img)
		{
			if (!string.IsNullOrEmpty(url))
			{
				StartCoroutine(DownSprite(url, img));
			}
		}

		private IEnumerator DownSprite(string url, Image img)
		{
			using (UnityWebRequest webRequest = new UnityWebRequest(url))
			{
				DownloadHandlerTexture texDl = new DownloadHandlerTexture(true);
				webRequest.downloadHandler = texDl;
				yield return webRequest.SendWebRequest();
				// Unity 6: isNetworkError (ConnectionError or DataProcessingError) / isHttpError (ProtocolError) became result checks.
				if (webRequest.result != UnityWebRequest.Result.ConnectionError && webRequest.result != UnityWebRequest.Result.DataProcessingError && webRequest.result != UnityWebRequest.Result.ProtocolError && img != null && img.rectTransform != null)
				{
					Vector2 sizeDelta = img.rectTransform.sizeDelta;
					int height = texDl.texture.height;
					int width = texDl.texture.width;
					Texture2D texture = texDl.texture;
					img.sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f));
					float num = sizeDelta.x * (float)height / (float)width;
					img.rectTransform.sizeDelta = new Vector2(sizeDelta.x, num);
					Transform parent = img.transform.parent;
					RectTransform rectTransform = parent.transform as RectTransform;
					rectTransform.sizeDelta = new Vector2(rectTransform.sizeDelta.x, num + 36f);
					RectTransform rectTransform2 = parent.parent as RectTransform;
					Text componentInChildren = rectTransform2.GetComponentInChildren<Text>();
					componentInChildren.rectTransform.sizeDelta = new Vector2(componentInChildren.rectTransform.sizeDelta.x, componentInChildren.preferredHeight);
					rectTransform2.sizeDelta = new Vector2(rectTransform2.sizeDelta.x, num + componentInChildren.preferredHeight + 36f + 10f);
					webRequest.Dispose();
				}
			}
		}
	}
}
