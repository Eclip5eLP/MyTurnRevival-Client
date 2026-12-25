// Ported from the 2.1 arm64 build (Game.Controller.SkillEffectPerformStep incl. <>c__DisplayClass10_0 /
// <>c__DisplayClass11_0, written as the lambdas they were compiled from). All methods ported, incl. the .ctor field
// initializers; the AddAttribInfo switch read from the .so jump table, the 0.1 s hit audio/voice stagger from the .so.
// Revival: a step ends on the latest HP and Shield (DoPlay).
using System;
using System.Collections.Generic;
using Game.Config;
using Game.Logic.Fight;
using Game.Manager;
using Game.Model;
using Game.Model.PVP;
using Tools;

namespace Game.Controller
{
	public class SkillEffectPerformStep
	{
		public float passTime;

		public float totalTime = 0.25f;

		public int EffectCfgId = -1;

		public bool IsSingleEffectPerform = true;

		public Cfg_SkillEffect_JsonData CfgData;

		public int StepIndex = -1;

		public Role Attacker;

		public List<DefenderAttribuData> RoleDataList = new List<DefenderAttribuData>();

		public List<TeamAttribuData> TeamDataList = new List<TeamAttribuData>();

		private List<FrameEventInfo> EventList;

		private DefenderAttribuData GetOrNewRoleData(AttribEventInfo eventInfo)
		{
			DefenderAttribuData defenderAttribuData = RoleDataList.Find((DefenderAttribuData roleData) => roleData.Defeneder.CellId == eventInfo.defender.CellId);
			if (defenderAttribuData == null)
			{
				defenderAttribuData = new DefenderAttribuData();
				defenderAttribuData.Defeneder = eventInfo.defender;
				defenderAttribuData.installerCell = eventInfo.installerCellID;
				RoleDataList.Add(defenderAttribuData);
			}
			return defenderAttribuData;
		}

		public void AddAttribInfo(AttribEventInfo eventInfo)
		{
			if (eventInfo == null)
			{
				return;
			}
			switch (eventInfo.attribEvent)
			{
			case FrameEvent.HP:
			{
				if (eventInfo.defender == null)
				{
					break;
				}
				DefenderAttribuData roleData = GetOrNewRoleData(eventInfo);
				HpData hpData = roleData.GetOrNewHpData(eventInfo.hurtState);
				roleData.hasHpEvent = true;
				hpData.hasHpValue = true;
				hpData.hurtState = eventInfo.hurtState;
				hpData.HpValue = eventInfo.effectValue;
				roleData.HpValue = eventInfo.effectValue;
				hpData.HpShowValue += eventInfo.ShowValue;
				break;
			}
			case FrameEvent.MP:
			{
				Team team = Singleton<PvpSceneModel>.Ref().teamList[eventInfo.DefendTeamIndex];
				// PORT: faithful to the original, which compares the TeamId string with the Team object (string.Equals(object)),
				// so it never finds an entry and adds a new TeamAttribuData for every MP event.
				TeamAttribuData teamData = TeamDataList.Find((TeamAttribuData data) => data.team.TeamId.Equals(team));
				if (teamData == null)
				{
					teamData = new TeamAttribuData();
					teamData.team = team;
					TeamDataList.Add(teamData);
				}
				teamData.ManaValue = eventInfo.effectValue;
				teamData.ManaShowValue += eventInfo.ShowValue;
				break;
			}
			case FrameEvent.Rage:
			{
				if (eventInfo.defender == null)
				{
					break;
				}
				DefenderAttribuData roleData = GetOrNewRoleData(eventInfo);
				roleData.hasRageEvent = true;
				roleData.RageValue = eventInfo.effectValue;
				roleData.RageShowValue += eventInfo.ShowValue;
				break;
			}
			case FrameEvent.Shield:
			{
				if (eventInfo.defender == null)
				{
					break;
				}
				DefenderAttribuData roleData = GetOrNewRoleData(eventInfo);
				roleData.hasShieldEvent = true;
				HpData hpData = roleData.GetOrNewHpData(eventInfo.hurtState);
				hpData.hasShieldValue = true;
				hpData.ShieldValue = eventInfo.effectValue;
				roleData.ShieldValue = eventInfo.effectValue;
				hpData.ShieldShowValue += eventInfo.ShowValue;
				break;
			}
			case FrameEvent.FxEffect:
			{
				if (eventInfo.defender == null)
				{
					break;
				}
				GetOrNewRoleData(eventInfo).IsFxCell = true;
				break;
			}
			}
		}

		public void SetEventList(List<FrameEventInfo> eventList)
		{
			EventList = eventList;
		}

