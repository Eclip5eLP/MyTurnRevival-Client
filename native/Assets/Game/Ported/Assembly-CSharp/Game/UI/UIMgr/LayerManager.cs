// Ported: all (incl. <>c / DisplayClass23 / DisplayClass31 lambdas). Nothing left PORT? (Type vslot 33 = get_BaseType).
// Faithful quirks kept: OnExitLayer/CloseLayerDataByName remove the found intent only when its index is > 0;
// Show calls LoginController.ShowAccountErrorDialog(true) after every layer it shows.
using System;
using System.Collections.Generic;
using Game.Controller;
using Game.Manager;
using Tools;
using UnityEngine;

namespace Game.UI.UIMgr
{
	public class LayerManager
	{
		public const int SortingOrderStep = 10;

		private static LayerManager _mLayerManager;

		public static Func<string, GameObject> delegateSyncLoadUI;

		private Dictionary<string, SceneData> _mSceneDataDict = new Dictionary<string, SceneData>();

		private Dictionary<LayerType, GameObject> _mLayerDict = new Dictionary<LayerType, GameObject>();

		private List<List<Intent>> _mIntentList = new List<List<Intent>>();

		private Transform _canvas;

		private bool _mEnableLayerAnim;

		public static LayerManager GetInstance()
		{
			if (_mLayerManager == null)
			{
				_mLayerManager = new LayerManager();
				UiBind.Bind();
			}
			return _mLayerManager;
		}

		public Transform GetRootCanvas()
		{
			return _canvas;
		}

		internal void UnBlockPanertLayer()
		{
			Intent intent = FindPanertIntent();
			if (intent == null)
			{
				return;
			}
			CanvasGroup component = GetSingleUI(intent.LayerType).GetComponent<CanvasGroup>();
			if (!intent.CheckAction(Intent.ACTION_TOUCH_NONE) && component != null)
			{
				component.blocksRaycasts = true;
			}
		}

		internal void StoreData(string sceneName, bool isStoreData)
		{
			if (string.IsNullOrEmpty(sceneName))
			{
				return;
			}
			if (isStoreData)
			{
				SceneData sceneData = new SceneData();
				foreach (List<Intent> mIntent in _mIntentList)
				{
					foreach (Intent item in mIntent)
					{
						_mLayerDict[item.LayerType].GetComponent<BaseLayer>().OnSaveInstanceState(item.NewOutState());
					}
					mIntent.RemoveAll((Intent x) => x.CheckAction(Intent.ACTION_DONOT_STORE));
				}
				sceneData.intentList.AddRange(_mIntentList);
				_mSceneDataDict[sceneName] = sceneData;
			}
			Clear();
		}

		private bool RestoreData()
		{
			SceneData sceneData = RestoreSceneData(GameSceneManager.GetCurScene().name);
			if (sceneData == null)
			{
				return false;
			}
			foreach (List<Intent> intent in sceneData.intentList)
			{
				foreach (Intent item in intent)
				{
					item.SetAction(Intent.ACTION_RESTORE_DATA);
					_mEnableLayerAnim = false;
					Show(item);
				}
			}
			_mEnableLayerAnim = true;
			return true;
		}

		private SceneData RestoreSceneData(string sceneName)
		{
			SceneData value = null;
			if (string.IsNullOrEmpty(sceneName))
			{
				return null;
			}
			_mSceneDataDict.TryGetValue(sceneName, out value);
			_mSceneDataDict.Remove(sceneName);
			return value;
		}

		public void ClearSceneData()
		{
			_mSceneDataDict.Clear();
			_mLayerDict.Clear();
			_mIntentList.Clear();
		}

		private void CLearAndRefreshAllLayer()
		{
			List<Intent> list = _mIntentList[0];
			for (int num = list.Count - 1; num >= 0; num--)
			{
				BaseLayer exiting = GetSingleUI(list[num].LayerType).GetComponent<BaseLayer>();
				exiting.OnExit();
				Revival.Game.LuaHooks.Layer("Exit", exiting);   // REVIVAL: Lua mod hook
				// REVIVAL: after a language switch every button of the lobby had a red dot
				foreach (CommonRedPoint dot in exiting.GetComponentsInChildren<CommonRedPoint>(true))
				{
					dot.Release();
				}
				DestroySingleUI(list[num].LayerType);
			}
			List<List<Intent>> list2 = new List<List<Intent>>();
			list2.AddRange(_mIntentList);
			List<Intent> list3 = list2[0];
			ClearSceneData();
			foreach (Intent item in list3)
			{
				_mEnableLayerAnim = false;
				Show(item);
			}
			list2.Clear();
		}

