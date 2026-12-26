// REVIVAL: Lua window base for the notice board. C# port of the generic Lua pieces the notice dialog used:
//   Window.lua      the window base class (control lookup, click / toggle / event binding by name, timers)  ->  NoticeWindow
//   functions.lua   OpenWindow / CloseWindow / IsWindowOpened / LoadChildPanel / CSharpToEnterWindow / CSharpToCloseWindow
//                   (the ones the notice windows need)                                                       ->  NoticeWindows
// Only what the notice windows use is ported (class.lua is the Lua class system, a C# class replaces it). The Lua files stay on disk
// until the last cut-over step.
//
// How the dialog opens: NoticeWindows.OpenNotice() has AssetBundleManager.LoadWindow open the layer (UI_Common_NewNotice_Dialog_Prefab,
// a Game.UI.UIMgr.LuaBaseDialogLayer), then the panel is set up (OnInit: bind the controls; OnOpen: fill it). The layer tells this class
// when it is re-entered (EnterWindow) and when it closes (ExitLayer, which closes the panel and the child panels loaded into it).
using System;
using System.Collections.Generic;
using Revival.Game.Core;
using UnityEngine;
using UnityEngine.UI;
using AssetBundleManager = global::Game.Manager.AssetBundleManager;
using ToggleButton = global::Tools.ToggleButton;
using Utility = global::Tools.Utility;
using UITools = global::Tools.UITools;

namespace Revival.Game.Notice
{
    /// <summary>Window.lua: a panel on top of a prefab's GameObject.</summary>
    public abstract class NoticeWindow
    {
        public GameObject GameObject;
        public Transform Transform;
        public bool IsVisible;

        // the events this window listens to (Window:OnEvent), removed again on close
        readonly Dictionary<int, BusHandler> _events = new Dictionary<int, BusHandler>();
        readonly List<RevivalTimer> _timers = new List<RevivalTimer>();

        /// <summary>Window:OnInit(go): keep the object, then bind the controls and events (Window:RegisterEvent).</summary>
        public virtual void OnInit(GameObject go)
        {
            GameObject = go;
            if (go.transform != null)
            {
                Transform = go.transform;
            }
            RegisterEvents();
        }

        /// <summary>Called when the window is opened (OpenWindow / CSharpToEnterWindow): fills the window.</summary>
        public virtual void OnOpen()
        {
        }

        /// <summary>The Lua window found its OnClick_X / OnValueChanged_X / OnEvent_X functions by their names (Window:RegisterEvent);
        /// a window binds them here by hand with OnClick / OnValueChanged / OnEvent.</summary>
        protected virtual void RegisterEvents()
        {
        }

        /// <summary>Window:OnClose: called by NoticeWindows.CloseWindow.</summary>
        public virtual void OnClose()
        {
            ClearEvent();
            ClearTimer();
        }

        // --------------------------------------------------------------------------------------------------------- controls
        /// <summary>Window:Find(path): the child at that path of this window; throws when it is missing (the Lua raised an error).</summary>
        protected Transform FindChildPath(string path)
        {
            Transform tr = Transform.Find(path);
            if (tr == null)
            {
                throw new InvalidOperationException("control not found: " + path);
            }
            return tr;
        }

        /// <summary>Window:Find(path, type): the component of that child.</summary>
        protected T Find<T>(string path) where T : Component
        {
            return FindChildPath(path).GetComponent<T>();
        }

        /// <summary>Window:GetChild(name, type): the first object of that name below this window, at any depth ("a/b" = a, then b below
        /// it); null when it does not exist.</summary>
        protected T GetChild<T>(string path) where T : Component
        {
            string[] names = path.Split('/');
            Transform control = Transform;
            for (int i = 0; i < names.Length; i++)
            {
                control = Utility.FindChild(control, names[i]);
                if (control == null)
                {
                    break;
                }
            }
            if (control == null)
            {
                Debug.Log("control not found: " + path + " " + typeof(T).Name);
                return null;
            }
            return control.GetComponent<T>();
        }

