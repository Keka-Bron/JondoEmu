using Jondo.Wakfu.Server.Data;
using System.Text.Json;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.Items;
using Microsoft.Data.Sqlite;

namespace Jondo.Wakfu.Server.Prizes;

public interface IWakfuPrizes
{
    IReadOnlyList<Prize> Of(long character);

    /// <returns>The same with the number it is kept by.</returns>
    Prize Add(Prize prize);

    /// <summary>Gives a character what it has got for a dungeon in a month, which may be nothing; false when it already had been.</summary>
    bool GrantSeason(Prize prize, DateOnly month);

    /// <summary>Whether that has been done.</summary>
    bool HasSeason(long character, int dungeon, DateOnly month);

    /// <summary>Counts a run for an account with the chests it gives.</summary>
    /// <returns>Those with their numbers; none when it was counted before.</returns>
    IReadOnlyList<Prize> GrantChests(long feat, long account, IReadOnlyList<Prize> won);

    void Remove(long id);

    /// <summary>Leaves of a prize what has not been taken yet.</summary>
    void Leave(Prize rest);
}

public sealed class SqlitePrizes : IWakfuPrizes
{
    private readonly string _connection;

    public SqlitePrizes(string connectionString)
    {
        _connection = connectionString;
        Run("CREATE TABLE IF NOT EXISTS WakfuPrizes (Id INTEGER PRIMARY KEY AUTOINCREMENT, Character INTEGER NOT NULL, Origin INTEGER NOT NULL, Source INTEGER NOT NULL, Kamas INTEGER NOT NULL, Experience INTEGER NOT NULL, Items TEXT NOT NULL)");
        foreach (string part in new[] { "Merit", "Orbs" })
        {
            using SqliteConnection db = Open();
            using SqliteCommand known = Command(db, "SELECT 1 FROM pragma_table_info('WakfuPrizes') WHERE name = $0", part);
            if (known.ExecuteScalar() is null)
                Run($"ALTER TABLE WakfuPrizes ADD COLUMN {part} INTEGER NOT NULL DEFAULT 0");
        }
    }

    public IReadOnlyList<Prize> Of(long character)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = Command(db, "SELECT Id, Origin, Source, Kamas, Items, Experience, Merit, Orbs FROM WakfuPrizes WHERE Character = $0 ORDER BY Id", character);
        using SqliteDataReader row = command.ExecuteReader();
        List<Prize> all = [];
        while (row.Read())
            all.Add(new Prize(row.GetInt64(0), character, (PrizeOrigin)row.GetInt32(1), row.GetInt32(2),
                [.. (JsonSerializer.Deserialize<int[][]>(row.GetString(4)) ?? []).Select(each => (each[0], each[1]))]) { Kamas = row.GetInt64(3), Experience = row.GetInt64(5), Merit = row.GetInt64(6), Orbs = row.GetInt64(7) });
        return all;
    }

    public Prize Add(Prize prize)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = Inserting(db, prize);
        return prize with { Id = (long)command.WriteAndRead()! };
    }

    private static SqliteCommand Inserting(SqliteConnection db, Prize prize) =>
        Command(db, "INSERT INTO WakfuPrizes (Character, Origin, Source, Kamas, Items, Experience, Merit, Orbs) VALUES ($0, $1, $2, $3, $4, $5, $6, $7) RETURNING Id",
            prize.CharacterId, (int)prize.Origin, prize.From, prize.Kamas, JsonSerializer.Serialize(prize.Items.Select(each => new[] { each.Item, each.Quantity })), prize.Experience, prize.Merit, prize.Orbs);

    public bool HasSeason(long character, int dungeon, DateOnly month)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = Command(db, "SELECT 1 FROM WakfuSeasonAwards WHERE Character = $0 AND Dungeon = $1 AND Month = $2", character, dungeon, Ladders.SqliteFeats.MarkOf(month));
        return command.ExecuteScalar() is not null;
    }

    public IReadOnlyList<Prize> GrantChests(long feat, long account, IReadOnlyList<Prize> won)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var mark = Command(db, "INSERT OR IGNORE INTO WakfuChestFeats VALUES ($0, $1)", feat, account);
        mark.Transaction = transaction;
        if (mark.ExecuteNonQuery() != 1)
            return [];
        List<Prize> kept = [];
        foreach (Prize prize in won)
        {
            using SqliteCommand grant = Inserting(db, prize);
            grant.Transaction = transaction;
            kept.Add(prize with { Id = (long)grant.ExecuteScalar()! });
        }

        transaction.Commit();
        return kept;
    }

    public bool GrantSeason(Prize prize, DateOnly month)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var mark = Command(db, "INSERT OR IGNORE INTO WakfuSeasonAwards VALUES ($0, $1, $2)",
            prize.CharacterId, prize.From, Ladders.SqliteFeats.MarkOf(month));
        mark.Transaction = transaction;
        if (mark.ExecuteNonQuery() != 1)
            return false;
        if (prize.Items.Count > 0)
        {
            using SqliteCommand grant = Inserting(db, prize);
            grant.Transaction = transaction;
            grant.ExecuteScalar();
        }

        transaction.Commit();
        return true;
    }

    public void Remove(long id) => Run("DELETE FROM WakfuPrizes WHERE Id = $0", id);

    public void Leave(Prize rest) => Run("UPDATE WakfuPrizes SET Kamas = $1, Items = $2, Experience = $3, Merit = $4, Orbs = $5 WHERE Id = $0",
        rest.Id, rest.Kamas, JsonSerializer.Serialize(rest.Items.Select(each => new[] { each.Item, each.Quantity })), rest.Experience, rest.Merit, rest.Orbs);

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(_connection);
        db.Open();
        return db;
    }

    private void Run(string text, params object[] values)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = Command(db, text, values);
        command.ExecuteNonQuery();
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

