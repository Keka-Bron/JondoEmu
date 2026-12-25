using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace Jondo.Wakfu.Server;

/// <summary>The passes from the login to the world. Each one opens the door once, and not for long.</summary>
public sealed class WorldTickets(TimeProvider clock)
{
    private static readonly TimeSpan Life = TimeSpan.FromMinutes(2);

    private readonly ConcurrentDictionary<string, (WakfuAccount Account, DateTimeOffset Until)> _open = new();

    public string Issue(WakfuAccount account)
    {
        DateTimeOffset now = clock.GetUtcNow();
        foreach (var (old, ticket) in _open)
            if (ticket.Until < now)
                _open.TryRemove(old, out _);

        string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
        _open[token] = (account, now + Life);
        return token;
    }

    public WakfuAccount? Redeem(string token) =>
        _open.TryRemove(token, out var ticket) && ticket.Until >= clock.GetUtcNow() ? ticket.Account : null;
}
