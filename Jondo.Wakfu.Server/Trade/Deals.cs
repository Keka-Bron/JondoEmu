using System.Text.Json;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Items;
using Microsoft.Data.Sqlite;

namespace Jondo.Wakfu.Server.Trade;

/// <summary>Something an account has in the market, or had.</summary>
/// <param name="Account">Whose it is.</param>
public abstract record Deal(long Uid, long Account)
{
    /// <summary>Whether it still counts: it is offered, or it has something for its owner to take.</summary>
    public bool Open { get; init; } = true;
}

/// <summary>Things that are for sale.</summary>
public sealed record Entry(long Uid, long Account, string Seller, OwnedItem Item, int AtFirst, long Price, MarketTime Time, long Expires) : Deal(Uid, Account)
{
    public int Left { get; init; } = AtFirst;
}

/// <summary>Things that somebody would buy; the kamas for them are already here.</summary>
public sealed record Offer(long Uid, long Account, string Buyer, MarketOfferRequest Wanted, long Expires) : Deal(Uid, Account)
{
    public int Left { get; init; } = Wanted.Quantity;
}

/// <summary>What has been sold: its kamas wait for the seller.</summary>
public sealed record Sale(long Uid, long Account, OwnedItem Item, int Quantity, long Price, long At) : Deal(Uid, Account);

/// <summary>What has been bought by an offer, and waits for whoever made it. Without an offer it was taken at once.</summary>
public sealed record Purchase(long Uid, long Account, long Offer, OwnedItem Item, int Quantity, long Price, long At) : Deal(Uid, Account);

public interface IWakfuDeals
{
    IReadOnlyList<Deal> All();

    /// <summary>Keeps some deals as they are now, all or none.</summary>
    void Save(params IReadOnlyList<Deal> deals);
}

/// <summary>The deals, each a row of its own, in the same database as the characters.</summary>
public sealed class SqliteDeals : IWakfuDeals
{
    private static readonly Dictionary<string, Type> Kinds = new[] { typeof(Entry), typeof(Offer), typeof(Sale), typeof(Purchase) }.ToDictionary(type => type.Name);

    private readonly string _connection;

    public SqliteDeals(string connectionString)
    {
        _connection = connectionString;
        using SqliteConnection db = Connect();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "CREATE TABLE IF NOT EXISTS WakfuDeals (Uid INTEGER PRIMARY KEY, Kind TEXT NOT NULL, Data TEXT NOT NULL)";
        command.ExecuteNonQuery();
    }

    public IReadOnlyList<Deal> All()
    {
        using SqliteConnection db = Connect();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "SELECT Kind, Data FROM WakfuDeals ORDER BY Uid";
        using SqliteDataReader row = command.ExecuteReader();
        List<Deal> deals = [];
        while (row.Read())
            if (Kinds.TryGetValue(row.GetString(0), out Type? kind) && JsonSerializer.Deserialize(row.GetString(1), kind) is Deal deal)
                deals.Add(deal);
        return deals;
    }

    public void Save(params IReadOnlyList<Deal> deals)
    {
        using SqliteConnection db = Connect();
        using SqliteTransaction all = db.BeginTransaction();
        foreach (Deal deal in deals)
        {
            using SqliteCommand command = db.CreateCommand();
            command.Transaction = all;
            command.CommandText = "INSERT OR REPLACE INTO WakfuDeals VALUES ($uid, $kind, $data)";
            command.Parameters.AddWithValue("$uid", deal.Uid);
            command.Parameters.AddWithValue("$kind", deal.GetType().Name);
            command.Parameters.AddWithValue("$data", JsonSerializer.Serialize(deal, deal.GetType()));
            command.ExecuteNonQuery();
        }

        all.Commit();
    }

    private SqliteConnection Connect()
    {
        var db = new SqliteConnection(_connection);
        db.Open();
        return db;
    }
}
