// Ported from the 2.1 arm64 build (Game.Manager.RedMgr.RedPointManager incl. .ctor/.cctor). All methods ported.
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Game.Manager.RedMgr
{
	public class RedPointManager
	{
		public delegate void OnPointNumChange(RedPointNode node);

		private RedPointNode mRootNode;

		private static List<string> IsPointTreeList = new List<string>
		{
			"Lobby",
			"Lobby.PlayerInfo",
			"Lobby.PlayerInfo.PlayerOverview",
			"Lobby.PlayerInfo.PlayerOverview.PlayerAvatar",
			"Lobby.PlayerInfo.PlayerOverview.PlayerAvatarFrame",
			"Lobby.Shop",
			"Lobby.DrawCarl",
			"Lobby.Collect",
			"Lobby.Collect.CardUpCollect",
			"Lobby.Collect.CardCollet",
			"Lobby.Collect.CardCollet.CardBack",
			"Lobby.Collect.CardCollet.Emoji",
			"Lobby.Collect.CardCollet.Monument",
			Revival.Game.BattleMaps.RedNode, // REVIVAL
			"Lobby.Active",
			"Lobby.BattlePass",
			"Lobby.Friend",
			"Lobby.Setting",
			"Lobby.Setting.Mail",
			"Lobby.StarReward",
			"Lobby.Cicle",
			"Lobby.Ranking",
			"Lobby.RankingReward",
			"Lobby.StandardReward",
			"Lobby.Setting.CustomerServiceFeedback",
			"Lobby.Setting.Notice",
			"Lobby.TaskOut",
			"Lobby.TaskDay",
			"Lobby.TaskWeek",
			"Lobby.TaskMonth",
			"Lobby.AchieveTask"
		};

		public RedPointManager()
		{
			InitRedPointTreeNode();
		}

		public void InitRedPointTreeNode()
		{
			mRootNode = new RedPointNode();
			mRootNode.nodeName = "Lobby";
			foreach (string item in IsPointTreeList)
			{
				RedPointNode node = mRootNode;
				string[] array = item.Split('.');
				if (array[0] != mRootNode.nodeName)
				{
					Debug.Log("红点树根节点报错:" + array[0]);
					continue;
				}
				if (array.Length < 2)
				{
					continue;
				}
				for (int i = 1; i < array.Length; i++)
				{
					if (!node.dicChilds.ContainsKey(array[i]))
					{
						node.dicChilds.Add(array[i], new RedPointNode());
					}
					node.dicChilds[array[i]].nodeName = array[i];
					node.dicChilds[array[i]].parent = node;
					node = node.dicChilds[array[i]];
				}
			}
		}

		public string[] GetRedPointNodeList(string strNode)
		{
			string[] array = strNode.Split('.');
			if (array.Length == 1 && array[0] != "Lobby")
			{
				Debug.Log("Get Wrong Root Node Current is " + array[0]);
				return null;
			}
			return array;
		}

		public List<RedPointNode> GetLeafRedPointNodeList(string strNode)
		{
			string[] array = GetRedPointNodeList(strNode);
			if (array == null)
			{
				return null;
			}
			RedPointNode node = null;
			if (mRootNode.dicChilds.ContainsKey(array[array.Length - 1]))
			{
				node = mRootNode.dicChilds[array[array.Length - 1]];
			}
			else if (array.Length >= 2)
			{
				RedPointNode cur = mRootNode;
				for (int i = 1; i < array.Length; i++)
				{
					if (!cur.dicChilds.ContainsKey(array[i]))
					{
						Debug.Log("No Exist nodeName:" + array[i]);
						return null;
					}
					cur = cur.dicChilds[array[i]];
					if (i == array.Length - 1)
					{
						node = cur;
					}
				}
			}
			List<RedPointNode> list = new List<RedPointNode>();
			GetLeafRedPointNode(node, list);
			return list;
		}

		public void GetLeafRedNodeFullPathName(RedPointNode node, StringBuilder str)
		{
			while (node.parent != null)
			{
				str.Insert(0, "." + node.nodeName);
				node = node.parent;
			}
			str.Insert(0, node.nodeName);
		}

		public void GetLeafRedPointNode(RedPointNode node, List<RedPointNode> nodeList)
		{
			if (node == null)
			{
				return;
			}
			if (node.dicChilds.Count == 0)
			{
				nodeList.Add(node);
				return;
			}
			foreach (KeyValuePair<string, RedPointNode> dicChild in node.dicChilds)
			{
				GetLeafRedPointNode(dicChild.Value, nodeList);
			}
		}

		public RedPointNode GetLeafRedPointNode(string[] nodeList)
		{
			RedPointNode node = mRootNode;
			for (int i = 1; i < nodeList.Length; i++)
			{
				if (!node.dicChilds.ContainsKey(nodeList[i]))
				{
					Debug.Log("No Exist nodeName:" + nodeList[i]);
					return null;
				}
				node = node.dicChilds[nodeList[i]];
				if (i == nodeList.Length - 1)
				{
					return node;
				}
			}
			return null;
		}

		// REVIVAL: every dot of a node listens and removes only itself. The original keeps one listener per node, and any dot's OnDestroy
		// removes it: after a language switch the lobby's new dots were never told their state and all showed.
		public void CancelRedPointNodeCallBack(string strNode, OnPointNumChange callBack)
		{
			if (string.IsNullOrEmpty(strNode))
			{
				return;
			}
			string[] array = GetRedPointNodeList(strNode);
			if (array != null)
			{
				RedPointNode node = GetLeafRedPointNode(array);
				if (node != null && node.numChangeFunc != null)
				{
					node.numChangeFunc -= callBack;
				}
			}
		}

		public void SetRedPointNodeCallBack(string strNode, OnPointNumChange callBack)
		{
			string[] array = GetRedPointNodeList(strNode);
			if (array != null)
			{
				RedPointNode node = GetLeafRedPointNode(array);
				if (node != null)
				{
					node.numChangeFunc -= callBack;
					node.numChangeFunc += callBack;
				}
			}
		}

		public void SetInvoke(string strNode, int num, RedPointType redType)
		{
			string[] array = GetRedPointNodeList(strNode);
			if (array != null)
			{
				RedPointNode node = GetLeafRedPointNode(array);
				if (node != null)
				{
					node.SetRedPointNum(num, redType);
				}
			}
		}

		public void ShowNodeInvoke(string srNode)
		{
			string[] array = GetRedPointNodeList(srNode);
			if (array != null)
			{
				RedPointNode node = GetLeafRedPointNode(array);
				if (node != null)
				{
					node.ShowNodePointNum();
				}
			}
		}
	}
}
