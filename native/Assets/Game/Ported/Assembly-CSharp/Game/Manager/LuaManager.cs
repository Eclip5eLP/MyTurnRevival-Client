// Ported from the 2.1 arm64 IL2CPP code (Game.Manager.LuaManager: all methods; .cctor is empty). Nothing left PORT?.
// Boot: MainScene.LoadAssetBundleFInish -> LuaManager.Instance.Init() -> LuaLoader, LuaState, libs, LuaBinder.Bind,
// DelegateFactory.Init, LuaCoroutine.Register, printEx/printError, Start, DoFile("Main.lua"), Main(SysPlatform.IsDebug(), "android"),
// LuaLooper. OpenLuaSocket/OpenLuaPB exist but are never called (as in the original).
// The lua-protobuf sub-libraries (pb.io/conv/buffer/slice) are declared in the shell's LuaDLL (as in the game's tolua build).
using System;
using System.Runtime.InteropServices;
using System.Text;
using LuaInterface;
using UnityEngine;

namespace Game.Manager
{
	public class LuaManager : MonoBehaviour
	{
		private LuaState lua;

		private LuaLoader loader;

		private LuaLooper loop;

		private static LuaManager _instance;

		public static LuaManager Instance
		{
			get
			{
				if (_instance == null)
				{
					GameObject gameObject = new GameObject("LuaManager");
					_instance = gameObject.AddComponent<LuaManager>();
					UnityEngine.Object.DontDestroyOnLoad(gameObject);
					Debug.Log("LuaManager Created!");
				}
				return _instance;
			}
		}

		/// <summary>REVIVAL: why Lua did not start (null = it did): LoginLayer reports it.</summary>
		public static string StartError { get; private set; }

		public void Init()
		{
			try
			{
				InitLua();
			}
			catch (Exception e)
			{
				StartError = e.Message;
				throw;
			}
		}

