using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using static Jondo.Wakfu.Tests.SpellRunTests;
using static Jondo.Wakfu.Tests.TacticsTests;

namespace Jondo.Wakfu.Tests;

/// <summary>Walls and things with a body, which have health and are broken by blows, and what waits for something to be put down, broken or gone.</summary>
public sealed class BrokenThingsTests
{
    private const int Platform = 316, Vampyrmortis = 1236;

    private static (SpellBook Book, FightSpells Spells)? Tables()
    {
        if (MapTests.Client is not { } folder)
            return null;
        var book = new SpellBook(folder);
        return (book, new FightSpells(book, Monster.All(folder)));
    }

    private static FightSpell Blow(int amount) => Spell(Does(EffectKind.FireDamage, EffectTargets.InArea, amount));

    private static void Leave(Fight fight, FightSpells spells, Fighter who, int area, Cell cell) =>
        new SpellRun(fight, spells.With(Spell(Does(EffectAction.LeaveOnGround, EffectTargets.InArea, area)))).Go(who, cell);

    private static void Put(Fight fight, FightSpells spells, Fighter by, Fighter on, int state) =>
        new SpellRun(fight, spells.With(Spell(Does(EffectAction.PutState, EffectTargets.InArea, state, 1, -1)))).Go(by, on.Cell);

    /// <summary>Whoever Vampyro shuts up on his platform cannot act nor be hurt, and loses a fifth of its health each turn, until somebody breaks it.</summary>
    [Fact]
    public void Breaking_the_platform_of_Vampyro_lets_go_whoever_is_on_it()
    {
        if (Tables() is not var (_, spells))
            return;
        var (fight, me, ally, boss) = Party();
        Leave(fight, spells, boss, Platform, new Cell(1, 1, 0));
        Put(fight, spells, boss, ally, Vampyrmortis);
        Zone platform = Assert.Single(fight.Zones);
        Assert.Equal(2000, platform.Body.Health);
        new SpellRun(fight, Blow(500)).Go(me, platform.Cell);
        Assert.InRange(platform.Body.Health, 1, 1999);
        Assert.NotNull(ally.InState(Vampyrmortis));
        new SpellRun(fight, Blow(5000)).Go(me, platform.Cell);
        Assert.Empty(fight.Zones);
        Assert.Null(ally.InState(Vampyrmortis));
    }

    /// <summary>Vampyrmortis looks for the lowered platform of his room: whoever is taken goes up on it, and it can be broken.</summary>
    [Theory]
    [InlineData(330, 1836, 2821)]
    [InlineData(1452, 5796, 2821)]
    public void Vampyro_takes_somebody_to_the_platform_of_his_room(long world, int vampyro, int vampyrmortis)
    {
        if (MapTests.Client is not { } folder || Tables() is not var (_, spells))
            return;
        var laid = new Dungeons(folder, new WorldMaps(folder), Monster.All(folder), new WakfuSettings().ContentFolder).AreasOf(world)[^1].Laid;
        Assert.NotNull(laid);
        var (_, me, ally, boss) = Party();
        var fight = new Fight(1, new Arena(new Place(1, laid.Value.X, laid.Value.Y, 0), null), [me.Who with { Place = new Place(1, laid.Value.X, laid.Value.Y, 0) }],
            [boss.Who with { Breed = vampyro, Kind = ActorKind.Monster, Place = new Place(1, laid.Value.X, laid.Value.Y, 0) }], new HandClock(), _ => Task.CompletedTask)
            { Laid = (spells.Ground(laid.Value.Area)!, laid.Value.X, laid.Value.Y) };
        fight.LayWhatWasThere();
        Zone slab = Assert.Single(fight.Zones);
        var (taken, he) = (fight.Fighters[0], fight.Fighters[1]);
        (taken.Cell, he.Cell) = (new Cell(slab.Cell.X + 3, slab.Cell.Y, 0), new Cell(slab.Cell.X + 3, slab.Cell.Y + 2, 0));
        new SpellRun(fight, spells.Of([vampyrmortis], 95)[0]).Go(he, taken.Cell);
        Assert.NotNull(taken.InState(Vampyrmortis));
        Assert.Equal((slab.Cell.X, slab.Cell.Y), (taken.Cell.X, taken.Cell.Y));
        Zone platform = fight.Zones.Single(zone => zone.Row.Id == Platform);
        Assert.Equal(slab.Cell, platform.Cell);
        new SpellRun(fight, Blow(5000)).Go(he, platform.Cell);
        Assert.Null(taken.InState(Vampyrmortis));
    }

    /// <summary>"Destroy to force the Bwork to drink": it goes over the nine cells of the cask, and not around who breaks it.</summary>
    [Fact]
    public void A_broken_cask_makes_those_beside_it_drink()
    {
        const int cask = 630, dizzy = 2365, drinker = 2803;
        if (Tables() is not var (_, spells))
            return;
        var (fight, me, _, enemy) = Party();
        enemy.Who = enemy.Who with { Breed = drinker };
        Leave(fight, spells, enemy, cask, new Cell(enemy.Cell.X, enemy.Cell.Y + 1, 0));
        new SpellRun(fight, Blow(5000)).Go(me, fight.Zones.Single().Cell);
        Assert.Empty(fight.Zones);
        Assert.NotNull(enemy.InState(dizzy));
        Assert.Null(me.InState(dizzy));
    }

