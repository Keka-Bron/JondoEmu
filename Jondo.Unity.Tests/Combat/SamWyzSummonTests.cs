using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// Sam Wyz (4266, «Wanted: Sam Wyz», quest 1680) stays invulnerable until his
    /// Bolesh (4267, summoned by 6269, one AP, two to ten cells) dies: the monster plan has to
    /// bring that summon out whatever stands next to him.
    /// </summary>
    public class SamWyzSummonTests
    {
        private const int Sam = 4266, Centre = 300, Blow = 6267, Sweep = 6268, CallBolesh = 6269;

        private static int CellAt(int from, int distance)
            => Enumerable.Range(0, 560).First(cell => MapGeometry.Distance(from, cell) == distance);

        /// <summary>Plays one monster turn on the plan, as the fight does: ask, pay, count, repeat.</summary>
        private static List<int> Turn(int foeDistance)
        {
            var sam = new Fighter { Id = -1, TeamId = 1, CellId = Centre, MaxHP = 650, CurrentHP = 650, MaxAP = 7, CurrentAP = 7,
                                    MaxMP = 5, CurrentMP = 5, Level = 20, IsMonster = true, MonsterId = Sam, GradeIndex = 1 };
            var foe = new Fighter { Id = 1, TeamId = 0, CellId = CellAt(Centre, foeDistance), MaxHP = 9000, CurrentHP = 9000,
                                    MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6, Level = 200 };
            sam.Buffs.PonerEstado(56);
            var spells = Jondo.Unity.Server.Handlers.FightHandler.TacticsFor(sam, new[] { (Blow, 1), (Sweep, 1), (CallBolesh, 1) });
            var cast = new List<int>();
            for (int i = 0; i < 8; i++)
            {
                var board = new MonsterTactics.Board { Fighters = new[] { sam, foe } };
                var action = MonsterTactics.Next(board, sam, spells);
                if (action == null) break;
                cast.Add(action.Spell.Id);
                sam.CurrentAP -= action.Spell.Cost;
                sam.LanzadosEsteTurno[action.Spell.Id] = sam.LanzadosEsteTurno.GetValueOrDefault(action.Spell.Id) + 1;
                if (action.Path.Count > 0) sam.CellId = action.From;
            }
            return cast;
        }

        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(4)]
        [InlineData(8)]
        public void Sam_Wyz_calls_his_Bolesh_whatever_the_distance_of_the_foe(int distance)
        {
            if (Jondo.Unity.Server.Managers.SpellEffects.De(CallBolesh, 1).Count == 0) return;
            Assert.Contains(CallBolesh, Turn(distance));
        }
    }
}
