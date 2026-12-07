// Ported from the 2.1 arm64 IL2CPP code (Tools.NonBreakingSpaceTextComponent incl. .cctor). All ported.
using Game.Manager;
using UnityEngine;
using UnityEngine.UI;

namespace Tools
{
	public class NonBreakingSpaceTextComponent : MonoBehaviour
	{
		public static readonly string no_breaking_space = " ";

		protected Text text;

		private void Awake()
		{
			text = GetComponent<Text>();
			if (!LanguageMgr.WordsHaveSpaces())
			{
				text = GetComponent<Text>();
				text.RegisterDirtyVerticesCallback(OnTextChange);
			}
		}

		private void OnDestroy()
		{
			if (text != null)
			{
				text.UnregisterDirtyVerticesCallback(OnTextChange);
			}
		}

		private void Start()
		{
			OnTextChange();
		}

		public void OnTextChange()
		{
			text.text = Trim(text.text);
		}

		public static string Trim(string src)
		{
			if (string.IsNullOrEmpty(src))
			{
				return string.Empty;
			}
			if (LanguageMgr.WordsHaveSpaces())
			{
				return src;
			}
			return src.Replace(" ", no_breaking_space);
		}
	}
}
