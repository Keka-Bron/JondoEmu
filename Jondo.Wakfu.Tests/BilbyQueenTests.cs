using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

public sealed class BilbyQueenTests
{
    [Theory]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void BilbyQueen_requires_the_displayed_distance_at_every_stasis_level(bool onRay, bool isolate)
    {
        if (MapTests.Client is not { } folder) return;
        var dungeon = Dungeon.All(folder)[11];
        var kinds = Monster.All(folder);
        var room = Assert.Single(new Dungeons(folder, new WorldMaps(folder), kinds, new WakfuSettings().ContentFolder)
            .AreasOf(dungeon.World), area => area.Boss == 2469);
        var origin = new Place(dungeon.World, 0, 0, 0);
        var group = new MonsterGroup(-1, room, [new WorldMonster(-2, kinds[2469], kinds[2469].MinLevel, origin)]);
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
            boss.Rest();
            fight.NewRound();
            boss.StartTurn();
            fight.Raise(FightEvent.TurnStart, boss);
            var hero = fight.Fighters[0];
            int required = boss.InState(1896)!.Level;
            Assert.InRange(required, 1, 7);
            var shot = new FightSpell(1, 1, 1, 3, 1, 9,
            [
                new SpellEffect(1, EffectKind.FireDamage, 1)
                {
                    Area = AreaShape.Point, Targets = EffectTargets.InArea | EffectTargets.Enemies,
                    Values = [new PerLevel(100, 0)], Chance = new PerLevel(100, 0), MaxLevel = 200
                }
            ]);
            int before = boss.Health;
            hero.Cell = new Cell(-required - 1, 0, 0);
            new SpellRun(fight, shot).Go(hero, boss.Cell);
            Assert.Equal(before, boss.Health);
            hero.Cell = new Cell(-required, 0, 0);
            new SpellRun(fight, shot).Go(hero, boss.Cell);
            Assert.True(boss.Health < before);

            boss.SetHealth(boss.MostHealth * 37 / 100, most: false);
            fight.Raise(FightEvent.TurnEnd, boss);
            Assert.Null(boss.InState(2025));
            boss.Rest();
            fight.NewRound();
            boss.StartTurn();
            fight.Raise(FightEvent.TurnStart, boss);
            boss.SetHealth(boss.MostHealth * 35 / 100, most: false);
            fight.Raise(FightEvent.TurnEnd, boss);
            Assert.NotNull(boss.InState(2025));
            boss.Rest();
            fight.NewRound();
            boss.StartTurn();
            fight.Raise(FightEvent.TurnStart, boss);
            // Isolate each four-AP sector from follow-up attacks.
            hero.Cell = new Cell(-4, onRay ? 0 : -3, 0);
            int sectorDamage = hero.MostHealth / 5 * enemy.Strength / 100;
            if (isolate) boss.ActionPoints = 4;
            int hp = hero.Health;
            MonsterMind.Play(fight, boss);
            if (isolate) Assert.Equal(onRay ? sectorDamage : 0, hp - hero.Health);
            Assert.Null(boss.InState(2025));
            Assert.NotNull(boss.InState(2026));
            fight.Raise(FightEvent.TurnEnd, boss);
            Assert.Null(boss.InState(2025));
            boss.Rest();
            fight.NewRound();
            boss.StartTurn();
            fight.Raise(FightEvent.TurnStart, boss);
            if (isolate) boss.ActionPoints = 4;
            hp = hero.Health;
            MonsterMind.Play(fight, boss);
            if (isolate) Assert.Equal(onRay ? 0 : sectorDamage, hp - hero.Health);
            Assert.NotNull(boss.InState(2025));
            Assert.Null(boss.InState(2026));
        }
    }
}
