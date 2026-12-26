// Ported from the 2.1 arm64 build (Game.Controller.HeroPos). All methods ported. Revival: none needed.
using System.Collections.Generic;
using System.Linq;
using Game.Config;
using Game.Manager;
using Game.Model;
using Game.Model.PVP;
using Game.UI.Logic;
using Tools;
using UnityEngine;

namespace Game.Controller
{
	public class HeroPos : MonoBehaviour
	{
		public BoxCollider2D heroCollider;

		public Transform heroMainTransform;

		public GameObject container;

		public GameActor Actor;

		public RecycleAsset DeadFxObj;

		public GameObject shadowRoot;

		public Transform MarkPointTarget;

		public HeroBar heroBar;

		public Role bindRole;

		public Transform HeadBip;

		public Transform MiddleBip;

		public Transform Target;

		public GameObject ReadyFx1;

		public GameObject ReadyFx2;

		public GameObject ReadySuperSkillFx;

		public bool IsEnemy;

		private Renderer[] heroRendereres;

		private Transform m_HeroTarget;

		private Transform m_HeroTargetEnd;

		public void Awake()
		{
			UpdateShadow();
			Transform headTarget = GetHeadTarget();
			if (headTarget == null)
			{
				return;
			}
			m_HeroTarget = headTarget.Find("UI_Battle_TargetIndicator");
			m_HeroTargetEnd = headTarget.Find("UI_Battle_TargetIndicator_End");
		}

		public void RefreshDebugModelSetting()
		{
			bool isShowPlayer = Singleton<DebugModel>.Ref().IsShowPlayer;
			if (Actor != null)
			{
				Actor.gameObject.SetActive(isShowPlayer);
			}
		}

		public void ShowReadyFx1(bool isShow)
		{
			if (ReadyFx1 != null && Singleton<PvpSceneModel>.Ref().CheckTurnMe())
			{
				ReadyFx1.gameObject.SetActive(isShow);
			}
		}

		public void ShowReadyFx2(bool isShow)
		{
			if (ReadyFx2 != null && Singleton<PvpSceneModel>.Ref().CheckTurnMe())
			{
				ReadyFx2.gameObject.SetActive(isShow);
			}
		}

		public void ShowReadySuperSkilFx(bool isShow)
		{
			if (ReadySuperSkillFx != null)
			{
				ReadySuperSkillFx.gameObject.SetActive(isShow);
			}
		}

		public void HideAllFx()
		{
			if (ReadyFx1 != null && ReadyFx1.gameObject.activeSelf)
			{
				ReadyFx1.gameObject.SetActive(false);
			}
			if (ReadyFx2 != null && ReadyFx2.gameObject.activeSelf)
			{
				ReadyFx2.gameObject.SetActive(false);
			}
			if (ReadySuperSkillFx != null && ReadySuperSkillFx.gameObject.activeSelf)
			{
				ReadySuperSkillFx.gameObject.SetActive(false);
			}
		}

		public void ShowRoleSuperSkillReadyFx()
		{
		}

		public void HideRoleSuperSkillReadyFx()
		{
		}

		public void RefreshRoleStatus(RoleStatus state, bool isReconnect = false)
		{
			if (bindRole == null)
			{
				return;
			}
			if (state != RoleStatus.Alive)
			{
				if (DeadFxObj == null)
				{
					string tombstonePath = Singleton<PvpSceneModel>.Ref().GetTombstoneAssetPath(!IsEnemy);
					DeadFxObj = AssetBundleManager.Instance.LoadPrefab<RecycleAsset>(tombstonePath);
					if (DeadFxObj != null)
					{
						DeadFxObj.transform.SetParent(container.transform);
						DeadFxObj.transform.position = container.transform.position;
						DeadFxObj.transform.localRotation = Quaternion.identity;
						Vector3 one = Vector3.one;
						DeadFxObj.transform.localScale = new Vector3(IsEnemy ? (-1f) : one.x, one.y, one.z);
					}
					if (heroRendereres != null)
					{
						for (int i = 0; i < heroRendereres.Length; i++)
						{
							heroRendereres[i].enabled = false;
						}
					}
				}
				if (!isReconnect)
				{
					Singleton<PvpNCardController>.Ref().PlayCard();
				}
			}
			else
			{
				DoRecycleDeadFxObj();
				if (heroRendereres != null)
				{
					for (int j = 0; j < heroRendereres.Length; j++)
					{
						heroRendereres[j].enabled = true;
					}
				}
			}
			if (heroBar != null)
			{
				heroBar.ChangeRoleBarState(state == RoleStatus.Die);
			}
		}

		private void DoRecycleDeadFxObj()
		{
			if (DeadFxObj != null)
			{
				DeadFxObj.DoRecycle();
				DeadFxObj = null;
			}
		}

		public void PlayHeroTargetEnd()
		{
			m_HeroTargetEnd.gameObject.SetActive(true);
		}

