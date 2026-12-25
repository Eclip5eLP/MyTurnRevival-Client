// REVIVAL: a tap on a player's name or picture opens their profile, in the views where the original showed a player without any way there
// (battle log, shared battles, the replay window, Circle replies, card exchange records; from Lua: guild members, applications, a guild's
// leader, the boss ranking). The leaderboards, comments and Circle posts keep the original's player card (request 1901).
// Not during battles, and not for computer opponents (their ids are small: 1079) or the official Circle accounts.
using Game;
using Game.Config;
using Game.Controller;
using Game.Manager;
using Game.UI.Logic;
using Game.UI.UIMgr;
using Tools;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Revival.Game
{
    /// <summary>
    /// An invisible area that lies over a name or picture: the last child of its row, as the rows have wide buttons of their own (replay, reply,
    /// pick a side) drawn above the names. No Button: drags still reach the list.
    /// </summary>
    public class ProfileTapTarget : MonoBehaviour, IPointerClickHandler
    {
        public int UserId;
        public RectTransform Target;
        Image _hit;

        public void OnPointerClick(PointerEventData data)
        {
            if (!data.dragging) ProfileTap.Open(UserId);
        }

        /// <summary>The names come from a pool and get their width later: follow the label, and take no taps once it is gone.</summary>
        void LateUpdate()
        {
            if (_hit == null) _hit = GetComponent<Image>();
            bool there = UserId > 0 && Target != null && Target.gameObject.activeInHierarchy && Target.IsChildOf(transform.parent);
            if (_hit.raycastTarget != there) _hit.raycastTarget = there;
            if (!there) return;
            RectTransform rt = (RectTransform)transform;
            Vector3 mine = transform.parent.lossyScale, its = Target.lossyScale;
            if (mine.x == 0f || mine.y == 0f) return;
            Vector2 size = new Vector2(Target.rect.width * its.x / mine.x + 16f, Target.rect.height * its.y / mine.y + 10f);   // a finger's room
            Vector3 centre = Target.TransformPoint(Target.rect.center);
            if (rt.sizeDelta != size) rt.sizeDelta = size;
            if (rt.position != centre) rt.position = centre;
        }
    }

    public static class ProfileTap
    {
        /// <summary>Real players' ids start here (as the original's PlayerNameFactory has it).</summary>
        const int FirstId = 10000;

        static int _pending;

        public static bool CanOpen(int userId) => userId >= FirstId && !Cfg_OfficialCircle_JsonReader.IsOfficial(userId);

        public static void Open(int userId)
        {
            if (!CanOpen(userId) || GameSceneManager.Instance.CurSceneType() != SceneType.HomeScene) return;
            _pending = userId;
            AudioMgr.PlayEffect(UIPlaySound.CommonSoundType.Btn001.ToString(), null, false, true);
            Singleton<PlayerController>.Ref().ShowProfile(userId);
        }

        /// <summary>
        /// The profile asked for by a tap has arrived (PlayerController.OnRsp1608) while another profile is open: that one closes, with the
        /// replay window over it, and the new one opens on its first page. A refresh of the open profile is none of our business.
        /// </summary>
        public static bool Replaces(int userId)
        {
            bool ours = _pending != 0 && _pending == userId;
            _pending = 0;
            if (!ours) return false;
            if (LayerManager.OnExitLayerName(new Intent(LayerType.WatchTvLayer)))
                LayerManager.CloseLayerJustName(new Intent(LayerType.WatchTvLayer), true);
            LayerManager.CloseLayerJustName(new Intent(LayerType.ProfileMainLayer), true);
            return true;
        }

        /// <summary>A name label; row = the list row or panel whose buttons lie over it.</summary>
        public static void Attach(PlayerNameBase label, int userId, Transform row)
        {
            PlayerName name = label != null ? label.PlayName : null;
            if (name != null && name.NickName != null) Attach(name.NickName.rectTransform, userId, row);
        }

        public static void Attach(RectTransform target, int userId, Transform row)
        {
            if (target == null || row == null) return;
            ProfileTapTarget area = null;
            foreach (Transform child in row)
            {
                ProfileTapTarget a = child.GetComponent<ProfileTapTarget>();
                if (a == null) continue;
                if (a.Target == target) { area = a; break; }
                if (area == null && (a.Target == null || !a.Target.IsChildOf(row))) area = a;   // its label went back to the pool
            }
            if (area == null)
            {
                if (!CanOpen(userId)) return;
                GameObject go = new GameObject("ProfileTap", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image), typeof(LayoutElement));
                go.layer = row.gameObject.layer;
                go.transform.SetParent(row, false);
                go.GetComponent<LayoutElement>().ignoreLayout = true;
                go.GetComponent<Image>().color = Color.clear;
                go.GetComponent<Image>().raycastTarget = false;
                go.GetComponent<CanvasRenderer>().cullTransparentMesh = true;
                area = go.AddComponent<ProfileTapTarget>();
            }
            area.Target = target;
            area.UserId = CanOpen(userId) ? userId : 0;
            area.transform.SetAsLastSibling();
        }
    }
}
