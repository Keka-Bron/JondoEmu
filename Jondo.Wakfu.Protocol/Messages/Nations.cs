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

/// <summary>The player begins to serve what it owes to a nation: its client counts the points up by itself, shows how long is left and says when it is over.</summary>
public sealed record SentenceBegins(int Nation) : IToClient
{
    public void Write(WireWriter writer) => writer.Int(Nation);
}

/// <summary>The player serves no longer; only for one whose clock still runs.</summary>
public sealed record SentenceEnds(int Nation) : IToClient
{
    public void Write(WireWriter writer) => writer.Int(Nation);
}

/// <summary>A territory a nation holds, by who looks after it.</summary>
/// <param name="Zone">The number of the territory itself.</param>
/// <param name="Granted">How many of its wishes come true.</param>
public readonly record struct HeldTerritory(int Protector, int Nation, int Zone = 0, long Kamas = 0, float Tax = 0, int Granted = 0, int Wishes = 0);

/// <summary>Somebody of a nation, as its papers show it.</summary>
public sealed record Citizen(long Id, string Name, int Breed, byte Sex, byte[] Appearance)
{
    public long Guild { get; init; }
    public string GuildName { get; init; } = "";

    /// <summary>What it has done for its nation.</summary>
    public int Score { get; init; }

    /// <summary>Its gauge between stasis and wakfu, from -1 to 1: voters see it.</summary>
    public float Gauge { get; init; }

    internal static void Text(WireWriter writer, string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        writer.Short(bytes.Length).Raw(bytes);
    }

    /// <summary>What comes after its class.</summary>
    internal void WriteRest(WireWriter writer)
    {
        writer.Long(Guild);
        Text(writer, GuildName);
        writer.Int(Score).Float(Gauge).Short(Appearance.Length).Raw(Appearance);
    }
}

/// <summary>Somebody of the government of a nation.</summary>
/// <param name="Rank">What it is in it, a bit for each.</param>
/// <param name="Title">One of the client's ways to call whoever governs; null for the others.</param>
public sealed record Minister(Citizen Who, long Rank, int Nation, int? Title = null, string Speech = "")
{
    /// <summary>The highest of the ranks there are in a government, and the one after it.</summary>
    public const long Governor = 1 << 1, Deputy = 1 << 2, Marshal = 1 << 3, General = 1 << 4, Last = 1 << 10;

    /// <summary>What a character is for its nation, as its own sheets have it: neither trades nor candidacy, which nobody has yet.</summary>
    /// <param name="worth">Its rank against others, by its merit.</param>
    internal static void WriteRank(WireWriter writer, long rank, Ballot ballot = default, byte worth = 0) =>
        writer.Long(rank).Long(0).Moment(ballot.Cast?.ToUnixTimeMilliseconds() ?? 0).Byte(ballot.Opinion).Bool(false).Byte(worth);

    internal void Write(WireWriter writer)
    {
        writer.Long(Rank).Int(Nation).Long(Who.Id);
        Citizen.Text(writer, Who.Name);
        writer.Short(Who.Breed).Byte(Who.Sex);
        Who.WriteRest(writer);
        Citizen.Text(writer, Speech);
        writer.Bool(Title is not null);
        if (Title is { } title)
            writer.Short(title).Int(0);                  // and its mandates, which nobody counts yet
    }
}

/// <summary>What a player has said of whoever governs its nation. Its client lets nobody say it who did not vote in the last election.</summary>
/// <param name="Cast">When it voted; null when it did not.</param>
/// <param name="Opinion">-1, 0 or 1.</param>
public readonly record struct Ballot(DateTimeOffset? Cast, int Opinion);

/// <summary>What those who voted think of whoever governs a nation: a client counts all of them, also those that say nothing.</summary>
public sealed record NationSurvey(int Nation, int Voters, int Like, int Dislike) : IToClient
{
    /// <summary>The parts it goes with, by the client's number for them all together.</summary>
    private const int SurveyOnly = 5;

    /// <summary>With half of all against, once those in favour are taken off, a governor is out.</summary>
    public bool Deposes => Voters > 0 && 2 * (Dislike - Like) >= Voters;

