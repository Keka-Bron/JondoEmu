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

    /// <summary>The one with the lowest number is the master's, and the next one that of whoever comes in.</summary>
    public IReadOnlyList<GuildRankSheet> Ranks { get; init; } = [];
    public IReadOnlyList<GuildMemberSheet> Members { get; init; } = [];
    public IReadOnlyList<GuildBonusSheet> Bonuses { get; init; } = [];

    /// <summary>The kamas of its chest, and the last things done with it.</summary>
    public long Kamas { get; init; }
    public IReadOnlyList<GuildChestMove> Moves { get; init; } = [];
    public IReadOnlyList<GuildMoneyMove> MoneyMoves { get; init; } = [];

    public GuildMark Mark => new(Id, Blazon, Level, Name);

    public GuildSheet Sheet => new(Mark, Description, Message, Points, TotalPoints, Ranks, Members, Bonuses);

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
