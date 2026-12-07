// Ported from the 2.1 arm64 build (Game.UI.Logic.UIActivityDrawItem). All methods ported.
using Game.Manager;
using Tools;
using UnityEngine;
using UnityEngine.UI;

namespace Game.UI.Logic
{
	public class UIActivityDrawItem : MonoBehaviour
	{
		public Image ImgBg;

		private int _index;

		private bool _isBoss;   // REVIVAL

		private string _orderIconPath;

		public void OnInitUI(string iconPath, int index)
		{
			// REVIVAL: the weekly boss's banner is put together here; its entry is no picture path
			_isBoss = iconPath == Revival.Game.BossMode.BannerKey;
			string order = _isBoss ? Revival.Game.BossMode.Look : iconPath;
			if (!string.Equals(_orderIconPath, order))
			{
				ImgBg.color = Color.white;
				Revival.Game.BossMode.Clear(ImgBg.transform);
				if (_isBoss)
				{
					Text any = ImgBg.canvas.rootCanvas.GetComponentInChildren<Text>(true);
					Revival.Game.BossMode.Banner(ImgBg, any != null ? any.font : null);
				}
				else
				{
					LoadSprite(ImgBg, iconPath);
				}
				_orderIconPath = order;
			}
			_index = index;
		}

		private void LoadSprite(Image imgIcon, string path)
		{
			if (imgIcon != null)
			{
				Sprite sprite = AssetBundleManager.Instance.LoadAsset<Sprite>(path);
				imgIcon.sprite = sprite;
				imgIcon.SetNativeSize();
			}
		}

		public void OnDrawItemClicked()
		{
			if (_isBoss)
			{
				Revival.Game.BossMode.Open();
				return;
			}
			Singleton<ActiveTaskController>.Ref().ShowActiveLayer(_index);
		}
	}
}
