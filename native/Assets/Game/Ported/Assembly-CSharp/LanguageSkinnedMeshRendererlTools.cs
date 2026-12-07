// Ported from the 2.1 arm64 build (LanguageSkinnedMeshRendererlTools). All methods ported.
using System.Text;
using Game.Manager;
using Tools;
using UnityEngine;

[ExecuteInEditMode]
public class LanguageSkinnedMeshRendererlTools : MonoBehaviour
{
	private SkinnedMeshRenderer _skinnedMeshRenderer;

	public Object materialObject;

	public string materialSourcePath;

	private void Awake()
	{
		_skinnedMeshRenderer = GetComponent<SkinnedMeshRenderer>();
	}

	private void Update()
	{
	}

	private void Start()
	{
		if (string.IsNullOrEmpty(materialSourcePath) || string.IsNullOrEmpty(Singleton<LanguageMgr>.Ref().GetLanguageSuffix()))
		{
			return;
		}
		int num = materialSourcePath.LastIndexOf("/") + 1;
		string dir = materialSourcePath.Substring(0, num);
		string fileName = materialSourcePath.Substring(num);
		int dot = fileName.IndexOf(".");
		string name = fileName.Substring(0, dot);
		string ext = fileName.Substring(dot);
		StringBuilder stringBuilder = new StringBuilder();
		stringBuilder.Clear();
		stringBuilder.Append(dir).Append(name).Append("_")
			.Append(Singleton<LanguageMgr>.Ref().GetLanguageSuffix())
			.Append(ext);
		Material material = UITools.LoadObject<Material>(stringBuilder.ToString());
		if (material == null)
		{
			// REVIVAL: languages without their own picture use the English one (2.1 left the Chinese one)
			material = UITools.LoadObject<Material>(dir + name + "_en" + ext);
		}
		if (material != null)
		{
			_skinnedMeshRenderer.material = material;
		}
	}
}