    public void Write(WireWriter writer)
    {
        WireWriter sheet = new WireWriter().Byte(SurveyOnly).Int(Nation).Short(3)
            .Byte(-1).Int(Dislike).Byte(0).Int(Voters - Like - Dislike).Byte(1).Int(Like);
        writer.Int(Nation).Block(sheet.ToArray());
    }
}

/// <summary>What the report on the economy of a nation counts, by the client's numbers; of the species it only has a line for the total.</summary>
public enum NationAccount : byte
{
    Challenges = 1,
    Species = 2,
    Climate = 3,

    /// <summary>Ours, to keep them with the rest: the client has them apart.</summary>
    Taxes = 0,
}

/// <summary>
/// What a government has taken and spent. Its client forgets with it what each territory of the nation has, which is what it adds up for
/// the funds: <see cref="NationsNow"/> has to come after it.
/// </summary>
public sealed record NationEconomy(int Nation, IReadOnlyDictionary<NationAccount, long> Accounts) : IToClient
{
    /// <summary>The parts it goes with, by the client's number for them all together.</summary>
    private const int EconomyOnly = 8;

    /// <summary>The only tax the client knows: that of the market.</summary>
    private const byte OfTheMarket = 1;

    public void Write(WireWriter writer)
    {
        (NationAccount What, long Much)[] spent = [.. Accounts.Where(each => each.Key != NationAccount.Taxes).Select(each => (each.Key, each.Value))];
        WireWriter sheet = new WireWriter().Byte(EconomyOnly).Int(Nation).Short(spent.Length);
        foreach (var (what, much) in spent)
            sheet.Byte((byte)what).Int((int)Math.Min(int.MaxValue, much));
        sheet.Short(1).Byte(OfTheMarket).Int((int)Math.Min(int.MaxValue, Accounts.GetValueOrDefault(NationAccount.Taxes)));
        writer.Int(Nation).Block(sheet.Bool(false).ToArray());
    }
}

/// <summary>Whoever governs wants the player in the government.</summary>
public sealed record MinisterAsked(long Rank) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(Rank);
}

/// <summary>Somebody is of the government now, or why it is not.</summary>
/// <param name="Problem">One of the client's own numbers; 0 when there is none.</param>
public sealed record MinisterNamed(string Name, long Rank, int Problem = MinisterNamed.None) : IToClient
{
    public const int None = 0, Refuses = 10200, Occupied = 10201, Unknown = 10202, Foreigner = 10203, HasRank = 10204, NotEnough = 10207, Deposed = 10208;

    public void Write(WireWriter writer) => writer.Long(Rank).Int(Problem).Raw(Encoding.UTF8.GetBytes(Name));
}

public sealed record MinisterGone(long CharacterId, string Name, long Rank) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(CharacterId).Long(Rank).Int(MinisterNamed.None).Raw(Encoding.UTF8.GetBytes(Name));
}

/// <summary>Why something of a nation cannot be done, and for how long.</summary>
public sealed record NationRefuses(int Problem, TimeSpan Wait) : IToClient
{
    public const int Deposed = 10209, HasAlly = 10211, HasAsked = 10212;

    public void Write(WireWriter writer) => writer.Int(Problem).Long((long)Wait.TotalMilliseconds);
}

/// <summary>Whoever governs wants somebody in its government.</summary>
public readonly record struct NameMinisterRequest(long Rank, string Name)
{
    public static NameMinisterRequest Read(WireReader body)
    {
        long rank = body.Long();
        return new NameMinisterRequest(rank, Encoding.UTF8.GetString(body.Raw(body.Int())));
    }
}

/// <summary>All the government of a nation.</summary>
public sealed record GovernmentNow(int Nation, IReadOnlyList<Minister> Ministers) : IToClient
{
    /// <summary>The parts it goes with, by the client's number for them all together.</summary>
    private const int GovernmentOnly = 7;

