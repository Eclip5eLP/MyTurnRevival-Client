// REVIVAL core: the update loop and timers for modules. Replaces tolua's Timer.New(fn, seconds, -1, unscaled) that the Lua
// modules used for their polling ticks (RevivalUI fixes, HomeHero, LinkAccount ...).
//
//   RevivalTimer t = RevivalLoop.Every(0.5f, () => { ... });   // repeating, real time (not stopped by Time.timeScale)
//   RevivalLoop.After(3f, () => { ... });                      // once
//   t.Stop();
//   RevivalLoop.Tick += () => { ... };                         // every frame
// One hidden DontDestroyOnLoad object carries the loop; RevivalModules.Boot() creates it, the first Every / After / Tick as well.
// A callback that throws is logged and the timer keeps running.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Revival.Game.Core
{
    /// <summary>A timer of RevivalLoop; Stop() ends it.</summary>
    public sealed class RevivalTimer
    {
        internal float Interval;
        internal float Left;
        internal bool Repeat;
        internal bool Scaled;
        internal Action Fn;

        public bool Running { get; internal set; }

        public void Stop()
        {
            Running = false;
        }
    }

    public sealed class RevivalLoop : MonoBehaviour
    {
        static RevivalLoop _inst;
        static readonly List<RevivalTimer> Timers = new List<RevivalTimer>();

        /// <summary>Every frame (Time.unscaledDeltaTime is the usual dt to use).</summary>
        public static event Action Tick;

        /// <summary>Creates the loop object if it does not exist (safe to call often).</summary>
        public static void Ensure()
        {
            if (_inst != null)
            {
                return;
            }
            GameObject go = new GameObject("RevivalLoop");
            DontDestroyOnLoad(go);
            _inst = go.AddComponent<RevivalLoop>();
        }

        /// <summary>Calls fn every `seconds`. scaled: follows Time.timeScale (the Lua timers here were all real time).</summary>
        public static RevivalTimer Every(float seconds, Action fn, bool scaled = false)
        {
            return Add(seconds, fn, true, scaled);
        }

        /// <summary>Calls fn once after `seconds`.</summary>
        public static RevivalTimer After(float seconds, Action fn, bool scaled = false)
        {
            return Add(seconds, fn, false, scaled);
        }

        static RevivalTimer Add(float seconds, Action fn, bool repeat, bool scaled)
        {
            Ensure();
            RevivalTimer t = new RevivalTimer();
            t.Interval = seconds;
            t.Left = seconds;
            t.Repeat = repeat;
            t.Scaled = scaled;
            t.Fn = fn;
            t.Running = fn != null;
            if (fn != null)
            {
                Timers.Add(t);
            }
            return t;
        }

        void Update()
        {
            Action tick = Tick;
            if (tick != null)
            {
                try
                {
                    tick();
                }
                catch (Exception e)
                {
                    Debug.LogError("[RevivalLoop] Tick: " + e);
                }
            }
            int n = Timers.Count;   // timers added by a callback start next frame
            bool dead = false;
            for (int i = 0; i < n; i++)
            {
                RevivalTimer t = Timers[i];
                if (!t.Running)
                {
                    dead = true;
                    continue;
                }
                t.Left -= t.Scaled ? Time.deltaTime : Time.unscaledDeltaTime;
                if (t.Left > 0f)
                {
                    continue;
                }
                if (t.Repeat)
                {
                    t.Left = t.Interval > 0f ? t.Interval : 0.0001f;
                }
                else
                {
                    t.Running = false;
                    dead = true;
                }
                try
                {
                    t.Fn();
                }
                catch (Exception e)
                {
                    Debug.LogError("[RevivalLoop] timer: " + e);
                }
            }
            if (dead)
            {
                for (int i = Timers.Count - 1; i >= 0; i--)
                {
                    if (!Timers[i].Running)
                    {
                        Timers.RemoveAt(i);
                    }
                }
            }
        }

        void OnDestroy()
        {
            if (_inst == this)
            {
                _inst = null;
            }
        }
    }
}
