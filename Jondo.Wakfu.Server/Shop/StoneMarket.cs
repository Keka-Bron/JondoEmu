using System.Text.Json;
using Jondo.Wakfu.Protocol.Messages;
using Microsoft.Data.Sqlite;

namespace Jondo.Wakfu.Server.Shop;

public sealed partial class ShopWallet
{
    internal int ServerId { get; set; }
    /// <summary>The most characters an account can have, bought places and all.</summary>
    internal const int MostSlots = 35;
    internal Func<int> BaseSlots { get; set; } = () => 5;
    /// <summary>Whoever is in the world with an account.</summary>
    internal Func<long, WakfuConnection?> Online { get; set; } = _ => null;
    internal Func<WakfuConnection, Task>? Notify { get; set; }

    internal (int Slots, int Vault, long Until) Benefits(long account)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT Slots,Vault,Until FROM ShopBenefits WHERE Account=$account";
        cmd.Parameters.AddWithValue("$account", account);
        using var row = cmd.ExecuteReader();
        return row.Read() ? (row.GetInt32(0), row.GetInt32(1), row.GetInt64(2)) : default;
    }

    private ShopReply? Stones(Session session, StoneQuery query)
    {
        if (query.Page is < 1 or > 10000 || query.Limit is < 1 or > 100) return null;
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.Parameters.AddWithValue("$account", session.Account);
        cmd.Parameters.AddWithValue("$id", query.Id);
        cmd.Parameters.AddWithValue("$price", query.Price);
        switch (query.Action)
        {
            case "Sell" when query.Price > 0 && query.Id > 0:
            case "Cancel" when query.Id > 0:
                cmd.CommandText = query.Action == "Sell"
                    ? "UPDATE ShopStones SET Price=$price,Listed=unixepoch() WHERE Id=$id AND Owner=$account AND Buyer IS NULL AND Price IS NULL"
                    : "UPDATE ShopStones SET Price=NULL,Listed=NULL WHERE Id=$id AND Owner=$account AND Buyer IS NULL AND Price IS NOT NULL";
                return new(cmd.ExecuteNonQuery() == 1, 0);
            case "List":
            case "ListBids":
                bool market = query.Action == "ListBids";
                string filter = market ? "Owner<>$account AND Price IS NOT NULL" :
                    query.Listed ? "Owner=$account AND Price IS NOT NULL" : "Owner=$account AND Price IS NULL";
                cmd.CommandText = $"SELECT Id,Quantity,Created,Price,Listed FROM ShopStones WHERE Buyer IS NULL AND {filter} ORDER BY Price,Listed,Id LIMIT $limit OFFSET $offset";
                cmd.Parameters.AddWithValue("$limit",market ? query.Limit : -1);
                cmd.Parameters.AddWithValue("$offset",market ? (query.Page-1)*query.Limit : 0);
                using (var rows = cmd.ExecuteReader())
                {
                    List<object> result = [];
                    while (rows.Read())
                        // The native cancel button compares account_id to the current account.
                        // Public bids never expose another player's account identifier.
                        result.Add(new { id = rows.GetInt64(0), account_id = market ? (long?)null : session.Account, ogrine_quantity = rows.GetInt32(1),
                            added_date = DateTimeOffset.FromUnixTimeSeconds(rows.GetInt64(2)),
                            selling_price = rows.IsDBNull(3) ? (long?)null : rows.GetInt64(3),
                            selling_server_id = rows.IsDBNull(3) ? (int?)null : ServerId,
                            selling_date = rows.IsDBNull(4) ? (DateTimeOffset?)null : DateTimeOffset.FromUnixTimeSeconds(rows.GetInt64(4)) });
                    return new(true, 0, JsonSerializer.Serialize(result));
                }
            case "GetRate":
                double Average(int hours)
                {
                    cmd.CommandText = $"SELECT COALESCE(AVG(Price),0) FROM ShopStones WHERE Sold>=unixepoch()-{hours*3600}";
                    return Convert.ToDouble(cmd.ExecuteScalar());
                }
                return new(true, 0, JsonSerializer.Serialize(new { avg_last_1h = Average(1), avg_last_1d = Average(24),
                    avg_last_7d = Average(168), avg_last_30d = Average(720) }));
            default: return null;
        }
    }

    internal async Task BuyAsync(WakfuConnection client, long id, long price)
    {
        if (client.Account is not { IsSimulated: false } account || client.Character?.AccountId != account.Id || !client.InWorld) return;
        var purchase = Purchase(account.Id, id, price);
        await client.SendAsync(new StonePurchased(id, purchase != null));
        if (purchase is not { } sale) return;
        await client.SendAsync(new PurseChanged(sale.Left));
        if (Online(sale.Seller) is { } seller) await seller.SendAsync(new PurseChanged(sale.Received));
    }

    private (long Seller, long Left, long Received)? Purchase(long buyer, long id, long price)
    {
        if (price <= 0 || id <= 0) return null;
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$buyer", buyer);
        cmd.Parameters.AddWithValue("$price", price);
        cmd.CommandText = """
            UPDATE ShopStones SET Buyer=$buyer,Sold=unixepoch()
            WHERE Id=$id AND Owner<>$buyer AND Price=$price AND Buyer IS NULL RETURNING Owner,Quantity
            """;
        long seller;
        int quantity;
        using (var row = cmd.ExecuteReader())
        {
            if (!row.Read()) return null;
            seller = row.GetInt64(0);
            quantity = row.GetInt32(1);
        }
        cmd.Parameters.AddWithValue("$seller", seller);
        cmd.Parameters.AddWithValue("$amount", quantity);
        cmd.CommandText = "UPDATE WakfuPurses SET Kamas=Kamas-$price WHERE AccountId=$buyer AND Kamas>=$price RETURNING Kamas";
        if (cmd.ExecuteScalar() is not long left) return null;
        cmd.CommandText = """
            INSERT INTO WakfuPurses(AccountId,Kamas) VALUES($seller,$price)
            ON CONFLICT(AccountId) DO UPDATE SET Kamas=Kamas+$price WHERE Kamas<=9223372036854775807-$price RETURNING Kamas
            """;
        if (cmd.ExecuteScalar() is not long received) return null;
        cmd.CommandText = """
            INSERT INTO ShopBalances(Account,Amount) VALUES($buyer,$amount)
            ON CONFLICT(Account) DO UPDATE SET Amount=Amount+$amount WHERE Amount+$amount<=10000000
            """;
        if (cmd.ExecuteNonQuery() != 1) return null;
        tx.Commit();
        return (seller, left, received);
    }
}
