using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>What is played for a territory, by the client's numbers.</summary>
public enum BattleKind
{
    Escort = 1,
    Flowers = 2,
    HeroicEscort = 3,
    HeroicFlowers = 4,
    Brawl = 5,
}

/// <summary>One of the two sides of a battle: its nations, what it has made and how many are in.</summary>
public sealed record BattleSide(IReadOnlyList<int> Nations, int Score, int Members)
{
    internal ProtoWriter Pack() => Nations.Aggregate(new ProtoWriter(), (side, nation) => side.Number(1, nation)).Number(2, Score);
}

/// <summary>A battle for a territory, as the client shows it.</summary>
/// <param name="Zone">The row of the client's own table of the territories that are fought for.</param>
/// <param name="Level">The highest of the levels it is for: one of those the client has.</param>
public sealed record BattleSheet(int Id, BattleKind Kind, int Zone, int Level, DateTimeOffset Starts, int Owner, BattleSide Attackers, BattleSide Defenders)
{
    /// <summary>The nation that has won it; 0 while nobody has.</summary>
    public int Winner { get; init; }
    public DateTimeOffset? Ends { get; init; }

    internal ProtoWriter Pack()
    {
        ProtoWriter sheet = new ProtoWriter().Number(1, Id).Number(2, (int)Kind).Number(3, Zone).Message(4, Attackers.Pack()).Message(5, Defenders.Pack())
            .Number(6, Starts.ToUnixTimeMilliseconds()).Number(7, Winner).Number(8, Level).Number(9, Owner);
        if (Ends is { } ends)
            sheet.Number(10, ends.ToUnixTimeMilliseconds());
        return sheet.Number(11, Attackers.Members).Number(12, Defenders.Members);
    }
}

public sealed record BattleList(IReadOnlyList<BattleSheet> Battles) : IToClient
{
    public void Write(WireWriter writer) => writer.Raw(Battles.Aggregate(new ProtoWriter(), (list, battle) => list.Message(1, battle.Pack())).ToArray());
}

/// <summary>A battle has begun somewhere.</summary>
/// <param name="Place">The name of the territory, among the client's texts.</param>
public sealed record BattleBegins(int Place) : IToClient
{
    public void Write(WireWriter writer) => writer.Int(Place);
}

/// <summary>The battle that the player is in.</summary>
public sealed record BattleJoined(BattleSheet Battle) : IToClient
{
    public void Write(WireWriter writer) => writer.Raw(Battle.Pack().ToArray());
}

/// <summary>The battle of the territory where the player is.</summary>
public sealed record BattleHere(BattleSheet Battle) : IToClient
{
    public void Write(WireWriter writer) => writer.Raw(Battle.Pack().ToArray());
}

/// <summary>What a side has made so far, for those who are in.</summary>
public sealed record BattleScore(bool OfDefenders, int Score) : IToClient
{
    public void Write(WireWriter writer) => writer.Bool(OfDefenders).Int(Score);
}

/// <summary>How a battle goes, for those who look at it from its territory.</summary>
public sealed record BattleCount(int Id, BattleSide Attackers, BattleSide Defenders) : IToClient
{
    public void Write(WireWriter writer) => writer.Int(Id).Int(Attackers.Score).Int(Defenders.Score).Short(Attackers.Members).Short(Defenders.Members);
}

/// <summary>A territory is of another nation.</summary>
public sealed record ProtectorTaken(int Protector, int Nation) : IToClient
{
    public void Write(WireWriter writer) => writer.Int(Protector).Int(Nation);
}

/// <summary>A battle is over, and what the player gets for what it has done in it.</summary>
/// <param name="Score">What the player has made: the client marks it from D to A by it.</param>
public sealed record BattleOver(long Score, BattleSheet Battle, Prize Prize) : IToClient
{
    public void Write(WireWriter writer)
    {
        byte[] sheet = Battle.Pack().ToArray(), prize = new ProtoWriter().Number(1, Prize.CharacterId).Message(2, Prize.Pack()).ToArray();
        writer.Long(Score).Block(sheet).Block(prize);
    }
}

/// <summary>Where something waiting for the player to take it comes from, by the client's numbers.</summary>
public enum PrizeOrigin
{
    DungeonLadder = 1,
    Battle = 2,
    Staff = 3,
}

