using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Nations;

/// <summary>The four nations: how they are, and who becomes a citizen of them.</summary>
public sealed class NationHandler(IWakfuCharacters characters, TimeProvider clock, Action<string> log)
{
    private const int Amakna = 30, Bonta = 31, Brakmar = 32, Sufokia = 33;

    /// <summary>How each one gets on with the others until it says something else; the client knows no way in between.</summary>
    private const int Enemies = -1;

    /// <summary>All of them, by the client's numbers.</summary>
    public static readonly IReadOnlyList<int> All = [Amakna, Bonta, Brakmar, Sufokia];

    /// <summary>The laws every nation begins with: one is no citizen of it who helps its enemies.</summary>
    private static readonly long[] _firstLaws = [7, 8, 9, 15, 17, 18, 21, 22];

    /// <summary>Ours: how long a governor lasts, and how long one votes for the next.</summary>
    private static readonly TimeSpan _mandate = TimeSpan.FromDays(14), _voting = TimeSpan.FromDays(1);

    private IReadOnlyList<Protector> _protectors = [];

    /// <summary>What there is around somebody of the nation it has just joined.</summary>
    public Func<WakfuConnection, Task> Joined { get; set; } = _ => Task.CompletedTask;

    public void UseClient(string folder) => _protectors = Protector.All(folder);

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["NationJoinRequest"] = (client, body) => JoinAsync(client, body.Int());

        // The pages of the window on politics: what they show goes with the nations.
        foreach (string page in new[] { "ElectionRequest", "NationLawsRequest", "TerritoriesRequest", "DiplomacyRequest" })
            handlers[page] = (client, _) => ArriveAsync(client);
    }

    /// <summary>Shows the nations to somebody at their board.</summary>
    public Task ReadAsync(WakfuConnection client)
    {
        IReadOnlyDictionary<int, int> citizens = characters.Citizens();
        float all = Math.Max(1, All.Sum(nation => citizens.GetValueOrDefault(nation)));
        return client.SendAsync(new NationOffers([.. All.Select(nation => new NationOffer(
            nation, 0, citizens.GetValueOrDefault(nation) / all, "", _protectors.Count(protector => protector.Nation == nation), LinksOf(nation)))]));
    }

    private async Task JoinAsync(WakfuConnection client, int nation)
    {
        if (client.Character is not { Nation: 0 } character || !All.Contains(nation))
            return;
        client.Character = character = character with { Nation = nation };
        characters.Save(character);
        log($"character {character.Id} is a citizen of {nation} now");
        await client.SendAsync(new NationJoined(nation));
        await ArriveAsync(client);
        await Joined(client);
    }

    /// <summary>Tells a player how the nations are.</summary>
    public Task ArriveAsync(WakfuConnection client) => _protectors.Count == 0 ? Task.CompletedTask : client.SendAsync(new NationsNow([.. All.Select(SheetOf)]));

    private static IReadOnlyDictionary<int, int> LinksOf(int nation) => All.Where(other => other != nation).ToDictionary(other => other, _ => Enemies);

    private NationSheet SheetOf(int nation)
    {
        DateTimeOffset now = clock.GetUtcNow();
        return new NationSheet(nation)
        {
            Voting = _voting, Between = _mandate, VotesSince = DateTimeOffset.UnixEpoch + _mandate * Math.Floor((now - DateTimeOffset.UnixEpoch) / _mandate),
            Laws = _firstLaws, Links = LinksOf(nation),
            Territories = [.. _protectors.Where(protector => protector.Nation == nation).Select(protector => new HeldTerritory(protector.Id, nation))],
        };
    }
}
