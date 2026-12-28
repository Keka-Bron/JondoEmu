using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using static Jondo.Wakfu.Tests.SpellRunTests;

namespace Jondo.Wakfu.Tests;

/// <summary>What players have told of the spells of v1.1.0, each with the client's own rows.</summary>
public sealed class SpellReportTests
{
    private const int Sram = 4, Huppermage = 19, TeleportationTrap = 5184, Punishment = 4589;
    private static readonly Place Here = new(1, 0, 0, 0);

    private static readonly Lazy<(SpellBook Book, FightSpells Spells, IReadOnlyDictionary<int, Breed> Breeds)?> Client = new(() =>
        MapTests.Client is not { } folder ? null : (new SpellBook(folder), new FightSpells(new SpellBook(folder), Monster.All(folder)), Breed.All(folder)));

    private static FightSpell Known(int id, int level = 200) => Client.Value!.Value.Spells.Of(Client.Value!.Value.Book.Spell(id)!, level) with
    {
        MinRange = 0, MaxRange = 40, InLineOnly = false, NeedsSight = false, PerTurn = 0, PerTarget = 0, Cooldown = 0,
    };

    private readonly List<IToClient> _told = [];

    /// <summary>Somebody of a breed at (0, 0), a friend and two foes, all of them hard to kill.</summary>
    private (Fight Fight, Fighter Me, Fighter Friend, Fighter One, Fighter Other) Playing(int breed, params FightSpell[] deck)
    {
        Challenger Who(long id, bool player) => new(id, player ? ActorKind.Player : ActorKind.Monster, player ? breed : 17, 200, Here)
            { Health = 100_000, ActionPoints = 12, MovementPoints = 6, WakfuPoints = 12, Spells = player ? deck : [] };
        var fight = new Fight(1, new Arena(Here, null), [Who(1, true), Who(2, true)], [Who(-1, false), Who(-2, false)], new HandClock(), _ => Task.CompletedTask) { Lots = new Random(1), Overheard = _told.Add };
        Fighter Named(long id) => fight.Fighters.Single(each => each.Id == id);
        (Fighter me, Fighter friend, Fighter one, Fighter other) = (Named(1), Named(2), Named(-1), Named(-2));
        (me.Cell, friend.Cell, one.Cell, other.Cell) = (new Cell(0, 0, 0), new Cell(-9, 9, 0), new Cell(9, 9, 0), new Cell(9, -9, 0));
        foreach (var (state, level) in Client.Value!.Value.Breeds[breed].States)
            new SpellRun(fight, Client.Value!.Value.Spells.Being(state, level)).Stand(me);
        fight.Raise(FightEvent.TurnStart, me);
        return (fight, me, friend, one, other);
    }

    private static void Goes(Fight fight, Fighter who, Cell cell) =>
        fight.Teleport(who, who, cell, Does(EffectAction.TeleportTarget, EffectTargets.InArea, 1));

    /// <summary>"Teleports target onto the other Teleportation Trap (6 cells max)", once, and the Sram gets a point back.</summary>
    [Theory]
    [InlineData(2, true)]
    [InlineData(6, true)]
    [InlineData(7, false)]
    public void Who_comes_to_a_teleportation_trap_goes_to_the_other_one(int apart, bool goes)
    {
        if (Client.Value is null)
            return;
        FightSpell trap = Known(TeleportationTrap);
        var (fight, me, _, foe, _) = Playing(Sram, trap);
        Cell first = new(3, 0, 0), second = new(3, apart, 0);
        Assert.True(fight.Cast(me, trap, first));
        Assert.True(fight.Cast(me, trap, second));
        Assert.Equal(2, fight.Zones.Count);
        int points = me.ActionPoints;
        Goes(fight, foe, first);
        Assert.Equal(goes ? second : first, foe.Cell);
        Assert.True(me.ActionPoints > points);
    }

    /// <summary>It is a cross around the Sram: whoever stands beside it is hit once, and the Sram is not.</summary>
    [Fact]
    public void The_punishment_of_a_Sram_does_not_hurt_it()
    {
        if (Client.Value is null)
            return;
        FightSpell punishment = Known(Punishment);
        var (fight, me, friend, one, other) = Playing(Sram, punishment);
        (one.Cell, other.Cell, friend.Cell) = (new Cell(1, 0, 0), new Cell(-1, 0, 0), new Cell(5, 5, 0));
        foreach (Fighter foe in new[] { one, other })
            foe.Direction = Fight.Towards(foe.Cell, me.Cell);
        (int mine, int its) = (me.Health, one.Health);
        Assert.True(fight.Cast(me, punishment, me.Cell));
        Assert.Equal(mine, me.Health);
        int alone = its - one.Health;
        Assert.True(alone > 0);
        Assert.Equal(alone, its - other.Health);
    }