        /// <summary>Window:OnClick(name, fn): a Button of this window calls fn (not cleared first, as in Lua).</summary>
        protected void OnClick(string ctrl, Action fn)
        {
            Button btn = GetChild<Button>(ctrl);
            if (btn == null)
            {
                Debug.LogError("[Notice] control not found: " + ctrl + " Button");
                return;
            }
            btn.onClick.AddListener(delegate { fn(); });
        }

        /// <summary>Window:OnValueChanged(name, fn): a ToggleButton of this window; fn runs on every change (the value is ignored).</summary>
        protected void OnValueChanged(string ctrl, Action fn)
        {
            ToggleButton toggle = GetChild<ToggleButton>(ctrl);
            if (toggle == null)
            {
                Debug.LogError("[Notice] control not found: " + ctrl + " ToggleButton");
                return;
            }
            toggle.onValueChanged.AddListener(delegate (bool on) { fn(); });
        }

        // ----------------------------------------------------------------------------------------------------- events, timers
        /// <summary>Window:OnEvent(event, fn): listens to an EventBus event while this window is open.</summary>
        protected void OnEvent(int evt, BusHandler fn)
        {
            if (evt <= 0 || fn == null)
            {
                Debug.LogError("[Notice] event does not exist: " + evt);
                return;
            }
            if (_events.ContainsKey(evt))
            {
                Debug.LogError("[Notice] event already registered: " + evt);
                return;
            }
            _events[evt] = fn;
            EventBus.Add(evt, fn);
        }

        /// <summary>Window:ClearEvent</summary>
        protected void ClearEvent()
        {
            foreach (KeyValuePair<int, BusHandler> kv in _events)
            {
                EventBus.Remove(kv.Key, kv.Value);
            }
            _events.Clear();
        }

        /// <summary>Window:StartTimer(fn, seconds): repeating, follows Time.timeScale (tolua's Timer.New(fn, time, -1)); stopped on close.</summary>
        protected RevivalTimer StartTimer(Action fn, float seconds)
        {
            RevivalTimer timer = RevivalLoop.Every(seconds, fn, true);
            _timers.Add(timer);
            return timer;
        }

        /// <summary>Window:ClearTimer</summary>
        protected void ClearTimer()
        {
            for (int i = 0; i < _timers.Count; i++)
            {
                if (_timers[i] != null && _timers[i].Running)
                {
                    _timers[i].Stop();
                }
            }
            _timers.Clear();
        }
    }

    /// <summary>functions.lua: the list of the open windows (g_OpenWindowList), the layer name -> window map of the dialog layers
    /// (g_LuaBaseDialogLayer) and the child panels loaded into a window (g_OpenChildWindowList).</summary>
    public static class NoticeWindows
    {
        static readonly Dictionary<string, NoticeWindow> Opened = new Dictionary<string, NoticeWindow>();
        static readonly Dictionary<string, string> LayerPanels = new Dictionary<string, string>();
        static readonly Dictionary<string, List<string>> ChildPanels = new Dictionary<string, List<string>>();

        /// <summary>IsWindowOpened(name)</summary>
        public static bool IsOpened(string name)
        {
            NoticeWindow panel;
            return Opened.TryGetValue(name, out panel) && panel.IsVisible;
        }

        /// <summary>GetPanelName: the last part of an asset path.</summary>
        static string PanelNameOf(string assetName)
        {
            string[] parts = assetName.Split('/');
            return parts[parts.Length - 1];
        }

