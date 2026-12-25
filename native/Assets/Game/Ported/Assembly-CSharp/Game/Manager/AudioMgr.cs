// Ported from the 2.1 arm64 IL2CPP code (Game.Manager.AudioMgr, incl. <>c, <>c__DisplayClass28_0/56_0 and the
// MusicCallback/EffectCallback/PlaySoundWithDelay/VocalCallback iterators). All methods ported.
// Calls that went to FMOD in the original (PlayEffect, FadeBackgroundMusic, UnPauseBackMusicSource and the BGM volume
// tweens around vocals) go to FmodComponent (FMOD for Unity 2.00.09), as in the original.
using System;
using System.Collections;
using DG.Tweening;
using Game.Config;
using Tools;
using UnityEngine;

namespace Game.Manager
{
	public class AudioMgr : MonoBehaviour
	{
		private AudioSource _mBackMusicSource;

		private AudioSource _mEffectMusicSource;

		private AudioSource _mEffectLoopSource;

		private AudioSource _mEffectLoopSource2;

		private AudioSource _mStorySource;

		private AudioSource _mStorySource2;

		public const string MusicSwitchKey = "MusicSwitch";

		public const string SoundEffectSwitchKey = "SoundEffectSwitch";

		private const string VOCAL_FADE_ANIM_ID = "AudioMgr.VocalFadeAnimID";

		private const string BG_MUSIC_FADE_ANIM_ID = "AudioMgr.BGMusicFadeAnimID";

		public float VocalFadeTime = 0.8f;

		public float BGMFadeTime = 0.8f;

		public float BGMFadeRate = 0.3f;

		private static AudioMgr instance;

		private static bool _isQuitting;

		private Coroutine _MusicCallbackCo;

		private Coroutine _EffectCallbackCo;

		private Coroutine _vocalCallbackCo;

		private Coroutine _vocal2CallbackCo;

		public static AudioMgr Instance
		{
			get
			{
				if (instance != null)
				{
					return instance;
				}
				instance = UnityEngine.Object.FindObjectOfType<AudioMgr>();
				if (instance == null && !_isQuitting)
				{
					Create();
				}
				return instance;
			}
		}

		public float MusicVolume
		{
			get
			{
				return PlayerPrefs.GetFloat(MusicSwitchKey, 1f);
			}
			set
			{
				_mBackMusicSource.volume = value;
				PlayerPrefs.SetFloat(MusicSwitchKey, value);
				PlayerPrefs.Save();
			}
		}

		public float EffectVolmue
		{
			get
			{
				return PlayerPrefs.GetFloat(SoundEffectSwitchKey, 1f);
			}
			set
			{
				_mEffectMusicSource.volume = value;
				_mEffectLoopSource.volume = value;
				_mEffectLoopSource2.volume = value;
				_mStorySource.volume = value;
				_mStorySource2.volume = value;
				PlayerPrefs.SetFloat(SoundEffectSwitchKey, value);
				PlayerPrefs.Save();
			}
		}

		public static AudioMgr Create()
		{
			Debug.LogWarning("AudioMgr Create");
			GameObject gameObject = new GameObject("AudioMgr");
			UnityEngine.Object.DontDestroyOnLoad(gameObject);
			instance = gameObject.AddComponent<AudioMgr>();
			return instance;
		}

		private void OnApplicationQuit()
		{
			_isQuitting = true;
		}

		private void Awake()
		{
			if (Instance != this)
			{
				GameObjectExpand.Destroy(base.gameObject, 0f);
				return;
			}
			float musicVolume = PlayerPrefs.GetFloat(MusicSwitchKey, 1f);
			float effectVolume = PlayerPrefs.GetFloat(SoundEffectSwitchKey, 1f);
			_mBackMusicSource = base.gameObject.AddComponent<AudioSource>();
			_mBackMusicSource.loop = true;
			_mBackMusicSource.playOnAwake = false;
			_mBackMusicSource.volume = musicVolume;
			_mEffectMusicSource = base.gameObject.AddComponent<AudioSource>();
			_mEffectMusicSource.loop = false;
			_mEffectMusicSource.playOnAwake = false;
			_mEffectMusicSource.volume = effectVolume;
			_mEffectLoopSource = base.gameObject.AddComponent<AudioSource>();
			_mEffectLoopSource.loop = true;
			_mEffectLoopSource.playOnAwake = false;
			_mEffectLoopSource.volume = effectVolume;
			_mEffectLoopSource2 = base.gameObject.AddComponent<AudioSource>();
			_mEffectLoopSource2.loop = true;
			_mEffectLoopSource2.playOnAwake = false;
			_mEffectLoopSource2.volume = effectVolume;
			_mStorySource = base.gameObject.AddComponent<AudioSource>();
			_mStorySource.loop = false;
			_mStorySource.playOnAwake = false;
			_mStorySource.volume = effectVolume;
			_mStorySource2 = base.gameObject.AddComponent<AudioSource>();
			_mStorySource2.loop = false;
			_mStorySource2.playOnAwake = false;
			_mStorySource2.volume = effectVolume;
		}

