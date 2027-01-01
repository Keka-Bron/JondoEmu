using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>Numbered values the client keeps with the account.</summary>
public enum AccountFlag
{
    AntiAddiction = 2,
    CharacterSlots = 3,
    VaultUpgrade = 4,
    OuginakAccess = 10,
}

/// <summary>The account as the world hands it over: a part container with a single part.</summary>
public sealed record WorldAccount(long AccountId, string Login, string Nickname, int Community)
{
    private const int MainPart = 0;

    /// <summary>One bit for each staff right.</summary>
    private const int RightWords = 4;

    public bool Staff { get; init; }
    public long SubscriptionEnd { get; init; }

    public IReadOnlyDictionary<AccountFlag, long> Flags { get; init; } = new Dictionary<AccountFlag, long>();

    public byte[] ToBytes()
    {
        WireWriter main = new WireWriter()
            .Long(AccountId)
            .Long(0)
            .Int(0)
            .Int(0)
            .Byte(0)
            .Moment(SubscriptionEnd);
        for (int word = 0; word < RightWords; word++)
            main.Int(Staff && word == 1 ? 1 : 0); // STAFF (32). No general administrator rights.
        main.ShortText(Login).ShortText(Nickname).Int(Community);
        main.Int(0);
        main.Long(0).Long(0);
        main.Short(Flags.Count);
        foreach ((AccountFlag flag, long value) in Flags)
            main.Byte((int)flag).Long(value);
        return SerialParts.Pack((MainPart, main.ToArray()));
    }
}
