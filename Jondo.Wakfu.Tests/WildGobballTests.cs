using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

public sealed class WildGobballTests
{
    [Fact]
    public void Spirit_breaks_the_shield_for_a_second_attacker_at_every_stasis_level()
    {
        if (MapTests.Client is not { } folder) return;
        var dungeon = Dungeon.All(folder)[81];
        var kinds = Monster.All(folder);
        var room = Assert.Single(new Dungeons(folder, new WorldMaps(folder), kinds, new WakfuSettings().ContentFolder)
            .AreasOf(dungeon.World), area => area.Boss == 2768);
        var origin = new Place(dungeon.World, 0, 0, 0);
        var group = new MonsterGroup(-1, room, [new WorldMonster(-2, kinds[2768], kinds[2768].MinLevel, origin)]);
        var challengers = Challengers.From(folder);
        // Give the scout movement for detours on this synthetic arena. This isolates the shield mechanic.
        var player = new Challenger(1, ActorKind.Player, 1, 95, origin) { Health = 500000, ActionPoints = 10, MovementPoints = 30 };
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
            Assert.NotNull(boss.InState(2324));
            var shot = new FightSpell(1, 1, 1, 3, 1, 9,
            [
                new SpellEffect(1, EffectKind.FireDamage, 1)
                {
                    Area = AreaShape.Point, Targets = EffectTargets.InArea | EffectTargets.Enemies,
                    Values = [new PerLevel(100, 0)], Chance = new PerLevel(100, 0), MaxLevel = 200
                }
            ]);
            int before = boss.Health;
            new SpellRun(fight, shot).Go(ally, boss.Cell);
            Assert.Equal(before, boss.Health);

            scout.Rest();
            scout.StartTurn();
            fight.Raise(FightEvent.TurnStart, scout);
            var glyphs = fight.Zones.Where(z => z.Row.Id == 1603).ToArray();
            Assert.NotEmpty(glyphs);
            var path = fight.Arena.Way(scout.Cell, cell => glyphs.Any(z => z.Covers(cell)), c => !fight.IsFree(c));
            Assert.NotNull(path);
            Assert.True(fight.Walk(scout, path));
            Assert.True(scout.InState(2336) != null, $"S{level} {scout.Cell} {path[^1]} {scout.MovementPoints}");
            var dispel = Assert.Single(scout.Castable, s => s.Id == 4019);
            var approach = fight.Arena.Way(scout.Cell, cell => Arena.Distance(cell, boss.Cell) == 1, c => !fight.IsFree(c));
            Assert.NotNull(approach);
            if (approach.Count > 1) Assert.True(fight.Walk(scout, approach));
            Assert.True(fight.Cast(scout, dispel, boss.Cell));
            Assert.Null(boss.InState(2324));
            fight.Raise(FightEvent.TurnEnd, scout);
            ally.StartTurn();
            fight.Raise(FightEvent.TurnStart, ally);
            new SpellRun(fight, shot).Go(ally, boss.Cell);
            Assert.True(boss.Health < before);
            fight.NewRound();
            Assert.NotNull(boss.InState(2324));
        }
    }
}
