using System.Text.Json;
using System.Text.Json.Serialization;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;
using Microsoft.Data.Sqlite;

namespace Jondo.Wakfu.Server.Homes;

/// <summary>A building of a haven world, where its first cell is.</summary>
/// <param name="Kind">What it is now; it changes when it is finished and when it is raised.</param>
/// <param name="Since">When it began to be that.</param>
public sealed record HavenBuilding(long Uid, int Kind, int X, int Y, DateTimeOffset Since)
{
    /// <summary>The item its front is made with; 0 for its own.</summary>
    public int Skin { get; init; }

    [JsonIgnore]
    public HavenBuildingSheet Sheet => new(Uid, Kind, Skin, Since.ToUnixTimeMilliseconds(), X, Y);
}

/// <summary>The haven world of a guild as it is now; every change makes another.</summary>
public sealed record HavenWorld(long Guild)
{
    /// <summary>The land that can be bought, in quarters of a square, and how much the client lets a world store.</summary>
    public const int FirstX = -6, LastX = 5, FirstY = -18, LastY = -7, MostResources = 50_000_000;

    /// <summary>How the client says where one comes in, where the way out is, and who runs the world and what takes items at its gate.</summary>
    public static readonly Place Arrival = new(0, 0, -33, 0), Exit = new(0, 0, -32, 0), Clerk = new(0, 0, -52, 0), Collector = new(0, -1, -52, 0);

    /// <summary>The bridge to the land, at the lower edge of what can be bought. Its pieces are the client's, and so is where they go: they fit no other way.</summary>
    private static readonly IReadOnlyList<HavenPlot> Bridge =
    [
        new(-1, -3, HavenGround.Sea, HavenGround.NumberOf(2, 8), HavenGround.Sea, HavenGround.NumberOf(2, 9)),
        new(0, -3, HavenGround.NumberOf(2, 16), HavenGround.Sea, HavenGround.NumberOf(2, 17), HavenGround.Sea),
        new(-1, -2, HavenGround.Sea, HavenGround.NumberOf(2, 10), HavenGround.Sea, HavenGround.Sea),
        new(0, -2, HavenGround.NumberOf(2, 18), HavenGround.Sea, HavenGround.Sea, HavenGround.Sea),
    ];

    /// <summary>Ours: a new world has four squares of grass over the bridge and a guild hall, done, on them.</summary>
    private static readonly (int X, int Y)[] FirstLand = [(-1, -5), (0, -5), (-1, -4), (0, -4)];
    private const int FirstHall = 246, FirstHallX = -9, FirstHallY = -90;

    /// <summary>The grass that a square is made of when it is bought.</summary>
    public const int Grass = 0;

    /// <summary>What it has stored to build with.</summary>
    public int Resources { get; init; }

    /// <summary>Whether only its guild goes in.</summary>
    public bool GuildOnly { get; init; }

    public long LastUid { get; init; }

    /// <summary>The squares that have been bought.</summary>
    public IReadOnlyList<HavenPlot> Land { get; init; } = [];
    public IReadOnlyList<HavenBuilding> Buildings { get; init; } = [];

    [JsonIgnore]
    public IEnumerable<HavenPlot> Plots => Land.Concat(Bridge);

    /// <summary>The number of its world, which is how the client knows whose it is.</summary>
    [JsonIgnore]
    public long World => WorldOf(Guild);

    public static long WorldOf(long guild) => -guild;

    /// <summary>The guild whose haven world a world is; null for all the others.</summary>
    public static long? GuildOf(long world) => world < 0 ? -world : null;

    public static bool IsOne(long world) => GuildOf(world) is not null;

    public static HavenWorld New(long guild, DateTimeOffset now) => new(guild)
    {
        LastUid = 1,
        Land = [.. FirstLand.Select(square => PlotOfGrass(square.X, square.Y))],
        Buildings = [new HavenBuilding(1, FirstHall, FirstHallX, FirstHallY, now)],
    };

    public static HavenPlot PlotOfGrass(int x, int y) => new(x, y, Grass, Grass, Grass, Grass);

    public HavenBuilding? Building(long uid) => Buildings.FirstOrDefault(building => building.Uid == uid);

    /// <summary>The kind of ground of a quarter of a square.</summary>
    public int GroundAt(int x, int y)
    {
        (int X, int Y) square = (x >> 1, y >> 1);
        return Plots.FirstOrDefault(plot => (plot.X, plot.Y) == square) is not { } there ? HavenGround.Sea
            : (x & 1, y & 1) switch { (0, 0) => there.UpperLeft, (1, 0) => there.UpperRight, (0, 1) => there.LowerLeft, _ => there.LowerRight };
    }

    public HavenWorld With(HavenPlot plot) => this with { Land = [.. Land.Where(each => (each.X, each.Y) != (plot.X, plot.Y)), plot] };

    public HavenWorld With(HavenBuilding building) => this with
    {
        Buildings = [.. Buildings.Where(each => each.Uid != building.Uid), building], LastUid = Math.Max(LastUid, building.Uid),
    };

    public HavenWorld Without(long building) => this with { Buildings = [.. Buildings.Where(each => each.Uid != building)] };
}

public interface IWakfuHavenWorlds
{
    IReadOnlyList<HavenWorld> All();

    void Save(HavenWorld world);

    void Delete(long guild);
}

/// <summary>The haven worlds, each a row of its own, in the same database as the characters.</summary>
public sealed class SqliteHavenWorlds : IWakfuHavenWorlds
{
    private readonly string _connection;

    public SqliteHavenWorlds(string connectionString)
    {
        _connection = connectionString;
        Run("CREATE TABLE IF NOT EXISTS WakfuHavenWorlds (Guild INTEGER PRIMARY KEY, Data TEXT NOT NULL)");
    }

    public IReadOnlyList<HavenWorld> All()
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "SELECT Data FROM WakfuHavenWorlds ORDER BY Guild";
        using SqliteDataReader row = command.ExecuteReader();
        List<HavenWorld> worlds = [];
        while (row.Read())
            if (JsonSerializer.Deserialize<HavenWorld>(row.GetString(0)) is { } world)
                worlds.Add(world);
        return worlds;
    }

    public void Save(HavenWorld world) => Run("INSERT OR REPLACE INTO WakfuHavenWorlds VALUES ($guild, $data)", ("$guild", world.Guild), ("$data", JsonSerializer.Serialize(world)));

    public void Delete(long guild) => Run("DELETE FROM WakfuHavenWorlds WHERE Guild = $guild", ("$guild", guild));

    private void Run(string text, params (string Name, object Value)[] values)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = text;
        foreach (var (name, value) in values)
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
