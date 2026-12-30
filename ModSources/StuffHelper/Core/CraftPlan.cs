using System;
using System.Collections.Generic;
using System.Linq;

namespace StuffHelper.Core
{
    /// <summary>Where units of an item are. The order of the storages is the order they are used in.</summary>
    public enum Place { Worn, Bag, HavenBag, Bank, Missing, ToCraft }

    public readonly struct Ingredient
    {
        public Ingredient(int gid, int quantity) { Gid = gid; Quantity = quantity; }
        public int Gid { get; }
        public int Quantity { get; }
    }

    /// <summary>What the character owns, by place. Taking units removes them, so nothing is counted twice.</summary>
    public sealed class Stock
    {
        private static readonly Place[] Storages = { Place.Bag, Place.HavenBag, Place.Bank };
        private readonly Dictionary<(Place, int), int> _units = new Dictionary<(Place, int), int>();

        public void Add(Place place, int gid, int quantity)
        {
            if (quantity <= 0) return;
            _units.TryGetValue((place, gid), out int had);
            _units[(place, gid)] = had + quantity;
        }

        /// <summary>Takes up to <paramref name="quantity"/> units: the bag first, then the haven bag, then the bank.</summary>
        public List<(Place Place, int Quantity)> Take(int gid, int quantity)
        {
            var taken = new List<(Place, int)>();
            foreach (var place in Storages)
            {
                int units = TakeFrom(place, gid, quantity);
                if (units == 0) continue;
                taken.Add((place, units));
                quantity -= units;
            }
            return taken;
        }

        /// <summary>One piece of the set: the one worn if there is one, else from a storage, else missing.</summary>
        public Place TakePiece(int gid)
        {
            if (TakeFrom(Place.Worn, gid, 1) == 1) return Place.Worn;
            var taken = Take(gid, 1);
            return taken.Count > 0 ? taken[0].Place : Place.Missing;
        }

        /// <summary>The best place an item is in, without taking it.</summary>
        public Place PlaceOf(int gid)
        {
            foreach (var place in new[] { Place.Worn, Place.Bag, Place.HavenBag, Place.Bank })
                if (_units.ContainsKey((place, gid))) return place;
            return Place.Missing;
        }

        private int TakeFrom(Place place, int gid, int quantity)
        {
            if (quantity <= 0 || !_units.TryGetValue((place, gid), out int had)) return 0;
            int units = Math.Min(had, quantity);
            if (units == had) _units.Remove((place, gid));
            else _units[(place, gid)] = had - units;
            return units;
        }
    }

    public sealed class CraftLine
    {
        public int Gid { get; set; }
        public int Quantity { get; set; }
        public Place Place { get; set; }
    }

    /// <summary>An item to craft, how many of it, and what goes in.</summary>
    public sealed class CraftGroup
    {
        public int Gid { get; set; }
        public int Quantity { get; set; }
        public List<CraftLine> Lines { get; } = new List<CraftLine>();

        internal void Add(int gid, int quantity, Place place) => CraftPlan.Merge(Lines, gid, quantity, place);
    }

    /// <summary>What it takes to craft pieces, against what is owned.</summary>
    public sealed class CraftPlan
    {
        private readonly Func<int, IReadOnlyList<Ingredient>> _recipe;
        private readonly Stock _stock;
        private readonly bool _subRecipes;

        /// <summary>The items to craft in the order they were met: each piece, then its own intermediate items.</summary>
        public List<CraftGroup> Groups { get; } = new List<CraftGroup>();

        /// <summary>The pieces no recipe makes.</summary>
        public List<int> WithoutRecipe { get; } = new List<int>();

        /// <param name="recipe">The ingredients of an item, or null when nothing makes it.</param>
        /// <param name="stock">What is left once the pieces already owned are set apart. It is used up.</param>
        /// <param name="subRecipes">Whether an ingredient that is short is replaced by what crafts it.</param>
        public CraftPlan(IEnumerable<int> pieces, Func<int, IReadOnlyList<Ingredient>> recipe, Stock stock, bool subRecipes)
        {
            _recipe = recipe;
            _stock = stock;
            _subRecipes = subRecipes;
            foreach (int piece in pieces)
            {
                if (Makes(piece)) Craft(piece, 1, new HashSet<int>());
                else WithoutRecipe.Add(piece);
            }
        }

        /// <summary>
        /// Every ingredient once per place it comes from, all crafts together. The intermediate items to craft are left
        /// out: their own ingredients are there instead.
        /// </summary>
        public List<CraftLine> Together()
        {
            var lines = new List<CraftLine>();
            foreach (var line in Groups.SelectMany(group => group.Lines))
                if (line.Place != Place.ToCraft) Merge(lines, line.Gid, line.Quantity, line.Place);
            return lines;
        }

        private bool Makes(int gid) => _recipe(gid) is { Count: > 0 };

        private void Craft(int gid, int quantity, HashSet<int> making)
        {
            making.Add(gid);
            var group = Groups.Find(g => g.Gid == gid);
            if (group == null) Groups.Add(group = new CraftGroup { Gid = gid });
            group.Quantity += quantity;

            foreach (var ingredient in _recipe(gid))
            {
                int needed = ingredient.Quantity * quantity;
                foreach (var (place, units) in _stock.Take(ingredient.Gid, needed))
                {
                    group.Add(ingredient.Gid, units, place);
                    needed -= units;
                }
                if (needed == 0) continue;
                // An item already being crafted further up would go round for ever: it stays an ingredient.
                if (_subRecipes && Makes(ingredient.Gid) && !making.Contains(ingredient.Gid))
                {
                    group.Add(ingredient.Gid, needed, Place.ToCraft);
                    Craft(ingredient.Gid, needed, making);
                }
                else group.Add(ingredient.Gid, needed, Place.Missing);
            }
            making.Remove(gid);
        }

        /// <summary>Adds to the line of the same item and place, or beside the item's other lines, by place.</summary>
        internal static void Merge(List<CraftLine> lines, int gid, int quantity, Place place)
        {
            var same = lines.Find(line => line.Gid == gid && line.Place == place);
            if (same != null)
            {
                same.Quantity += quantity;
                return;
            }
            int at = lines.FindLastIndex(line => line.Gid == gid && line.Place < place);
            if (at < 0) at = lines.FindIndex(line => line.Gid == gid) - 1;
            var added = new CraftLine { Gid = gid, Quantity = quantity, Place = place };
            if (at < -1) lines.Add(added);
            else lines.Insert(at + 1, added);
        }
    }
}
