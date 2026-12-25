using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Dofus2;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>Carrying and throwing (Pandawa), masks (Zobal), and the buffs that answer to what happens in a fight.</summary>
public sealed class Dofus2CarryAndReactionTests
{
    private const int Karcham = 693, Chamrak = 696, Vertigo = 694, MagicArrow = 161, Reflect = 4, Roulette = 103, Sharing = 16;
    private const int Remission = 2809, Elusion = 444, Loaded = 200, Mask = 2872, OtherMask = 2879, Mummy = 99, Drunk = 686, Diagonal = 108;

    private static Dofus2Fighter Fighter(int id, int team, int cell) => new()
    {
        Id = id, Team = team, Look = new EntityLook(), Level = 100, Cell = cell, Life = 5000, MaxLife = 5000,
        Ap = 12, MaxAp = 12, Mp = 6, MaxMp = 6,
    };

    private static long _map;
    private static int _middle;

    private static bool Ready()
    {
        if (Dofus2Maps.FindClient() is not { } client) return false;
        Dofus2Maps.Open(client);
        Dofus2Spells.Open(client);
        Dofus2Monsters.Open(client);
        foreach (long map in new[] { Dofus2Maps.Start.MapId }.Concat(Enumerable.Range(0, 2000).Select(i => 80216064L + i)).Where(Dofus2Maps.Exists))
            for (int cell = 0; cell < 560; cell++)
            {
                var (x, y) = Dofus2Maps.Point(cell);
                bool free = Enumerable.Range(-1, 9).All(dx => Enumerable.Range(-1, 5).All(dy =>
                    Dofus2Maps.CellAt(x + dx, y + dy) is >= 0 and < 560 and var c && Dofus2Maps.IsWalkableInFight(map, c)));
                if (!free) continue;
                (_map, _middle) = (map, cell);
                return true;
            }
        Assert.Fail("no clear square on any map looked at");
        return false;
    }

    private static int Cell(int dx, int dy)
    {
        var (x, y) = Dofus2Maps.Point(_middle);
        return Dofus2Maps.CellAt(x + dx, y + dy);
    }

    private static Dofus2SpellLevel Sure(int spell, int level = 6) => Dofus2Spells.Level(spell, level)! with { CriticalFailure = 0 };

    private static Task Cast(Dofus2Fight fight, Dofus2Fighter by, int spell, int cell, int level = 6) =>
        fight.CastAsync(by, Sure(spell, level), cell);

    private static bool Has(Dofus2Fighter fighter, int state) => fighter.Buffs.Any(b => b.State == state);

    [Fact]
    public async Task ACarriedFighterGoesWithItsCarrierUntilItIsThrown()
    {
        if (!Ready()) return;
        var pandawa = Fighter(1, 0, Cell(0, 0));
        var foe = Fighter(2, 1, Cell(1, 0));
        var fight = Dofus2Fight.Of(_map, pandawa, foe);
        pandawa.StartTurn();
        Assert.False(fight.CanCast(pandawa, Sure(Chamrak), Cell(4, 0)));
        await Cast(fight, pandawa, Karcham, foe.Cell);
        Assert.Same(foe, pandawa.Carrying);
        Assert.True(Has(pandawa, 3));
        Assert.True(Has(foe, 8));
        Assert.Equal(pandawa.Cell, foe.Cell);
        pandawa.Cell = Cell(0, 1);
        Assert.Equal(Cell(0, 1), foe.Cell);
        Assert.True(fight.CanCast(pandawa, Sure(Chamrak), Cell(3, 1)));

        await Cast(fight, pandawa, Chamrak, Cell(3, 1));
        Assert.Null(pandawa.Carrying);
        Assert.Null(foe.CarriedBy);
        Assert.Equal(Cell(3, 1), foe.Cell);
        Assert.Equal(Cell(0, 1), pandawa.Cell);
        Assert.False(Has(pandawa, 3));
        Assert.False(Has(foe, 8));
        Assert.DoesNotContain(foe.Buffs, b => b.SpellId == Karcham);
    }

