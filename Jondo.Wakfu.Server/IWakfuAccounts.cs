namespace Jondo.Wakfu.Server;

/// <summary>An account as the login needs it.</summary>
public sealed record WakfuAccount(long Id, string Login, string Nickname)
{
    /// <summary>Whether it may give the server orders from the chat.</summary>
    public bool Staff { get; init; }

    /// <summary>Whether the server plays it by itself: it is nobody's.</summary>
    public bool IsSimulated { get; init; }
}

/// <summary>What came of a login: the account, or the code that says why not (<see cref="Protocol.Messages.LoginCode"/>).</summary>
public readonly record struct LoginAnswer(int Code, WakfuAccount? Account);

/// <summary>Where the accounts come from.</summary>
public interface IWakfuAccounts
{
    LoginAnswer ByPassword(string login, string password, string remoteIp);

    /// <summary>The token the launcher handed to the client.</summary>
    LoginAnswer ByLauncherToken(string token, string remoteIp);
}