		public void PlayMusicBase(string audioPath, bool loop = true, bool restart = false)
		{
			PlayMusicBase(audioPath, null, loop, restart);
		}

		private AudioClip LoadAsset(string key)
		{
			return AssetBundleManager.Instance.LoadAsset<AudioClip>(key);
		}

		public void PlayMusicBase(string audioPath, Action callback, bool loop = true, bool restart = false)
		{
			if (_isQuitting)
			{
				return;
			}
			string currentName = string.Empty;
			if (_mBackMusicSource.clip != null)
			{
				currentName = _mBackMusicSource.clip.name;
			}
			AudioClip clip = AssetBundleManager.Instance.LoadAsset<AudioClip>(audioPath);
			if (clip != null && clip.name == currentName && !restart)
			{
				callback?.Invoke();
				return;
			}
			StopAudioSource(_mBackMusicSource, delegate
			{
				if (clip != null)
				{
					_mBackMusicSource.clip = clip;
					_mBackMusicSource.loop = loop;
					_mBackMusicSource.Play();
					_mBackMusicSource.DOFade(MusicVolume, 0.6f).OnComplete(delegate
					{
						if (callback != null)
						{
							StopMusicCallbackCo();
							_MusicCallbackCo = StartCoroutine(MusicCallback(_mBackMusicSource.clip.length, callback));
						}
					});
				}
				else
				{
					Debug.LogWarning("没有找到音频片段:" + audioPath);
				}
			});
		}

		private void StopMusicCallbackCo()
		{
			if (_MusicCallbackCo != null)
			{
				StopCoroutine(_MusicCallbackCo);
			}
		}

		private IEnumerator MusicCallback(float time, Action callback = null)
		{
			yield return new WaitForSeconds(time);
			callback?.Invoke();
		}

		public void StopMusicBase()
		{
			StopMusicCallbackCo();
			_mBackMusicSource.Stop();
		}

		public static void FadeBackgroundMusic()
		{
			if (Instance == null)
			{
				return;
			}
			FmodComponent.Instance.StopBGM();
		}

		public void FadeBackgroundMusicInternal()
		{
			if (_mBackMusicSource.isPlaying)
			{
				// Fades to MusicVolume (not 0) in the original too.
				_mBackMusicSource.DOFade(MusicVolume, 0.4f).OnComplete(delegate
				{
					_mBackMusicSource.volume = MusicVolume;
					_mBackMusicSource.Stop();
				});
			}
		}

		private void StopEffectCallbackCo()
		{
			if (_EffectCallbackCo != null)
			{
				StopCoroutine(_EffectCallbackCo);
			}
		}

		private IEnumerator EffectCallback(float time, Action callback = null)
		{
			yield return new WaitForSeconds(time);
			callback?.Invoke();
		}

		public void PlayLoopEffectBase(string audioPath)
		{
			if (_isQuitting)
			{
				return;
			}
			AudioClip audioClip = LoadAsset(audioPath);
			if (audioClip == null)
			{
				Debug.LogWarning("没有找到音效片段:" + audioPath);
				return;
			}
			_mEffectLoopSource.Stop();
			_mEffectLoopSource.loop = true;
			_mEffectLoopSource.clip = audioClip;
			_mEffectLoopSource.Play();
		}

		public bool LoopEffectPlaying()
		{
			if (_mEffectLoopSource != null)
			{
				return _mEffectLoopSource.isPlaying;
			}
			return false;
		}

