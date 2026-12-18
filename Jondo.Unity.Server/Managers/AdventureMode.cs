using System;
using System.Collections.Generic;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Managers
{
    /// <summary>
    /// La Source's adventure mode (client 3.8): which maps are in it and which grade their
    /// monsters stand at. Driven by the client's data alone, no per-group or per-dungeon grade.
    /// </summary>
    /// <remarks>
    /// <para>
    /// No protocol message says a fight is in adventure mode: the client reads it off the map's
    /// subarea, <c>SubAreaData.isEvolutive</c> (new in 3.8; <c>MapInfoUI.SetInfoFromSubarea</c>
    /// shows the adventure icon from it). In 3.8.2.5 the evolutive subareas are La Source's
    /// zones 1138-1148 (even), the adventure dungeon rooms 1156-1161 and the Zuhul quest
    /// terraces 1164; the advanced (normal) rooms 1139-1149 (odd), 1137, 1163 and 1165 are not.
    /// A 3.6 world has no such key, so nothing there is evolutive and this changes nothing.
    /// </para>
    /// <para>
    /// The adventure grade is the sixth: every La Source monster has five grades at levels
    /// 200-212 (220 for a boss), one per party size of the advanced mode, and a sixth at 25 (30
    /// for a boss) with the adventure spells (<c>spellGrades</c>) and the drops of level 40 or
    /// less. The client's bestiary takes a last grade numbered 6 as the adventure grade
    /// (<c>MonsterInfoWrapper.AdventureGrade</c>). Zuhul (8427) has six grades too, but his are
    /// the five quest versions (20-40) and the level-1600 final: a sixth grade above the first
    /// is no adventure grade, so the rule leaves him out by his own data.
    /// </para>
    /// <para>
    /// The level the monsters fight at (the strongest character's) is not decided here: the
    /// grade is the base the fight scales from (<see cref="AdventureScaling"/>).
    /// </para>
    /// </remarks>
    public static class AdventureMode
    {
        /// <summary>The number of the adventure grade, 1-based as the client counts them.</summary>
        public const int AdventureGrade = 6;

        private static volatile HashSet<int> _evolutive = new HashSet<int>();

        /// <summary>How many subareas the world marks evolutive; zero on a client before 3.8.</summary>
        public static int EvolutiveCount => _evolutive.Count;

        /// <summary>Reads the evolutive subareas from the world, with its log line.</summary>
        public static void Load(SqliteConnection connection)
        {
            var read = ReadEvolutive(connection);
            _evolutive = read;
            Console.WriteLine($"[AdventureMode] {read.Count} evolutive subarea(s): their monsters stand at their adventure grade.");
        }

        /// <summary>
        /// The subareas whose <c>SubAreaTemplates.Data</c> carries <c>isEvolutive</c> set (1 or
        /// true). Empty, never an error, for a world without the table or the key.
        /// </summary>
        internal static HashSet<int> ReadEvolutive(SqliteConnection connection)
        {
            var evolutive = new HashSet<int>();
            try
            {
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT Id, Data FROM SubAreaTemplates;";
                using var reader = command.ExecuteReader();
                while (reader.Read())
                {
                    if (reader.IsDBNull(1)) continue;
                    try
                    {
                        using var doc = JsonDocument.Parse(reader.GetString(1));
                        if (doc.RootElement.ValueKind == JsonValueKind.Object
                            && doc.RootElement.TryGetProperty("isEvolutive", out var flag)
                            && (flag.ValueKind == JsonValueKind.True
                                || (flag.ValueKind == JsonValueKind.Number && flag.TryGetInt32(out int on) && on != 0)))
                            evolutive.Add(reader.GetInt32(0));
                    }
                    catch (JsonException) { }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[AdventureMode] Could not read the subareas: {ex.Message}");
            }
            return evolutive;
        }

        /// <summary>Whether the client marks this subarea evolutive (adventure mode).</summary>
        public static bool IsEvolutive(int subarea) => _evolutive.Contains(subarea);

        /// <summary>Whether a map is in adventure mode: its subarea is evolutive.</summary>
        public static bool IsAdventureMap(long mapId)
            => MapManager.GetMapInfo(mapId) is { } info && IsEvolutive(info.SubAreaId);

        /// <summary>
        /// The 0-based index of a monster's adventure grade, or null when it has none: a sixth
        /// and last grade whose level is below its first's (see the remarks of the class).
        /// </summary>
        public static int? AdventureGradeIndex(MobSpawnManager.MonsterData? data)
        {
            var grades = data?.Grades;
            if (grades == null || grades.Count != AdventureGrade) return null;
            return grades[AdventureGrade - 1].Level < grades[0].Level ? AdventureGrade - 1 : null;
        }

        /// <summary>The same for a monster by its template id; null when the world does not have it.</summary>
        public static int? AdventureGradeIndex(int monsterId) => AdventureGradeIndex(MobSpawnManager.GetMonsterData(monsterId));

        /// <summary>
        /// The grade a monster stands at on that map when the map is in adventure mode and the
        /// monster has an adventure grade; null otherwise, for the map's ordinary rule.
        /// </summary>
        public static int? GradeOn(long mapId, MobSpawnManager.MonsterData? data)
            => data != null && IsAdventureMap(mapId) ? AdventureGradeIndex(data) : null;

        /// <summary>
        /// How many of a monster's grades follow the party size (<see cref="MonsterPartyGrades"/>):
        /// all of them but its adventure grade, which is the adventure mode's alone.
        /// </summary>
        public static int PartyGrades(MobSpawnManager.MonsterData data)
            => AdventureGradeIndex(data) ?? data.Grades.Count;
    }
}
