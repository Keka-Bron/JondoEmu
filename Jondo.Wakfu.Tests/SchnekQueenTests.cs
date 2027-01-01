using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

public sealed class SchnekQueenTests
{
    [Fact]
    public void Prisoner_kiss_removes_the_queen_shield_at_every_stasis_level()
    {
        if (MapTests.Client is not { } folder) return;
        var dungeon = Dungeon.All(folder).Values.Single(d => d.World == 1126);
        var kinds = Monster.All(folder);
        var room = Assert.Single(new Dungeons(folder, new WorldMaps(folder), kinds, new WakfuSettings().ContentFolder)
            .AreasOf(dungeon.World), area => area.Boss == 4251);
        var origin = new Place(dungeon.World, 0, 0, 0);
        var group = new MonsterGroup(-1, room, [new WorldMonster(-2, kinds[4251], kinds[4251].MinLevel, origin)]);
        var challengers = Challengers.From(folder);
        var player = new Challenger(1, ActorKind.Player, 1, 95, origin) { Health = 500000, ActionPoints = 10 };
        for (int level = 1; level <= Stasis.Highest; level++)
        {
            var run = Assert.IsType<DungeonRun>(DungeonRun.Into(dungeon, level, false));
            var enemy = Assert.Single(challengers.Of(group, run));
            var fight = new Fight(1, new Arena(origin, null), [player, player with { Id = 2 }], [enemy],
                new HandClock(), _ => Task.CompletedTask) { Against = group, DungeonRun = run, Being = challengers.BeingIn, Lots = new Random(level) };
            var boss = fight.Fighters[2];
            boss.Cell = new Cell(0, 0, 0);
            fight.Fighters[0].Cell = new Cell(-2, 0, 0);
            fight.Fighters[1].Cell = new Cell(2, 0, 0);
            foreach (var passive in enemy.Passives) new SpellRun(fight, passive).Stand(boss);
            fight.Broadcast(FightEvent.FightStart);
            fight.NewRound();
            var scout = fight.Fighters[0];
            var ally = fight.Fighters[1];
            Assert.NotNull(boss.InState(4710));
            var shot = new FightSpell(1, 1, 1, 3, 1, 9,
            [
                new SpellEffect(1, EffectKind.FireDamage, 1)
                {
                    Area = AreaShape.Point, Targets = EffectTargets.InArea | EffectTargets.Enemies,
                    Values = [new PerLevel(100, 0)], Chance = new PerLevel(100, 0), MaxLevel = 200
                }
            ]);
            var target = fight.NearestOf(boss, ally.Cell);
            Assert.Equal(1, Arena.Distance(ally.Cell, target));
            int before = boss.Health;
            new SpellRun(fight, shot).Go(ally, target);
            Assert.Equal(before, boss.Health);

            var milk = Assert.Single(boss.Castable, s => s.Id == 6011);
            new SpellRun(fight, milk).Go(boss, scout.Cell);
            Assert.Contains(fight.Zones, z => z.Row.Id == 1173 && z.Covers(scout.Cell));
            Assert.Null(scout.InState(4712));
            fight.OnTurnGround(scout, starting: false);
            Assert.NotNull(scout.InState(4713));
            Assert.Null(scout.InState(4712));
            fight.NewRound();
            scout.Rest();
            scout.StartTurn();
            fight.Raise(FightEvent.TurnStart, scout);
            Assert.NotNull(scout.InState(4712));
            var dispel = Assert.Single(scout.Castable, s => s.Id == 6007);
            Assert.Equal(1, boss.DistanceTo(scout));
            Assert.True(fight.Cast(scout, dispel, fight.NearestOf(boss, scout.Cell)));
            Assert.Null(boss.InState(4710));
            Assert.NotNull(boss.InState(4711));
            fight.Raise(FightEvent.TurnEnd, scout);
            ally.StartTurn();
            fight.Raise(FightEvent.TurnStart, ally);
            Assert.Equal(target, fight.NearestOf(boss, ally.Cell));
            int exposed = boss.Health;
            new SpellRun(fight, shot).Go(ally, target);
            Assert.True(boss.Health < exposed);
        }
    }
}