    [Fact]
    public async Task ACarriedFighterWalksOffAndADeadCarrierLetsItGo()
    {
        if (!Ready()) return;
        var pandawa = Fighter(1, 0, Cell(0, 0));
        var friend = Fighter(2, 0, Cell(1, 0));
        var foe = Fighter(3, 1, Cell(6, 3));
        var fight = Dofus2Fight.Of(_map, pandawa, friend, foe);
        await Cast(fight, pandawa, Karcham, friend.Cell);
        await fight.SendMoveAsync(friend, [(uint)Cell(0, 0), (uint)Cell(2, 0)], Cell(2, 0), 2);
        Assert.Null(pandawa.Carrying);
        Assert.Equal(Cell(2, 0), friend.Cell);
        Assert.False(Has(friend, 8));

        friend.Cell = Cell(1, 0);
        await Cast(fight, pandawa, Karcham, friend.Cell);
        Assert.Same(friend, pandawa.Carrying);
        pandawa.Life = 1;
        await Cast(fight, foe, MagicArrow, pandawa.Cell);
        Assert.False(pandawa.Alive);
        Assert.True(friend.Alive);
        Assert.Null(friend.CarriedBy);
        Assert.NotEqual(Cell(0, 0), friend.Cell);
        Assert.False(Has(friend, 8));
    }

    /// <summary>The client counts a diagonal in steps: a spell of range 1 that way takes the corner, not the next cell.</summary>
    [Fact]
    public void ADiagonalSpellReachesTheCornerAndNotTheNextCell()
    {
        if (!Ready()) return;
        var spell = Sure(Diagonal);
        Assert.Equal((true, false, 1), (spell.InDiagonal, spell.InLine, spell.Range));
        var cat = Fighter(1, 0, Cell(0, 0));
        var corner = Fighter(2, 1, Cell(1, 1));
        var next = Fighter(3, 1, Cell(1, 0));
        var fight = Dofus2Fight.Of(_map, cat, corner, next);
        cat.StartTurn();
        Assert.Null(fight.WhyNot(cat, spell, corner.Cell));
        Assert.False(fight.CanCast(cat, spell, next.Cell));
    }

    [Fact]
    public async Task VertigoCostsTheCarriedLifeForItsSteps()
    {
        if (!Ready()) return;
        var pandawa = Fighter(1, 0, Cell(0, 0));
        var foe = Fighter(2, 1, Cell(1, 0));
        var fight = Dofus2Fight.Of(_map, pandawa, foe);
        await Cast(fight, pandawa, Karcham, foe.Cell);
        await Cast(fight, pandawa, Vertigo, pandawa.Cell);
        Assert.Equal(5000, pandawa.Life);
        int before = foe.Life;
        await fight.SendMoveAsync(foe, [(uint)Cell(0, 0), (uint)Cell(3, 0)], Cell(3, 0), 3);
        Assert.True(foe.Life < before, "the steps cost nothing");
    }

    [Fact]
    public async Task AReflectedSpellHurtsWhoeverCastIt()
    {
        if (!Ready()) return;
        var feca = Fighter(1, 0, Cell(0, 0));
        var foe = Fighter(2, 1, Cell(4, 0));
        var fight = Dofus2Fight.Of(_map, feca, foe);
        await Cast(fight, feca, Reflect, feca.Cell);
        Assert.Contains(feca.Buffs, b => b.EffectId == 106);
        await Cast(fight, foe, MagicArrow, feca.Cell, 5);
        Assert.Equal(5000, feca.Life);
        Assert.True(foe.Life < 5000);
    }

    [Fact]
    public async Task ASharedBlowFallsOnEveryoneBound()
    {
        if (!Ready()) return;
        var sacrier = Fighter(1, 0, Cell(0, 0));
        var friend = Fighter(2, 0, Cell(1, 0));
        var foe = Fighter(3, 1, Cell(5, 0));
        var fight = Dofus2Fight.Of(_map, sacrier, friend, foe);
        await Cast(fight, sacrier, Sharing, sacrier.Cell);
        await Cast(fight, foe, MagicArrow, friend.Cell);
        Assert.True(friend.Life < 5000);
        Assert.Equal(friend.Life, sacrier.Life);
    }

