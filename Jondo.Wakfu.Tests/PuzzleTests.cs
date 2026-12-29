using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using Xunit;

namespace Jondo.Wakfu.Tests;

/// <summary>The games the client plays as fights.</summary>
public sealed class PuzzleTests
{
    [Fact]
    public void Quarantine_requires_three_separate_rounds_of_nearby_beer()
    {
        if (MapTests.Client is not { } client)
            return;
        var kinds = Monster.All(client);
        var spells = new FightSpells(new SpellBook(client), kinds);
        Place at = new(720, 1, -32, 72);
        var player = new Challenger(1, ActorKind.Player, 1, 56, at with { X = 4 }) { Health = 600 };
        var boss = spells.Of(kinds[2803], 70, -1, at);
        var fight = new Fight(1, new Arena(at, null), [player], [boss], new HandClock(), _ => Task.CompletedTask, startsInPlace: true)
        {
            Against = new MonsterGroup(-2, new MonsterArea(720, 4, -32, 1, 1, [2803]), [])
                { Ordeal = new Ordeal { Starts = [[4,-32,72],[1,-32,72]] } }
        };
        Fighter hero = fight.Fighters[0], bwork = fight.Fighters[1];
        fight.OpenQuarantine();
        int Hit(Fighter target) => fight.Hurt(hero, target, Puzzle.Marking, 500, new Happening(new HashSet<int>(), hero, target));
        void Smash() => Assert.Equal(100, Hit(fight.Zones.First(z => z.Row.Id == 630).Body));
        Assert.Equal(0, Hit(bwork));
        bwork.Cell = new(-3,-32,72);
        Smash();
        Assert.Null(bwork.InState(2365));
        bwork.Cell = new(1,-32,72);
        Smash();
        Smash();
        Assert.Equal(1, bwork.InState(2365)?.Level);
        fight.NewRound();
        Smash();
        Assert.Equal(2, bwork.InState(2365)?.Level);
        fight.NewRound();
        Smash();
        Assert.False(bwork.Alive);
    }

    [Fact]
    public void Bworkball_requires_possession_and_the_opposite_end_zone()
    {
        if (MapTests.Client is not { } client)
            return;
        var spells = new FightSpells(new SpellBook(client), Monster.All(client));
        Place entry = new(719, 0, 0, 0);
        var rules = spells.Being(2338, 1);
        var captain = new Challenger(1, ActorKind.Player, 1, 50, entry)
            { Health = 600, ActionPoints = 6, MovementPoints = 6, Passives = [rules] };
        var ball = new Challenger(-1, ActorKind.Monster, 2783, 50, entry with { X = 1 }) { Health = 1000 };
        var fight = new Fight(1, new Arena(entry, null), [captain], [ball],
            new HandClock(), _ => Task.CompletedTask, new Puzzle([0, 0, 0]) { Bworkball = 1 });
        Fighter runner = fight.Fighters[0], target = fight.Fighters[1];
        new SpellRun(fight, rules).Stand(runner);
        fight.OpenField();
        bool Cast(int id) => fight.Cast(runner, runner.Castable.Single(s => s.Id == id), target.Cell);
        Assert.False(Cast(4044));
        Assert.True(Cast(4026));
        Assert.Same(runner, fight.BallHolder);
        Assert.False(Cast(4044));
        Assert.True(fight.Walk(runner, [runner.Cell, new Cell(0, 1, 0), new Cell(1, 1, 0)]));
        Assert.Equal(1, Arena.Distance(target.Cell, runner.Cell));
        (runner.Cell, target.Cell) = (new(-6, 0, 0), new(-7, 0, 0));
        Assert.False(Cast(4044));
        (runner.Cell, target.Cell) = (new(6, 0, 0), new(7, 0, 0));
        Assert.True(Cast(4044));
    }