		private void BindRootCanvas(Transform canvas)
		{
			if (canvas != null)
			{
				_canvas = canvas;
			}
			DetachChildrenInRootCanvas();
		}

		private void DetachChildrenInRootCanvas()
		{
			if (_canvas == null)
			{
				return;
			}
			foreach (Transform item in _canvas)
			{
				UnityEngine.Object.Destroy(item.gameObject);
			}
		}

		private BaseLayer Show(Intent nextIntent)
		{
			if (RestoreData())
			{
				Debug.LogWarning("Restore all layer......");
				return null;
			}
			if (nextIntent.CheckAction(Intent.ACTION_ROOT_LAYER))
			{
				ClearInSetRootLayer();
			}
			else
			{
				Intent intent = PeekOrNull();
				if (intent != null && intent.LayerType == nextIntent.LayerType)
				{
					Debug.LogWarning("Can not add same layer:" + nextIntent.LayerType.ToString());
					return null;
				}
				if (CheckSameLayer(nextIntent))
				{
					Debug.LogWarning("Have same layer:" + nextIntent.LayerType.ToString() + ", close same layer");
					CloseLayerJustName(nextIntent);
				}
				OnPauseLayer(nextIntent);
			}
			BaseLayer result = OnEnterLayer(nextIntent);
			Singleton<LoginController>.Ref().ShowAccountErrorDialog(true);
			return result;
		}

		private void ShowForResult(Intent nextIntent, int requestCode)
		{
			Intent intent = PeekOrNull();
			if (intent != null)
			{
				nextIntent.RequestCode = requestCode;
				nextIntent.ParentIntent = intent;
			}
			Show(nextIntent);
		}

		private bool CheckLeftRootLayer()
		{
			if (_mIntentList.Count == 1)
			{
				return _mIntentList[0].Count == 1;
			}
			return false;
		}

		private void Close()
		{
			if (CheckLeftRootLayer())
			{
				return;
			}
			if (_mIntentList.Count != 0)
			{
				OnExitLayer(PeekList());
			}
			if (_mIntentList.Count == 0)
			{
				return;
			}
			List<Intent> list = PeekList();
			if (list != null && list.Count != 0)
			{
				Intent lastIntent = PeekIntent(list);
				if (lastIntent.CheckAction(Intent.ACTION_NOT_AUTO_CLOSE_LAYER))
				{
					lastIntent = PeekNextIntent(list);
				}
				OnResumeLayer(lastIntent);
			}
		}

		private void CloseLayerName2(Intent intent, bool isCheckLeftRootLayer = true)
		{
			if (_mIntentList.Count == 0 || (isCheckLeftRootLayer && CheckLeftRootLayer()))
			{
				return;
			}
			for (int num = _mIntentList.Count - 1; num >= 0; num--)
			{
				List<Intent> list = _mIntentList[num];
				for (int num2 = list.Count - 1; num2 >= 0; num2--)
				{
					if (list[num2].LayerType == intent.LayerType)
					{
						if (num2 - 1 >= 0 && list.Count >= 1)
						{
							OnResumeLayer(list[num2 - 1]);
						}
						OnExitLayer(list, list[num2]);
						break;
					}
				}
			}
		}

		private void CloseLayerDataByName(Intent intent)
		{
			if (_mIntentList.Count == 0)
			{
				return;
			}
			for (int num = _mIntentList.Count - 1; num >= 0; num--)
			{
				List<Intent> list = _mIntentList[num];
				int i = list.Count;
				while (--i >= 0)
				{
					if (list[i].LayerType != intent.LayerType)
					{
						continue;
					}
					if (list.Count == 0)
					{
						break;
					}
					if (list[i] == null)
					{
						list[i] = PeekIntent(list);
					}
					int num2 = list.FindIndex((Intent x) => x.LayerType.Name.Equals(list[i].LayerType.Name));
					if (num2 > 0)
					{
						list.RemoveAt(num2);
					}
					if (list.Count == 0)
					{
						_mIntentList.Remove(list);
					}
					break;
				}
			}
		}

		private bool ExistsLayerName(Intent intent)
		{
			if (_mIntentList.Count == 0 || CheckLeftRootLayer())
			{
				return false;
			}
			bool result = false;
			for (int num = _mIntentList.Count - 1; num >= 0; num--)
			{
				List<Intent> list = _mIntentList[num];
				for (int num2 = list.Count - 1; num2 >= 0; num2--)
				{
					if (list[num2].LayerType == intent.LayerType)
					{
						result = true;
						break;
					}
				}
			}
			return result;
		}

