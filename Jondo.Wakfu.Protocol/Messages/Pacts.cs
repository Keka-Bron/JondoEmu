using System.Text;
using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>What a player accepts from the others for finding more: whoever has a pact may attack, and be attacked by, any other who has one.</summary>
public enum Pact : byte
{
    None = 0,
    Cautious = 1,
    Opportunist = 2,
}

/// <summary>The pact of the player, a part of what its client keeps of its account.</summary>
public sealed record OwnPact(Pact Pact, DateTimeOffset Since) : IToClient
{
    private const int PvpBlock = 7;

    public void Write(WireWriter writer) =>
        writer.Int(1).Int(PvpBlock).Byte((int)Pact).Long(Since.ToUnixTimeMilliseconds());
}

/// <summary>The pact the player has chosen, which it will have in a while.</summary>
public sealed record PactPending(Pact Pact) : IToClient
{
    public void Write(WireWriter writer) => writer.Byte((int)Pact);
}

/// <summary>Somebody has another pact.</summary>
public sealed record PactOf(long CharacterId, Pact Pact) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(CharacterId).Byte((int)Pact).Bool(Pact != Pact.None);
}

/// <summary>How an altar is where what the pacts have given is taken out.</summary>
public enum AltarState : byte
{
    Inactive = 1,
    Convoking = 2,
    Active = 3,
    Resting = 4,
}

/// <param name="Until">When it will be otherwise.</param>
public readonly record struct Altar(long World, AltarState State, DateTimeOffset Until);

public sealed record AltarsNow(params IReadOnlyList<Altar> Altars) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Int(Altars.Count);
        foreach (Altar altar in Altars)
            writer.Long(altar.World).Byte((int)altar.State).Long(altar.Until.ToUnixTimeMilliseconds());
    }
}

/// <summary>The player has already taken out what it had with this altar.</summary>
public sealed record AltarUsed(long ElementId) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(ElementId);
}

/// <summary>All that the pact of the player has given it, and it has not taken out yet.</summary>
public sealed record PactBag(IReadOnlyDictionary<int, int> Items) : IToClient
{
    /// <summary>How many kinds of things fit in it.</summary>
    public const int Room = 50;

    public void Write(WireWriter writer)
    {
        var bag = new ProtoWriter();
        foreach (var (item, quantity) in Items)
            bag.Message(1, new ProtoWriter().Flag(1, false).Number(2, item).Number(3, quantity)); // not seen as new
        writer.Raw(new ProtoWriter().Number(1, 0).Message(2, bag).ToArray());
    }
}

/// <summary>What the pact of the player has just given it.</summary>
public sealed record PactGives(IReadOnlyDictionary<int, int> Items) : IToClient
{
    private const int NothingWithoutRoom = 0;

    public void Write(WireWriter writer)
    {
        writer.Short(Items.Count);
        foreach (var (item, quantity) in Items)
            writer.Int(item).Int(quantity);
        writer.Short(NothingWithoutRoom);
    }
}

public sealed record PactBagEmptied : IToClient
{
    public void Write(WireWriter writer)
    {
    }
}

/// <summary>What a fight has changed of the worth of somebody.</summary>
public sealed record MeritChange(long CharacterId, (int Merit, int Place, byte Rank) Before, (int Merit, int Place, byte Rank) After);

public sealed record MeritReport(int FightId, IReadOnlyList<MeritChange> Changes) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Long(FightId).Short(Changes.Count);
        foreach (MeritChange each in Changes)
            writer.Long(each.CharacterId).Byte(each.After.Rank).Byte(each.Before.Rank).Int(each.After.Merit).Int(each.Before.Merit)
                .Int(each.After.Place).Int(each.Before.Place).Int(each.After.Merit - each.Before.Merit);
    }
}

/// <summary>
/// What a character is against others, and the orbs of glory it has. For the client they are a sum of the character, as the kamas are one of the account: its
/// passport and the machines that are paid with them look at it, and at no item (fvz.gpH, of bwp and dbN).
/// </summary>
public sealed record OwnWorth(long CharacterId, byte Rank, long Orbs) : IToClient
{
    public void Write(WireWriter writer)
    {
        WireWriter part = new WireWriter().Byte((int)CharacterForm.Worth).Byte(Rank).Long(Orbs);
        writer.Long(CharacterId).Short(part.Length).Raw(part.ToArray());
    }
}

/// <summary>Somebody in the ladder of those who fight others.</summary>
public sealed record MeritEntry(long CharacterId, string Name)
{
    /// <summary>All fights, and those of one against one up to six against six.</summary>
    public const int Sizes = 7;

    public int Nation { get; init; }
    public int Merit { get; init; }
    public short Level { get; init; }
    public short Breed { get; init; }
    public byte Sex { get; init; }
    public long Guild { get; init; }
    public int Place { get; init; } = -1;
    public byte Rank { get; init; }
    public byte BestRank { get; init; }
    public short Streak { get; init; }
    public short BestStreak { get; init; }
    public IReadOnlyList<int> Won { get; init; } = new int[Sizes];
    public IReadOnlyList<int> Lost { get; init; } = new int[Sizes];
    public DateTimeOffset Last { get; init; }

    internal void Write(WireWriter writer)
    {
        writer.Long(CharacterId).Int(Nation).Int(Merit).Int(Merit).Short(Level).Short(Breed).Long(Guild).Byte(0) // no portrait
            .Int(Place).Int(Place).Byte(Rank).Byte(BestRank).Byte(Sex).Short(Streak).Short(BestStreak);
        foreach (int fights in Won.Concat(Lost))
            writer.Int(fights);
        byte[] name = Encoding.UTF8.GetBytes(Name);
        writer.Int(name.Length).Raw(name).Long(Last.ToUnixTimeMilliseconds());
    }
}

/// <summary>Ten of the ladder.</summary>
public sealed record MeritPage(int Total, int Page, IReadOnlyList<MeritEntry> Entries) : IToClient
{
    public const int Size = 10;

    public void Write(WireWriter writer)
    {
        writer.Int(Total).Int(Page).Int(Entries.Count);
        foreach (MeritEntry entry in Entries)
            entry.Write(writer);
    }
}

/// <summary>The papers of somebody of the ladder.</summary>
public sealed record MeritPapers(MeritEntry Entry) : IToClient
{
    public void Write(WireWriter writer) => Entry.Write(writer);
}

/// <summary>What the player wants of the ladder: all of it, a breed or a guild.</summary>
public sealed record MeritPageRequest(int Page, int Nation, short? Breed, long? Guild)
{
    private const int OfBreed = 1, OfGuild = 2;

    public static MeritPageRequest Read(WireReader body)
    {
        int page = body.Int(), kind = body.Byte(), nation = body.Int();
        body.Int();
        return new(page, nation, kind == OfBreed ? body.Short() : null, kind == OfGuild ? body.Long() : null);
    }
}