		private void InitLua()
		{
			if (lua == null)
			{
				loader = new LuaLoader();
				lua = new LuaState();
				OpenLibs();
				lua.LuaSetTop(0);
				LuaBinder.Bind(lua);
				GameDelegateFactory.Register();   // REVIVAL: the game's delegate creators into the shell's DelegateFactory.dict
				DelegateFactory.Init();
				LuaCoroutine.Register(lua, this);
				Register(lua);
				lua.Start();
				// REVIVAL test hook: -luaTrace logs every error a Lua pcall catches (with its stack), which the scripts
				// otherwise swallow; the results returned are the same
				if (Array.IndexOf(Environment.GetCommandLineArgs(), "-luaTrace") >= 0)
				{
					lua.DoString(@"
local _xpcall, _unpack, _select, _tb = xpcall, unpack, select, debug.traceback
local function pack(...) return { n = _select('#', ...), ... } end
pcall = function(f, ...)
	local a = pack(...)
	local r = pack(_xpcall(function() return f(_unpack(a, 1, a.n)) end, _tb))
	if not r[1] then Debugger.Log('[luaTrace] ' .. tostring(r[2])) end
	return _unpack(r, 1, r.n)
end", "luaTrace");
				}
				StartMain();
				StartLooper();
				// REVIVAL test hook: -luaExec <code> runs that Lua once after start-up (errors are logged)
				string[] cmd = Environment.GetCommandLineArgs();
				int at = Array.IndexOf(cmd, "-luaExec");
				if (at >= 0 && at + 1 < cmd.Length)
				{
					StartCoroutine(LuaExecLater(cmd[at + 1]));
				}
			}
		}

		// REVIVAL test hook (-luaExec): waits for the lobby (or 90 s), then runs the code and logs what happened
		private System.Collections.IEnumerator LuaExecLater(string code)
		{
			for (float t = 0; t < 90f && GameObject.Find("UI_Lobby_Main_Prefab") == null; t += 1f)
			{
				yield return new WaitForSecondsRealtime(1f);
			}
			yield return new WaitForSecondsRealtime(3f);
			try
			{
				lua.DoString(code, "luaExec");
				Debug.Log("[luaExec] done");
			}
			catch (Exception e)
			{
				Debug.Log("[luaExec] error: " + e.Message);
			}
		}

		private void StartLooper()
		{
			loop = base.gameObject.AddComponent<LuaLooper>();
			loop.luaState = lua;
		}

		protected void OpenCJson()
		{
			lua.LuaGetField(LuaIndexes.LUA_REGISTRYINDEX, "_LOADED");
			lua.OpenLibs(LuaDLL.luaopen_cjson);
			lua.LuaSetField(-2, "cjson");
			lua.OpenLibs(LuaDLL.luaopen_cjson_safe);
			lua.LuaSetField(-2, "cjson.safe");
		}

		private void StartMain()
		{
			lua.DoFile("Main.lua");
			LuaFunction function = lua.GetFunction("Main");
			function.Call(SysPlatform.IsDebug(), "android");
			function.Dispose();
		}

		private void OpenLibs()
		{
			lua.OpenLibs(LuaDLL.luaopen_lpeg);
			lua.OpenLibs(LuaDLL.luaopen_bit);
			lua.OpenLibs(LuaDLL.luaopen_pb);
			lua.LuaSetField(-2, "pb");
			lua.OpenLibs(LuaDLL.luaopen_pb_io);
			lua.LuaSetField(-2, "pb.io");
			lua.OpenLibs(LuaDLL.luaopen_pb_conv);
			lua.LuaSetField(-2, "pb.conv");
			lua.OpenLibs(LuaDLL.luaopen_pb_buffer);
			lua.LuaSetField(-2, "pb.buffer");
			lua.OpenLibs(LuaDLL.luaopen_pb_slice);
			lua.LuaSetField(-2, "pb.slice");
			OpenCJson();
		}

		[MonoPInvokeCallback(typeof(LuaCSFunction))] // REVIVAL: needed for a hot-update (HybridCLR) method handed to native code
		private static int LuaOpen_Socket_Core(IntPtr L)
		{
			return LuaDLL.luaopen_socket_core(L);
		}

		[MonoPInvokeCallback(typeof(LuaCSFunction))] // REVIVAL: see LuaOpen_Socket_Core
		private static int LuaOpen_Mime_Core(IntPtr L)
		{
			return LuaDLL.luaopen_mime_core(L);
		}

		[MonoPInvokeCallback(typeof(LuaCSFunction))] // REVIVAL: see LuaOpen_Socket_Core
		private static int LuaOpen_PB(IntPtr L)
		{
			return LuaDLL.luaopen_pb(L);
		}

		[MonoPInvokeCallback(typeof(LuaCSFunction))] // REVIVAL: see LuaOpen_Socket_Core
		private static int LuaOpen_PB_IO(IntPtr L)
		{
			return LuaDLL.luaopen_pb_io(L);
		}

		[MonoPInvokeCallback(typeof(LuaCSFunction))] // REVIVAL: see LuaOpen_Socket_Core
		private static int LuaOpen_PB_BUFFER(IntPtr L)
		{
			return LuaDLL.luaopen_pb_buffer(L);
		}

		[MonoPInvokeCallback(typeof(LuaCSFunction))] // REVIVAL: see LuaOpen_Socket_Core
		private static int LuaOpen_PB_CONV(IntPtr L)
		{
			return LuaDLL.luaopen_pb_conv(L);
		}

		[MonoPInvokeCallback(typeof(LuaCSFunction))] // REVIVAL: see LuaOpen_Socket_Core
		private static int LuaOpen_PB_SLICE(IntPtr L)
		{
			return LuaDLL.luaopen_pb_slice(L);
		}

		protected void OpenLuaSocket()
		{
			LuaConst.openLuaSocket = true;
			lua.BeginPreLoad();
			lua.RegFunction("socket.core", LuaOpen_Socket_Core);
			lua.RegFunction("mime.core", LuaOpen_Mime_Core);
			lua.EndPreLoad();
		}

		protected void OpenLuaPB()
		{
			LuaConst.openLuaSocket = true;
			lua.BeginPreLoad();
			lua.RegFunction("pb", LuaOpen_PB);
			lua.RegFunction("pb.io", LuaOpen_PB_IO);
			lua.RegFunction("pb.buffer", LuaOpen_PB_BUFFER);
			lua.RegFunction("pb.conv", LuaOpen_PB_CONV);
			lua.RegFunction("pb.slice", LuaOpen_PB_SLICE);
			lua.EndPreLoad();
		}

		public void DoFile(string filename)
		{
			lua.DoFile(filename);
		}

		public void DoString(string chunk)
		{
			lua.DoString(chunk, "LuaState.cs");
		}

		public void CallFunction(string funcName, params object[] args)
		{
			LuaFunction function = lua.GetFunction(funcName);
			if (function != null)
			{
				function.Call<object[]>(args);
			}
		}

		public void LuaGC()
		{
			lua.LuaGC(LuaGCOptions.LUA_GCCOLLECT);
		}

		public void Close()
		{
			if (loop != null)
			{
				loop.Destroy();
				loop = null;
			}
			if (lua != null)
			{
				Revival.Game.LuaHooks.Reset();   // REVIVAL: its cached Lua function belongs to this state
				lua.Dispose();
				lua = null;
			}
			loader = null;
		}

		// REVIVAL (Revival.Game.LuaHooks): whether the Lua state runs, without creating the manager as Instance does
		public static bool HasLua => _instance != null && _instance.lua != null;

		// REVIVAL: GetFunction without the error log when the function does not exist (optional Lua hooks)
		public LuaFunction GetFunctionQuiet(string funcName)
		{
			return lua?.GetFunction(funcName, false);
		}

		public LuaFunction GetFunction(string funcName)
		{
			if (lua == null)
			{
				return null;
			}
			return lua.GetFunction(funcName);
		}

		public void SetValue(string moduleName, string varName, object value)
		{
			if (!string.IsNullOrEmpty(moduleName))
			{
				varName = moduleName + "." + varName;
			}
			lua[varName] = value;
		}

		public object GetValue(string moduleName, string varName)
		{
			if (!string.IsNullOrEmpty(moduleName))
			{
				varName = moduleName + "." + varName;
			}
			return lua[varName];
		}

		public LuaTable GetTable(string name)
		{
			return lua.GetTable(name);
		}

		private void Register(LuaState L)
		{
			L.BeginModule(null);
			L.RegFunction("printEx", LuaPrintEx);
			L.RegFunction("printError", LuaPrintError);
			L.EndModule();
		}

		private static void LuaPrint(int n, StringBuilder sb, IntPtr L)
		{
			for (int i = 3; i <= n; i++)
			{
				if (LuaDLL.lua_isstring(L, i) == 1)
				{
					sb.Append(LuaDLL.lua_tostring(L, i));
				}
				else if (LuaDLL.lua_isnil(L, i))
				{
					sb.Append("nil");
				}
				else if (LuaDLL.lua_isboolean(L, i))
				{
					sb.Append(LuaDLL.lua_toboolean(L, i) ? "true" : "false");
				}
				else
				{
					IntPtr intPtr = LuaDLL.lua_topointer(L, i);
					if (intPtr == IntPtr.Zero)
					{
						sb.Append("nil");
					}
					else
					{
						sb.AppendFormat("{0}:0x{1}", LuaDLL.luaL_typename(L, i), intPtr.ToString("X"));
					}
				}
			}
		}

		[MonoPInvokeCallback(typeof(LuaCSFunction))] // REVIVAL: see LuaOpen_Socket_Core
		private static int LuaPrintEx(IntPtr L)
		{
			try
			{
				int n = LuaDLL.lua_gettop(L);
				// REVIVAL: the original takes it from LuaInterface.StringBuilderCache.Acquire(256), which our tolua copy does not have
				// (it is never released here either).
				StringBuilder stringBuilder = new StringBuilder(256);
				LuaPrint(n, stringBuilder, L);
				stringBuilder.Append(LuaDLL.lua_tostring(L, 2));
				Debug.Log(stringBuilder.ToString());
				return 0;
			}
			catch (Exception e)
			{
				return LuaDLL.toluaL_exception(L, e);
			}
		}

		[MonoPInvokeCallback(typeof(LuaCSFunction))] // REVIVAL: see LuaOpen_Socket_Core
		private static int LuaPrintError(IntPtr L)
		{
			try
			{
				int n = LuaDLL.lua_gettop(L);
				// REVIVAL: StringBuilderCache.Acquire(256) in the original, see LuaPrintEx
				StringBuilder stringBuilder = new StringBuilder(256);
				LuaPrint(n, stringBuilder, L);
				stringBuilder.Append(LuaDLL.lua_tostring(L, 2));
				Debug.LogError(stringBuilder.ToString());
				return 0;
			}
			catch (Exception e)
			{
				return LuaDLL.toluaL_exception(L, e);
			}
		}

		private void OnDestroy()
		{
			Debug.Log("~LuaManager was destroy");
			Close();
		}
	}
}
