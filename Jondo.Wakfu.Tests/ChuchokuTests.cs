using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

public sealed class ChuchokuTests
{
    [Fact]
    public void Chuchoku_calls_for_reinforcements_on_round_three_at_every_stasis_level()
    {
        if (MapTests.Client is not { } folder) return;
        var dungeon = Dungeon.All(folder)[53];
        var kinds = Monster.All(folder);
        var room = Assert.Single(new Dungeons(folder, new WorldMaps(folder), kinds, new WakfuSettings().ContentFolder)
            .AreasOf(dungeon.World), area => area.Boss == 2100);
        var origin = new Place(dungeon.World, 0, 0, 0);
        var group = new MonsterGroup(-1, room, [new WorldMonster(-2, kinds[2100], kinds[2100].MinLevel, origin)]);
        var challengers = Challengers.From(folder);
        var player = new Challenger(1, ActorKind.Player, 1, 120, origin) { Health = 500000, ActionPoints = 10, MovementPoints = 6 };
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
            for (int round = 1; round <= 3; round++)
            {
                fight.NewRound();
                boss.StartTurn();
                fight.Raise(FightEvent.TurnStart, boss);
                MonsterMind.Play(fight, boss);
                Assert.DoesNotContain(fight.Fighters, f => f.Summoner == boss);
                fight.Raise(FightEvent.TurnEnding, boss);
                fight.Raise(FightEvent.TurnEnd, boss);
                Assert.False(fight.Over);
                var arrivals = fight.Fighters.Where(f => f.Summoner == boss && f.Present).Select(f => f.Who.Breed).Order().ToArray();
                Assert.Equal(round == 3 ? new[] { 2074, 2074, 2075 } : Array.Empty<int>(), arrivals);
            }
        }
    }
}
