using System;
using System.Collections.Generic;
using System.Text.Json;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// What using an item gives when the client's catalogue does not say it (content/items/gains.json).
    /// </summary>
    /// <remarks>
    /// Most items that turn into another carry «Gana x#2 #3» (193, 209). The Perle d'Âme (13847) has no
    /// effect at all in the client's data; what it turns into, the «Chant de la Sirène» (13846), says so
    /// in its own description. Only looked at for an item without effects.
    /// </remarks>
    public static class ItemGains
    {
        public const string File = "items/gains.json";

        private static Dictionary<int, (int Template, int Quantity)>? _rows;
        private static readonly object _lock = new object();

        /// <summary>What the item gives, or null when the file has no row for it.</summary>
        public static (int Template, int Quantity)? Of(int item)
        {
            lock (_lock)
            {
                _rows ??= Read();
                return _rows.TryGetValue(item, out var gain) ? gain : null;
            }
        }

        /// <summary>Reads the file again, for a content reload.</summary>
        public static void Reload()
        {
            lock (_lock) _rows = null;
        }

        private static Dictionary<int, (int, int)> Read()
        {
            string path = Paths.ContentFile(File);
            try
            {
                return System.IO.File.Exists(path) ? Parse(System.IO.File.ReadAllText(path)) : new();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[ItemGains] Could not read {File}: {ex.Message}");
                return new();
            }
        }

        /// <summary>The rows of the file's text; one that gives nothing, or itself, is left out.</summary>
        public static Dictionary<int, (int Template, int Quantity)> Parse(string json)
        {
            var rows = new Dictionary<int, (int, int)>();
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("gains", out var list) || list.ValueKind != JsonValueKind.Array) return rows;
            foreach (var row in list.EnumerateArray())
            {
                int Number(string name) => row.TryGetProperty(name, out var v) && v.TryGetInt32(out int n) ? n : 0;
                int item = Number("item"), gives = Number("gives");
                if (item > 0 && gives > 0 && gives != item) rows[item] = (gives, Math.Max(1, Number("count")));
            }
            return rows;
        }
    }
}