        /// <summary>OpenWindow(g_PanelNames.NoticeUIPanel): opens the notice dialog; nothing happens when it is already open.</summary>
        public static NoticePanel OpenNotice()
        {
            string name = NoticeBoard.PanelNotice;
            if (Opened.ContainsKey(name))
            {
                return null;
            }
            NoticePanel panel = new NoticePanel();
            Opened[name] = panel;
            GameObject go = AssetBundleManager.Instance.LoadWindow(NoticePanel.AssetName);
            if (go == null)
            {
                // the Lua raised an error here and left the window in the list, so the dialog could not be opened again
                Opened.Remove(name);
                Debug.LogError("[Notice] OpenWindow " + name + ": the layer did not open");
                return null;
            }
            try
            {
                panel.OnInit(go);
                panel.IsVisible = true;
                panel.OnOpen();
            }
            catch (Exception e)
            {
                // the layer is open anyway: the map below must exist so that closing it closes the window
                Debug.LogError("[Notice] OpenWindow " + name + ": " + e);
            }
            LayerPanels[PanelNameOf(NoticePanel.AssetName)] = name;
            return panel;
        }

        /// <summary>CSharpToEnterWindow(go): the dialog layer was entered; a window already mapped to that layer is set up and opened.
        /// (The first entry happens inside LoadWindow, before OpenNotice has mapped the layer, so it does nothing then.)</summary>
        public static void EnterWindow(GameObject go)
        {
            string panelName;
            if (!LayerPanels.TryGetValue(go.transform.name, out panelName))
            {
                return;
            }
            NoticeWindow panel;
            if (Opened.TryGetValue(panelName, out panel))
            {
                panel.OnInit(go);
                panel.IsVisible = true;
                panel.OnOpen();
            }
        }

        /// <summary>CloseWindow(name)</summary>
        public static void CloseWindow(string name)
        {
            NoticeWindow panel;
            if (!Opened.TryGetValue(name, out panel))
            {
                Debug.Log("[Notice] " + name + " is not open");
                return;
            }
            panel.IsVisible = false;
            panel.OnClose();
            Opened.Remove(name);
        }

        /// <summary>CSharpToCloseWindow(layerName): the dialog layer closed (LuaBaseDialogLayer.OnExit): closes its child panels and the window.</summary>
        public static void ExitLayer(string layerName)
        {
            string panelName;
            if (!LayerPanels.TryGetValue(layerName, out panelName))
            {
                return;   // that layer needs nothing from the notice board
            }
            LayerPanels.Remove(layerName);
            List<string> children;
            if (ChildPanels.TryGetValue(panelName, out children))
            {
                for (int i = 0; i < children.Count; i++)
                {
                    CloseWindow(children[i]);
                }
                ChildPanels.Remove(panelName);
            }
            CloseWindow(panelName);
        }

        /// <summary>LoadChildPanel(name, parent, parentName): loads the prefab of a child panel into the parent object. Only the
        /// timed-award activity panel is ported (the other two panels of the original were never reachable); null for any other name
        /// or when the prefab cannot be loaded.</summary>
        public static Active2Panel LoadChildPanel(string name, Transform parentTrans, string parentPanelName)
        {
            if (name != NoticeBoard.PanelActive2)
            {
                Debug.Log("[Notice] cannot open the panel '" + name + "'");
                return null;
            }
            NoticeWindow existing;
            Active2Panel panel = null;
            if (Opened.TryGetValue(name, out existing))
            {
                panel = existing as Active2Panel;
            }
            if (panel == null)
            {
                panel = new Active2Panel();
            }
            Opened[name] = panel;
            if (panel.GameObject == null)
            {
                GameObject newObj = AssetBundleManager.Instance.LuaLoadPrefabNotPool(Active2Panel.FullAssetName);
                if (newObj == null)
                {
                    Debug.Log("[Notice] LuaLoadPrefabNotPool failed: " + Active2Panel.FullAssetName);
                    Opened.Remove(name);
                    return null;
                }
                UITools.AddChildToParent(parentTrans, newObj.transform);
                panel.OnInit(newObj);

                List<string> children;
                if (!ChildPanels.TryGetValue(parentPanelName, out children))
                {
                    children = new List<string>();
                    ChildPanels[parentPanelName] = children;
                }
                children.Add(name);
            }
            panel.IsVisible = true;
            panel.OnInitPanel();
            return panel;
        }
    }
}