		public void SetHeroTargetEffectForSuperSkill(bool isShow)
		{
			// the original passes isIn = false, isSuperSKill = false and leaves the (unused) scale register as is
			SetHeroTargetEffect(isShow, false, 1f, false);
		}

		public void SetHeroTargetEffect(bool isShow, bool isIn = false, float scale = 1f, bool isSuperSKill = false)
		{
			m_HeroTarget.gameObject.SetActive(isShow);
			GameObject targetObj = m_HeroTarget.gameObject;
			if (isShow)
			{
				targetObj.layer = LayerMask.NameToLayer("SelectTarget");
				int childCount = m_HeroTarget.childCount;
				for (int i = 0; i < childCount; i++)
				{
					m_HeroTarget.GetChild(i).gameObject.layer = LayerMask.NameToLayer("SelectTarget");
				}
			}
			else
			{
				targetObj.layer = LayerMask.NameToLayer("Default");
				int childCount2 = m_HeroTarget.childCount;
				for (int j = 0; j < childCount2; j++)
				{
					m_HeroTarget.GetChild(j).gameObject.layer = LayerMask.NameToLayer("Default");
				}
			}
		}

		public void UpdateShadow()
		{
			if (shadowRoot != null)
			{
				shadowRoot.SetActive(container.activeSelf && container.transform.childCount != 0);
			}
			if (!shadowRoot.activeSelf)
			{
				return;
			}
			shadowRoot.transform.localPosition = container.transform.localPosition;
			if (MiddleBip != null)
			{
				Vector3 middle = MiddleBip.localPosition;
				float z = middle.z + (middle.y - middle.z * 0.2679492f + 4.5f) / 1.0717968f * 0.2679492f;
				// PORT?: as the original, Set() works on the copy returned by the localPosition getter, so it has no effect
				shadowRoot.transform.localPosition.Set(middle.x + 0.01f, middle.y + 0.01f, z + 0.01f);
			}
		}

		public void LoadRoleFrameSprite()
		{
			if (Actor == null || bindRole == null)
			{
				return;
			}
			string characterPath = bindRole.CharacterPath;
			string prefix = characterPath.Substring(0, characterPath.Length - "Bip.prefab".Length);
			for (int i = 0; i < 4; i++)
			{
				string spriteName = string.Format("{0}{1}.png", prefix, (GameActor.ActorAction)i);
				ActorActionFrame frame = Actor.ActorFrame[i];
				frame.ActionSprite = AssetBundleManager.Instance.LoadAsset<Sprite>(spriteName);
				string posAssetName = string.Format("{0}Bip_Asset.asset", prefix);
				GameActorFramePosObject framePosObject = AssetBundleManager.Instance.LoadAsset<GameActorFramePosObject>(posAssetName);
				if (framePosObject != null)
				{
					if (i < framePosObject.ActorPosActionFrames.Count)
					{
						Actor.ActorFrame[i].HeadBipPos = framePosObject.ActorPosActionFrames[i].HeadBipPos;
						Actor.ActorFrame[i].MiddleBipPos = framePosObject.ActorPosActionFrames[i].MiddleBipPos;
						Actor.ActorFrame[i].TargetPos = framePosObject.ActorPosActionFrames[i].TargetPos;
					}
				}
				else
				{
					Debug.LogWarningFormat("{0} not found", posAssetName);
				}
			}
			if (bindRole.Cfg.specialState.Count >= 1)
			{
				List<ActorActionFrame> frames = Actor.ActorFrame.ToList();
				for (int j = 0; j < bindRole.Cfg.specialState.Count; j++)
				{
					for (int k = 0; k < 4; k++)
					{
						string specialSpriteName = string.Format("{0}T{1}_{2}.png", prefix, j + 1, (GameActor.ActorAction)k);
						ActorActionFrame specialFrame = new ActorActionFrame();
						specialFrame.ActionSprite = AssetBundleManager.Instance.LoadAsset<Sprite>(specialSpriteName);
						frames.Add(specialFrame);
					}
				}
				Actor.ActorFrame = frames.ToArray();
			}
			Actor.SetAction(GameActor.ActorAction.Idle);
		}

		// REVIVAL: the boss of a boss battle (an event battle against a single hero) is drawn larger
		private float BossSize(Role role)
		{
			PvpSceneModel model = Singleton<PvpSceneModel>.Ref();
			if (!IsEnemy || model.battleType != BattleType.Activity_Battle || model.teamList == null)
			{
				return 1f;
			}
			Team team = System.Array.Find(model.teamList, t => t != null && t.TeamId == role.TeamId);
			if (team == null || team.Roles.Length != 1)
			{
				return 1f;
			}
			switch (role.Cfg.hero_id)   // the tall ones: their heads stay on the screen
			{
			case 110038: return 1.22f;   // Warlord
			case 110033: return 1.28f;   // Iron Lion
			case 110041: return 1.42f;   // Soul Reaper
			case 110048: return 1.22f;   // Fallen Wings
			case 110005: return 1.18f;   // Forestwarden (the Christmas tree on it is taller still)
			default: return 1.5f;
			}
		}

