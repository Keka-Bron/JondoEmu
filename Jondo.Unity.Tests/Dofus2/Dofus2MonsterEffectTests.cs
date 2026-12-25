using System.Linq;
using System.Threading.Tasks;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Dofus2;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>What only monsters' spells do: raising the dead, invulnerability, blows counted on life, immunity to a spell;
/// and the class spells whose text says who a row is for when the row does not.</summary>
public sealed class Dofus2MonsterEffectTests
{
    private const int FixedBlow = 1130, FixedHeal = 1103, HalfOfWhatIsLeft = 2986, StealsMp = 1164, Shields = 2039;
    /// <summary>The blow that leaves the state the half-life one asks for.</summary>
    private const int OpensToTheHalf = 2987;
    private const int Raises = 1625, Immunises = 2988, ImmuneTo = 30, Kicks = 2006, Trance = 2897;

    private static Dofus2Fighter Fighter(int id, int team, int cell) => new()
    {
        Id = id, Team = team, Look = new EntityLook(), Level = 100, Cell = cell, Life = 5000, MaxLife = 5000,
        Ap = 12, MaxAp = 12, Mp = 6, MaxMp = 6,
    };

    private static Dofus2Fighter Monster(int id, int team, int cell)
    {
        var kind = Dofus2Monsters.Kind(31)!;
        return new Dofus2Fighter
        {
            Id = id, Team = team, Kind = kind, Grade = 1, Look = kind.Look, Level = 100, Cell = cell, Life = 5000, MaxLife = 5000,
            Ap = 12, MaxAp = 12, Mp = 6, MaxMp = 6,
        };
    }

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
                if (!Enumerable.Range(-1, 7).All(dx => Enumerable.Range(-1, 4).All(dy =>
                        Dofus2Maps.CellAt(x + dx, y + dy) is >= 0 and < 560 and var c && Dofus2Maps.IsWalkableInFight(map, c)))) continue;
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

    private static Task Cast(Dofus2Fight fight, Dofus2Fighter by, int spell, int cell, int level = 1) =>
        fight.CastAsync(by, Dofus2Spells.Level(spell, level)! with { CriticalFailure = 0, CriticalHit = 0 }, cell);

    private static (Dofus2Fight Fight, Dofus2Fighter One, Dofus2Fighter Other) Two()
    {
        var (one, other) = (Fighter(1, 0, Cell(0, 0)), Fighter(2, 1, Cell(1, 0)));
        var fight = Dofus2Fight.Of(_map, one, other);
        one.StartTurn();
        return (fight, one, other);
    }

    [Fact]
    public async Task FixedBlowsAndHealsAreWhatTheySay()
    {
        if (!Ready()) return;
        var (fight, one, _) = Two();
        await Cast(fight, one, FixedBlow, one.Cell);
        Assert.Equal(4500, one.Life);
        await Cast(fight, one, FixedHeal, one.Cell);
        // 200 healed, and 500 of vitality on top.
        Assert.Equal((5200, 5500), (one.Life, one.MaxLife));
    }

    [Fact]
    public async Task ABlowCountsOnTheLifeOfWhoIsHit()
    {
        if (!Ready()) return;
        var (fight, one, other) = Two();
        await Cast(fight, one, OpensToTheHalf, other.Cell);
        await Cast(fight, one, HalfOfWhatIsLeft, other.Cell);
        Assert.InRange(other.Life, 2400, 2500);
    }

    [Fact]
    public async Task NothingTakesLifeFromTheInvulnerable()
    {
        if (!Ready()) return;
        var (fight, one, other) = Two();
        await Cast(fight, one, Shields, other.Cell);
        await Cast(fight, one, OpensToTheHalf, other.Cell);
        await Cast(fight, one, HalfOfWhatIsLeft, other.Cell);
        Assert.Equal(5000, other.Life);
    }

    [Fact]
    public async Task StolenMovementCannotBeDodged()
    {
        if (!Ready()) return;
        var (fight, one, other) = Two();
        var spell = Dofus2Spells.Level(StealsMp, 1)!;
        await fight.CastAsync(one, spell with
        {
            CriticalFailure = 0, CriticalHit = 0, Effects = [.. spell.Effects.Where(e => Dofus2Effects.Row(e).EffectId == 441)],
        }, other.Cell);
        Assert.Equal(4, other.Mp);
        Assert.Equal(8, one.Mp);
    }

