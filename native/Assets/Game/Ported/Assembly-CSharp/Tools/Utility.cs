// Ported from the 2.1 arm64 IL2CPP code (Tools.Utility: all methods, generics from their shared/<object> instances).
// QueryAssetByName<T> is an empty method in the original (returns null).
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Game.Config;
using Game.Manager;
using Google.Protobuf.Collections;
using SuperScrollView;
using UnityEngine;
using UnityEngine.Timeline;

namespace Tools
{
	public static class Utility
	{
		// The original literal (verified char by char against stringliteral.json); used by CheckSpecialChar and CalculatePlaces.
		private const string SpecialCharPattern = @"[\（\）\《\》\——\；\ ：\，\。\、\“\” \‘\ ' \<\>\！\？\【\ 】 \『\ 』 \「 \」 \﹃\ ﹄ \〔\ 〕\ …\ — \～\ ﹏ \￥]";

		public static string CheckSubstring(string src, int start, int last = -1)
		{
			if (last == -1)
			{
				return src.Substring(start);
			}
			return src.Substring(start, last - start);
		}

		public static float QueryAnimateTimeByName(Animator animator, string name)
		{
			AnimationClip[] animationClips = animator.runtimeAnimatorController.animationClips;
			for (int i = 0; i < animationClips.Length; i++)
			{
				AnimationClip animationClip = animationClips[i];
				if (animationClip.name.Substring(animationClip.name.IndexOf('@') + 1) == name)
				{
					return animationClip.length;
				}
			}
			return 0f;
		}

		public static T QueryAssetByName<T>(IEnumerable<TrackAsset> tracks, string trackName, string clipName) where T : UnityEngine.Object
		{
			return null;
		}

		public static TimelineClip QueryClipByName(IEnumerable<TrackAsset> tracks, string trackName, string clipName)
		{
			foreach (TrackAsset track in tracks)
			{
				if (track.name != trackName)
				{
					continue;
				}
				foreach (TimelineClip clip in track.GetClips())
				{
					if (!(clip.displayName != clipName))
					{
						return clip;
					}
				}
			}
			return null;
		}

		public static GameObject QueryNodeParent(GameObject go, string path)
		{
			string[] array = path.Split(new char[1] { '/' });
			int num = array.Length - 1;
			Transform parent = go.transform.parent;
			while (parent != null && num != -1)
			{
				if (parent.name == array[num])
				{
					num--;
				}
				parent = parent.parent;
			}
			if (parent != null)
			{
				return parent.Find(path).gameObject;
			}
			return GameObject.Find(path);
		}

		public static string GetNodeRelativePath(GameObject parent, GameObject child)
		{
			List<string> list = new List<string>();
			GameObject gameObject = child;
			while (gameObject != null && gameObject != parent)
			{
				list.Add(gameObject.name);
				gameObject = (gameObject.transform.parent ? gameObject.transform.parent.gameObject : null);
			}
			list.Reverse();
			return string.Join("/", list);
		}

		public static uint CheckNumBit(uint src, int beg, int end)
		{
			// Faithful to the arm64: (src >> beg) & (0xFFFFFFFF << (beg - end) >> (beg - end)), shift counts mod 32.
			int num = beg - end;
			return (uint.MaxValue << num >> num) & (src >> beg);
		}

		public static bool CheckSpecialChar(string src)
		{
			return new Regex(SpecialCharPattern).IsMatch(src);
		}

		public static int CalculatePlaces(string mString)
		{
			if (string.IsNullOrEmpty(mString))
			{
				return 0;
			}
			Regex regex = new Regex(SpecialCharPattern);
			char[] array = mString.ToCharArray();
			int num = 0;
			for (int i = 0; i < array.Length; i++)
			{
				char c = array[i];
				if (c >= 0x4E00 && c <= 0x9FA5)
				{
					num += 2;
				}
				else if (c >= 0x800 && c < 0x4E00)
				{
					// PORT?: the arm64 folds this range test into ((ushort)(c - 0x800) >> 9) < 0x23; the source
					// probably had a second "wide char" range here. Same result.
					num += 2;
				}
				else
				{
					num += (regex.IsMatch(c.ToString()) ? 2 : 1);
				}
			}
			return num;
		}

