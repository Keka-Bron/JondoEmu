using Jondo.Unity.ServerMods;

namespace Heroes.Server;

/// <summary>
/// The heroes gathering in parallel what their master queued (HeroesSimultaneousHarvesting).
/// </summary>
/// <remarks>
/// The queue stays the client's own. It offers what waits in it, each free hero takes one resource at most, and
/// what nobody takes waits there to be offered again. So emptying the queue leaves nothing behind here.
/// </remarks>
internal sealed partial class HeroGroups
{
    private sealed record Harvest(Member Hero, HarvestSpot Spot, IReadOnlyList<int> Path)
    {
        public CancellationTokenSource Stop { get; } = new();
    }

    /// <summary>The resource each hero is on, from being sent to it until it is gathered. Under <see cref="_gate"/>.</summary>
    private readonly Dictionary<long, Harvest> _gathering = new();

    /// <summary>How long a hero waits for another resource before going back to his master.</summary>
    private static readonly TimeSpan BackAfter = TimeSpan.FromSeconds(1.5);

    // INFERRED, not measured on this client: a short path is walked and a longer one run, at the pace of the
    // earlier clients along the grid's lines, the only steps a path here has.
    private const int LongestWalk = 3, WalkMs = 480, RunMs = 170;

    /// <summary>The cells tried around a resource: a fish has hundreds in reach, and all may be across the water.</summary>
    private const int MostTried = 24;

    public bool HarvestsTogether => settings.HeroesSimultaneousHarvesting;

    internal bool IsHarvesting(long heroId)
    {
        lock (_gate) return _gathering.ContainsKey(heroId);
    }

    /// <summary>
    /// Sends the free heroes to these resources, in the order given and the nearest hero to each. Called with the
    /// master's turn held; the harvests go on after it returns.
    /// </summary>
    /// <returns>"ok" and the resources a hero is on, or why nobody goes.</returns>
    public async Task<(string Result, IReadOnlyList<int> Accepted)> HarvestAsync(ICharacterSession master, IReadOnlyList<int> elements)
    {
        if (!HarvestsTogether) return ("off", []);
        if (!master.IsInWorld) return ("world", []);
        if (master.IsInFight) return ("fight", []);
        var position = master.Position;
        if (movement.WalkableCells(position.MapId) is not { } cells) return ("map", []);

        var walkable = cells.ToHashSet();
        var accepted = new List<int>();
        var sent = new List<Harvest>();
        lock (_gate)
        {
            if (_stopping) return ("off", []);
            var here = (_byMaster.GetValueOrDefault(master.CharacterId) ?? [])
                .Where(hero => hero.Session.Position.MapId == position.MapId && !hero.Session.IsInFight).ToList();
            var free = here.Where(hero => !_gathering.ContainsKey(hero.CharacterId) && !_transitioning.Contains(hero.CharacterId)).ToList();
            var taken = here.Select(hero => hero.Session.Position.CellId).Append(position.CellId).ToHashSet();
            foreach (int element in elements.Distinct())
            {
                // Offered again before the client heard it was taken.
                if (here.Any(hero => _gathering.TryGetValue(hero.CharacterId, out var on) && on.Spot.ElementId == element))
                {
                    accepted.Add(element);
                    continue;
                }
                if (free.Count == 0 || harvests.FindHarvest(master, element) is not { } spot) continue;
                var nearest = free.Where(hero => harvests.CanHarvest(hero.Session, spot))
                    .Select(hero => (Hero: hero, Path: PathTo(spot, hero.Session.Position.CellId, walkable, taken)))
                    .Where(way => way.Path.Count > 0).OrderBy(way => way.Path.Count).FirstOrDefault();
                if (nearest.Hero == null) continue;

                var harvest = new Harvest(nearest.Hero, spot, nearest.Path);
                _gathering.Add(nearest.Hero.CharacterId, harvest);
                nearest.Hero.Session.Position = position with { CellId = nearest.Path[^1] };
                free.Remove(nearest.Hero);
                taken.Add(nearest.Path[^1]);
                accepted.Add(element);
                sent.Add(harvest);
            }
        }

        foreach (var harvest in sent)
        {
            if (harvest.Path.Count > 1)
                try { await movement.WalkFollowerAsync(master, harvest.Hero.CharacterId, harvest.Path); }
                catch (Exception ex) { log($"{harvest.Hero.CharacterId} could not be seen walking to {harvest.Spot.ElementId}: {ex.Message}"); }
            _ = Task.Run(() => GatherAsync(master, harvest));
        }
        return ("ok", accepted);
    }

