namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// A paddock's mounts answer some emotes of their owner: the ones in a straight line with it come nearer or go away,
/// and use the object they run into.
/// </summary>
internal static class Dofus2MountCalls
{
    /// <summary>Cells the mount moves: positive, towards its owner.</summary>
    private static readonly Dictionary<int, (int Least, int Most)> Emotes = new()
    {
        [2] = (1, 1), [3] = (2, 3), [10] = (4, 7),
        [4] = (-1, -1), [8] = (-2, -3), [6] = (-4, -7),
    };

    public static async Task PlayedAsync(Dofus2Player player, int emote, Random dice)
    {
        if (!Emotes.TryGetValue(emote, out var reach) || !Dofus2EstateData.Paddocks.ContainsKey(player.MapId)) return;
        var mounts = Dofus2MountStore.InPaddock(player.MapId);
        var objects = Dofus2PaddockStore.ObjectsOn(player.MapId);
        List<PaddockObject> standing;
        lock (objects) standing = [.. objects];
        // The first to move is the one that leaves room for the others: the nearest when they come, the farthest when they go.
        foreach (var mount in mounts.Where(m => m.OwnerId == player.Character.Id && InLine(m.Sheet.Cell, player.CellId))
                     .OrderBy(m => Dofus2Maps.Distance(m.Sheet.Cell, player.CellId) * Math.Sign(reach.Least)))
        {
            int steps = dice.Next(Math.Abs(reach.Least), Math.Abs(reach.Most) + 1);
            var closed = standing.Select(o => o.Cell).Concat(mounts.Where(m => m != mount).Select(m => m.Sheet.Cell)).Append(player.CellId).ToHashSet();
            var (cell, stop) = Walk(player.MapId, player.CellId, mount.Sheet.Cell, steps, reach.Least > 0, closed);
            if (cell != mount.Sheet.Cell) await Dofus2Breeding.StepAsync(mount, cell);
            if (standing.FirstOrDefault(o => o.Cell == stop && o.Durability > 0) is { } thing) await Dofus2Breeding.UseAsync(mount, thing, DateTime.UtcNow);
            Dofus2MountStore.Save(mount);
        }
    }

    public static bool InLine(int a, int b)
    {
        var (ax, ay) = Dofus2Maps.Point(a);
        var (bx, by) = Dofus2Maps.Point(b);
        return a != b && (ax == bx || ay == by);
    }

    /// <summary>Where a mount ends after so many steps from or towards a cell, and the cell that stopped it, -1 when none did.</summary>
    private static (int Cell, int Stop) Walk(long map, int player, int from, int steps, bool nearer, HashSet<int> closed)
    {
        var (px, py) = Dofus2Maps.Point(player);
        var farm = Dofus2EstateData.FarmCells(map);
        for (int cell = from; ; steps--)
        {
            if (steps == 0) return (cell, -1);
            var (x, y) = Dofus2Maps.Point(cell);
            int way = nearer ? 1 : -1;
            int next = Dofus2Maps.CellAt(x + way * Math.Sign(px - x), y + way * Math.Sign(py - y));
            if (next < 0 || closed.Contains(next) || !farm.Contains(next)) return (cell, next);
            cell = next;
        }
    }
}
