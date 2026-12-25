using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server;

namespace Jondo.Wakfu.Tests;

/// <summary>Lets anybody in; the account's number is how long its name is.</summary>
internal sealed class FakeAccounts : IWakfuAccounts
{
    public const string Staff = "the-staff";

    public LoginAnswer ByPassword(string login, string password, string remoteIp) =>
        new(LoginCode.Accepted, new WakfuAccount(login.Length, login, login) { Staff = login == Staff });

    public LoginAnswer ByLauncherToken(string token, string remoteIp) => ByPassword(token, "", remoteIp);
}
