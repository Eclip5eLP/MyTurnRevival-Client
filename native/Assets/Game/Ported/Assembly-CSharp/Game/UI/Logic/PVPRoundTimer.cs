// Ported from the 2.1 arm64 build (Game.UI.Logic.PVPRoundTimer). All methods ported, incl. <>c__DisplayClass22_0
// (TimerStart's callback), the <WaitForBegin>d__24 iterator and the ctor (_showTimeMax = 15, _curPlayAudio = "").
// DOFillAmount duration 0.3 read from the .so. The FMOD calls stay calls into FmodComponent (a no-op in the revival).
using System;
using System.Collections;
using DG.Tweening;
using Game.Controller;
using Game.Manager;
using Game.Model;
using Game.Model.PVP;
using Tools;
using UnityEngine;
using UnityEngine.UI;

namespace Game.UI.Logic
{
	public class PVPRoundTimer : MonoBehaviour
	{
		public Transform TranRoot;

		public Text TextTime;

		public Font FontTime1;

		public Font FontTime2;

		public Image ImgTimeBar;

		public GameObject FxCountDownWarningEffect;

		private Coroutine _timerCoroutine;

		private bool _isTurnMe;

		private bool _isStop;

		private TimeTools _TimeTools;

		private int _showTimeMax = 15;

		private string _curPlayAudio = "";

		// REVIVAL: a played card gives time back, so the same turn's timer starts again and again: one "hurry up" line per turn, and the
		// bar does not jump to full and back.
		private string _turnTeam;

		private bool _turnVoice;

		private int _curPlayAudioID1;

		private int _curPlayAudioID2;

		private void PlayStart(int time)
		{
			if (!TranRoot.gameObject.activeSelf)
			{
				TranRoot.gameObject.SetActive(true);
			}
			PlayNumber(time);
		}

		private void PlayEnd()
		{
			TextTime.text = "";
			if (TranRoot.gameObject.activeSelf)
			{
				TranRoot.gameObject.SetActive(false);
			}
		}

		private void PlayNumber(int val)
		{
			TextTime.font = ((val >= 6) ? FontTime1 : FontTime2);
			TextTime.text = val.ToString();
		}

		private void Awake()
		{
			_showTimeMax = int.Parse(LoadConfigMgr.GetGlobalConfig("maxShowRoundTime").value);
		}

		private void Start()
		{
			_TimeTools = Singleton<TimeTools>.Ref();
			PlayEnd();
			OnRegisterEvent();
			FristStart();
		}

		private void OnDestroy()
		{
			UnRegisterEvent();
			StopTimerAudio();
		}

		private void OnRegisterEvent()
		{
			UITools.ReceiveMessage("RoleEvent.RoundTimer", OnRoundTimer);
			UITools.ReceiveMessage("RoleEvent.RoundTimerStop", OnRoundTimerStop);
		}

		private void UnRegisterEvent()
		{
			UITools.RemoveMessage("RoleEvent.RoundTimer", OnRoundTimer);
			UITools.RemoveMessage("RoleEvent.RoundTimerStop", OnRoundTimerStop);
		}

		private void FristStart()
		{
			RoundTimeOut roundTimeOut = Singleton<PvpSceneModel>.Ref().roundTimeOut;
			if (roundTimeOut != null && roundTimeOut.EndTime >= 1)
			{
				_isTurnMe = PlayerModel.IsMyTeam(roundTimeOut.TeamID);
				TimerStart(_isTurnMe, roundTimeOut.EndTime);
			}
		}

		private void OnRoundTimer(params object[] param)
		{
			string teamID = param[0] as string;
			int roundTime = (int)param[1];
			_isTurnMe = PlayerModel.IsMyTeam(teamID);
			bool again = teamID == _turnTeam;
			_turnTeam = teamID;
			_turnVoice = again && _turnVoice;
			TimerStart(_isTurnMe, roundTime, again);
		}

		private void OnRoundTimerStop(params object[] param)
		{
			if (_timerCoroutine != null)
			{
				StopCoroutine(_timerCoroutine);
			}
			PlayEnd();
		}

