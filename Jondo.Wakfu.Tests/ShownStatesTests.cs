using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using Xunit;

namespace Jondo.Wakfu.Tests;

/// <summary>What the client draws on a fighter and lists in its sheet is only what it is told of.</summary>
public sealed class ShownStatesTests
{
    private const int StabilizedForATurn = 1537, StabilizingBonus = 39381, MoreMovement = 39391;

    private static (Fight Fight, List<IToClient> Told, FightSpells Spells) Begin(string folder, FightSpells? known = null)
    {
        var place = new Place(1, 0, 0, 0);
        List<IToClient> told = [];
        Challenger Who(int id) => new(id, id > 0 ? ActorKind.Player : ActorKind.Monster, 1, 50, place) { Health = 1000, ActionPoints = 6, MovementPoints = 4 };
        var fight = new Fight(7, new Arena(place, null), [Who(1), Who(2)], [Who(-1)], new HandClock(), _ => Task.CompletedTask) { Overheard = told.Add, Lots = new Random(7) };
        return (fight, told, known ?? new FightSpells(new SpellBook(folder)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public void Who_is_stabilized_has_the_ring_until_it_is_over(long id)
    {
        if (MapTests.Client is not { } folder)
            return;
        var (fight, _, spells) = Begin(folder);
        Fighter who = fight.Fighters.Single(each => each.Id == id);
        new SpellRun(fight, spells.Being(StabilizedForATurn, 1)).Go(who, who.Cell);
        Lasting state = who.InState(StabilizedForATurn)!;
        Assert.True(who.Has(FightProperty.Stabilized));
        // The ring is of the row of the property (particles 800866 and 801127), and with it the state has something to be listed by.
        Lasting ring = Assert.Single(who.Lasting, each => each.Source == state);
        Assert.True(ring is { Shown: true, Effect.IsPictured: true });
    }

    /// <summary>With something else to be listed by, as two movement points, the ring is told all the same.</summary>
    [Theory]
    [InlineData(1512)]
    [InlineData(2740)]
    public void A_state_that_gives_more_than_the_ring_has_it_too(int state)
    {
        if (MapTests.Client is not { } folder)
            return;
        var (fight, _, spells) = Begin(folder);
        Fighter who = fight.Fighters[0];
        new SpellRun(fight, spells.Being(state, 1)).Go(who, who.Cell);
        List<Lasting> its = [.. who.Lasting.Where(each => each.Source == who.InState(state))];
        Assert.True(its.Count(each => each.Shown) > 1);
        Assert.True(its.Single(each => each.Effect.Action == EffectAction.Property && each.Value == (int)FightProperty.Stabilized).Shown);
    }

    /// <summary>All the states the client lists: when one stays on somebody with anything to it, the client has to hear of some of it.</summary>
    [Fact]
    public void Every_state_that_is_listed_has_something_told_of_it()
    {
        if (MapTests.Client is not { } folder)
            return;
        var book = new FightSpells(new SpellBook(folder));
        List<int> silent = [];
        int tried = 0;
        foreach (SpellState state in GameTable.Open(folder, TableId.State).Rows(SpellState.Read).Where(each => each is { IsSeen: true, IsInstant: false }))
        {
            var (fight, _, spells) = Begin(folder, book);
            Fighter who = fight.Fighters[0];
            new SpellRun(fight, spells.Being(state.Id, 1)).Go(who, who.Cell);
            if (who.InState(state.Id) is not { } on || who.Lasting.Where(each => each.Source == on).ToList() is not { Count: > 0 } its
                || !its.Exists(IsKept))
                continue;
            tried++;
            if (!its.Exists(each => each.Shown && IsKept(each)))
                silent.Add(state.Id);
        }

        Assert.True(tried > 3000);
        Assert.Empty(silent);
    }

    /// <summary>What the client keeps on somebody once it is told: what has turns of its own.</summary>
    private static bool IsKept(Lasting each) => each.Effect.Turns is not { Base: 0, Step: 0 } || each.Effect.EndsWithTurn;

    /// <summary>Every bonus that the gauge offers has something for the sheet, also those that only wait, as the one that stabilizes when the turn ends.</summary>
    [Fact]
    public void Every_bonus_that_the_gauge_offers_is_listed()
    {
        if (MapTests.Client is not { } folder)
            return;
        IReadOnlyList<int> all = SpeedBonus.ForAll(folder);
        Assert.NotEmpty(all);
        List<int> silent = [];
        foreach (int bonus in all)
        {
            var (fight, _, spells) = Begin(folder);
            fight.CarryOut(fight.Fighters[0], bonus, spells.Bonus(bonus, 50)!);
            List<Lasting> its = [.. fight.Fighters[0].Lasting.Where(each => each.Bonus == bonus && IsKept(each))];
            if (its.Count > 0 && !its.Exists(each => each.Shown))
                silent.Add(bonus);
        }

        Assert.True(silent.Count == 0, $"nothing told of {string.Join(' ', silent)} among {all.Count}");
    }

    [Theory]
    [InlineData(StabilizingBonus)]
    [InlineData(MoreMovement)]
    public void A_bonus_of_speed_is_listed_as_one(int bonus)
    {
        if (MapTests.Client is not { } folder)
            return;
        var (fight, told, spells) = Begin(folder);
        fight.CarryOut(fight.Fighters[0], bonus, spells.Bonus(bonus, 50)!);
        Lasting put = Assert.Single(fight.Fighters[0].Lasting);
        Assert.True(put.Shown);
        // The client takes its name and its picture from where it comes from: 21 is the gauge, and the number is that of the effect.
        EffectExecution said = told.OfType<EffectExecution>().Last();
        Assert.Equal((EffectOrigin.SpeedBonus, (long)bonus), said.Origin);
    }
}