    /// <summary>
    /// The shield of the Staff and the bonus it becomes do nothing until something happens, and the client only shows the states of
    /// which it has something active: the player saw neither. One effect of each is told, and taken away with it.
    /// </summary>
    [Theory]
    [InlineData(200)]
    [InlineData(60)]                                        // as in a build of a lower level
    public void Whoever_bears_the_staff_of_a_Feca_is_seen_to_bear_it(int level)
    {
        if (Client.Value is null)
            return;
        const int feca = 1, staff = 6981, shield = 298757, bonus = 298759, shieldState = 6337, bonusState = 6338;
        FightSpell spell = Known(staff, level);
        var (fight, me, friend, one, _) = Playing(feca, spell);
        (friend.Cell, one.Cell) = (new Cell(2, 0, 0), new Cell(3, 0, 0));
        long[] Seen() => [.. _told.OfType<EffectApplication>().Where(each => each.Effect.TargetId == friend.Id).Select(each => each.Effect.EffectUid)];
        long[] Gone() => [.. _told.OfType<EffectRemoval>().Where(each => each.Effect.TargetId == friend.Id).Select(each => each.Effect.EffectUid)];
        _told.Clear();
        Assert.True(fight.Cast(me, spell, friend.Cell));
        Assert.NotNull(friend.InState(shieldState));
        Assert.Contains(shield, Seen());

        _told.Clear();
        fight.Age(friend, starting: true);
        fight.Raise(FightEvent.TurnStart, friend);
        Assert.Equal((null, 40), (friend.InState(shieldState), friend.InState(bonusState)?.Level));
        Assert.Contains(shield, Gone());
        Assert.Contains(bonus, Seen());

        _told.Clear();
        fight.Raise(FightEvent.TurnEnd, friend);         // with somebody beside it, it stays
        Assert.NotNull(friend.InState(bonusState));
        one.Cell = new Cell(9, 9, 0);
        fight.Raise(FightEvent.TurnEnd, friend);
        Assert.Null(friend.InState(bonusState));
        Assert.Contains(bonus, Gone());
    }

    /// <summary>A beam that goes over a line: the rows of a hit say the line twice, those of a critical one do not, and each foe is hit once with both.</summary>
    [Fact]
    public void A_moonbeam_hits_each_of_a_line_once()
    {
        if (Client.Value is null)
            return;
        const int moonbeam = 5597;
        int Hurt(bool both)
        {
            FightSpell beam = Known(moonbeam);
            var (fight, me, _, one, other) = Playing(Huppermage, beam);
            one.Cell = new Cell(1, 0, 0);
            if (both)
                other.Cell = new Cell(2, 0, 0);
            foreach (Fighter foe in new[] { one, other })
                foe.Direction = Fight.Towards(foe.Cell, me.Cell);
            (int mine, int its) = (me.Health, one.Health);
            new SpellRun(fight, beam).Go(me, one.Cell);
            Assert.Equal(mine, me.Health);
            Assert.Equal(both, other.Health < its);
            if (both)
                Assert.Equal(its - one.Health, its - other.Health);
            return its - one.Health;
        }

        Assert.True(Hurt(false) > 0);
        Assert.Equal(Hurt(false), Hurt(true));
    }

    /// <summary>Without a rune its blows are only for who is in play, a mark that was taken for something no fighter is.</summary>
    [Fact]
    public void The_light_sword_hurts_without_runes()
    {
        if (Client.Value is null)
            return;
        FightSpell sword = Known(5595);
        var (fight, me, _, foe, _) = Playing(Huppermage, sword);
        foreach (int rune in new[] { 4064, 4065, 4066, 4067 })
            Assert.Null(me.InState(rune));
        foe.Cell = new Cell(1, 0, 0);
        int before = foe.Health;
        new SpellRun(fight, sword).Go(me, foe.Cell);
        Assert.True(foe.Health < before);
    }
}
