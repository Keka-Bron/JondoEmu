using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using Xunit;

namespace Jondo.Wakfu.Tests;

public sealed class AbraknydeTests
{
    [Fact]
    public void Abraknelle_ring_hits_harder_with_two_marked_players_at_every_stasis_level()
    {
        if (MapTests.Client is not { } folder) return;
        var dungeon = Dungeon.All(folder)[125];
        var kinds = Monster.All(folder);
        var room = Assert.Single(new Dungeons(folder, new WorldMaps(folder), kinds, new WakfuSettings().ContentFolder)
            .AreasOf(dungeon.World), area => area.Boss == 4107);
        var origin = new Place(dungeon.World, 0, 0, 0);
        var group = new MonsterGroup(-1, room, [new WorldMonster(-2, kinds[4107], kinds[4107].MinLevel, origin)]);
        var challengers = Challengers.From(folder);
        var player = new Challenger(1, ActorKind.Player, 1, 38, origin) { Health = 50000, ActionPoints = 8 };
        for (int level = 1; level <= Stasis.Highest; level++)
        {
            var run = Assert.IsType<DungeonRun>(DungeonRun.Into(dungeon, level, false));
            int Damage(int marks)
            {
                var enemy = Assert.Single(challengers.Of(group, run));
                var fight = new Fight(1, new Arena(origin, null), [player, player with { Id = 2 }, player with { Id = 3 }], [enemy],
                    new HandClock(), _ => Task.CompletedTask) { Against = group, DungeonRun = run, Being = challengers.BeingIn, Lots = new Random(level) };
                var boss = fight.Fighters[3];
                boss.Cell = new Cell(0, 0, 0);
                var near = fight.Fighters[0];
                var edge = fight.Fighters[1];
                var outside = fight.Fighters[2];
                near.Cell = new Cell(1, 0, 0);
                edge.Cell = new Cell(0, 2, 0);
                outside.Cell = new Cell(-3, 0, 0);
                foreach (var passive in enemy.Passives) new SpellRun(fight, passive).Stand(boss);
                fight.Broadcast(FightEvent.FightStart);
                fight.NewRound();
                var mark = Assert.Single(boss.Castable, spell => spell.Id == 6091);
                foreach (var target in new[] { near, edge }.Take(marks))
                    new SpellRun(fight, mark).Go(boss, target.Cell);
                Assert.Equal(marks, fight.Fighters.Count(f => f.InState(4432) != null));
                int before = near.Health, second = edge.Health, third = outside.Health;
                new SpellRun(fight, Assert.Single(boss.Castable, spell => spell.Id == 6092)).Go(boss, boss.Cell);
                Assert.True(near.Health < before);
                Assert.True(edge.Health < second);
                Assert.Equal(third, outside.Health);
                return before - near.Health;
            }
            int baseline = Damage(0);
            Assert.Equal(baseline, Damage(1));
            Assert.True(Damage(2) > 2 * baseline);
        }
    }

    [Theory]
    [InlineData(0, 70)]
    [InlineData(2, 70)]
    [InlineData(4, 130)]
    public void The_Abraknelle_shell_depends_on_the_side_of_the_hit(int turn, int loss)
    {
        if (MapTests.Client is not { } folder)
            return;
        var spells = new FightSpells(new SpellBook(folder));
        var hit = SpellRunTests.Spell(SpellRunTests.Does(EffectKind.FireDamage, SpellRunTests.Enemy, 100) with { ByFacing = false });
        var me = new Challenger(1, ActorKind.Player, 1, 42, new Place(1091, 27, 3, 0)) { Health = 805, ActionPoints = 8, Spells = [hit] };
        // Keep the client's passives, isolating the shell from critical hits, block and elemental resistances.
        var boss = spells.Of(Monster.All(folder)[4107], 38, -2, new Place(1091, 27, 4, 0)) with { Stat = _ => 0 };
        var fight = new Fight(1, new Arena(me.Place, null), [me], [boss], new HandClock(), _ => Task.CompletedTask);
        Fighter player = fight.Fighters[0], target = fight.Fighters[1];
        (player.Cell, target.Cell) = (new Cell(27, 3, 0), new Cell(27, 4, 0));
        target.Direction = (Fight.Towards(target.Cell, player.Cell) + turn) % 8;
        foreach (var passive in boss.Passives)
            new SpellRun(fight, passive).Stand(target);
        int before = target.Health;
        Assert.True(fight.Cast(player, hit, target.Cell));
        Assert.Equal(loss, before - target.Health);
    }
}
