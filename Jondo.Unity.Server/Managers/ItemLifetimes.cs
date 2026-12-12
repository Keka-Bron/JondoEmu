using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// Items that are held for so many minutes and then gone, counted from the moment they were
    /// given (their «Recibido el», 805), as content/items/lifetimes.json says. Wherever they lie:
    /// the bag as much as a slot.
    /// </summary>
    /// <remarks>
    /// The markers of a per-player respawn are made of this. Quest 2198 «Jusqu'à leur dernier
    /// soupir» gives an invisible item (type 203, with an 805) for each dead tanuki beaten and each
    /// rain jar emptied; the group or the jar asks <c>PO!</c> that item, so it is gone for whoever
    /// holds it, and comes back for him when the item wears off. The client says nothing about how
    /// long; the guide says «environ 1 heure». The tick that takes them away is
    /// AlterationHandler.TickAsync, which then shows or hides what their criteria name
    /// (<see cref="CriterionActors"/>).
    /// </remarks>
    public static class ItemLifetimes
    {
        /// <summary>The file, relative to the content root.</summary>
        public const string AuthoredFile = "items/lifetimes.json";

        internal sealed record Renewal(string Criterion, int[] GivesOneOf);

        private static Dictionary<int, int>? _minutes;
        private static Dictionary<int, Renewal> _renewals = new();

        internal static Renewal? RenewalOf(int template)
        {
            lock (_lock)
            {
                Table();
                return _renewals.TryGetValue(template, out var renewal) ? renewal : null;
            }
        }
        private static readonly object _lock = new();

        /// <summary>The minutes an item of this template is held, or 0 for no limit.</summary>
        public static int MinutesOf(int template)
        {
            lock (_lock) return Table().TryGetValue(template, out int found) ? found : 0;
        }

        /// <summary>Whether any template has a lifetime at all, so the tick can skip the bag.</summary>
        public static bool Any
        {
            get { lock (_lock) return Table().Count > 0; }
        }

        /// <summary>Whether this item's minutes are up at <paramref name="nowSeconds"/>.</summary>
        public static bool Ended(Equipment.Item item, long nowSeconds)
            => FollowerLifetimes.Ended(MinutesOf(item.Template), item.Effects, nowSeconds);

        /// <summary>Reads rows of the file's shape into a table: «item» and «minutes», the rest ignored.</summary>
        internal static Dictionary<int, int> Parse(JsonElement root)
        {
            var minutes = new Dictionary<int, int>();
            if (!root.TryGetProperty("lifetimes", out var rows) || rows.ValueKind != JsonValueKind.Array) return minutes;
            foreach (var row in rows.EnumerateArray())
            {
                if (row.ValueKind == JsonValueKind.Object
                    && row.TryGetProperty("item", out var item) && item.ValueKind == JsonValueKind.Number
                    && item.TryGetInt32(out int template)
                    && row.TryGetProperty("minutes", out var lasts) && lasts.ValueKind == JsonValueKind.Number
                    && lasts.TryGetInt32(out int count) && count > 0)
                    minutes[template] = count;
            }
            return minutes;
        }

        private static Dictionary<int, int> Table()
        {
            if (_minutes != null) return _minutes;
            var minutes = new Dictionary<int, int>();
            try
            {
                string path = Paths.ContentFile(AuthoredFile);
                if (File.Exists(path))
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(path));
                    minutes = Parse(doc.RootElement);
                    _renewals = ParseRenewals(doc.RootElement);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Content] {AuthoredFile} is unreadable: {ex.Message}");
            }
            return _minutes = minutes;
        }

        internal static Dictionary<int, Renewal> ParseRenewals(JsonElement root)
        {
            var renewals = new Dictionary<int, Renewal>();
            if (!root.TryGetProperty("lifetimes", out var rows) || rows.ValueKind != JsonValueKind.Array) return renewals;
            foreach (var row in rows.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Object
                    || !row.TryGetProperty("item", out var item) || item.ValueKind != JsonValueKind.Number
                    || !item.TryGetInt32(out int template) || template <= 0
                    || !row.TryGetProperty("renewal", out var renewal) || renewal.ValueKind != JsonValueKind.Object
                    || !renewal.TryGetProperty("givesOneOf", out var options) || options.ValueKind != JsonValueKind.Array)
                    continue;
                var items = new List<int>();
                foreach (var option in options.EnumerateArray())
                    if (option.ValueKind == JsonValueKind.Number && option.TryGetInt32(out int candidate) && candidate > 0)
                        items.Add(candidate);
                if (items.Count == 0) continue;
                string criterion = renewal.TryGetProperty("criterion", out var gate) && gate.ValueKind == JsonValueKind.String
                    ? gate.GetString() ?? "" : "";
                renewals[template] = new(criterion, items.ToArray());
            }
            return renewals;
        }

        /// <summary>Read the file again.</summary>
        public static void Forget()
        {
            lock (_lock)
            {
                _minutes = null;
                _renewals = new();
            }
        }

        /// <summary>For tests: this table instead of the file's, until <see cref="Forget"/>.</summary>
        internal static void Use(IReadOnlyDictionary<int, int> minutes)
        {
            lock (_lock)
            {
                _minutes = new Dictionary<int, int>(minutes);
                _renewals = new();
            }
        }
    }
}
