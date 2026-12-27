using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Jondo.Wakfu.Server.Shop;

/// <summary>Local test currency. The game connection, not an HTTP parameter, selects the recipient.</summary>
public sealed class ShopWallet
{
    private readonly string _connection;
    private readonly ConcurrentDictionary<string, Session> _sessions = new();
    private sealed record Session(WakfuConnection Client, long Account, long Visit, long Until)
    {
        public bool Active => !Client.Lost && Client.InWorld && Until > DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
            && Client.Account is { IsSimulated: false } account && account.Id == Account && Client.ShopVisit == Visit;
    }

    public ShopWallet(string connection)
    {
        _connection = connection;
        using var db = Open();
        using var schema = db.CreateCommand();
        schema.CommandText = """
            CREATE TABLE IF NOT EXISTS ShopBalances(Account INTEGER PRIMARY KEY, Amount INTEGER NOT NULL CHECK(Amount BETWEEN 0 AND 10000000));
            CREATE TABLE IF NOT EXISTS ShopReceipts(Account INTEGER, Ticket TEXT, Offer TEXT, Character INTEGER,
                Price INTEGER, Created INTEGER DEFAULT (unixepoch()), PRIMARY KEY(Account,Ticket));
            CREATE UNIQUE INDEX IF NOT EXISTS FreeClaims ON ShopReceipts(Account,Offer) WHERE Price=0;
            """;
        schema.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(_connection);
        db.Open();
        return db;
    }

    internal string Issue(WakfuConnection client, long until)
    {
        foreach (var pair in _sessions)
            if (!pair.Value.Active || pair.Value.Client == client)
                _sessions.TryRemove(pair.Key, out _);
        string key = "pts-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        _sessions[key] = new(client, client.Account!.Id, client.ShopVisit, until);
        return key;
    }

    internal int Credit(long account, int amount)
    {
        if (amount is < 0 or > 10000000) return -1;
        using var db = Open();
        using var command = db.CreateCommand();
        command.CommandText = """
            INSERT INTO ShopBalances(Account,Amount) VALUES ($account,$amount)
            ON CONFLICT(Account) DO UPDATE SET Amount=Amount+$amount WHERE Amount+$amount<=10000000
            RETURNING Amount
            """;
        command.Parameters.AddWithValue("$account", account);
        command.Parameters.AddWithValue("$amount", amount);
        return command.ExecuteScalar() is long result ? (int)result : -1;
    }

    public ShopReply? Exchange(ShopRequest request)
    {
        if (!ShopRequest.ValidKey(request.Key) || !_sessions.TryGetValue(request.Key, out var session) || !session.Active)
            return null;
        if (request.Offer == null && request.Order == null)
            return new(true, Credit(session.Account, 0));
        if (session.Client.Character is not { } hero || hero.AccountId != session.Account ||
            !Guid.TryParseExact(request.Order, "N", out var ticket) ||
            PreviewCatalog.Find(request.Offer) is not { Item: > 0, Ogrines: int price } offer)
            return null;

        using var db = Open();
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.Parameters.AddWithValue("$account", session.Account);
        cmd.Parameters.AddWithValue("$ticket", ticket.ToString("N"));
        cmd.Parameters.AddWithValue("$offer", offer.Key);
        cmd.Parameters.AddWithValue("$character", hero.Id);
        cmd.Parameters.AddWithValue("$price", price);
        cmd.CommandText = "SELECT Amount FROM ShopBalances WHERE Account=$account";
        int balance = (int)(long)(cmd.ExecuteScalar() ?? 0L);
        cmd.CommandText = """
            INSERT INTO ShopReceipts(Account,Ticket,Offer,Character,Price)
            VALUES($account,$ticket,$offer,$character,$price) ON CONFLICT DO NOTHING
            """;
        if (cmd.ExecuteNonQuery() == 0)
        {
            cmd.CommandText = "SELECT 1 FROM ShopReceipts WHERE Account=$account AND Ticket=$ticket AND Offer=$offer AND Character=$character";
            return new(cmd.ExecuteScalar() != null, balance);
        }
        if (balance < price || !session.Active || session.Client.Character?.Id != hero.Id) return new(false, balance);
        cmd.CommandText = "UPDATE ShopBalances SET Amount=Amount-$price WHERE Account=$account";
        cmd.ExecuteNonQuery();
        cmd.Parameters.AddWithValue("$item", offer.Item);
        cmd.Parameters.AddWithValue("$items", JsonSerializer.Serialize(offer.Contents));
        cmd.CommandText = """
            INSERT INTO WakfuPrizes(Character,Origin,Source,Kamas,Items,Experience)
            VALUES($character,3,$item,0,$items,0)
            """;
        cmd.ExecuteNonQuery();
        tx.Commit();
        return new(true, balance - price);
    }
}
