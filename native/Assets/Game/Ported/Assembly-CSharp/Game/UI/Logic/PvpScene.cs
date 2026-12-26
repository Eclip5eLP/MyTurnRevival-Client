// Ported from the 2.1 arm64 build (Game.UI.Logic.PvpScene incl. SceneState, UpdateFunc, <PlayBgMusic>b__32_0 as a lambda).
// All methods ported. Revival: none here (the FmodComponent BGM call stays; FMOD itself is a no-op in the revival).
using System.Collections.Generic;
using Game.Config;
using Game.Controller;
using Game.Manager;
using Game.Model;
using Game.Model.PVP;
using Game.UI.UIMgr;
using Revival.Game.Battle;
using Tools;
using UnityEngine;

namespace Game.UI.Logic
{
	public class PvpScene : BaseScene
	{
		public enum SceneState
		{
			None = 0,
			LoadingRes = 1,
			PostMsg = 2,
			FightShow = 3,
			CardShow = 4,
			ChooseCard = 5,
			EndFight = 6,
			Pause = 7
		}

		private delegate bool UpdateFunc();

		public CameraController SceneCameraRoot;

		public Camera SceneCamera;

		public Camera SelectTargetCamera;

		public Camera SelectTargetFx;

		public Camera UICamera;

		public Vector3 CameraOrignPos = Vector3.zero;

		private Cfg_SkillDefine_JsonReader skillDefineCfg;

		public PvpFightRoot fightRoot;

		public GameObject sceneObjRoot;

		public GameObject BattleGroudLocation;

		public GameObject CanvasWeakNetWorkError;

		public SpriteRenderer BattleBg;

		private List<string> randomMusics;

		private List<string> randomMusicsRm;

		private static PvpScene mInstance;

		private UpdateFunc[] SceneUpdateCallback;

		private Stack<SceneState> stackState = new Stack<SceneState>(5);

		private SceneState mCurState = SceneState.LoadingRes;

		private List<string> _audioIDs;

		public static PvpScene Instance
		{
			get
			{
				return mInstance;
			}
		}

		public SceneState GetState()
		{
			return mCurState;
		}

		public void SetState(SceneState newState, bool IsPushOldState = true)
		{
			if (IsPushOldState)
			{
				stackState.Push(mCurState);
			}
			mCurState = newState;
		}

		public void PopState()
		{
			if (stackState.Count >= 1)
			{
				mCurState = stackState.Pop();
			}
		}

		public override void Awake()
		{
			if (Singleton<PvpSceneModel>.Ref().battleType == BattleType.PVPTutorial)
			{
				TutorialController.Log(0, Singleton<TutorialModel>.Ref().CurTutorialLevel());
			}
			base.Awake();
			if (mInstance != null)
			{
				GameObjectExpand.Destroy(base.gameObject, 0f);
				return;
			}
			mInstance = this;
			SceneUpdateCallback = new UpdateFunc[8] { OnNone, OnLoadingRes, OnPostMsg, OnFightShow, OnCardShow, OnChooseCard, OnEndFight, OnPause };
			if (SceneCameraRoot != null)
			{
				CameraOrignPos = SceneCameraRoot.transform.position;
			}
		}

		private void Start()
		{
			SendBattleType();
			AudioMgr.StopLoopEffect();
			InitBattleBg();
			InitMusic();
			PlayBgMusic();
			mCurState = SceneState.LoadingRes;
			if (Singleton<PvpSceneModel>.Ref().IsTv)
			{
				mCurState = SceneState.PostMsg;
			}
			skillDefineCfg = Singleton<CfgMgr>.Ref().GetFile("Cfg_SkillDefine_Json.json") as Cfg_SkillDefine_JsonReader;
			fightRoot.Init();
			Singleton<PvpSceneController>.Ref().ShowPvpControlUILayer();
			if (!Singleton<PvpSceneModel>.Ref().IsReconnect && Singleton<TutorialModel>.Ref().IsTutorialLevel())
			{
				Singleton<TutorialController>.Ref().TriggerTutorial(TutorialController.TutorialType.PlayingInstrution);
			}
			GameRecorderManager.Instance.JudgeShowRecorder();
		}

		public void LoadUILayerFinish()
		{
			if ((Singleton<PvpSceneModel>.Ref().IsReconnect || !Singleton<TutorialModel>.Ref().IsTutorialLevel()) && !Singleton<PvpSceneModel>.Ref().IsTv)
			{
				mCurState = SceneState.PostMsg;
			}
			if (!Singleton<PvpSceneModel>.Ref().IsBattleExist)
			{
				Singleton<PvpSceneController>.Ref().ShowReloginAlert();
			}
		}