		private void TimerStart(bool turnMe, int roundTime, bool again = false)
		{
			if (!again)
			{
				StopAllTimerProcress();
			}
			PlayEnd();
			if (_timerCoroutine != null)
			{
				_isStop = true;
				StopTimerAudio();
				StopCoroutine(_timerCoroutine);
			}
			if (Singleton<PvpSceneModel>.Ref().battleStatus == BattleStatus.None)
			{
				_isStop = false;
				_timerCoroutine = StartCoroutine(WaitForBegin(roundTime, delegate
				{
					if (!_turnVoice)
					{
						_turnVoice = true;
						PlayVoice(turnMe);
					}
					PlayTimerAnim();
				}));
			}
		}

		private void PlayVoice(bool turnMe)
		{
			Singleton<HeroVoiceTipsController>.Ref().ResetTime();
			Singleton<HeroVoiceTipsController>.Ref().DoTimingVoice((!turnMe) ? TeamType.Other : TeamType.My);
		}

		private IEnumerator WaitForBegin(int finishTime, Action callback)
		{
			while (true)
			{
				int num = (int)(finishTime - _TimeTools.GetServerTime());
				if (num <= 0 || StopTimerNow())
				{
					break;
				}
				if (Singleton<PvpSceneModel>.Ref().battleStatus != BattleStatus.None)
				{
					PlayEnd();
				}
				else if (num > _showTimeMax)
				{
					PlayEnd();
					StopTimerAnim();
					StopTimerProcressAnim();
				}
				else
				{
					PlayStart(num);
					if (num >= 6)
					{
						callback?.Invoke();
						callback = null;
					}
				}
				PlayTimerProcressAnim((float)num / (float)_showTimeMax);
				PlayTimerAudio(num);
				yield return Constant.WaitSec1;
			}
			TimeOut();
			yield return null;
		}

		private bool StopTimerNow()
		{
			if (_isStop)
			{
				return true;
			}
			return Singleton<PvpSceneModel>.Ref().battleStatus != BattleStatus.None;
		}

		private void TimeOut()
		{
			PlayEnd();
			StopTimerAudio();
			StopTimerAnim();
			StopTimerProcressAnim();
			UITools.DispatchMessage("RoleEvent.TimeOut");
		}

		private void PlayTimerAudio(int sec)
		{
			if (sec <= 0)
			{
				StopTimerAudio();
			}
			else if (sec == 1)
			{
				FmodComponent.Instance.PlayAudioByKey(UIPlaySound.CommonSoundType.CountDown3.ToString());
			}
			else if (sec <= 5)
			{
				if (!_curPlayAudio.Equals(UIPlaySound.CommonSoundType.CountDown2.ToString()))
				{
					FmodComponent.Instance.StopAudio(_curPlayAudioID1, FMOD.Studio.STOP_MODE.IMMEDIATE);
					_curPlayAudio = UIPlaySound.CommonSoundType.CountDown2.ToString();
					_curPlayAudioID2 = FmodComponent.Instance.PlayAudioByKey(_curPlayAudio);
				}
			}
			else if (sec <= 15 && !_curPlayAudio.Equals(UIPlaySound.CommonSoundType.CountDown.ToString()))
			{
				_curPlayAudio = UIPlaySound.CommonSoundType.CountDown.ToString();
				_curPlayAudioID1 = FmodComponent.Instance.PlayAudioByKey(_curPlayAudio);
			}
		}

		private void StopTimerAudio()
		{
			_curPlayAudio = "";
			FmodComponent.Instance.StopAudio(_curPlayAudioID1, FMOD.Studio.STOP_MODE.IMMEDIATE);
			FmodComponent.Instance.StopAudio(_curPlayAudioID2, FMOD.Studio.STOP_MODE.IMMEDIATE);
		}

		private void PlayTimerAnim()
		{
			if (!FxCountDownWarningEffect.gameObject.activeSelf)
			{
				FxCountDownWarningEffect.gameObject.SetActive(true);
			}
		}

		private void StopTimerAnim()
		{
			if (FxCountDownWarningEffect.gameObject.activeSelf)
			{
				FxCountDownWarningEffect.gameObject.SetActive(false);
			}
		}

		private void PlayTimerProcressAnim(float val)
		{
			if (_isTurnMe)
			{
				ImgTimeBar.DOFillAmount(val, 0.3f);
			}
		}

		private void StopTimerProcressAnim()
		{
			if (_isTurnMe)
			{
				ImgTimeBar.fillAmount = 1f;
			}
		}

		private void StopAllTimerProcress()
		{
			ImgTimeBar.fillAmount = 1f;
			StopTimerAnim();
		}
	}
}
