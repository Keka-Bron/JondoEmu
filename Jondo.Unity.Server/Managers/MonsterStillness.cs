using System;
using System.Collections.Generic;
using System.Text.Json;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// The monsters that never take a turn of their own, where a guide says so
    /// (content/monsters/still_monsters.json).
    /// </summary>
    /// <remarks>
    /// The small Llamas of «Quemadura celestial» (2048) are pushed over the board by the player and
    /// «une fois sur son glyphe, ne bougera plus du tout»: left to the monster AI they walked to the
    /// player and hit him, and no push could ever be planned. A still monster passes its turn at once.
    /// </remarks>
    public static class MonsterStillness
    {
        public const string File = "monsters/still_monsters.json";

        private static HashSet<int> _still;
        private static readonly object _gate = new object();

        /// <summary>Whether this monster template passes every turn without acting.</summary>
        public static bool Is(int monster)
        {
            if (monster <= 0) return false;
            Ensure();
            return _still.Contains(monster);
        }

        /// <summary>Reads the file again, for a content reload.</summary>
        public static void Reload()
        {
            lock (_gate) _still = null;
            Ensure();
        }

        private static void Ensure()
        {
            if (_still != null) return;
            lock (_gate)
            {
                if (_still != null) return;
                var still = new HashSet<int>();
                string path = Paths.ContentFile(File);
                try
                {
                    if (System.IO.File.Exists(path))
                    {
                        foreach (int monster in Parse(System.IO.File.ReadAllText(path))) still.Add(monster);
                        Console.WriteLine($"[Still] {still.Count} monster(s) that never act.");
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Still] Could not read {File}: {ex.Message}");
                }
                _still = still;
            }
        }

        /// <summary>The monster templates of the file's text; rows without a monster are left out.</summary>
        public static List<int> Parse(string json)
        {
            var rows = new List<int>();
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("still", out var list) || list.ValueKind != JsonValueKind.Array) return rows;
            foreach (var row in list.EnumerateArray())
            {
                if (row.TryGetProperty("monster", out var m) && m.TryGetInt32(out int mv) && mv > 0) rows.Add(mv);
            }
            return rows;
        }
    }
}