		public bool LoadRole(Role role, bool isEnemy)
		{
			if (role == null)
			{
				return false;
			}
			bindRole = role;
			IsEnemy = isEnemy;
			role.heroPos = this;
			GameObject actorObj = UITools.LoadPrefab(LoadConfigMgr.GetResourceCode("Char_Common_BattleUnit_Actor_Prefab"), null, true);
			if (actorObj == null)
			{
				Debug.LogWarning(string.Format("load character failed: path: {0}", role.CharacterPath));
				return false;
			}
			Actor = actorObj.GetComponent<GameActor>();
			if (Actor == null)
			{
				Debug.LogWarning(string.Format("load character failed: path: {0} do not have GameActor Component", role.CharacterPath));
				return false;
			}
			if (container != null)
			{
				Actor.transform.SetParent(container.transform);
			}
			else
			{
				Actor.transform.SetParent((heroMainTransform != null) ? heroMainTransform.transform : base.transform);
			}
			heroRendereres = Actor.GetComponentsInChildren<Renderer>();
			Actor.transform.localPosition = Vector3.zero;
			Actor.transform.localRotation = Quaternion.identity;
			Vector3 one = Vector3.one;
			one *= BossSize(role);   // REVIVAL: boss battles
			Actor.transform.localScale = new Vector3(IsEnemy ? (-one.x) : one.x, one.y, one.z);
			MarkPointTarget = Actor.transform;
			HeadBip = Actor.HeadBipObj.transform;
			MiddleBip = Actor.MiddleBipObj.transform;
			Actor.bindRole = bindRole;
			if (MiddleBip != null)
			{
				MiddleBip.localScale = Vector3.one;
			}
			if (HeadBip != null)
			{
				HeadBip.localScale = Vector3.one;
			}
			heroBar = Singleton<PvpSceneModel>.Ref().CreateHeroBar(container.transform, role);
			UpdateShadow();
			LoadRoleFrameSprite();
			RefreshDebugModelSetting();
			RefreshRoleBar(role);
			return true;
		}

		public void ReLoadRole(Role role, bool isEnemy, bool isInBattleScene)
		{
			if (isInBattleScene)
			{
				GameObjectExpand.Destroy(Actor.gameObject, 0f);
				GameObjectExpand.Destroy(heroBar.gameObject, 0f);
				DoRecycleDeadFxObj();
				LoadRole(role, isEnemy);
			}
			RefreshRoleBar(role);
			RefreshRoleStatus(role.Status, true);
		}

		public void RefreshRoleBar(Role role)
		{
			Cfg_SkillState_JsonData value = null;
			Cfg_SkillState_JsonReader reader = Singleton<CfgMgr>.Ref().GetFile("Cfg_SkillState_Json.json") as Cfg_SkillState_JsonReader;
			value = null;
			foreach (State buff in role.Buffs)
			{
				reader.DataInFile.TryGetValue(buff.StateCfgId, out value);
				if (value.hide == 1 || value.hidestatusbar == 1)
				{
					continue;
				}
				string buffValue = string.Empty;
				if (!string.IsNullOrEmpty(value.state_value) && buff.Seqtypes != null && buff.Seqtypes.Count >= 1 && buff.Seqvalues != null && buff.Seqvalues.Length != 0)
				{
					buffValue = string.Format(value.state_value, (int)buff.Seqvalues[buff.Seqvalues.Length - 1]);
				}
				heroBar.heroPanelBuff.AddBuff(buff.StateCfgId, buff.NowStack, (int)buff.NowDuration, buffValue);
			}
		}

		public Transform GetMiddleBip()
		{
			// plain C# null coalescing (not UnityEngine.Object ==), as the original
			return MiddleBip ?? MarkPointTarget;
		}

		public Transform GetLogicPositon()
		{
			return MarkPointTarget;
		}

		public Transform GetHeadBip()
		{
			return HeadBip ?? MarkPointTarget;
		}

		public Transform GetHeadTarget()
		{
			return Target ?? MarkPointTarget;
		}

		public void BindFx(GameObject fxObj, bool IsBindTransform = false)
		{
			BindInfo bindInfo = fxObj.GetComponent<BindInfo>();
			Transform bindTransform = ((!(bindInfo == null)) ? bindInfo.GetRoleBindPosition(bindRole) : MiddleBip);
			if (IsBindTransform)
			{
				fxObj.transform.SetParent(bindTransform);
			}
			else if (IsEnemy)
			{
				fxObj.transform.localScale = new Vector3(-1f, 1f, 1f);
			}
			else
			{
				fxObj.transform.localScale = Vector3.one;
			}
			if (bindInfo == null)
			{
				fxObj.transform.position = MiddleBip.position;
				return;
			}
			Vector3 position = bindTransform.position;
			float z = container.transform.position.z + bindInfo.GetZOffset();
			fxObj.transform.position = new Vector3(position.x, position.y, z);
		}
	}
}
