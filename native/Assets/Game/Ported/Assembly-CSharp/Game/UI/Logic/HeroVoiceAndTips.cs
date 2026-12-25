// Ported from the 2.1 arm64 build (Game.UI.Logic.HeroVoiceAndTips). All methods ported, incl. .cctor/.ctor
// initializers, <AutioStop>b__26_0, <>c__DisplayClass21_0 (PlayChat lambdas) and the <AutioStop>d__26 iterator.
// GetVoiceInfo's switch: jump table read from the .so (Voice1/Voice2 -> thinking, 3 timing, 4 mana, 5 banning,
// 6 ready, else empty). Tween scales/durations read from the .so (+0.175f/0.2f, -0.08f/0.15f, 0.15f).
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
	public class HeroVoiceAndTips : MonoBehaviour
	{
		public static readonly string HeroVoiceTipsPath = "UI_Battle_HeroVoiceTips_Prefab";

		public Vector3 offset;

		public Transform HeroTarget;

		public RectTransform BarTarget;

		public Text UIMsg;

		public Image UIBg;

		public Vector2 LeftPivot;

		public Vector2 RightPivot;

		private Role _role;

		private Camera _Camera;

		private Vector3 _lastPos;

		private Vector3 _barTargetScale;

		private const int MAX_LINES = 3;

		private Vector3 _flipHorizontalVector = new Vector3(-1f, 1f, 1f);

		private Vector2 _initMsgExtents = Vector2.zero;

		private TextGenerator _textGenerator = new TextGenerator();

		private void Awake()
		{
			_Camera = PvpScene.Instance.SceneCamera;
			_initMsgExtents = UIMsg.rectTransform.rect.size;
		}

		private void OnDestroy()
		{
			Stop();
			_textGenerator = null;
		}

		private void UpdateBarPos()
		{
			if (HeroTarget != null && !HeroTarget.position.Equals(_lastPos))
			{
				Vector3 screenPos = _Camera.WorldToScreenPoint(HeroTarget.position);
				BarTarget.anchoredPosition = screenPos + offset;
				float scale = Mathf.Min(Screen.height / Constant.DesignResolution.y, Screen.width / Constant.DesignResolution.x);
				BarTarget.localScale = _barTargetScale * scale;
				_lastPos = HeroTarget.position;
			}
		}

		private void Init(Role role)
		{
			if (role.Status == RoleStatus.Die)
			{
				return;
			}
			_role = role;
			HeroTarget = role.heroPos.GetHeadBip();
			_barTargetScale = BarTarget.localScale;
			if (PlayerModel.IsMyTeam(role.TeamId))
			{
				BarTarget.pivot = LeftPivot;
			}
			else
			{
				UIBg.transform.localScale = _flipHorizontalVector;
				UIMsg.transform.localScale = _flipHorizontalVector;
				BarTarget.pivot = RightPivot;
			}
			UpdateBarPos();
		}

		private void CalculateMsgLayout(string msg)
		{
			if (string.IsNullOrEmpty(msg))
			{
				UIMsg.text = string.Empty;
				return;
			}
			TextGenerationSettings settings = UIMsg.GetGenerationSettings(_initMsgExtents);
			settings.generationExtents = _initMsgExtents;
			_textGenerator.Invalidate();
			_textGenerator.Populate(msg, settings);
			int places = Utility.CalculatePlaces(msg);
			float width;
			if (msg.Length > _textGenerator.characterCountVisible)
			{
				width = UIMsg.fontSize * (places / 6 + 1);
			}
			else
			{
				width = _initMsgExtents.x;
			}
			UIMsg.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
			UIMsg.text = msg;
		}

		public void PlayChat(Role role, string msg, string voice, Action action)
		{
			Init(role);
			CalculateMsgLayout(msg);
			AudioMgr.PlayEffectPath(voice, delegate
			{
				action?.Invoke();
				PlayHideAnim(delegate
				{
					GameObjectExpand.Destroy(base.gameObject);
				});
			}, false, true);
			PlayShowAnim();
		}

		public void Play(Role role, HeroVoiceTipsController.HeroVoiceEnum voiceType, bool playVoice = true)
		{
			Init(role);
			string voice = string.Empty;
			string msg = string.Empty;
			GetVoiceInfo(voiceType, out voice, out msg);
			if (BarTarget != null && string.IsNullOrWhiteSpace(msg)) BarTarget.gameObject.SetActive(false);   // REVIVAL: no empty bubble (heroes without lines)
			CalculateMsgLayout(msg);
			if (base.gameObject != null && base.gameObject.activeSelf && base.gameObject.activeInHierarchy)
			{
				if (Singleton<PvpSceneModel>.Ref().GetMyTeam().TeamId == role.TeamId)
				{
					AudioMgr.PlayVocal(voice);
				}
				else
				{
					AudioMgr.PlayVocal2(voice);
				}
				PlayShowAnim();
				StopCoroutine("AutioStop");
				StartCoroutine(AutioStop());
			}
		}

		public void Stop()
		{
			StopCoroutine("AutioStop");
			_role.heroVoiceAndTips = null;
			GameObjectExpand.Destroy(base.gameObject);
		}

		private void PlayShowAnim()
		{
			float scale = BarTarget.localScale.x;
			BarTarget.localScale = Vector3.zero;
			DOTween.Sequence().Append(BarTarget.DOScale(scale + 0.175f, 0.2f)).Append(BarTarget.DOScale(scale + -0.08f, 0.15f)).Append(BarTarget.DOScale(scale, 0.15f))
				.SetEase(Ease.OutQuad);
		}

		private void PlayHideAnim(TweenCallback action)
		{
			if (BarTarget == null)
			{
				Debug.LogWarning("HeroVoiceAndTips BarTarget null.............");
				return;
			}
			float scale = BarTarget.localScale.x;
			DOTween.Sequence().Append(BarTarget.DOScale(scale + 0.175f, 0.2f)).Append(BarTarget.DOScale(0f, 0.15f)).SetEase(Ease.OutQuad)
				.OnComplete(action);
		}

		private IEnumerator AutioStop()
		{
			yield return Constant.WaitSec2;
			PlayHideAnim(delegate
			{
				GameObjectExpand.Destroy(base.gameObject);
			});
			yield return null;
		}

		private void GetVoiceInfo(HeroVoiceTipsController.HeroVoiceEnum voiceType, out string voice, out string msg)
		{
			switch (voiceType)
			{
			case HeroVoiceTipsController.HeroVoiceEnum.Voice1:
			case HeroVoiceTipsController.HeroVoiceEnum.Voice2:
				voice = _role.Cfg.GetThinkingVoice(_role.SkinID);
				msg = _role.Cfg.GetThinkingWords(_role.SkinID);
				break;
			case HeroVoiceTipsController.HeroVoiceEnum.Voice3:
				voice = _role.Cfg.GetTimingVoice(_role.SkinID);
				msg = _role.Cfg.GetTimingWords(_role.SkinID);
				break;
			case HeroVoiceTipsController.HeroVoiceEnum.Voice4:
				voice = _role.Cfg.GetManaVoice(_role.SkinID);
				msg = _role.Cfg.GetManaWords(_role.SkinID);
				break;
			case HeroVoiceTipsController.HeroVoiceEnum.Voice5:
				voice = _role.Cfg.GetBanningVoice(_role.SkinID);
				msg = _role.Cfg.GetBanningWords(_role.SkinID);
				break;
			case HeroVoiceTipsController.HeroVoiceEnum.Voice6:
				voice = _role.Cfg.GetReadyVoice(_role.SkinID);
				msg = _role.Cfg.GetReadyWords(_role.SkinID);
				break;
			default:
				voice = string.Empty;
				msg = string.Empty;
				break;
			}
		}
	}
}
