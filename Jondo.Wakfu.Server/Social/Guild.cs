using System.Text.Json;
using Jondo.Wakfu.Protocol.Messages;
using Microsoft.Data.Sqlite;

namespace Jondo.Wakfu.Server.Social;

/// <summary>A guild as it is now; every change makes another.</summary>
/// <param name="Id">Never used again.</param>
public sealed record Guild(long Id, string Name, long Blazon)
{
    public string Description { get; init; } = "";
    public string Message { get; init; } = "";
    public int Level { get; init; }

    /// <summary>What it has left to spend, and all it has earned.</summary>
    public int Points { get; init; }
    public int TotalPoints { get; init; }
    public int WeekStart { get; init; }
    public int EarnedThisWeek { get; init; }

    internal Guild Award(IReadOnlyDictionary<long, int> earned, DateTimeOffset now)
    {
        int week = World.GameCalendar.Week(now);
        if (week < WeekStart)
            return this;
        int cap = WeeklyLimit;
        int used = WeekStart == week ? EarnedThisWeek : 0;
        int room = Math.Min(cap - used, Math.Min(int.MaxValue - Points, int.MaxValue - TotalPoints));
        if (room <= 0)
            return this;

        // Divide a partial final award across contributors before assigning odd points.
        var shares = Members.Where(m => earned.GetValueOrDefault(m.Id) > 0)
            .OrderBy(m => m.Id).ToDictionary(m => m.Id, m => (int)Math.Min(room,
                (earned[m.Id] * (Active(25) ? 11L : 10L) + 5) / 10));
        if (shares.Count == 0)
            return this;
        var paid = shares.Keys.ToDictionary(id => id, _ => 0);
        int left = room;
        while (left > 0)
        {
            var waiting = shares.Keys.Where(id => paid[id] < shares[id]).ToArray();
            if (waiting.Length == 0)
                break;
            int part = Math.Max(1, left / waiting.Length);
            foreach (long id in waiting)
            {
                int add = Math.Min(left, Math.Min(part, shares[id] - paid[id]));
                paid[id] += add;
                left -= add;
            }
        }
        int gain = room - left;
        return this with
        {
            Points = Points + gain, TotalPoints = TotalPoints + gain, WeekStart = week, EarnedThisWeek = used + gain,
            Members = [.. Members.Select(m => paid.GetValueOrDefault(m.Id) is > 0 and var add
                ? m with { Points = (int)Math.Min(int.MaxValue, (long)m.Points + add) } : m)],
        };
    }

    /// <summary>What each of those who win a fight against monsters earns for its guild: "2 points/person", by the client's window.</summary>
    internal const int EachFight = 2;

    /// <summary>
    /// What each earns besides for the boss of a dungeon, and what when all of the group are of the guild. By a player: the client only says that it goes by
    /// the level of the boss, which we take as in its quest for the guild, "within 50 levels of the hero".
    /// </summary>
    internal const int EachBoss = 10, EachBossTogether = 15, BossReach = 50;

    /// <summary>A fight against monsters has been won by these, heroes among them, each with the level it plays at.</summary>
    /// <param name="bossLevel">That of the boss of a dungeon; 0 when it was not there.</param>
    internal Guild Victory(IEnumerable<(long Character, int Level)> participants, int bossLevel, DateTimeOffset now)
    {
        var all = participants.DistinctBy(p => p.Character).ToArray();
        var ours = all.Where(p => Member(p.Character) != null).ToArray();
        int boss = ours.Length > 1 && ours.Length == all.Length ? EachBossTogether : EachBoss;
        return Award(ours.ToDictionary(p => p.Character, p =>
            EachFight + (bossLevel > 0 && Math.Abs((long)bossLevel - p.Level) <= BossReach ? boss : 0)), now);
    }

    /// <summary>The one with the lowest number is the master's, and the next one that of whoever comes in.</summary>
    public IReadOnlyList<GuildRankSheet> Ranks { get; init; } = [];
    public IReadOnlyList<GuildMemberSheet> Members { get; init; } = [];
    public IReadOnlyList<GuildBonusSheet> Bonuses { get; init; } = [];

    /// <summary>The kamas of its chest, and the last things done with it.</summary>
    public long Kamas { get; init; }
    public IReadOnlyList<GuildChestMove> Moves { get; init; } = [];
    public IReadOnlyList<GuildMoneyMove> MoneyMoves { get; init; } = [];

    public GuildMark Mark => new(Id, Blazon, Level, Name);

    /// <summary>The most points it can earn in a week.</summary>
    public int WeeklyLimit => Active(42) ? 9000 : 7500;

    /// <param name="shown">The day by the clock that the client was given: it knows a week by its number in the year.</param>
    /// <param name="language">The one it is played in, which says how it numbers them.</param>
    public GuildSheet SheetAt(DateTimeOffset now, DateTime shown, string language)
    {
        long ahead = Ahead(now, shown);
        return new(Mark, Description, Message, Points, TotalPoints, Ranks, [.. Members.Select(each => each.Later(ahead))], [.. Bonuses.Select(each => each.Later(ahead))])
        {
            Weekly = (WeeklyLimit, World.GameCalendar.Week(now) == WeekStart ? EarnedThisWeek : 0, WeekShown(shown, language)),
        };
    }