    /// <summary>What an effect does to those who stand on the ground does nothing to a thing that one can walk over and see through.</summary>
    [Theory]
    [InlineData(614, 0, true)]
    [InlineData(614, (long)EffectTargets.OnTheGround, false)]
    [InlineData(1420, (long)EffectTargets.OnTheGround, true)]
    public void Some_blows_are_only_for_what_stands_on_the_ground(int area, long mark, bool hurt)
    {
        if (Tables() is not var (_, spells))
            return;
        var (fight, me, _, _) = Party();
        Leave(fight, spells, me, area, new Cell(1, 1, 0));
        Fighter thing = fight.Zones.Single().Body;
        int before = thing.Health;
        new SpellRun(fight, Spell(Does(EffectKind.FireDamage, EffectTargets.InArea | (EffectTargets)mark, 5))).Go(me, new Cell(1, 1, 0));
        Assert.Equal(hurt, thing.Health < before);
    }

    /// <summary>A thing whose row gives it no health is not hurt by anything.</summary>
    [Fact]
    public void What_has_no_health_cannot_be_broken()
    {
        const int cheese = 770;
        if (Tables() is not var (_, spells))
            return;
        var (fight, me, _, _) = Party();
        Leave(fight, spells, me, cheese, new Cell(1, 1, 0));
        new SpellRun(fight, Blow(50000)).Go(me, new Cell(1, 1, 0));
        Assert.Single(fight.Zones);
    }

    /// <summary>Moogrr is more comfortable the more dung there is: twenty of resistance for each heap, up to five of them.</summary>
    [Fact]
    public void Each_dungheap_makes_Moogrr_harder_and_it_is_lost_with_the_heap()
    {
        const int smoke = 5604, resistance = 5603, heap = 1340;
        if (Tables() is not var (_, spells))
            return;
        var (fight, _, _, boss) = Party();
        Put(fight, spells, boss, boss, smoke);
        Leave(fight, spells, boss, heap, new Cell(1, 1, 0));
        Assert.Equal(1, boss.InState(resistance)?.Level);
        Leave(fight, spells, boss, heap, new Cell(1, 2, 0));
        Assert.Equal(2, boss.InState(resistance)?.Level);
        fight.Clear(fight.Zones.First());
        Assert.Equal(1, boss.InState(resistance)?.Level);
        fight.Clear(fight.Zones.Single());
        Assert.Null(boss.InState(resistance));
    }

    /// <summary>Robowl goes on to his second part when none of his glyphs is left, and those go as they are stepped on.</summary>
    [Fact]
    public void The_second_part_of_Robowl_begins_when_the_last_of_his_glyphs_goes()
    {
        const int row = 148476, glyph = 879, second = 3403;
        if (Tables() is not var (book, spells))
            return;
        var (fight, _, _, boss) = Party();
        new SpellRun(fight, spells.With(Spell(book.Effect(row)!))).Go(boss, boss.Cell);
        Leave(fight, spells, boss, glyph, new Cell(1, 1, 0));
        Leave(fight, spells, boss, glyph, new Cell(1, 2, 0));
        fight.Clear(fight.Zones.First());
        Assert.Null(boss.InState(second));
        fight.Clear(fight.Zones.Single());
        Assert.NotNull(boss.InState(second));
    }

    /// <summary>"When a creature comes back from the dead, a ripple of energy runs through the whole army."</summary>
    [Fact]
    public void Those_who_wait_for_somebody_to_come_back_from_the_dead_hear_of_it()
    {
        var (fight, me, ally, _) = Party();
        SpellEffect waits = Does(EffectAction.Group, EffectTargets.InArea) with
        {
            Id = 50, Turns = new PerLevel(-1, 0), Listens = TriggerListener.Anybody, CastsWhenSetOff = TriggerRole.Holder, HitsWhenSetOff = TriggerRole.Holder,
            Times = new PerLevel(-1, 0), Triggers = [[], [], [], [], [], [FightEvent.ComesBack], []],
        };
        new SpellRun(fight, Spell(waits) with { Inside = each => each.Id == 50 ? [Does(EffectAction.AnyGain, EffectTargets.InArea, 30, 0, (int)FighterStat.Lock) with { Id = 51, Turns = new PerLevel(-1, 0) }] : [] }).Go(me, me.Cell);
        int before = me.Stat(FighterStat.Lock);
        ally.Who = ally.Who with { Kind = ActorKind.Player };
        fight.Kill(me, ally, Does(EffectAction.KnockOut, EffectTargets.InArea));
        Assert.Equal(before, me.Stat(FighterStat.Lock));
        new SpellRun(fight, Spell(Does(EffectAction.Raise, EffectTargets.InArea, 50))).Go(me, ally.Cell);
        Assert.True(ally.Alive);
        Assert.Equal(before + 30, me.Stat(FighterStat.Lock));
    }
}
