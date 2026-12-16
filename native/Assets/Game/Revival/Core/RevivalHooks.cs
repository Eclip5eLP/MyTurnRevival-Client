// REVIVAL core: screen events for C# modules. Replaced the RevivalHooks table of the former RevivalUI.lua.
//
// LayerEvents.cs (called by LayerManager / BaseLayer) raises the layer events here. SceneLoaded is taken from SceneManager directly. Usage:
//
//   HookHandle h = RevivalHooks.On(RevivalHooks.LayerEnter, "UI_Lobby_Main_Prefab", (name, go) => { ... });
//   RevivalHooks.On(RevivalHooks.LayerExit, (name, go) => { ... });     // every screen
//   RevivalHooks.Off(h);
//
// Events (names = the prefab name, e.g. UI_Lobby_Main_Prefab; go = the screen's GameObject, null for SceneLoaded where name = the scene):
//   LayerEnter    a screen/dialog opened: after its own setup, same frame, before it is drawn (so changes never pop in)
//   LayerPause    covered by another screen        LayerResume  on top again
//   LayerExit     closed (the GameObject goes at the end of the frame)       LayerDestroy  its GameObject is destroyed
//   SceneLoaded   a Unity scene finished loading
// A handler that throws is logged ([RevivalHooks]) and the others still run.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Revival.Game.Core
{
    /// <summary>fn(name, gameObject) of RevivalHooks.</summary>
    public delegate void LayerHandler(string name, GameObject go);

    /// <summary>What RevivalHooks.On returns; hand it to RevivalHooks.Off.</summary>
    public sealed class HookHandle
    {
        internal string Evt;
        internal string Name;
        internal LayerHandler Fn;
        internal bool Removed;
    }

    public static class RevivalHooks
    {
        public const string LayerEnter = "LayerEnter";
        public const string LayerPause = "LayerPause";
        public const string LayerResume = "LayerResume";
        public const string LayerExit = "LayerExit";
        public const string LayerDestroy = "LayerDestroy";
        public const string SceneLoaded = "SceneLoaded";

        // copy-on-write arrays: a handler may call On / Off while an event runs
        static readonly Dictionary<string, HookHandle[]> Handlers = new Dictionary<string, HookHandle[]>();
        static bool _scenes;

        /// <summary>Called by RevivalModules.Boot; also by the first On().</summary>
        internal static void Init()
        {
            if (_scenes)
            {
                return;
            }
            _scenes = true;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            Raise(SceneLoaded, scene.name, null);
        }

        /// <summary>Calls fn for the event; layerName null = every screen (RevivalHooks.On(event, name, fn)).</summary>
        public static HookHandle On(string evt, string layerName, LayerHandler fn)
        {
            if (string.IsNullOrEmpty(evt) || fn == null)
            {
                return null;
            }
            Init();
            HookHandle h = new HookHandle();
            h.Evt = evt;
            h.Name = layerName;
            h.Fn = fn;
            HookHandle[] old;
            Handlers.TryGetValue(evt, out old);
            int n = old == null ? 0 : old.Length;
            HookHandle[] next = new HookHandle[n + 1];
            if (n > 0)
            {
                Array.Copy(old, next, n);
            }
            next[n] = h;
            Handlers[evt] = next;
            return h;
        }

        /// <summary>Every screen.</summary>
        public static HookHandle On(string evt, LayerHandler fn)
        {
            return On(evt, null, fn);
        }

        public static void Off(HookHandle handle)
        {
            HookHandle[] old;
            if (handle == null || handle.Removed || !Handlers.TryGetValue(handle.Evt, out old))
            {
                return;
            }
            handle.Removed = true;
            List<HookHandle> keep = new List<HookHandle>(old.Length);
            for (int i = 0; i < old.Length; i++)
            {
                if (old[i] != handle)
                {
                    keep.Add(old[i]);
                }
            }
            Handlers[handle.Evt] = keep.ToArray();
        }

        /// <summary>RevivalHooks.Fire: LayerEvents.cs raises the layer events through this; scene events come from SceneManager.</summary>
        public static void Raise(string evt, string name, GameObject go)
        {
            HookHandle[] list;
            if (!Handlers.TryGetValue(evt, out list))
            {
                return;
            }
            for (int i = 0; i < list.Length; i++)
            {
                HookHandle h = list[i];
                if (h.Removed || (h.Name != null && h.Name != name))
                {
                    continue;
                }
                try
                {
                    h.Fn(name, go);
                }
                catch (Exception e)
                {
                    Debug.LogError("[RevivalHooks] " + evt + " " + name + ": " + e);
                }
            }
        }
    }
}
