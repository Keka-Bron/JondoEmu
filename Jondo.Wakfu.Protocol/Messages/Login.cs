using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Protocol.Messages;

/// <summary>What the client says it is as soon as it connects.</summary>
public sealed record ClientVersion(byte Major, short Minor, byte Patch, string Build)
{
    public static ClientVersion Read(WireReader reader) =>
        new(reader.Byte(), reader.Short(), reader.Byte(), reader.ShortText());

    /// <summary>The same bytes the client compares its own version with.</summary>
    public byte[] ToBytes() =>
        new WireWriter().Byte(Major).Short(Minor).Byte(Patch).ShortText(Build).ToArray();
}

/// <summary>The RSA key (X.509 SubjectPublicKeyInfo) the credentials come back under, and the salt that goes with them.</summary>
public sealed record ServerPublicKey(long Salt, byte[] Key) : IToClient
{
    public void Write(WireWriter writer) => writer.Long(Salt).Raw(Key);
}

/// <summary>The clear text of a login and password, once decrypted.</summary>
public sealed record PasswordLogin(long Salt, string Login, string Password)
{
    public static PasswordLogin Read(WireReader reader) =>
        new(reader.Long(), reader.ShortText(), reader.ShortText());
}

/// <summary>The clear text of a launcher token, once decrypted.</summary>
public sealed record TokenLogin(long Salt, string Token)
{
    public static TokenLogin Read(WireReader reader) => new(reader.Long(), reader.ShortText());
}

/// <summary>Codes shared by the login answers; the client has a text for each.</summary>
public static class LoginCode
{
    public const int Accepted = 0;
    public const int WrongCredentials = 2;
    public const int AlreadyConnected = 3;
    public const int Banned = 5;
    /// <summary>«Server down for maintenance», in the client's words.</summary>
    public const int Maintenance = 9;
}

public sealed record DispatchLoginResult(int Code, DispatchAccount? Account) : IToClient
{
    public void Write(WireWriter writer)
    {
        writer.Byte(Code).Bool(Account is not null);
        Account?.Write(writer);
    }
}

/// <summary>The account as the server choice screen needs it.</summary>
public sealed record DispatchAccount(long AccountId, long SessionId, int Community, string Nickname)
{
    /// <summary>Restrictions of the account (chat, exchange...); none is ever set here.</summary>
    private const int FlagCount = 8;

    public void Write(WireWriter writer)
    {
        writer.Long(AccountId).Long(SessionId).Int(Community);
        for (int flag = 0; flag < FlagCount; flag++)
            writer.Bool(false);
        // No administration block, and an empty properties map: it takes the rest of the message, so nothing follows.
        writer.Text(Nickname).Bool(false);
    }
}

public sealed record LoginQueued(int Place) : IToClient
{
    public void Write(WireWriter writer) => writer.Int(Place);
}

public sealed record WorldTokenRequest(int ServerId, long? ForcedAccountId)
{
    public static WorldTokenRequest Read(WireReader reader) =>
        new(reader.Int(), reader.Bool() ? reader.Long() : null);
}

public sealed record WorldTokenResult(int Code, string Token) : IToClient
{
    public void Write(WireWriter writer) => writer.Byte(Code).LongText(Token);
}

/// <summary>The token of the server choice, handed to the world.</summary>
public sealed record WorldLogin(string Token, string Extra)
{
    public static WorldLogin Read(WireReader reader) => new(reader.LongText(), reader.LongText());
}

public sealed record WorldLoginResult(int Code, WorldAccount? Account, int Detail = 0) : IToClient
{
    /// <summary>The refusals that carry a number: how long a ban lasts, how far a limit is.</summary>
    private static bool HasDetail(int code) => code is 5 or 6 or 121;

    public void Write(WireWriter writer)
    {
        writer.Byte(Code);
        if (HasDetail(Code))
            writer.Int(Detail);
        if (Account is null)
            return;
        byte[] bytes = Account.ToBytes();
        writer.Short(bytes.Length).Raw(bytes);
    }
}

public sealed record WorldSelectionResult(int Code) : IToClient
{
    public void Write(WireWriter writer) => writer.Byte(Code);
}