		public void DoPlay(FightSkillPerformPlayer controller)
		{
			float voiceDelay = 0f;
			float audioDelay = 0f;
			for (int i = 0; i < RoleDataList.Count; i++)
			{
				DefenderAttribuData roleData = RoleDataList[i];
				if (roleData == null || roleData.Defeneder == null)
				{
					continue;
				}
				for (int j = 0; j < roleData.hpDataList.Count; j++)
				{
					HpData hpData = roleData.hpDataList[j];
					if (hpData.hasHpValue)
					{
						roleData.Defeneder.ChangeHp = (roleData.Defeneder.CurHp == hpData.HpValue) ? 0 : hpData.HpShowValue;
						roleData.Defeneder.CurHp = hpData.HpValue;
					}
					if (hpData.hasShieldValue)
					{
						roleData.Defeneder.Shield = hpData.ShieldValue;
						roleData.Defeneder.ChangeShield = hpData.ShieldShowValue;
					}
					// REVIVAL: hits are grouped by what they did (HP lost, HP gained, nothing: blocked or absorbed), each with its own last
					// value. Shown in the order of their first hit, the older value of a later group stayed: a hero killed after an
					// earlier blocked hit of the same card kept standing with the HP from back then (live report 2026-12-25).
					if (j == roleData.hpDataList.Count - 1)
					{
						if (roleData.hasHpEvent)
						{
							roleData.Defeneder.CurHp = roleData.HpValue;
						}
						if (roleData.hasShieldEvent)
						{
							roleData.Defeneder.Shield = roleData.ShieldValue;
						}
					}
					UITools.DispatchMessage("RoleEvent.UpdateHp", roleData.Defeneder, roleData.IsCrit, hpData.hurtState, hpData.hasShieldValue ? FrameEvent.Shield : FrameEvent.HP, IsSingleEffectPerform);
					if (hpData.hurtState.Contains("F"))
					{
						AssetBundleManager.Instance.LoadPrefab<SelfRecycle>(LoadConfigMgr.GetResourceCode("Char_Common_BattleUnit_ShakenInstance_Prefab"));
					}
				}
				if (CfgData != null)
				{
					int skinID = controller.GetAttackerSkinID(controller.Attacker, controller.SkillUID, roleData.installerCell);
					int specialStateFlag = controller.GetAttackerRoleSpecialStateFlag(controller.Attacker, roleData.installerCell);
					// PORT: hitFx and hitAudio are List<string>; the original compares them with "" through object.Equals, which is
					// never true, so these two checks always pass. Kept as is.
					if (!CfgData.hitFx.Equals("") && Singleton<DebugModel>.Ref().IsShowFx)
					{
						SelfRecycle hitFx = AssetBundleManager.Instance.LoadPrefab<SelfRecycle>(CfgData.GetHitFx(skinID, specialStateFlag));
						if (hitFx != null)
						{
							roleData.Defeneder.heroPos.BindFx(hitFx.gameObject);
						}
					}
					if (!CfgData.hitAudio.Equals(""))
					{
						AudioMgr.PlayEffectPathDelay(CfgData.GetHitAudio(skinID), audioDelay);
						audioDelay += 0.1f;
					}
					if (!CfgData.colorAnim.Equals("") && roleData.Defeneder.heroPos.Actor.colorAnimationAtlas.HasAnimation(CfgData.colorAnim))
					{
						roleData.Defeneder.heroPos.Actor.colorAnimationAtlas.PlayAnimation(CfgData.colorAnim, true);
					}
					if (!CfgData.hitAnim.Equals(""))
					{
						roleData.Defeneder.heroPos.Actor.PlayAction(GameActor.ActorAction.Hit, true);
						Singleton<HeroVoiceTipsController>.Ref().DoHeroHurtVoice(roleData.Defeneder.CellId, voiceDelay);
						voiceDelay += 0.1f;
					}
				}
				if (roleData.hasRageEvent)
				{
					roleData.Defeneder.Anger = roleData.RageValue;
					roleData.Defeneder.ChangeAnger = roleData.RageShowValue;
					UITools.DispatchMessage("RoleEvent.UpdateAnger", roleData.Defeneder, (roleData.RageValue > 0) ? BattleModel.EValue.ADD_RAGE : BattleModel.EValue.SUB_RAGE);
				}
			}
			for (int k = 0; k < TeamDataList.Count; k++)
			{
				TeamAttribuData teamData = TeamDataList[k];
				if (teamData != null)
				{
					teamData.team.Mananow = teamData.ManaValue;
					teamData.team.ClientMananow = teamData.team.Mananow;
					UITools.DispatchMessage("RoleEvent.UpdateMp", Array.Empty<object>());
				}
			}
			if (EventList != null)
			{
				for (int l = 0; l < EventList.Count; l++)
				{
					EventList[l].Play();
				}
			}
		}

		public bool Update()
		{
			passTime += UnityEngine.Time.deltaTime;
			return passTime >= totalTime;
		}

		public bool IsFinishPlay()
		{
			return passTime >= totalTime;
		}
	}
}
