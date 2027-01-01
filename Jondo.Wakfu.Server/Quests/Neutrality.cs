using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Microsoft.Data.Sqlite;

namespace Jondo.Wakfu.Server.Quests;

public sealed partial class SqliteQuests
{
    // Master Bossowl quotes these prices on pages 4128 and 4129.
    internal static int NeutralityFee(int level) => level switch
    {
        <= 50 => 5_000,
        <= 100 => 25_000,
        <= 150 => 50_000,
        _ => 100_000,
    };

    public long? Renounce(WakfuCharacter citizen, long started, long now)
    {
        if (citizen.Nation == 0)
            return null;
        using SqliteConnection db = Open();
        using SqliteTransaction transaction = db.BeginTransaction();
        using SqliteCommand command = db.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$id", citizen.Id);
        command.Parameters.AddWithValue("$account", citizen.AccountId);
        command.Parameters.AddWithValue("$nation", citizen.Nation);
        command.Parameters.AddWithValue("$xp", citizen.Experience);
        command.Parameters.AddWithValue("$fee", NeutralityFee(Experience.LevelAt(citizen.Experience)));
        command.Parameters.AddWithValue("$started", started);
        command.Parameters.AddWithValue("$now", now);

        // A duplicate confirmation cannot debit the account or consume a later offer.
        command.CommandText = """
            UPDATE WakfuCharacters SET Nation = 0
            WHERE Id = $id AND AccountId = $account AND Nation = $nation AND Experience = $xp
            """;
        if (command.ExecuteNonQuery() != 1)
            return null;
        command.CommandText = """
            UPDATE WakfuQuests SET Log = json_set(Log, '$.Finished."1323"', $now, '$.Goals[#]', 2440)
            WHERE Owner = $id AND json_extract(Log, '$.Started."1323"') = $started
                AND json_extract(Log, '$.Finished."1323"') IS NULL
            """;
        if (command.ExecuteNonQuery() != 1)
            return null;
        command.CommandText = """
            UPDATE WakfuPurses SET Kamas = Kamas - $fee
            WHERE AccountId = $account AND Kamas >= $fee RETURNING Kamas
            """;
        if (command.ExecuteScalar() is not long remaining)
            return null;
        command.CommandText = """
            DELETE FROM WakfuCitizens WHERE Character = $id;
            DELETE FROM WakfuOrbs WHERE Character = $id;
            UPDATE WakfuMerits SET Record = json_set(Record, '$.Merit', 0, '$.Nation', 0)
            WHERE Character = $id;
            """;
        command.ExecuteNonQuery();
        transaction.Commit();
        return remaining;
    }
}

public sealed partial class QuestHandler
{
    internal async Task<bool> RenounceAsync(WakfuConnection client)
    {
        if (client.Character is not { Nation: > 0 } citizen || client.Quests is not { } journal
            || Book?.Quests.GetValueOrDefault(1323) is not { } quest
            || !journal.Started.TryGetValue(1323, out long started) || journal.Finished.ContainsKey(1323)
            || journal.Goals.Contains(2440) || store.Renounce(citizen, started, Now) is not long balance)
            return false;

        client.Change(was => was.Id == citizen.Id ? was with { Nation = 0 } : null);
        journal.Goals.Add(2440);
        await client.SendAsync(new PurseChanged(balance));
        await client.SendAsync(new QuestGoalDone(citizen.Id, 2440));
        await FinishAsync(client, quest);
        return true;
    }
}
