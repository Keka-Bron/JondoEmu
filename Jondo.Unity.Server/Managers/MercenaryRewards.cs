using System;
using System.Linq;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Managers;

internal static class MercenaryRewards
{
    internal const int Bonus = 30;
    private static readonly TimeZoneInfo Paris = TimeZoneInfo.FindSystemTimeZoneById("Europe/Paris");

    internal static bool Active(long character, long map) =>
        Parties.Of(character) is { } party && DungeonManager.OfRoom(map) is { } dungeon &&
        Matchmaking.Mercenary(party.Id, character, dungeon.Id);

    internal static int Chest(int level) => level switch
    {
        < 1 or > 200 => 0,
        200 => 34294,
        _ => 34284 + (level - 1) / 20
    };

    internal static bool IsChest(int item) => item is >= 34284 and <= 34294;

    internal static bool Resource(TravelData.ChoiceOption option, out int item)
    {
        item = 0;
        return option.RewardType == 4 && option.RewardValue?.Split(',') is [var gid, "1"]
            && int.TryParse(gid, out item) && item > 0;
    }

    // Reopening the same stack must not reroll the three options.
    internal static TravelData.Choice? Offer(int item, long uid, int count, TravelData.Choice choice)
    {
        if (!IsChest(item) || choice.Id != item - 34185 || count <= 0) return null;
        var options = choice.Options.Where(o => Resource(o, out _)).DistinctBy(o => o.RewardValue).ToArray();
        if (options.Length < 3) return null;
        var random = new Random(unchecked(uid.GetHashCode() * 397 ^ count));
        random.Shuffle(options);
        return choice with { Options = options.Take(3).ToArray() };
    }

    internal static int Finish(long character, DungeonManager.Dungeon dungeon)
    {
        int item = Chest(dungeon.OptimalLevel);
        if (item == 0 || Parties.Of(character) is not { } party ||
            !Matchmaking.Mercenary(party.Id, character, dungeon.Id, finish: true) ||
            TravelData.ChoiceOf(item - 34185) is not { } choice || Offer(item, 1, 1, choice) == null ||
            DatabaseManager.GetItemTemplateType(item) != 172) return 0;
        return SpendSlot(character) ? item : 0;
    }

    // Tuesday 07:00 in France, including both daylight-saving transitions.
    internal static int Week(DateTimeOffset now)
    {
        var day = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, Paris).DateTime.AddHours(-7));
        return day.DayNumber - ((int)day.DayOfWeek + 5) % 7;
    }

    internal static bool SpendSlot(long character)
    {
        try
        {
            using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            return SpendSlot(db, character, DateTimeOffset.UtcNow);
        }
        catch (SqliteException error)
        {
            Console.WriteLine($"[Matchmaking] Cannot record weekly chest for {character}: {error.SqliteErrorCode}");
            return false;
        }
    }

    internal static bool SpendSlot(SqliteConnection db, long character, DateTimeOffset now)
    {
        using var command = db.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS CharacterMercenaryWeeks (
                CharacterId INTEGER PRIMARY KEY, Week INTEGER NOT NULL, Spent INTEGER NOT NULL);
            """;
        command.ExecuteNonQuery();
        command.CommandText = """
            INSERT INTO CharacterMercenaryWeeks(CharacterId, Week, Spent) VALUES ($who,$week,1)
            ON CONFLICT(CharacterId) DO UPDATE SET
                Week=excluded.Week, Spent=CASE WHEN Week=excluded.Week THEN Spent+1 ELSE 1 END
            WHERE Week<excluded.Week OR (Week=excluded.Week AND Spent<3);
            """;
        command.Parameters.AddWithValue("$who", character);
        command.Parameters.AddWithValue("$week", Week(now));
        return command.ExecuteNonQuery() == 1;
    }
}
