using System.Linq;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;
using Puzzle = Jondo.Unity.Server.Handlers.FightHandler.Coffiot;

namespace Jondo.Unity.Tests.World;

public sealed class CoffiotTests
{
    private static (FightInstance Fight, Fighter Chest) Ring()
    {
        var fight = new FightInstance(7, Puzzle.Map);
        var chest = new Fighter { Id = -1, CellId = 287, CurrentHP = 1, HechizoPropio = Puzzle.TreasureSpell, MonsterId = Puzzle.Chest, IsMonster = true };
        fight.AddMonster(chest);
        fight.AddMonster(new Fighter { Id = -2, CellId = 240, CurrentHP = 1, MonsterId = Puzzle.Clock, IsMonster = true });
        foreach (int cell in MapGeometry.GetNeighbors(chest.CellId))
            fight.AddPlayer(new Fighter { Id = cell, CellId = cell, Breed = 1, CurrentHP = 1 });
        return (fight, chest);
    }

    [Fact]
    public void FourDifferentCellsAndRealCharactersAreRequired()
    {
        var (fight, chest) = Ring();
        Assert.True(Puzzle.IsPuzzle(fight));
        Assert.True(Puzzle.EnoughPlayers(fight));
        Assert.Equal(Puzzle.Result.Found, Puzzle.Evaluate(fight, chest));
        chest.HechizoPropio = 6203;
        Assert.Equal(Puzzle.Result.Empty, Puzzle.Evaluate(fight, chest));
        var player = fight.Azul.First();
        player.CompanionId = 1;
        Assert.False(Puzzle.EnoughPlayers(fight));
        Assert.Equal(Puzzle.Result.Wait, Puzzle.Evaluate(fight, chest));
        player.CompanionId = 0;
        player.Invocador = 15;
        Assert.False(Puzzle.EnoughPlayers(fight));
        player.Invocador = 0;
        player.CurrentHP = 0;
        Assert.False(Puzzle.EnoughPlayers(fight));
        player.CurrentHP = 1;
        player.CellId = fight.Azul.Last().CellId;
        Assert.Equal(Puzzle.Result.Wait, Puzzle.Evaluate(fight, chest));
    }

    [Fact]
    public void ReservedCellsAndLosingTheRightChest()
    {
        var (fight, chest) = Ring();
        Assert.True(Puzzle.Reserved(287));
        Assert.True(Puzzle.Reserved(105));
        Assert.False(Puzzle.Reserved(260));
        chest.CellId = MapGeometry.PointToCell(17, Puzzle.DangerY);
        Assert.Equal(Puzzle.Result.Lost, Puzzle.Evaluate(fight, chest));
        chest.HechizoPropio = 6203;
        Assert.Equal(Puzzle.Result.Destroyed, Puzzle.Evaluate(fight, chest));
        fight.RoleplayMapId++;
        Assert.False(Puzzle.IsPuzzle(fight));
        Assert.False(Puzzle.Still(fight, chest));
    }
}
