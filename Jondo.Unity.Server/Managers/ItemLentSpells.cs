using Jondo.Unity.Server.Network;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// The spells a worn item lends for the fights it is worn in (content/items/lent_spells.json).
    /// </summary>
    /// <remarks>
    /// Such an item carries 722, CharacterLearnSpellTemporary, but its value points at no spell
    /// level of this client: the Atrapapesadillas (21878) holds 12404, which no level has, where its
    /// spell, the one the guide has it give, is «Atrapapesadillas» (14995): «Il va vous donner un sort
    /// supplémentaire nommé « Attrape-cauchemar »» (Dofus pour les noobs, «Quatre contre un»). The
    /// capture nets have the same trouble and pair by order (RideCapture); each row here is written
    /// from its guide. Worn in one of the worn slots, the item puts its spell on the fight's bar.
    /// </remarks>
    public static class ItemLentSpells
    {
        public const string File = "items/lent_spells.json";

        private static List<(int Item, int Spell, int Grade)> _rows;
        private static readonly object _lock = new object();

        /// <summary>The spells the character being served gets from the items he wears.</summary>
        public static IReadOnlyList<(int Spell, int Grade)> OfWornItems(GameSession session)
        {
            Ensure();
            if (_rows.Count == 0) return Array.Empty<(int, int)>();
            var worn = Equipment.WornTemplates(session).ToHashSet();
            return _rows.Where(r => worn.Contains(r.Item)).Select(r => (r.Spell, r.Grade)).ToList();
        }

        /// <summary>Reads the file again, for a content reload.</summary>
        public static void Reload()
        {
            lock (_lock) _rows = null;
            Ensure();
        }

        private static void Ensure()
        {
            if (_rows != null) return;
            lock (_lock)
            {
                if (_rows != null) return;
                var rows = new List<(int, int, int)>();
                string path = Paths.ContentFile(File);
                try
                {
                    if (System.IO.File.Exists(path))
                    {
                        rows = Parse(System.IO.File.ReadAllText(path));
                        Console.WriteLine($"[ItemLentSpells] {rows.Count} spell(s) lent by worn items.");
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[ItemLentSpells] Could not read {File}: {ex.Message}");
                }
                _rows = rows;
            }
        }

        /// <summary>The rows of the file's text; those without an item or a spell are left out.</summary>
        public static List<(int Item, int Spell, int Grade)> Parse(string json)
        {
            var rows = new List<(int, int, int)>();
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("lent", out var list) || list.ValueKind != JsonValueKind.Array) return rows;
            foreach (var row in list.EnumerateArray())
            {
                int item = row.TryGetProperty("item", out var i) && i.TryGetInt32(out int iv) ? iv : 0;
                int spell = row.TryGetProperty("spell", out var s) && s.TryGetInt32(out int sv) ? sv : 0;
                int grade = row.TryGetProperty("grade", out var g) && g.TryGetInt32(out int gv) ? gv : 1;
                if (item > 0 && spell > 0) rows.Add((item, spell, Math.Max(1, grade)));
            }
            return rows;
        }
    }
}
