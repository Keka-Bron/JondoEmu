using System.Text.Json;
using Jondo.Wakfu.Server.World;
using Microsoft.Data.Sqlite;

namespace Jondo.Wakfu.Server.Ladders;

public sealed partial class SqliteFeats : IWakfuFeats
{
    private readonly string _connection;

    public SqliteFeats(string connectionString)
    {
        _connection = connectionString;
        using SqliteConnection db = Open();
        using SqliteCommand command = Command(db, """
            CREATE TABLE IF NOT EXISTS WakfuOgrest (Day INTEGER NOT NULL, Character INTEGER NOT NULL, Score INTEGER NOT NULL,
                PRIMARY KEY (Day, Character)) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS WakfuFeats (Id INTEGER PRIMARY KEY AUTOINCREMENT, Dungeon INTEGER NOT NULL, Stasis INTEGER NOT NULL, At INTEGER NOT NULL,
                Turns INTEGER NOT NULL, BossTurns INTEGER NOT NULL, Members TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS WakfuOgrestRuns (Feat INTEGER PRIMARY KEY, Score INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS WakfuSeasonAwards (Character INTEGER NOT NULL, Dungeon INTEGER NOT NULL, Month INTEGER NOT NULL,
                PRIMARY KEY (Character, Dungeon, Month)) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS WakfuChestFeats (Feat INTEGER NOT NULL, Account INTEGER NOT NULL, PRIMARY KEY (Feat, Account)) WITHOUT ROWID;
            CREATE INDEX IF NOT EXISTS WakfuFeatsByDungeon ON WakfuFeats (Dungeon, At);
            CREATE TABLE IF NOT EXISTS WakfuFeatMembers (Feat INTEGER NOT NULL, Character INTEGER NOT NULL, PRIMARY KEY (Character, Feat)) WITHOUT ROWID;
            """);
        command.ExecuteNonQuery();
    }

