using System;
using System.Collections.Generic;
using System.Text.Json;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// Items that belong to a part of the day and turn into the next one when their time is over.
    /// </summary>
    /// <remarks>
    /// The four Flores de Lointemporal of «Disfunción espaciotemporal» (15921 to 15924): each one
    /// points its compass (effect 1162) at the map the agent stands on during its six hours, and
    /// «This flower will disappear when you're least expecting it». The flower in the bag is the one
    /// of the hour in which it was used: an old one is swapped for the current one, which then points.
    /// </remarks>
    public static class HourItems
    {
        public const string File = "world/hour_items.json";

        /// <summary>One cycle: its items, and the hour each one starts at, in the same order.</summary>
        public sealed record Cycle(int[] Items, int[] From);

        private static volatile Dictionary<int, Cycle> _byItem = new Dictionary<int, Cycle>();
        private static volatile bool _loaded;
        private static readonly object _lock = new object();

        public static void Load() => Ensure();

        public static void Forget()
        {
            lock (_lock) _loaded = false;
        }

        /// <summary>
        /// The item of the cycle <paramref name="item"/> belongs to for the hour of <paramref name="now"/>,
        /// or null when the item belongs to no cycle.
        /// </summary>
        public static int? CurrentFor(int item, DateTime now)
        {
            Ensure();
            if (!_byItem.TryGetValue(item, out var cycle)) return null;
            int current = cycle.Items[0];
            for (int i = 0; i < cycle.Items.Length; i++)
                if (now.Hour >= cycle.From[i]) current = cycle.Items[i];
            return current;
        }

        /// <summary>Reads the cycles from JSON text; public for the tests.</summary>
        public static Dictionary<int, Cycle> Parse(string json)
        {
            var byItem = new Dictionary<int, Cycle>();
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("cycles", out var cycles)) return byItem;
            foreach (var entry in cycles.EnumerateArray())
            {
                var items = new List<int>();
                var from = new List<int>();
                foreach (var i in entry.GetProperty("items").EnumerateArray()) items.Add(i.GetInt32());
                foreach (var h in entry.GetProperty("from").EnumerateArray()) from.Add(h.GetInt32());
                if (items.Count == 0 || items.Count != from.Count)
                    throw new FormatException("a cycle needs one starting hour per item");
                for (int k = 1; k < from.Count; k++)
                    if (from[k] <= from[k - 1]) throw new FormatException("a cycle's hours must go up");
                var cycle = new Cycle(items.ToArray(), from.ToArray());
                foreach (int item in items) byItem[item] = cycle;
            }
            return byItem;
        }

        /// <summary>Replaces the cycles; for the tests.</summary>
        public static void Use(Dictionary<int, Cycle> byItem)
        {
            lock (_lock)
            {
                _byItem = byItem;
                _loaded = true;
            }
        }

        private static void Ensure()
        {
            if (_loaded) return;
            lock (_lock)
            {
                if (_loaded) return;
                string path = Paths.ContentFile(File);
                var byItem = new Dictionary<int, Cycle>();
                if (System.IO.File.Exists(path))
                {
                    try { byItem = Parse(System.IO.File.ReadAllText(path)); }
                    catch (Exception e) { Console.WriteLine($"[Content] {File}: {e.Message}"); }
                }
                _byItem = byItem;
                _loaded = true;
            }
        }
    }
}