    [Fact]
    public async Task ABetEitherDoublesTheBlowOrHealsIt()
    {
        if (!Ready()) return;
        var ecaflip = Fighter(1, 0, Cell(0, 0));
        var foe = Fighter(2, 1, Cell(4, 0));
        var fight = Dofus2Fight.Of(_map, ecaflip, foe);
        await Cast(fight, ecaflip, Roulette, ecaflip.Cell);
        Assert.Contains(ecaflip.Buffs, b => b.EffectId == 79);
        bool healed = false, hurt = false;
        for (int i = 0; i < 60 && !(healed && hurt); i++)
        {
            ecaflip.Life = 3000;
            await Cast(fight, foe, MagicArrow, ecaflip.Cell);
            healed |= ecaflip.Life > 3000;
            hurt |= ecaflip.Life < 3000;
        }
        Assert.True(healed && hurt);
    }

    [Fact]
    public async Task ABlowFromTheNextCellPushesTheAttackerAway()
    {
        if (!Ready()) return;
        var masked = Fighter(1, 0, Cell(0, 0));
        var foe = Fighter(2, 1, Cell(1, 0));
        var fight = Dofus2Fight.Of(_map, masked, foe);
        await Cast(fight, masked, Remission, masked.Cell);
        Assert.Contains(masked.Buffs, b => b.EffectId == 792);
        // The spell also takes 20 off every blow, enough to stop a weak arrow whole, and a blow that hurts nobody pushes nobody.
        masked.Buffs.RemoveAll(b => b.EffectId == 265);
        await Cast(fight, foe, MagicArrow, masked.Cell);
        Assert.Equal(Cell(7, 0), foe.Cell);
    }

    [Fact]
    public async Task ACloseBlowIsSidesteppedAndAFarOneIsNot()
    {
        if (!Ready()) return;
        var dodger = Fighter(1, 0, Cell(5, 0));
        var foe = Fighter(2, 1, Cell(4, 0));
        var fight = Dofus2Fight.Of(_map, dodger, foe);
        await Cast(fight, dodger, Elusion, dodger.Cell);
        Assert.Contains(dodger.Buffs, b => b.EffectId == 9);
        int life = dodger.Life;
        await Cast(fight, foe, MagicArrow, dodger.Cell);
        Assert.Equal(life, dodger.Life);
        Assert.Equal(Cell(6, 0), dodger.Cell);
        await Cast(fight, foe, MagicArrow, dodger.Cell);
        Assert.True(dodger.Life < life);
        Assert.Equal(Cell(6, 0), dodger.Cell);
    }

    [Fact]
    public async Task ASidestepOrAReturnThatStillWaitsForItsTriggerDoesNothing()
    {
        if (!Ready()) return;
        var target = Fighter(1, 0, Cell(5, 0));
        var foe = Fighter(2, 1, Cell(4, 0));
        var fight = Dofus2Fight.Of(_map, target, foe);
        Dofus2Buff Waiting(uint uid, Dofus2EffectRow row, Dofus2Trigger on) => new()
            { Uid = uid, EffectId = row.EffectId, SpellId = 1, Source = target, AliveSource = target.Id, Turns = 5, Row = row, On = on };
        target.Buffs.Add(Waiting(9001, new Dofus2EffectRow(9, 100, 1, 0, 5, 0, 'P', 0, 0, 0), Dofus2Trigger.Melee));
        target.Buffs.Add(Waiting(9002, new Dofus2EffectRow(106, 0, 6, 100, 5, 0, 'P', 0, 0, 0), Dofus2Trigger.ApTaken));
        await Cast(fight, foe, MagicArrow, target.Cell);
        Assert.True(target.Life < 5000);
        Assert.Equal(5000, foe.Life);
        Assert.Equal(Cell(5, 0), target.Cell);
    }

    [Fact]
    public void AnInvisibleFighterStillShowsFaintlyToItsOwnSide()
    {
        var hidden = Fighter(1, 0, 300);
        var fight = Dofus2Fight.Of(_map, hidden, Fighter(2, 1, 302));
        NetworkMessage[] sent = [new GameActionFightInvisibilityMessage { ActionId = 150, SourceId = 1, TargetId = 1, State = 1 }];
        int StateFor(int? team) => Assert.IsType<GameActionFightInvisibilityMessage>(Assert.Single(fight.ToSide(team, sent))).State;
        Assert.Equal(2, StateFor(0));
        Assert.Equal(1, StateFor(1));
        Assert.Equal(1, StateFor(null));
    }