    /// <summary>Lets go of the resources a master's heroes are on: these, or all of them when none is named.</summary>
    /// <returns>How many.</returns>
    public int CancelHarvests(long masterId, IReadOnlyList<int>? elements = null)
    {
        lock (_gate)
        {
            var stopped = _gathering.Values.Where(harvest => harvest.Hero.ControllerId == masterId
                && (elements is not { Count: > 0 } || elements.Contains(harvest.Spot.ElementId))).ToArray();
            foreach (var harvest in stopped) StopHarvest(harvest.Hero.CharacterId);
            return stopped.Length;
        }
    }

    private void StopHarvest(long heroId)
    {
        // Off the list at once, so that he follows his master again; what waits on the token ends on another
        // thread, since the gate is held here.
        if (_gathering.Remove(heroId, out var harvest)) _ = harvest.Stop.CancelAsync();
    }

    private async Task GatherAsync(ICharacterSession master, Harvest harvest)
    {
        var hero = harvest.Hero;
        try
        {
            int steps = harvest.Path.Count - 1;
            await Task.Delay(steps * (steps > LongestWalk ? RunMs : WalkMs), harvest.Stop.Token);
            var result = await harvests.HarvestAsync(master, hero.Session, harvest.Spot.ElementId, harvest.Stop.Token);
            if (result != HarvestResult.Harvested) log($"{hero.CharacterId} did not gather {harvest.Spot.ElementId}: {result}.");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { log($"{hero.CharacterId} could not gather {harvest.Spot.ElementId}: {ex.Message}"); }
        finally
        {
            lock (_gate)
                if (_gathering.GetValueOrDefault(hero.CharacterId) == harvest) _gathering.Remove(hero.CharacterId);
        }

        try { await ComeBackAsync(master, hero); }
        catch (Exception ex) { log($"{hero.CharacterId} could not go back: {ex.Message}"); }
    }

    /// <summary>With nothing more to gather, back beside the master, who may have walked on meanwhile.</summary>
    private async Task ComeBackAsync(ICharacterSession master, Member hero)
    {
        await Task.Delay(BackAfter);
        using var turn = await master.EnterTurnAsync();
        var position = master.Position;
        if (Find(hero.CharacterId) != hero || hero.ControllerId != master.CharacterId || IsHarvesting(hero.CharacterId)
            || !master.IsInWorld || master.IsInFight || hero.Session.IsInFight || hero.Session.Position.MapId != position.MapId
            || movement.WalkableCells(position.MapId) is not { } cells) return;

        var walkable = cells.ToHashSet();
        var taken = Of(master.CharacterId).Where(other => other != hero && other.Session.Position.MapId == position.MapId)
            .Select(other => other.Session.Position.CellId).Append(position.CellId).ToHashSet();
        // Close enough already: walking to another side of him would only be fidgeting.
        int nearest = NearestFree(position.CellId, walkable, taken);
        if (movement.CellDistance(position.CellId, hero.Session.Position.CellId) > movement.CellDistance(position.CellId, nearest))
            await FollowAsync(master, hero, position, walkable, taken);
    }

    /// <summary>
    /// The shortest way to a free cell the resource can be gathered from, its first cell the hero's own; empty when
    /// there is none. Not onto the resource itself, which some of them allow.
    /// </summary>
    private IReadOnlyList<int> PathTo(HarvestSpot spot, int from, HashSet<int> walkable, HashSet<int> taken)
    {
        if (harvests.InReach(spot, from)) return [from];
        IReadOnlyList<int> best = [];
        foreach (int cell in walkable.Where(cell => cell != spot.CellId && !taken.Contains(cell) && harvests.InReach(spot, cell))
                     .OrderBy(cell => movement.CellDistance(from, cell)).Take(MostTried))
        {
            // No path is shorter than the distance, and the rest are farther still.
            if (best.Count > 0 && movement.CellDistance(from, cell) >= best.Count - 1) break;
            var path = movement.FindPath(from, cell, walkable);
            if (path.Count > 1 && (best.Count == 0 || path.Count < best.Count)) best = path;
        }
        return best;
    }
}