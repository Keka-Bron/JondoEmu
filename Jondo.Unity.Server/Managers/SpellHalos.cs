using Jondo.Unity.Launcher;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// What the client's data says of each halo (datos/spell_halos.json): the shapes it can take and the
    /// spell its caster casts on whoever comes in and on whoever goes out. And the conditions of a
    /// mask that ask about halos and counters.
    /// </summary>
    /// <remarks>
    /// The rows that put a halo on somebody are read in <see cref="Halos"/>; who stands in one and
    /// what that does to him is the fight's (FightHalos.cs). A client without halos (3.6) has an empty
    /// file, and then nothing here ever says anything.
    /// </remarks>
    public static class SpellHalos
    {
        /// <param name="Enter">Cast on whoever comes in, (0, 0) for a halo with none.</param>
        /// <param name="Leave">Cast on whoever goes out.</param>
        /// <param name="Shapes">Its zones, the letter and the size, in the order the rows number them.</param>
        public sealed record Info((int Spell, int Grade) Enter, (int Spell, int Grade) Leave, (int Form, int Size)[] Shapes);

        private static Dictionary<int, Info> _halos;
        private static readonly object _lock = new();

        public static Info Of(int halo) => All.GetValueOrDefault(halo);

        private static IReadOnlyDictionary<int, Info> All
        {
            get
            {
                lock (_lock) return _halos ??= Load();
            }
        }

        private static Dictionary<int, Info> Load()
        {
            var halos = new Dictionary<int, Info>();
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(Paths.SpellHalosJson));
                foreach (var entry in doc.RootElement.EnumerateObject())
                {
                    (int, int) Cast(string side)
                        => entry.Value.TryGetProperty(side, out var pair) ? (pair[0].GetInt32(), pair[1].GetInt32()) : (0, 0);
                    var shapes = entry.Value.TryGetProperty("shapes", out var list)
                        ? list.EnumerateArray().Select(shape => Shape(shape.GetString())).ToArray() : [];
                    halos[int.Parse(entry.Name)] = new Info(Cast("enter"), Cast("leave"), shapes);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Halos] Could not read {Path.GetFileName(Paths.SpellHalosJson)}: {ex.Message}");
            }
            return halos;
        }

        /// <summary>"C2,0,0,0": the letter of the zone and its size.</summary>
        private static (int Form, int Size) Shape(string text)
        {
            string size = (text ?? "").Split(',')[0];
            return size.Length == 0 ? (Zone.Punto, 0) : (size[0], int.TryParse(size.AsSpan(1), out int n) ? n : 0);
        }

        /// <summary>Whether a halo somebody carries covers a cell, with its bearer standing on another.</summary>
        public static bool Covers(Halos.Halo halo, int bearerCell, int cell)
        {
            var shapes = Of(halo.Id)?.Shapes;
            if (shapes == null || shapes.Length == 0 || bearerCell < 0 || cell < 0) return false;
            var (form, size) = shapes[Math.Clamp(halo.ShapeIndex, 0, shapes.Length - 1)];
            if (form == Zone.Circulo) return size > 50 || MapGeometry.Distance(bearerCell, cell) <= size;
            return Zone.Casillas(form, size, bearerCell, bearerCell).Contains(cell);
        }

        // ------------------------------------------------------------------------------------------
        // The masks
        // ------------------------------------------------------------------------------------------

        private enum Asks { Inside, Carries, Counter }

        /// <param name="OfTheCaster">Starred: asked of the caster, not of the target.</param>
        /// <param name="Holds">False for the lower-case twin, which asks for the opposite.</param>
        private sealed record Condition(Asks What, bool OfTheCaster, bool Holds, int[] Ids, char Compares, int With);

        private static readonly Regex Token = new(
            @"(?<=^|,)\s*(?<star>\*?)(?:(?<halo>ICH|ich|HCH|hch)(?:\{(?<ids>[\d,]*)\}|(?<id>\d+))|(?<counter>Ct|ct)(?<id>\d+)(?:(?<op>[=<>!])(?<n>-?\d+))?)\s*(?=,|$)",
            RegexOptions.Compiled);

        private static readonly ConcurrentDictionary<string, Condition[]> _conditions = new();

        /// <summary>
        /// The conditions of a mask about halos and counters:
        /// <code>
        ///   ICH{11,12} ICH11   he stands in one of those halos of the caster's     ich   he does not
        ///   HCH{11,12} HCH11   he carries one of those halos, put by the caster    hch   he does not
        ///   Ct33276>2          his counter of that number: = equal, ! other, &lt; below, > above
        ///   Ct33408            he has that counter at all                          ct    he does not
        ///   * before any       the same, asked of the caster
        /// </code>
        /// </summary>
        private static Condition[] ConditionsOf(string mask)
        {
            if (string.IsNullOrEmpty(mask) || (mask.IndexOf("CH", StringComparison.OrdinalIgnoreCase) < 0
                                               && mask.IndexOf("ct", StringComparison.OrdinalIgnoreCase) < 0)) return [];
            return _conditions.GetOrAdd(mask, static text => Token.Matches(text).Select(m =>
            {
                string kind = m.Groups["halo"].Success ? m.Groups["halo"].Value : m.Groups["counter"].Value;
                int[] ids = (m.Groups["ids"].Success ? m.Groups["ids"].Value : m.Groups["id"].Value)
                    .Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray();
                var what = kind[0] is 'I' or 'i' ? Asks.Inside : kind[0] is 'H' or 'h' ? Asks.Carries : Asks.Counter;
                return new Condition(what, m.Groups["star"].Value == "*", char.IsUpper(kind[0]), ids,
                    m.Groups["op"].Success ? m.Groups["op"].Value[0] : '\0',
                    m.Groups["n"].Success ? int.Parse(m.Groups["n"].Value) : 0);
            }).ToArray());
        }

        /// <summary>
        /// Whether a piece of a mask cut at its commas belongs to one of these conditions, "ICH{11" and
        /// the "12" and "16}" behind it among them.
        /// </summary>
        public static bool IsPartOfACondition(string piece) => Piece.IsMatch(piece);

        private static readonly Regex Piece = new(@"^(\*?(ICH|ich|HCH|hch|Ct|ct)[\d{].*|\d+\}?)$", RegexOptions.Compiled);

        /// <summary>What the mask asks of its caster (the starred ones).</summary>
        public static bool CasterMeets(FightInstance fight, Fighter caster, string mask)
            => Meets(fight, caster, caster, mask, ofTheCaster: true);

        /// <summary>What the mask asks of a target.</summary>
        public static bool TargetMeets(FightInstance fight, Fighter caster, Fighter target, string mask)
            => Meets(fight, caster, target, mask, ofTheCaster: false);

        /// <summary>
        /// Whether the caster met what the mask asks of him about his counters and the halos he
        /// carries (*Ct33276=3, *HCH14) as a snapshot taken before a cast found them. Whether he
        /// stood inside a halo (*ICH) needs the cells and is not judged here: it counts as met.
        /// </summary>
        public static bool CasterMetIn(HalosFound found, Fighter caster, string mask)
        {
            if (found == null || caster == null) return true;
            foreach (var condition in ConditionsOf(mask))
            {
                if (!condition.OfTheCaster || condition.What == Asks.Inside) continue;
                bool holds = condition.What == Asks.Carries
                    ? found.On(caster).Any(h => h.Caster == caster.Id && condition.Ids.Contains(h.Id))
                    : Compares(found.Counter(caster, condition.Ids[0]), condition);
                if (holds != condition.Holds) return false;
            }
            return true;
        }

        private static bool Meets(FightInstance fight, Fighter caster, Fighter who, string mask, bool ofTheCaster)
        {
            var conditions = ConditionsOf(mask);
            if (conditions.Length == 0 || caster == null || who == null) return true;
            HalosFound found = null;
            // Where each one stood as the cast landed, as its zones are judged.
            int CellOf(Fighter one) => fight.CellsTheCastFound?.GetValueOrDefault(one, one.CellId) ?? one.CellId;
            foreach (var condition in conditions)
            {
                if (condition.OfTheCaster != ofTheCaster) continue;
                found ??= fight.HalosTheCastFound ?? Now(fight);
                bool holds = condition.What switch
                {
                    Asks.Carries => found.On(who).Any(h => h.Caster == caster.Id && condition.Ids.Contains(h.Id)),
                    Asks.Inside => found.All.Any(one => one.Halo.Caster == caster.Id && condition.Ids.Contains(one.Halo.Id)
                                                        && one.Bearer.IsAlive && Covers(one.Halo, CellOf(one.Bearer), CellOf(who))),
                    _ => Compares(found.Counter(who, condition.Ids[0]), condition),
                };
                if (holds != condition.Holds) return false;
            }
            return true;
        }

        /// <summary>A counter he has not got compares as a zero; asked with no comparison, he lacks it.</summary>
        private static bool Compares(int? counter, Condition condition) => condition.Compares switch
        {
            '=' => (counter ?? 0) == condition.With,
            '!' => (counter ?? 0) != condition.With,
            '<' => (counter ?? 0) < condition.With,
            '>' => (counter ?? 0) > condition.With,
            _ => counter.HasValue,
        };

        /// <summary>The halos and counters of the fight as they stand now.</summary>
        public static HalosFound Now(FightInstance fight)
            => new(fight.HasHalosOrCounters ? fight.Todos : [], fight.RoundNumber);

        // ------------------------------------------------------------------------------------------
        // The triggers
        // ------------------------------------------------------------------------------------------

        /// <summary>What goes off when a counter comes to a value: the rows under "CTT" and its number.</summary>
        public static string CounterTrigger(int counter, int value) => $"CTT{counter}={value}";

        /// <summary>
        /// What goes off when a counter goes down, whatever it comes to: the rows under "CTD" and
        /// its number. The 3.8 client's trigger parser (dzc.uyj) reads "CTD" right beside "CTT"
        /// (its values 100 and 101). INFERRED that it is the counter going down: its one row, the
        /// Matriz Turquesa's (33090: its counter opened at 5, "792 33091 grade 2" under
        /// CTD33090), is answered by rows that set its state by the counter's value (33091 grade
        /// 2, Ct33090=4 down to 0), and only 33091 grade 1's "take one" (4072) moves it.
        /// </summary>
        public static string CounterWentDown(int counter) => $"CTD{counter}";

        private static readonly Regex CounterTriggerShape = new(@"^CTT(?<id>\d+)(?<op>[=<>!])(?<n>-?\d+)$", RegexOptions.Compiled);

        /// <summary>Whether a row's trigger, "CTT33276>0", answers the one that went off, "CTT33276=2".</summary>
        public static bool AnswersTheCounter(string rowTrigger, string wentOff)
        {
            if (!wentOff.StartsWith("CTT", StringComparison.Ordinal) || !rowTrigger.StartsWith("CTT", StringComparison.Ordinal)) return false;
            var row = CounterTriggerShape.Match(rowTrigger);
            var now = CounterTriggerShape.Match(wentOff);
            return row.Success && now.Success && row.Groups["id"].Value == now.Groups["id"].Value
                   && Compares(int.Parse(now.Groups["n"].Value),
                               new Condition(Asks.Counter, false, true, [], row.Groups["op"].Value[0], int.Parse(row.Groups["n"].Value)));
        }
    }
}
