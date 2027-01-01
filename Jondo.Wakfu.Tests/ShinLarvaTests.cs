using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

public sealed class ShinLarvaTests
{
    [Fact]
    public void Shin_larva_closes_the_gap_instead_of_stopping_at_spitting_range()
    {
        if (MapTests.Client is not { } folder) return;
        var dungeon = Dungeon.All(folder)[65];
        var kinds = Monster.All(folder);
        var room = Assert.Single(new Dungeons(folder, new WorldMaps(folder), kinds, new WakfuSettings().ContentFolder)
            .AreasOf(dungeon.World), area => area.Boss == 2157);
        var origin = new Place(dungeon.World, 0, 0, 0);
        var group = new MonsterGroup(-1, room, [new WorldMonster(-2, kinds[2157], 23, origin)]);
        var challengers = Challengers.From(folder);
        var player = new Challenger(1, ActorKind.Player, 1, 25, origin) { Health = 5000, ActionPoints = 10, MovementPoints = 6 };
        for (int level = 1; level <= Stasis.Highest; level++)
        {
            var run = Assert.IsType<DungeonRun>(DungeonRun.Into(dungeon, level, false));
            var enemy = Assert.Single(challengers.Of(group, run));
            var fight = new Fight(1, new Arena(origin, null), [player], [enemy],
                new HandClock(), _ => Task.CompletedTask) { Against = group, DungeonRun = run, Being = challengers.BeingIn, Lots = new Random(level) };
            var boss = fight.Fighters[1];
            var hero = fight.Fighters[0];
            boss.Cell = new Cell(0, 0, 0);
            hero.Cell = new Cell(-5, 0, 0);
            Assert.Equal(1, boss.Radius);
            Assert.Equal(4, boss.Castable.Single(s => s.Id == 3098).Cost);
            Assert.Equal(2, boss.Castable.Single(s => s.Id == 3099).Cooldown);
            // Isolate spell choice from the summons. Count casts, not damage rolls.
            for (int turn = 1; turn <= 3; turn++)
            {
                fight.NewRound();
                boss.Rest();
                boss.StartTurn();
                MonsterMind.Play(fight, boss);
                Assert.Equal(new Cell(-3, 0, 0), boss.Cell);
                var casts = boss.CastsBy(turn);
                Assert.Equal(turn == 3 ? 3 : 1, casts.LastRound.GetValueOrDefault(3099));
                Assert.Equal(1, casts.ThisTurn.GetValueOrDefault(3098));
                if (turn == 2) Assert.Equal(1, casts.ThisTurn.GetValueOrDefault(3097));
            }
            // What the stasis makes of its health is in a state of the client, which stands with the others as the fight begins.
            new SpellRun(fight, enemy.Passives.Single(passive => passive.Id == -Stasis.StateOf(dungeon.StasisProfile))).Stand(boss);
            if (level is 2 or 10)
                Assert.Equal(level == 2 ? 444 : 4884, boss.MostHealth);
        }
    }

    [Fact]
    public void A_crushed_cocoon_never_hatches_and_survivors_hatch_before_new_ones()
    {
        if (MapTests.Client is not { } folder) return;
        var kinds = Monster.All(folder);
        var origin = new Place(902, 0, 0, 0);
        var challengers = Challengers.From(folder);
        var enemy = challengers.Of(new WorldMonster(-2, kinds[2157], 23, origin));
        var player = new Challenger(1, ActorKind.Player, 1, 25, origin) { Health = 5000, ActionPoints = 10, MovementPoints = 6 };
        var fight = new Fight(1, new Arena(origin, null), [player], [enemy],
            new HandClock(), _ => Task.CompletedTask) { Being = challengers.BeingIn, Lots = new Random(13) };
        var boss = fight.Fighters[1];
        var hero = fight.Fighters[0];
        hero.Cell = new Cell(-2, 0, 0);
        boss.Cell = new Cell(0, 0, 0);
        foreach (var passive in enemy.Passives) new SpellRun(fight, passive).Stand(boss);
        fight.Broadcast(FightEvent.FightStart);
        void Begin()
        {
            fight.NewRound();
            boss.Rest();
            boss.StartTurn();
            fight.Raise(FightEvent.TurnStart, boss);
        }
        Cell[] Cocoons() => fight.Zones.Where(z => z.Row.Id == 411).Select(z => z.Cell).ToArray();
        Begin();
        var first = Cocoons();
        Assert.Equal(3, first.Distinct().Count());
        Assert.All(first, cell => Assert.InRange(Arena.Distance(hero.Cell, cell), 1, 2));
        Assert.DoesNotContain(fight.Fighters, f => f.Who.Breed == 735);
        var nearby = first.First(cell => Arena.Distance(hero.Cell, cell) == 1);
        hero.Rest();
        hero.StartTurn();
        Assert.True(fight.Walk(hero, [hero.Cell, nearby]));
        Assert.DoesNotContain(nearby, Cocoons());
        Begin();
        var larvae = fight.Fighters.Where(f => f.Who.Breed == 735).ToArray();
        Assert.Equal(2, larvae.Length);
        Assert.All(larvae, larva => Assert.Same(boss, larva.Summoner));
        Assert.True(first.Except([nearby]).ToHashSet().SetEquals(larvae.Select(f => f.Cell)));
        Assert.Equal(3, Cocoons().Length);
        Begin();
        Assert.Equal(2, fight.Fighters.Count(f => f.Who.Breed == 735));
    }

    [Fact]
    public void The_shin_larva_can_hit_three_characters_at_the_front_and_both_corners()
    {
        if (MapTests.Client is not { } folder) return;
        var origin = new Place(902, 0, 0, 0);
        var family = Monster.All(folder);
        var boss = Challengers.From(folder).Of(new WorldMonster(-2, family[2157], 23, origin));
        var players = Enumerable.Range(1, 3).Select(id => new Challenger(id, ActorKind.Player, 1, 25, origin)
            { Health = 5000, ActionPoints = 10, MovementPoints = 6 }).ToArray();
        var fight = new Fight(1, new Arena(origin, null), players, [boss],
            new HandClock(), _ => Task.CompletedTask) { Lots = new Random(14) };
        var monster = fight.Fighters.Single(f => f.Team == 1);
        monster.Cell = new Cell(0, 0, 0);
        var heroes = fight.Fighters.Where(f => f.Team == 0).ToArray();
        for (int i = 0; i < heroes.Length; i++)
            heroes[i].Cell = new Cell(-4, 2 * i - 2, 0);
        fight.NewRound();
        monster.StartTurn();
        MonsterMind.Play(fight, monster);
        Assert.Equal(new Cell(-2, 0, 0), monster.Cell);
        Assert.Equal(1, monster.CastsBy(1).LastRound[3099]);
        Assert.All(heroes, hero => Assert.True(hero.Health < hero.MostHealth));
    }
}
