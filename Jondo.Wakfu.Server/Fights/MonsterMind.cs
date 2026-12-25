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
        if (Best(fight, self, self.Cell, enemy.Cell) is null && !self.Has(FightProperty.DoesNotMove))
            Approach(fight, self, enemy);
        while (!fight.Over && enemy.Alive && Best(fight, self, self.Cell, enemy.Cell) is { } spell)
            fight.Cast(self, spell, enemy.Cell);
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
            self.Cell, enemy.Cell, cell => cell != enemy.Cell && fight.StandingAt(cell) is not null);
        if (way is null)
            return;
        List<Cell> steps = [.. way.Take(way.Count - 1)];
        int enough = steps.FindIndex(cell => Best(fight, self, cell, enemy.Cell) is not null);
        fight.Walk(self, enough < 0 ? steps : steps[..(enough + 1)]);
    }
}
