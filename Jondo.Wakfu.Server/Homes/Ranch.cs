using System.Text.Json;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.World;
using Microsoft.Data.Sqlite;

namespace Jondo.Wakfu.Server.Homes;

/// <summary>A creature that somebody breeds.</summary>
public sealed record Creature(long Uid, int Kind, DateTimeOffset Born, string Name)
{
    /// <summary>The ranch it is in; null in the reserve.</summary>
    public int? Ranch { get; init; }

    public int X { get; init; }

    public int Y { get; init; }

    public bool Alive { get; init; } = true;

    /// <summary>When the cycle it is in began, for one that is in a ranch.</summary>
    public DateTimeOffset Since { get; init; }

    /// <summary>How much of its cycle one of the reserve had lived when it came there: it goes on from there in its next paddock.</summary>
    public TimeSpan Grown { get; init; }

    /// <summary>How many cycles it has lived.</summary>
    public int Cycles { get; init; }

    /// <summary>What was kept before <see cref="Ranch.Visited"/>: how many cycles since its owner last came.</summary>
    public int Alone { get; init; }

    /// <summary>Whether somebody has looked after it in this cycle in a way that it likes.</summary>
    public bool Cared { get; init; }

    /// <summary>What has been done with it in this cycle, by the labels of the client.</summary>
    public IReadOnlyList<int> Done { get; init; } = [];

    /// <summary>Whether it needs a wash, as it does once it has eaten.</summary>
    public bool Dirty { get; init; }

    /// <summary>How it felt in the last cycle, from 0 to <see cref="WellBeing.Best"/>; null before the first one ends.</summary>
    public int? Mood { get; init; }

    public Dictionary<int, int> Gave { get; init; } = [];
}

/// <summary>A building that somebody has put in a ranch.</summary>
public sealed record PlacedBuilding(long Uid, int Kind, int Sector, bool Joined, int Turn, int X, int Y)
{
    public int Supply { get; init; } = -1;

    public int Quantity { get; init; }
}

/// <summary>Something that grows in a ranch, or that lies there.</summary>
/// <param name="Rolled">Whether it has had its chance of coming up rare.</param>
public sealed record RanchGrowth(int Kind, int Step, int X, int Y, DateTimeOffset GrowsAt, bool Planted, bool Rolled = false);

/// <summary>One of the ranches of an account, as it is.</summary>
public sealed record Ranch
{
    public List<PlacedBuilding> Buildings { get; init; } = [];
    public List<int> Bridges { get; init; } = [];
    public List<RanchReward> Rewards { get; init; } = [];
    public List<RanchGrowth> Growing { get; init; } = [];

    /// <summary>When weeds and rocks last came to it; null when nobody has been there.</summary>
    public DateTimeOffset? Littered { get; set; }

    /// <summary>When its owner was last in it; null for one kept from before this was.</summary>
    public DateTimeOffset? Visited { get; set; }
}

/// <summary>All that an account has to do with ranches.</summary>
public sealed record RanchBook(long Account)
{
    public List<Creature> Creatures { get; init; } = [];
    public List<CreatureMemory> Gone { get; init; } = [];
    public List<int> Known { get; init; } = [];
    public Dictionary<int, Ranch> Ranches { get; init; } = [];

    /// <summary>Where its character was when it went into a ranch.</summary>
    public Place? Outside { get; set; }
}

public interface IWakfuRanches
{
    RanchBook Of(long account);

    void Save(RanchBook book);
}

public sealed class SqliteRanches : IWakfuRanches
{
    private readonly string _connection;

    public SqliteRanches(string connectionString)
    {
        _connection = connectionString;
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "CREATE TABLE IF NOT EXISTS WakfuRanches (Account INTEGER PRIMARY KEY, Data TEXT NOT NULL)";
        command.ExecuteNonQuery();
    }

    public RanchBook Of(long account)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "SELECT Data FROM WakfuRanches WHERE Account = $account";
        command.Parameters.AddWithValue("$account", account);
        return command.ExecuteScalar() is string data && JsonSerializer.Deserialize<RanchBook>(data) is { } book ? book : new RanchBook(account);
    }

    public void Save(RanchBook book)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "INSERT OR REPLACE INTO WakfuRanches VALUES ($account, $data)";
        command.Parameters.AddWithValue("$account", book.Account);
        command.Parameters.AddWithValue("$data", JsonSerializer.Serialize(book));
        command.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(_connection);
        db.Open();
        return db;
    }
}
