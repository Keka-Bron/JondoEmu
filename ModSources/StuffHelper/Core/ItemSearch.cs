using System;
using System.Collections.Generic;
using System.Linq;

namespace StuffHelper.Core
{
    /// <summary>An item that can be worn, as the choice for a slot lists it.</summary>
    public readonly struct WearableItem
    {
        public WearableItem(int gid, string folded, int level) { Gid = gid; Folded = folded; Level = level; }
        public int Gid { get; }
        /// <summary>Its name through <see cref="Dofusbook.Fold"/>.</summary>
        public string Folded { get; }
        public int Level { get; }
    }

    public static class ItemSearch
    {
        /// <summary>
        /// The items whose name has every word typed, in any order. Names that start as typed come first, then what the
        /// character can wear at its level, the highest first.
        /// </summary>
        public static List<WearableItem> Find(IEnumerable<WearableItem> items, string typed, int level)
        {
            string wanted = Dofusbook.Fold(typed ?? "");
            var words = wanted.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return items.Where(item => words.All(item.Folded.Contains))
                .OrderByDescending(item => item.Folded.StartsWith(wanted, StringComparison.Ordinal))
                .ThenByDescending(item => item.Level <= level)
                .ThenByDescending(item => item.Level)
                .ThenBy(item => item.Folded, StringComparer.Ordinal).ToList();
        }
    }
}
