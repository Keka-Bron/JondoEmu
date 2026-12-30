using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server;

namespace Jondo.Unity.Server.Wakfu;

/// <summary>The accounts of the emulator, the same ones the Dofus clients use, as the Wakfu login asks for them.</summary>
internal sealed class WakfuAccounts : IWakfuAccounts
{
    public LoginAnswer ByPassword(string login, string password, string remoteIp)
        => DatabaseManager.ValidateAccountCredentials(login, password, remoteIp, out var account, out _) && account is not null
            ? Admit(account)
            : new LoginAnswer(LoginCode.WrongCredentials, null);

    /// <summary>The token the launcher service gave to a client started from the launcher.</summary>
    public LoginAnswer ByLauncherToken(string token, string remoteIp)
    {
        long id = ClientLaunchRegistry.ResolveToken(token);
        return id > 0 && DatabaseManager.GetAccountById(id) is { } account
            ? Admit(account)
            : new LoginAnswer(LoginCode.WrongCredentials, null);
    }

    private static LoginAnswer Admit(DatabaseManager.DbAccount account)
        // The client's text for a banned account is the nearest known to one that is not active.
        => Sanctions.IsBanned(account.Id) || !DatabaseManager.IsAccountActive(account.Id)
            ? new LoginAnswer(LoginCode.Banned, null)
            : new LoginAnswer(LoginCode.Accepted, new WakfuAccount(account.Id, account.Login, NicknameOf(account))
            {
                Staff = DatabaseManager.GetAccountRole(account.Id) >= Launcher.Roles.Moderador,
            });

    /// <summary>What the others see: never the login, which is half of what is needed to get in.</summary>
    private static string NicknameOf(DatabaseManager.DbAccount account)
        => string.IsNullOrWhiteSpace(account.Nickname) ? $"Player{account.Id}" : account.Nickname;
}
