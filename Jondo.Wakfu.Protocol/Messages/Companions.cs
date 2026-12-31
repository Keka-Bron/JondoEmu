using System.Text;
using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>A companion of an account: somebody the player plays in its fights besides its own character.</summary>
/// <param name="Kind">Its row in the table of monsters.</param>
/// <param name="Name">What its player calls it; empty is the name of its kind.</param>
public sealed record CompanionSheet(long Uid, int Kind, long AccountId, long Experience, string Name)
{
    /// <summary>The version of the client whose form the items are in.</summary>
    private const int ItemsVersion = 10094004;

    public int Health { get; init; }

    /// <summary>What it wears, and where.</summary>
    public IReadOnlyList<(int Position, ItemSheet Item)> Worn { get; init; } = [];

    public void Write(WireWriter writer)
    {
        writer.Long(Uid).Short(Kind).Long(AccountId).Long(Experience);
        byte[] name = Encoding.UTF8.GetBytes(Name);
        writer.Int(name.Length).Raw(name);
        writer.Bool(true);                               // the account has it for good
        writer.Int(Health).Int(Health).Int(ItemsVersion);
        WriteWorn(writer, Worn);
    }

    internal static void WriteWorn(WireWriter writer, IReadOnlyList<(int Position, ItemSheet Item)> worn)
    {
        writer.Short(worn.Count);
        foreach (var (position, item) in worn)
        {
            writer.Short(position);
            item.Write(writer);
        }

        writer.Short(0);                                 // and nothing locked
    }
}

/// <summary>All of an account together: without it the client lets nobody go along with its character.</summary>
/// <param name="Points">What the levels of all its characters and companions are worth; its client looks up the rank in its own table.</param>
public sealed record Company(long AccountId, long Leader, int Points) : IToClient
{
    /// <summary>The place of this among all that the client keeps with the account.</summary>
    private const int CharactersBlock = 0, CompanyBlock = 1;

    /// <summary>The client checks the highest owned character level for the kamas market.</summary>
    public IReadOnlyDictionary<long, int> CharacterLevels { get; init; } = new Dictionary<long, int>();

    public int Nation { get; init; }
    public long GuildId { get; init; }
    public string GuildName { get; init; } = "";

    public void Write(WireWriter writer)
    {
        byte[] guild = Encoding.UTF8.GetBytes(GuildName);
        writer.Int(CharacterLevels.Count == 0 ? 1 : 2);
        if (CharacterLevels.Count > 0)
        {
            writer.Int(CharactersBlock).Int(CharacterLevels.Count);
            foreach (var (id, level) in CharacterLevels)
                writer.Long(id).Short(level);
        }
        writer.Int(CompanyBlock).Long(AccountId).Long(Leader).Int(Nation).Long(GuildId).Int(guild.Length).Raw(guild).Int(Points).Bool(true);
    }
}

/// <summary>All the companions of an account.</summary>
public sealed record CompanionList(IReadOnlyList<CompanionSheet> Companions) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Byte(Companions.Count);
        foreach (CompanionSheet companion in Companions)
            companion.Write(writer);
    }
}

/// <summary>The companions of an account once one of them is no longer there.</summary>
public sealed record CompanionsLeft(IReadOnlyList<CompanionSheet> Companions) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Byte(Companions.Count);
        foreach (CompanionSheet companion in Companions)
            companion.Write(writer);
        writer.Bool(true);                               // those it does not say are gone
    }
}

public sealed record CompanionArrives(CompanionSheet Companion) : IToClient
{
    public void Write(WireWriter writer) => Companion.Write(writer);
}

public sealed record CompanionNamed(long Uid, string Name) : IToClient
{
    public void Write(WireWriter writer)
    {
        byte[] name = Encoding.UTF8.GetBytes(Name);
        writer.Long(Uid).Int(name.Length).Raw(name);
    }
}

/// <summary>All the experience a companion has now.</summary>
public sealed record CompanionLearns(long Uid, long Experience) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(Uid).Long(Experience);
}

/// <summary>What a companion wears now.</summary>
/// <param name="Worn">Null when nothing could be changed.</param>
/// <param name="Incomplete">Not all that its player wanted.</param>
public sealed record CompanionWears(long Uid, IReadOnlyList<(int Position, ItemSheet Item)>? Worn, bool Incomplete) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Long(Uid).Bool(Incomplete).Bool(Worn is not null);
        if (Worn is not null)
            CompanionSheet.WriteWorn(writer, Worn);
    }
}

/// <summary>How it has gone to take somebody of the own account into the party.</summary>
public sealed record FollowerAnswer(int Error) : IToClient
{
    public const int Ok = 1, BadPlace = 2, FullParty = 11, Dead = 13, LeaderInFight = 14, Unknown = 15;

    public void Write(WireWriter writer) => writer.Byte(Error);
}

/// <summary>Whether a player plays another of its characters from now on; its client waits for this.</summary>
/// <param name="Hero">The one it has asked for.</param>
public sealed record HeroLeadAnswer(int Error, long Hero) : IToClient
{
    public const int Ok = 0, AlreadyLeads = 1, InFight = 2, Dead = 3, InHavenBag = 4, WrongPlace = 5;

    public void Write(WireWriter writer) => writer.Byte(Error).Long(Hero);
}

/// <summary>Something about one companion: into the party, back into an item, all it wears off.</summary>
public readonly record struct CompanionRequest(long Uid)
{
    public static CompanionRequest Read(WireReader body) => new(body.Long());
}

public sealed record CompanionNameRequest(long Uid, string Name)
{
    public static CompanionNameRequest Read(WireReader body)
    {
        long uid = body.Long();
        return new CompanionNameRequest(uid, Encoding.UTF8.GetString(body.Raw(body.Byte())));
    }
}

/// <summary>The changes a player makes to what a companion wears; no item takes off whatever is there.</summary>
public sealed record CompanionWearRequest(long Uid, IReadOnlyList<(int Position, long? Item)> Changes)
{
    public static CompanionWearRequest Read(WireReader body)
    {
        long uid = body.Long();
        var changes = new (int, long?)[body.Short()];
        for (int at = 0; at < changes.Length; at++)
        {
            bool puts = body.Bool();
            int position = body.Byte();
            changes[at] = (position, puts ? body.Long() : null);
        }

        return new CompanionWearRequest(uid, changes);
    }
}
