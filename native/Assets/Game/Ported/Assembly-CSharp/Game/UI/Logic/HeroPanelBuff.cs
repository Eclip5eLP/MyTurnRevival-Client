// Ported from the 2.1 arm64 build (Game.UI.Logic.HeroPanelBuff). All methods ported, incl. the ctor initializer
// (_buffs = new Dictionary). RefreshBuff/UpdateInvincible were inlined into AddBuff by IL2CPP; written as the calls.
using System.Collections.Generic;
using DG.Tweening;
using Game.Config;
using Game.Controller;
using Game.Manager;
using Tools;
using UnityEngine;
using UnityEngine.UI;

namespace Game.UI.Logic
{
	public class HeroPanelBuff : MonoBehaviour
	{
		public const string BuffPath = "UI_Battle_HeroBarBuff_Prefab";

		public const string TalentBuffPath = "UI_Battle_HeroBarTalentBuff_Prefab";

		public RectTransform PanelBuff;

		public RectTransform PanelSkillBuff;

		public RectTransform PanelEquipBuff;

		public Image ImgSkill;

		public Animator anim;

		public GameObject AnimTwine;

		public bool HaveEquipIcon;

		private HeroBarHp _heroBarHp;

		private Dictionary<int, Ux_Battle_HeroBarBuff> _buffs = new Dictionary<int, Ux_Battle_HeroBarBuff>();

		private float _panelSkillBuffWith;

		private void Destory()
		{
			_buffs.Clear();
		}

		public void Clear()
		{
			foreach (KeyValuePair<int, Ux_Battle_HeroBarBuff> buff in _buffs)
			{
				Object.Destroy(buff.Value.gameObject);
			}
			_buffs.Clear();
		}

		public void Reset()
		{
			ShowEquipBuff();
		}

		public void Init(HeroBarHp heroBarHp)
		{
			_heroBarHp = heroBarHp;
			_panelSkillBuffWith = PanelSkillBuff.sizeDelta.x;
		}

		public void AddBuff(int id, int num, int duration, string value)
		{
			if (PvpBuffController.CheckEquip(id))
			{
				AddEquip(id);
				return;
			}
			Ux_Battle_HeroBarBuff buffGo = null;
			if (_buffs.TryGetValue(id, out buffGo))
			{
				RefreshBuff(buffGo, num, duration, value);
				UpdateInvincible(id, num);
			}
			else
			{
				buffGo = CreateBuff(id, num, duration, value);
				_buffs.Add(id, buffGo);
				CheckTwine(id, true);
				CheckInvincible(id, num, true);
			}
		}

		public void RemoveBuff(int id)
		{
			if (PvpBuffController.CheckEquip(id))
			{
				RemoveEquip();
			}
			Ux_Battle_HeroBarBuff buffGo = null;
			if (_buffs.TryGetValue(id, out buffGo))
			{
				Object.Destroy(buffGo.gameObject);
				_buffs.Remove(id);
				CheckTwine(id, false);
				// PORT?: the num argument is not visible in the arm64 (UpdateInvincible ignores it); 0 assumed.
				CheckInvincible(id, 0, false);
			}
		}

		private void RefreshBuff(Ux_Battle_HeroBarBuff buffGo, int num, int duration, string value)
		{
			buffGo.RefreshBuff(num, duration, value);
		}

		private Ux_Battle_HeroBarBuff CreateBuff(int id, int num, int duration, string value)
		{
			Ux_Battle_HeroBarBuff buff = UITools.LoadPrefab(LoadConfigMgr.GetResourceCode("UI_Battle_HeroBarBuff_Prefab"), PanelSkillBuff, false).GetComponent<Ux_Battle_HeroBarBuff>();
			buff.CreateBuff(id, num, duration, value);
			return buff;
		}

		public void CreateTalentBuff(int roleID, int talentID)
		{
			UIBattleHeroTalentBarBuff talentBuff = UITools.LoadPrefab(LoadConfigMgr.GetResourceCode("UI_Battle_HeroBarTalentBuff_Prefab"), PanelSkillBuff, false).GetComponent<UIBattleHeroTalentBarBuff>();
			if (talentBuff != null)
			{
				talentBuff.Init(roleID, talentID);
			}
		}

		private void CheckTwine(int id, bool isShow)
		{
			if (id == 7)
			{
				AnimTwine.transform.localScale = Vector3.one * 0.8f;   // REVIVAL: it reached over the HP bar
				AnimTwine.SetActive(isShow);
			}
		}

		private void CheckInvincible(int id, int num, bool isShow)
		{
			if (id == 8)
			{
				_heroBarHp.UpdateInvincible(isShow, num);
			}
		}

		private void UpdateInvincible(int id, int num)
		{
			if (id == 8)
			{
				_heroBarHp.UpdateInvincibleNum(num);
			}
		}

		private void SetEquipIcon(int id)
		{
			Cfg_SkillState_JsonData data = null;
			Cfg_SkillState_JsonReader reader = (Cfg_SkillState_JsonReader)Singleton<CfgMgr>.Ref().GetFile("Cfg_SkillState_Json.json");
			if (reader.DataInFile.TryGetValue(id, out data))
			{
				ImgSkill.sprite = UITools.LoadObject<Sprite>(data.icon);
			}
		}

		private void AddEquip(int id)
		{
			HaveEquipIcon = true;
			PanelEquipBuff.localScale = Vector3.zero;
			PanelEquipBuff.gameObject.SetActive(true);
			SetEquipIcon(id);
			AddEquipAnim();
		}

		private void RemoveEquip()
		{
			HaveEquipIcon = false;
			RemoveEquipAnim();
			PanelSkillBuff.sizeDelta = new Vector2(_panelSkillBuffWith, PanelSkillBuff.sizeDelta.y);
		}

		private void AddEquipAnim(TweenCallback callback = null)
		{
			if (PanelEquipBuff.gameObject.activeSelf)
			{
				if (!anim.enabled)
				{
					anim.enabled = true;
				}
				anim.SetTrigger("show");
			}
		}

		private void RemoveEquipAnim(TweenCallback callback = null)
		{
			if (PanelEquipBuff.gameObject.activeSelf)
			{
				if (!anim.enabled)
				{
					anim.enabled = true;
				}
				anim.SetTrigger("hide");
			}
		}

		private void HideEquipBuff()
		{
			anim.enabled = false;
			PanelEquipBuff.localScale = Vector3.zero;
		}

		private void ShowEquipBuff()
		{
			PanelEquipBuff.localScale = Vector3.one;
		}
	}
}
