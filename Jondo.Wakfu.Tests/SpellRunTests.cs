using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using Xunit;

namespace Jondo.Wakfu.Tests;

/// <summary>What each kind of effect does to those in a fight.</summary>
public sealed class SpellRunTests
{
    internal const EffectTargets Enemy = EffectTargets.InArea | EffectTargets.Enemies;

    /// <summary>One against two on flat ground, all where the test wants them and with the turn for the first one.</summary>
    internal static (Fight Fight, Fighter Me, Fighter One, Fighter Other) Met(
        FightSpell spell, (int X, int Y) one, (int X, int Y) other, Func<FighterStat, int>? stat = null, int kind = ActorKind.Monster)
    {
        Challenger Who(long id, int x) => new(id, kind, 1, 10, new Place(1, x, 0, 0))
        {
            Health = 100, ActionPoints = 6, MovementPoints = 3, WakfuPoints = 6, Spells = [spell], Stat = stat ?? (_ => 0),
        };
        var fight = new Fight(1, new Arena(new Place(1, 0, 0, 0), null), [Who(-1, 0)], [Who(-2, 3), Who(-3, 4)],
            new HandClock(), _ => Task.CompletedTask) { Lots = new Random(1) };
        (Fighter me, Fighter first, Fighter second) = (fight.Fighters[0], fight.Fighters[1], fight.Fighters[2]);
        (me.Cell, first.Cell, second.Cell) = (new Cell(0, 0, 0), new Cell(one.X, one.Y, 0), new Cell(other.X, other.Y, 0));
        (me.Direction, first.Direction, second.Direction) = (1, 5, 5);           // face to face
        return (fight, me, first, second);
    }

    internal static FightSpell Spell(params SpellEffect[] effects) => new(1, 1, 10, Cost: 2, MinRange: 0, MaxRange: 9, effects);

    internal static SpellEffect Does(int action, EffectTargets targets, params float[] values) => new(1, action, 1)
    {
        Area = AreaShape.Point, ByFacing = true, Targets = targets, Chance = new PerLevel(100, 0), MaxLevel = 200,
        Values = [.. values.Select(value => new PerLevel(value, 0))],
    };

    [Fact]
    public void An_area_hits_all_the_enemies_in_it_and_nobody_else()
    {
        SpellEffect blow = Does(EffectKind.FireDamage, Enemy, 10) with { Area = AreaShape.Circle, AreaSize = [2] };
        FightSpell spell = Spell(blow);
        var (fight, me, one, other) = Met(spell, (2, 0), (3, 1));
        other.Direction = 3;
        Assert.True(fight.Cast(me, spell, one.Cell));
        Assert.Equal((100, 90), (me.Health, one.Health));
        Assert.Equal(89, other.Health);                  // 10 and a tenth more, it is hit from the side
        Assert.Equal(4, me.ActionPoints);
    }

    [Fact]
    public void Masteries_add_and_resistances_take_away()
    {
        FightSpell spell = Spell(Does(EffectKind.WaterDamage, Enemy, 10));
        var (fight, me, one, _) = Met(spell, (1, 0), (9, 0), stat => stat switch
        {
            FighterStat.ElementalMastery => 50, FighterStat.WaterMastery => 50, FighterStat.WaterResistance => 100, _ => 0,
        });
        fight.Cast(me, spell, one.Cell);
        Assert.Equal(100 - 16, one.Health);              // twice as much, and a fifth less
        one.Direction = 1;                               // turning its back
        fight.Cast(me, spell, one.Cell);
        Assert.Equal(100 - 16 - 20, one.Health);
    }

    [Fact]
    public void Somebody_pushed_stops_against_the_next_one()
    {
        FightSpell spell = Spell(Does(EffectAction.Push, Enemy, 5));
        var (fight, me, one, other) = Met(spell, (1, 0), (4, 0));
        fight.Cast(me, spell, one.Cell);
        Assert.Equal((3, 0), (one.Cell.X, one.Cell.Y));
        Assert.Equal((4, 0), (other.Cell.X, other.Cell.Y));
    }

