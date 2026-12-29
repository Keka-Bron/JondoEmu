using System.Text;
using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>One of a party, as its companions see it.</summary>
public sealed record PartyMember(long AccountId, long CharacterId, string Name, short Breed)
{
    public byte Sex { get; init; }
    /// <summary>It goes along with another character of the same player.</summary>
    public bool IsHero { get; init; }
    public bool Fights { get; init; }
    public bool IsDead { get; init; }
    public int Level { get; init; }
    public int? EffectiveLevel { get; init; }
    public long World { get; init; }
    public int X { get; init; }
    public int Y { get; init; }
    public int Altitude { get; init; }
    public int Health { get; init; }
    public int MostHealth { get; init; }

    private const int WhoPart = 0, FightPart = 1, DeadPart = 2, LevelPart = 3, PlacePart = 4, HealthPart = 5, CompanionPart = 6, LoweredPart = 7;

    /// <summary>The level it has not been lowered to.</summary>
    private const short NotLowered = -1;

    public byte[] Pack() => SerialParts.Pack(
        (WhoPart, new WireWriter().Long(AccountId).Long(CharacterId).ShortText(Name).Short(Breed).Bool(IsHero).Byte(Sex).ToArray()),
        (FightPart, new WireWriter().Bool(Fights).ToArray()),
        (DeadPart, new WireWriter().Bool(IsDead).ToArray()),
        Natural, Where, Healthy, Lowered);

    /// <summary>A companion one of the party brings; its number goes below zero.</summary>
    public static byte[] Pack(CompanionSheet companion)
    {
        var sheet = new WireWriter();
        companion.Write(sheet);
        return SerialParts.Pack(
            (WhoPart, new WireWriter().Long(companion.AccountId).Long(-companion.Uid).ShortText(companion.Name).Short(companion.Kind).Bool(false).Byte(0).ToArray()),
            (FightPart, new WireWriter().Bool(false).ToArray()),
            (DeadPart, new WireWriter().Bool(false).ToArray()),
            (CompanionPart, sheet.ToArray()));
    }

    /// <summary>
    /// Only what changes all the time. Not the health of one that fights: the client puts it on the very body it has in the fight, with the
    /// most of it too, and there it already follows it blow by blow.
    /// </summary>
    public byte[] PackNews() => SerialParts.Pack([(FightPart, new WireWriter().Bool(Fights).ToArray()), Natural, Where, .. Fights ? Array.Empty<(int, byte[])>() : [Healthy], Lowered]);

    /// <summary>Only where it is, and whether it fights: that is the same for the heroes that go along with it.</summary>
    public byte[] PackPlace() => SerialParts.Pack((FightPart, new WireWriter().Bool(Fights).ToArray()), Where);

    private (int, byte[]) Natural => (LevelPart, new WireWriter().Short(Level).ToArray());

    private (int, byte[]) Lowered => (LoweredPart, new WireWriter().Short(
        EffectiveLevel is int level && level > 0 && level < Level ? level : NotLowered).ToArray());

    private (int, byte[]) Where => (PlacePart, new WireWriter().Long(World).Int(X).Int(Y).Short(Altitude).ToArray());

    private (int, byte[]) Healthy => (HealthPart, new WireWriter().Int(Health).Int(MostHealth).Int(0).Int(0).ToArray());
}

/// <summary>What there is to know of some of a party; whoever is new to it joins it.</summary>
/// <param name="Id">Its kind in the highest byte.</param>
/// <param name="Leader">0 leaves whoever it was.</param>
public sealed record PartyUpdate(long Id, long Leader, IReadOnlyList<(long Id, byte[] Sheet)> Members) : IToClient
{
    public const byte Party = 1;

    public void Write(WireWriter writer)
    {
        writer.Long(Id).Bool(Leader != 0);
        if (Leader != 0)
            writer.Short(sizeof(long)).Long(Leader);
        else
            writer.Short(0);
        writer.Short(Members.Count);
        foreach (var (id, sheet) in Members)
            writer.Long(id).Short(sheet.Length).Raw(sheet);
    }
}

/// <summary>Somebody asks the player into its party.</summary>
public sealed record PartyInvitation(string From, long FromId) : IToClient
{
    public void Write(WireWriter writer) => writer.Byte(PartyUpdate.Party).ShortText(From).Long(FromId);
}

public sealed record PartyMembersLeft(long Id, IReadOnlyList<long> Members) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Long(Id);
        foreach (long member in Members)
            writer.Long(member);
    }
}

public sealed record PartyLeader(long New, long Old) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(New).Long(Old);
}

/// <summary>Why something with a party cannot be, by the client's numbers.</summary>
public sealed record PartyError(int Error) : IToClient
{
    public const int AlreadyInParty = 300, Oneself = 301, NoRights = 302, NotThere = 303, Refused = 304, Full = 307, Waiting = 308;

    public void Write(WireWriter writer) => writer.Byte(PartyUpdate.Party).Int(Error);
}

public sealed record PartyChat(Speaker From, string Text) : ChatLine(From, Text);

/// <summary>The player asks somebody, by name or by its number, into its party.</summary>
public sealed record PartyInviteRequest(string? Name, long CharacterId)
{
    public static PartyInviteRequest Read(WireReader body)
    {
        body.Byte();
        body.Long();                                     // its party, and which of its characters asks
        body.Long();
        return body.Byte() == 0 ? new(Encoding.UTF8.GetString(body.Raw(body.Byte())), 0) : new(null, body.Long());
    }
}

public sealed record PartyAnswerRequest(bool Accepted, long FromId)
{
    public static PartyAnswerRequest Read(WireReader body)
    {
        body.Byte();
        bool accepted = body.Bool();
        body.Raw(body.Byte());                           // who asked, and who was asked
        body.Raw(body.Byte());
        return new(accepted, body.Long());
    }
}

/// <summary>About one of the party: to leave it out, or to lead.</summary>
public sealed record PartyMemberRequest(long Party, long Member)
{
    public static PartyMemberRequest Read(WireReader body) => new(body.Long(), body.Long());
}