    [Theory]
    [InlineData(3206, 3046, 3051, 2)]
    [InlineData(3206, 3047, 3053, 4)]
    [InlineData(3206, 3048, 3054, 8)]
    [InlineData(3239, 3046, 3055, 3)]
    [InlineData(3239, 3047, 3056, 6)]
    [InlineData(3239, 3048, 3057, 12)]
    [InlineData(3240, 3046, 3058, 5)]
    [InlineData(3240, 3047, 3059, 10)]
    [InlineData(3240, 3048, 3060, 20)]
    [InlineData(3206, 3046, 3053, 0)] // wrong topping
    [InlineData(3239, 3046, 3051, 0)] // wrong colour
    [InlineData(3206, 0, 3051, 0)]    // no topping
    public void Oven_only_scores_a_matching_order(int breed, int ingredient, int recipe, int level)
    {
        if (MapTests.Client is not { } client)
            return;
        var spells = new FightSpells(new SpellBook(client), Monster.All(client));
        Challenger Who(long id, int kind, int species, int x) => new(id, kind, species, 10, new Place(885, x, 0, 0))
            { Health = 100, ActionPoints = 6, MovementPoints = 6 };
        var fight = new Fight(1, new Arena(new Place(885, 0, 0, 0), null),
            [Who(1, ActorKind.Player, 1, 0)], [Who(-1, ActorKind.Monster, breed, 1)],
            new HandClock(), _ => Task.CompletedTask);
        Fighter chef = fight.Fighters[0], larva = fight.Fighters[1];
        (chef.Cell, larva.Cell) = (new Cell(0, 0, 0), new Cell(1, 0, 0));
        var rules = spells.Being(3049, 1);
        new SpellRun(fight, rules).Stand(chef);
        new SpellRun(fight, spells.Being(recipe, 1)).Stand(chef);
        fight.Leave(new SpellRun(fight, rules), Puzzle.Marking, rules.AreaOf(772)!, chef, new Cell(2, 0, 0), 1, 0, null, null);
        bool Cast(int id) => fight.Cast(chef, chef.Castable.Single(s => s.Id == id), larva.Cell);
        if (ingredient != 0)
        {
            new SpellRun(fight, spells.Being(ingredient, 1)).Stand(chef);
            Assert.True(Cast(4535));
            Assert.True(Cast(4537));
        }
        Assert.True(Cast(4536));
        Assert.Equal(level, chef.InState(3050)?.Level ?? 0);
        Assert.Equal(level == 0, chef.InState(recipe) != null);
        Assert.Equal(ingredient == 0, chef.InState(3124) != null);
        Assert.NotNull(larva.InState(3123));
    }

    [Fact]
    public void Arcade_requires_four_hundred_points_and_three_misses_are_not_a_surrender()
    {
        Assert.Equal(1, Fight.KitchenLimit(5));
        Assert.Equal(2, Fight.KitchenLimit(6));
        Assert.Equal(2, Fight.KitchenLimit(9));
        Assert.Equal(3, Fight.KitchenLimit(10));
        Assert.False(Fight.KitchenWon(2, false, false, 395));
        Assert.True(Fight.KitchenWon(2, false, false, 400));
        Assert.False(Fight.KitchenWon(2, false, true, 500));
        Assert.False(Fight.KitchenWon(1, false, false, 400));
        Assert.True(Fight.KitchenWon(1, true, false, 75));
    }

    private const int Costume = 4573, Diving = 4525, Air = 4086, Laden = 4530, Orichalcum = 1151, PickUp = 5857;

    [Fact]
    public void A_diver_goes_slower_with_what_it_picks_up()
    {
        if (MapTests.Client is not { } client)
            return;
        var spells = new FightSpells(new SpellBook(client), Monster.All(client));
        FightSpell[] states = [spells.Being(Costume, 1), spells.Being(Diving, 1), spells.Being(Air, 4)];
        Challenger Who(long id, int kind, int x) => new(id, kind, 1, 10, new Place(1, x, 0, 0)) { Health = 100, ActionPoints = 6, MovementPoints = 3 };
        var fight = new Fight(1, new Arena(new Place(1, 0, 0, 0), null), [Who(1, ActorKind.Player, 0)], [Who(-1, ActorKind.Monster, 6)],
            new HandClock(), _ => Task.CompletedTask);
        Fighter me = fight.Fighters[0];
        (me.Cell, fight.Fighters[1].Cell) = (new Cell(0, 0, 0), new Cell(6, 0, 0));
        foreach (FightSpell state in states)
            new SpellRun(fight, state).Stand(me);
        fight.Leave(new SpellRun(fight, states[^1]), Puzzle.Marking, states[^1].AreaOf(Orichalcum)!, me, new Cell(4, 0, 0), 1, 0, null, null);
        Assert.Equal((1, 4, 4), (me.ActionPoints, me.MovementPoints, me.InState(Air)?.Level));

        Assert.True(fight.Walk(me, [new Cell(0, 0, 0), new Cell(1, 0, 0), new Cell(2, 0, 0), new Cell(3, 0, 0)]));
        Assert.True(fight.Cast(me, me.Castable.Single(spell => spell.Id == PickUp), new Cell(4, 0, 0)));
        Assert.NotNull(me.InState(Laden));
        Assert.DoesNotContain(fight.Zones, zone => zone.Row.Id == Orichalcum);
        Assert.Equal(3, me.MostMovementPoints);
    }

    [Fact]
    public void Kitchen_reserves_one_order_per_uncooked_larva()
    {
        // With only green left, round 19 used to send two extra green
        // larvae before the next batch of three red orders.
        Assert.Empty(Fight.NeededColours([3055], [3239]));
        Assert.Equal(new[] { 0, 2 }, Fight.NeededColours([3054, 3055, 3059], [3239]));
        Assert.Equal(new[] { 0 }, Fight.NeededColours([3051, 3053, 3054], [3206, 3206]));
        Assert.Equal(new[] { 2, 2 }, Fight.NeededColours([3058, 3059, 3060], [3239, 3240]));
        Assert.Empty(Fight.NeededColours([], [3206]));
    }
}
