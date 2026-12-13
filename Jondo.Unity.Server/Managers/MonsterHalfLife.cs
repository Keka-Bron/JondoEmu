using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// Monsters whose fight is won once they are down to half their life, where a guide says so
    /// (content/monsters/half_life_ends.json).
    /// </summary>
    /// <remarks>
    /// Rathrosk's trial in «En las fauces del dragón»: «il suffit de le mettre à la moitié de ses PV»
    /// (Dofus pour les noobs). The client's data gives the monster no such end, so each row is written
    /// from its guide and the fight checks it at every change of turn
    /// (<see cref="FightInstance.EndsAtHalfLife"/>).
    /// </remarks>
    public static class MonsterHalfLife
    {
        public const string File = "monsters/half_life_ends.json";

        private static HashSet<int> _monsters;
        private static readonly object _gate = new object();

        /// <summary>Whether a fight against this monster template ends at half its life.</summary>
        public static bool Applies(int monster)
        {
            Ensure();
            return _monsters.Contains(monster);
        }

        /// <summary>Tells a new fight which of its monsters end it at half their life.</summary>
        public static void OnFightCreated(FightInstance fight)
        {
            foreach (var monster in fight.Rojo.Where(f => f.IsMonster).Select(f => f.MonsterId).Distinct())
                if (Applies(monster)) fight.EndsAtHalfLife.Add(monster);
        }

        /// <summary>Reads the file again, for a content reload.</summary>
        public static void Reload()
        {
            lock (_gate) _monsters = null;
            Ensure();
        }

        private static void Ensure()
        {
            if (_monsters != null) return;
            lock (_gate)
            {
                if (_monsters != null) return;
                var monsters = new HashSet<int>();
                string path = Paths.ContentFile(File);
                try
                {
                    if (System.IO.File.Exists(path))
                    {
                        foreach (int monster in Parse(System.IO.File.ReadAllText(path))) monsters.Add(monster);
                        Console.WriteLine($"[HalfLife] {monsters.Count} monster(s) whose fight ends at half their life.");
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[HalfLife] Could not read {File}: {ex.Message}");
                }
                _monsters = monsters;
            }
        }

        /// <summary>The monsters of the file's text; rows without a monster are left out.</summary>
        public static List<int> Parse(string json)
        {
            var rows = new List<int>();
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("monsters", out var list) || list.ValueKind != JsonValueKind.Array) return rows;
            foreach (var row in list.EnumerateArray())
            {
                int monster = row.TryGetProperty("monster", out var m) && m.TryGetInt32(out int mv) ? mv : 0;
                if (monster > 0) rows.Add(monster);
            }
            return rows;
        }
    }
}
