// Ported: all (incl. <ExcuteBlurEffect>d__31 as a yield iterator, .cctor gray color from rodata).
// Nothing left PORT? (Graphic vslots checked in dump.cs: 23 set_color, 24 get_raycastTarget, 33 set_material).
using System;
using System.Collections;
using System.Reflection;
using Tools;
using UnityEngine;
using UnityEngine.UI;

namespace Game.UI.UIMgr
{
	public abstract class BaseLayer : MonoBehaviour
	{
		protected Intent m_Intent;

		protected CanvasGroup _uiRootLayerCg;

		protected Canvas _uiRootCanvas;

		public Transform UIMainLayer;

		private string _curLayerName;

		private Image _imgBlock;

		private RenderTexture _blurTexture;

		// .cctor: new Color(0.07058824f, 0.07450981f, 0.1294118f, 0.8f) (= 18/255, 19/255, 33/255, 0.8).
		private static Color _defaultGrayColor = new Color(0.07058824f, 0.07450981f, 0.1294118f, 0.8f);

		// Drops the graphics that are no raycast targets from the canvas' GraphicRegistry (cheaper raycasts).
		private void UnregisterGraphicForCanvas(Canvas currCanvas)
		{
			Graphic[] componentsInChildren = base.gameObject.GetComponentsInChildren<Graphic>();
			for (int i = 0; i < componentsInChildren.Length; i++)
			{
				if (!componentsInChildren[i].raycastTarget)
				{
					GraphicRegistry.UnregisterGraphicForCanvas(currCanvas, componentsInChildren[i]);
				}
			}
		}

		public virtual void OnEnter(Intent intent)
		{
			_curLayerName = intent.LayerType.Name;
			Debug.LogFormat("BaseLayer OnEnter:{0}", _curLayerName);
			m_Intent = intent;
			DefaultAction(intent);
			CreateDefaultLayer();
			BlockTouchAction();
		}

		public virtual void OnExit()
		{
			Debug.LogFormat("BaseLayer OnExit:{0}", _curLayerName);
			if (_uiRootLayerCg != null)
			{
				_uiRootLayerCg.blocksRaycasts = false;
				_uiRootLayerCg.alpha = 0f;
			}
		}

		public virtual void OnPause()
		{
			Debug.LogFormat("BaseLayer OnPause:{0}", _curLayerName);
			if (m_Intent != null && m_Intent.GetBaseOrderIndex() == Intent.lAYER_ORDER_INDEX_TOP1 && _uiRootLayerCg != null)
			{
				_uiRootLayerCg.blocksRaycasts = false;
			}
		}

		public virtual void OnResume()
		{
			Debug.LogFormat("BaseLayer OnResume:{0}", _curLayerName);
			if (_uiRootCanvas == null)
			{
				return;
			}
			if (!_uiRootCanvas.isActiveAndEnabled)
			{
				EnableLayer(true);
				DoAllChildUICanvas(true);
			}
			if (m_Intent == null)
			{
				Debug.LogWarningFormat("OnResume Error, m_Intent == null", Array.Empty<object>());
				return;
			}
			if (m_Intent.CheckAction(Intent.ACTION_BG_GRAY))
			{
				EnableBlockImage(true);
			}
			if (!m_Intent.CheckAction(Intent.ACTION_TOUCH_NONE) && _uiRootLayerCg != null)
			{
				_uiRootLayerCg.blocksRaycasts = true;
			}
			if (m_Intent.RequestCode >= 0 && m_Intent.ResultCode >= 0)
			{
				OnLayerResult(m_Intent.RequestCode, m_Intent.ResultCode, m_Intent.ResultData);
				m_Intent.RequestCode = -1;
				m_Intent.ResultCode = -1;
				m_Intent.ResultData = null;
			}
		}

		public Intent GetIntent()
		{
			return m_Intent;
		}

		public virtual void OnSaveInstanceState(Bundle outState)
		{
			Debug.Log("BaseLayer OnSaveInstanceState");
		}

		public virtual void OnRegisterEvent()
		{
			OnAutoRegisterEvent();
		}