    public IReadOnlyList<DungeonFeat> Of(int dungeon, DateTimeOffset from, DateTimeOffset until)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = Command(db, """
            SELECT Id, Stasis, At, Turns, BossTurns, Members, COALESCE(Score,0)
            FROM WakfuFeats LEFT JOIN WakfuOgrestRuns ON Feat = Id
            WHERE Dungeon = $0 AND At >= $1 AND At < $2 AND (Dungeon <> 131 OR Score > 0)
            ORDER BY Score DESC, CASE WHEN Score > 0 THEN At END, Stasis DESC, Turns, BossTurns, At, Id
            """, dungeon, from.ToUnixTimeMilliseconds(), until.ToUnixTimeMilliseconds());
        using SqliteDataReader row = command.ExecuteReader();
        List<DungeonFeat> all = [];
        while (row.Read())
            all.Add(new DungeonFeat(row.GetInt64(0), dungeon, row.GetInt32(1), DateTimeOffset.FromUnixTimeMilliseconds(row.GetInt64(2)), row.GetInt32(3), row.GetInt32(4),
                JsonSerializer.Deserialize<FeatMember[]>(row.GetString(5)) ?? []) { Score = row.GetInt64(6) });
        return all;
    }

    public IReadOnlyList<DungeonFeat> OfAccount(long account, DateTimeOffset from, DateTimeOffset until) =>
        Accounts("At >= $1 AND At < $2", account, from.ToUnixTimeMilliseconds(), until.ToUnixTimeMilliseconds());

    public IReadOnlyList<DungeonFeat> Uncounted(long account) =>
        Accounts("NOT EXISTS (SELECT 1 FROM WakfuChestFeats WHERE Feat = Id AND Account = $0)", account);

    private List<DungeonFeat> Accounts(string which, params object[] values)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = Command(db, $"""
            SELECT Id, Dungeon, Stasis, At, Turns, BossTurns, Members FROM WakfuFeats
            WHERE {which} AND EXISTS (SELECT 1 FROM json_each(Members) WHERE json_extract(value, '$.Account') = $0) ORDER BY Id
            """, values);
        using SqliteDataReader row = command.ExecuteReader();
        List<DungeonFeat> all = [];
        while (row.Read())
            all.Add(new DungeonFeat(row.GetInt64(0), row.GetInt32(1), row.GetInt32(2), DateTimeOffset.FromUnixTimeMilliseconds(row.GetInt64(3)), row.GetInt32(4), row.GetInt32(5),
                JsonSerializer.Deserialize<FeatMember[]>(row.GetString(6)) ?? []));
        return all;
    }

    public IReadOnlyDictionary<int, int> RecordsOf(long character)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = Command(db, "SELECT Dungeon, MAX(Stasis) FROM WakfuFeatMembers JOIN WakfuFeats ON Id = Feat WHERE Character = $0 GROUP BY Dungeon", character);
        using SqliteDataReader row = command.ExecuteReader();
        Dictionary<int, int> all = [];
        while (row.Read())
            all[row.GetInt32(0)] = row.GetInt32(1);
        return all;
    }

    public DungeonFeat Add(DungeonFeat feat)
    {
        using SqliteConnection db = Open();
        using SqliteTransaction all = db.BeginTransaction();
        using SqliteCommand command = Command(db, "INSERT INTO WakfuFeats (Dungeon, Stasis, At, Turns, BossTurns, Members) VALUES ($0, $1, $2, $3, $4, $5) RETURNING Id",
            feat.Dungeon, feat.Stasis, feat.At.ToUnixTimeMilliseconds(), feat.Turns, feat.BossTurns, JsonSerializer.Serialize(feat.Members));
        feat = feat with { Id = (long)command.ExecuteScalar()! };
        if (feat.Score > 0)
        {
            using var score = Command(db, "INSERT INTO WakfuOgrestRuns VALUES ($0,$1)", feat.Id, feat.Score);
            score.ExecuteNonQuery();
            if (feat.Dungeon == 131)                     // the bar of the month is of Ogrest alone
                RecordScores(db, [.. feat.Members.Select(m => m.Character)], feat.Score, feat.At);
        }
        foreach (FeatMember member in feat.Members)
        {
            using SqliteCommand link = Command(db, "INSERT INTO WakfuFeatMembers VALUES ($0, $1)", feat.Id, member.Character);
            link.ExecuteNonQuery();
        }

        all.Commit();
        return feat;
    }

    public IReadOnlyCollection<int> DoneBy(long character, DateTimeOffset from)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = Command(db,
            "SELECT DISTINCT Dungeon FROM WakfuFeatMembers JOIN WakfuFeats ON Id = Feat WHERE Character = $0 AND At >= $1", character, from.ToUnixTimeMilliseconds());
        using SqliteDataReader row = command.ExecuteReader();
        List<int> all = [];
        while (row.Read())
            all.Add(row.GetInt32(0));
        return all;
    }

    public IReadOnlyList<(int Dungeon, DateOnly Month)> Unpaid(long character, DateTimeOffset before)
    {
        using SqliteConnection db = Open();
        HashSet<(int, long)> paid = [];
        using (SqliteCommand marks = Command(db, "SELECT Dungeon, Month FROM WakfuSeasonAwards WHERE Character = $0", character))
        using (SqliteDataReader mark = marks.ExecuteReader())
            while (mark.Read())
                paid.Add((mark.GetInt32(0), mark.GetInt64(1)));
        using SqliteCommand command = Command(db, "SELECT f.Dungeon, f.At FROM WakfuFeatMembers m JOIN WakfuFeats f ON f.Id = m.Feat WHERE m.Character = $0 AND f.At < $1",
            character, before.ToUnixTimeMilliseconds());
        using SqliteDataReader row = command.ExecuteReader();
        HashSet<(int Dungeon, DateOnly Month)> pending = [];
        while (row.Read())
            if ((row.GetInt32(0), GameCalendar.Month(DateTimeOffset.FromUnixTimeMilliseconds(row.GetInt64(1)))) is var each && !paid.Contains((each.Item1, MarkOf(each.Item2))))
                pending.Add(each);
        return [.. pending.OrderBy(each => each.Month).ThenBy(each => each.Dungeon)];
    }

    /// <summary>The number that a month is marked by in the awards.</summary>
    internal static long MarkOf(DateOnly month) => new DateTimeOffset(month.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero).ToUnixTimeSeconds();

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(_connection);
        db.Open();
        return db;
    }

    private static SqliteCommand Command(SqliteConnection db, string text, params object[] values)
    {
        SqliteCommand command = db.CreateCommand();
        command.CommandText = text;
        for (int at = 0; at < values.Length; at++)
            command.Parameters.AddWithValue($"${at}", values[at]);
        return command;
    }
}
