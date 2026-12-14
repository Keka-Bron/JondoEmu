using System.Reflection;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat;

/// <summary>
/// Exercise the actual per-player fight settlement and its native map announcement.
/// Quest2473's prison returns to the same roleplay map, inside the cage at417;
/// preserving the old481 instead silently leaves the character outside it.
/// </summary>
[Collection("MapManager")]
public sealed class NpcFightSameMapReturnFlowTests
{
    private const long Prison = 227279874, Waterfall = 223216149, Arena = 227283972;
    private const int OutsideCage = 481, InsideCage = 417;
    private static readonly MethodInfo Settle = typeof(FightHandler).GetMethod(
        "TerminarParaUnoAsync", BindingFlags.Static | BindingFlags.NonPublic)!;

    [Theory]
    [InlineData(0, Prison, Prison, InsideCage, true, Prison, InsideCage)]
    [InlineData(1, Prison, Prison, 0, true, Prison, OutsideCage)]
    [InlineData(2, Prison, 0L, InsideCage, true, Prison, OutsideCage)]
    [InlineData(3, Prison, Prison, InsideCage, false, Prison, OutsideCage)]
    [InlineData(4, Waterfall, Prison, InsideCage, true, Prison, InsideCage)]
    public async Task Settlement_honors_an_explicit_win_cell_even_on_the_same_map(
        int scenario, long sourceMap, long winMap, int winCell, bool won, long expectedMap, int expectedCell)
    {
        MapManager.Initialize();
        Assert.NotNull(MapManager.GetMapInfo(Prison));
        Assert.NotNull(MapManager.GetMapInfo(Waterfall));
        // These are the real native prison cells, never a substitute test grid.
        Assert.Contains(OutsideCage, MapManager.WalkableCells[Prison]);
        Assert.Contains(InsideCage, MapManager.WalkableCells[Prison]);
        long character = 9_190_247_300 + scenario;
        var codec = new ObservedCodec();
        await using var pipe = await ClientPipe.OpenAsync(character + 100, character, sourceMap,
                                                          "Same-map return probe", codec);
        var state = pipe.Session.State;
        state.CharacterLevel = 200;
        state.Experience = ExperienceTable.LevelFloor(200);
        state.MapId = Arena;
        state.CellId = 286;
        state.RoleplayMapId = sourceMap;
        state.RoleplayCellId = OutsideCage;
        state.IsInFight = true;
        state.FightId = character;
        var fight = new FightInstance(character, sourceMap, Arena) {
            Reglas = FightRules.Entrenamiento, WinMapId = winMap, WinCellId = winCell
        };
        fight.AddPlayer(new Fighter { Id = character, Level = 200, CurrentHP = won ? 1000 : 0,
            MaxHP = 1000, Initiative = 100, CellId = 286 });
        fight.AddMonster(new Fighter { Id = -1, IsMonster = true, MonsterId = 7238, Level = 190,
            CurrentHP = won ? 0 : 6100, MaxHP = 6100, Initiative = 1, CellId = 411 });
        using var turn = await pipe.Session.EnterTurnAsync();
        try
        {
            // Reflection reaches the existing settlement entry without extracting
            // a copy of the branch just to make it testable.
            await ((Task)Settle.Invoke(null, [pipe.Session, fight, won, won])!).WaitAsync(TimeSpan.FromSeconds(15));
            Assert.False(state.IsInFight);
            Assert.Equal(0, state.FightId);
            Assert.Equal(0, state.RoleplayMapId);
            Assert.Equal(expectedMap, state.MapId);
            Assert.Equal(expectedCell, state.CellId);
            var announced = Assert.Single(codec.Frames.Select(f => f.Content).OfType<MapCurrentEvent>());
            Assert.Equal(expectedMap, announced.MapId);
            Assert.All(codec.Frames, f => Assert.Null(f.Uid));
        }
        finally
        {
            fight.CancelTurnTimer();
            fight.CancelPlacementTimer();
        }
    }

    private sealed class ObservedCodec : IGameCodec
    {
        private readonly GameCodec _wire = new();
        internal readonly List<GameFrame> Frames = [];
        public byte[] Encode(GameFrame frame) { Frames.Add(frame); return _wire.Encode(frame); }
        public GameFrame Decode(ReadOnlySpan<byte> bytes) => _wire.Decode(bytes);
    }
}
