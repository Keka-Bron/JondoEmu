using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Content;
using Gate = Jondo.Unity.World.Content.RoomGateContent.Gate;
using Target = Jondo.Unity.World.Content.InteractiveTriggerContent.Target;

namespace Jondo.Unity.Server.Managers;

/// <summary>
/// The gates a dungeon's party opens (<see cref="RoomGateContent"/>), which stand before doors and are gates like any
/// other (<see cref="InteractiveTriggers"/>). One with slabs is open while each of them is held, and a while longer;
/// one without, from a win in its room until none of the winners is there any more.
/// </summary>
/// <remarks>
/// «Il y a deux dalles de part et d'autre et il suffit de placer un personnage sur chacune des 4 dalles pour ouvrir
/// les 2 grilles» (Dofus pour les noobs, «Temple du Grand Ougah»). INFERRED: how long a gate stands open once its slabs are left;
/// without it the four who hold them could never go through.
/// </remarks>
internal static class RoomGates
{
    private static readonly object Sync = new();
    private static IReadOnlyList<Gate>? _gates;
    private static readonly HashSet<(long Map, int Element)> _open = [];
    private static readonly Dictionary<long, HashSet<long>> _winners = [];

    /// <summary>A second: how often a gate that stands open looks whether somebody still keeps it so. Tests shorten it.</summary>
    internal static TimeSpan Pace { get; set; } = TimeSpan.FromSeconds(1);

    internal static IReadOnlyList<Gate> All
    {
        get { lock (Sync) return _gates ??= RoomGateContent.Load(Paths.ContentFile(RoomGateContent.AuthoredFile)); }
    }

    internal static void Forget()
    {
        lock (Sync) { _gates = null; _winners.Clear(); }
    }

    internal static IEnumerable<Target> Targets() => All.Select(gate => new Target(gate.Map, gate.Element, [], [gate.Door]));

    /// <summary>
    /// Who stands on a map: players, simulated ones among them, and heroes, each on a cell of his own. A hero left
    /// behind counts as the player he is.
    /// </summary>
    private static IEnumerable<(long Character, int Cell)> Standing(long map)
        => SessionRegistry.OnMap(map)
            .Where(s => !s.State.IsInFight && s.State.PendingMovementMapId == 0)
            .Select(s => (s.CharacterId, s.State.CellId))
            .Concat(CompanionPresence.On(map).Select(hero => (hero.Character.Id, hero.Cell)))
            .DistinctBy(who => who.Item1);

    internal static bool Held(Gate gate, IEnumerable<(long Character, int Cell)> standing)
        => gate.Slabs.Length > 0 && gate.Slabs.All(standing.Select(who => who.Cell).ToHashSet().Contains);

    private static bool Kept(Gate gate)
    {
        if (gate.Slabs.Length > 0) return Held(gate, Standing(gate.Map));
        HashSet<long> winners;
        lock (Sync) winners = _winners.TryGetValue(gate.Map, out var won) ? [.. won] : [];
        // One of them in a fight there again is there still.
        return winners.Count > 0 && (SessionRegistry.OnMap(gate.Map).Any(s => winners.Contains(s.CharacterId))
                                     || CompanionPresence.On(gate.Map).Any(hero => winners.Contains(hero.Character.Id)));
    }

    /// <summary>
    /// The slab somebody simulated stands on or may take, in the room his party's leader is in: whichever nobody holds,
    /// on any side of it. Of two who came to the same one, the first keeps it. -1 when there is none for him.
    /// </summary>
    internal static int SlabFor(long map, long character)
    {
        var slabs = All.Where(gate => gate.Map == map).SelectMany(gate => gate.Slabs).ToList();
        if (slabs.Count == 0) return -1;
        var others = Standing(map).Where(who => who.Character != character).ToList();
        int own = SessionRegistry.FindByCharacter(character)?.State.CellId ?? -1;
        if (slabs.Contains(own) && !others.Any(who => who.Cell == own && who.Character < character)) return own;
        return slabs.FirstOrDefault(slab => others.All(who => who.Cell != slab), -1);
    }

    /// <summary>Somebody has stopped on a cell: on the last free slab of a gate, it opens.</summary>
    internal static async Task SteppedAsync(long map, int cell)
    {
        foreach (var gate in All.Where(g => g.Map == map && g.Slabs.Contains(cell)))
            if (Kept(gate)) await OpenAsync(gate);
    }

    /// <summary>A character, played or a hero, has won a fight in a room: its gates open for those who did.</summary>
    internal static void Won(long map, long character)
    {
        var gates = All.Where(g => g.Map == map && g.Slabs.Length == 0).ToList();
        if (gates.Count == 0 || character <= 0) return;
        lock (Sync)
        {
            if (!_winners.TryGetValue(map, out var winners)) _winners[map] = winners = [];
            winners.Add(character);
        }
        foreach (var gate in gates) _ = OpenAsync(gate);
    }

    private static async Task OpenAsync(Gate gate)
    {
        lock (Sync) if (!_open.Add((gate.Map, gate.Element))) return;
        await InteractiveTriggers.SetAsync(gate.Map, [(gate.Element, InteractiveTriggers.OpenState)]);
        Console.WriteLine($"[RoomGates] The gate {gate.Element} of {gate.Map} opens.");
        _ = ShutLaterAsync(gate);
    }

    private static async Task ShutLaterAsync(Gate gate)
    {
        try
        {
            for (int left = 0; left <= gate.ShutsAfter; left = Kept(gate) ? 0 : left + 1) await Task.Delay(Pace);
        }
        catch (Exception ex) { Console.WriteLine($"[RoomGates] The gate {gate.Element} of {gate.Map}: {ex.Message}"); }
        await InteractiveTriggers.SetAsync(gate.Map, [(gate.Element, InteractiveTriggers.ClosedState)]);
        lock (Sync)
        {
            _open.Remove((gate.Map, gate.Element));
            if (gate.Slabs.Length == 0 && !_open.Any(o => o.Map == gate.Map)) _winners.Remove(gate.Map);
        }
        Console.WriteLine($"[RoomGates] The gate {gate.Element} of {gate.Map} shuts.");
        // Somebody took the last slab while it was shutting.
        if (Kept(gate)) await OpenAsync(gate);
    }
}