		public static string InterceptPlaces(string _mString, int _mLenght)
		{
			if (string.IsNullOrEmpty(_mString) || _mLenght < 0)
			{
				return "";
			}
			char[] array = _mString.ToCharArray();
			string text = string.Empty;
			int num = 0;
			for (int i = 0; num < _mLenght && i < array.Length; i++)
			{
				char c = array[i];
				if (c >= 0x4E00 && c <= 0x9FA5)
				{
					num += 2;
				}
				else if (c <= 0xFF)
				{
					num++;
				}
				text += c.ToString();
			}
			return text.ToString();
		}

		public static byte[] CheckBOM(byte[] src)
		{
			if (src != null && src.Length >= 4 && src[0] == 239 && src[1] == 187 && src[2] == 191)
			{
				byte[] array = new byte[src.Length - 3];
				Buffer.BlockCopy(src, 3, array, 0, src.Length - 3);
				return array;
			}
			return src;
		}

		public static Transform FindChild(Transform t, string name)
		{
			if (t == null)
			{
				Debug.LogError("t is null");
				return null;
			}
			if (t.name.CompareTo(name) == 0)
			{
				return t;
			}
			int childCount = t.childCount;
			for (int i = 0; i < childCount; i++)
			{
				Transform child = t.GetChild(i);
				if (child == null)
				{
					Debug.LogError("child is null");
					continue;
				}
				Transform transform = FindChild(child, name);
				if (transform != null)
				{
					return transform;
				}
			}
			return null;
		}

		public static Transform FindChildContain(Transform t, string name)
		{
			if (t == null)
			{
				Debug.LogError("t is null");
				return null;
			}
			if (t.name.Contains(name))
			{
				return t;
			}
			int childCount = t.childCount;
			for (int i = 0; i < childCount; i++)
			{
				Transform child = t.GetChild(i);
				if (child == null)
				{
					Debug.LogError("child is null");
					continue;
				}
				Transform transform = FindChildContain(child, name);
				if (transform != null)
				{
					return transform;
				}
			}
			return null;
		}

		public static void Destroy(GameObject obj)
		{
			if (obj == null)
			{
				Debug.LogError("obj is null");
			}
			else
			{
				UnityEngine.Object.Destroy(obj);
			}
		}

		public static CfgFileBase GetCfgJson(string tableName)
		{
			return Singleton<CfgMgr>.Ref().GetFile(tableName);
		}

		public static LoopListViewItem OnGetItemByIndex(LoopListView listView, int i)
		{
			LoopListViewItem loopListViewItem = listView.NewListViewItem("Item");
			// REVIVAL: the notice board is C# now (Revival.Game.Notice.NoticeBoard, was Lua NoticeUIMgr.InitLeftLoopListItem)
			Revival.Game.Notice.NoticeBoard.InitLeftLoopListItem(i, loopListViewItem);
			return loopListViewItem;
		}

		public static void OpenURL(string url)
		{
			Application.OpenURL(url);
		}

		public static List<T> RandowSortList<T>(List<T> listT)
		{
			System.Random random = new System.Random();
			List<T> list = new List<T>();
			foreach (T item in listT)
			{
				list.Insert(random.Next(list.Count + 1), item);
			}
			return list;
		}

		public static bool Exists<T>(this RepeatedField<T> repeatedField, Predicate<T> match)
		{
			return repeatedField.FindIndex(match) != -1;
		}

		public static int FindIndex<T>(this RepeatedField<T> repeatedField, Predicate<T> match)
		{
			if (repeatedField != null && repeatedField.Count > 0 && match != null)
			{
				for (int i = 0; i < repeatedField.Count; i++)
				{
					if (match(repeatedField[i]))
					{
						return i;
					}
				}
			}
			return -1;
		}

		public static T Find<T>(this RepeatedField<T> repeatedField, Predicate<T> match)
		{
			if (repeatedField != null && repeatedField.Count > 0 && match != null)
			{
				for (int i = 0; i < repeatedField.Count; i++)
				{
					if (match(repeatedField[i]))
					{
						return repeatedField[i];
					}
				}
			}
			return default(T);
		}

		public static void ForEach<T>(this RepeatedField<T> repeatedField, Action<T> action)
		{
			if (repeatedField == null || repeatedField.Count <= 0 || action == null)
			{
				return;
			}
			foreach (T item in repeatedField)
			{
				if (item != null)
				{
					action(item);
				}
			}
		}

		public static V GetOrElse<K, V>(Dictionary<K, V> dic, K k, V v2)
		{
			V value;
			return dic.TryGetValue(k, out value) ? value : v2;
		}

		public static V Filter<V>(List<V> list, Predicate<V> match, V v2)
		{
			V val = list.Find(match);
			return (val != null) ? val : v2;
		}
	}
}