		private void CloseLayerName(Intent intent)
		{
			if (_mIntentList.Count == 0 || CheckLeftRootLayer())
			{
				return;
			}
			List<Intent> list = null;
			bool found = false;
			for (int num = _mIntentList.Count - 1; num >= 0; num--)
			{
				list = _mIntentList[num];
				for (int num2 = list.Count - 1; num2 >= 0; num2--)
				{
					if (list[num2].LayerType == intent.LayerType)
					{
						found = true;
						break;
					}
				}
				if (found)
				{
					break;
				}
			}
			if (!found)
			{
				return;
			}
			for (int num3 = list.Count - 1; num3 >= 0; num3--)
			{
				LayerType layerType = list[num3].LayerType;
				OnExitLayer(list, list[num3]);
				if (layerType == intent.LayerType)
				{
					if (num3 - 1 >= 0 && list.Count >= 1)
					{
						OnResumeLayer(list[num3 - 1]);
					}
					break;
				}
			}
		}

		private void CloseToLayer(Intent intent)
		{
			if (_mIntentList.Count == 0 || CheckLeftRootLayer())
			{
				return;
			}
			List<Intent> list = null;
			bool found = false;
			for (int num = _mIntentList.Count - 1; num >= 0; num--)
			{
				list = _mIntentList[num];
				for (int num2 = list.Count - 1; num2 >= 0; num2--)
				{
					if (list[num2].LayerType == intent.LayerType)
					{
						found = true;
						break;
					}
				}
				if (found)
				{
					break;
				}
			}
			if (!found)
			{
				return;
			}
			for (int num3 = list.Count - 1; num3 >= 0; num3--)
			{
				if (list[num3].LayerType == intent.LayerType)
				{
					list[num3] = intent;
					OnResumeLayer(intent);
					break;
				}
				OnExitLayer(list, list[num3]);
			}
		}

		private void Clear()
		{
			_canvas = null;
			foreach (KeyValuePair<LayerType, GameObject> item in _mLayerDict)
			{
				if (item.Value != null)
				{
					BaseLayer component = item.Value.GetComponent<BaseLayer>();
					if (component != null)
					{
						MessageCenter.RemoveMsgListener(component.GetType());
					}
				}
			}
			_mLayerDict.Clear();
			_mIntentList.Clear();
		}

		private void ClearInSetRootLayer()
		{
			DetachChildrenInRootCanvas();
			foreach (KeyValuePair<LayerType, GameObject> item in _mLayerDict)
			{
				if (item.Value != null)
				{
					BaseLayer component = item.Value.GetComponent<BaseLayer>();
					if (component != null)
					{
						MessageCenter.RemoveMsgListener(component.GetType());
					}
				}
			}
			_mLayerDict.Clear();
			_mIntentList.Clear();
		}

		// The layer prefab is loaded synchronously through delegateSyncLoadUI (UiBind -> UITools.LoadPrefab)
		// with LayerType.Path (= LoadConfigMgr.GetResourceCode(LayerType.Name)).
		private GameObject GetSingleUI(LayerType uiType)
		{
			if (_canvas == null)
			{
				return null;
			}
			if (_mLayerDict.ContainsKey(uiType))
			{
				if (!(_mLayerDict[uiType] == null))
				{
					return _mLayerDict[uiType];
				}
			}
			GameObject gameObject = null;
			if (delegateSyncLoadUI != null)
			{
				gameObject = delegateSyncLoadUI(uiType.Path);
			}
			if (gameObject == null)
			{
				Debug.LogWarningFormat("Can not sync load your ui prefab. LayerType == {0}", uiType.Path);
				return null;
			}
			gameObject.transform.SetParent(_canvas, false);
			gameObject.name = uiType.Name;
			_mLayerDict[uiType] = gameObject;
			return gameObject;
		}

		private void DestroySingleUI(LayerType uiType, bool immediate = false)
		{
			if (!_mLayerDict.ContainsKey(uiType))
			{
				return;
			}
			if (_mLayerDict[uiType] == null)
			{
				_mLayerDict.Remove(uiType);
				return;
			}
			BaseLayer component = _mLayerDict[uiType].GetComponent<BaseLayer>();
			if (immediate)
			{
				component.DestroySelfImmediate();
			}
			else
			{
				component.DestroySelf();
			}
			_mLayerDict.Remove(uiType);
		}