    [Fact]
    public async Task TheLastDeadAllyComesBack()
    {
        if (!Ready()) return;
        var (one, ally, other) = (Fighter(1, 0, Cell(0, 0)), Monster(-3, 0, Cell(0, 2)), Fighter(2, 1, Cell(4, 0)));
        var fight = Dofus2Fight.Of(_map, one, ally, other);
        one.StartTurn();
        ally.Life = 100;
        await Cast(fight, ally, FixedBlow, ally.Cell);
        Assert.False(ally.Alive);
        await Cast(fight, one, Raises, Cell(2, 0));
        Assert.True(ally.Alive);
        Assert.Equal((5000, Cell(2, 0)), (ally.Life, ally.Cell));
    }

    [Fact]
    public async Task NobodyWhoLeftComesBackAndNoShieldDoes()
    {
        if (!Ready()) return;
        var (one, ally, gone, other) = (Fighter(1, 0, Cell(0, 0)), Monster(-3, 0, Cell(0, 2)), Monster(-4, 0, Cell(2, 2)), Fighter(2, 1, Cell(4, 0)));
        var fight = Dofus2Fight.Of(_map, one, ally, gone, other);
        one.StartTurn();
        foreach (var fallen in new[] { ally, gone })
        {
            fallen.Life = 100;
            await Cast(fight, fallen, FixedBlow, fallen.Cell);
            Assert.False(fallen.Alive);
        }
        gone.Gone = true;
        (ally.Shield, ally.Forgiven) = (300, 50);
        await Cast(fight, one, Raises, Cell(2, 0));
        Assert.False(gone.Alive);
        Assert.True(ally.Alive);
        Assert.Equal((0, 0), (ally.Shield, ally.Forgiven));
    }

    [Fact]
    public async Task AKickCostsItsCaster()
    {
        if (!Ready()) return;
        var (fight, one, other) = Two();
        await Cast(fight, one, Kicks, other.Cell);
        Assert.True(other.Life < 5000);
        Assert.Equal(4000, one.Life);
    }

    [Fact]
    public async Task ASpellDoesNothingToWhoIsImmuneToIt()
    {
        if (!Ready()) return;
        var (fight, one, other) = Two();
        // The spell's other rows turn an egg into the dragon it becomes.
        var spell = Dofus2Spells.Level(Immunises, 2)!;
        await fight.CastAsync(one, spell with
        {
            CriticalFailure = 0, CriticalHit = 0, Effects = [.. spell.Effects.Where(e => Dofus2Effects.Row(e).EffectId == 1044)],
        }, other.Cell);
        Assert.Equal(3, other.Buffs.Count(b => b.EffectId == 1044));
        await Cast(fight, one, ImmuneTo, other.Cell);
        Assert.Equal(5000, other.Life);
    }

    [Fact]
    public async Task TranceTakesLifeOnlyWhileItLasts()
    {
        if (!Ready()) return;
        var (fight, one, other) = Two();
        await Cast(fight, one, Trance, other.Cell);
        Assert.Equal((5000 - 1050, 5000 - 1050), (other.Life, other.MaxLife));
        fight.CountDown(one);
        Assert.Equal((5000, 5000), (other.Life, other.MaxLife));
    }

    [Fact]
    public async Task APulseTakesOnlyThePointsThatAreLeft()
    {
        if (!Ready()) return;
        var (fight, one, other) = Two();
        one.Mp = 4;
        await Cast(fight, one, 2806, other.Cell);
        Assert.True(other.Life < 5000);
        Assert.Equal(0, one.Mp);
        Assert.Equal(-4, one.Buffs.Single(b => b.EffectId == 169).Delta);
        Assert.Equal(6, other.Mp);
    }

    [Fact]
    public async Task CorruptionDisarmsItsCaster()
    {
        if (!Ready()) return;
        var (fight, one, other) = Two();
        await Cast(fight, one, 59, other.Cell);
        Assert.True(one.Holds(42));
        Assert.False(other.Holds(42));
    }

    [Theory]
    [InlineData(2887)]
    [InlineData(2889)]
    public async Task AChargeStrengthensWhoeverMakesIt(int spell)
    {
        if (!Ready()) return;
        var (one, other) = (Fighter(1, 0, Cell(0, 0)), Fighter(2, 1, Cell(3, 0)));
        var fight = Dofus2Fight.Of(_map, one, other);
        one.StartTurn();
        await Cast(fight, one, spell, other.Cell);
        Assert.Contains(one.Buffs, b => b.EffectId is 112 or 414);
        Assert.DoesNotContain(other.Buffs, b => b.EffectId is 112 or 414);
    }

    [Fact]
    public async Task ALivingChestSparesEveryoneElse()
    {
        if (!Ready()) return;
        var (fight, one, other) = Two();
        await Cast(fight, one, 60, Cell(0, 1));
        Assert.True(one.Alive);
        Assert.True(other.Alive);
    }
}
