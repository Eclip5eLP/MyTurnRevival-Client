// REVIVAL core: messages. C# replacement for Net.lua (Net:Register / Net:Send / Net:ProcessMsg), the "Msg_<Name>" registration of
// Game.lua's AddManager and RevivalUI.lua's Proto / On / Send.
//
// Receiving: mark a method of a module (or any class in a Revival.* namespace; static methods need no instance) with
// [RevivalMsg(id)]. RevivalModules.Boot() finds them and registers ONE ProtoDispatcher callback per message id with the game's
// PBNetMgr; every handler of that id then runs (several modules may listen to the same id), each in its own try/catch. Accepted
// signatures (the int is the AddField error code; the game already shows server errors and skips handlers, so it is 0 in practice):
//   void M(PbMsg msg)             void M(int retCode, PbMsg msg)       schemaless view of the body (revival messages 9100-9199)
//   void M(Protocol.responseN m)  void M(int retCode, Protocol.responseN m)   a protoc class of Protocol.proto (original messages)
//   void M(byte[] raw)            void M(int retCode, byte[] raw)      the unparsed body
//   void M()                                                           only "it arrived"
// The attribute takes the id (9120) or the Lua-style name ("response9120"); AllowMultiple.
//
// Sending: RevivalMsgs.Send(id, PbWriter / IMessage / byte[]). Revival messages are not in Protocol.proto, so they are built with
// PbWriter (field numbers as in the server's proto text, e.g. content/lua/Guild.lua) and read with PbMsg (Pb.cs).
//
// Do not also call PBNetMgr.RegMessage for an id used here: the dispatcher keeps one callback per id and the last one wins.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Game.Manager;
using Game.Manager.Net;
using Google.Protobuf;
using UnityEngine;
using AddField = global::Protocol.AddField;

namespace Revival.Game.Core
{
    /// <summary>Marks a method as the handler of a server message (see RevivalMsgs).</summary>
    [AttributeUsage(AttributeTargets.Method, AllowMultiple = true, Inherited = false)]
    public sealed class RevivalMsgAttribute : Attribute
    {
        public int Id { get; private set; }

        public RevivalMsgAttribute(int id)
        {
            Id = id;
        }

        /// <summary>"response9120", "request9120", "Msg_response9120" or "9120".</summary>
        public RevivalMsgAttribute(string name)
        {
            Id = RevivalMsgs.IdOf(name);
        }
    }

    /// <summary>A handler registered with RevivalMsgs.On (no attribute needed).</summary>
    public delegate void PbHandler(int retCode, PbMsg msg);

    public static class RevivalMsgs
    {
        enum ArgKind
        {
            None,
            Raw,
            Pb,
            Typed
        }

        sealed class Handler
        {
            public int Id;
            public string Label;
            public PbHandler Fn;       // registered with On(), else Method
            public MethodInfo Method;
            public object Target;
            public bool HasRetCode;
            public ArgKind Kind;
            public Type MsgType;       // Typed: the protoc class
            public int ParamCount;
        }

        static readonly Dictionary<int, List<Handler>> Handlers = new Dictionary<int, List<Handler>>();
        static readonly ProtoDispatcher.OnMessage DispatchDelegate = Dispatch;
        static readonly byte[] Empty = new byte[0];
        static readonly HashSet<int> BoundIds = new HashSet<int>();
        static PBNetMgr _bound;

        /// <summary>Whether the game socket is connected.</summary>
        public static bool Connected
        {
            get { return global::Tools.Singleton<PBNetMgr>.Ref().IsConnected(); }
        }

        /// <summary>The message id in a Lua-style name ("response9120" -> 9120); 0 when there is none.</summary>
        public static int IdOf(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return 0;
            }
            int end = name.Length;
            int start = end;
            while (start > 0 && name[start - 1] >= '0' && name[start - 1] <= '9')
            {
                start--;
            }
            int id;
            if (start == end || !int.TryParse(name.Substring(start), out id))
            {
                return 0;
            }
            return id;
        }

