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
}

public sealed class SqlitePrizes : IWakfuPrizes
{
    private readonly string _connection;

    public SqlitePrizes(string connectionString)
    {
        _connection = connectionString;
        Run("CREATE TABLE IF NOT EXISTS WakfuPrizes (Id INTEGER PRIMARY KEY AUTOINCREMENT, Character INTEGER NOT NULL, Origin INTEGER NOT NULL, Source INTEGER NOT NULL, Kamas INTEGER NOT NULL, Experience INTEGER NOT NULL, Items TEXT NOT NULL)");
    }

    public IReadOnlyList<Prize> Of(long character)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = Command(db, "SELECT Id, Origin, Source, Kamas, Items, Experience FROM WakfuPrizes WHERE Character = $0 ORDER BY Id", character);
        using SqliteDataReader row = command.ExecuteReader();
        List<Prize> all = [];
        while (row.Read())
            all.Add(new Prize(row.GetInt64(0), character, (PrizeOrigin)row.GetInt32(1), row.GetInt32(2),
                [.. (JsonSerializer.Deserialize<int[][]>(row.GetString(4)) ?? []).Select(each => (each[0], each[1]))]) { Kamas = row.GetInt64(3), Experience = row.GetInt64(5) });
        return all;
    }

    public Prize Add(Prize prize)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = Inserting(db, prize);
        return prize with { Id = (long)command.WriteAndRead()! };
    }

    private static SqliteCommand Inserting(SqliteConnection db, Prize prize) =>
        Command(db, "INSERT INTO WakfuPrizes (Character, Origin, Source, Kamas, Items, Experience) VALUES ($0, $1, $2, $3, $4, $5) RETURNING Id",
            prize.CharacterId, (int)prize.Origin, prize.From, prize.Kamas, JsonSerializer.Serialize(prize.Items.Select(each => new[] { each.Item, each.Quantity })), prize.Experience);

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

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["CharacterRewardsRequest"] = (client, _) => TellAsync(client);
        handlers["PrizeRequest"] = (client, body) => PrizeRequest.Read(body) is var asked ? TakeAsync(client, each => asked.Prize.Length == 0 || each.Name == asked.Prize) : Task.CompletedTask;
        handlers["PrizesRequest"] = (client, body) =>
        {
            body.Long();
            HashSet<int> kinds = [.. Enumerable.Range(0, body.Int()).Select(_ => body.Int()).ToList()], origins = [.. Enumerable.Range(0, body.Int()).Select(_ => body.Int()).ToList()];
            return TakeAsync(client, each => (origins.Count == 0 || origins.Contains((int)each.Origin)) && (kinds.Count == 0 || (kinds.Contains((int)PrizeKind.Item) && each.Items.Count > 0)
                || (kinds.Contains((int)PrizeKind.Kamas) && each.Kamas > 0)));
        };
    }

    public Prize Add(long character, PrizeOrigin origin, int from, IReadOnlyList<(int Item, int Quantity)> things, long experience = 0) =>
        store.Add(new Prize(0, character, origin, from, things) { Experience = experience });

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

    public Task TellAsync(WakfuConnection client) => client.Character is { } character ? client.SendAsync(new PrizesWaiting(store.Of(character.Id))) : Task.CompletedTask;

    private async Task TakeAsync(WakfuConnection client, Func<Prize, bool> which)
    {
        if (client.Character is not { } character)
            return;
        foreach (Prize prize in store.Of(character.Id).Where(which))
        {
            store.Remove(prize.Id);
            log($"character {character.Id} takes prize {prize.Id}");
            foreach (var (item, quantity) in prize.Items)
                await items.GiveAsync(client, item, quantity);
            if (prize.Kamas > 0)
                await items.PayAsync(client, prize.Kamas);
            if (prize.Experience > 0)
                await EarnAsync(client, prize.Experience);
        }

        await TellAsync(client);
    }
}
