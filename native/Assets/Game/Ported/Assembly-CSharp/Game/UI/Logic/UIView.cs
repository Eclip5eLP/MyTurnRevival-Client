// Ported from the 2.1 arm64 build (shared Game.UI.Logic.UIView<object> instance incl. <>c__DisplayClass5_0.<LoadAsync>b__0).
// All methods ported. GetURL needs [UIViewPath("...")] on the concrete view class (T) and a ported UIViewPathAttribute.URL.
using System;
using System.Reflection;
using Game.Manager;
using Game.UI.UIMgr;
using Tools;
using UnityEngine;

namespace Game.UI.Logic
{
	public abstract class UIView<T> : MonoBehaviour, IUIView where T : IUIView
	{
		// .cctor: url = string.Empty.
		private static string url = string.Empty;

		private GameObject _gameObject;

		public new GameObject gameObject
		{
			get
			{
				return _gameObject;
			}
			set
			{
				_gameObject = value;
			}
		}

		protected virtual void Awake()
		{
			RegisterEvents(typeof(T));
			RegisterEvents(GetType());
		}

		public static string GetURL()
		{
			if (string.IsNullOrEmpty(url))
			{
				object[] customAttributes = typeof(T).GetCustomAttributes(typeof(UIViewPathAttribute), true);
				if (customAttributes.Length < 1)
				{
					throw new Exception(typeof(T) + "'s didn't use UIViewAttribute.\n You need add UIViewAttribute to define view's URL !");
				}
				url = ((UIViewPathAttribute)customAttributes[0]).URL;
			}
			return url;
		}

		public static T Load(Transform parent)
		{
			if (string.IsNullOrEmpty(url))
			{
				GetURL();
			}
			if (string.IsNullOrEmpty(url))
			{
				Debug.Log(typeof(T) + "'s URL is Null !");
				return default(T);
			}
			GameObject go = AssetBundleManager.Instance.LoadPrefabNotPool<GameObject>(url);
			if (go == null)
			{
				Debug.Log("Load " + typeof(T) + " failed !");
				return default(T);
			}
			UITools.AddChildToParent(parent, go.transform);
			T component = go.GetComponent<T>();
			if (component != null)
			{
				component.gameObject = go;
			}
			return component;
		}

		public static void LoadAsync(Transform parent, Action<T> callback = null)
		{
			if (string.IsNullOrEmpty(url))
			{
				GetURL();
			}
			if (string.IsNullOrEmpty(url))
			{
				Debug.Log(typeof(T) + "'s URL is Null !");
				if (callback != null)
				{
					callback(default(T));
				}
				// PORT?: the original does not return here; it still starts the async load with the empty URL.
			}
			AssetBundleManager.Instance.LoadAssetAsync<GameObject>(url, delegate(GameObject prefab)
			{
				if (prefab == null)
				{
					Debug.Log("Async Load " + typeof(T) + "'s prefab failed !");
					if (callback != null)
					{
						callback(default(T));
					}
				}
				GameObject go = UnityEngine.Object.Instantiate(prefab);
				UITools.AddChildToParent(parent, go.transform);
				T component = go.GetComponent<T>();
				if (component != null)
				{
					component.gameObject = go;
				}
				if (callback != null)
				{
					callback(component);
				}
			});
		}

		public static T LoadAsset<T>(string assetPath) where T : UnityEngine.Object
		{
			return AssetBundleManager.Instance.LoadAsset<T>(assetPath);
		}

		protected void RegisterEvents(Type type)
		{
			MethodInfo[] methods = type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			for (int i = 0; i < methods.Length; i++)
			{
				MethodInfo methodInfo = methods[i];
				object[] customAttributes = methodInfo.GetCustomAttributes(typeof(EventMethodAttribute), true);
				for (int j = 0; j < customAttributes.Length; j++)
				{
					string[] array = (customAttributes[j] as EventMethodAttribute).Events.Split(',');
					for (int k = 0; k < array.Length; k++)
					{
						MessageCenter.MessageDelegate handler = Delegate.CreateDelegate(typeof(MessageCenter.MessageDelegate), this, methodInfo, false) as MessageCenter.MessageDelegate;
						UITools.ReceiveMessage(array[k], handler);
					}
				}
			}
		}

		public virtual void OnEnter(Bundle bundle)
		{
		}

		public virtual void OnResume()
		{
		}

		public virtual void OnLeave()
		{
		}

		protected virtual void OnDestroy()
		{
			Debug.Log(typeof(T) + "'s OnDestroy");
			MessageCenter.RemoveMsgListenersOf(this);   // REVIVAL: only its own, not by type
		}
	}
}