    /// <summary>How many milliseconds later than the real one the clock of the client is, below zero when it is behind: its year goes round and round.</summary>
    internal static long Ahead(DateTimeOffset now, DateTime shown) => (long)(shown - now.UtcDateTime).TotalMilliseconds;

    /// <summary>
    /// The number of a week for a client, by the calendar of its Java. All begin on Monday; the first of a year is the one with its first
    /// day, but in French, where it is the one with most of its days in it (the client has no country for Spanish, and those of English and
    /// Portuguese are the United States and Brazil: MR).
    /// </summary>
    internal static int WeekShown(DateTime day, string language)
    {
        if (language == "fr")
            return System.Globalization.ISOWeek.GetWeekOfYear(day);
        DateTime sunday = day.AddDays((7 - (int)day.DayOfWeek) % 7);
        return System.Globalization.CultureInfo.InvariantCulture.Calendar.GetWeekOfYear(sunday, System.Globalization.CalendarWeekRule.FirstDay, DayOfWeek.Monday);
    }

    public GuildMemberSheet? Member(long character) => Members.FirstOrDefault(member => member.Id == character);

    public GuildRankSheet? Rank(long id) => Ranks.FirstOrDefault(rank => rank.Id == id);

    public long MasterRank => Ranks.Min(rank => rank.Id);

    public long FirstRank => Ranks.Select(rank => rank.Id).Order().Skip(1).First();

    public bool Active(int bonus) => Bonuses.Any(each => each.Id == bonus && each.Active > 0);

    /// <summary>What a member may do; with somebody else in it, only over those of lower ranks.</summary>
    public bool May(long character, GuildRight right, long over = 0)
    {
        if (Member(character) is not { } member || Rank(member.Rank) is not { } rank)
            return false;
        bool can = rank.Id == MasterRank || (rank.Rights & 1L << (int)right) != 0;
        return can && (over == 0 || (Member(over) is { } other && Rank(other.Rank) is { } theirs && theirs.Position > rank.Position));
    }

    public Guild With(GuildMemberSheet member) => this with { Members = [.. Members.Where(each => each.Id != member.Id), member] };

    public Guild With(GuildRankSheet rank) => this with { Ranks = [.. Ranks.Where(each => each.Id != rank.Id).Append(rank).OrderBy(each => each.Position)] };

    public Guild With(GuildBonusSheet bonus) => this with { Bonuses = [.. Bonuses.Where(each => each.Id != bonus.Id), bonus] };
}

public interface IWakfuGuilds
{
    IReadOnlyList<Guild> All();

    void Save(Guild guild);

    bool Transfer(Guild next, long account, long amount);

    void Delete(long id);
}

/// <summary>The guilds, each a row of its own, in the same database as the characters.</summary>
public sealed class SqliteGuilds : IWakfuGuilds
{
    private readonly string _connection;

    public SqliteGuilds(string connectionString)
    {
        _connection = connectionString;
        Run("CREATE TABLE IF NOT EXISTS WakfuGuilds (Id INTEGER PRIMARY KEY AUTOINCREMENT, Data TEXT NOT NULL)");
    }

    public IReadOnlyList<Guild> All()
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "SELECT Data FROM WakfuGuilds ORDER BY Id";
        using SqliteDataReader row = command.ExecuteReader();
        List<Guild> guilds = [];
        while (row.Read())
            if (JsonSerializer.Deserialize<Guild>(row.GetString(0)) is { } guild)
                guilds.Add(guild);
        return guilds;
    }

    public void Save(Guild guild) => Run("INSERT OR REPLACE INTO WakfuGuilds VALUES ($id, $data)", ("$id", guild.Id), ("$data", JsonSerializer.Serialize(guild)));

    public bool Transfer(Guild next, long account, long amount)
    {
        if (amount is 0 or long.MinValue || next.Kamas < 0)
            return false;
        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "UPDATE WakfuGuilds SET Data = $data WHERE Id = $id AND json_extract(Data, '$.Kamas') = $was";
        command.Parameters.AddWithValue("$data", JsonSerializer.Serialize(next));
        command.Parameters.AddWithValue("$id", next.Id);
        command.Parameters.AddWithValue("$was", checked(next.Kamas - amount));
        if (command.ExecuteNonQuery() != 1 || !Items.SqliteItems.Move(db, transaction, account, Math.Max(0, amount), Math.Max(0, -amount)))
            return false;
        transaction.Commit();
        return true;
    }

    public void Delete(long id) => Run("DELETE FROM WakfuGuilds WHERE Id = $id", ("$id", id));

    private void Run(string text, params (string Name, object Value)[] values)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = text;
        foreach (var (name, value) in values)
            command.Parameters.AddWithValue(name, value);
        command.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(_connection);
        db.Open();
        return db;
    }
}