    [Fact]
    public void Somebody_pulled_comes_next_to_who_pulls()
    {
        FightSpell spell = Spell(Does(EffectAction.Pull, Enemy, 9));
        var (fight, me, one, _) = Met(spell, (0, 4), (4, 0));
        fight.Cast(me, spell, one.Cell);
        Assert.Equal((0, 1), (one.Cell.X, one.Cell.Y));
    }

    [Fact]
    public void One_goes_to_a_free_cell_or_changes_places_or_comes_near()
    {
        FightSpell jump = Spell(Does(EffectAction.TeleportCaster, EffectTargets.InArea));
        var (fight, me, one, _) = Met(jump, (3, 0), (4, 0));
        fight.Cast(me, jump, one.Cell);
        Assert.Equal((0, 0), (me.Cell.X, me.Cell.Y));    // somebody is there
        fight.Cast(me, jump, new Cell(1, 2, 0));
        Assert.Equal((1, 2), (me.Cell.X, me.Cell.Y));

        FightSpell swap = Spell(Does(EffectAction.Swap, Enemy));
        (fight, me, one, _) = Met(swap, (3, 0), (4, 0));
        fight.Cast(me, swap, one.Cell);
        Assert.Equal((3, 0), (me.Cell.X, one.Cell.X));

        FightSpell near = Spell(Does(EffectAction.Approach, EffectTargets.InArea));
        (fight, me, one, _) = Met(near, (4, 0), (9, 0));
        fight.Cast(me, near, one.Cell);
        Assert.Equal(3, me.Cell.X);
    }

    [Fact]
    public void A_group_hands_its_target_on_and_a_blow_can_heal_who_gives_it()
    {
        SpellEffect steal = Does(EffectAction.OneAfterAnother, Enemy, 50) with { Id = 10 };
        SpellEffect blow = Does(EffectKind.EarthDamage, Enemy, 20) with { Id = 11 };
        SpellEffect heal = Does(EffectAction.LifeStealHeal, EffectTargets.Anybody, -1) with { Id = 12 };
        FightSpell spell = Spell(steal) with { Inside = effect => effect.Id == 10 ? [blow, heal] : [] };
        var (fight, me, one, _) = Met(spell, (1, 0), (9, 0));
        me.Hurt(30);
        fight.Cast(me, spell, one.Cell);
        Assert.Equal((80, 80), (one.Health, me.Health));
    }

    [Fact]
    public void A_condition_looks_at_who_is_there()
    {
        SpellEffect hurts = Does(EffectKind.AirDamage, EffectTargets.InArea, 10) with { Criterion = "IsEnnemy() and GetDistanceBetweenCasterAndTarget() == 1" };
        SpellEffect heals = Does(EffectAction.AirHeal, EffectTargets.InArea, 10) with { Criterion = "not IsEnemy() and GetCharacInPct(\"HP\", \"caster\") < 90" };
        FightSpell spell = Spell(hurts, heals);
        var (fight, me, one, other) = Met(spell, (1, 0), (2, 0));
        fight.Cast(me, spell, one.Cell);
        fight.Cast(me, spell, other.Cell);
        Assert.Equal((90, 100), (one.Health, other.Health));
        me.Hurt(20);
        fight.Cast(me, spell, me.Cell);
        Assert.Equal(90, me.Health);
    }

    [Fact]
    public void A_state_brings_what_it_does_adds_up_and_goes_with_its_turns()
    {
        SpellEffect weakens = Does(90, EffectTargets.Anybody, 100) with { Id = 21 };
        var state = new SpellState(5, MaxLevel: 3) { Turns = new PerLevel(1, 0), Cumulative = true, Replaceable = true, EndsWithTurn = true, Effects = [21] };
        SpellEffect put = Does(EffectAction.PutState, Enemy, 5, 2, -1);
        SpellEffect blow = Does(EffectKind.FireDamage, Enemy, 10) with { Criterion = "GetStateLevel(5, \"target\") == 3 and HasStateFromUser(5, \"target\")" };
        FightSpell spell = Spell(blow, put) with { EffectOf = id => id == 21 ? weakens : null, StateOf = id => id == 5 ? state : null };
        var (fight, me, one, _) = Met(spell, (1, 0), (9, 0));
        fight.Cast(me, spell, one.Cell);
        Assert.Equal((2, -100, 100), (one.InState(5)!.Level, one.Stat(FighterStat.ElementalResistance), one.Health));
        fight.Cast(me, spell, one.Cell);                 // two and two, but three at the most
        Assert.Equal((3, -100, 2), (one.InState(5)!.Level, one.Stat(FighterStat.ElementalResistance), one.Lasting.Count));
        fight.Cast(me, spell, one.Cell);
        Assert.Equal(100 - 13, one.Health);              // a quarter more without that resistance
        fight.Age(one, starting: true);
        Assert.NotNull(one.InState(5));
        fight.Age(one, starting: false);
        Assert.Empty(one.Lasting);
        Assert.Equal(0, one.Stat(FighterStat.ElementalResistance));
    }

