// Ported from the 2.1 arm64 build (CommonRedPoint). All methods ported, incl. the .ctor field initializers.
using Game.Manager;
using Game.Manager.RedMgr;
using Tools;
using UnityEngine;
using UnityEngine.UI;

public class CommonRedPoint : RecycleAsset
{
	private readonly string EmptyNumImgPath = "UI_Common_RedDot";

	private readonly string GreenImagePath = "UI_Common_BadgeNum_Green";

	private readonly string RedImagePath = "UI_Common_BadgeNum";

	private readonly string RedFlagImagePath = "UI_Common_Card_NewLabel";

	private const int MAX_NUM = 99;

	private const string MORE_SYMBOL = "...";

	public Text TextNum;

	public Image ImgBg;

	private RedPointType _redPointTy;

	private int redPointNum;

	private GameObject _effectObj;

	private string _redPointNodeName;

	public string RedPointNodeName
	{
		get
		{
			return _redPointNodeName;
		}
		set
		{
			OnResetUI();
			_redPointNodeName = value;
			SetRedPointCallBack();
			ShowRedPoint();
		}
	}

	public GameObject EffectObj
	{
		set
		{
			_effectObj = value;
		}
	}

	public RedPointType RedPointTy
	{
		get
		{
			return _redPointTy;
		}
		set
		{
			_redPointTy = value;
		}
	}

	private void OnResetUI()
	{
		_effectObj = null;
		SetText("");
	}

	private void InitUI()
	{
		SetRedPointCallBack();
		ShowRedPoint();
	}

	public void ShowRedPoint()
	{
		Singleton<RedPointManager>.Ref().ShowNodeInvoke(_redPointNodeName);
	}

	public void ShowRedPoint(int num)
	{
		redPointNum = num;
		SetCommonRedPointData();
	}

	/// <summary>REVIVAL: gives its node free at once. OnDestroy runs at the end of the frame, and would then unhook the dot of the screen that
	/// replaced this one.</summary>
	public void Release()
	{
		Singleton<RedPointManager>.Ref().CancelRedPointNodeCallBack(_redPointNodeName);
		_redPointNodeName = null;
	}

	public void OnDestroy()
	{
		Singleton<RedPointManager>.Ref().CancelRedPointNodeCallBack(_redPointNodeName);
	}

	public override void OnRecycle()
	{
		base.OnRecycle();
		Singleton<RedPointManager>.Ref().CancelRedPointNodeCallBack(_redPointNodeName);
	}

	private void SetRedPointCallBack()
	{
		Singleton<RedPointManager>.Ref().SetRedPointNodeCallBack(_redPointNodeName, RedPointCallBack);
	}

	private void RedPointCallBack(RedPointNode nodeData)
	{
		redPointNum = nodeData.pointNum;
		_redPointTy = nodeData.redPointType;
		SetCommonRedPointData();
	}

	private void SetCommonRedPointData()
	{
		if (redPointNum != 0)
		{
			RefreshUI();
			SetGameObjectActive(base.transform.gameObject, true);
			SetGameObjectActive(_effectObj, true);
		}
		else
		{
			SetGameObjectActive(base.transform.gameObject, false);
			SetGameObjectActive(_effectObj, false);
		}
	}

	private void RefreshUI()
	{
		string imgPath = LoadConfigMgr.GetResourceCode(EmptyNumImgPath);
		float scale = 1f;
		switch (_redPointTy)
		{
		case RedPointType.Img:
			imgPath = LoadConfigMgr.GetResourceCode(EmptyNumImgPath);
			SetText("");
			break;
		case RedPointType.RedImgAndNum:
			imgPath = LoadConfigMgr.GetResourceCode(RedImagePath);
			SetText(redPointNum);
			break;
		case RedPointType.GreenImgAndNum:
			imgPath = LoadConfigMgr.GetResourceCode(GreenImagePath);
			SetText(redPointNum);
			break;
		case RedPointType.RedImgAndNewFont:
			imgPath = LoadConfigMgr.GetResourceCode(RedFlagImagePath);
			SetText(LanguageMgr.LanguageUI("UI_NewMainUI_NewRedPoint"));
			scale = 0.7f;
			break;
		case RedPointType.GreenImgAndFreeFont:
			imgPath = LoadConfigMgr.GetResourceCode(GreenImagePath);
			SetText(LanguageMgr.LanguageUI("UI_NewMainUI_FreeRedPoint"));
			break;
		}
		SetRedPointImg(imgPath, scale);
	}

	private void SetRedPointImg(string imgPath, float scale = 1f)
	{
		Sprite sprite = AssetBundleManager.Instance.LoadAsset<Sprite>(imgPath);
		if (sprite != null && ImgBg != null)
		{
			ImgBg.sprite = sprite;
			ImgBg.SetNativeSize();
			RectTransform rectTransform = ImgBg.rectTransform;
			rectTransform.sizeDelta = rectTransform.sizeDelta * scale;
		}
	}

	private void SetText(int num)
	{
		SetText((num > MAX_NUM) ? MORE_SYMBOL : num.ToString());
	}

	private void SetText(string des)
	{
		if (TextNum != null)
		{
			TextNum.text = des;
		}
	}

	private void SetGameObjectActive(GameObject obj, bool active)
	{
		if (obj != null && obj.activeSelf != active)
		{
			obj.SetActive(active);
		}
	}
}
