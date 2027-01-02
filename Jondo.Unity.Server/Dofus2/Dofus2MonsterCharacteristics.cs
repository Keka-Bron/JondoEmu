using System.Text.Json;
using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// What a monster's blows are raised by. The 2.x client gives its monsters a level, a life and resistances, and the same
/// few dice to those of level 20 and of level 200: what told them apart was the server's. INFERRED: the characteristics
/// the same monster has in the world base, brought to the level it has in the 2.x. The guides of those years give the
/// life some blows take, and these come out at it (Dofus2MonsterMindTests). For those that are gone from the base, one
/// and a half a level: what the same guides' figures for the Kitsous and the Tanukui San, which are, come to.
/// </summary>
internal sealed record Dofus2MonsterCharacteristics(int Level, int Strength, int Intelligence, int Chance, int Agility)
{
    private const double PerLevel = 1.5;

    /// <summary>It is not in the world base: these are of its level and nothing else.</summary>
    public bool Guessed { get; init; }

    public static int OfLevel(int level) => (int)(PerLevel * Capped(level));

    /// <summary>A boss's level of hundreds is a warning to whoever meets it: its characteristics stop where a character's do.</summary>
    private const int HighestLevel = 200;

    /// <summary>A characteristic of thousands is not one to hit with: it makes sure of some spell of the later versions.</summary>
    private const int Most = 1500;

    private const int LowestToCompare = 10;

    private static int Capped(int level) => Math.Clamp(level, 1, HighestLevel);

    /// <summary>Those of a grade of that level, from the same monster's own grades in the world base.</summary>
    public static Dofus2MonsterCharacteristics At(IReadOnlyList<Dofus2MonsterCharacteristics> own, int grade, int level)
    {
        if (own.Count == 0)
        {
            int all = OfLevel(level);
            return new(level, all, all, all, all) { Guessed = true };
        }
        var one = own[Math.Clamp(grade, 0, own.Count - 1)];
        // The summons come in grades of level 1, 2, 3... in both: theirs are not by the level. Nor does one that changed
        // its level altogether keep its proportions.
        double share = one.Level < LowestToCompare ? 1 : Math.Clamp((double)Capped(level) / Capped(one.Level), 0.25, 1.5);
        int Brought(int value) => Math.Min(Most, (int)Math.Round(value * share));
        return new(level, Brought(one.Strength), Brought(one.Intelligence), Brought(one.Chance), Brought(one.Agility));
    }

    /// <summary>The characteristics of each grade of the world base's monsters.</summary>
    public static Dictionary<int, List<Dofus2MonsterCharacteristics>> Read()
    {
        var all = new Dictionary<int, List<Dofus2MonsterCharacteristics>>();
        try
        {
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT Id, Grades FROM Monsters WHERE Grades IS NOT NULL AND Grades <> ''";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                using var json = JsonDocument.Parse(reader.GetString(1));
                if (!json.RootElement.TryGetProperty("Array", out var grades)) continue;
                all[reader.GetInt32(0)] = [.. grades.EnumerateArray().Select(g =>
                {
                    int Of(string name) => g.TryGetProperty(name, out var found) && found.TryGetInt32(out int value) ? Math.Max(0, value) : 0;
                    return new Dofus2MonsterCharacteristics(Of("level"), Of("strength"), Of("intelligence"), Of("chance"), Of("agility"));
                })];
            }
        }
        catch (SqliteException error)
        {
            Dofus2Log.Warn("2.x monsters", $"no characteristics for the monsters: {error.Message}");
        }
        return all;
    }
}
