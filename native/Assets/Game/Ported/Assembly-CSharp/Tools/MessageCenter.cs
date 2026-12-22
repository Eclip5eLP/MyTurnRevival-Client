// Ported: all (from the 2.1 arm64 build). Nothing left PORT?.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Tools
{
	public class MessageCenter
	{
		public delegate void MessageDelegate(params object[] param);

		public static Dictionary<string, List<MessageDelegate>> _messages = new Dictionary<string, List<MessageDelegate>>();

		public static MessageDelegate AddMsgListener(string messageType, MessageDelegate handler)
		{
			if (!_messages.ContainsKey(messageType))
			{
				_messages.Add(messageType, new List<MessageDelegate>());
			}
			List<MessageDelegate> list = _messages[messageType];
			if (list.Contains(handler))
			{
				list.Remove(handler);
			}
			list.Add(handler);
			return handler;
		}

		public static void DispatchMessage(string messageType, params object[] param)
		{
			if (!_messages.TryGetValue(messageType, out List<MessageDelegate> value) || value == null || value.Count == 0)
			{
				return;
			}
			for (int i = 0; i < value.Count; i++)
			{
				MessageDelegate messageDelegate = value[i];
				if (messageDelegate != null)
				{
					messageDelegate(param);
				}
			}
		}

		public static void RemoveMsgListener(string messageType, MessageDelegate handele)
		{
			if (_messages.TryGetValue(messageType, out List<MessageDelegate> value) && value != null && value.Count != 0)
			{
				if (value.Contains(handele))
				{
					value.Remove(handele);
				}
				if (value.Count == 0)
				{
					_messages.Remove(messageType);
				}
			}
		}

		public static void RemoveMsgListener(string messageType)
		{
			if (_messages.TryGetValue(messageType, out List<MessageDelegate> value) && value != null)
			{
				value.Clear();
				_messages.Remove(messageType);
			}
		}

		public static void RemoveMsgListener(Type target)
		{
			for (int num = _messages.Count - 1; num >= 0; num--)
			{
				KeyValuePair<string, List<MessageDelegate>> keyValuePair = _messages.ElementAt(num);
				List<MessageDelegate> list = _messages[keyValuePair.Key];
				if (list == null || list.Count < 1)
				{
					continue;
				}
				for (int i = 0; i < list.Count; i++)
				{
					MessageDelegate messageDelegate = list[i];
					if (messageDelegate.Target != null && messageDelegate.Target.GetType().ToString().Equals(target.ToString()) && list.Contains(messageDelegate))
					{
						list.Remove(messageDelegate);
						if (_messages[keyValuePair.Key] == null || _messages[keyValuePair.Key].Count() == 0)
						{
							_messages.Remove(keyValuePair.Key);
						}
						break;
					}
				}
			}
		}

		// REVIVAL: the listeners of this one object. The original views and layers clean up by type, which also takes the listeners
		// of another live copy: RevivalUI borrows parts from throwaway copies of the game's prefabs, and discarding one made the
		// open profile deaf (a new signature or portrait only showed after reopening it).
		public static void RemoveMsgListenersOf(object target)
		{
			foreach (string messageType in _messages.Keys.ToList())
			{
				List<MessageDelegate> list = _messages[messageType];
				list.RemoveAll((MessageDelegate handler) => ReferenceEquals(handler.Target, target));
				if (list.Count == 0)
				{
					_messages.Remove(messageType);
				}
			}
		}

		public static void ClearALLMsgListener()
		{
			if (_messages == null)
			{
				return;
			}
			foreach (KeyValuePair<string, List<MessageDelegate>> message in _messages)
			{
				if (message.Value != null)
				{
					message.Value.Clear();
				}
			}
			_messages.Clear();
		}
	}
}