    public void Write(WireWriter writer)
    {
        WireWriter sheet = new WireWriter().Byte(GovernmentOnly).Int(Nation).Int(Ministers.Count);
        foreach (Minister minister in Ministers)
            minister.Write(sheet);
        writer.Int(Nation).Block(sheet.ToArray());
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
    public void Write(WireWriter writer) => writer.Moment(Since).Long((long)Lasts.TotalSeconds);
}

/// <summary>The nation of a player has voted.</summary>
/// <param name="Chosen">False when whoever governed goes on because nobody else wanted to.</param>
/// <param name="Governor">Nobody when null.</param>
public sealed record VoteEnds(DateTimeOffset Began, DateTimeOffset Next, TimeSpan Lasts, bool Chosen, string? Governor, string? Before) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Moment(Began).Moment(Next).Long((long)Lasts.TotalSeconds).Bool(Chosen);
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

/// <summary>What a citizen asks its nation for.</summary>
/// <param name="Subject">Whom it is about: who votes for whom, or who wants to govern.</param>
public sealed record NationCommand(byte Kind, int Nation, long Subject, long Other = 0, string Text = "")
{
    public const byte Stand = 5, Vote = 6, Answer = 7, Dismiss = 8;

    /// <summary>For an answer to whoever governs.</summary>
    public const byte Yes = 1;

    public byte Reply { get; init; }

    public static NationCommand Read(WireReader body)
    {
        var (kind, nation, subject) = (body.Byte(), body.Int(), body.Long());
        return kind switch
        {
            Stand => new NationCommand(kind, nation, subject, Text: body.Text()),
            Vote or Dismiss => new NationCommand(kind, nation, subject, body.Long()),
            Answer => new NationCommand(kind, nation, subject, body.Long()) { Reply = body.Byte() },
            _ => new NationCommand(kind, nation, subject),
        };
    }
}

/// <summary>A nation as the client keeps it: who it is, when it votes, its laws and what it holds.</summary>
public sealed record NationSheet(int Id)
{
    /// <summary>The parts it goes with, by the client's number for them all together.</summary>
    private const int ForItsCitizens = 17;

    /// <summary>When the vote that goes on began or, outside of it, when the next one does: a mandate lasts until the end of that one (bYu).</summary>
    public DateTimeOffset VotesSince { get; init; }
    public TimeSpan Voting { get; init; }
    public TimeSpan Between { get; init; }
    public bool IsVoting { get; init; }
    public IReadOnlyCollection<long> Laws { get; init; } = [];

    /// <summary>Whether whoever governs has still not changed them since it was chosen, which it does once for nothing.</summary>
    public bool MayChangeLaws { get; init; }

    /// <summary>The world of its prison and where one comes to in it; the client knows by it whether somebody is a prisoner.</summary>
    public (short World, int X, int Y, short Altitude) Prison { get; init; }

    /// <summary>How it gets on with others: -1 enemies, 1 allies.</summary>
    public IReadOnlyDictionary<int, int> Links { get; init; } = new Dictionary<int, int>();
    public IReadOnlyList<HeldTerritory> Territories { get; init; } = [];
    public Minister? Governor { get; init; }

    /// <summary>What it has asked others for, as in <see cref="Links"/>.</summary>
    public IReadOnlyDictionary<int, int> Asked { get; init; } = new Dictionary<int, int>();

    public byte[] Pack()
    {
        WireWriter writer = new WireWriter().Byte(ForItsCitizens).Int(Id);
        writer.Long((long)Voting.TotalSeconds).Long((long)Between.TotalSeconds).Moment(VotesSince).Bool(IsVoting);
        writer.Bool(MayChangeLaws).Short(Laws.Count);
        foreach (long law in Laws)
            writer.Long(law);
        writer.Short(Links.Count);
        foreach (var (other, link) in Links)
            writer.Int(other).Byte(link);
        writer.Short(Asked.Count);
        foreach (var (other, link) in Asked)
            writer.Int(other).Byte(link);
        writer.Short(Prison.World).Int(Prison.X).Int(Prison.Y).Short(Prison.Altitude);
        writer.Bool(Governor is not null);
        Governor?.Write(writer);
        writer.Int(Territories.Count);
        foreach (HeldTerritory held in Territories)
            writer.Int(held.Protector).Long(held.Zone).Int(held.Nation).Long(held.Kamas).Float(held.Tax).Int(held.Granted).Int(held.Wishes);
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
