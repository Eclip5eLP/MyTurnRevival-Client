// REVIVAL: the "Battle map" tab on the Cosmetics page: the battle maps as tiles, like the card backs, the chosen one
// highlighted. The choice (BattleMaps) applies from the next battle.
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using AudioMgr = global::Game.Manager.AudioMgr;
using ToggleButton = global::Tools.ToggleButton;
using UICardBackItem = global::Game.UI.Logic.UICardBackItem;
using UIPlaySound = global::Tools.UIPlaySound;

namespace Revival.Game.Battle
{
    public sealed class BattleMapPicker : MonoBehaviour
    {
        const string TabName = "RevivalBattleMapTab";
        const string MapsName = "RevivalBattleMaps";
        const string EmojiTab = "Toggle_1";

        // The card back frame art (163x285): its borders, the taller bottom one holding the name plate, and the plate's middle.
        const float FrameSide = 6f, FrameTop = 9f, FrameBottom = 49f, PlateMiddle = 26f;
        // the picture fills the frame's window, 16:9 like the previews
        const float PictureW = 268f, PictureH = PictureW * 9f / 16f, Gap = 14f;
        const float TileW = PictureW + 2f * FrameSide, TileH = PictureH + FrameTop + FrameBottom;
        const int PerRow = 3;

        GameObject _maps;
        Sprite _frame;
        readonly List<RenderTexture> _pictures = new List<RenderTexture>();
        readonly Dictionary<string, GameObject> _marks = new Dictionary<string, GameObject>();

        /// <summary>Called by MyCollectingLayer when it opens. The component lives and dies with the dialog.</summary>
        public static void Attach(GameObject screen)
        {
            if (screen.GetComponent<BattleMapPicker>() == null)
            {
                screen.AddComponent<BattleMapPicker>().AddTab();
            }
        }

        void OnDestroy()
        {
            Clear();
        }

        // A fourth tab in the dialog's own toggle group (Card backs, Emotes, Monuments), a copy of the last one. The dialog
        // knows nothing about it, so picking it hides the dialog's lists and picking another tab brings the right one back.
        void AddTab()
        {
            Transform panel = transform.Find("Panel/Background");
            Transform tabs = panel != null ? panel.Find("ToggleGroup") : null;
            Transform list = panel != null ? panel.Find("List") : null;
            if (tabs == null || list == null || tabs.childCount == 0)
            {
                Debug.LogWarning("[BattleMapPicker] no tabs on " + name);
                return;
            }
            if (tabs.Find(TabName) != null)
            {
                return;
            }
            ToggleButton[] others = tabs.GetComponentsInChildren<ToggleButton>(true);
            if (others.Length == 0)
            {
                Debug.LogWarning("[BattleMapPicker] the tabs of " + name + " changed");
                return;
            }

            var last = (RectTransform)tabs.GetChild(tabs.childCount - 1);
            GameObject copy = UnityEngine.Object.Instantiate(last.gameObject, tabs, false);
            copy.name = TabName;
            // the column does not arrange new children itself
            ((RectTransform)copy.transform).anchoredPosition = last.anchoredPosition - new Vector2(0f, last.rect.height);
            Remove(copy.transform, "RedPoint");
            Text label = copy.GetComponentsInChildren<Text>(true).FirstOrDefault();
            if (label != null)
            {
                Strip(label.gameObject);   // the translator would put the copied tab's word back
                label.text = "Battle map";
            }
            var tab = copy.GetComponent<ToggleButton>();
            tab.onValueChanged = new ToggleButton.ToggleEvent();   // drops the dialog's handler copied with the tab
            tab.isOn = false;
            tab.onValueChanged.AddListener(on =>
            {
                if (on)
                {
                    PlayClick();
                    Show(list);
                }
            });
            foreach (ToggleButton other in others)
            {
                bool emoji = other.name == EmojiTab;
                other.onValueChanged.AddListener(on =>
                {
                    if (on)
                    {
                        Hide(list, emoji);
                    }
                });
            }
        }

        static void SetActive(Transform list, string child, bool active)
        {
            Transform t = list.Find(child);
            if (t != null)
            {
                t.gameObject.SetActive(active);
            }
        }

        void Show(Transform list)
        {
            if (_maps != null)
            {
                return;
            }
            // a card back tile of this dialog is the model for ours: same frame, highlight and name
            UICardBackItem model = list.GetComponentsInChildren<UICardBackItem>(true).FirstOrDefault();
            if (model == null)
            {
                Debug.LogWarning("[BattleMapPicker] no card back tile to copy");
                return;
            }
            SetActive(list, "Vertical Scroll View", false);
            SetActive(list, "EmojiPanel", false);

            var maps = new GameObject(MapsName, typeof(RectTransform));
            maps.layer = list.gameObject.layer;
            var rt = (RectTransform)maps.transform;
            rt.SetParent(list, false);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            _maps = maps;

            // built while inactive: the copied game scripts must not wake up before they are removed
            maps.SetActive(false);
            for (int i = 0; i < BattleMaps.All.Length; i++)
            {
                Tile(rt, model.gameObject, BattleMaps.All[i], i);
            }
            maps.SetActive(true);
            Mark();
        }