/// <summary>What waits for a player until it takes it: that of the battles, for one.</summary>
public sealed class PrizeHandler(IWakfuPrizes store, ItemHandler items, Action<string> log)
{
    /// <summary>Gives a player experience.</summary>
    public Func<WakfuConnection, long, Task> EarnAsync { get; set; } = (_, _) => Task.CompletedTask;

    /// <summary>Makes a player worth more among those who fight others.</summary>
    public Func<WakfuConnection, long, Task> HonourAsync { get; set; } = (_, _) => Task.CompletedTask;

    /// <summary>Tells who comes to play, and has something waiting, the key that shows it: the client only has a button for it when it has that of the shop.</summary>
    public Task TellKeyAsync(WakfuConnection client) =>
        client is { Greeted: false, IsSimulated: false, Character: { } character } && store.Of(character.Id).Count > 0
            ? StaffCommands.SayAsync(client, Texts.RewardsKey(client.Language)) : Task.CompletedTask;

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["CharacterRewardsRequest"] = (client, _) => TellAsync(client);
        handlers["PrizeRequest"] = (client, body) => PrizeRequest.Read(body) is var asked ? TakeAsync(client, (prize, _, name) => (asked.Prize.Length == 0 || prize.Name == asked.Prize) && (asked.Part.Length == 0 || name == asked.Part)) : Task.CompletedTask;
        handlers["PrizesRequest"] = (client, body) =>
        {
            body.Long();
            HashSet<int> kinds = [.. Enumerable.Range(0, body.Int()).Select(_ => body.Int()).ToList()], origins = [.. Enumerable.Range(0, body.Int()).Select(_ => body.Int()).ToList()];
            return TakeAsync(client, (prize, kind, _) => (origins.Count == 0 || origins.Contains((int)prize.Origin)) && (kinds.Count == 0 || kinds.Contains((int)kind)));
        };
    }

    public Prize Add(Prize prize) => store.Add(prize);

    /// <summary>Puts prizes at once in the bags of the character of a player, or of the heroes with it.</summary>
    public async Task DeliverAsync(WakfuConnection client, IEnumerable<Prize> prizes)
    {
        foreach (Prize prize in prizes)
        {
            store.Remove(prize.Id);                      // first: whatever fails, it is not given twice
            foreach (var (item, quantity) in prize.Items)
                await items.GiveToAsync(client, prize.CharacterId, item, quantity);
        }
    }

    internal Shop.ShopWallet? Seeds { get; set; }
    public Task TellAsync(WakfuConnection client) => client.Character is { } character
        ? client.SendAsync(new PrizesWaiting([.. store.Of(character.Id), .. Seeds?.PendingSeeds(client) ?? []]))
        : Task.CompletedTask;

    /// <param name="which">Of a prize, whether that of its parts is wanted: what it is and how it is called.</param>
    private async Task TakeAsync(WakfuConnection client, Func<Prize, PrizeKind, string, bool> which)
    {
        if (client.Character is not { } character)
            return;
        if (Seeds is { } wallet && client.Account is { } account && character.AccountId == account.Id)
        {
            int claimed = 0;
            foreach (var seed in wallet.PendingSeeds(client).Where(p => which(p, PrizeKind.Item, p.NameOf(0))))
                if (wallet.ClaimSeed(account.Id, seed.Id)) claimed++;
            if (claimed > 0)
            {
                await client.SendAsync(new AccountItemChanged(new AccountItemChange(Shop.ShopWallet.SeedIcon, claimed)));
                await StaffCommands.SayAsync(client, $"Graine(s) d’ascension récupérée(s) : {claimed}. Inventaire > Objets du compte (Graine de Wakfuli). Tapez .ascension sur le personnage à faire progresser.");
            }
        }
        foreach (Prize prize in store.Of(character.Id))
        {
            var things = prize.Items.Select((each, at) => (each, Wanted: which(prize, PrizeKind.Item, prize.NameOf(at)))).ToLookup(each => each.Wanted, each => each.each);
            long kamas = prize.Kamas > 0 && which(prize, PrizeKind.Kamas, prize.NameOf(prize.Items.Count)) ? prize.Kamas : 0;
            long experience = prize.Experience > 0 && which(prize, PrizeKind.Experience, prize.NameOf(prize.Items.Count + 1)) ? prize.Experience : 0;
            long merit = prize.Merit > 0 && which(prize, PrizeKind.Merit, prize.NameOf(prize.Items.Count + 2)) ? prize.Merit : 0;
            long orbs = prize.Orbs > 0 && which(prize, PrizeKind.GloryOrbs, prize.NameOf(prize.Items.Count + 3)) ? prize.Orbs : 0;
            if (!things[true].Any() && kamas == 0 && experience == 0 && merit == 0 && orbs == 0)
                continue;
            Prize rest = prize with { Items = [.. things[false]], Kamas = prize.Kamas - kamas, Experience = prize.Experience - experience, Merit = prize.Merit - merit, Orbs = prize.Orbs - orbs };
            if (rest.IsEmpty)
                store.Remove(prize.Id);
            else
                store.Leave(rest);
            log($"character {character.Id} takes prize {prize.Id}");
            foreach (var (item, quantity) in things[true])
                await items.GiveAsync(client, item, quantity);
            if (kamas > 0)
                await items.PayAsync(client, kamas);
            if (experience > 0)
                await EarnAsync(client, experience);
            if (merit > 0)
                await HonourAsync(client, merit);
            if (orbs > 0)
                await items.GiveAsync(client, Pacts.Merit.Orb, (int)orbs);
        }

        await TellAsync(client);
    }
}
