// Ported from the 2.1 arm64 IL2CPP code (LanguageImageTools). All ported.
using System.Text;
using Game.Manager;
using Tools;
using UnityEngine;
using UnityEngine.UI;

[ExecuteInEditMode]
public class LanguageImageTools : MonoBehaviour
{
	private Image _imgUI;

	public Object iamgeObject;

	public string imageSourcePath;

	private void Awake()
	{
		_imgUI = GetComponent<Image>();
	}

	private void Update()
	{
	}

	private void Start()
	{
		if (string.IsNullOrEmpty(imageSourcePath) || string.IsNullOrEmpty(Singleton<LanguageMgr>.Ref().GetLanguageSuffix()))
		{
			return;
		}
		int num = imageSourcePath.LastIndexOf("/") + 1;
		string dir = imageSourcePath.Substring(0, num);
		string file = imageSourcePath.Substring(num);
		int dot = file.IndexOf(".");
		string name = file.Substring(0, dot);
		string ext = file.Substring(dot);
		StringBuilder sb = new StringBuilder();
		sb.Clear();
		sb.Append(dir).Append(name).Append("_").Append(Singleton<LanguageMgr>.Ref().GetLanguageSuffix())
			.Append(ext);
		Sprite sprite = UITools.LoadObject<Sprite>(sb.ToString());
		if (sprite == null)
		{
			// REVIVAL: languages without their own picture use the English one (2.1 left the Chinese one)
			sprite = UITools.LoadObject<Sprite>(dir + name + "_en" + ext);
		}
		if (sprite != null)
		{
			_imgUI.sprite = sprite;
		}
	}
}
