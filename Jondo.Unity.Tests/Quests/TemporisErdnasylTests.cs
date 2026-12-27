using Jondo.Unity.Server.Handlers;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Quests;

public sealed class TemporisErdnasylTests
{
    private static FightInstance Challenge(long map, int trainer, int count)
    {
        var fight = new FightInstance(9_970_2495, map, map);
        fight.AddPlayer(new Fighter { Id = 71, TeamId = 0, Name = "Hero", Level = 200,
            CurrentHP = 1000, MaxHP = 1000, MaxAP = 7, MaxMP = 3 });
        fight.EndsWhenOnly.Add(trainer);
        int[] team = { trainer, 7443, 7526, 7509, 7506, 7470, 7451 };
        for (int i = 0; i <= count; i++)
            fight.AddMonster(new Fighter { Id = -i - 1, TeamId = 1, Name = "Member",
                MonsterId = team[i], IsMonster = true, CurrentHP = 4100, MaxHP = 4100,
                MaxAP = 11, MaxMP = 5, Level = 140 });
        fight.StartFight();
        return fight;
    }

    [Fact]
    public void Brakmar_ending_fires_only_once_after_all_six_fall()
    {
        var fight = Challenge(222565378, 7709, 6);
        foreach (var foe in fight.Rojo.Where(f => f.MonsterId != 7709))
        {
            Assert.False(FightHandler.BeginErdnasylEnding(fight));
            foe.CurrentHP = 0;
        }
        Assert.True(FightHandler.BeginErdnasylEnding(fight));
        Assert.True(fight.DefeatFree);
        Assert.True(fight.ErdnasylEndingStarted);
        Assert.False(FightHandler.BeginErdnasylEnding(fight));
    }

    [Fact]
    public void Brakmar_group_death_records_each_fallen_fighter_once_and_spares_Erdnasyl()
    {
        var fight = Challenge(222565378, 7709, 6);
        foreach (var foe in fight.Rojo.Where(f => f.MonsterId != 7709))
            FightHandler.RecordGroupDeath(fight, foe);
        Assert.True(FightHandler.BeginErdnasylEnding(fight));

        var player = fight.Azul.Single();
        FightHandler.RecordGroupDeath(fight, player);
        FightHandler.RecordGroupDeath(fight, player);
        Assert.False(player.IsAlive);
        Assert.Single(fight.Muertos, f => f == player);
        var trainer = fight.Rojo.Single(f => f.MonsterId == 7709);
        Assert.True(trainer.IsAlive);
        Assert.DoesNotContain(trainer, fight.Muertos);
        Assert.DoesNotContain(Jondo.Unity.Server.Managers.FightInvariants.Check(fight),
            violation => violation.Rule == "dead-not-gone");
    }

    [Theory]
    [InlineData(222565378, 7709, 5, true)]
    [InlineData(222565378, 7709, 6, false)]
    [InlineData(222565384, 7691, 6, true)]
    [InlineData(222565384, 7709, 6, true)]
    public void Early_defeat_wrong_team_or_league_does_not_trigger_ending(long map, int trainer, int count, bool alive)
    {
        var fight = Challenge(map, trainer, count);
        foreach (var foe in fight.Rojo.Where(f => f.MonsterId != trainer))
            foe.CurrentHP = 0;
        if (!alive) fight.Azul.Single().CurrentHP = 0;
        Assert.False(FightHandler.BeginErdnasylEnding(fight));
        Assert.False(fight.ErdnasylEndingStarted);
    }
}
