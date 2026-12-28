using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// The boxes an item opens into: its effect 222, "¿Qué hay ahí dentro?", names one of the
    /// client's random drop groups in its value and how many draws in its die
    /// (datos/random_drop_groups_*.json, extract_random_drops.py).
    /// </summary>
    /// <remarks>
    /// Entries with a negative weight are always granted. Each draw picks one positive-weight
    /// entry, such as the Cofre de la sima's five rewards. An entry grants a quantity between
    /// its two bounds, and a group containing only negative weights grants all its entries.
    /// </remarks>
    public static class LootBoxes
    {
        /// <summary>"¿Qué hay ahí dentro?".</summary>
        public const int OpensIntoEffect = 222;

        public sealed record DropItem(int ItemId, double Weight, int MinQuantity, int MaxQuantity);

        public sealed record Group(int Id, bool DisplayChances, IReadOnlyList<DropItem> Items)
        {
            /// <summary>Whether it gives everything it lists rather than drawing among it.</summary>
            public bool GivesAll => Items.Count > 0 && Items.All(i => i.Weight < 0);
        }

        /// <summary>One group as the file has it; <c>sameAs</c> gives it another group's items.</summary>
        private sealed record Entry(int Id, bool DisplayChances, IReadOnlyList<DropItem> Items, int SameAs = 0);

        private sealed record Document(List<Entry> Groups);

        private static Dictionary<int, Group> _groups;
        private static Dictionary<int, Group> _seasonBoxes = new();
        internal const string SeasonFile = "quests/osatopia_boxes.json";
        private static readonly object _lock = new();

        private static Dictionary<int, Group> Groups
        {
            get
            {
                if (_groups != null) return _groups;
                lock (_lock)
                {
                    if (_groups != null) return _groups;
                    var groups = Load(Paths.RandomDropGroupsJson);
                    // The groups the client's file lacks, written by hand: the Lotapes open into
                    // groups 16 to 21, which it does not carry. The client's own always win.
                    string authored = Paths.ContentFile(AuthoredFile);
                    if (File.Exists(authored))
                    {
                        foreach (var (id, group) in Load(authored))
                            groups.TryAdd(id, group);
                    }
                    var seasonFile = Paths.ContentFile(SeasonFile);
                    _seasonBoxes = File.Exists(seasonFile) ? Load(seasonFile) : new();
                    _groups = groups;
                    return _groups;
                }
            }
        }

        /// <summary>The groups written by hand, relative to the content root.</summary>
        public const string AuthoredFile = "quests/loot_groups.json";

        /// <summary>For the tests and the harness's reload: read the files again.</summary>
        internal static void Forget()
        {
            lock (_lock) _groups = null;
        }

        private static Dictionary<int, Group> Load(string path)
        {
            if (!File.Exists(path))
            {
                Console.WriteLine($"[Items] {path} not found: no box can be opened.");
                return new Dictionary<int, Group>();
            }
            var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            var document = JsonSerializer.Deserialize<Document>(File.ReadAllText(path), options);
            var entries = document?.Groups ?? new();
            var groups = entries.Where(g => g.SameAs == 0).ToDictionary(g => g.Id, g => new Group(g.Id, g.DisplayChances, g.Items));
            foreach (var g in entries.Where(g => g.SameAs != 0))
                groups.Add(g.Id, new Group(g.Id, g.DisplayChances, groups[g.SameAs].Items));
            return groups;
        }

        internal static bool IsSeasonBox(int item, int group) => (item, group) is
            (27092, 233) or (27093, 234) or (27094 or 27100, 235);

        internal static bool ValidEstimate(Group group, Func<int, int> typeOf)
            => group.Items is { Count: > 0 } && group.Items.All(d =>
                d.Weight > 0 && double.IsFinite(d.Weight) && d.MinQuantity > 0 &&
                d.MaxQuantity >= d.MinQuantity && d.MaxQuantity <= 100 && typeOf(d.ItemId) > 0);

        public static Group GroupOf(int id) => Groups.TryGetValue(id, out var group) ? group : null;

        /// <summary>What an item opens into, as its template says: the group and the draws, or null.</summary>
        public static (Group Group, int Draws)? BoxOf(int gid)
        {
            var effects = DatabaseManager.GetItemEffectsData(DatabaseManager.GetItemTemplatePossibleEffects(gid));
            // Araknas' chest combines two fixed grants (209) with a purse
            // (194). Treat it as a box so the purse does not eat the items.
            if (gid == 17857)
            {
                var items = effects.Where(e => e.EffectId == 209 && e.Value > 0 && e.DiceSide > 0)
                    .Select(e => new DropItem(e.Value, -1, e.DiceSide, e.DiceSide)).ToList();
                if (items.Count > 0) return (new Group(gid, false, items), 1);
            }
            foreach (var effect in effects)
            {
                if (effect.EffectId != OpensIntoEffect) continue;
                var group = GroupOf(effect.Value);
                // VIII only. Two distinct chests share group 235 in the archive.
                // Keep estimates keyed by template and let real drop groups win.
                if (group == null && IsSeasonBox(gid, effect.Value) && OsatopiaSeason.ItemSeason("ST") == 7 &&
                    _seasonBoxes.TryGetValue(gid, out var estimate) &&
                    ValidEstimate(estimate, DatabaseManager.GetItemTemplateType))
                    group = estimate;
                // The four Ripate groups are missing in 3.6.10.11. Prefer extracted rows
                // whenever available. Native 209 gives the potion. Cosmetic bags and
                // equal weights inferred from DPLN « Chasse au trésor des pirates ».
                if (group == null && gid is >= 20196 and <= 20199 && effect.Value == gid - 20123)
                {
                    var items = new List<DropItem> { new(20075, -1, 1, 1) };
                    foreach (int bag in new[] { 20178, 20179, 20180, 20181, 20182, 20183, 20184,
                                                20185, 20186, 20187, 20188, 20190, 23710 })
                        items.Add(new DropItem(bag, 1, 1, 1));
                    group = new Group(effect.Value, false, items);
                }
                if (group != null) return (group, Math.Max(1, effect.DiceNum));
            }
            return null;
        }

        /// <summary>
        /// Whether an item is a box and nothing else whose contents nobody here knows: its group is in
        /// neither file. It is kept when used, and the random loot does not hand it out.
        /// </summary>
        public static bool IsUnknownBox(IReadOnlyCollection<DatabaseManager.ItemEffectData> effects)
            => effects.Any(e => e.EffectId == OpensIntoEffect && GroupOf(e.Value) == null)
               && !effects.Any(e => e.EffectId == OpensIntoEffect && GroupOf(e.Value) != null)
               && effects.All(e => e.EffectId is OpensIntoEffect or LinkedToAccount or LinkedToCharacter or DismountsFirst);

        // What a box carries besides without doing anything of its own: how it is bound, and that its
        // user gets off his mount.
        private const int LinkedToAccount = 981, LinkedToCharacter = 983, DismountsFirst = 949;

        /// <summary>Grants the guaranteed rewards and picks one weighted reward for each draw.</summary>
        public static List<(int ItemId, int Quantity)> Open(Group group, int draws, Random dice)
        {
            var given = new List<(int, int)>();
            if (group == null || group.Items.Count == 0) return given;

            int QuantityOf(DropItem item)
                => item.MaxQuantity > item.MinQuantity ? dice.Next(item.MinQuantity, item.MaxQuantity + 1) : Math.Max(1, item.MinQuantity);

            foreach (var item in group.Items.Where(i => i.Weight < 0))
                given.Add((item.ItemId, QuantityOf(item)));

            var weighed = group.Items.Where(i => i.Weight > 0).ToList();
            double total = weighed.Sum(i => i.Weight);
            if (total <= 0) return given;
            for (int draw = 0; draw < draws; draw++)
            {
                double roll = dice.NextDouble() * total;
                foreach (var item in weighed)
                {
                    roll -= item.Weight;
                    if (roll >= 0) continue;
                    given.Add((item.ItemId, QuantityOf(item)));
                    break;
                }
            }
            return given;
        }
    }
}
