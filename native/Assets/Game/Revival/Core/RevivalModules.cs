// REVIVAL core: the module registry. C# replacement for Main.lua (Main()), Game.lua (Game:Init / AddManager / ResetAllManagers)
// and Module.lua (the list of managers).
//
// A module is a class that implements IRevivalModule (or derives RevivalModule) and carries [RevivalModule]. There is no list to
// edit: RevivalModules.Boot() scans the Game assembly (types in a namespace starting with "Revival"), makes one instance of each,
// registers their [RevivalMsg] handlers (RevivalMsgs) and calls OnInit in order (attribute Order, then Name). Adding a module
// means adding one file:
//
//   namespace Revival.Game.Guilds
//   {
//       [RevivalModule(Order = 100)]
//       public sealed class GuildModule : RevivalModule
//       {
//           public override void OnInit() { ... }
//           public override void Reset() { ... }      // account change / logout (RevivalModules.Reset())
//           [RevivalMsg(9120)] void OnMine(PbMsg msg) { ... }
//       }
//   }
//
// RevivalModules.Boot() is called once from MainScene.LoadAssetBundleFInish (where the original started Main.lua). Calling it twice is harmless.
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace Revival.Game.Core
{
    /// <summary>A revival module: what a Lua manager was (Game:AddManager: OnInit once at boot, Reset on ResetAllManagers).</summary>
    public interface IRevivalModule
    {
        string Name { get; }

        /// <summary>Once, from RevivalModules.Boot, after every module exists and every [RevivalMsg] handler is registered.</summary>
        void OnInit();

        /// <summary>Forget per-account state (RevivalModules.Reset(), the old Game:ResetAllManagers).</summary>
        void Reset();
    }

    /// <summary>Marks a class for RevivalModules' automatic discovery. Order: lower first (the core's own UI helpers use -1000).</summary>
    [AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
    public sealed class RevivalModuleAttribute : Attribute
    {
        public int Order { get; set; }

        public RevivalModuleAttribute()
        {
        }

        public RevivalModuleAttribute(int order)
        {
            Order = order;
        }
    }

    /// <summary>Optional base class: Name = the class name, OnInit / Reset do nothing.</summary>
    public abstract class RevivalModule : IRevivalModule
    {
        public virtual string Name
        {
            get { return GetType().Name; }
        }

        public virtual void OnInit()
        {
        }

        public virtual void Reset()
        {
        }
    }

    public static class RevivalModules
    {
        sealed class Slot
        {
            public Type Type;
            public int Order;
            public IRevivalModule Module;
            public string Name;
        }

        static readonly List<Slot> Slots = new List<Slot>();
        static readonly Dictionary<Type, object> Helpers = new Dictionary<Type, object>();

        /// <summary>Boot ran (Lua: Main() was called).</summary>
        public static bool Booted { get; private set; }

        /// <summary>The old g_IsDebug (SysPlatform.IsDebug(): the build type is "debug").</summary>
        public static bool IsDebug { get; private set; }

        /// <summary>The old g_Device ("android" in the original's Main call; here per platform: android, windows, editor).</summary>
        public static string Device { get; private set; }

        public static int Count
        {
            get { return Slots.Count; }
        }

        /// <summary>C# replacement for Main() + Game:Init(): finds and starts every module. Call once, after the game's managers exist
        /// (config tables, language, network manager: MainScene.LoadAssetBundleFInish). A module that throws is logged and skipped.</summary>
        public static void Boot()
        {
            if (Booted)
            {
                return;
            }
            Booted = true;
            try
            {
                IsDebug = global::Game.SysPlatform.IsDebug();
            }
            catch (Exception)
            {
                IsDebug = false;
            }
            Device = DeviceName();
            RevivalLoop.Ensure();
            RevivalHooks.Init();

            List<Type> types = RevivalTypes();
            Discover(types);
            RevivalMsgs.Scan(types);
            RevivalMsgs.Bind();

            for (int i = 0; i < Slots.Count; i++)
            {
                Slot s = Slots[i];
                try
                {
                    s.Module.OnInit();
                }
                catch (Exception e)
                {
                    Debug.LogError("[RevivalModules] " + s.Name + ".OnInit: " + e);
                }
            }
            Debug.Log("[RevivalModules] booted " + Slots.Count + " module(s), debug=" + IsDebug + ", device=" + Device);
        }

        /// <summary>Game:ResetAllManagers: Reset() of every module (the original game never called it; for logout / account change).</summary>
        public static void Reset()
        {
            for (int i = 0; i < Slots.Count; i++)
            {
                Slot s = Slots[i];
                try
                {
                    s.Module.Reset();
                }
                catch (Exception e)
                {
                    Debug.LogError("[RevivalModules] " + s.Name + ".Reset: " + e);
                }
            }
        }

        /// <summary>The module of that class, or null (not booted yet / not found).</summary>
        public static T Get<T>() where T : class
        {
            for (int i = 0; i < Slots.Count; i++)
            {
                T m = Slots[i].Module as T;
                if (m != null)
                {
                    return m;
                }
            }
            return null;
        }

        /// <summary>The module with that Name, or null.</summary>
        public static IRevivalModule Get(string name)
        {
            for (int i = 0; i < Slots.Count; i++)
            {
                if (Slots[i].Name == name)
                {
                    return Slots[i].Module;
                }
            }
            return null;
        }

        /// <summary>The object [RevivalMsg] instance methods of that class run on: the module, else one shared instance made on demand.</summary>
        internal static object InstanceOf(Type type)
        {
            for (int i = 0; i < Slots.Count; i++)
            {
                if (Slots[i].Type == type)
                {
                    return Slots[i].Module;
                }
            }
            object helper;
            if (!Helpers.TryGetValue(type, out helper))
            {
                helper = Activator.CreateInstance(type, true);
                Helpers[type] = helper;
            }
            return helper;
        }

        /// <summary>The types of the Game assembly in a namespace starting with "Revival" (modules and message handlers live there;
        /// the scan skips the thousands of ported game classes).</summary>
        static List<Type> RevivalTypes()
        {
            List<Type> result = new List<Type>();
            Type[] all;
            try
            {
                all = typeof(RevivalModules).Assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException e)
            {
                all = e.Types;
                Debug.LogWarning("[RevivalModules] some types did not load: " + e.Message);
            }
            for (int i = 0; i < all.Length; i++)
            {
                Type t = all[i];
                if (t == null || t.Namespace == null || !t.Namespace.StartsWith("Revival", StringComparison.Ordinal))
                {
                    continue;
                }
                result.Add(t);
            }
            return result;
        }

        static void Discover(List<Type> types)
        {
            Slots.Clear();
            for (int i = 0; i < types.Count; i++)
            {
                Type t = types[i];
                if (!t.IsClass || t.IsAbstract)
                {
                    continue;
                }
                object[] attrs = t.GetCustomAttributes(typeof(RevivalModuleAttribute), false);
                if (attrs == null || attrs.Length == 0)
                {
                    continue;
                }
                if (!typeof(IRevivalModule).IsAssignableFrom(t))
                {
                    Debug.LogError("[RevivalModules] " + t.FullName + " has [RevivalModule] but does not implement IRevivalModule");
                    continue;
                }
                try
                {
                    Slot s = new Slot();
                    s.Type = t;
                    s.Order = ((RevivalModuleAttribute)attrs[0]).Order;
                    s.Module = (IRevivalModule)Activator.CreateInstance(t, true);
                    s.Name = s.Module.Name ?? t.Name;
                    Slots.Add(s);
                }
                catch (Exception e)
                {
                    Debug.LogError("[RevivalModules] cannot create " + t.FullName + ": " + e);
                }
            }
            Slots.Sort(CompareSlots);
            for (int i = 1; i < Slots.Count; i++)
            {
                if (Slots[i].Name == Slots[i - 1].Name)
                {
                    Debug.LogWarning("[RevivalModules] two modules are named " + Slots[i].Name);
                }
            }
        }

        static int CompareSlots(Slot a, Slot b)
        {
            int c = a.Order.CompareTo(b.Order);
            return c != 0 ? c : string.CompareOrdinal(a.Name, b.Name);
        }

        static string DeviceName()
        {
            switch (Application.platform)
            {
            case RuntimePlatform.Android: return "android";
            case RuntimePlatform.WindowsPlayer: return "windows";
            case RuntimePlatform.WindowsEditor:
            case RuntimePlatform.OSXEditor:
            case RuntimePlatform.LinuxEditor: return "editor";
            default: return Application.platform.ToString().ToLowerInvariant();
            }
        }
    }
}
