using System;
using System.Collections.Generic;
using System.Linq;

namespace Jondo.Unity.Server.Managers
{
    // The draconic runes of 3.8: what the lines of an item turn into, and the item closed for good.
    public static partial class Forgemagic
    {
        /// <summary>Item type of the draconic runes.</summary>
        public const int DraconicRuneType = 341;

        /// <summary>"Ninguna forjamagia futura" of a draconic rune: no rune of any kind goes on after it.</summary>
        public const int DraconicMark = 4180;

        /// <summary>"Dracorruna imposible": the line of the items that take none, the Volkorne and Nocturlabe sets.</summary>
        public const int NoDraconicRune = 4280;

        /// <summary>What each rune does, on its own template: an element, the resistances, or power.</summary>
        private const int TurnsOffence = 4081, TurnsDefence = 4082, TurnsIntoPower = 4083;

        /// <summary>Whether this is a draconic rune's own line, whose element and ratio sit in two different numbers.</summary>
        internal static bool TurnsElements(int effect) => effect is TurnsOffence or TurnsDefence or TurnsIntoPower;

        private const int Damage = 112, DamageMalus = 145, Power = 138, PowerMalus = 186;

        /// <summary>The three things a draconic rune can do, numbered as the client numbers them.</summary>
        public enum DraconicKind { Offence = 0, Defence = 1, Power = 2 }

        /// <summary>A draconic rune: what it turns, into which element, and the percent of it that stays.</summary>
        public readonly record struct Dracorune(int Gid, DraconicKind Kind, int Element, int Ratio);

        /// <summary>
        /// What the player chose in the rune's window: the element that goes and the one that comes.
        /// The runes of an element carry the second one themselves, and the power one needs neither.
        /// </summary>
        public readonly record struct DraconicChoice(DraconicKind Kind, int Source, int Target);

        // The client's two tables, by element (1 earth, 2 fire, 3 water, 4 air). A line keeps its
        // place in the row, so earth resistance in percent becomes fire resistance in percent.
        // Neutral is in neither, and neither are the damage lines of a weapon.
        private static readonly int[][] OffenceLines =
        {
            new[] { 118, 157, 422, 423 }, new[] { 126, 155, 424, 425 },
            new[] { 123, 152, 426, 427 }, new[] { 119, 154, 428, 429 },
        };

        private static readonly int[][] DefenceLines =
        {
            new[] { 240, 245, 210, 215 }, new[] { 243, 248, 213, 218 },
            new[] { 241, 246, 211, 216 }, new[] { 242, 247, 212, 217 },
        };

        /// <summary>The draconic rune an item is, or null.</summary>
        public static Dracorune? DracoruneOf(int gid)
        {
            var template = TemplateOf(gid);
            if (template == null || template.Type != DraconicRuneType) return null;
            foreach (var line in template.Lines)
                switch (line.Effect)
                {
                    // The element is the die's side and the share is the value.
                    case TurnsOffence: return new Dracorune(gid, DraconicKind.Offence, line.Max, line.Value);
                    case TurnsDefence: return new Dracorune(gid, DraconicKind.Defence, 0, line.Value);
                    case TurnsIntoPower: return new Dracorune(gid, DraconicKind.Power, 0, line.Value);
                }
            return null;
        }