		public void PlayLoopEffectBase2(string audioPath)
		{
			AudioClip audioClip = LoadAsset(audioPath);
			if (audioClip == null)
			{
				Debug.LogWarning("没有找到音效片段:" + audioPath);
				return;
			}
			_mEffectLoopSource2.Stop();
			_mEffectLoopSource2.loop = true;
			_mEffectLoopSource2.clip = audioClip;
			_mEffectLoopSource2.Play();
		}

		public bool LoopEffectPlaying2()
		{
			if (_mEffectLoopSource2 != null)
			{
				return _mEffectLoopSource2.isPlaying;
			}
			return false;
		}

		public float PlayEffectBase(string audioPath, Action callback = null, bool loop = false, bool defAudio = true, float delay = 0f)
		{
			if (_isQuitting)
			{
				return 0f;
			}
			if (string.IsNullOrEmpty(audioPath))
			{
				callback?.Invoke();
				return 0f;
			}
			AudioClip audioClip = LoadAsset(audioPath);
			if (audioClip == null)
			{
				Debug.LogWarning("没有找到音效片段:" + audioPath);
				callback?.Invoke();
				return 0f;
			}
			if (defAudio)
			{
				_mEffectMusicSource.loop = loop;
				_mEffectMusicSource.volume = EffectVolmue;
				_mEffectMusicSource.clip = audioClip;
				if (loop)
				{
					_mEffectMusicSource.Play();
				}
				else
				{
					_mEffectMusicSource.PlayOneShot(audioClip, EffectVolmue);
					if (callback != null)
					{
						StopEffectCallbackCo();
						_EffectCallbackCo = StartCoroutine(EffectCallback(audioClip.length, callback));
					}
				}
			}
			else
			{
				_mEffectMusicSource.clip = audioClip;
				_mEffectMusicSource.Play();
			}
			return audioClip.length;
		}

		private IEnumerator PlaySoundWithDelay(string audioPath, float delay, Action callback = null)
		{
			yield return new WaitForSeconds(delay);
			PlayEffectBase(audioPath, callback);
		}

		private void PlayEffectBaseDelay(string audioPath, float delay, Action callback = null)
		{
			StartCoroutine(PlaySoundWithDelay(audioPath, delay, callback));
		}

		public void StopEffectBase()
		{
			StopEffectCallbackCo();
			if (_mEffectMusicSource.isPlaying)
			{
				_mEffectMusicSource.Stop();
			}
		}

		public void StopLoopEffectBase()
		{
			if (_mEffectLoopSource.isPlaying)
			{
				_mEffectLoopSource.Stop();
			}
		}

		public void FadeLoopEffectBase()
		{
			if (_mEffectLoopSource.isPlaying)
			{
				_mEffectLoopSource.DOFade(0f, 0.4f).OnComplete(delegate
				{
					_mEffectLoopSource.volume = EffectVolmue;
					_mEffectLoopSource.Stop();
				});
			}
		}

		public void StopLoopEffectBase2()
		{
			if (_mEffectLoopSource2.isPlaying)
			{
				_mEffectLoopSource2.Stop();
			}
		}

		public void FadeLoopEffectBase2()
		{
			if (_mEffectLoopSource2.isPlaying)
			{
				_mEffectLoopSource2.DOFade(0f, 0.4f).OnComplete(delegate
				{
					_mEffectLoopSource2.volume = EffectVolmue;
					_mEffectLoopSource2.Stop();
				});
			}
		}

		public static float PlayVocal(string vocalPath, Action callback = null)
		{
			if (Instance == null)
			{
				return 0f;
			}
			Instance.StopVocalInternal();
			AudioMgr audioMgr = Instance;
			return audioMgr.PlayVocalInternal(vocalPath, audioMgr._mStorySource, ref audioMgr._vocalCallbackCo, callback);
		}

