using System.Collections.Concurrent;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// What a character's quests remember besides their objectives: the marks replies and fights leave (negative numbers
/// that begin with their quest's), the elements used, and how many of a counted objective are done.
/// </summary>
internal static class Dofus2QuestMemory
{
    private const string Mark = "mark", Tally = "count", Kinds = "kind", Start = "began";

    /// <summary>More than any monster's number: a kind beaten is kept as its objective times this, plus the monster.</summary>
    private const long KindsPerObjective = 1_000_000;

    private static readonly ConcurrentDictionary<long, ConcurrentDictionary<(string Kind, long Key), int>> _kept = new();

    public static bool Has(Dofus2Player player, long mark) => Of(player).ContainsKey((Mark, mark));

    public static void Remember(Dofus2Player player, long mark) => Set(player, Mark, mark, 1);

    /// <summary>Adds to an objective's tally and says what it comes to.</summary>
    public static int Add(Dofus2Player player, int objective, int more)
    {
        int now = Of(player).GetValueOrDefault((Tally, objective)) + more;
        Set(player, Tally, objective, now);
        return now;
    }

    /// <summary>For an objective that asks for one of each: whether that monster had not been beaten for it yet. It has now.</summary>
    public static bool IsNew(Dofus2Player player, int objective, int monster)
    {
        long key = objective * KindsPerObjective + monster;
        if (Of(player).ContainsKey((Kinds, key))) return false;
        Set(player, Kinds, key, 1);
        return true;
    }

    /// <summary>How many of a counted objective are done.</summary>
    public static int TallyOf(Dofus2Player player, int objective) => Of(player).GetValueOrDefault((Tally, objective));

    /// <summary>What time it is; the tests set their own.</summary>
    internal static Func<DateTimeOffset> Clock = () => DateTimeOffset.UtcNow;

    /// <summary>Notes that a quest begins now, for those that must be done within a time.</summary>
    public static void Began(Dofus2Player player, int quest) => Set(player, Start, quest, (int)Clock().ToUnixTimeSeconds());

    /// <summary>The seconds since a quest began; null when that was not noted.</summary>
    public static long? SecondsSince(Dofus2Player player, int quest) =>
        Of(player).TryGetValue((Start, quest), out int began) ? Clock().ToUnixTimeSeconds() - began : null;

    /// <summary>A quest begins, perhaps again: nothing of its last time counts.</summary>
    public static void Forget(Dofus2Player player, int quest)
    {
        var used = Dofus2QuestContent.Closers.Where(c => c.Quest == quest).SelectMany(c => c.Elements).Select(e => (long)e.Element).ToHashSet();
        foreach (var (kind, key) in Of(player).Keys.ToList())
        {
            bool its = kind == Tally ? Dofus2Quests.QuestOfObjective((int)key) == quest
                : kind == Kinds ? Dofus2Quests.QuestOfObjective((int)(key / KindsPerObjective)) == quest
                : kind == Start ? key == quest
                : used.Contains(key) || (key < 0 && OwnerOf(key) == quest);
            if (!its) continue;
            Of(player).TryRemove((kind, key), out _);
            Run("DELETE FROM Dofus2QuestMemory WHERE CharacterId = $c AND Kind = $k AND Key = $i;", player.Character.Id, kind, key, 0);
        }
    }

    /// <summary>A mark that is no element is minus its quest followed by a number of its own: the longest quest it starts with.</summary>
    private static int OwnerOf(long mark) => Enumerable.Range(1, 4).Reverse().Select(n => (-mark).ToString() is { } digits && digits.Length > n
        ? int.Parse(digits[..n]) : 0).FirstOrDefault(q => Dofus2QuestContent.Quests.Contains(q));

    /// <summary>For the tests: everything it holds, added up.</summary>
    internal static int CountOf(Dofus2Player player) => Of(player).Where(k => k.Key.Item1 != Start).Sum(k => k.Value);

    /// <summary>For the tests: read again from the database.</summary>
    internal static void Reload() => _kept.Clear();

    private static void Set(Dofus2Player player, string kind, long key, int count)
    {
        Of(player)[(kind, key)] = count;
        Run("INSERT INTO Dofus2QuestMemory (CharacterId, Kind, Key, Count) VALUES ($c, $k, $i, $n) " +
            "ON CONFLICT(CharacterId, Kind, Key) DO UPDATE SET Count = $n;", player.Character.Id, kind, key, count);
    }

    private static ConcurrentDictionary<(string, long), int> Of(Dofus2Player player) => _kept.GetOrAdd(player.Character.Id, Load);

    private static ConcurrentDictionary<(string, long), int> Load(long character)
    {
        var kept = new ConcurrentDictionary<(string, long), int>();
        using var connection = Connect();
        using var select = connection.CreateCommand();
        select.CommandText = "SELECT Kind, Key, Count FROM Dofus2QuestMemory WHERE CharacterId = $c;";
        select.Parameters.AddWithValue("$c", character);
        using var reader = select.ExecuteReader();
        while (reader.Read()) kept[(reader.GetString(0), reader.GetInt64(1))] = reader.GetInt32(2);
        return kept;
    }

    private static void Run(string sql, long character, string kind, long key, int count)
    {
        using var connection = Connect();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("$c", character);
        command.Parameters.AddWithValue("$k", kind);
        command.Parameters.AddWithValue("$i", key);
        command.Parameters.AddWithValue("$n", count);
        command.ExecuteNonQuery();
    }

    private static SqliteConnection Connect()
    {
        var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
        connection.Open();
        using var create = connection.CreateCommand();
        create.CommandText = "CREATE TABLE IF NOT EXISTS Dofus2QuestMemory (CharacterId INTEGER NOT NULL, Kind TEXT NOT NULL, " +
                             "Key INTEGER NOT NULL, Count INTEGER NOT NULL, PRIMARY KEY (CharacterId, Kind, Key));";
        create.ExecuteNonQuery();
        return connection;
    }
}
