using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>What a fight left to one of those who were in it.</summary>
public sealed record FightShare(long Id, int Team, int Breed)
{
    public required bool IsPlayer { get; init; }

    /// <summary>Another character of the same player.</summary>
    public bool IsHero { get; init; }
    public long OwnerId { get; init; }
    public string Name { get; init; } = "";
    public bool Male { get; init; } = true;
    public bool Dead { get; init; }
    public IReadOnlyList<(int Item, int Quantity)> Loot { get; init; } = [];
    public long Experience { get; init; }
    public long TotalExperience { get; init; }
    public int LevelBefore { get; init; } = 1;
    public int LevelAfter { get; init; } = 1;

    /// <summary>What it has been given of the kamas, of a player or of one of its heroes only.</summary>
    public int Kamas { get; init; }

    /// <summary>The level it has fought at when its build has a lower one than its own; 0 is its own.</summary>
    public int LoweredLevel { get; init; }
}

/// <summary>The sheet the client shows when a fight is over.</summary>
public sealed record FightReport(int FightId, int Number, int WinnerTeam, long InitiatorId, IReadOnlyList<FightShare> Shares)
    : FightAction(FightId, Number)
{
    public TimeSpan Lasted { get; init; }

    /// <summary>The side of whoever began it, which the client takes first (InitiatorTeam and OtherTeam).</summary>
    public int FirstTeam { get; init; }
    public int Rounds { get; init; }
    public FightKind Kind { get; init; } = FightKind.Monsters;

    /// <summary>In a rift, the wave it got to and how many were beaten; null anywhere else.</summary>
    public (int Wave, int Beaten)? Waves { get; init; }

    /// <summary>How hard the dungeon was, for the corner of the window; 0 out of them.</summary>
    public int Stasis { get; init; }

    public override void Write(WireWriter writer)
    {
        base.Write(writer);
        ProtoWriter report = new ProtoWriter()
            .Number(1, FightId).Number(2, (long)Lasted.TotalMilliseconds).Number(3, Rounds).Number(4, WinnerTeam)
            .Message(5, Team(FirstTeam)).Message(6, Team(1 - FirstTeam)).Number(7, InitiatorId).Number(8, (int)Kind);
        if (Stasis > 0)
            report.Number(9, Stasis);
        if (Waves is { } waves)                          // those that count for the ladder, and those there really were
            report.Number(10, waves.Wave).Number(11, waves.Beaten).Number(12, waves.Wave - 1).Number(13, waves.Beaten);
        writer.Raw(report.Number(14, FightId).ToArray());
    }

    private ProtoWriter Team(int team)
    {
        ProtoWriter all = new ProtoWriter().Number(1, team);
        foreach (FightShare share in Shares.Where(share => share.Team == team))
            all = share.IsPlayer ? all.Message(2, Player(share)) : all.Message(3, Other(share));
        return all;
    }

    /// <summary>A monster, or a companion when it has an owner.</summary>
    private static ProtoWriter Other(FightShare share)
    {
        ProtoWriter other = new ProtoWriter().Number(1, share.Id);
        if (share.OwnerId == 0)
            return other.Number(3, share.Breed);
        other.Number(2, share.OwnerId).Number(3, share.Breed);
        AddLoot(other, 4, share);
        return other.Message(5, Experience(share));
    }

    private static void AddLoot(ProtoWriter to, int field, FightShare share)
    {
        foreach (var (item, quantity) in share.Loot)
            to.Message(field, new ProtoWriter().Number(1, item).Number(2, quantity));
    }

    private static ProtoWriter Experience(FightShare share)
    {
        ProtoWriter all = new ProtoWriter()
            .Number(1, share.TotalExperience).Number(2, share.Experience).Number(5, share.LevelBefore).Number(6, share.LevelAfter);
        return (share.LoweredLevel > 0 ? all.Number(7, share.LoweredLevel) : all).Number(8, share.Experience);
    }

    private static ProtoWriter Player(FightShare share)
    {
        ProtoWriter player = new ProtoWriter()
            .Number(1, share.Id).Number(2, share.OwnerId).Text(3, share.Name).Number(4, share.Breed)
            .Flag(5, share.Male).Flag(6, share.IsHero);
        AddLoot(player, 7, share);
        return player.Message(8, Experience(share)).Number(9, share.Kamas).Flag(10, share.Dead);
    }
}
