using System.Net;

namespace Jondo.Unity.Server.Network;

/// <summary>
/// Whose <c>X-Forwarded-For</c> is believed: the addresses and CIDR ranges of <c>JONDO_TRUSTED_PROXIES</c>, separated by
/// commas. Nobody's unless asked: the header is written by the caller, and believing anyone's would let whoever guesses
/// passwords choose a new address for each attempt.
/// </summary>
internal sealed class TrustedProxies
{
    internal const string Variable = "JONDO_TRUSTED_PROXIES";

    internal static TrustedProxies Current { get; } = new(Environment.GetEnvironmentVariable(Variable));

    private readonly List<IPNetwork> _networks = new();

    internal TrustedProxies(string? list)
    {
        foreach (string entry in (list ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (IPAddress.TryParse(entry, out var one))
            {
                one = Plain(one);
                _networks.Add(new IPNetwork(one, one.GetAddressBytes().Length * 8));
            }
            else if (IPNetwork.TryParse(entry, out var range)) _networks.Add(range);
            else Console.WriteLine($"[HAAPI] {Variable}: '{entry}' is neither an address nor a CIDR range; ignored.");
        }
    }

    /// <summary>
    /// The caller's address. Read from the right, where each proxy appends whom it heard: the first one that is not a
    /// trusted proxy is the caller, and what stands to its left is only what that caller claimed.
    /// </summary>
    internal string ClientOf(IPAddress remote, string? forwardedFor)
    {
        var client = Plain(remote);
        string[] hops = (forwardedFor ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (int i = hops.Length - 1; i >= 0 && Trusts(client); i--)
        {
            if (IPAddress.TryParse(hops[i], out var hop)) client = Plain(hop);
            else if (IPEndPoint.TryParse(hops[i], out var withPort)) client = Plain(withPort.Address);
            else break;
        }
        return client.ToString();
    }

    private bool Trusts(IPAddress address) => _networks.Any(network => network.Contains(address));

    private static IPAddress Plain(IPAddress address) => address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
}
