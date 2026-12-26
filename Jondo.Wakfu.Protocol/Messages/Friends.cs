using System.Text;
using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>One of the player's contacts: the account, and the character it plays or played last.</summary>
public sealed record Contact(long AccountId, string Name)
{
    public bool Online { get; init; }
    public int Breed { get; init; }
    public int Sex { get; init; }
    public long Experience { get; init; }

    internal ProtoWriter Pack() => new ProtoWriter().Number(1, AccountId).Text(2, Name).Flag(4, Online).Text(50, Name).Flag(51, false)
        .Number(52, Breed).Number(53, Sex).Text(54, "").Number(55, Experience);
}

public sealed record ContactList(IReadOnlyList<Contact> Friends, IReadOnlyList<Contact> Ignored) : IToClient
{
    public void Write(WireWriter writer)
    {
        var all = new ProtoWriter();
        foreach (Contact friend in Friends)
            all.Message(1, friend.Pack());
        foreach (Contact ignored in Ignored)
            all.Message(2, ignored.Pack());
        writer.Raw(all.ToArray());
    }
}

public sealed record FriendAdded(Contact Friend) : IToClient
{
    public void Write(WireWriter writer) =>
        writer.ShortText(Friend.Name).ShortText(Friend.Name).Long(Friend.AccountId).Short(Friend.Breed).Byte(Friend.Sex).Long(Friend.Experience);
}

public sealed record FriendRemoved(long AccountId) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(AccountId);
}

public sealed record FriendOnline(Contact Friend) : IToClient
{
    public void Write(WireWriter writer) => writer.ShortText(Friend.Name).ShortText(Friend.Name).ShortText("")
        .Long(Friend.AccountId).Short(Friend.Breed).Byte(Friend.Sex).Long(Friend.Experience);
}

public sealed record FriendOffline(Contact Friend) : IToClient
{
    public void Write(WireWriter writer) => writer.ShortText(Friend.Name).ShortText(Friend.Name).Long(Friend.AccountId);
}

public static class FriendRequests
{
    public static string ReadName(WireReader body) => Encoding.UTF8.GetString(body.Raw(body.Byte()));
}
