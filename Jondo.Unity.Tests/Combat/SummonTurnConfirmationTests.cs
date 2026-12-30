using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat;

public class SummonTurnConfirmationTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Rebuilding_around_a_hero_preserves_only_an_already_confirmed_turn(bool confirmed)
    {
        var fight = new FightInstance(7400911, 990400900, 990400901);
        var master = new Fighter { Id = 1, Initiative = 900, CurrentHP = 100, MaxHP = 100 };
        var hero = new Fighter { Id = 2, IsPlayedAlly = true, DrivenBy = 1, CurrentHP = 100, MaxHP = 100 };
        var enemy = new Fighter { Id = -1, IsMonster = true, CurrentHP = 100, MaxHP = 100 };
        fight.AddPlayer(master);
        fight.AddPlayer(hero);
        fight.AddMonster(enemy);
        fight.StartFight();
        for (int i = 0; i < 3 && fight.CurrentFighter != hero; i++) fight.NextTurn();
        Assert.Same(hero, fight.CurrentFighter);
        int slot = fight.TurnSlot;
        if (confirmed) Assert.True(fight.AtenderElTurnoUnaVez(fight.RoundNumber, slot, hero.Id));
        var summon = new Fighter { Id = -2, IsMonster = true, JuegaTurno = true, CurrentHP = 1, MaxHP = 1 };
        fight.Invocar(summon, master);
        Assert.Same(hero, fight.CurrentFighter);
        Assert.NotEqual(slot, fight.TurnSlot);
        Assert.Equal(!confirmed, fight.TurnAwaitingConfirmation);
        Assert.Equal(!confirmed, fight.AtenderElTurnoUnaVez(fight.RoundNumber, fight.TurnSlot, hero.Id));
        fight.Quitar(summon);
        Assert.Same(hero, fight.CurrentFighter);
        Assert.Equal(slot, fight.TurnSlot);
        Assert.False(fight.TurnAwaitingConfirmation);
        Assert.False(fight.AtenderElTurnoUnaVez(fight.RoundNumber, slot, hero.Id));
        fight.NextTurn();
        Assert.True(fight.TurnAwaitingConfirmation);
    }
}
