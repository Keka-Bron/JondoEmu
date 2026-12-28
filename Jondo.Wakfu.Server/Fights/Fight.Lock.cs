using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>What it costs to go away from the enemies that are beside one, and who is in the way of one's eyes.</summary>
public sealed partial class Fight
{
    /// <summary>The most points that are lost for a cell, and how much a difference in lock and dodge counts.</summary>
    private const int MostLost = 8;
    private const float Steepness = 7f / 3f;

    /// <summary>The points lost on leaving a cell: half of them, and the odd one, of movement.</summary>
    internal (int Action, int Movement) LossAt(Fighter who, Cell cell)
    {
        List<Fighter> enemies = LockedBy(who, cell);
        if (enemies.Count == 0)
            return (0, 0);

        int hold = Math.Max(0, enemies.Select((enemy, place) => enemy.Stat(FighterStat.Lock) / (place + 1)).Sum()), dodge = Math.Max(0, who.Stat(FighterStat.Dodge));
        float edge = hold == dodge ? 0 : Math.Clamp(Steepness * (hold - dodge) / (hold + dodge), -1, 1);
        float share = Math.Min(0.5f + who.Who.Level / 200f, 1);
        int lost = (int)MathF.Floor(Math.Max(0, (edge + 1) * MostLost / 2 * share - enemies.Min(enemy => TurnedFrom(enemy, cell))));
        int movement = (lost + 1) / 2;
        return (lost - movement, movement);
    }

    /// <summary>The enemies beside a cell that hold somebody there, from the one that locks the most on.</summary>
    private List<Fighter> LockedBy(Fighter who, Cell cell) => who.CarriedBy is not null || who.Has(FightProperty.CannotBeLocked) ? []
        : [.. Fighters.Where(other => other.Alive && other.Team != who.Team && other.CarriedBy is null && Arena.Distance(other.Cell, cell, other.Radius + who.Radius) == 1
                && !other.Gone && other.Who.Kind != ActorKind.Ground && !other.Has(FightProperty.CannotLock) && other.Visible)
            .OrderByDescending(other => other.Stat(FighterStat.Lock))];

    /// <summary>How little an enemy looks at a cell beside it: nothing in front, one at its sides and two behind.</summary>
    private static int TurnedFrom(Fighter enemy, Cell cell)
    {
        int way = Towards(enemy.Cell, cell);
        return way == enemy.Direction ? 0 : way == (enemy.Direction + 4) % 8 ? 2 : 1;
    }

    public bool Sees(Cell from, Cell target) => Sees(from, target, null);

    // When planning a walk, the old position of the moving fighter will be empty.
    // Nobody stands in its own way, however big it is; the near side of a big body hides its far one.
    private bool Sees(Cell from, Cell target, Fighter? leaving)
    {
        Fighter? eyes = leaving ?? _fighters.Find(each => each.Present && each.Cell == from), seen = StandingAt(target);
        return new Sight(Arena.SeenAt, (x, y) => _fighters.Exists(each =>
            each != eyes && each.Alive && !each.Gone && each.CarriedBy is null && each.Covers(x, y) && each.Who.Kind != ActorKind.Ground
            && each.Visible && !each.Has(FightProperty.SeenThrough)) || _zones.Exists(zone => zone.Hides && zone.Covers(new Cell(x, y, 0))))
            .IsClear(from, target, Sight.EyesAt(eyes?.Who.Height ?? OneHeight), Sight.SeenUpTo(seen?.Who.Height ?? OneHeight));
    }

    /// <summary>How tall anybody is that nothing is said of.</summary>
    private const int OneHeight = 6;
}
