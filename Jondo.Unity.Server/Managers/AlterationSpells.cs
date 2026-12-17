using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// The spells an alteration casts as its bearer's fight starts when the client's catalogue does not
    /// name them (content/fights/alteration_spells.json). Those it names are in the alteration's own 1175.
    /// </summary>
    public static class AlterationSpells
    {
        public const string File = "fights/alteration_spells.json";

        /// <summary>One alteration and the spell it casts.</summary>
        public sealed record Row(int Alteration, int Spell);

        private static IReadOnlyList<Row>? _rows;
        private static readonly object _lock = new object();

        /// <summary>The spells that alteration casts as the fight starts.</summary>
        public static IEnumerable<int> Of(int alteration)
        {
            lock (_lock) _rows ??= Read();
            return _rows.Where(r => r.Alteration == alteration).Select(r => r.Spell);
        }

        /// <summary>Reads the file again, for a content reload.</summary>
        public static void Reload()
        {
            lock (_lock) _rows = null;
        }

        private static IReadOnlyList<Row> Read()
        {
            string path = Paths.ContentFile(File);
            try
            {
                return System.IO.File.Exists(path) ? Parse(System.IO.File.ReadAllText(path)) : Array.Empty<Row>();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[AlterationSpells] Could not read {File}: {ex.Message}");
                return Array.Empty<Row>();
            }
        }

        public static IReadOnlyList<Row> Parse(string json)
        {
            var rows = new List<Row>();
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("spells", out var list) || list.ValueKind != JsonValueKind.Array) return rows;
            foreach (var row in list.EnumerateArray())
            {
                int Number(string name) => row.TryGetProperty(name, out var v) && v.TryGetInt32(out int n) ? n : 0;
                if (Number("alteration") > 0 && Number("spell") > 0) rows.Add(new Row(Number("alteration"), Number("spell")));
            }
            return rows;
        }
    }
}