/// <summary>What is not a thing among what one gets.</summary>
public enum PrizeKind
{
    Item = 1,
    Experience = 2,
    Merit = 3,
    GloryOrbs = 4,
    Kamas = 5,
}

/// <summary>Something waiting for a player to take it.</summary>
/// <param name="From">The number of what it comes from: a territory, a dungeon.</param>
public sealed record Prize(long Id, long CharacterId, PrizeOrigin Origin, int From, IReadOnlyList<(int Item, int Quantity)> Items)
{
    public long Kamas { get; init; }

    public long Experience { get; init; }
    public long Merit { get; init; }
    public long Orbs { get; init; }

    public bool IsEmpty => Items.Count == 0 && Kamas <= 0 && Experience <= 0 && Merit <= 0 && Orbs <= 0;

    /// <summary>How the client calls it, and each thing in it, when it asks for them.</summary>
    public string Name => $"{Id}";

    public string NameOf(int index) => $"{Id}.{index}";

    internal ProtoWriter Pack()
    {
        ProtoWriter prize = new ProtoWriter().Number(1, Id).Message(2, new ProtoWriter().Number(1, (int)Origin).Number(2, From));
        for (int index = 0; index < Items.Count; index++)
            prize.Message(3, new ProtoWriter().Number(1, Items[index].Item).Message(2, Part(index, PrizeKind.Item, Items[index].Quantity)));
        prize.Number(4, CharacterId);
        if (Kamas > 0)
            prize.Message(5, Part(Items.Count, PrizeKind.Kamas, Kamas));
        if (Experience > 0)
            prize.Message(5, Part(Items.Count + 1, PrizeKind.Experience, Experience));
        if (Merit > 0)
            prize.Message(5, Part(Items.Count + 2, PrizeKind.Merit, Merit));
        if (Orbs > 0)
            prize.Message(5, Part(Items.Count + 3, PrizeKind.GloryOrbs, Orbs));
        return prize.Text(6, Name);
    }

    private ProtoWriter Part(int index, PrizeKind kind, long amount) =>
        new ProtoWriter().Number(1, Id * 100 + index).Number(2, (int)kind).Number(4, amount).Text(6, NameOf(index));
}

/// <summary>All that waits for a player.</summary>
public sealed record PrizesWaiting(IReadOnlyList<Prize> Prizes) : IToClient
{
    public void Write(WireWriter writer) => writer.Block(Prizes.Aggregate(new ProtoWriter(), (all, prize) => all.Message(1, prize.Pack())).ToArray());
}

/// <summary>A player asks for something of what waits for it.</summary>
/// <param name="Part">One of the things of the prize; empty is all of them.</param>
public sealed record PrizeRequest(string Prize, string Part, long CharacterId)
{
    public static PrizeRequest Read(WireReader body) => new(body.Text(), body.Text(), body.Long());
}

/// <summary>Something has begun to work on somebody outside of fights, such as a state.</summary>
/// <param name="Effect">What it does, written as in a fight.</param>
public sealed record WorldEffect(EffectExecution Effect) : IToClient
{
    public void Write(WireWriter writer)
    {
        const int none = -1;
        byte[] bytes = Effect.Body();
        writer.Int((int)Effect.Uid).Int(none).Bool(false).Bool(false); // set off by nothing else, and for real
        writer.Int(Effect.Kind).Short(bytes.Length).Raw(bytes);
        writer.Int((int)Effect.EffectUid).Int(none).Long(Effect.TargetId); // the client carries it out on each of those it is given here
    }
}

/// <summary>The same of one that somebody has had for a while: the client notes it down and says nothing of it, and does nothing when it has it already (L56 of cll, Qk.p). It is not for a state itself: made this way it is of no action, and the client does not take it for one.</summary>
public sealed record WorldEffectKept(EffectExecution Effect) : IToClient
{
    public void Write(WireWriter writer)
    {
        byte[] bytes = Effect.Body();
        writer.Long(Effect.TargetId).Int(Effect.Kind).Short(bytes.Length).Raw(bytes);
    }
}

/// <summary>It has stopped working.</summary>
public sealed record WorldEffectEnds(long ActorId, long Uid) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(ActorId).Long(Uid);
}
