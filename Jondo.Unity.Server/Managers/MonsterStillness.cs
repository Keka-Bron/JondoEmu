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
    ///
    /// A row with "acts" casts what it has to and only never walks: the four wheels of «Ce qui a été»
    /// (2050) play the shell game on the same five cells from the first turn to the last, and with the
    /// 5 MP of their sheet they left them to stand beside the player.
    /// </remarks>
    public static class MonsterStillness
    {
        public const string File = "monsters/still_monsters.json";

        private static HashSet<int> _still;
        private static HashSet<int> _rooted;
        private static readonly object _gate = new object();

        /// <summary>Whether this monster template passes every turn without acting.</summary>
        public static bool Is(int monster)
        {
            if (monster <= 0) return false;
            Ensure();
            return _still.Contains(monster);
        }

        /// <summary>Whether this monster template plays its turns from the cell it stands on, its MP unspent.</summary>
        public static bool NeverWalks(int monster)
        {
            if (monster <= 0) return false;
            Ensure();
            return _rooted.Contains(monster);
        }

        /// <summary>
        /// The cell this fighter's turn starts on, for what sends back there (1099); -1, nowhere to go
        /// back to, for a monster that never takes a turn.
        /// </summary>
        public static int TurnStartOf(Jondo.Unity.World.Fights.Fighter who)
            => who.IsMonster && !who.IsBot && Is(who.MonsterId) ? -1 : who.CellId;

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
                var rooted = new HashSet<int>();
                string path = Paths.ContentFile(File);
                try
                {
                    if (System.IO.File.Exists(path))
                    {
                        string text = System.IO.File.ReadAllText(path);
                        foreach (int monster in Parse(text)) still.Add(monster);
                        foreach (int monster in Parse(text, acting: true)) rooted.Add(monster);
                        Console.WriteLine($"[Still] {still.Count} monster(s) that never act, {rooted.Count} that never walk.");
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Still] Could not read {File}: {ex.Message}");
                }
                _rooted = rooted;
                _still = still;
            }
        }

        /// <summary>
        /// The monster templates of the file's text that never act, or the ones that act and never
        /// walk; rows without a monster are left out.
        /// </summary>
        public static List<int> Parse(string json, bool acting = false)
        {
            var rows = new List<int>();
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("still", out var list) || list.ValueKind != JsonValueKind.Array) return rows;
            foreach (var row in list.EnumerateArray())
            {
                bool acts = row.TryGetProperty("acts", out var a) && a.ValueKind == JsonValueKind.True;
                if (acts == acting && row.TryGetProperty("monster", out var m) && m.TryGetInt32(out int mv) && mv > 0) rows.Add(mv);
            }
            return rows;
        }
    }
}