		// Registers every method tagged [EventMethod("a,b,...")] as a MessageCenter listener for each event name.
		public virtual void OnAutoRegisterEvent()
		{
			MethodInfo[] methods = GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
			foreach (MethodInfo methodInfo in methods)
			{
				object[] customAttributes = methodInfo.GetCustomAttributes(typeof(EventMethodAttribute), true);
				for (int j = 0; j < customAttributes.Length; j++)
				{
					string[] array = ((EventMethodAttribute)customAttributes[j]).Events.Split(',');
					foreach (string msgType in array)
					{
						MessageCenter.MessageDelegate handler = (MessageCenter.MessageDelegate)Delegate.CreateDelegate(typeof(MessageCenter.MessageDelegate), this, methodInfo, false);
						UITools.ReceiveMessage(msgType, handler);
					}
				}
			}
		}

		protected virtual void OnDestroy()
		{
			Debug.LogFormat("BaseLayer OnDestroy:{0}", _curLayerName);
			Revival.Game.LuaHooks.Layer("Destroy", this);   // REVIVAL: Lua mod hook
			MessageCenter.RemoveMsgListenersOf(this);   // REVIVAL: only its own, not by type
			if (_blurTexture != null)
			{
				RenderTexture.ReleaseTemporary(_blurTexture);
			}
			_blurTexture = null;
		}

		public virtual void EnterLayerAnim()
		{
		}

		public virtual void CloseLayerAnim()
		{
		}

		protected virtual void OnLayerResult(int requestCode, int resultCode, Intent data)
		{
		}

		protected void SetResult(int resultCode, Intent intent)
		{
			if (m_Intent.ParentIntent != null && m_Intent.RequestCode >= 0)
			{
				m_Intent.ParentIntent.ResultCode = resultCode;
				m_Intent.ParentIntent.RequestCode = m_Intent.RequestCode;
				m_Intent.ParentIntent.ResultData = intent;
			}
		}

		private void UnLoadAssets()
		{
		}

		public void DestroySelf()
		{
			UnityEngine.Object.Destroy(base.gameObject);
		}

		public void DestroySelfImmediate()
		{
			UnityEngine.Object.DestroyImmediate(base.gameObject);
		}

		public Canvas GetUIRootCanvas()
		{
			return _uiRootCanvas;
		}

		public void DoAllChildUICanvas(bool enabled)
		{
			if (_uiRootCanvas != null)
			{
				Canvas[] componentsInChildren = _uiRootCanvas.GetComponentsInChildren<Canvas>();
				for (int i = 0; i < componentsInChildren.Length; i++)
				{
					componentsInChildren[i].enabled = enabled;
				}
			}
		}

		public void EnableBlockImage(bool enable)
		{
			if (!(_imgBlock == null))
			{
				_imgBlock.color = (enable ? _defaultGrayColor : Color.clear);
			}
		}

		protected void DefaultAction(Intent intent)
		{
			if (!intent.CheckAction(Intent.ACTION_BG_BLUR) && !intent.CheckAction(Intent.ACTION_BG_GRAY))
			{
				intent.SetAction(Intent.ACTION_BG_NONE);
			}
			if (!intent.CheckAction(Intent.ACTION_TOUCH_CLOSE) && !intent.CheckAction(Intent.ACTION_TOUCH_NONE))
			{
				intent.SetAction(Intent.ACTION_TOUCH_BLOCK);
			}
		}

		public virtual void EnableLayer(bool enable)
		{
			if (m_Intent.CheckAction(Intent.ACTION_RESTORE_DATA))
			{
				if (m_Intent.CheckAction(Intent.ACTION_USE_ACTIVE))
				{
					base.gameObject.SetActive(enable);
				}
				if (enable)
				{
					m_Intent.RemoveAction(Intent.ACTION_RESTORE_DATA);
				}
			}
			_uiRootCanvas.enabled = enable;
		}

