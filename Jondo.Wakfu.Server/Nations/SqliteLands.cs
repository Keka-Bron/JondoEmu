using System.Collections.Immutable;
using System.Globalization;
using Jondo.Wakfu.Protocol.Messages;
using Microsoft.Data.Sqlite;

namespace Jondo.Wakfu.Server.Nations;

/// <summary>A challenge a territory has bought.</summary>
/// <param name="Chosen">Whether it comes up.</param>
public sealed record BoughtChallenge(int Id, DateTimeOffset Since, bool Chosen);

/// <summary>A change of weather a territory has bought.</summary>
public sealed record BoughtClimate(int Id, DateTimeOffset Since);

/// <summary>How a territory is run, whichever its nation is.</summary>
/// <param name="Protector">The number of who looks after it.</param>
public sealed record Land(int Protector)
{
    /// <summary>The least and the most that the client lets it take of what is put in the market, and what it takes until somebody says so.</summary>
    public const float LeastTax = 0.05f, MostTax = 0.7f;

    /// <summary>As many kamas as the client lets one have.</summary>
    public const long MostKamas = 1_000_000_000;

    public long Kamas { get; init; }

    public ImmutableSortedDictionary<LandFund, long> Funds { get; init; } =
        ImmutableSortedDictionary<LandFund, long>.Empty.Add(LandFund.Challenges, 0).Add(LandFund.Climate, 0).Add(LandFund.Species, 0);

    public float Tax { get; init; } = LeastTax;

    /// <summary>How many of its wishes came true when somebody was last there; null when nobody has been.</summary>
    public int? Granted { get; init; }

    public ImmutableList<BoughtChallenge> Challenges { get; init; } = [];

    /// <summary>Only one lasts at a time.</summary>
    public BoughtClimate? Climate { get; init; }

    /// <summary>The families of monsters and the kinds of resources that are protected in it.</summary>
    public ImmutableSortedSet<int> Monsters { get; init; } = [];
    public ImmutableSortedSet<int> Resources { get; init; } = [];

    /// <summary>With so much less of what is kept for something; null when there is not so much.</summary>
    public Land? Spend(LandFund fund, long amount) => amount >= 0 && Funds[fund] >= amount ? this with { Funds = Funds.SetItem(fund, Funds[fund] - amount) } : null;
}

/// <summary>How the territories are run.</summary>
public interface IWakfuLands
{
    /// <summary>Null when nobody has done anything with it yet.</summary>
    Land? Find(int protector);

    Dictionary<int, DateTimeOffset> RareTimers(int protector);
    long SaveLiving(long world, string pack);
    void RemoveLiving(long id);
    List<(long Id, string Pack)> Living(long world);
    void RecordRare(int protector, int breed, DateTimeOffset next);

    /// <summary>What an offering of the world has been given so far, by item.</summary>
    Dictionary<int, int> OfferedTo(long element);
    void Offer(long element, int item, int quantity);
    void EmptyOffering(long element);

    /// <summary>Keeps some of them, all or none.</summary>
    void Save(params IReadOnlyCollection<Land> lands);
}

public sealed class SqliteLands : IWakfuLands
{
    private readonly string _connection;

