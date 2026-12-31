using System.Runtime.CompilerServices;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Crafts;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.World;

/// <summary>Keeps each player told of what lives and grows in the territory it is in: without that its client lets it plant no monsters.</summary>
public sealed class EcosystemHandler(Population population, TimeProvider clock) : IAsyncDisposable
{
    private static readonly TimeSpan Between = TimeSpan.FromSeconds(10);

    /// <summary>Ours: how long after the time its walk says a client is given to step over a border.</summary>
    internal static readonly TimeSpan Slack = TimeSpan.FromMilliseconds(500);

    private static readonly IReadOnlyDictionary<int, int> Nothing = new Dictionary<int, int>();

    private readonly ConditionalWeakTable<WakfuConnection, string> _known = [];

    /// <summary>Those on their way to a border, with the walk that takes them there.</summary>
    private readonly ConditionalWeakTable<WakfuConnection, object> _crossing = [];
    private readonly CancellationTokenSource _stop = new();
    private Task _watching = Task.CompletedTask;
    private Territories? _territories;
    private ResourceFields? _fields;

    public void UseClient(Territories territories, ResourceFields fields)
    {
        (_territories, _fields) = (territories, fields);
        _watching = WatchAsync();
    }

    /// <summary>Told of where each player is, and of what lives there; of nothing when it is nobody's land.</summary>
    public Func<WakfuConnection, Protector?, Ecosystem?, Task> Looked { get; set; } = (_, _, _) => Task.CompletedTask;

    /// <summary>Somebody has come into a world, whose client knows nothing of it.</summary>
    public Task ArriveAsync(WakfuConnection client)
    {
        _crossing.Remove(client);
        _known.Remove(client);
        return LookAsync(client);
    }

    /// <summary>
    /// Somebody walks. Its client is in another territory once the one it draws steps over the border, and then it forgets
    /// what it had been told and shuts the window of what lives there until it is told again: telling it as soon as it
    /// starts to walk leaves it without.
    /// </summary>
    public Task WalkedAsync(WakfuConnection client)
    {
        IReadOnlyList<Place> cells = client.Walk;
        int border = cells.Count - 1;
        while (border > 0 && _territories?.KeeperAt(cells[border])?.Id == _territories?.KeeperAt(cells[border - 1])?.Id)
            border--;
        _crossing.Remove(client);
        if (border <= 0)
            return LookAsync(client);
        _known.Remove(client);
        object walk = new();
        _crossing.AddOrUpdate(client, walk);
        _ = CrossAsync(client, walk, client.WalkPace * border + Slack);
        return Task.CompletedTask;
    }

    private async Task CrossAsync(WakfuConnection client, object walk, TimeSpan after)
    {
        try
        {
            await Task.Delay(after, clock, _stop.Token);
            if (!_crossing.TryGetValue(client, out object? last) || last != walk)
                return;                                  // it has gone another way
            _crossing.Remove(client);
            await LookAsync(client);
            _known.Remove(client);                       // for a client that was slower than this, the next round tells it again
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException)
        {
        }
    }

    /// <summary>Tells a player what it does not know yet of the territory it is in.</summary>
    public async Task LookAsync(WakfuConnection client)
    {
        Protector? protector = client.Character is { Place: var place } ? _territories?.At(place) : null;
        Ecosystem? now = protector is null ? null : Of(protector);
        await Looked(client, protector, now);
        // A client learns nowhere else which territory it is in: without it the window of the weather breaks as it opens (bUM.erz). Nothing is
        // wanted in a capital, and told so it leaves the panel of what lives there shut.
        now ??= client.Character is { Place: var there } && _territories?.CapitalAt(there) is { } capital ? new Ecosystem(capital.Id, Nothing, Nothing) : null;
        if (now is null)
        {
            _known.Remove(client);                       // its client has thrown it away
            return;
        }

        string all = $"{now.Territory}|{string.Join(',', now.Monsters)}|{string.Join(',', now.Resources)}";
        if (_known.TryGetValue(client, out string? known) && known == all)
            return;
        _known.AddOrUpdate(client, all);
        await client.SendAsync(now);
    }

    /// <summary>What lives and grows in the territory of somebody.</summary>
    public Ecosystem Of(Protector protector)
    {
        Territory land = _territories!.LandOf(protector);
        IReadOnlyDictionary<int, int> monsters = population.Monsters!.CountIn(land), resources = _fields!.Count(land);
        return new Ecosystem(land.Id, protector.Monsters.Select(wanted => wanted.Family).Union(land.Families).ToDictionary(family => family, family => monsters.GetValueOrDefault(family)),
            protector.Resources.Select(wanted => wanted.Family).Union(resources.Keys).ToDictionary(kind => kind, kind => resources.GetValueOrDefault(kind)));
    }

    internal async Task RefreshAsync()
    {
        foreach (WakfuConnection client in population.Everybody().Where(client => !_crossing.TryGetValue(client, out _)))
        {
            try
            {
                await LookAsync(client);
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException)
            {
                // A player can disconnect after the snapshot, including during a weather update.
                _known.Remove(client);
            }
        }
    }

    private async Task WatchAsync()
    {
        using var timer = new PeriodicTimer(Between, clock);
        try
        {
            await timer.EachAsync(RefreshAsync, _stop.Token);
        }
        catch (OperationCanceledException)
        {
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await _watching;
        _stop.Dispose();
    }
}
