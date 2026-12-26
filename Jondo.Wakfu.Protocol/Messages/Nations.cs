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

/// <summary>Somebody of a nation, as its papers show it.</summary>
public sealed record Citizen(long Id, string Name, int Breed, byte Sex, byte[] Appearance)
{
    public long Guild { get; init; }
    public string GuildName { get; init; } = "";

    /// <summary>What it has done for its nation.</summary>
    public int Score { get; init; }

    internal static void Text(WireWriter writer, string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        writer.Short(bytes.Length).Raw(bytes);
    }

    /// <summary>What comes after its guild; nobody fights for a nation yet.</summary>
    internal void WriteRest(WireWriter writer)
    {
        writer.Long(Guild);
        Text(writer, GuildName);
        writer.Int(Score).Float(0).Short(Appearance.Length).Raw(Appearance);
    }
}

/// <summary>Who governs a nation.</summary>
/// <param name="Title">One of the client's ways to call it.</param>
public sealed record Governor(Citizen Who, int Title, string Speech, int Popularity)
{
    /// <summary>The highest of the ranks there are in a government.</summary>
    public const long Rank = 1 << 1;

    internal void Write(WireWriter writer)
    {
        writer.Long(Rank).Int(Title).Long(Who.Id);
        Citizen.Text(writer, Who.Name);
        writer.Short(Who.Breed).Byte(Who.Sex);
        Who.WriteRest(writer);
        Citizen.Text(writer, Speech);
        writer.Bool(true).Short(Popularity).Int(0);
    }
}

/// <summary>Somebody who wants to govern a nation.</summary>
/// <param name="Desists">It does not any more.</param>
public sealed record Candidate(Citizen Who, string Slogan, int Votes, bool Desists = false)
{
    internal void Write(WireWriter writer)
    {
        writer.Long(Who.Id);
        Citizen.Text(writer, Who.Name);
        Citizen.Text(writer, Slogan);
        writer.Short(Votes).Short(Who.Breed).Byte(Who.Sex).Bool(Desists);
        Who.WriteRest(writer);
    }
}

/// <summary>A page of those who want to govern the nation of a player, and how many there are and have voted.</summary>
public sealed record CandidateList(int Candidates, int Ballots, IReadOnlyList<Candidate> Page) : IToClient
{
    public const int Size = 3;

    public void Write(WireWriter writer)
    {
        writer.Int(Candidates).Int(Ballots);
        foreach (Candidate candidate in Page)
            candidate.Write(writer);
    }
}

public sealed record CandidateNow(Candidate Candidate, int Candidates, int Ballots) : IToClient
{
    public void Write(WireWriter writer)
    {
        Candidate.Write(writer);
        writer.Int(Candidates).Int(Ballots);
    }
}

public sealed record CandidateAnswer(bool Taken) : IToClient
{
    public void Write(WireWriter writer) => writer.Bool(Taken);
}

/// <summary>The nation of a player has begun to vote.</summary>
public sealed record VoteBegins(DateTimeOffset Since, TimeSpan Lasts) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(Since.ToUnixTimeMilliseconds()).Long((long)Lasts.TotalSeconds);
}

/// <summary>The nation of a player has voted.</summary>
/// <param name="Chosen">Whether they had anybody to choose from.</param>
/// <param name="Governor">Nobody when null.</param>
public sealed record VoteEnds(DateTimeOffset Began, DateTimeOffset Next, TimeSpan Lasts, bool Chosen, string? Governor, string? Before) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Long(Began.ToUnixTimeMilliseconds()).Long(Next.ToUnixTimeMilliseconds()).Long((long)Lasts.TotalSeconds).Bool(Chosen);
        foreach (string? name in new[] { Governor, Before })
        {
            writer.Bool(name is not null);
            if (name is not null)
                writer.ShortText(name);
        }
    }
}

/// <summary>What a player has done for each nation.</summary>
public sealed record CitizenScore(long CharacterId, IReadOnlyDictionary<int, int> Scores) : IToClient
{
    public void Write(WireWriter writer)
    {
        WireWriter part = Pack(new WireWriter().Byte((int)CharacterForm.CitizenScore), Scores);
        writer.Long(CharacterId).Short(part.Length).Raw(part.ToArray());
    }

    internal static WireWriter Pack(WireWriter writer, IReadOnlyDictionary<int, int> scores)
    {
        writer.Short(scores.Count);
        foreach (var (nation, score) in scores)
            writer.Int(nation).Int(score);
        return writer.Short(0);                          // and the nations it has offended
    }
}

/// <summary>Who looks after a territory.</summary>
/// <param name="Nation">Whose it is; <see cref="Nobody"/> when it is of none.</param>
/// <param name="Zone">The name of the territory, among the client's texts.</param>
/// <param name="Creature">The number of its creature in the world.</param>
public sealed record ProtectorSheet(int Id, int Nation, int Zone, long Creature)
{
    public const int Nobody = -1;

    /// <summary>What else there may be of one: its looks, its trade, its money, its weather, what it wishes...</summary>
    private const int OtherParts = 11;

    internal byte[] Pack() =>
        new WireWriter().Int(Id).Bool(true).Int(Nation).Int(Nation).Int(Zone).Bool(true).Int(0).Long(Creature).Raw(new byte[OtherParts]).ToArray();
}

/// <summary>What a citizen asks its nation for.</summary>
/// <param name="Subject">Whom it is about: who votes for whom, or who wants to govern.</param>
public sealed record NationCommand(byte Kind, int Nation, long Subject, long Other = 0, string Text = "")
{
    public const byte Stand = 5, Vote = 6;

    public static NationCommand Read(WireReader body)
    {
        var (kind, nation, subject) = (body.Byte(), body.Int(), body.Long());
        return kind switch
        {
            Stand => new NationCommand(kind, nation, subject, Text: body.Text()),
            Vote => new NationCommand(kind, nation, subject, body.Long()),
            _ => new NationCommand(kind, nation, subject),
        };
    }
}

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
    public Governor? Governor { get; init; }

    public byte[] Pack()
    {
        WireWriter writer = new WireWriter().Byte(ForItsCitizens).Int(Id);
        writer.Long((long)Voting.TotalSeconds).Long((long)Between.TotalSeconds).Long(VotesSince.ToUnixTimeMilliseconds()).Bool(IsVoting);
        writer.Bool(false).Short(Laws.Count);            // no change of laws held back
        foreach (long law in Laws)
            writer.Long(law);
        writer.Short(Links.Count);
        foreach (var (other, link) in Links)
            writer.Int(other).Byte(link);
        writer.Short(0);                                 // nobody asks it for anything
        writer.Short(0).Int(0).Int(0).Short(0);          // nobody in its jail
        writer.Bool(Governor is not null);
        Governor?.Write(writer);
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