    [Fact]
    public void More_movement_lasts_its_turns_and_no_longer()
    {
        FightSpell spell = Spell(Does(EffectAction.MovementPointsBoost, EffectTargets.Caster, 2, 1, 0) with { Turns = new PerLevel(1, 0) });
        var (fight, me, _, _) = Met(spell, (1, 0), (9, 0));
        fight.Cast(me, spell, me.Cell);
        Assert.Equal((5, 5), (me.MovementPoints, me.MostMovementPoints));
        me.Rest();
        Assert.Equal(5, me.MovementPoints);
        fight.NewRound();
        fight.NewRound();
        fight.Age(me, starting: true);
        Assert.Equal((3, 3), (me.MovementPoints, me.MostMovementPoints));
    }

    [Fact]
    public void Shapes_turn_with_the_caster()
    {
        Assert.Equal(13, EffectArea.Cells(AreaShape.Circle, [2], default, 1).Count());
        Assert.Equal(9, EffectArea.Cells(AreaShape.Cross, [2], default, 1).Count());
        Assert.Equal(9, EffectArea.Cells(AreaShape.Rectangle, [3], default, 1).Count());
        Assert.Equal([(0, 0), (1, 0), (2, 0)], EffectArea.Cells(AreaShape.InvertedT, [0, 2], default, 1));
        Assert.Equal([(0, 0), (0, -1), (0, -2)], EffectArea.Cells(AreaShape.InvertedT, [0, 2], default, 7));
        Assert.Equal([(5, 5), (5, 6), (4, 6), (6, 6)], EffectArea.Cells(AreaShape.Cone, [2], new Cell(5, 5, 0), 3)
            .OrderBy(cell => cell.Y).ThenBy(cell => Math.Abs(cell.X - 5)).ThenBy(cell => cell.X));
    }

    /// <summary>Every active spell of every breed is cast at an enemy, at a free cell and at oneself.</summary>
    [Fact]
    public void Most_spells_of_the_breeds_do_something()
    {
        if (MapTests.Client is not { } client)
            return;
        var book = new SpellBook(client);
        var spells = new FightSpells(book, Monster.All(client));
        List<string> nothing = [];
        int all = 0;
        foreach (Breed breed in Breed.All(client).Values)
            foreach (Spell row in book.Of(breed.Id, 50).Where(spell => !spell.IsPassive && spell.Breed == breed.Id))
            {
                all++;
                FightSpell spell = spells.Of(row, 50) with { Cost = 0, WakfuCost = 0, MovementCost = 0, StasisCost = 0, Breeze = 0, MinRange = 0, MaxRange = 9, InLineOnly = false, DiagonallyOnly = false, Diagonally = false, NeedsSight = false };
                bool done = false;
                foreach ((int x, int y) in new[] { (1, 0), (2, 0), (3, 1), (0, 0) })
                {
                    var (fight, me, one, other) = Met(spell, (x == 0 ? 1 : x == 3 ? 1 : x, 0), (x, 2));
                    me.Hurt(50);
                    me.WakfuPoints = 3;
                    string Now() => string.Join(';', fight.Fighters.Select(who => (who.Cell, who.Health, who.ActionPoints, who.MovementPoints, who.WakfuPoints, who.Lasting.Count)));
                    string before = Now();
                    fight.Cast(me, spell, new Cell(x, y, 0));
                    done |= Now() != before;
                }

                if (!done)
                    nothing.Add($"{breed.Id}:{row.Id}");
            }

        Assert.True(nothing.Count <= 27, $"{nothing.Count} of {all} do nothing: {string.Join(' ', nothing)}");
    }
}