        // ---------------------------------------------------------------------------------------------------- receiving

        /// <summary>Registers a handler by hand (Net:Register): fn(retCode, parsed body). Runs after the [RevivalMsg] ones of that id.</summary>
        public static void On(int id, PbHandler fn)
        {
            if (id <= 0 || fn == null)
            {
                return;
            }
            Handler h = new Handler();
            h.Id = id;
            h.Label = "On(" + id + ")";
            h.Fn = fn;
            Add(h);
            Bind();
        }

        static void Add(Handler h)
        {
            List<Handler> list;
            if (!Handlers.TryGetValue(h.Id, out list))
            {
                list = new List<Handler>();
                Handlers[h.Id] = list;
            }
            list.Add(h);
        }

        /// <summary>Called by RevivalModules.Boot: registers every [RevivalMsg] method of the given types.</summary>
        internal static void Scan(List<Type> types)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
            int found = 0;
            for (int i = 0; i < types.Count; i++)
            {
                Type t = types[i];
                if (!t.IsClass)
                {
                    continue;
                }
                MethodInfo[] methods;
                try
                {
                    methods = t.GetMethods(flags);
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[RevivalMsgs] cannot read the methods of " + t.FullName + ": " + e.Message);
                    continue;
                }
                for (int k = 0; k < methods.Length; k++)
                {
                    MethodInfo m = methods[k];
                    object[] attrs = m.GetCustomAttributes(typeof(RevivalMsgAttribute), false);
                    if (attrs == null || attrs.Length == 0)
                    {
                        continue;
                    }
                    for (int a = 0; a < attrs.Length; a++)
                    {
                        RevivalMsgAttribute attr = (RevivalMsgAttribute)attrs[a];
                        Handler h = MakeHandler(t, m, attr.Id);
                        if (h != null)
                        {
                            Add(h);
                            found++;
                        }
                    }
                }
            }
            Debug.Log("[RevivalMsgs] " + found + " handler(s) for " + Handlers.Count + " message(s)");
        }

        static Handler MakeHandler(Type type, MethodInfo m, int id)
        {
            string label = type.Name + "." + m.Name;
            if (id <= 0)
            {
                Debug.LogError("[RevivalMsgs] " + label + ": [RevivalMsg] without a valid id");
                return null;
            }
            if (m.IsGenericMethodDefinition)
            {
                Debug.LogError("[RevivalMsgs] " + label + ": a generic method cannot be a handler");
                return null;
            }
            Handler h = new Handler();
            h.Id = id;
            h.Label = label;
            h.Method = m;
            ParameterInfo[] ps = m.GetParameters();
            h.ParamCount = ps.Length;
            int at = 0;
            if (ps.Length > 0 && ps[0].ParameterType == typeof(int))
            {
                h.HasRetCode = true;
                at = 1;
            }
            int rest = ps.Length - at;
            if (rest == 0)
            {
                h.Kind = ArgKind.None;
            }
            else if (rest == 1)
            {
                Type p = ps[at].ParameterType;
                if (p == typeof(byte[]))
                {
                    h.Kind = ArgKind.Raw;
                }
                else if (p == typeof(PbMsg))
                {
                    h.Kind = ArgKind.Pb;
                }
                else if (typeof(IMessage).IsAssignableFrom(p) && !p.IsAbstract && !p.IsInterface)
                {
                    h.Kind = ArgKind.Typed;
                    h.MsgType = p;
                }
                else
                {
                    Debug.LogError("[RevivalMsgs] " + label + ": the message parameter must be PbMsg, byte[] or a protoc class, not " + p.Name);
                    return null;
                }
            }
            else
            {
                Debug.LogError("[RevivalMsgs] " + label + ": too many parameters");
                return null;
            }
            if (!m.IsStatic)
            {
                try
                {
                    h.Target = RevivalModules.InstanceOf(type);
                }
                catch (Exception e)
                {
                    Debug.LogError("[RevivalMsgs] " + label + ": no instance: " + e.Message);
                    return null;
                }
            }
            return h;
        }

        /// <summary>Hands the dispatcher callback to the game's PBNetMgr for every id (again when its instance changed).</summary>
        internal static void Bind()
        {
            PBNetMgr net = global::Tools.Singleton<PBNetMgr>.Ref();
            if (net != _bound)
            {
                _bound = net;
                BoundIds.Clear();
            }
            foreach (KeyValuePair<int, List<Handler>> kv in Handlers)
            {
                if (BoundIds.Add(kv.Key))   // new ids since the last bind (On() after boot) only
                {
                    net.RegMessage(kv.Key, DispatchDelegate);
                }
            }
        }

        // the dispatcher's callback (main thread): all handlers of the id
        static bool Dispatch(AddField ext, Stream stream)
        {
            List<Handler> list;
            if (ext == null || !Handlers.TryGetValue(ext.Cmdid, out list))
            {
                return false;
            }
            byte[] raw = ReadAll(stream);
            PbMsg pb = null;
            for (int i = 0; i < list.Count; i++)
            {
                Handler h = list[i];
                try
                {
                    if (h.Fn != null)
                    {
                        if (pb == null)
                        {
                            pb = PbMsg.Parse(raw);
                        }
                        h.Fn(ext.Errcode, pb);
                        continue;
                    }
                    object[] args = new object[h.ParamCount];
                    int n = 0;
                    if (h.HasRetCode)
                    {
                        args[n++] = ext.Errcode;
                    }
                    switch (h.Kind)
                    {
                    case ArgKind.Raw:
                        args[n] = raw;
                        break;
                    case ArgKind.Pb:
                        if (pb == null)
                        {
                            pb = PbMsg.Parse(raw);
                        }
                        args[n] = pb;
                        break;
                    case ArgKind.Typed:
                        IMessage msg = (IMessage)Activator.CreateInstance(h.MsgType);
                        msg.MergeFrom(raw);
                        args[n] = msg;
                        break;
                    }
                    h.Method.Invoke(h.Target, args);
                }
                catch (Exception e)
                {
                    Exception inner = e is TargetInvocationException && e.InnerException != null ? e.InnerException : e;
                    Debug.LogError("[RevivalMsgs] " + h.Label + " (" + ext.Cmdid + "): " + inner);
                }
            }
            return true;
        }

        static byte[] ReadAll(Stream stream)
        {
            if (stream == null)
            {
                return Empty;
            }
            MemoryStream ms = stream as MemoryStream;
            if (ms != null)
            {
                return ms.ToArray();
            }
            using (MemoryStream copy = new MemoryStream())
            {
                stream.CopyTo(copy);
                return copy.ToArray();
            }
        }

        // ------------------------------------------------------------------------------------------------------ sending

        /// <summary>Sends message `id` with an encoded body (Net:Send / PBNetMgr.SendRawMessage). showLoading: the game's loading icon until
        /// the reply (off by default, as the revival's Lua did: screens must not flicker); onReply runs when the reply arrives.</summary>
        public static void Send(int id, byte[] body, bool showLoading = false, Action<AddField> onReply = null)
        {
            Bind();
            global::Tools.Singleton<PBNetMgr>.Ref().SendRawMessage(id, body ?? Empty, onReply, showLoading);
        }

        /// <summary>A request without fields (request9120 { }).</summary>
        public static void Send(int id)
        {
            Send(id, Empty, false, null);
        }

        /// <summary>A hand-built request body (PbWriter).</summary>
        public static void Send(int id, PbWriter body, bool showLoading = false, Action<AddField> onReply = null)
        {
            Send(id, body != null ? body.ToArray() : Empty, showLoading, onReply);
        }

        /// <summary>A protoc request of Protocol.proto (Protocol.request1234).</summary>
        public static void Send(int id, IMessage request, bool showLoading = false, Action<AddField> onReply = null)
        {
            Send(id, request != null ? request.ToByteArray() : Empty, showLoading, onReply);
        }
    }
}
