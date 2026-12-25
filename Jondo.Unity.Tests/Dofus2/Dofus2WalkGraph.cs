using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Dofus2;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>
/// Where a character that starts at the zaaps gets to on foot, by the server's own borders, doors, stairs, floor cells,
/// dungeons and the replies that take one elsewhere. Each place is a map and one of its floors: the cells joined to each other.
/// </summary>
internal sealed class Dofus2WalkGraph
{
    private readonly Dictionary<long, int[]> _floors = [];
    private readonly HashSet<(long Map, int Floor)> _seen = [];
    private readonly Queue<(long Map, int Floor)> _open = [];
    private readonly ILookup<long, (int Element, int Skill, long ToMap, int ToCell)> _doors = Dofus2Interactives.Doors();
    private readonly ILookup<long, (int Cell, long ToMap, int ToCell)> _steps = Dofus2Interactives.FloorWarps();
    private readonly ILookup<long, (long Map, int Cell)> _asked;

    /// <summary>How far from an element one may stand to use it.</summary>
    private const int Arm = 3;

    public Dofus2WalkGraph()
    {
        _asked = Asked().ToLookup(a => a.From, a => (a.Map, a.Cell));
        foreach (var (map, cell) in Dofus2Interactives.Zaaps.Concat(Dofus2Interactives.Zaapis)) Arrive(map, Dofus2Interactives.Beside(map, cell));
        Arrive(Dofus2Maps.Start.MapId, Dofus2Maps.Start.CellId);
        for (int breed = 1; breed <= 15; breed++)
            if (Dofus2Interactives.StatueOf(breed) is { } statue) Arrive(statue.Map, statue.Cell);
        while (_open.TryDequeue(out var at)) Leave(at.Map, at.Floor);
    }

    public bool Has(long map) => _seen.Any(s => s.Map == map);

    /// <summary>Whether one gets beside a cell of the map.</summary>
    public bool Has(long map, int cell) => Beside(map, cell).Any(f => _seen.Contains((map, f)));

    public bool HasElement(long map, int element) => Dofus2Interactives.CellOf(map, element) is var cell and >= 0 ? Has(map, cell) : Has(map);

    /// <summary>The maps reached, each with the cells of it that are.</summary>
    public IEnumerable<string> Lines() => _seen.GroupBy(s => s.Map).OrderBy(g => g.Key).Select(g =>
        $"{g.Key}\t{string.Join(',', Enumerable.Range(0, 560).Where(c => g.Any(f => f.Floor == FloorsOf(g.Key)[c])))}");

    public int Maps => _seen.Select(s => s.Map).Distinct().Count();

    private IEnumerable<int> Beside(long map, int cell)
    {
        int[] floors = FloorsOf(map);
        return Enumerable.Range(0, 560).Where(c => floors[c] > 0 && Dofus2Maps.Distance(c, cell) <= Arm).Select(c => floors[c]).Distinct();
    }

    private void Arrive(long map, int cell)
    {
        if (!Dofus2Maps.Exists(map)) return;
        if (!Dofus2Maps.IsWalkable(map, cell)) cell = Dofus2Maps.NearestWalkable(map, cell);
        int floor = FloorsOf(map)[Math.Clamp(cell, 0, 559)];
        if (floor > 0 && _seen.Add((map, floor))) _open.Enqueue((map, floor));
    }