		// REVIVAL: a spoken line with its text on screen. Without a recording (Sue, whose lines are ours) the text stays for as long as it takes to
		// read; the original ended it at once and left the box open. No text and no recording: nothing (0).
		public static float PlayLine(string vocalPath, string words, Action callback = null)
		{
			if (Instance == null || string.IsNullOrWhiteSpace(words) || (!string.IsNullOrEmpty(vocalPath) && Instance.LoadAsset(vocalPath) != null))
			{
				return PlayVocal(vocalPath, callback);
			}
			Instance.StopVocalInternal();
			float time = 0f;
			foreach (char c in words)
			{
				time += c > 0x2E80 ? 0.16f : 0.055f;   // CJK characters say more
			}
			time += 2f;
			Instance._vocalCallbackCo = Instance.StartCoroutine(Instance.VocalCallback(time, callback));
			return time;
		}

		public static void StopVocal()
		{
			if (!(Instance == null))
			{
				Instance.StopVocalInternal();
			}
		}

		public static void FadeVocal(bool fadeOut = true)
		{
			if (!(Instance == null))
			{
				// The original passes a constant false here (the parameter is unused by FadeVocalInternal anyway).
				Instance.FadeVocalInternal(false);
			}
		}

		public static float PlayVocal2(string vocalPath, Action callback = null)
		{
			if (Instance == null)
			{
				return 0f;
			}
			Instance.StopVocal2Internal();
			AudioMgr audioMgr = Instance;
			return audioMgr.PlayVocalInternal(vocalPath, audioMgr._mStorySource2, ref audioMgr._vocal2CallbackCo, callback);
		}

		public static void StopVocal2()
		{
			if (!(Instance == null))
			{
				Instance.StopVocal2Internal();
			}
		}

		public static void FadeVocal2(bool fadeOut = true)
		{
			if (!(Instance == null))
			{
				Instance.FadeVocal2Internal(false);
			}
		}

		private float PlayVocalInternal(string vocalPath, AudioSource audioSource, ref Coroutine co, Action callback = null)
		{
			if (_isQuitting)
			{
				return 0f;
			}
			if (string.IsNullOrEmpty(vocalPath))
			{
				callback?.Invoke();
				return 0f;
			}
			AudioClip audioClip = LoadAsset(vocalPath);
			if (audioClip == null)
			{
				Debug.LogWarning("没有找到人声片段:" + vocalPath);
				callback?.Invoke();
				return 0f;
			}
			// Duck the BGM while the vocal plays.
			DOTween.Kill(BG_MUSIC_FADE_ANIM_ID);
			DOTween.To(() => FmodComponent.Instance.GetBGMVolume(), delegate(float x)
			{
				FmodComponent.Instance.SetBGMVolume(x);
			}, MusicVolume * BGMFadeRate, BGMFadeTime).SetId(BG_MUSIC_FADE_ANIM_ID);
			DOTween.Kill(VOCAL_FADE_ANIM_ID);
			audioSource.volume = EffectVolmue;
			audioSource.clip = audioClip;
			audioSource.Play();
			StopVocalCallbackCo(co);
			co = StartCoroutine(VocalCallback(audioClip.length, delegate
			{
				DOTween.Kill(BG_MUSIC_FADE_ANIM_ID);
				DOTween.To(() => FmodComponent.Instance.GetBGMVolume(), delegate(float x)
				{
					FmodComponent.Instance.SetBGMVolume(x);
				}, MusicVolume, BGMFadeTime).SetId(BG_MUSIC_FADE_ANIM_ID);
				callback?.Invoke();
			}));
			return audioClip.length;
		}

		private float PlayVocalInternal(string vocalPath, Action callback = null)
		{
			return PlayVocalInternal(vocalPath, _mStorySource, ref _vocalCallbackCo, callback);
		}

		private void StopVocalInternal(bool fadeInVolume = true)
		{
			StopVocalCallbackCo(_vocalCallbackCo);
			if (_mStorySource.isPlaying)
			{
				_mStorySource.Stop();
			}
			DOTween.Kill(BG_MUSIC_FADE_ANIM_ID);
			DOTween.To(() => FmodComponent.Instance.GetBGMVolume(), delegate(float x)
			{
				FmodComponent.Instance.SetBGMVolume(x);
			}, MusicVolume, fadeInVolume ? BGMFadeTime : 0f).SetId(BG_MUSIC_FADE_ANIM_ID);
		}

