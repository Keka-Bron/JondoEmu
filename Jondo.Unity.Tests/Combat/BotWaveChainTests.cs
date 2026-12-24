using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Server.Bots;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// The bots called for the ice cave (quest 609): each wave goes to the ally who plays next, and
    /// only the last one to the enemy.
    /// </summary>
    public class BotWaveChainTests
    {
        private const int Middle = 300;

        /// <summary>Cells in one line with <see cref="Middle"/>, nearest first.</summary>
        private static List<int> Line()
        {
            var line = new List<int> { Middle };
            while (line.Count < 9)
            {
                int last = line[^1];
                int next = MapGeometry.GetNeighbors(last).Where(c => MapGeometry.IsValid(c) && !line.Contains(c)
                        && line.All(l => MapGeometry.Distance(l, c) == line.Count - line.IndexOf(l)))
                    .Where(c => line.All(l => MonsterTactics.OnItsLines(Wave(2471), l, c))).First();
                line.Add(next);
            }
            return line;
        }

        private static MonsterTactics.Spell Wave(int id)
            => new() { Id = id, Grade = 1, Cost = 1, MinRange = 1, MaxRange = 4, InLine = true, NeedsLineOfSight = true };

        private static List<MonsterTactics.Spell> Waves()
            => Enumerable.Range(SimulatedPlayer.FirstWave, SimulatedPlayer.LastWave - SimulatedPlayer.FirstWave + 1).Select(Wave).ToList();

        private static Fighter At(long id, int team, int cell, int mp = 0)
            => new() { Id = id, TeamId = team, CellId = cell, CurrentHP = 1, MaxHP = 1, CurrentAP = 1, MaxAP = 1, CurrentMP = mp, MaxMP = mp };

        [Fact]
        public void The_first_to_play_gives_the_first_wave_to_the_next_in_the_order()
        {
            var line = Line();
            var (first, second, third) = (At(1, 0, line[0]), At(2, 0, line[3]), At(3, 0, line[1]));
            var order = new[] { first, second, third };
            var board = new MonsterTactics.Board { Fighters = order };

            var step = SimulatedPlayer.PassTheWave(board, first, order, Waves(), s => s.Id == 2471);
            Assert.Equal((2471, line[3]), (step!.Spell.Id, step.TargetCell));
            Assert.Null(SimulatedPlayer.PassTheWave(board, second, order, Waves(), s => s.Id == 2471));
        }

        [Fact]
        public void One_who_holds_a_state_passes_the_furthest_wave_and_walks_to_reach()
        {
            var line = Line();
            var (first, second, third) = (At(1, 0, line[0]), At(2, 0, line[1], mp: 2), At(3, 0, line[7]));
            var order = new[] { first, second, third };
            var board = new MonsterTactics.Board { Fighters = order };

            var step = SimulatedPlayer.PassTheWave(board, second, order, Waves(), s => s.Id is 2471 or 2474);
            Assert.Equal((2474, line[7], line[3]), (step!.Spell.Id, step.TargetCell, step.From));
        }

        [Fact]
        public void The_last_wave_is_for_the_enemy()
        {
            var line = Line();
            var (last, ally, boss) = (At(1, 0, line[1]), At(2, 0, line[0]), At(-1, 1, line[4]));
            var order = new[] { ally, last, boss };
            var board = new MonsterTactics.Board { Fighters = order };

            var step = SimulatedPlayer.PassTheWave(board, last, order, Waves(), s => s.Id is 2471 or 2478);
            Assert.Equal((2478, line[4]), (step!.Spell.Id, step.TargetCell));
        }
    }
}