    private void Leave(long map, int floor)
    {
        int[] floors = FloorsOf(map);
        var file = Dofus2Maps.Map(map)!;
        var (top, bottom, left, right) = Dofus2Maps.Neighbours(map);
        for (int cell = 0; cell < 560; cell++)
        {
            if (floors[cell] != floor) continue;
            int leads = (byte)file.Cells[cell].MapChangeData;
            if (leads == 0) continue;
            if ((leads & (1 | 2 | 128)) != 0) Cross(map, right, cell - 13, 1, 0);
            if ((leads & (8 | 16 | 32)) != 0) Cross(map, left, cell + 13, -1, 0);
            if ((leads & (32 | 64 | 128)) != 0) Cross(map, top, cell + 532, 0, -1);
            if ((leads & (2 | 4 | 8)) != 0) Cross(map, bottom, cell - 532, 0, 1);
        }
        foreach (var door in _doors[map])
            if (Dofus2Interactives.CellOf(map, door.Element) is var cell && (cell < 0 || Beside(map, cell).Contains(floor))) Arrive(door.ToMap, door.ToCell);
        foreach (var step in _steps[map])
            if (floors[step.Cell] == floor) Arrive(step.ToMap, step.ToCell);
        foreach (var (to, cell) in _asked[map]) Arrive(to, cell);
        foreach (var dungeon in Dofus2Dungeons.All)
            if (dungeon.Entrance == map || dungeon.Rooms.Concat(dungeon.Branches).Any(r => r.Map == map))
            {
                foreach (var room in dungeon.Rooms.Concat(dungeon.Branches)) Arrive(room.Map, Dofus2Dungeons.ArrivalCell(room));
                foreach (long other in new[] { dungeon.Hall, dungeon.Exit }) if (other > 0) Arrive(other, 300);
            }
    }

    /// <summary>The same steps as the server's when a character walks over the edge of a map.</summary>
    private void Cross(long from, long target, int next, int dx, int dy)
    {
        var edge = Dofus2Edges.Of(from, target);
        if (edge is { } known) (target, next) = (known.ToMap, known.ToCell ?? next);
        if (!Dofus2Maps.Exists(target)) return;
        if (edge is null && Dofus2Maps.IsScenery(from, target))
        {
            if ((Dofus2Maps.BeyondScenery(target, dx, dy) ?? Dofus2Maps.OutdoorNextTo(from, dx, dy)) is not { } real) return;
            target = real;
        }
        Arrive(target, Math.Clamp(next, 0, 559));
    }

    /// <summary>The floor of each cell, 0 where nobody stands.</summary>
    private int[] FloorsOf(long map)
    {
        if (_floors.TryGetValue(map, out var known)) return known;
        var floors = new int[560];
        int count = 0;
        for (int start = 0; start < 560; start++)
        {
            if (floors[start] > 0 || !Dofus2Maps.IsWalkable(map, start)) continue;
            floors[start] = ++count;
            var open = new Queue<int>([start]);
            while (open.TryDequeue(out int cell))
            {
                var (x, y) = Dofus2Maps.Point(cell);
                for (int dx = -1; dx <= 1; dx++)
                    for (int dy = -1; dy <= 1; dy++)
                        if (Dofus2Maps.CellAt(x + dx, y + dy) is var next and >= 0 && floors[next] == 0 && Dofus2Maps.IsWalkable(map, next))
                        {
                            floors[next] = count;
                            open.Enqueue(next);
                        }
            }
        }
        return _floors[map] = floors;
    }

    /// <summary>The replies that take one elsewhere, from every map of their NPC.</summary>
    private static IEnumerable<(long From, long Map, int Cell)> Asked()
    {
        var stands = Dofus2Npcs.Peopled.SelectMany(m => Dofus2Npcs.On(m).Select(n => (n.NpcId, Map: m))).Distinct().ToLookup(p => p.NpcId, p => p.Map);
        foreach (string folder in new[] { "dofus2/dialogs", "dofus2/quests/dialogs" })
            foreach (string file in Directory.GetFiles(Paths.ContentFile(folder), "*.json"))
                foreach (Match go in Regex.Matches(File.ReadAllText(file), @"map\.go:(\d+):(\d+)"))
                    foreach (long from in stands[int.Parse(Path.GetFileNameWithoutExtension(file))])
                        yield return (from, long.Parse(go.Groups[1].Value), int.Parse(go.Groups[2].Value));
    }
}