		private void FadeVocalInternal(bool fadeOut = true)
		{
			if (_mStorySource.isPlaying)
			{
				StopVocalCallbackCo(_vocalCallbackCo);
				DOTween.Kill(VOCAL_FADE_ANIM_ID);
				DOTween.To(() => _mStorySource.volume, delegate(float x)
				{
					_mStorySource.volume = x;
				}, 0f, VocalFadeTime).SetId(VOCAL_FADE_ANIM_ID);
				DOTween.Kill(BG_MUSIC_FADE_ANIM_ID);
				DOTween.To(() => FmodComponent.Instance.GetBGMVolume(), delegate(float x)
				{
					FmodComponent.Instance.SetBGMVolume(x);
				}, MusicVolume, BGMFadeTime).SetId(BG_MUSIC_FADE_ANIM_ID);
			}
			else
			{
				StopVocalCallbackCo(_vocalCallbackCo);   // REVIVAL: a line without a recording (PlayLine)
			}
		}

		private float PlayVocal2Internal(string vocalPath, Action callback = null)
		{
			return PlayVocalInternal(vocalPath, _mStorySource2, ref _vocal2CallbackCo, callback);
		}

		private void StopVocal2Internal(bool fadeInVolume = true)
		{
			StopVocalCallbackCo(_vocal2CallbackCo);
			if (_mStorySource2.isPlaying)
			{
				_mStorySource2.Stop();
			}
			DOTween.Kill(BG_MUSIC_FADE_ANIM_ID);
			DOTween.To(() => FmodComponent.Instance.GetBGMVolume(), delegate(float x)
			{
				FmodComponent.Instance.SetBGMVolume(x);
			}, MusicVolume, fadeInVolume ? BGMFadeTime : 0f).SetId(BG_MUSIC_FADE_ANIM_ID);
		}

		private void FadeVocal2Internal(bool fadeOut = true)
		{
			if (_mStorySource2.isPlaying)
			{
				StopVocalCallbackCo(_vocal2CallbackCo);
				DOTween.Kill(VOCAL_FADE_ANIM_ID);
				DOTween.To(() => _mStorySource2.volume, delegate(float x)
				{
					_mStorySource2.volume = x;
				}, 0f, VocalFadeTime).SetId(VOCAL_FADE_ANIM_ID);
				DOTween.Kill(BG_MUSIC_FADE_ANIM_ID);
				DOTween.To(() => FmodComponent.Instance.GetBGMVolume(), delegate(float x)
				{
					FmodComponent.Instance.SetBGMVolume(x);
				}, MusicVolume, BGMFadeTime).SetId(BG_MUSIC_FADE_ANIM_ID);
			}
		}

		private void StopVocalCallbackCo(Coroutine co)
		{
			if (co != null)
			{
				StopCoroutine(co);
			}
		}

		private IEnumerator VocalCallback(float time, Action callback = null)
		{
			yield return new WaitForSeconds(time);
			callback?.Invoke();
		}

		private void StopAudioSource(AudioSource audioSource, Action callback)
		{
			StopMusicCallbackCo();
			if (audioSource != null && audioSource.isPlaying)
			{
				// The fade-out is not awaited: the callback runs right away in the original too.
				audioSource.DOFade(0f, 0.4f);
			}
			callback?.Invoke();
		}

		public void StopAll()
		{
			StopMusicCallbackCo();
			_mBackMusicSource.Stop();
			_mEffectLoopSource.Stop();
			_mEffectLoopSource2.Stop();
			_mStorySource.Stop();
			_mStorySource2.Stop();
		}

		public void SetBackMusicSourcePlay()
		{
			if (!(_mBackMusicSource != null) || !_mBackMusicSource.isPlaying)
			{
				_mBackMusicSource.Play();
			}
		}

		public static void StopMusic()
		{
			if (!(Instance == null))
			{
				Instance.StopMusicBase();
			}
		}

		public static void PlayMusic(string audioKey, bool loop = true, bool restart = false)
		{
			PlayMusic(audioKey, null, loop, restart);
		}

		public static void PlayMusic(string audioKey, Action callback, bool loop = true, bool restart = false)
		{
			string audioPathByName = GetAudioPathByName(audioKey);
			if (!string.IsNullOrEmpty(audioPathByName))
			{
				Instance.PlayMusicBase(audioPathByName, callback, loop, restart);
			}
		}

		public static void PlayEffect(string audioKey, Action callback = null, bool loop = false, bool defAudio = true)
		{
			// The original plays effects by key through FMOD only (callback/loop/defAudio unused).
			FmodComponent.Instance.PlayAudioByKey(audioKey);
		}

