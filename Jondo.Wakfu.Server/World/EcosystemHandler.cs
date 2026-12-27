using System.Runtime.CompilerServices;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Crafts;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.World;

/// <summary>Keeps each player told of what lives and grows in the territory it is in: without that its client lets it plant no monsters.</summary>
public sealed class EcosystemHandler(Population population, TimeProvider clock) : IAsyncDisposable
{
    private static readonly TimeSpan Between = TimeSpan.FromSeconds(10);

    private readonly ConditionalWeakTable<WakfuConnection, string> _known = [];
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
        _known.Remove(client);
        return LookAsync(client);
    }

    /// <summary>Tells a player what it does not know yet of the territory it is in.</summary>
    public async Task LookAsync(WakfuConnection client)
    {
        Protector? protector = client.Character is { Place: var place } ? _territories?.At(place) : null;
        Ecosystem? now = protector is null ? null : Of(protector);
        await Looked(client, protector, now);
        if (now is null)
            return;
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
        foreach (WakfuConnection client in population.Everybody())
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
            while (await timer.WaitForNextTickAsync(_stop.Token))
                await RefreshAsync();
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
