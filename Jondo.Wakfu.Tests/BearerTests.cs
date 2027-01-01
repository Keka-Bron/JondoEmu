using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using Xunit;

namespace Jondo.Wakfu.Tests;

/// <summary>
/// The rows of a state are for whoever bears it, also those that name the caster: the client hands each of them to who is in the state and looks at no mark (fdz.c, Qj.g and
/// Qj.d). What each of these spells does to whom is in its own words in the client.
/// </summary>
public sealed class BearerTests
{
    private const int PoisonedWind = 919, BondOfFriendship = 781, Earthquake = 4670, Exaltation = 4682, LiquidAssets = 4099, Much = 20_000;

    private static (SpellBook Book, FightSpells Spells)? _table;

    private static FightSpell Of(string folder, int spell)
    {
        var (book, spells) = _table ??= new SpellBook(folder) is var all ? (all, new FightSpells(all, Monster.All(folder))) : default;
        return spells.Of(book.Spell(spell)!, 200) with { Cost = 0, WakfuCost = 0, MovementCost = 0 };
    }

    /// <summary>Me and a friend against two, with the first of them two cells ahead.</summary>
    private static (Fight Fight, Fighter Me, Fighter Friend, Fighter Foe) Going(int breed)
    {
        Challenger Who(long id, int x) => new(id, id > 0 ? ActorKind.Player : ActorKind.Monster, breed, 200, new Place(1, x, 0, 0)) { Health = Much, ActionPoints = 12, MovementPoints = 6, WakfuPoints = 6 };
        var fight = new Fight(1, new Arena(new Place(1, 0, 0, 0), null), [Who(1, 0), Who(2, 1)], [Who(-3, 5), Who(-4, 6)], new HandClock(), _ => Task.CompletedTask) { Lots = new Random(1) };
        (Fighter me, Fighter friend, Fighter foe, Fighter other) = (fight.Fighters[0], fight.Fighters[1], fight.Fighters[2], fight.Fighters[3]);
        (me.Cell, friend.Cell, foe.Cell, other.Cell) = (new Cell(0, 0, 0), new Cell(-3, 3, 0), new Cell(2, 0, 0), new Cell(-5, -5, 0));
        (me.Direction, foe.Direction) = (1, 5);
        return (fight, me, friend, foe);
    }

    private static void Hit(Fight fight, Fighter who, Fighter whom) =>
        new SpellRun(fight, SpellRunTests.Spell(SpellRunTests.Does(EffectKind.FireDamage, EffectTargets.InArea, 1000))).Go(who, whom.Cell);

    /// <summary>"Targets hit by the poison have their damage reduced": it was the damage of the Sadida.</summary>
    [Fact]
    public void Those_in_the_poisoned_wind_hurt_less_and_not_its_Sadida()
    {
        if (MapTests.Client is not { } folder)
            return;
        var (fight, me, _, foe) = Going(breed: 10);
        foe.Cell = new Cell(4, 0, 0);
        new SpellRun(fight, Of(folder, PoisonedWind)).Go(me, foe.Cell);
        Assert.Equal((0, -20), (me.Stat(FighterStat.DamageInflicted), foe.Stat(FighterStat.DamageInflicted)));
    }

    /// <summary>"The targeted ally gets a boost to damage inflicted and resistance if they suffer damage": it was the Eniripsa, when it was hurt itself.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_bond_of_friendship_is_for_the_friend_that_is_hurt(bool friendIsHurt)
    {
        if (MapTests.Client is not { } folder)
            return;
        var (fight, me, friend, foe) = Going(breed: 7);
        new SpellRun(fight, Of(folder, BondOfFriendship)).Go(me, friend.Cell);
        Hit(fight, foe, friendIsHurt ? friend : me);
        Assert.Equal((0, 0), (me.Stat(FighterStat.DamageInflicted), me.Stat(FighterStat.ElementalResistance)));
        Assert.Equal(friendIsHurt, friend.Stat(FighterStat.DamageInflicted) > 0);
        Assert.Equal(friendIsHurt, friend.Stat(FighterStat.ElementalResistance) > 0);
    }

    /// <summary>"They mark the enemy; the next time they cast Exaltation, the marked enemy will take indirect damage".</summary>
    [Fact]
    public void Exaltation_hurts_the_enemy_that_the_earthquake_has_marked()
    {
        if (MapTests.Client is not { } folder)
            return;
        var (fight, me, _, foe) = Going(breed: 18);
        Assert.True(fight.Cast(me, Of(folder, Earthquake) with { MinRange = 0, MaxRange = 9 }, foe.Cell));
        (int mine, int its) = (me.Health, foe.Health);
        Assert.True(fight.Cast(me, Of(folder, Exaltation) with { MinRange = 0, MaxRange = 9 }, me.Cell));
        Assert.Equal(mine, me.Health);
        Assert.True(foe.Health < its);
    }

    /// <summary>"An attack allowing you to make an ally impossible to lock".</summary>
    [Fact]
    public void Liquid_assets_are_for_the_ally()
    {
        if (MapTests.Client is not { } folder)
            return;
        var (fight, me, friend, _) = Going(breed: 8);
        new SpellRun(fight, Of(folder, LiquidAssets)).Go(me, friend.Cell);
        Assert.NotNull(friend.InState(2409));
        int OfIt(Fighter who) => who.Lasting.Count(each => each.Effect is { ParentKind: "STATE", Parent: 2409 });
        Assert.Equal((0, 2), (OfIt(me), OfIt(friend)));
    }

    /// <summary>In the whole client the rows of states reach nobody else: hardly any has an area wider than a cell, where one of each five of the spells has.</summary>
    [Fact]
    public void The_rows_of_states_have_no_wide_areas()
    {
        if (MapTests.Client is not { } folder)
            return;
        ILookup<string, bool> wide = GameTable.Open(folder, TableId.StaticEffect).Rows(SpellEffect.Read).ToLookup(row => row.ParentKind, row => row.Area is not (AreaShape.Point or AreaShape.Nothing));
        Assert.InRange(wide["STATE"].Count(each => each) / (double)wide["STATE"].Count(), 0, 0.005);
        Assert.InRange(wide["SPELL"].Count(each => each) / (double)wide["SPELL"].Count(), 0.1, 0.3);
    }
}
