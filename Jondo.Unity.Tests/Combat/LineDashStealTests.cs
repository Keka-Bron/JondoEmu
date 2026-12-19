using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// A cast that dashes and then hits along the way (client 3.8's Zancada Rubicunda: "teleport to
    /// the aimed cell", then "fire steal on l1/63, stopping at the target"). The teleport is resolved
    /// before the blows, and the blows' line from the caster has to start where he stood as the cast
    /// landed: drawn from the cell he had landed on, it ran from the aimed cell to itself.
    /// </summary>
    public class LineDashStealTests
    {
        private const int Dash = 990_216;

        private const string Rows = "["
            + "{\"effectUid\":990216001,\"effectId\":4,\"order\":0,\"targetMask\":\"a,A\",\"triggers\":\"I\",\"effectElement\":-1,\"diceNum\":4,"
            + "\"zoneDescr\":{\"shape\":108,\"param1\":1,\"param2\":63,\"isStopAtTarget\":1,\"forcedDirection\":-1}},"
            + "{\"effectUid\":990216002,\"effectId\":94,\"order\":1,\"targetMask\":\"A\",\"triggers\":\"I\",\"effectElement\":2,\"diceNum\":22,\"diceSide\":25,"
            + "\"zoneDescr\":{\"shape\":108,\"param1\":1,\"param2\":63,\"isStopAtTarget\":1,\"forcedDirection\":-1}}"
            + "]";

        private static Fighter Person(long id, int team, int cell) => new()
        {
            Id = id, TeamId = team, CellId = cell, MaxHP = 2000, CurrentHP = 1000, Level = 200,
            MaxAP = 8, CurrentAP = 8, MaxMP = 4, CurrentMP = 4, IsMonster = id < 0,
        };

        [Fact]
        public void The_blows_line_runs_from_where_the_caster_stood_as_the_cast_landed()
        {
            SpellEffects.Write(Dash, 1, Rows);
            try
            {
                const int from = 214;
                var (x, y) = MapGeometry.CellToPoint(from);
                int onTheWay = MapGeometry.PointToCell(x + 1, y), aimed = MapGeometry.PointToCell(x + 3, y);
                var fight = new FightInstance(216, 990_021_216);
                var me = Person(54_000_021_216, 0, from);
                var foe = Person(-2, 1, onTheWay);
                fight.AddPlayer(me);
                fight.AddOpponent(foe);

                // As the cast landed, and then the teleport row: he stands on the aimed cell.
                fight.CastLanded = new FightInstance.CastSnapshot(me.Id, Dash, new Dictionary<long, int> { [me.Id] = from, [foe.Id] = onTheWay });
                me.CellId = aimed;

                var steal = SpellEffects.De(Dash, 1).Single(e => e.EffectId == 94);
                Assert.Equal(from, EffectEngine.LineFromWhereHeStood(fight, me, Dash, steal));
                var blows = EffectEngine.Golpes(fight, me, Dash, 1, null, aimed);
                Assert.Contains(blows, b => b.Efecto.EffectId == 94 && b.Sobre == foe);

                // Not moved, or another cast's snapshot: the line is drawn from where he is.
                me.CellId = from;
                Assert.Equal(-1, EffectEngine.LineFromWhereHeStood(fight, me, Dash, steal));
                me.CellId = aimed;
                Assert.Equal(-1, EffectEngine.LineFromWhereHeStood(fight, me, Dash + 1, steal));
                fight.CastLanded = null;
                Assert.DoesNotContain(EffectEngine.Golpes(fight, me, Dash, 1, null, aimed), b => b.Sobre == foe);
            }
            finally { SpellEffects.ForgetWritten(); }
        }
    }
}