		private void SendBattleType()
		{
			// Value table read from the .so (switch on battleType 2..17, default 1).
			Constant.EnumGameModelType enumGameModelType;
			switch (Singleton<PvpSceneModel>.Ref().battleType)
			{
			case BattleType.PVE:
				enumGameModelType = Constant.EnumGameModelType.PVEBattle;
				break;
			case BattleType.PVPFriend:
			case BattleType.UnlimitVs:
			case BattleType.ArenaVs:
			case BattleType.Arena2Vs:
				enumGameModelType = Constant.EnumGameModelType.FriendBattle;
				break;
			case BattleType.Peak:
				enumGameModelType = Constant.EnumGameModelType.ArenaBattle;
				break;
			case BattleType.Ranking:
				enumGameModelType = Constant.EnumGameModelType.RankBattle;
				break;
			case BattleType.Trial:
				enumGameModelType = Constant.EnumGameModelType.Trial;
				break;
			case BattleType.Psw_FairVs:
			case BattleType.Psw_UnlimitVs:
			case BattleType.Psw_ArenaVs:
			case BattleType.Psw_Arena2Vs:
				enumGameModelType = Constant.EnumGameModelType.PswMatchBattle;
				break;
			case BattleType.Activity_Battle:
				enumGameModelType = Constant.EnumGameModelType.ActivityBattle;
				break;
			default:
				enumGameModelType = Constant.EnumGameModelType.StandardModeBattle;
				break;
			}
			Constant.EnumGameModelType ty = Singleton<PvpSceneModel>.Ref().IsWatch ? Constant.EnumGameModelType.WatchBattle : (Singleton<PvpSceneModel>.Ref().IsTv ? Constant.EnumGameModelType.TvBattle : enumGameModelType);
			Singleton<PlayerController>.Ref().OnReq1605(ty);
		}

		public void InitBattleBg()
		{
			foreach (KeyValuePair<int, Cfg_BattleScene_JsonData> item in (Singleton<CfgMgr>.Ref().GetFile("Cfg_BattleScene_Json.json") as Cfg_BattleScene_JsonReader).DataInFile)
			{
				if (item.Value.isActive == 1)
				{
					_audioIDs = item.Value.audio_id;
					break;
				}
			}
			// REVIVAL: the board is the player's own choice (team screen), not the table's; the Christmas boss has its own
			BattleMaps.Spawn(BattleMaps.For(Singleton<PvpSceneModel>.Ref().GetOtherTeam()?.TeamId), sceneObjRoot.transform);
		}

		public void InitMusic()
		{
			if (randomMusics != null)
			{
				randomMusics.Clear();
			}
			else
			{
				randomMusics = new List<string>();
			}
			if (randomMusicsRm != null)
			{
				randomMusicsRm.Clear();
			}
			else
			{
				randomMusicsRm = new List<string>();
			}
			foreach (string audioID in _audioIDs)
			{
				randomMusics.Add(audioID);
			}
		}

		public void PlayBgMusic()
		{
			if (!(mInstance == null) && (randomMusics.Count != 0 || randomMusicsRm.Count != 0) && mCurState != SceneState.EndFight)
			{
				FmodComponent.Instance.PlayBGMByKey(GetBgMusic(), delegate
				{
					PlayBgMusic();
				});
			}
		}

		public string GetBgMusic()
		{
			if (randomMusics.Count == 0)
			{
				randomMusics.AddRange(randomMusicsRm);
			}
			int index = Random.Range(0, randomMusics.Count);
			string text = randomMusics[index];
			randomMusics.RemoveAt(index);
			randomMusicsRm.Add(text);
			return text;
		}

		private void Update()
		{
			while (SceneUpdateCallback[(int)mCurState]())
			{
			}
		}

		private bool OnLoadingRes()
		{
			return false;
		}

		private bool OnPostMsg()
		{
			return Singleton<FightController>.Ref().PopMsg();
		}

		private bool OnFightShow()
		{
			if (Singleton<FightController>.Ref().ShowFight())
			{
				return false;
			}
			mCurState = SceneState.PostMsg;
			return true;
		}

		private bool OnCardShow()
		{
			return false;
		}

		private bool OnChooseCard()
		{
			return false;
		}

		private bool OnEndFight()
		{
			return false;
		}

		private bool OnPause()
		{
			return false;
		}

		private bool OnNone()
		{
			return false;
		}

		public void Clear()
		{
			stackState.Clear();
			mCurState = SceneState.None;
		}

		private void OnDestroy()
		{
			mInstance = null;
		}
	}
}
