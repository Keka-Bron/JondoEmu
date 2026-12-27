using System.Collections.Concurrent;
using System.Security.Cryptography;
using Jondo.Wakfu.Protocol.Messages;

namespace Jondo.Wakfu.Server.Bots;

/// <summary>
/// The accounts of the simulated players, which are nowhere but here: whoever asks for one of the others is sent on to
/// the real ones. They have no password; each time one comes in it is given a word that works once.
/// </summary>
internal sealed class SimulatedAccounts(IWakfuAccounts people) : IWakfuAccounts
{
    /// <summary>Clear of any number that an account of somebody will ever have.</summary>
    public const long First = 1L << 48;

    private const int WordLength = 24;

    private readonly ConcurrentDictionary<string, WakfuAccount> _expected = new();

    public LoginAnswer ByPassword(string login, string password, string remoteIp) => people.ByPassword(login, password, remoteIp);

    public LoginAnswer ByLauncherToken(string token, string remoteIp) =>
        _expected.TryRemove(token, out WakfuAccount? account) ? new LoginAnswer(LoginCode.Accepted, account) : people.ByLauncherToken(token, remoteIp);

    /// <summary>The word with which one of them comes in, once.</summary>
    public string Expect(long account, string name)
    {
        string word = Convert.ToHexString(RandomNumberGenerator.GetBytes(WordLength));
        _expected[word] = new WakfuAccount(account, name, name) { IsSimulated = true };
        return word;
    }

    public void Forget(string word) => _expected.TryRemove(word, out _);
}
