using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Dofus2;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>The Rogue's mirror images, with the 2.07 client's own spell.</summary>
public sealed class Dofus2MirrorTests
{
    private const int Trickery = 2763;

    private static Dofus2Fighter Fighter(int id, int team, int cell) => new()
    {
        Id = id, Team = team, Look = new EntityLook(), Level = 100, Cell = cell, Life = 5000, MaxLife = 5000, Ap = 6,
        Bot = new Dofus2ArenaBot(id, $"Fighter {id}", 13, 100, 0, [], new EntityLook()),
    };

    private static long _map;
    private static int _middle;

    /// <summary>A fight map with a cell that has three free ones in line on every side.</summary>
    private static bool Ready()
    {
        if (Dofus2Maps.FindClient() is not { } client) return false;
        Dofus2Maps.Open(client);
        Dofus2Spells.Open(client);
        Dofus2Monsters.Open(client);
        foreach (long map in Enumerable.Range(0, 2000).Select(i => 80216064L + i).Where(Dofus2Maps.Exists))
            for (int cell = 0; cell < 560; cell++)
            {
                var (x, y) = Dofus2Maps.Point(cell);
                if (!Enumerable.Range(-3, 7).All(d => Walkable(map, x + d, y) && Walkable(map, x, y + d))) continue;
                (_map, _middle) = (map, cell);
                return true;
            }
        Assert.Fail("no clear cross on any map looked at");
        return false;
    }

    private static bool Walkable(long map, int x, int y) =>
        Dofus2Maps.CellAt(x, y) is >= 0 and < 560 and var c && Dofus2Maps.IsWalkableInFight(map, c);

    private static int Cell(int dx, int dy)
    {
        var (x, y) = Dofus2Maps.Point(_middle);
        return Dofus2Maps.CellAt(x + dx, y + dy);
    }

    private static List<int> Images(Dofus2Fight fight) => [.. fight.Images.Select(i => i.Cell).Order()];

    private static async Task<(Dofus2Fight Fight, Dofus2Fighter Rogue)> Cast(params Dofus2Fighter[] others)
    {
        var rogue = Fighter(1, 0, Cell(0, 0));
        var fight = Dofus2Fight.Of(_map, [rogue, .. others]);
        await fight.CastAsync(rogue, Dofus2Spells.Level(Trickery, 6)! with { CriticalFailure = 0 }, Cell(3, 0));
        return (fight, rogue);
    }

    [Fact]
    public async Task TheRogueGoesWhereItAimedAndAnImageStandsInEachOtherDirection()
    {
        if (!Ready()) return;
        var (fight, rogue) = await Cast(Fighter(2, 1, Cell(1, 0)));
        Assert.Equal(Cell(3, 0), rogue.Cell);
        Assert.Equal(new[] { Cell(-3, 0), Cell(0, 3), Cell(0, -3) }.Order(), Images(fight));
        Assert.All(fight.Images, i => Assert.True(i.Still && !i.TakesSlot && i.Life == rogue.Life));
        Assert.True(fight.EndsTurn);
    }

    [Fact]
    public async Task NoImageAppearsOnSomebody()
    {
        if (!Ready()) return;
        var (fight, _) = await Cast(Fighter(2, 1, Cell(0, 3)));
        Assert.Equal(new[] { Cell(-3, 0), Cell(0, -3) }.Order(), Images(fight));
    }

    [Fact]
    public async Task AnImageHurtGoesAloneAndTheRogueHurtTakesThemAll()
    {
        if (!Ready()) return;
        var foe = Fighter(2, 1, Cell(0, 2));
        var (fight, rogue) = await Cast(foe);
        var punch = Dofus2Spells.Level(Dofus2Spells.Punch, 1)!;
        await Until(() => fight.CastAsync(foe, punch, Cell(0, 3)), () => fight.Images.Count() < 3);
        Assert.Equal(new[] { Cell(-3, 0), Cell(0, -3) }.Order(), Images(fight));
        Assert.Equal(5000, rogue.Life);
        await Until(() => fight.CastAsync(foe, punch, rogue.Cell), () => rogue.Life < 5000);
        Assert.Empty(fight.Images);
        Assert.True(rogue.Alive);
    }

    [Fact]
    public async Task TheyAreGoneWhenTheRoguePlaysAgain()
    {
        if (!Ready()) return;
        var (fight, rogue) = await Cast(Fighter(2, 1, Cell(1, 0)));
        await fight.EachTurnAsync(rogue);
        Assert.Empty(fight.Images);
    }

    /// <summary>The Rogue's dopple has a spell of its own for it, and is a monster: so are its images.</summary>
    [Fact]
    public async Task TheDoppleDoesItToo()
    {
        if (!Ready()) return;
        var dopple = Dopple(Cell(0, 0));
        var fight = Dofus2Fight.Of(_map, [dopple, Fighter(2, 0, Cell(1, 1))]);
        await fight.CastAsync(dopple, Dofus2Spells.Level(DoppleTrickery, 5)! with { CriticalFailure = 0 }, Cell(3, 0));
        Assert.Equal(Cell(3, 0), dopple.Cell);
        Assert.Equal(new[] { Cell(-3, 0), Cell(0, 3), Cell(0, -3) }.Order(), Images(fight));
        Assert.All(fight.Images, i => Assert.Equal((uint)Rogue, Assert.IsType<GameFightMonsterInformations>(i.Informations()).CreatureGenericId));
        Assert.True(fight.EndsTurn);
    }

    [Fact]
    public async Task ItsTurnEndsWithTheImagesWhenItCannotHurtAnybody()
    {
        if (!Ready()) return;
        // Everybody else is out of its reach, and it has no points to walk with.
        int away = Enumerable.Range(0, 560).Where(c => Dofus2Maps.IsWalkableInFight(_map, c)).MaxBy(c => Dofus2Maps.Distance(_middle, c));
        Dofus2Fight? fight = null;
        await Until(() =>
        {
            var dopple = Dopple(Cell(0, 0));
            fight = Dofus2Fight.Of(_map, [dopple, Fighter(2, 0, away)]);
            return fight.AiTurnAsync(dopple);
        }, () => fight?.Images.Any() == true);
        Assert.True(fight!.EndsTurn);
    }

    private const int Rogue = 3111, DoppleTrickery = 2858;

    private static Dofus2Fighter Dopple(int cell)
    {
        var kind = Dofus2Monsters.Kind(Rogue)!;
        var dopple = new Dofus2Fighter { Id = -1, Team = 1, Kind = kind, Grade = 10, Look = kind.Look, Level = 200, Cell = cell, Life = 3000, MaxLife = 3000, Ap = 12 };
        dopple.StartTurn();
        return dopple;
    }

    /// <summary>A blow can be a critical failure: it is tried again.</summary>
    private static async Task Until(System.Func<Task> blow, System.Func<bool> done)
    {
        for (int i = 0; i < 50 && !done(); i++) await blow();
        Assert.True(done());
    }
}
