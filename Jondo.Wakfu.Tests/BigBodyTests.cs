using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using Xunit;

namespace Jondo.Wakfu.Tests;

/// <summary>Those whose body takes nine cells: every one of them is theirs.</summary>
public sealed class BigBodyTests
{
    private static readonly FightSpell Hit = SpellRunTests.Spell(SpellRunTests.Does(EffectKind.FireDamage, SpellRunTests.Enemy, 10));

    /// <summary>Somebody at 0,0 and a big one in the middle of a flat ground, with the turn for the first.</summary>
    private static (Fight Fight, Fighter Me, Fighter Big) Met(Cell big, FightSpell? spell = null, params FightSpell[] its)
    {
        var fight = new Fight(1, new Arena(new Place(1, 0, 0, 0), null),
            [new Challenger(1, ActorKind.Player, 1, 50, new Place(1, 0, 0, 0)) { Health = 1000, ActionPoints = 30, MovementPoints = 6, Spells = [spell ?? Hit] }],
            [new Challenger(-2, ActorKind.Monster, 1, 50, new Place(1, 6, 0, 0)) { Health = 1000, ActionPoints = 6, MovementPoints = 4, Radius = 1, Spells = its }],
            new HandClock(), _ => Task.CompletedTask) { Lots = new Random(1) };
        (fight.Fighters[0].Cell, fight.Fighters[1].Cell) = (new Cell(0, 0, 0), big);
        (fight.Fighters[0].Direction, fight.Fighters[1].Direction) = (1, 5);
        return (fight, fight.Fighters[0], fight.Fighters[1]);
    }

    [Fact]
    public void The_client_says_which_ones_are_big()
    {
        if (MapTests.Client is not { } folder)
            return;
        var all = Monster.All(folder);
        Assert.All(all.Values, kind => Assert.InRange(kind.Radius, 0, 1));
        Assert.Equal(82, all.Values.Count(kind => kind.Radius == 1));
        const int whisperer = 5516;
        Assert.Equal(1, new FightSpells(new SpellBook(folder), all).Of(all[whisperer], 230, -1, default).Radius);
    }

    [Fact]
    public void Every_cell_of_it_is_taken_and_can_be_hit()
    {
        (Fight fight, Fighter me, Fighter big) = Met(new Cell(4, 0, 0));
        for (int x = 3; x <= 5; x++)
            for (int y = -1; y <= 1; y++)
            {
                Assert.Same(big, fight.StandingAt(new Cell(x, y, 0)));
                Assert.False(fight.IsFree(new Cell(x, y, 0)));
            }

        Assert.Null(fight.StandingAt(new Cell(2, 0, 0)));
        Assert.Null(fight.StandingAt(new Cell(6, 1, 0)));
        Assert.True(fight.Cast(me, Hit, new Cell(3, 1, 0)));
        Assert.True(fight.Cast(me, Hit, new Cell(3, 0, 0)));
        Assert.Equal(980, big.Health);
        Assert.True(fight.Sees(me.Cell, new Cell(3, 0, 0)));
        Assert.False(fight.Sees(new Cell(0, 0, 0), new Cell(8, 0, 0))); // it hides what is behind
    }

    [Fact]
    public void An_area_that_touches_its_edge_hits_it_once()
    {
        FightSpell burst = SpellRunTests.Spell(SpellRunTests.Does(EffectKind.FireDamage, SpellRunTests.Enemy, 10) with { Area = AreaShape.Circle, AreaSize = [2] });
        (Fight fight, Fighter me, Fighter big) = Met(new Cell(4, 0, 0), burst);
        Assert.True(fight.Cast(me, burst, new Cell(2, 0, 0)));
        Assert.Equal(990, big.Health);
        Assert.True(fight.Cast(me, burst, new Cell(0, 0, 0)));
        Assert.Equal(990, big.Health);
    }

    [Fact]
    public void It_is_as_far_as_its_edge_and_holds_whoever_is_beside_it()
    {
        (Fight fight, Fighter me, Fighter big) = Met(new Cell(4, 0, 0));
        Assert.Equal((3, 1), (big.DistanceTo(me), big.DistanceTo(new Cell(2, 1, 0))));
        big.SetStat(FighterStat.Lock, 500);
        Assert.Equal((0, 0), fight.LossAt(me, new Cell(1, 0, 0)));
        Assert.NotEqual((0, 0), fight.LossAt(me, new Cell(2, 1, 0)));
        Assert.Equal((0, 0), fight.LossAt(me, new Cell(2, 2, 0))); // only a corner
    }

    [Fact]
    public void Nobody_walks_through_it_and_it_walks_with_its_whole_body()
    {
        (Fight fight, Fighter me, Fighter big) = Met(new Cell(4, 0, 0));
        Cell At(int x, int y = 0) => new(x, y, 0);
        Assert.True(fight.Walk(me, [At(0), At(1), At(2), At(3)]));
        Assert.Equal(At(2), me.Cell);                    // in front of its edge

        Assert.False(fight.Walk(big, [At(4), At(3)]));   // the other one is in the way of its edge
        Assert.True(fight.Walk(big, [At(4), At(5), At(6)]));
        Assert.Equal(At(6), big.Cell);                   // what it takes now does not hinder it
        Cell edge = fight.Arena.All.MaxBy(cell => cell.X - Math.Abs(cell.Y));
        Assert.False(fight.HasRoom(big, edge));          // part of it would be out of the ground
    }

    [Fact]
    public void It_is_pushed_and_pulled_as_a_whole()
    {
        FightSpell Moves(int action, int cells) => SpellRunTests.Spell(SpellRunTests.Does(action, SpellRunTests.Enemy, cells));
        FightSpell pull = Moves(EffectAction.Pull, 5), push = Moves(EffectAction.Push, 2);
        (Fight fight, Fighter me, Fighter big) = Met(new Cell(5, 0, 0), pull);
        Assert.True(fight.Cast(me, pull, new Cell(4, 0, 0)));
        Assert.Equal(new Cell(2, 0, 0), big.Cell);       // its edge touches who pulls
        Assert.True(fight.Cast(me, push, new Cell(1, 0, 0)));
        Assert.Equal(new Cell(4, 0, 0), big.Cell);
    }

    [Fact]
    public void When_it_plays_it_comes_beside_its_enemy_and_hits_it_from_its_middle()
    {
        FightSpell claw = Hit with { Uid = 9, Id = 9, MinRange = 2, MaxRange = 3, PerTurn = 1, Power = 10 };
        (Fight fight, Fighter me, Fighter big) = Met(new Cell(6, 0, 0), its: claw);
        MonsterMind.Play(fight, big);
        Assert.InRange(big.DistanceTo(me), 1, 2);
        Assert.Equal(990, me.Health);
    }
}