		protected void BlockBackGroundColor()
		{
			if (_imgBlock == null)
			{
				return;
			}
			if (m_Intent.CheckAction(Intent.ACTION_BG_NONE))
			{
				_imgBlock.color = Color.clear;
			}
			else if (m_Intent.CheckAction(Intent.ACTION_BG_GRAY))
			{
				_imgBlock.color = _defaultGrayColor;
			}
			else if (m_Intent.CheckAction(Intent.ACTION_BG_BLUR))
			{
				_imgBlock.color = Color.clear;
				_imgBlock.sprite = null;
				EnableLayer(false);
				DoAllChildUICanvas(false);
				StartCoroutine(ExcuteBlurEffect());
			}
		}

		private IEnumerator ExcuteBlurEffect()
		{
			yield return new WaitForEndOfFrame();
			Material material;
			_blurTexture = CommandBufferTools.ExcuteBlurEffect(Screen.width, Screen.height, out material);
			material.SetTexture("_MainTex", _blurTexture);
			_imgBlock.material = material;
			EnableLayer(true);
			DoAllChildUICanvas(true);
			BaseLayer parentLayer = LayerManager.GetParentLayer();
			if (parentLayer != null && m_Intent.GetOrderIndex() >= parentLayer.m_Intent.GetOrderIndex())
			{
				parentLayer.EnableLayer(false);
				parentLayer.DoAllChildUICanvas(false);
			}
		}

		private void CreateDefaultLayer()
		{
			_imgBlock = GetComponent<Image>();
			if (_imgBlock == null && m_Intent.CheckAction(Intent.ACTION_TOUCH_CLOSE))
			{
				_imgBlock = base.gameObject.AddComponent<Image>();
			}
			if (m_Intent.CheckAction(Intent.ACTION_BG_GRAY))
			{
				CanvasRenderer component = GetComponent<CanvasRenderer>();
				if (component != null)
				{
					component.cullTransparentMesh = true;
				}
			}
			_uiRootLayerCg = GetComponent<CanvasGroup>();
			if (_uiRootLayerCg == null)
			{
				_uiRootLayerCg = base.gameObject.AddComponent<CanvasGroup>();
			}
			_uiRootLayerCg.blocksRaycasts = true;
			_uiRootLayerCg.alpha = 1f;
			if (_uiRootCanvas == null)
			{
				_uiRootCanvas = GetComponent<Canvas>();
				if (_uiRootCanvas == null)
				{
					_uiRootCanvas = base.gameObject.AddComponent<Canvas>();
				}
				if (base.gameObject.GetComponent<GraphicRaycaster>() == null)
				{
					base.gameObject.AddComponent<GraphicRaycaster>();
				}
			}
			_uiRootCanvas.overrideSorting = true;
			_uiRootCanvas.sortingOrder = m_Intent.GetOrderIndex();
			UnregisterGraphicForCanvas(_uiRootCanvas);
		}

		protected void BlockTouchAction()
		{
			Intent intent = m_Intent;
			CanvasGroup uiRootLayerCg = _uiRootLayerCg;
			if (intent.CheckAction(Intent.ACTION_TOUCH_BLOCK))
			{
				uiRootLayerCg.blocksRaycasts = true;
				return;
			}
			if (intent.CheckAction(Intent.ACTION_TOUCH_CLOSE))
			{
				uiRootLayerCg.blocksRaycasts = true;
				UITools.RegisterClickListener(_imgBlock.gameObject, new PointerClickListener.VoidDelegate(AutoClose));
				return;
			}
			if (UIMainLayer == null)
			{
				UIMainLayer = base.gameObject.transform.GetChild(0);
			}
			CanvasGroup canvasGroup = UIMainLayer.GetComponent<CanvasGroup>();
			if (canvasGroup == null)
			{
				canvasGroup = UIMainLayer.gameObject.AddComponent<CanvasGroup>();
			}
			uiRootLayerCg.blocksRaycasts = false;
			canvasGroup.ignoreParentGroups = true;
			canvasGroup.blocksRaycasts = true;
			LayerManager.GetInstance().UnBlockPanertLayer();
		}

		private void AutoClose(GameObject gameObject)
		{
			LayerManager.CloseLayer();
		}
	}
}
