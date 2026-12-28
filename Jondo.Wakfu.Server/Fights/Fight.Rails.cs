using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>
/// The rails of the Foggernaut: they run between two of its microbots in line, near enough and with a way from one to the other
/// (fhE, fhF and fhA of the client). The client works out by itself where one can ride, but it draws only what is left on the ground.
/// </summary>
public sealed partial class Fight
{
    /// <summary>What is left on each cell between two microbots: it is drawn, and it is what the spells ask for.</summary>
    internal const int RailArea = 385;

    /// <summary>How many cells on rails go for one movement point (dbZ.a of the client).</summary>
    private const int CellsPerPoint = 3;

    /// <summary>The cells with rails of each Foggernaut, with those of the microbots at their ends.</summary>
    private readonly Dictionary<Fighter, HashSet<Cell>> _rails = [];

    /// <summary>Works out again the rails of whoever has left a microbot, or has lost one.</summary>
    private void LayRails(Zone microbot)
    {
        Fighter owner = microbot.Caster;
        int most = owner.Stat(FighterStat.RailLength);
        Cell[] ends = [.. _zones.Where(zone => zone.IsMicrobot && zone.Caster == owner).Select(zone => zone.Cell).Distinct()];
        HashSet<Cell> all = [];
        Dictionary<Cell, int> between = [];
        foreach (var line in ends.GroupBy(end => (0, end.X)).Concat(ends.GroupBy(end => (1, end.Y))))
        {
            Cell[] inOrder = [.. line.OrderBy(end => end.X + end.Y)];
            for (int at = 1; at < inOrder.Length; at++)
            {
                if (Arena.Distance(inOrder[at - 1], inOrder[at]) > most || Straight(inOrder[at - 1], inOrder[at]) is not { } way)
                    continue;
                all.UnionWith(way);
                foreach (Cell cell in way.Except(ends))
                    between.TryAdd(cell, Towards(way[0], way[^1]));
            }
        }

        _rails[owner] = all;
        foreach (Zone rail in _zones.Where(zone => zone.IsRail && zone.Caster == owner).ToList())
            if (!between.Remove(rail.Cell))
                Clear(rail);
        if (between.Count == 0 || microbot.Run.Spell.AreaOf(RailArea) is not { } row)
            return;
        // Told by the only row of the rails themselves, which has no text: with any other the client writes a line for each cell.
        var lays = new SpellEffect(row.Effects.FirstOrDefault((int)EffectExecution.NoRow), EffectAction.LeaveThing, 0);
        foreach (var (cell, facing) in between)
            Leave(microbot.Run, lays, row, owner, cell, microbot.Level, 0, facing, null);
    }

    /// <summary>The cells from one to another in line with it, when one can walk from each to the next; whoever stands there does not count.</summary>
    private List<Cell>? Straight(Cell from, Cell to)
    {
        List<Cell> way = [from];
        while (way[^1] != to)
        {
            (int x, int y) = (way[^1].X + Math.Sign(to.X - from.X), way[^1].Y + Math.Sign(to.Y - from.Y));
            if (Arena.Around(way[^1]).Where(next => (next.X, next.Y) == (x, y)).Cast<Cell?>().FirstOrDefault() is not { } next)
                return null;
            way.Add(next);
        }

        return way;
    }

    /// <summary>Whether there are rails of its side on a cell.</summary>
    internal bool HasRails(Fighter fighter, Cell cell) => _rails.Any(each => each.Key.Team == fighter.Team && each.Value.Contains(cell));

    /// <summary>Whether somebody goes a whole way on the rails of its side; nobody does with another one in its arms (bAX of the client).</summary>
    private bool Rides(Fighter fighter, IReadOnlyList<Cell> way) => _rails.Count > 0 && fighter.Carries is null && way.All(cell => HasRails(fighter, cell));

    /// <summary>What so many cells on rails cost.</summary>
    private static int RailCost(Fighter fighter, int cells) =>
        cells > 0 && fighter.Has(FightProperty.RidesForOne) ? 1 : (cells + CellsPerPoint - 1) / CellsPerPoint;
}