        /// <summary>
        /// Why a draconic rune cannot go onto this item with this choice, or null when it can. Overs,
        /// exos and a transcendence are no obstacle; an earlier draconic rune is, and so is a line
        /// already in the element the others would take.
        /// </summary>
        public static string? DraconicRefusal(Template template, IReadOnlyList<Equipment.ItemEffect> effects,
                                              Dracorune rune, DraconicChoice? choice)
        {
            if (effects.Any(e => e.Effect == DraconicMark)) return "a draconic rune is already on the item";
            if (effects.Any(e => e.Effect == NoDraconicRune) || template.Lines.Any(l => l.Effect == NoDraconicRune))
                return "the item takes no draconic rune";

            if (rune.Kind == DraconicKind.Power)
            {
                if (effects.Any(e => e.Effect is Damage or DamageMalus or Power or PowerMalus))
                    return "the item already has power or damage";
                return effects.Any(IsElementalOffence) ? null : "nothing on the item to turn";
            }

            if (choice is not { } chosen || chosen.Kind != rune.Kind) return "no element was chosen for this rune";
            int target = rune.Kind == DraconicKind.Offence ? rune.Element : chosen.Target;
            var table = TableOf(rune.Kind);
            if (chosen.Source < 1 || chosen.Source > table.Length || target < 1 || target > table.Length
                || chosen.Source == target)
                return $"no way from element {chosen.Source} to {target}";
            if (effects.Any(e => IsStatLine(e) && table[target - 1].Contains(e.Effect)))
                return $"the item already has element {target}";
            return effects.Any(e => IsStatLine(e) && table[chosen.Source - 1].Contains(e.Effect))
                ? null : $"the item has nothing of element {chosen.Source}";
        }

        /// <summary>A draconic rune that goes on. It never fails; ask <see cref="DraconicRefusal"/> first.</summary>
        public static Result Turn(IReadOnlyList<Equipment.ItemEffect> effects, Dracorune rune, DraconicChoice? choice)
        {
            var result = rune.Kind == DraconicKind.Power
                ? TurnedIntoPower(effects, rune.Ratio)
                : TurnedInto(effects, TableOf(rune.Kind), choice?.Source ?? 0,
                             rune.Kind == DraconicKind.Offence ? rune.Element : choice?.Target ?? 0, rune.Ratio);
            var pool = result.Where(e => e.Effect == PoolEffect).ToList();
            result.RemoveAll(e => e.Effect == PoolEffect);
            result.Add(new Equipment.ItemEffect(DraconicMark, 0, 0, 0));
            result.AddRange(pool);
            return new Result
            {
                Outcome = Outcome.Clean, PoolChange = PoolChange.Same, Pool = PoolOf(effects),
                Effects = result, Odds = new Odds(1, 0, 0),
            };
        }

        private static int[][] TableOf(DraconicKind kind) => kind == DraconicKind.Defence ? DefenceLines : OffenceLines;

        /// <summary>A line of an element's characteristic or damage that adds: the only ones power takes.</summary>
        private static bool IsElementalOffence(Equipment.ItemEffect e)
            => IsStatLine(e) && OffenceLines.Any(row => e.Effect == row[0] || e.Effect == row[2]);

        private static List<Equipment.ItemEffect> TurnedInto(IReadOnlyList<Equipment.ItemEffect> effects, int[][] table,
                                                             int source, int target, int ratio)
        {
            var result = new List<Equipment.ItemEffect>();
            foreach (var e in effects)
            {
                int at = IsStatLine(e) ? Array.IndexOf(table[source - 1], e.Effect) : -1;
                result.Add(at < 0 ? e : new Equipment.ItemEffect(table[target - 1][at], Share(e.Value, ratio), 0, 0));
            }
            return result;
        }

        /// <summary>
        /// The best characteristic becomes power and the best elemental damage becomes damage, less the
        /// 30% the rune keeps; the rest of both kinds is gone.
        /// </summary>
        private static List<Equipment.ItemEffect> TurnedIntoPower(IReadOnlyList<Equipment.ItemEffect> effects, int ratio)
        {
            var result = new List<Equipment.ItemEffect>();
            var written = new HashSet<int>();
            foreach (var e in effects)
            {
                if (!IsElementalOffence(e)) { result.Add(e); continue; }
                int column = OffenceLines.Any(row => row[0] == e.Effect) ? 0 : 2;
                if (!written.Add(column)) continue;
                long best = effects.Where(o => IsStatLine(o) && OffenceLines.Any(row => row[column] == o.Effect))
                                   .Max(o => o.Value);
                long value = Share(best, ratio);
                if (value > 0) result.Add(new Equipment.ItemEffect(column == 0 ? Power : Damage, value, 0, 0));
            }
            return result;
        }

        /// <summary>The share of a value a rune keeps, rounded the way the client's preview rounds it.</summary>
        private static long Share(long value, int ratio) => (long)Math.Round(value * (ratio / 100d));
    }
}
