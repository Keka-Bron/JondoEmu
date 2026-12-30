using System.Globalization;
using Microsoft.Data.Sqlite;

namespace Jondo.Wakfu.Server.Builds;

/// <summary>The builds, in the same database as the characters.</summary>
public sealed class SqliteBuilds : IWakfuBuilds
{
    private readonly string _connection;

    public SqliteBuilds(string connectionString)
    {
        _connection = connectionString;
        Run(
            """
            CREATE TABLE IF NOT EXISTS WakfuBuilds (
                Owner INTEGER NOT NULL,
                Build INTEGER NOT NULL,
                Name TEXT NOT NULL,
                Level INTEGER NOT NULL,
                Icon INTEGER NOT NULL,
                Worn TEXT NOT NULL,
                Active TEXT,
                Passive TEXT,
                Mechanic INTEGER NOT NULL,
                Points TEXT NOT NULL,
                InUse INTEGER NOT NULL DEFAULT 0,
                PRIMARY KEY (Owner, Build));
            CREATE TABLE IF NOT EXISTS WakfuCopiedBuilds (Owner INTEGER PRIMARY KEY);
            """);
        foreach (string later in new[] { "Fixed", "Before" })
            if (!Has(later))
                Run($"ALTER TABLE WakfuBuilds ADD COLUMN {later} INTEGER NOT NULL DEFAULT 0");
    }

    private bool Has(string column)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM pragma_table_info('WakfuBuilds') WHERE name = $column";
        command.Parameters.AddWithValue("$column", column);
        return (long)command.ExecuteScalar()! > 0;
    }

    public (IReadOnlyList<Build> Builds, int InUse) Of(long characterId)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "SELECT Build, Name, Level, Icon, Worn, Active, Passive, Mechanic, Points, InUse, Fixed FROM WakfuBuilds WHERE Owner = $owner ORDER BY Build";
        command.Parameters.AddWithValue("$owner", characterId);
        using SqliteDataReader row = command.ExecuteReader();
        List<Build> builds = [];
        int inUse = 0;
        while (row.Read())
        {
            builds.Add(new Build(row.GetInt32(0), row.GetString(1))
            {
                Level = row.GetInt32(2), Icon = row.GetInt32(3), Worn = Pairs(row.GetString(4)).ToDictionary(pair => (int)pair.Key, pair => pair.Value),
                Active = row.IsDBNull(5) ? null : Many(row.GetString(5)), Passive = row.IsDBNull(6) ? null : Many(row.GetString(6)),
                Mechanic = row.GetInt32(7), Points = Pairs(row.GetString(8)).ToDictionary(pair => (int)pair.Key, pair => (int)pair.Value),
                IsFixed = row.GetBoolean(10),
            });
            if (row.GetBoolean(9))
                inUse = builds[^1].Index;
        }

        return (builds, inUse);
    }

    public void Save(long characterId, Build build)
    {
        using var db = Open();
        Save(db, null, characterId, build);
    }

    internal static void Save(SqliteConnection db, SqliteTransaction? tx, long characterId, Build build) => Run(db, tx,
        """
        INSERT INTO WakfuBuilds (Owner, Build, Name, Level, Icon, Worn, Active, Passive, Mechanic, Points, Fixed)
        VALUES ($owner, $build, $name, $level, $icon, $worn, $active, $passive, $mechanic, $points, $fixed)
        ON CONFLICT (Owner, Build) DO UPDATE SET Name = $name, Level = $level, Icon = $icon, Worn = $worn, Active = $active,
            Passive = $passive, Mechanic = $mechanic, Points = $points, Fixed = $fixed
        """,
        ("$owner", characterId), ("$build", build.Index), ("$name", build.Name), ("$level", build.Level), ("$icon", build.Icon),
        ("$worn", string.Join(',', build.Worn.Select(each => Invariant($"{each.Key}:{each.Value}")))),
        ("$active", build.Active is { } active ? string.Join(',', active) : null), ("$passive", build.Passive is { } passive ? string.Join(',', passive) : null),
        ("$fixed", build.IsFixed), ("$mechanic", build.Mechanic), ("$points", string.Join(',', build.Points.Select(each => Invariant($"{each.Key}:{each.Value}")))));

    public void Delete(long characterId, int index) =>
        Run("DELETE FROM WakfuBuilds WHERE Owner = $owner AND Build = $build", ("$owner", characterId), ("$build", index));

    public void Use(long characterId, int index) =>
        Run("UPDATE WakfuBuilds SET InUse = (Build = $build) WHERE Owner = $owner", ("$owner", characterId), ("$build", index));

    public int? Before(long characterId)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "SELECT Build FROM WakfuBuilds WHERE Owner = $owner AND Before";
        command.Parameters.AddWithValue("$owner", characterId);
        return command.ExecuteScalar() is long index ? (int)index : null;
    }

    public void Remember(long characterId, int? index) =>
        Run("UPDATE WakfuBuilds SET Before = (Build = $build) WHERE Owner = $owner", ("$owner", characterId), ("$build", index ?? -1));

    public bool MarkCopied(long characterId) => Run("INSERT OR IGNORE INTO WakfuCopiedBuilds VALUES ($owner)", ("$owner", characterId)) > 0;

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    private static int[] Many(string text) => [.. text.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(each => int.Parse(each, CultureInfo.InvariantCulture))];

    private static IEnumerable<KeyValuePair<long, long>> Pairs(string text) =>
        text.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(each => each.Split(':'))
            .Select(each => KeyValuePair.Create(long.Parse(each[0], CultureInfo.InvariantCulture), long.Parse(each[1], CultureInfo.InvariantCulture)));

    private int Run(string text, params (string Name, object? Value)[] values)
    {
        using SqliteConnection db = Open();
        return Run(db, null, text, values);
    }

    private static int Run(SqliteConnection db, SqliteTransaction? tx, string text, params (string Name, object? Value)[] values)
    {
        using SqliteCommand command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = text;
        foreach (var (name, value) in values)
            command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        return command.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(_connection);
        db.Open();
        return db;
    }
}
