using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

public sealed class GobballChargeTests
{
    [Fact]
    public void Royal_gobball_uses_the_two_native_cooldowns_independently_at_every_stasis_level()
    {
        if (MapTests.Client is not { } folder) return;
        var dungeon = Dungeon.All(folder)[90];
        var kinds = Monster.All(folder);
        var room = Assert.Single(new Dungeons(folder, new WorldMaps(folder), kinds, new WakfuSettings().ContentFolder)
            .AreasOf(dungeon.World), area => area.Boss == 44);
        var origin = new Place(dungeon.World, 0, 0, 0);
        var group = new MonsterGroup(-1, room, [new WorldMonster(-2, kinds[44], 23, origin),
            new WorldMonster(-3, kinds[41], 10, origin)]);
        var challengers = Challengers.From(folder);
        var player = new Challenger(1, ActorKind.Player, 1, 25, origin) { Health = 5000, ActionPoints = 10, MovementPoints = 6 };
        for (int level = 1; level <= Stasis.Highest; level++)
        {
            var run = Assert.IsType<DungeonRun>(DungeonRun.Into(dungeon, level, false));
            var fight = new Fight(1, new Arena(origin, null), [player], challengers.Of(group, run),
                new HandClock(), _ => Task.CompletedTask) { Against = group, DungeonRun = run, Being = challengers.BeingIn, Lots = new Random(level) };
            var boss = fight.Fighters.Single(f => f.Who.Breed == 44);
            var ally = fight.Fighters.Single(f => f.Who.Breed == 41);
            var hero = fight.Fighters[0];
            boss.Cell = new Cell(0, 0, 0);
            hero.Cell = new Cell(4, 0, 0);
            ally.Cell = new Cell(0, 3, 0);
            if (level == 2) Assert.Equal((720, 10, 4), (boss.MostHealth, (int)boss.ActionPoints, (int)boss.MovementPoints));
            foreach (var passive in boss.Who.Passives) new SpellRun(fight, passive).Stand(boss);
            fight.Broadcast(FightEvent.FightStart);
            for (int turn = 1; turn <= 6; turn++)
            {
                // Reset the distance between isolated decisions without resetting either cooldown.
                boss.Cell = new Cell(0, 0, 0);
                if (turn <= 2) boss.Rise(boss.MostHealth / 2 + (2 - turn));
                fight.NewRound();
                boss.Rest();
                boss.StartTurn();
                fight.Raise(FightEvent.TurnStart, boss);
                MonsterMind.Play(fight, boss);
                var casts = boss.CastsBy(turn);
                Assert.Equal(turn < 4 ? 1 : 4, casts.LastRound.GetValueOrDefault(5775));
                Assert.Equal(turn == 1 ? 0 : turn < 6 ? 2 : 6, casts.LastRound.GetValueOrDefault(5781));
                if (turn == 2) Assert.NotNull(ally.InState(4401));
                Assert.Equal(1, boss.DistanceTo(hero));
                Assert.Equal(1, casts.ThisTurn.GetValueOrDefault(5779));
            }
        }
    }
}