        void Hide(Transform list, bool emoji)
        {
            if (_maps == null)
            {
                return;
            }
            Clear();
            SetActive(list, "Vertical Scroll View", !emoji);
            SetActive(list, "EmojiPanel", emoji);
        }

        void Tile(RectTransform maps, GameObject model, BattleMap map, int index)
        {
            GameObject tile = UnityEngine.Object.Instantiate(model, maps, false);
            tile.name = map.Id;
            tile.SetActive(true);
            Strip(tile);
            foreach (string extra in new[] { "Icon", "Disabled", "Locked", "ActivateTips", "NewRoot" })
            {
                Remove(tile.transform, extra);
            }

            var rt = (RectTransform)tile.transform;
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(20f + index % PerRow * (TileW + Gap), -16f - index / PerRow * (TileH + Gap));
            rt.sizeDelta = new Vector2(TileW, TileH);

            var highlight = tile.transform.Find("Highlight") as RectTransform;
            if (highlight != null)
            {
                highlight.sizeDelta = new Vector2(TileW + 24f, TileH + 24f);
                _marks[map.Id] = highlight.gameObject;
            }

            // the frame art is portrait: stretched whole, its borders would distort, so it is sliced
            Image back = tile.GetComponent<Image>();
            if (_frame == null && back.sprite != null)
            {
                Sprite art = back.sprite;
                _frame = Sprite.Create(art.texture, art.textureRect, new Vector2(0.5f, 0.5f), art.pixelsPerUnit, 0,
                    SpriteMeshType.FullRect, new Vector4(FrameSide, FrameBottom, FrameSide, FrameTop));
            }
            back.sprite = _frame;
            back.type = Image.Type.Sliced;

            Text title = tile.GetComponentsInChildren<Text>(true).FirstOrDefault();
            if (title != null)
            {
                RectTransform nt = title.rectTransform;
                nt.anchorMin = nt.anchorMax = new Vector2(0.5f, 0f);
                nt.pivot = new Vector2(0.5f, 0.5f);
                nt.anchoredPosition = new Vector2(0f, PlateMiddle);
                nt.sizeDelta = new Vector2(2f * PictureW, nt.sizeDelta.y);   // drawn at half scale
                title.alignment = TextAnchor.MiddleCenter;
                title.text = map.Title;
            }

            var frame = new GameObject("Picture", typeof(RectTransform));
            frame.layer = tile.layer;
            var pt = (RectTransform)frame.transform;
            pt.SetParent(rt, false);
            pt.SetAsFirstSibling();   // under the highlight
            pt.anchorMin = pt.anchorMax = pt.pivot = new Vector2(0.5f, 1f);
            pt.anchoredPosition = new Vector2(0f, -FrameTop);
            pt.sizeDelta = new Vector2(PictureW, PictureH);
            var picture = frame.AddComponent<RawImage>();
            picture.color = Color.black;
            picture.raycastTarget = false;
            try
            {
                GameObject board = BattleMaps.Spawn(map, null);
                if (board != null)
                {
                    RenderTexture shot = BattleMapPreview.Render(board, 640, 360);
                    _pictures.Add(shot);
                    picture.texture = shot;
                    picture.color = Color.white;
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning("[BattleMapPicker] preview " + map.Id + ": " + e.Message);
            }

            string id = map.Id;
            Button button = tile.AddComponent<Button>();
            button.targetGraphic = tile.GetComponent<Image>();
            button.onClick.AddListener(() =>
            {
                PlayClick();
                BattleMaps.Select(id);
                Mark();
            });
        }

        static void PlayClick()
        {
            AudioMgr.PlayEffect(UIPlaySound.CommonSoundType.Btn001.ToString(), null, false, true);
        }

        void Mark()
        {
            string chosen = BattleMaps.Selected.Id;
            foreach (KeyValuePair<string, GameObject> m in _marks)
            {
                m.Value.SetActive(m.Key == chosen);
            }
        }

        void Clear()
        {
            if (_maps != null)
            {
                _maps.SetActive(false);
                UnityEngine.Object.Destroy(_maps);
                _maps = null;
            }
            _marks.Clear();
            foreach (RenderTexture picture in _pictures)
            {
                picture.Release();
                UnityEngine.Object.Destroy(picture);
            }
            _pictures.Clear();
            if (_frame != null)
            {
                UnityEngine.Object.Destroy(_frame);
                _frame = null;
            }
        }

        // Removes a copied object's scripts, keeping what draws it. Last added first: later ones may require earlier ones.
        static void Strip(GameObject go)
        {
            MonoBehaviour[] scripts = go.GetComponents<MonoBehaviour>();
            for (int i = scripts.Length - 1; i >= 0; i--)
            {
                if (!(scripts[i] is Graphic))
                {
                    UnityEngine.Object.DestroyImmediate(scripts[i]);
                }
            }
        }

        static void Remove(Transform parent, string child)
        {
            Transform t = parent.Find(child);
            if (t != null)
            {
                UnityEngine.Object.DestroyImmediate(t.gameObject);
            }
        }
    }
}
