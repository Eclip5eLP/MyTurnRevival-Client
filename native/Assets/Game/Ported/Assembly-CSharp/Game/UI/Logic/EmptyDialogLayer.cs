// Ported from the 2.1 arm64 build (Game.UI.Logic.EmptyDialogLayer incl. <>c, <Show>d__8). All methods ported.
// Revival: Show counts real seconds.
using System.Collections;
using Game.Controller;
using Game.Manager;
using Game.UI.UIMgr;
using Tools;
using UnityEngine.UI;

namespace Game.UI.Logic
{
	public class EmptyDialogLayer : BaseDialogLayer
	{
		public Text TextMsg;

		private int _reconnectNum;

		private string _msg;

		private bool _isStop;

		private string[] _dotStrs = new string[4] { "", ".", "..", "..." };

		private int _maxReconnectTime;

		public override void OnEnter(Intent intent)
		{
			base.OnEnter(intent);
			Bundle extras = intent.GetExtras();
			int.TryParse(LoadConfigMgr.GetGlobalConfig("maxReconnectTime").value, out _maxReconnectTime);
			_reconnectNum = extras.GetInt("reconnectNum");
			_msg = LanguageMgr.LanguageUI("system_5");
			StartCoroutine(Show());
		}

		public void Refresh(int reconnectNum)
		{
			_reconnectNum = reconnectNum;
		}

		private IEnumerator Show()
		{
			int count = 0;
			while (!_isStop)
			{
				if (_maxReconnectTime <= 0)
				{
					ShowReturnLoginLayer();
				}
				count++;
				TextMsg.text = string.Format("{0}{1}({2})", _msg, _dotStrs[count % _dotStrs.Length], _maxReconnectTime);
				// REVIVAL: real time: a replay at 2x counted twice as fast, a paused one not at all (live report 2026-12-25).
				yield return new UnityEngine.WaitForSecondsRealtime(1f);
				_maxReconnectTime--;
			}
		}

		private void ShowReturnLoginLayer()
		{
			_isStop = true;
			Singleton<LoginController>.Ref().SetReconnectTimeOut();
			UpdateHeartbeat.Instance.StopReConnect();
			LayerManager.CloseLayerJustName(new Intent(LayerType.EmptyDialogLayer));
			UITools.ShowQuitGameDialog(LanguageMgr.LanguageUI("system_4"), delegate
			{
				LayerManager.CloseLayerJustName(new Intent(LayerType.AlertDialogLayer));
				Singleton<LoginController>.Ref().ClearData();
			});
		}

		public void OnClickReturnLogin()
		{
			_isStop = true;
			Singleton<LoginController>.Ref().SetReconnectTimeOut();
			UpdateHeartbeat.Instance.StopReConnect();
			Singleton<LoginController>.Ref().ClearData();
		}
	}
}
