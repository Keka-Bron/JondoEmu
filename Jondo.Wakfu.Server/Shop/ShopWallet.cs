using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;

namespace Jondo.Wakfu.Server.Shop;

/// <summary>Local test currency. The game connection, not an HTTP parameter, selects the recipient.</summary>
public sealed partial class ShopWallet
{
    /// <summary>The most Ogrines an account can have.</summary>
    internal const int Most = 10_000_000;

    private readonly string _connection;
    private readonly bool _simulateReloads;
    private readonly bool _ascension;

    /// <summary>Whether the seed of ascension is on sale and can be used, as it stands each time it is asked for.</summary>
    public Func<bool>? SellsSeeds { get; init; }
    internal bool Ascension => SellsSeeds?.Invoke() ?? _ascension;
    private readonly ConcurrentDictionary<string, Session> _sessions = new();
    private sealed record Session(WakfuConnection Client, long Account, long Visit, long Until)
    {
        public bool Authenticated => !Client.Lost && Client.InWorld && Until > DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
            && Client.Account is { IsSimulated: false } account && account.Id == Account;
        public bool Active => Authenticated && Client.ShopVisit == Visit;
    }

    public ShopWallet(string connection, bool simulateReloads = false, bool ascension = false)
    {
        _ascension = ascension;
        _connection = connection;
        _simulateReloads = simulateReloads;
        using var db = Open();
        using var schema = db.CreateCommand();
        schema.CommandText = """
            CREATE TABLE IF NOT EXISTS ShopStones(Id INTEGER PRIMARY KEY AUTOINCREMENT, Owner INTEGER NOT NULL, Created INTEGER DEFAULT(unixepoch()),
                Price INTEGER, Listed INTEGER, Buyer INTEGER, Sold INTEGER, Quantity INTEGER NOT NULL);
            CREATE INDEX IF NOT EXISTS ShopStonesPrice ON ShopStones(Price,Id) WHERE Buyer IS NULL;
            CREATE TABLE IF NOT EXISTS ShopSeeds(Account INTEGER NOT NULL, Ticket TEXT NOT NULL, UsedBy INTEGER, PRIMARY KEY(Account,Ticket));
            CREATE TABLE IF NOT EXISTS ShopSeedClaims(Account INTEGER NOT NULL, Ticket TEXT NOT NULL, PRIMARY KEY(Account,Ticket));
            CREATE TABLE IF NOT EXISTS ShopGifts(Id INTEGER PRIMARY KEY AUTOINCREMENT, Account INTEGER NOT NULL, Offer TEXT NOT NULL, Item INTEGER NOT NULL, Quantity INTEGER NOT NULL);
            CREATE INDEX IF NOT EXISTS ShopGiftsOf ON ShopGifts(Account);
            CREATE TABLE IF NOT EXISTS ShopBenefits(Account INTEGER PRIMARY KEY, Slots INTEGER DEFAULT 0, Vault INTEGER DEFAULT 0, Until INTEGER DEFAULT 0);
            CREATE TABLE IF NOT EXISTS ShopBalances(Account INTEGER PRIMARY KEY, Amount INTEGER NOT NULL CHECK(Amount BETWEEN 0 AND 10000000));
            CREATE TABLE IF NOT EXISTS ShopReceipts(Account INTEGER, Ticket TEXT, Offer TEXT, Character INTEGER,
                Price INTEGER, Created INTEGER DEFAULT (unixepoch()), PRIMARY KEY(Account,Ticket));
            CREATE UNIQUE INDEX IF NOT EXISTS FreeClaims ON ShopReceipts(Account,Offer) WHERE Price=0;
            CREATE TABLE IF NOT EXISTS ShopReloads(Account INTEGER, Ticket TEXT, Offer TEXT, Character INTEGER,
                Credit INTEGER, Created INTEGER DEFAULT (unixepoch()), PRIMARY KEY(Account,Ticket));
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

    /// <summary>The language of the client that the key was given to; null when it is nobody's.</summary>
    internal string? LanguageOf(string key) => _sessions.TryGetValue(key, out var session) ? session.Client.Language : null;

    internal int Credit(long account, int amount)
    {
        if (amount is < 0 or > Most) return -1;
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
        if (!ShopRequest.ValidKey(request.Key) || !_sessions.TryGetValue(request.Key, out var session) || !session.Authenticated)
            return null;
        // The native client requests its menu key just before LeaveWorld. It may read this account, never spend from a past visit.
        if (request.Stone == null && request.Offer == null && request.Order == null)
            return new(true, (int)Stock(session.Account).Ogrines, Ascension ? PreviewCatalog.SeedKey : null);
        if (!session.Active) return null;
        if (request.Stone != null)
            return session.Client.Character?.AccountId == session.Account && request.Offer == null && request.Order == null
                ? Stones(session, request.Stone) : null;
        if ((!Ascension && request.Offer == PreviewCatalog.SeedKey) || session.Client.Character is not { } hero || hero.AccountId != session.Account ||
            !Guid.TryParseExact(request.Order, "N", out var ticket) ||
            PreviewCatalog.Find(request.Offer) is not { Ogrines: int price } offer || (offer.Reload > 0 && !_simulateReloads))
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
        // A purse that is nearly full takes what still fits: refused, the client says that there was an error or opens the browser at its shop of the web.
        int bonus = Math.Clamp(Most - Math.Max(0, balance - price), 0, offer.Bonus);
        // Reloads are repeatable with a new ticket. Promotional giveaways stay once per account.
        bool reload = offer.Reload > 0;
        cmd.CommandText = reload ? "SELECT 1 FROM ShopReceipts WHERE Account=$account AND Ticket=$ticket"
            : "SELECT 1 FROM ShopReloads WHERE Account=$account AND Ticket=$ticket";
        if (cmd.ExecuteScalar() != null) return new(false, balance);
        cmd.Parameters.AddWithValue("$bonus", bonus);
        cmd.CommandText = reload ? """
            INSERT INTO ShopReloads(Account,Ticket,Offer,Character,Credit)
            VALUES($account,$ticket,$offer,$character,$bonus) ON CONFLICT DO NOTHING
            """ : """
            INSERT INTO ShopReceipts(Account,Ticket,Offer,Character,Price)
            VALUES($account,$ticket,$offer,$character,$price) ON CONFLICT DO NOTHING
            """;
        if (cmd.ExecuteNonQuery() == 0)
        {
            string table = reload ? "ShopReloads" : "ShopReceipts";
            cmd.CommandText = $"SELECT 1 FROM {table} WHERE Account=$account AND Ticket=$ticket AND Offer=$offer AND Character=$character";
            return new(cmd.ExecuteScalar() != null, balance);
        }
        if (balance < price || !session.Active || session.Client.Character?.Id != hero.Id) return new(false, balance);
        cmd.CommandText = """
            INSERT INTO ShopBalances(Account,Amount) VALUES($account,$bonus)
            ON CONFLICT(Account) DO UPDATE SET Amount=Amount-$price+$bonus
            """;
        cmd.ExecuteNonQuery();
        if (offer.Days + offer.Vault + offer.Slots > 0)
        {
            cmd.Parameters.AddWithValue("$slots", offer.Slots);
            cmd.Parameters.AddWithValue("$limit", MostSlots - BaseSlots());
            cmd.Parameters.AddWithValue("$vault", offer.Vault);
            cmd.Parameters.AddWithValue("$ms", offer.Days * 86400000L);
            cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            cmd.CommandText = "INSERT OR IGNORE INTO ShopBenefits(Account) VALUES($account)";
            cmd.ExecuteNonQuery();
            cmd.CommandText = """
                UPDATE ShopBenefits SET Slots=Slots+$slots, Vault=Vault+$vault,
                Until=CASE WHEN $ms=0 THEN Until ELSE max(Until,$now)+$ms END
                WHERE Account=$account AND Slots+$slots<=$limit AND Vault+$vault<=90
                """;
            if (cmd.ExecuteNonQuery() != 1) return new(false, balance);
        }
        cmd.CommandText = "INSERT INTO ShopStones(Owner,Quantity) VALUES($account,3000)";
        for (int i = 0; i < offer.Stones; i++) cmd.ExecuteNonQuery();
        if (offer == PreviewCatalog.Seed)
        {
            cmd.CommandText = "INSERT INTO ShopSeeds(Account,Ticket) VALUES($account,$ticket)";
            cmd.ExecuteNonQuery();
        }
        var contents = offer.Contents;
        if (contents.Length > 0)
        {
            var item = cmd.Parameters.Add("$item", SqliteType.Integer);
            var quantity = cmd.Parameters.Add("$quantity", SqliteType.Integer);
            cmd.CommandText = "INSERT INTO ShopGifts(Account,Offer,Item,Quantity) VALUES($account,$offer,$item,$quantity)";
            foreach (int[] each in contents)
            {
                (item.Value, quantity.Value) = (each[0], each[1]);
                cmd.ExecuteNonQuery();
            }
        }
        if (!session.Active || session.Client.Character?.Id != hero.Id) return new(false, balance);
        tx.Commit();
        if (Notify != null && (contents.Length > 0 || offer == PreviewCatalog.Seed)) _ = Notify(session.Client);
        return new(true, balance - price + bonus);
    }
}
