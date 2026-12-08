// REVIVAL: skins and card frames in the battle log and the replay window. The originals drew every hero the viewer owns with the
// viewer's own skin and frame (CommonCardSimple's defaults), also the opponent's. BattleRecordLineup.skins carries, from the revival's server:
// the heroes' skins, then their card frames, then the battle items' card frames (older entries: the skins only).
using Protocol;

namespace Revival.Game
{
    public static class BattleLog
    {
        /// <summary>A skin to draw: the base skin when none is known (never the viewer's own).</summary>
        public static int SkinOr(int skin, int heroId) => skin > 0 ? skin : heroId * 10;

        public static int Skin(BattleRecordLineup l, int i) => SkinOr(At(l, i), l.RoleIds[i]);

        /// <summary>The frames of the heroes, then of the items (0 = none).</summary>
        public static int[] Frames(BattleRecordLineup l)
        {
            int n = l.RoleIds.Count;
            var frames = new int[n + l.ItemIds.Count];
            for (int i = 0; i < frames.Length; i++) frames[i] = At(l, n + i);
            return frames;
        }

        public static int Frame(int[] frames, int i) => frames != null && i >= 0 && i < frames.Length ? frames[i] : 0;

        private static int At(BattleRecordLineup l, int i) => i < l.Skins.Count ? l.Skins[i] : 0;
    }
}
