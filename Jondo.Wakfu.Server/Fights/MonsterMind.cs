using Jondo.Wakfu.Protocol.Messages;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>How the server plays a fighter: it goes to the nearest enemy and hits it with the hardest it has.</summary>
public static class MonsterMind
{
    public static void Play(Fight fight, Fighter self)
    {
        Fighter? enemy = Enemy(fight, self);
        if (enemy is null)
            return;
        if (fight.Game is { Flees: true })
        {
            Flee(fight, self, enemy);
            return;
        }

        if (Best(fight, self, self.Cell, enemy.Cell) is null && !self.Has(FightProperty.DoesNotMove))
            Approach(fight, self, enemy);
        for (int left = MostCasts; left > 0 && !fight.Over && enemy.Alive && Best(fight, self, self.Cell, enemy.Cell) is { } spell; left--)
            fight.Cast(self, spell, enemy.Cell);
    }

    /// <summary>How often a monster acts in a turn at the most: some of their spells give back what they cost, and would go on for ever.</summary>
    private const int MostCasts = 20;

    /// <summary>Does once each thing it can to whoever is after it, and goes as far from it as it gets.</summary>
    private static void Flee(Fight fight, Fighter self, Fighter enemy)
    {
        foreach (FightSpell spell in self.Who.Spells)
            if (!fight.Over && enemy.Alive && fight.CanCast(self, spell, self.Cell, enemy.Cell))
                fight.Cast(self, spell, enemy.Cell);
        if (fight.Over || !enemy.Alive)
            return;
        Dictionary<Cell, List<Cell>> ways = new() { [self.Cell] = [] };
        Queue<Cell> open = new([self.Cell]);
        while (open.TryDequeue(out Cell at))
            if (ways[at].Count < self.MovementPoints)
                foreach (Cell next in fight.Arena.Around(at).Where(next => fight.IsFree(next) && !ways.ContainsKey(next)))
                {
                    ways[next] = [.. ways[at], next];
                    open.Enqueue(next);
                }

        List<Cell> away = ways.MaxBy(way => Arena.Distance(way.Key, enemy.Cell)).Value;
        if (away.Count > 0)
            fight.Walk(self, [self.Cell, .. away]);
    }

    private static Fighter? Enemy(Fight fight, Fighter self) =>
        fight.Fighters.Where(other => other.Alive && other.Team != self.Team)
            .MinBy(other => Arena.Distance(self.Cell, other.Cell));

    private static FightSpell? Best(Fight fight, Fighter self, Cell from, Cell target) =>
        self.Has(FightProperty.CannotCast) ? null : self.Who.Spells.Where(spell => spell.Hurts && (spell.Cost > 0 || spell.PerTurn > 0) && fight.CanCast(self, spell, from, target))
            .MaxBy(spell => spell.Power / (spell.Cost + 1.0));

    /// <summary>Walks towards the enemy only as far as it takes to reach it with something.</summary>
    private static void Approach(Fight fight, Fighter self, Fighter enemy)
    {
        IReadOnlyList<Cell>? way = fight.Arena.Way(
            self.Cell, enemy.Cell, cell => cell != enemy.Cell && !fight.IsFree(cell));
        if (way is null)
            return;
        List<Cell> steps = [.. way.Take(way.Count - 1)];
        int enough = steps.FindIndex(cell => Best(fight, self, cell, enemy.Cell) is not null);
        fight.Walk(self, enough < 0 ? steps : steps[..(enough + 1)]);
    }
}
