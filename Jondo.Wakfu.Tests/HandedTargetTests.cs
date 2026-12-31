using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Builds;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.World;
using Xunit;
using static Jondo.Wakfu.Tests.SpellRunTests;

namespace Jondo.Wakfu.Tests;

/// <summary>Forty rows of the client say that they look for somebody in some cells and have none to look in: they are for whoever they are handed to.</summary>
public sealed class HandedTargetTests
{
    private static (Fight Fight, Fighter Me, Fighter Friend) Going()
    {
        Challenger Who(long id, int x) => new(id, ActorKind.Player, 10, 200, new Place(1, x, 0, 0)) { Health = 1000, ActionPoints = 6, MovementPoints = 5, WakfuPoints = 6 };
        var fight = new Fight(1, new Arena(new Place(1, 0, 0, 0), null), [Who(1, 0), Who(2, 1)], [Who(3, 5)], new HandClock(), _ => Task.CompletedTask) { Lots = new Random(1) };
        (fight.Fighters[0].Cell, fight.Fighters[1].Cell, fight.Fighters[2].Cell) = (new Cell(0, 0, 0), new Cell(0, 3, 0), new Cell(5, 0, 0));
        return (fight, fight.Fighters[0], fight.Fighters[1]);
    }

    /// <summary>What these are worth beyond their numbers is all in a state that whoever wears them is in: each Dofus, the Eternal Sword, some emblems and whole sets.</summary>
    [Theory]
    [InlineData(28417, 6731)]                                // the Turquoise Dofus
    [InlineData(20720, 4570)]                                // Prismatic
    [InlineData(31361, 8251)]                                // Ivory
    [InlineData(32351, 8784)]                                // Ebony
    [InlineData(33395, 9364)]                                // Crimson
    [InlineData(29456, 7106)]                                // the Dofushu
    [InlineData(26593, 5886)]                                // the Eternal Sword
    [InlineData(32617, 9077)]                                // the emblems of the Clockmaker
    [InlineData(32618, 9078)]
    [InlineData(29447, 7072)]                                // one of the Impure
    [InlineData(18091, 2636)]                                // Tormented
    [InlineData(23992, 2514)]                                // Forgotten
    public void Who_wears_an_item_that_works_by_a_state_is_in_it(int item, int state)
    {
        if (MapTests.Client is not { } folder)
            return;
        var book = new SpellBook(folder);
        var bonuses = new Bonuses();
        new ItemEffects(new ItemBook(folder), book).AddTo(bonuses, [new OwnedItem(1, 1, item)]);
        var (fight, me, friend) = Going();
        foreach (FightSpell passive in bonuses.Passives.Select(new FightSpells(book).With))
            new SpellRun(fight, passive).Stand(me);
        Assert.NotNull(me.InState(state));
        Assert.Null(friend.InState(state));
    }

    /// <summary>The client draws what is worn by itself: the state of a costume, which only shows it, is not for fights.</summary>
    [Fact]
    public void A_costume_brings_nothing_to_a_fight()
    {
        if (MapTests.Client is not { } folder)
            return;
        var book = new SpellBook(folder);
        var items = new ItemBook(folder);
        var worn = new ItemEffects(items, book);
        int costumes = 0, working = 0;
        foreach (Item each in items.Items.Values.Where(each => items.Types.GetValueOrDefault(each.Type)?.Positions.Contains(WornAt.Costume) == true
            && worn.EffectsOf(each).Any(row => row.Action == EffectAction.PutState)))
        {
            var bonuses = new Bonuses();
            worn.AddTo(bonuses, [new OwnedItem(1, 1, each.Id)]);
            costumes++;
            working += bonuses.Passives.Count > 0 ? 1 : 0;
        }

        Assert.True(costumes > 500, $"only {costumes}");
        Assert.Equal(1, working);                            // there is one that does more than to show
    }

    /// <summary>The state that every Sadida is in hands its masteries on to the plants it calls, from the first round on.</summary>
    [Fact]
    public void What_a_Sadida_calls_has_its_mastery()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int plantSummoner = 7561, called = 378328;     // the row that says that a plant has come
        var book = new SpellBook(folder);
        var spells = new FightSpells(book);
        var (fight, me, plant) = Going();
        me.SetStat(FighterStat.FireMastery, 500);
        new SpellRun(fight, spells.Being(plantSummoner, 1)).Go(me, me.Cell);
        fight.Broadcast(FightEvent.RoundStart);
        Assert.Equal(0, plant.Stat(FighterStat.FireMastery));
        new SpellRun(fight, spells.With(Spell(book.Effect(called)! with { Criterion = "" }))).Go(me, plant.Cell);
        Assert.Equal(500, plant.Stat(FighterStat.FireMastery));
    }

    /// <summary>With no one handed to it, there is nobody for it: it does not go for all there are.</summary>
    [Fact]
    public void With_nobody_handed_it_is_for_nobody()
    {
        var (fight, me, friend) = Going();
        new SpellRun(fight, Spell(Does(EffectKind.FireDamage, EffectTargets.InArea, 10) with { Area = AreaShape.Nothing })).Go(me, friend.Cell);
        Assert.All(fight.Fighters, each => Assert.Equal(each.MostHealth, each.Health));
    }
}