		private void OnExitLayer(List<Intent> curIntentList, Intent curIntent = null)
		{
			if (curIntentList.Count == 0)
			{
				return;
			}
			if (curIntent == null)
			{
				curIntent = PeekIntent(curIntentList);
				if (curIntent.CheckAction(Intent.ACTION_NOT_AUTO_CLOSE_LAYER))
				{
					curIntent = PeekNextIntent(curIntentList);
				}
				if (curIntent == null)
				{
					return;
				}
			}
			if (curIntent.CheckAction(Intent.ACTION_ROOT_LAYER))
			{
				return;
			}
			int num = curIntentList.FindIndex((Intent x) => x.LayerType.Name.Equals(curIntent.LayerType.Name));
			// The original removes only when the index is > 0 (cmp #1 / b.lt).
			if (num > 0)
			{
				curIntentList.RemoveAt(num);
			}
			if (curIntentList.Count == 0)
			{
				_mIntentList.Remove(curIntentList);
			}
			BaseLayer component = GetSingleUI(curIntent.LayerType).GetComponent<BaseLayer>();
			DestroySingleUI(curIntent.LayerType);
			component.OnExit();
			Revival.Game.LuaHooks.Layer("Exit", component);   // REVIVAL: Lua mod hook
		}

		private bool OnExitLayer(Intent intent)
		{
			if (_mIntentList.Count == 0)
			{
				return false;
			}
			bool result = false;
			for (int num = _mIntentList.Count - 1; num >= 0; num--)
			{
				List<Intent> list = _mIntentList[num];
				for (int num2 = list.Count - 1; num2 >= 0; num2--)
				{
					if (list[num2].LayerType == intent.LayerType)
					{
						result = true;
						break;
					}
				}
			}
			return result;
		}

		private void OnResumeLayer(Intent lastIntent)
		{
			if (lastIntent != null)
			{
				BaseLayer resumed = GetSingleUI(lastIntent.LayerType).GetComponent<BaseLayer>();
				resumed.OnResume();
				Revival.Game.LuaHooks.Layer("Resume", resumed);   // REVIVAL: Lua mod hook
			}
		}

		private BaseLayer OnEnterLayer(Intent nextIntent)
		{
			int num;
			if (nextIntent.CheckAction(Intent.ACTION_FLAG_NEW))
			{
				List<Intent> list = CreateNewIntentList();
				list.Add(nextIntent);
				num = list.Count;
			}
			else
			{
				if (_mIntentList.Count == 0)
				{
					CreateNewIntentList();
				}
				List<Intent> list2 = PeekList();
				num = ((list2.Count >= 1) ? list2[list2.Count - 1].GetOrderIndex() : 0);
				list2.Add(nextIntent);
			}
			BaseLayer component = GetSingleUI(nextIntent.LayerType).GetComponent<BaseLayer>();
			if (component == null)
			{
				Debug.LogWarningFormat("{0} do not have layer component on root object!", nextIntent.LayerType.Path);
				return null;
			}
			nextIntent.SetOrderIndex(nextIntent.CheckAction(Intent.ACTION_DONOT_STORE) ? (num * SortingOrderStep) : num);
			if (component.GetType().BaseType == typeof(BaseLayer))
			{
				AudioMgr.FadeVocal(true);
			}
			nextIntent.CheckOutState();
			component.OnEnter(nextIntent);
			component.OnRegisterEvent();
			Revival.Game.LuaHooks.Layer("Enter", component);   // REVIVAL: Lua mod hook (the layer is set up, not drawn yet)
			return component;
		}

		private void OnPauseLayer(Intent nextIntent)
		{
			if (_mIntentList.Count == 0)
			{
				return;
			}
			List<Intent> list = PeekList();
			if (list == null || list.Count == 0)
			{
				return;
			}
			Intent intent = PeekIntent(list);
			BaseLayer component = GetSingleUI(intent.LayerType).GetComponent<BaseLayer>();
			component.OnPause();
			Revival.Game.LuaHooks.Layer("Pause", component);   // REVIVAL: Lua mod hook
			if (nextIntent.CheckAction(Intent.ACTION_MASK_ALL) && !intent.CheckAction(Intent.ACTION_NOT_AUTO_CLOSE_LAYER) && component.GetUIRootCanvas() != null)
			{
				component.EnableLayer(false);
				component.DoAllChildUICanvas(false);
			}
			if (nextIntent.CheckAction(Intent.ACTION_BG_GRAY) && !intent.CheckAction(Intent.ACTION_BG_BLUR))
			{
				component.EnableBlockImage(false);
			}
		}

		private List<Intent> CreateNewIntentList()
		{
			List<Intent> list = new List<Intent>();
			_mIntentList.Add(list);
			return list;
		}

