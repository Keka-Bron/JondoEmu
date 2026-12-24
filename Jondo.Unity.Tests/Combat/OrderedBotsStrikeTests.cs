using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Bots;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;
using Xunit.Abstractions;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// Quest 608: eight characters turned into monster 2980 (one life, one AP, two MP and spell 2425)
    /// against 2978. From every placement cell of the board one of them can walk and strike.
    /// </summary>
    [Collection("MapManager")]
    public class OrderedBotsStrikeTests
    {
        private const long Room = 64227332;
        private static readonly int[] Cells = { 175, 191, 192, 215, 220, 291, 314, 331 };
        private readonly ITestOutputHelper _out;
        public OrderedBotsStrikeTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void From_every_placement_cell_an_ordered_bot_strikes()
        {
            if (MapManager.Maps.Count == 0) MapManager.Initialize();
            if (!MapManager.WalkableCells.ContainsKey(Room)) { _out.WriteLine("no world data"); return; }

            var silent = new List<int>();
            foreach (int cell in Cells)
            {
                var fight = new FightInstance(9_999_608, Room, Room);
                foreach (int c in Cells)
                    fight.AddPlayer(new Fighter { Id = 100 + c, TeamId = 0, CellId = c, Level = 200, MaxHP = 1, CurrentHP = 1, MaxAP = 1, CurrentAP = 1, MaxMP = 2, CurrentMP = 2 });
                var boss = new Fighter { Id = -1, TeamId = 1, CellId = 260, IsMonster = true, MonsterId = 2978, Level = 1, MaxHP = 8, CurrentHP = 8, MaxAP = 1, CurrentAP = 1 };
                fight.AddOpponent(boss);
                var me = fight.Buscar(100 + cell)!;
                var spells = FightHandler.TacticsFor(me, new[] { (2425, 1) });
                var board = FightHandler.BoardOf(fight);
                var strike = SimulatedPlayer.StrikeAnyway(board, me, spells, _ => true);
                _out.WriteLine($"{cell}: {strike?.From}->{strike?.TargetCell}");
                if (strike == null || strike.TargetCell != boss.CellId
                    || !board.Sees(strike.From, boss.CellId) || MapGeometry.Distance(strike.From, boss.CellId) > 4) silent.Add(cell);
            }
            Assert.Empty(silent);
        }
    }
}