		public static float PlayEffectPath(string audioPath, Action callback = null, bool loop = false, bool defAudio = true)
		{
			if (Instance == null)
			{
				return 0f;
			}
			return Instance.PlayEffectBase(audioPath, callback, loop, defAudio);
		}

		public static void PlayEffectDelay(string audioKey, float delay, Action callback = null)
		{
			string audioPathByName = GetAudioPathByName(audioKey);
			if (!string.IsNullOrEmpty(audioPathByName))
			{
				PlayEffectPathDelay(audioPathByName, delay, callback);
			}
		}

		public static void PlayEffectPathDelay(string audioPath, float delay, Action callback = null)
		{
			if (!(Instance == null))
			{
				if (delay > 0f)
				{
					Instance.StartCoroutine(Instance.PlaySoundWithDelay(audioPath, delay, callback));
				}
				else
				{
					Instance.PlayEffectBase(audioPath, callback);
				}
			}
		}

		private static string GetAudioPathByName(string audioKey)
		{
			string result = string.Empty;
			if (Instance == null)
			{
				Debug.LogWarning("PlayEffect Error. AudioMgr.Instance == null");
				return result;
			}
			Cfg_Audio_JsonReader cfg_Audio_JsonReader = Singleton<CfgMgr>.Ref().GetFile("Cfg_Audio_Json.json") as Cfg_Audio_JsonReader;
			if (cfg_Audio_JsonReader == null)
			{
				Debug.LogWarning("PlayEffect Error. audioJsonReader == null");
				return result;
			}
			Cfg_Audio_JsonData value = null;
			cfg_Audio_JsonReader.DataInFile.TryGetValue(audioKey, out value);
			if (value != null)
			{
				result = value.audio_path;
			}
			else
			{
				Debug.LogWarningFormat("Play Music Error. audioKey:{0} is not exist in table.", audioKey);
			}
			return result;
		}

		public static void PlayEffectDelay(string audioKey, float delay)
		{
			string audioPathByName = GetAudioPathByName(audioKey);
			if (!string.IsNullOrEmpty(audioPathByName))
			{
				if (delay > 0f)
				{
					Instance.StartCoroutine(Instance.PlaySoundWithDelay(audioPathByName, delay));
				}
				else
				{
					Instance.PlayEffectBase(audioPathByName);
				}
			}
		}

		public static void PlayLoopEffect(string audioKey)
		{
			string audioPathByName = GetAudioPathByName(audioKey);
			if (!string.IsNullOrEmpty(audioPathByName))
			{
				Instance.PlayLoopEffectBase(audioPathByName);
			}
		}

		public static void PlayLoopEffect2(string audioKey)
		{
			string audioPathByName = GetAudioPathByName(audioKey);
			if (!string.IsNullOrEmpty(audioPathByName))
			{
				Instance.PlayLoopEffectBase2(audioPathByName);
			}
		}

		public static bool IsLoopEffectPlaying()
		{
			if (Instance == null)
			{
				return false;
			}
			return Instance.LoopEffectPlaying();
		}

		public static bool IsLoopEffectPlaying2()
		{
			if (Instance == null)
			{
				return false;
			}
			return Instance.LoopEffectPlaying2();
		}

		public static void StopEffect()
		{
			if (!(Instance == null))
			{
				Instance.StopEffectBase();
			}
		}

		public static void StopLoopEffect()
		{
			if (!(Instance == null))
			{
				Instance.StopLoopEffectBase();
			}
		}

		public static void FadeLoopEffect()
		{
			if (!(Instance == null))
			{
				Instance.FadeLoopEffectBase();
			}
		}

		public static void StopLoopEffect2()
		{
			if (!(Instance == null))
			{
				Instance.StopLoopEffectBase2();
			}
		}

		public static void FadeLoopEffect2()
		{
			if (!(Instance == null))
			{
				Instance.FadeLoopEffectBase2();
			}
		}

		public static void StopAllLoopEffect()
		{
			StopLoopEffect();
			StopLoopEffect2();
		}

		public static void UnPauseBackMusicSource()
		{
			FmodComponent.Instance.ResumeBGM();
		}
	}
}
