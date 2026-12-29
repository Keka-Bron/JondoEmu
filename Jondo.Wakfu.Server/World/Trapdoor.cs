using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.World;

/// <summary>A floor that alternates between safe and open. Players in the same room see the same phase.</summary>
public sealed record Trapdoor(int HalfPeriodMs, Deed Fall)
{
    internal bool OpenAt(long milliseconds) => milliseconds / HalfPeriodMs % 2 != 0;

    // Check the part of the walk spent on the trap, including a change of state during the step.
    internal bool Catches(long start, TimeSpan perCell, int step)
    {
        long arrival = start + (long)(perCell * step).TotalMilliseconds;
        return OpenAt(arrival) || OpenAt(arrival + (long)perCell.TotalMilliseconds - 1);
    }
}

public sealed partial class Scenery
{
    internal TimeProvider Clock { get; set; } = TimeProvider.System;
    internal Func<WakfuConnection, Deed, Task> FallAsync { get; set; } = (_, _) => Task.CompletedTask;
    internal void Forget(WakfuConnection client) => _views.Remove(client);

    private long Now => Clock.GetUtcNow().ToUnixTimeMilliseconds();

    /// <summary>What the client draws for the trapdoor of the temple (2116): the floor whole, and the hole.</summary>
    private const short Shut = 0, Open = 1;

    private ElementState Floor(WorldElement element, Trapdoor trap) =>
        AsMade(element) with { Blocks = false, Usable = false, State = trap.OpenAt(Now) ? Open : Shut };

    private static bool On(Place cell, WorldElement element) =>
        cell.X == element.X && cell.Y == element.Y && cell.Altitude == element.Altitude;

    internal async Task<bool> FallsAsync(WakfuConnection client, IReadOnlyList<Place> cells, TimeSpan perCell)
    {
        if (!_stages.Contains(cells[0].World) || Elements is null)
            return false;
        foreach (var rule in _stages[cells[0].World])
        {
            if (rule.Trap is not { HalfPeriodMs: > 0 } trap ||
                Elements.Of(rule.World).GetValueOrDefault(rule.Element) is not { } floor)
                continue;
            for (int step = 1; step < cells.Count; step++)
            {
                if (!On(cells[step], floor) || !Holds(client, rule.When) || !trap.Catches(Now, perCell, step))
                    continue;
                await FallAsync(client, trap.Fall);
                return true;
            }
        }
        return false;
    }

    private async Task AlternateAsync(WakfuConnection client, View view, WorldElement floor, Trapdoor trap, long world)
    {
        try
        {
            while (true)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(trap.HalfPeriodMs - Now % trap.HalfPeriodMs), Clock);
                await view.Turn.WaitAsync();
                bool drops;
                try
                {
                    if (!_views.TryGetValue(client, out var current) || current != view || view.World != world
                        || client.Character is not { Place: var place } || place.World != world || view.Shown.GetValueOrDefault(floor.Id)?.Trap != trap)
                        return;
                    var state = Floor(floor, trap);
                    await client.SendAsync(new ElementChanges(state));
                    drops = state.State == Open && On(place, floor);
                }
                finally { view.Turn.Release(); }
                if (drops && client.Character is { Place: var at } && at.World == world && On(at, floor))
                    await FallAsync(client, trap.Fall);
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or OperationCanceledException)
        {
            // The connection closed between two phases.
        }
        finally
        {
            await view.Turn.WaitAsync();
            try { view.Timers.Remove(floor.Id); }
            finally { view.Turn.Release(); }
        }
    }
}
