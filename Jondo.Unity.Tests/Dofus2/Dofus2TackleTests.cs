using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Dofus2;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>Tackling by the client's own formula, and what stops a walk on its way.</summary>
public sealed class Dofus2TackleTests
{
    private static long _map;
    private static int _middle;

    // Level 100 stands for 100 agility: 10 to get away with and 10 to hold with.
    private static Dofus2Fighter Fighter(int id, int team, int cell) => new()
    {
        Id = id, Team = team, Look = new EntityLook(), Level = 100, Cell = cell, Life = 5000, MaxLife = 5000,
        Ap = 6, MaxAp = 6, Mp = 6, MaxMp = 6,
    };

    private static bool Ready()
    {
        if (Dofus2Maps.FindClient() is not { } client) return false;
        Dofus2Maps.Open(client);
        Dofus2Spells.Open(client);
        Dofus2Monsters.Open(client);
        _map = Dofus2Maps.Start.MapId;
        for (int cell = 0; cell < 560; cell++)
        {
            var (x, y) = Dofus2Maps.Point(cell);
            if (!Enumerable.Range(-1, 7).All(dx => Enumerable.Range(-1, 3).All(dy =>
                    Dofus2Maps.CellAt(x + dx, y + dy) is >= 0 and < 560 and var c && Dofus2Maps.IsWalkableInFight(_map, c)))) continue;
            _middle = cell;
            return true;
        }
        Assert.Fail("no clear square on the start map");
        return false;
    }

    private static int Cell(int dx, int dy)
    {
        var (x, y) = Dofus2Maps.Point(_middle);
        return Dofus2Maps.CellAt(x + dx, y + dy);
    }

    private static void Give(Dofus2Fighter fighter, int effect, int state = -1, string? stat = null, int amount = 0) =>
        fighter.Buffs.Add(new Dofus2Buff
        {
            Uid = (uint)fighter.Buffs.Count + 1, EffectId = effect, SpellId = 0, Source = fighter, AliveSource = fighter.Id, Turns = 5,
            Row = new Dofus2EffectRow(effect, 0, 0, 0, 5, 0, 'P', 0, 0, 0),
            State = state, Stat = stat, Delta = amount,
        });

    private static Task Walk(Dofus2Fight fight, Dofus2Fighter fighter, params int[] cells) =>
        fight.SendMoveAsync(fighter, [.. cells.Select(c => (uint)c)], cells[^1], cells.Length - 1);

    [Fact]
    public async Task LeavingAFoesSideCostsHalfThePointsBetweenEquals()
    {
        if (!Ready()) return;
        var runner = Fighter(1, 0, Cell(0, 0));
        var fight = Dofus2Fight.Of(_map, runner, Fighter(2, 1, Cell(0, 1)));
        Assert.Equal(0.5, fight.Held(runner, runner.Cell).Kept, 3);
        await Walk(fight, runner, Cell(0, 0), Cell(1, 0), Cell(2, 0));
        Assert.Equal(Cell(2, 0), runner.Cell);
        Assert.Equal(1, runner.Mp); // 6, half taken, two steps
        Assert.Equal(3, runner.Ap);
    }

    [Fact]
    public async Task AWalkEndsWhereItsPointsDo()
    {
        if (!Ready()) return;
        var runner = Fighter(1, 0, Cell(0, 0));
        var fight = Dofus2Fight.Of(_map, runner, Fighter(2, 1, Cell(0, 1)), Fighter(3, 1, Cell(1, 1)), Fighter(4, 1, Cell(2, 1)));
        await Walk(fight, runner, Cell(0, 0), Cell(1, 0), Cell(2, 0), Cell(3, 0), Cell(4, 0));
        // 6 MP: 3 taken, one step; 2 left: 1 taken, one step; none left to leave the third.
        Assert.Equal(Cell(2, 0), runner.Cell);
        Assert.Equal(0, runner.Mp);
    }

    [Fact]
    public void StatesAndAlliesAndHandsFullLetGo()
    {
        if (!Ready()) return;
        double Kept(System.Action<Dofus2Fighter, Dofus2Fighter>? change = null, int team = 1)
        {
            var runner = Fighter(1, 0, Cell(0, 0));
            var foe = Fighter(2, team, Cell(0, 1));
            var fight = Dofus2Fight.Of(_map, runner, foe);
            change?.Invoke(runner, foe);
            return fight.Held(runner, runner.Cell).Kept;
        }
        Assert.Equal(0.5, Kept(), 3);
        Assert.Equal(1, Kept(team: 0));
        Assert.Equal(1, Kept((runner, _) => Give(runner, 950, state: 96)));
        Assert.Equal(1, Kept((runner, _) => Give(runner, 950, state: 6)));
        Assert.Equal(1, Kept((runner, _) => Give(runner, 150)));
        Assert.Equal(1, Kept((_, foe) => Give(foe, 950, state: 95)));
        Assert.Equal(1, Kept((_, foe) => Give(foe, 150)));
        Assert.Equal(1, Kept((_, foe) => foe.Cell = Cell(1, 1))); // a corner is not a side
        Assert.Equal(1, Kept((_, foe) => foe.Life = 0));
        // 12 / 2 against 24 to get away with.
        Assert.Equal(1, Kept((runner, _) => Give(runner, 752, stat: "tackleEvade", amount: 12)));
        Assert.Equal(0.25, Kept((_, foe) => Give(foe, 753, stat: "tackleBlock", amount: 12)), 3);
    }

    [Fact]
    public async Task AnUnseenFoeStopsTheWalkBeforeItsCell()
    {
        if (!Ready()) return;
        var walker = Fighter(1, 0, Cell(0, 0));
        var hidden = Fighter(2, 1, Cell(3, 0));
        var fight = Dofus2Fight.Of(_map, walker, hidden);
        Give(hidden, 150);
        await Walk(fight, walker, Cell(0, 0), Cell(1, 0), Cell(2, 0), Cell(3, 0), Cell(4, 0));
        Assert.Equal(Cell(2, 0), walker.Cell);
        Assert.Equal(4, walker.Mp);
        Assert.Equal(6, walker.Ap);
    }

    [Fact]
    public void MonstersBringTheirDodgesAndTheWorldBasesAgility()
    {
        if (!Ready()) return;
        var grades = Enumerable.Range(1, 3000).Select(Dofus2Monsters.Kind).OfType<Dofus2MonsterKind>().SelectMany(k => k.Grades).ToList();
        Assert.Contains(grades, g => g.ApDodge > 0);
        Assert.Contains(grades, g => g.MpDodge > 0);
        Assert.Contains(grades, g => g.Wisdom > 0);
    }

    [Fact]
    public void ItemsGiveResistancesAndDodges()
    {
        var stats = Dofus2Stats.Of([]);
        Assert.Empty(stats);
        Assert.True(Dofus2Stats.IsCharacteristic(210));
        Assert.True(Dofus2Stats.IsCharacteristic(752));
        Assert.True(Dofus2Stats.IsCharacteristic(160));
    }
}