    [Fact]
    public void ANeedleGoesOffNextToAFoe()
    {
        if (!Ready()) return;
        const int burst = 315;
        var xelor = Fighter(1, 0, Cell(0, 0));
        var needle = new Dofus2Fighter { Id = -1, Team = 0, Cell = Cell(3, 0), Level = 1, Look = new EntityLook(), Life = 60, MaxLife = 60, Summoner = xelor };
        var foe = Fighter(2, 1, Cell(4, 0));
        double Worth(Dofus2Fighter by) => Sure(burst, 1).Effects.Select(Dofus2Effects.Row)
            .Sum(r => Dofus2Fight.WorthOn(by, r.EffectId == 141 ? by : foe, Sure(burst, 1), r));
        Assert.True(Worth(needle) > 0);
        Assert.True(Worth(xelor) < 0);
    }

    [Fact]
    public async Task ActionPointsSpentCostLife()
    {
        if (!Ready()) return;
        var caster = Fighter(1, 0, Cell(0, 0));
        var foe = Fighter(2, 1, Cell(4, 0));
        var fight = Dofus2Fight.Of(_map, caster, foe);
        await Cast(fight, caster, Loaded, foe.Cell);
        Assert.Contains(foe.Buffs, b => b.EffectId == 131);
        int before = foe.Life;
        await Cast(fight, foe, MagicArrow, Cell(4, 2));
        Assert.True(foe.Life < before);
    }

    [Fact]
    public async Task OneMaskTakesThePlaceOfTheOtherAndHoldsItBackATurn()
    {
        if (!Ready()) return;
        var masked = Fighter(1, 0, Cell(0, 0));
        var fight = Dofus2Fight.Of(_map, masked, Fighter(2, 1, Cell(6, 3)));
        masked.StartTurn();
        await Cast(fight, masked, OtherMask, masked.Cell);
        Assert.True(Has(masked, 100));
        Assert.Contains(masked.Buffs, b => b.EffectId == 752);
        Assert.False(fight.CanCast(masked, Sure(Mask), masked.Cell));
        masked.Ap = 12;
        masked.StartTurn();
        Assert.True(fight.CanCast(masked, Sure(Mask), masked.Cell));
        await Cast(fight, masked, Mask, masked.Cell);
        Assert.False(Has(masked, 100));
        Assert.True(Has(masked, 98));
        Assert.DoesNotContain(masked.Buffs, b => b.SpellId == OtherMask);
    }

    [Fact]
    public async Task AChangedLookIsSeenWhileItLasts()
    {
        if (!Ready()) return;
        var drinker = Fighter(1, 0, Cell(0, 0));
        var fight = Dofus2Fight.Of(_map, drinker, Fighter(2, 1, Cell(6, 3)));
        drinker.StartTurn();
        await Cast(fight, drinker, Drunk, drinker.Cell);
        Assert.Equal(44u, drinker.CurrentLook.BonesId);
        Assert.True(Has(drinker, 1));
        drinker.Ap = 12;
        Assert.False(fight.CanCast(drinker, Sure(Drunk), drinker.Cell));

        var sram = Fighter(3, 0, Cell(0, 2));
        fight = Dofus2Fight.Of(_map, sram, Fighter(4, 1, Cell(6, 3)));
        await Cast(fight, sram, Mummy, sram.Cell);
        Assert.Equal(113u, sram.CurrentLook.BonesId);
        Assert.True(Has(sram, 7));
        // Two turns later its own look is told, inside a sequence: the client listens to it nowhere else.
        Assert.Empty(fight.CountDown(sram));
        var over = fight.CountDown(sram);
        Assert.Equal(sram.Look.BonesId, sram.CurrentLook.BonesId);
        Assert.IsType<SequenceStartMessage>(over[0]);
        Assert.IsType<GameActionFightChangeLookMessage>(over[1]);
        Assert.IsType<SequenceEndMessage>(over[^1]);
    }
}
