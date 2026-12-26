using System.Text;
using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>What there is to know of a nation before joining it.</summary>
/// <param name="Money">What it has in its chest.</param>
/// <param name="Share">How many of all the citizens are of it, from 0 to 1.</param>
/// <param name="Links">How it gets on with others, by the client's numbers: -1 enemies, 1 allies.</param>
public sealed record NationOffer(int Id, int Money, float Share, string Governor, int Territories, IReadOnlyDictionary<int, int> Links);

/// <summary>The nations a player can choose from.</summary>
public sealed record NationOffers(IReadOnlyList<NationOffer> Nations) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Int(Nations.Count);
        foreach (NationOffer nation in Nations)
        {
            byte[] governor = Encoding.UTF8.GetBytes(nation.Governor);
            writer.Int(nation.Id).Int(nation.Money).Float(nation.Share).Int(governor.Length).Raw(governor).Int(nation.Territories).Int(nation.Links.Count);
            foreach (var (other, link) in nation.Links)
                writer.Int(other).Byte(link);
        }
    }
}

/// <summary>The player is of a nation now.</summary>
public sealed record NationJoined(int Nation) : IToClient
{
    public void Write(WireWriter writer) => writer.Int(Nation);
}

/// <summary>A territory a nation holds, by who looks after it.</summary>
public readonly record struct HeldTerritory(int Protector, int Nation);

/// <summary>A nation as the client keeps it: who it is, when it votes, its laws and what it holds.</summary>
public sealed record NationSheet(int Id)
{
    /// <summary>The parts it goes with, by the client's number for them all together.</summary>
    private const int ForItsCitizens = 17;

    public DateTimeOffset VotesSince { get; init; }
    public TimeSpan Voting { get; init; }
    public TimeSpan Between { get; init; }
    public bool IsVoting { get; init; }
    public IReadOnlyCollection<long> Laws { get; init; } = [];

    /// <summary>How it gets on with others: -1 enemies, 1 allies.</summary>
    public IReadOnlyDictionary<int, int> Links { get; init; } = new Dictionary<int, int>();
    public IReadOnlyList<HeldTerritory> Territories { get; init; } = [];

    public byte[] Pack()
    {
        WireWriter writer = new WireWriter().Byte(ForItsCitizens).Int(Id);
        writer.Long((long)Voting.TotalMilliseconds).Long((long)Between.TotalMilliseconds).Long(VotesSince.ToUnixTimeMilliseconds()).Bool(IsVoting);
        writer.Bool(false).Short(Laws.Count);            // no change of laws held back
        foreach (long law in Laws)
            writer.Long(law);
        writer.Short(Links.Count);
        foreach (var (other, link) in Links)
            writer.Int(other).Byte(link);
        writer.Short(0);                                 // nobody asks it for anything
        writer.Short(0).Int(0).Int(0).Short(0);          // nobody in its jail
        writer.Bool(false);                              // the governor and its words
        writer.Int(Territories.Count);
        foreach (HeldTerritory held in Territories)
            writer.Int(held.Protector).Long(0).Int(held.Nation).Long(0).Float(0).Int(0).Int(0); // no money, taxes nor wishes
        return writer.ToArray();
    }
}

/// <summary>How some nations are.</summary>
public sealed record NationsNow(IReadOnlyList<NationSheet> Nations) : IToClient
{
    public void Write(WireWriter writer)
    {
        foreach (NationSheet nation in Nations)
            writer.Int(nation.Id).Block(nation.Pack());
    }
}
