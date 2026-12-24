using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// What a fight's scene casts through one of its monsters before the attitudes and the behaviour
    /// spells: the setups those expect to find in place (content/fights/opening_spells.json).
    /// </summary>
    public static class OpeningSpells
    {
        public const string File = "fights/opening_spells.json";

        /// <summary>One monster and the spell cast through it.</summary>
        public sealed record Row(int Monster, int Spell, int Grade);

        private static IReadOnlyList<Row>? _rows;
        private static readonly object _lock = new object();

        /// <summary>The spells cast through that monster, in the file's order.</summary>
        public static IEnumerable<(int Spell, int Grade)> Of(int monster)
        {
            lock (_lock) _rows ??= Read();
            return _rows.Where(r => r.Monster == monster).Select(r => (r.Spell, r.Grade));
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
                Console.WriteLine($"[OpeningSpells] Could not read {File}: {ex.Message}");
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
                if (Number("monster") > 0 && Number("spell") > 0)
                    rows.Add(new Row(Number("monster"), Number("spell"), Math.Max(1, Number("grade"))));
            }
            return rows;
        }
    }
}
