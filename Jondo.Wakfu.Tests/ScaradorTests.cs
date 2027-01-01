using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

public sealed class ScaradorTests
{
    [Fact]
    public void Scarador_opens_with_four_different_scarafons_at_every_stasis_level()
    {
        if (MapTests.Client is not { } folder) return;
        var dungeon = Dungeon.All(folder)[151];
        var kinds = Monster.All(folder);
        var room = Assert.Single(new Dungeons(folder, new WorldMaps(folder), kinds, new WakfuSettings().ContentFolder)
            .AreasOf(dungeon.World), area => area.Boss == 4913);
        var origin = new Place(dungeon.World, 0, 0, 0);
        var group = new MonsterGroup(-1, room, [new WorldMonster(-2, kinds[4913], kinds[4913].MinLevel, origin)]);
        var challengers = Challengers.From(folder);
        var player = new Challenger(1, ActorKind.Player, 1, 95, origin) { Health = 500000, ActionPoints = 10, MovementPoints = 6 };
        for (int level = 1; level <= Stasis.Highest; level++)
        {
            var run = Assert.IsType<DungeonRun>(DungeonRun.Into(dungeon, level, false));
            var enemy = Assert.Single(challengers.Of(group, run));
            var fight = new Fight(1, new Arena(origin, null), [player], [enemy],
                new HandClock(), _ => Task.CompletedTask) { Against = group, DungeonRun = run, Being = challengers.BeingIn, Lots = new Random(level) };
            var boss = fight.Fighters[1];
            boss.Cell = new Cell(0, 0, 0);
            fight.Fighters[0].Cell = new Cell(-4, 0, 0);
            foreach (var passive in enemy.Passives) new SpellRun(fight, passive).Stand(boss);
            fight.Broadcast(FightEvent.FightStart);
            fight.NewRound();
            boss.StartTurn();
            fight.Raise(FightEvent.TurnStart, boss);
            MonsterMind.Play(fight, boss);
            fight.Raise(FightEvent.TurnEnding, boss);
            fight.Raise(FightEvent.TurnEnd, boss);
            var young = fight.Fighters.Where(f => f.Who.Breed == 4910 && f.Present).ToArray();
            Assert.Equal(4, young.Length);
            Assert.Equal(new[] { 2, 3, 4, 5 }, young.Select(f => (int)(f.InState(5824)?.Level ?? 0)).Order());
            FighterStat[] resistances = [FighterStat.EarthResistance, FighterStat.FireResistance, FighterStat.WaterResistance, FighterStat.AirResistance];
            foreach (var (index, summon) in young.Index())
            {
                int element = summon.InState(5824)!.Level - 2;
                var before = resistances.Select(stat => boss.Stat(stat)).ToArray();
                boss.SetHealth(boss.MostHealth / 2, most: false);
                int hp = boss.Health;
                fight.Kill(fight.Fighters[0], summon, new SpellEffect(0, EffectAction.Kill, 0));
                Assert.False(fight.Over);
                for (int i = 0; i < resistances.Length; i++)
                    Assert.Equal(before[i] - (element == i ? 5000 : 0), boss.Stat(resistances[i]));
                Assert.Equal(index < 3, boss.Health > hp);
            }
            // Spell 2634 has a three-turn cooldown even when all four summons die immediately.
            // Keep the second wave alive through turn seven to check that it is not duplicated.
            for (int turn = 2; turn <= 7; turn++)
            {
                fight.NewRound();
                boss.StartTurn();
                fight.Raise(FightEvent.TurnStart, boss);
                fight.Raise(FightEvent.TurnEnding, boss);
                fight.Raise(FightEvent.TurnEnd, boss);
                Assert.Equal(turn >= 4 ? 4 : 0, fight.Fighters.Count(f => f.Who.Breed == 4910 && f.Present));
            }
        }
    }
}