		private bool CheckTopLayer(Intent nextIntent)
		{
			if (nextIntent == null)
			{
				return false;
			}
			Intent intent = PeekOrNull();
			if (intent != null)
			{
				return intent.LayerType != nextIntent.LayerType;
			}
			return true;
		}

		private bool CheckSameLayer(Intent nextIntent)
		{
			if (_mIntentList.Count == 0)
			{
				return false;
			}
			for (int num = _mIntentList.Count - 1; num >= 0; num--)
			{
				List<Intent> list = _mIntentList[num];
				for (int num2 = list.Count - 1; num2 >= 0; num2--)
				{
					if (list[num2].LayerType == nextIntent.LayerType)
					{
						return true;
					}
				}
			}
			return false;
		}

		private List<Intent> PeekList()
		{
			if (_mIntentList.Count == 0)
			{
				return null;
			}
			return _mIntentList[_mIntentList.Count - 1];
		}

		private Intent PeekIntent(List<Intent> list)
		{
			if (list.Count == 0)
			{
				return null;
			}
			return list[list.Count - 1];
		}

		private Intent PeekNextIntent(List<Intent> list)
		{
			if (list.Count < 2)
			{
				return null;
			}
			return list[list.Count - 2];
		}

		private Intent PeekOrNull()
		{
			if (_mIntentList.Count == 0)
			{
				return null;
			}
			List<Intent> list = _mIntentList[_mIntentList.Count - 1];
			if (list.Count == 0)
			{
				return null;
			}
			return list[list.Count - 1];
		}

		private Intent FindPanertIntent()
		{
			if (_mIntentList.Count == 0)
			{
				return null;
			}
			List<Intent> list = PeekList();
			if (list.Count == 1 && _mIntentList.Count >= 2)
			{
				return PeekIntent(_mIntentList[_mIntentList.Count - 2]);
			}
			if (list.Count < 2)
			{
				return null;
			}
			return list[list.Count - 2];
		}

		public static void Init(Transform RootCanvas)
		{
			GetInstance().BindRootCanvas(RootCanvas);
		}

		public static BaseLayer ShowLayer(Intent intent)
		{
			return GetInstance().Show(intent);
		}

		public static BaseLayer ShowLayer<T>() where T : Intent, new()
		{
			T nextIntent = new T();
			return GetInstance().Show(nextIntent);
		}

		public static void ShowLayerForResult(Intent intent, int requestCode)
		{
			GetInstance().ShowForResult(intent, requestCode);
		}

		public static void ShowLayerForResult<T>(int requestCode) where T : Intent, new()
		{
			T nextIntent = new T();
			GetInstance().ShowForResult(nextIntent, requestCode);
		}

		public BaseLayer ShowLayerObj(Intent nextIntent)
		{
			return Show(nextIntent);
		}

		public static void CloseLayer()
		{
			GetInstance().Close();
		}

		public static void CloseLayer(Intent intent)
		{
			GetInstance().CloseToLayer(intent);
		}

		public static void CloseLayerByName(Intent intent)
		{
			GetInstance().CloseLayerName(intent);
		}

		public static void CloseLayerJustName(Intent intent, bool isCheckLeftRootLayer = true)
		{
			GetInstance().CloseLayerName2(intent, isCheckLeftRootLayer);
		}

		public static void CloseLayerData(Intent intent)
		{
			GetInstance().CloseLayerDataByName(intent);
		}

		public static bool ExistsLayerByName(Intent intent)
		{
			return GetInstance().ExistsLayerName(intent);
		}

		public static void SetEnableLayerAnim(bool enable)
		{
			GetInstance()._mEnableLayerAnim = enable;
		}

		public static bool GetEnableLayerAnim()
		{
			return GetInstance()._mEnableLayerAnim;
		}

		public static Intent GetCurLayerIntent()
		{
			return GetInstance().PeekOrNull();
		}

		public static T GetLayer<T>(LayerType layerType) where T : BaseLayer
		{
			return GetInstance().GetSingleUI(layerType).GetComponent<T>();
		}

		public static BaseLayer GetParentLayer()
		{
			Intent intent = GetInstance().FindPanertIntent();
			if (intent == null)
			{
				return null;
			}
			return GetInstance().GetSingleUI(intent.LayerType).GetComponent<BaseLayer>();
		}

		public static void RefreshAllLayer()
		{
			GetInstance().CLearAndRefreshAllLayer();
		}

		public static bool OnExitLayerName(Intent intent)
		{
			return GetInstance().OnExitLayer(intent);
		}
	}
}
