using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>One of the counts of a character is now this much; goals show it as they go.</summary>
public sealed record QuestCount(long CharacterId, int Variable, long Value) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(CharacterId).Int(Variable).Long(Value);
}

/// <summary>How one quest stands for a character; those that are not said are as their table has them.</summary>
/// <param name="FinishedAt">In milliseconds; 0 is not yet.</param>
/// <param name="StartedAt">In milliseconds; 0 is unknown.</param>
public readonly record struct QuestState(int Quest, bool Active, bool Done, long FinishedAt, long StartedAt);

/// <summary>Everything a character has done of its quests.</summary>
public sealed record QuestSheet(IReadOnlyList<QuestState> Quests, IReadOnlyList<int> GoalsDone)
{
    public static readonly QuestSheet Fresh = new([], []);

    /// <summary>The last few it has finished, for the client to show.</summary>
    private const int Recent = 5;
    private const int Version = 5;

    public IReadOnlyDictionary<int, long> Variables { get; init; } = new Dictionary<int, long>();
    public IReadOnlyList<int> Followed { get; init; } = [];

    internal void Write(WireWriter writer)
    {
        var all = new WireWriter().Int(Version);
        QuestState[] recent = [.. Quests.Where(quest => quest.Done).OrderBy(quest => quest.FinishedAt).TakeLast(Recent)];
        all.Byte(recent.Length);
        foreach (QuestState quest in recent)
            all.Int(quest.Quest).Moment(quest.FinishedAt);
        all.Int(Variables.Count);
        foreach (var (variable, value) in Variables)
            all.Int(variable).Long(value);
        all.Int(Quests.Count);
        foreach (QuestState quest in Quests)
        {
            all.Int(quest.Quest).Bool(quest.Active).Bool(quest.Done).Bool(quest.FinishedAt != 0).Bool(quest.StartedAt != 0);
            if (quest.FinishedAt != 0)
                all.Moment(quest.FinishedAt);
            if (quest.StartedAt != 0)
                all.Moment(quest.StartedAt);
            all.Bool(false);
        }

        all.Int(GoalsDone.Count);
        foreach (int goal in GoalsDone)
            all.Int(goal);
        all.Byte(Followed.Count);
        foreach (int quest in Followed)
            all.Int(quest);
        byte[] bytes = all.ToArray();
        writer.Short(bytes.Length).Raw(bytes).Bool(false);
    }
}

/// <summary>A reward that an account gets only once, whichever of its characters did the quest.</summary>
/// <param name="At">In milliseconds.</param>
public sealed record AccountReward(int Reward, long CharacterId, string Name, long At);

/// <summary>Those an account has had; the client adds them to the ones it knows, and shows them as taken.</summary>
public sealed record AccountRewards(IReadOnlyList<AccountReward> All) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Int(All.Count);
        foreach (AccountReward each in All)
            writer.Int(each.Reward).Long(each.CharacterId).Moment(each.At).ShortText(each.Name);
    }
}

public sealed record QuestStarted(long CharacterId, int Quest) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(CharacterId).Int(Quest);
}

public sealed record QuestGoalDone(long CharacterId, int Goal) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(CharacterId).Int(Goal);
}

/// <param name="At">In milliseconds.</param>
/// <summary>To take a quest that is offered, or not.</summary>
public sealed record QuestTakeRequest(int Quest, long CharacterId, bool Takes)
{
    public static QuestTakeRequest Read(WireReader body) => new(body.Int(), body.Long(), body.Bool());
}

/// <summary>Somebody of the party would have the player do a quest with it.</summary>
public sealed record QuestOffered(long CharacterId, int Quest, long From) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(CharacterId).Int(Quest).Long(From);
}

/// <summary>Who a quest has been offered to.</summary>
public sealed record QuestSharedWith(IReadOnlyList<long> Characters) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Byte(Characters.Count);
        foreach (long character in Characters)
            writer.Long(character);
    }
}

public sealed record QuestShareAnswered(int Quest, long CharacterId, bool Takes) : IToClient
{
    public void Write(WireWriter writer) => writer.Int(Quest).Long(CharacterId).Bool(Takes);
}

/// <summary>A quest is as if it had never been given: it can be done again.</summary>
public sealed record QuestAnew(long CharacterId, int Quest) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(CharacterId).Int(Quest);
}

/// <summary>The time for a quest is over.</summary>
public sealed record QuestFailed(long CharacterId, int Quest) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(CharacterId).Int(Quest);
}

public sealed record QuestDone(long CharacterId, int Quest, long At) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(CharacterId).Int(Quest).Moment(At);
}

public sealed record QuestVariable(long CharacterId, int Variable, long Value) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(CharacterId).Int(Variable).Long(Value);
}

/// <summary>Whether a quest is among those the client keeps on the screen.</summary>
public sealed record QuestFollowed(long CharacterId, int Quest, bool Followed) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(CharacterId).Int(Quest).Bool(Followed);
}

public readonly record struct QuestFollowRequest(int Quest, bool Followed)
{
    public static QuestFollowRequest Read(WireReader body) => new(body.Int(), body.Bool());
}