    public SqliteLands(string connectionString)
    {
        _connection = connectionString;
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS WakfuLivingRares (Id INTEGER PRIMARY KEY AUTOINCREMENT, World INTEGER NOT NULL, Pack TEXT NOT NULL);
            CREATE INDEX IF NOT EXISTS WakfuLivingWorld ON WakfuLivingRares(World);
            CREATE TABLE IF NOT EXISTS WakfuRareTimers (
                Protector INTEGER NOT NULL, Breed INTEGER NOT NULL, NextUtc INTEGER NOT NULL,
                PRIMARY KEY (Protector, Breed));
            CREATE TABLE IF NOT EXISTS WakfuOfferings (Element INTEGER NOT NULL, Item INTEGER NOT NULL, Quantity INTEGER NOT NULL, PRIMARY KEY (Element, Item)) WITHOUT ROWID;
            CREATE TABLE IF NOT EXISTS WakfuLands (Protector INTEGER PRIMARY KEY, Kamas INTEGER NOT NULL, ForChallenges INTEGER NOT NULL, ForClimate INTEGER NOT NULL, ForSpecies INTEGER NOT NULL,
                Tax REAL NOT NULL, Granted INTEGER, Challenges TEXT NOT NULL, Monsters TEXT NOT NULL, Resources TEXT NOT NULL, Climate INTEGER, ClimateSince INTEGER)
            """;
        command.ExecuteNonQuery();
        command.CommandText = "SELECT COUNT(*) FROM pragma_table_info('WakfuLands') WHERE name = 'Climate'";
        if ((long)command.ExecuteScalar()! != 0)
            return;
        command.CommandText = "ALTER TABLE WakfuLands ADD COLUMN Climate INTEGER; ALTER TABLE WakfuLands ADD COLUMN ClimateSince INTEGER";
        command.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(_connection);
        db.Open();
        return db;
    }

    public Dictionary<int, DateTimeOffset> RareTimers(int protector)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "SELECT Breed, NextUtc FROM WakfuRareTimers WHERE Protector = $protector";
        command.Parameters.AddWithValue("$protector", protector);
        using SqliteDataReader row = command.ExecuteReader();
        Dictionary<int, DateTimeOffset> timers = [];
        while (row.Read())
            timers[row.GetInt32(0)] = new DateTimeOffset(row.GetInt64(1), TimeSpan.Zero);
        return timers;
    }

    public Dictionary<int, int> OfferedTo(long element)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "SELECT Item, Quantity FROM WakfuOfferings WHERE Element = $element";
        command.Parameters.AddWithValue("$element", element);
        using SqliteDataReader row = command.ExecuteReader();
        Dictionary<int, int> given = [];
        while (row.Read())
            given[row.GetInt32(0)] = row.GetInt32(1);
        return given;
    }

    public void Offer(long element, int item, int quantity)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "INSERT INTO WakfuOfferings VALUES ($element, $item, $quantity) ON CONFLICT (Element, Item) DO UPDATE SET Quantity = Quantity + $quantity";
        command.Parameters.AddWithValue("$element", element);
        command.Parameters.AddWithValue("$item", item);
        command.Parameters.AddWithValue("$quantity", quantity);
        command.ExecuteNonQuery();
    }

    public void EmptyOffering(long element)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "DELETE FROM WakfuOfferings WHERE Element = $element";
        command.Parameters.AddWithValue("$element", element);
        command.ExecuteNonQuery();
    }

    public long SaveLiving(long world, string pack)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "INSERT INTO WakfuLivingRares(World,Pack) VALUES($w,$p) RETURNING Id";
        cmd.Parameters.AddWithValue("$w", world);
        cmd.Parameters.AddWithValue("$p", pack);
        return (long)cmd.ExecuteScalar()!;
    }

    public void RemoveLiving(long id)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "DELETE FROM WakfuLivingRares WHERE Id=$id";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    public List<(long Id, string Pack)> Living(long world)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT Id,Pack FROM WakfuLivingRares WHERE World=$w";
        cmd.Parameters.AddWithValue("$w", world);
        using var reader = cmd.ExecuteReader();
        List<(long, string)> result = [];
        while (reader.Read()) result.Add((reader.GetInt64(0), reader.GetString(1)));
        return result;
    }

    public void RecordRare(int protector, int breed, DateTimeOffset next)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = """
            INSERT INTO WakfuRareTimers (Protector, Breed, NextUtc) VALUES ($protector, $breed, $next)
            ON CONFLICT(Protector, Breed) DO UPDATE SET NextUtc = MAX(NextUtc, excluded.NextUtc)
            """;
        command.Parameters.AddWithValue("$protector", protector);
        command.Parameters.AddWithValue("$breed", breed);
        command.Parameters.AddWithValue("$next", next.UtcTicks);
        command.ExecuteNonQuery();
    }

    public Land? Find(int protector)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "SELECT Kamas, ForChallenges, ForClimate, ForSpecies, Tax, Granted, Challenges, Monsters, Resources, Climate, ClimateSince FROM WakfuLands WHERE Protector = $protector";
        command.Parameters.AddWithValue("$protector", protector);
        using SqliteDataReader row = command.ExecuteReader();
        if (!row.Read())
            return null;
        var land = new Land(protector);
        return land with
        {
            Kamas = row.GetInt64(0),
            Funds = land.Funds.SetItem(LandFund.Challenges, row.GetInt64(1)).SetItem(LandFund.Climate, row.GetInt64(2)).SetItem(LandFund.Species, row.GetInt64(3)),
            Tax = row.GetFloat(4), Granted = row.IsDBNull(5) ? null : row.GetInt32(5),
            Challenges = [.. Words(row.GetString(6)).Select(each => each.Split(':')).Select(each => new BoughtChallenge(Number(each[0]), DateTimeOffset.FromUnixTimeSeconds(long.Parse(each[1], CultureInfo.InvariantCulture)), each[2] == "1"))],
            Monsters = [.. Words(row.GetString(7)).Select(Number)], Resources = [.. Words(row.GetString(8)).Select(Number)],
            Climate = row.IsDBNull(9) ? null : new BoughtClimate(row.GetInt32(9), DateTimeOffset.FromUnixTimeSeconds(row.GetInt64(10))),
        };
    }

    private static string[] Words(string text) => text.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    private static int Number(string text) => int.Parse(text, CultureInfo.InvariantCulture);

    public void Save(params IReadOnlyCollection<Land> lands)
    {
        using SqliteConnection db = Open();
        using SqliteTransaction all = db.BeginTransaction();
        foreach (Land land in lands)
        {
            using SqliteCommand command = db.CreateCommand();
            command.CommandText = "INSERT OR REPLACE INTO WakfuLands VALUES ($protector, $kamas, $challenges, $climate, $species, $tax, $granted, $bought, $monsters, $resources, $climateBought, $climateSince)";
            foreach (var (name, value) in new (string, object)[]
            {
                ("$protector", land.Protector), ("$kamas", land.Kamas), ("$challenges", land.Funds[LandFund.Challenges]), ("$climate", land.Funds[LandFund.Climate]), ("$species", land.Funds[LandFund.Species]),
                ("$tax", land.Tax), ("$granted", land.Granted ?? (object)DBNull.Value),
                ("$bought", string.Join(' ', land.Challenges.Select(each => $"{each.Id}:{each.Since.ToUnixTimeSeconds()}:{(each.Chosen ? 1 : 0)}"))),
                ("$monsters", string.Join(' ', land.Monsters)), ("$resources", string.Join(' ', land.Resources)),
                ("$climateBought", land.Climate?.Id ?? (object)DBNull.Value), ("$climateSince", land.Climate?.Since.ToUnixTimeSeconds() ?? (object)DBNull.Value),
            })
                command.Parameters.AddWithValue(name, value);
            command.ExecuteNonQuery();
        }

        all.Commit();
    }
}
