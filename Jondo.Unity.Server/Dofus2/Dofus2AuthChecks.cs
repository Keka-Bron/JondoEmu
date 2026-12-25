using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>Who may not come in and why, the nickname an account without one chooses, and the server's state in the list.</summary>
internal static partial class Dofus2Auth
{
    /// <summary>The client this server's data and protocol are of.</summary>
    internal static readonly (uint Major, uint Minor, uint Release) ClientVersion = (2, 7, 6);

    /// <summary>What refuses this client before its password is looked at; null when nothing does.</summary>
    internal static IdentificationFailedMessage? RefusalOf(IdentificationMessage message)
    {
        // A client without a version is a tool; the real one always says it.
        var version = message.Version;
        if (version is { Major: > 0 } && (version.Major != ClientVersion.Major || version.Minor != ClientVersion.Minor))
            return new IdentificationFailedForBadVersionMessage
            {
                Reason = IdentificationFailureReasonEnum.BAD_VERSION,
                RequiredVersion = new Jondo.Dofus2.Protocol.Version
                    { Major = ClientVersion.Major, Minor = ClientVersion.Minor, Release = ClientVersion.Release },
            };
        return Program.IsShuttingDown ? new IdentificationFailedMessage { Reason = IdentificationFailureReasonEnum.IN_MAINTENANCE } : null;
    }

    /// <summary>The window for a banned account: with the end date, or without one when it is for good (date 0).</summary>
    internal static IdentificationFailedMessage? BanOf(long accountId)
    {
        if (!Sanctions.IsBanned(accountId)) return null;
        var until = Sanctions.Bans().FirstOrDefault(b => b.AccountId == accountId)?.UntilUtc;
        return new IdentificationFailedBannedMessage
        {
            Reason = IdentificationFailureReasonEnum.BANNED,
            BanEndDate = until is { } end ? new DateTimeOffset(DateTime.SpecifyKind(end, DateTimeKind.Utc)).ToUnixTimeMilliseconds() : 0,
        };
    }

    // --- The nickname ---

    /// <summary>Why this account may not take that nickname; 0 when it may.</summary>
    internal static uint NicknameRefusal(long accountId, string login, string nickname)
    {
        if (!AccountPublicIdentity.ValidName(nickname)) return NicknameErrorEnum.INVALID_NICK;
        if (nickname.Equals(login, StringComparison.OrdinalIgnoreCase)) return NicknameErrorEnum.SAME_AS_LOGIN;
        if (nickname.Contains(login, StringComparison.OrdinalIgnoreCase) || login.Contains(nickname, StringComparison.OrdinalIgnoreCase))
            return NicknameErrorEnum.TOO_SIMILAR_TO_LOGIN;
        long owner = DatabaseManager.AccountIdOfNickname(nickname);
        return (owner > 0 && owner != accountId) || AccountPublicIdentity.ProtectedNickname(nickname) ? NicknameErrorEnum.ALREADY_USED : 0;
    }

    private static async Task ChooseNicknameAsync(Dofus2Connection connection, string nickname)
    {
        if (connection.AccountId > 0 || !Waiting.TryGetValue(connection, out var login)) return;
        nickname = nickname.Trim();
        uint refusal;
        lock (AccountPublicIdentity.Gate)
        {
            refusal = NicknameRefusal(login.Account.Id, login.Account.Login, nickname);
            if (refusal == 0) SaveNickname(login.Account.Id, nickname);
        }
        if (refusal != 0)
        {
            await connection.SendAsync(new NicknameRefusedMessage { Reason = refusal });
            return;
        }
        Waiting.TryRemove(connection, out _);
        login.Account.Nickname = nickname;
        await connection.SendAsync(new NicknameAcceptedMessage());
        await AcceptAsync(connection, login.Account, login.Message);
    }

    private static void SaveNickname(long accountId, string nickname)
    {
        using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
        connection.Open();
        AccountPublicIdentity.EnsureSchema(connection);
        using var transaction = connection.BeginTransaction();
        AccountPublicIdentity.Apply(connection, transaction, accountId, nickname, AccountPublicIdentity.TagOf(accountId),
                                    DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        transaction.Commit();
    }

    // --- The server's state ---

    /// <summary>Tells every client that is choosing a server that this one's state has changed.</summary>
    public static async Task ShowStatusAsync(uint status)
    {
        foreach (var connection in Salts.Keys.Where(c => c.AccountId > 0 && !c.Closed))
            await connection.SendAsync(new ServerStatusUpdateMessage { Server = ServerOf(connection.AccountId, status) });
    }
}
