using System.Linq;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Managers;

/// <summary>
/// An account on one of the servers: whose the bank and the haven bag's chest are, shared by the characters it has
/// there and by none it has on another.
/// </summary>
public readonly record struct AccountOnServer(long AccountId, int ServerId)
{
    /// <summary>The account and the server a session plays on.</summary>
    public static AccountOnServer Of(GameSession session) => On(session.AccountId, session.ServerId);

    /// <summary>A character's, connected or not; account zero when there is no such character.</summary>
    public static AccountOnServer OfCharacter(long characterId)
    {
        var (account, server) = DatabaseManager.AccountAndServerOf(characterId);
        return On(account, server);
    }

    /// <summary>
    /// Where to pay an account when nothing says on which server: the one it is playing on, or else the one it
    /// has the most characters on.
    /// </summary>
    public static AccountOnServer Main(long accountId)
        => SessionRegistry.InWorld().FirstOrDefault(session => session.AccountId == accountId) is { } session
            ? Of(session) : On(accountId, DatabaseManager.MainServerOf(accountId));

    private static AccountOnServer On(long account, int server) => new(account, server > 0 ? server : DatabaseManager.DefaultServerId);

    public override string ToString() => $"{AccountId} on server {ServerId}";
}
