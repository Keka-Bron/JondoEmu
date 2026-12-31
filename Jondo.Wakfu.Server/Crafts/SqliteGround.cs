using Jondo.Wakfu.Server.World;
using Microsoft.Data.Sqlite;

namespace Jondo.Wakfu.Server.Crafts;

/// <summary>What is not in the ground of a world as it was made: a wild plant that has been taken, or one that somebody has sown.</summary>
/// <param name="Sown">Whether somebody has sown it; if not, it is what grew there by itself.</param>
/// <param name="GrowsAt">When it goes to its next step.</param>
/// <param name="Rolled">Whether it has had its chance of coming up rare.</param>
public sealed record KeptGrowth(int Kind, Place Place, bool Sown, int Step, DateTimeOffset GrowsAt, bool Rolled);

/// <summary>The plants and the trees of the worlds that everybody shares, from one day to the next: only what is not as it was made.</summary>
public interface IWakfuGround
{
    IReadOnlyList<KeptGrowth> Of(long world);

    /// <summary>Writes down some of them and forgets others, all of a world, at once.</summary>
    void Save(IReadOnlyCollection<KeptGrowth> kept, IReadOnlyCollection<KeptGrowth> forgotten);
}

public sealed class SqliteGround : IWakfuGround
{
    private readonly string _connection;

    public SqliteGround(string connectionString)
    {
        _connection = connectionString;
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS WakfuGround (World INTEGER NOT NULL, X INTEGER NOT NULL, Y INTEGER NOT NULL, Sown INTEGER NOT NULL, Kind INTEGER NOT NULL,
                Altitude INTEGER NOT NULL, Step INTEGER NOT NULL, GrowsAt INTEGER NOT NULL, Rolled INTEGER NOT NULL, PRIMARY KEY (World, X, Y, Sown))
            """;
        command.ExecuteNonQuery();
    }

    public IReadOnlyList<KeptGrowth> Of(long world)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "SELECT X, Y, Sown, Kind, Altitude, Step, GrowsAt, Rolled FROM WakfuGround WHERE World = $world";
        command.Parameters.AddWithValue("$world", world);
        using SqliteDataReader row = command.ExecuteReader();
        List<KeptGrowth> all = [];
        while (row.Read())
            all.Add(new KeptGrowth(row.GetInt32(3), new Place(world, row.GetInt32(0), row.GetInt32(1), row.GetInt16(4)), row.GetBoolean(2), row.GetInt32(5), new DateTimeOffset(row.GetInt64(6), TimeSpan.Zero), row.GetBoolean(7)));
        return all;
    }

    public void Save(IReadOnlyCollection<KeptGrowth> kept, IReadOnlyCollection<KeptGrowth> forgotten)
    {
        if (kept.Count + forgotten.Count == 0)
            return;
        using SqliteConnection db = Open();
        using SqliteTransaction all = db.BeginTransaction();
        foreach (KeptGrowth one in forgotten)
            Run(db, all, one, "DELETE FROM WakfuGround WHERE World = $world AND X = $x AND Y = $y AND Sown = $sown");
        foreach (KeptGrowth one in kept)
            Run(db, all, one, "INSERT OR REPLACE INTO WakfuGround (World, X, Y, Sown, Kind, Altitude, Step, GrowsAt, Rolled) VALUES ($world, $x, $y, $sown, $kind, $altitude, $step, $at, $rolled)");
        all.Commit();
    }

    private static void Run(SqliteConnection db, SqliteTransaction all, KeptGrowth one, string what)
    {
        using SqliteCommand command = db.CreateCommand();
        (command.Transaction, command.CommandText) = (all, what);
        foreach (var (name, value) in new (string, object)[]
        {
            ("$world", one.Place.World), ("$x", one.Place.X), ("$y", one.Place.Y), ("$sown", one.Sown), ("$kind", one.Kind), ("$altitude", one.Place.Altitude), ("$step", one.Step),
            ("$at", one.GrowsAt.UtcTicks), ("$rolled", one.Rolled),
        })
            command.Parameters.AddWithValue(name, value);
        command.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(_connection);
        db.Open();
        return db;
    }
}
