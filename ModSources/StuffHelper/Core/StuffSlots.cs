using System;
using System.Collections.Generic;
using System.Linq;

namespace StuffHelper.Core
{
    /// <summary>The worn slots of the character sheet, by the game's own numbers.</summary>
    public static class StuffSlots
    {
        public const int Amulet = 0, Weapon = 1, LeftRing = 2, Belt = 3, RightRing = 4, Boots = 5, Hat = 6, Cloak = 7,
                         Pet = 8, FirstDofus = 9, LastDofus = 14, Shield = 15, Count = 16;

        private const int RingFamily = 3;

        // By item family (super type), as the server's Equipment has them.
        private static readonly Dictionary<int, int[]> OfFamily = new Dictionary<int, int[]>
        {
            [1] = new[] { Amulet }, [2] = new[] { Weapon }, [RingFamily] = new[] { LeftRing, RightRing }, [4] = new[] { Belt },
            [5] = new[] { Boots }, [7] = new[] { Shield }, [10] = new[] { Hat }, [11] = new[] { Cloak }, [12] = new[] { Pet },
            [13] = new[] { 9, 10, 11, 12, 13, 14 },
        };

        /// <summary>The family of the items a slot takes, or 0.</summary>
        public static int FamilyOf(int slot)
        {
            foreach (var family in OfFamily)
                if (Array.IndexOf(family.Value, slot) >= 0) return family.Key;
            return 0;
        }

        public static bool IsWorn(int family) => OfFamily.ContainsKey(family);

        /// <summary>
        /// Puts each item in the first free slot of its family and returns those that find none. An item named again
        /// counts once, except a ring that can be worn on both hands: that one takes the other hand if nothing else does.
        /// </summary>
        /// <param name="onBothHands">Whether two of a ring can be worn: the game allows it when it is of no set.</param>
        public static List<int> Arrange(IEnumerable<(int Gid, int Family)> items, Dictionary<int, int> bySlot, Func<int, bool> onBothHands)
        {
            var left = new List<int>();
            var again = new List<int>();
            var seen = new HashSet<int>();
            foreach (var (gid, family) in items)
            {
                if (!OfFamily.TryGetValue(family, out var slots)) continue;
                if (!seen.Add(gid))
                {
                    if (family == RingFamily && onBothHands(gid)) again.Add(gid);
                }
                else if (!Place(gid, slots, bySlot)) left.Add(gid);
            }
            foreach (int ring in again) Place(ring, OfFamily[RingFamily], bySlot);
            return left;
        }

        private static bool Place(int gid, int[] slots, Dictionary<int, int> bySlot)
        {
            foreach (int slot in slots.Where(slot => !bySlot.ContainsKey(slot)))
            {
                bySlot[slot] = gid;
                return true;
            }
            return false;
        }
    }
}
