using System;
using System.Collections.Generic;
using System.Text.Json;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// What using a quest item does when the client's catalogue gives it no effect at all
    /// (content/items/uses.json). Their descriptions only say «double-cliquez pour l'utiliser»; what
    /// comes of it is in the quest. The item's own criterion is asked for first, and one is spent.
    /// </summary>
    public static class ItemUses
    {
        public const string File = "items/uses.json";

        /// <param name="Item">The item used.</param>
        /// <param name="StartsQuest">The quest it starts, or zero.</param>
        /// <param name="Objective">The objective it completes, or zero.</param>
        /// <param name="GivesAlteration">The alteration it leaves on the user, or zero.</param>
        /// <param name="TakesAlteration">The alteration it rids the user of, or zero.</param>
        /// <param name="Says">The information message it says, or zero.</param>
        public sealed record Use(int Item, int StartsQuest, int Objective, int GivesAlteration, int TakesAlteration, int Says);

        private static Dictionary<int, Use>? _rows;
        private static readonly object _lock = new object();

        /// <summary>What using the item does, or null when the file has no row for it.</summary>
        public static Use? Of(int item)
        {
            lock (_lock) return (_rows ??= Read()).GetValueOrDefault(item);
        }

        /// <summary>Reads the file again, for a content reload.</summary>
        public static void Reload()
        {
            lock (_lock) _rows = null;
        }

        private static Dictionary<int, Use> Read()
        {
            string path = Paths.ContentFile(File);
            try
            {
                return System.IO.File.Exists(path) ? Parse(System.IO.File.ReadAllText(path)) : new();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[ItemUses] Could not read {File}: {ex.Message}");
                return new();
            }
        }

        /// <summary>The rows of the file's text; one that neither starts a quest nor completes an objective is left out.</summary>
        public static Dictionary<int, Use> Parse(string json)
        {
            var rows = new Dictionary<int, Use>();
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("uses", out var list) || list.ValueKind != JsonValueKind.Array) return rows;
            foreach (var row in list.EnumerateArray())
            {
                int Number(string name) => row.TryGetProperty(name, out var v) && v.TryGetInt32(out int n) ? n : 0;
                var use = new Use(Number("item"), Number("startsQuest"), Number("objective"),
                                  Number("givesAlteration"), Number("takesAlteration"), Number("says"));
                if (use.Item > 0 && (use.StartsQuest > 0 || use.Objective > 0)) rows[use.Item] = use;
            }
            return rows;
        }
    }
}
