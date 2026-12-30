using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>What a territory is at, by the client's codes.</summary>
public enum ChallengeState : byte
{
    Proposed = 0,
    Running = 1,
    WaitingForNext = 2,
    NoneHere = 3,
}

/// <summary>The challenge of the territory a player is in, or how long it is until there is one.</summary>
/// <param name="Left">Until the state changes.</param>
/// <param name="Began">When the challenge began, by the clock of the world.</param>
public sealed record TerritoryChallenge(ChallengeState State, int Challenge, TimeSpan Left, DateTimeOffset Began, int Territory) : IToClient
{
    public const int None = -1;

    /// <summary>How many are taking part.</summary>
    public int Players { get; init; }

    /// <summary>What there is to do now, by the numbers of the challenge's own steps.</summary>
    public IReadOnlyList<int> Steps { get; init; } = [];

    public void Write(WireWriter writer)
    {
        writer.Byte((byte)State).Int(Challenge).Int((int)Left.TotalSeconds).Int((int)Left.TotalMilliseconds).Long(Began.ToUnixTimeMilliseconds())
            .Int(Territory).Int(Players).Bool(true);
        foreach (int step in Steps)
            writer.Int(step);
    }
}

/// <summary>The challenge that the client has just been told of begins now: it says so with a notice and a sound.</summary>
public sealed record ChallengeBegins(int Challenge, TimeSpan Left, DateTimeOffset Began) : IToClient
{
    public void Write(WireWriter writer) =>
        writer.Byte((byte)ChallengeState.Running).Int(Challenge).Int((int)Left.TotalMilliseconds).Long(Began.ToUnixTimeMilliseconds());
}

/// <summary>How many are taking part now: the others that a rank is out of.</summary>
public sealed record ChallengePlayers(int Players) : IToClient
{
    public void Write(WireWriter writer) => writer.Int(Players);
}

/// <summary>All the counts of a challenge, by the place of each one among its variables.</summary>
public sealed record ChallengeCounts(int Challenge, IReadOnlyList<int> Steps, IReadOnlyList<(int Variable, long Value)> Values) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Int(Challenge).Byte(Steps.Count);
        foreach (int step in Steps)
            writer.Int(step);
        writer.Bool(false).Int(Values.Count);
        foreach (var (variable, value) in Values)
            writer.Byte(variable).Long(value);
    }
}

public sealed record ChallengeCount(int Challenge, int Variable, long Value) : IToClient
{
    public void Write(WireWriter writer) => writer.Int(Challenge).Byte(Variable).Long(Value);
}

/// <summary>How a player is doing against the others, from 1.</summary>
public sealed record ChallengeRank(int Rank) : IToClient
{
    public void Write(WireWriter writer) => writer.Short(Rank);
}

/// <summary>A player has done what a challenge asks for.</summary>
/// <param name="Winner">Whoever was first; empty when there is nothing to be first at.</param>
/// <param name="Rank">From 0.</param>
/// <param name="Reward">Which of the rewards it gets, by its place among them; -1 is none.</param>
public sealed record ChallengeWon(int Challenge, string Winner, int Score, int Rank, int Reward) : IToClient
{
    public void Write(WireWriter writer) => writer.Int(Challenge).Int(0).ShortText(Winner).Int(Score).Short(Rank).Int(Reward);
}

public sealed record ChallengeLost(int Challenge, int Reason) : IToClient
{
    public void Write(WireWriter writer) => writer.Int(Challenge).Int(Reason);
}

/// <summary>Somebody does something to a creature of the world, for all to see.</summary>
public sealed record CreatureTouched(long Creature, long Player, long Action) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(Creature).Long(Player).Long(Action);
}

/// <summary>How a challenge of a fight goes, by the client's numbers (fjm).</summary>
public enum FightChallengeStage : byte
{
    Running = 0,
    Met = 1,
    Failed = 2,
}

/// <summary>The challenges of the fight one is in, each with how much prospecting and wisdom it gives.</summary>
public sealed record FightChallengesOffered(IReadOnlyList<(int Id, int Prospecting, int Wisdom)> All) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Byte((byte)All.Count);
        foreach (var (id, prospecting, wisdom) in All)
            writer.Int(id).Int(prospecting).Int(wisdom);
    }
}

/// <summary>One of them has been met, or cannot be any more.</summary>
public sealed record FightChallengeNow(int Id, FightChallengeStage Stage) : IToClient
{
    public void Write(WireWriter writer) => writer.Int(Id).Byte((byte)Stage);
}
