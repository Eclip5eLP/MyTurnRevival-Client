// REVIVAL: the "i" of the deck contents (hero page) shows a hero's generated cards, three at most in the original's window. Kylin has four
// (the Qi of Spirit Beast Qi): a fourth place at the end of the row, and the row a little smaller and further right, so that it fits the screen.
// Options of a "Choose" card (skill_type 7) count as generated cards, too (CardModel).
using Game.UI.Logic;
using UnityEngine;

namespace Revival.Game
{
    public static class ExtraCards
    {
        const float Shift = 85f, Small = 0.92f;

        public static UICardDetailCell[] Places(UICardDetailCell[] cells, int cards, GameObject panel)
        {
            int have = cells.Length;
            if (cards > have)
            {
                var more = new UICardDetailCell[cards];
                cells.CopyTo(more, 0);
                for (int i = have; i < cards; i++)
                {
                    more[i] = Object.Instantiate(cells[have - 1], cells[have - 1].transform.parent);
                    more[i].name = "UI_Common_CardCell_Extra";
                    more[i].transform.SetAsLastSibling();
                }
                cells = more;
            }
            Transform row = cells[0].transform.parent;
            RowHome home = row.GetComponent<RowHome>();
            if (home == null) { home = row.gameObject.AddComponent<RowHome>(); home.X = ((RectTransform)row).anchoredPosition.x; }
            var rt = (RectTransform)row;
            rt.anchoredPosition = new Vector2(home.X + (cards > 3 ? Shift : 0f), rt.anchoredPosition.y);
            row.localScale = Vector3.one * (cards > 3 ? Small : 1f);
            return cells;
        }

        class RowHome : MonoBehaviour
        {
            public float X;
        }
    }
}
