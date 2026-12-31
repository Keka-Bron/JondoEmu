using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using static Jondo.Wakfu.Tests.SpellRunTests;

namespace Jondo.Wakfu.Tests;

public sealed class TacticsTests
{
    internal static (Fight Fight, Fighter Me, Fighter Ally, Fighter Enemy) Party(params FightSpell[] spells) => Party(null, spells);

    internal static (Fight Fight, Fighter Me, Fighter Ally, Fighter Enemy) Party(Arena? arena, params FightSpell[] spells)
    {
        var place = new Place(1, 0, 0, 0);
        var boss = new Challenger(-1, ActorKind.Monster, 17, 10, place)
            { Health = 100, ActionPoints = 6, MovementPoints = 3, WakfuPoints = 6, Spells = spells };
        var friend = boss with { Id = -2, Breed = 18, Spells = [] };
        var rival = friend with { Id = 1, Kind = ActorKind.Player, Breed = 1, Place = new Place(1, 3, 0, 0) };
        var area = new MonsterArea(1, 0, 0, 1, 1, [17]) { Boss = 17 };
        var fight = new Fight(1, arena ?? new Arena(place, null), [boss, friend], [rival], new HandClock(), _ => Task.CompletedTask)
            { Against = new MonsterGroup(-3, area, []), Lots = new Random(1) };
        var (me, ally, enemy) = (fight.Fighters[0], fight.Fighters[1], fight.Fighters[2]);
        (me.Cell, ally.Cell, enemy.Cell) = (new Cell(0, 0, 0), new Cell(0, 2, 0), new Cell(3, 0, 0));
        return (fight, me, ally, enemy);
    }

    private static readonly FightSpell Hit = Spell(Does(EffectKind.FireDamage, Enemy, 5)) with { Cost = 6, Power = 5, MinRange = 1 };

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void A_ranged_monster_can_make_room_for_a_shot_over_two_turns(int distance)
    {
        var (fight, me, _, enemy) = Party(Hit with { MinRange = 6, MaxRange = 7, InLineOnly = true });
        enemy.Cell = new Cell(distance, 0, 0);
        me.MovementPoints = 2;
        MonsterMind.Play(fight, me);
        Assert.Equal((new Cell(-2, 0, 0), 100), (me.Cell, enemy.Health));
        me.MovementPoints = 2;
        MonsterMind.Play(fight, me);
        Assert.Equal(6, Arena.Distance(me.Cell, enemy.Cell));
        Assert.True(enemy.Health < 100);
    }

    [Fact]
    public void A_diagonal_shot_can_be_prepared_from_outside_melee()
    {
        var (fight, me, _, enemy) = Party(Hit with { MinRange = 6, MaxRange = 7, Diagonally = true });
        enemy.Cell = new Cell(1, 1, 0);
        me.MovementPoints = 2;
        MonsterMind.Play(fight, me);
        Assert.Equal(new Cell(-1, -1, 0), me.Cell);
        me.MovementPoints = 2;
        MonsterMind.Play(fight, me);
        Assert.True(enemy.Health < 100);
    }

    [Fact]
    public void A_nearby_target_does_not_prompt_retreat_from_a_reachable_one()
    {
        var (fight, me, near, far) = Met(Hit with { MinRange = 4, MaxRange = 5 }, (2, 0), (-6, 0));
        me.MovementPoints = 1;
        MonsterMind.Play(fight, me);
        Assert.Equal(100, near.Health);
        Assert.True(far.Health < 100);
    }

    [Fact]
    public void A_point_attack_cannot_spend_the_turn_on_an_excluded_target()
    {
        var (fight, me, _, enemy) = Party(Hit with { Effects = [Does(EffectKind.FireDamage, Enemy | EffectTargets.Monsters, 5)] });
        MonsterMind.Play(fight, me);
        Assert.Equal((6, 100), (me.ActionPoints, enemy.Health));
    }

    [Theory]
    [InlineData(0, 100, 0)]
    [InlineData(5, 95, 4)]
    public void A_finishing_opportunity_depends_on_remaining_armour(int armour, int closeHp, int farHp)
    {
        var (fight, me, close, far) = Met(Hit, (1, 0), (3, 0));
        far.Hurt(96);
        far.Armor = armour;
        MonsterMind.Play(fight, me);
        Assert.Equal((closeHp, farHp), (close.Health, far.Health));
    }

    [Fact]
    public void A_blast_can_aim_between_enemies_even_when_occupied_cells_are_legal()
    {
        var hit = Does(EffectKind.FireDamage, Enemy, 5) with { Area = AreaShape.Circle, AreaSize = [1] };
        var (fight, me, near, far) = Met(Hit with { Effects = [hit] }, (2, 0), (4, 0));
        MonsterMind.Play(fight, me);
        Assert.Equal((95, 95), (near.Health, far.Health));
    }

    [Fact]
    public void A_sealed_enemy_does_not_prevent_pursuit_of_another()
    {
        var (fight, me, near, _) = Met(Hit with { MaxRange = 1 }, (2, 0), (-7, 0));
        var wall = new GroundArea(9, "WALL") { Shape = AreaShape.Point };
        foreach (var cell in fight.Arena.Around(near.Cell))
            fight.Leave(new SpellRun(fight, Hit), Hit.Effects[0], wall, near, cell, 1, 0, null, null);
        me.MovementPoints = 2;
        MonsterMind.Play(fight, me);
        Assert.Equal(new Cell(-2, 0, 0), me.Cell);
    }

    [Fact]
    public void A_boss_can_pull_an_enemy_into_reach_of_its_melee_attack()
    {
        var pull = Spell(Does(EffectAction.Pull, Enemy, 2)) with { Uid = 2 };
        var (fight, me, _, target) = Party(Hit with { Cost = 4, MaxRange = 1 }, pull);
        me.MovementPoints = 1;
        MonsterMind.Play(fight, me);
        Assert.Equal((1, 95, 0), (target.Cell.X, target.Health, me.ActionPoints));
    }
}
