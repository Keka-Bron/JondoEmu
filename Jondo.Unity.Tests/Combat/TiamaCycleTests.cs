using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// Tiama (client 3.8, monster 8378), the boss of the Echoes' dungeon. Her behaviour (spell 32768)
    /// puts Flujo (7312) on her for one turn and arms grade 4 at every turn start, whose branches go
    /// by the state she holds: Flujo pulls every enemy 2 cells and gives Marea Menguante (7313);
    /// Marea Menguante pushes them 2 and gives Reflejo (7314); Reflejo sends them back to the cell
    /// where their turn began (1099) and gives Remolino (7315); Remolino marks the nearest and the
    /// farthest player (7423, 7424) for its swap (33699) and gives Flujo again. Each state lasts one
    /// turn, so it falls at the very turn start that has to read it. The rows are the client's,
    /// written over the test world, which has no such spell.
    /// </summary>
    [Collection(WrittenSpellRows.Name)]
    public class TiamaCycleTests
    {
        private const int Behaviour = 32768, Swap = 33699;
        private const int Flujo = 7312, MareaMenguante = 7313, Reflejo = 7314, Remolino = 7315;
        private static readonly int[] Cycle = [Flujo, MareaMenguante, Reflejo, Remolino];

        private const string S32768G1 = """
            [{"m_flags":79,"effectUid":432072,"effectId":950,"order":0,"targetMask":"C","duration":1,"dispellable":3,"delay":0,"triggers":"I","effectElement":-1,"spellId":32768,"effectTriggerDuration":0,"zoneDescr":{"cellIds":[],"shape":80,"param1":1,"param2":0,"forcedDirection":-1,"includeCarried":1,"onlyAffectIfInSightLine":0},"value":7312,"diceNum":0,"diceSide":0},
             {"m_flags":64,"effectUid":423773,"effectId":1160,"order":1,"targetMask":"a","duration":0,"dispellable":3,"delay":0,"triggers":"I","effectElement":-1,"spellId":32768,"effectTriggerDuration":0,"zoneDescr":{"cellIds":[1],"shape":97,"param1":1,"param2":0,"forcedDirection":-1,"includeCarried":0,"onlyAffectIfInSightLine":0},"value":0,"diceNum":32768,"diceSide":2},
             {"m_flags":79,"effectUid":432069,"effectId":792,"order":2,"targetMask":"C","duration":0,"dispellable":3,"delay":0,"triggers":"TB","effectElement":-1,"spellId":32768,"effectTriggerDuration":63,"zoneDescr":{"cellIds":[],"shape":80,"param1":1,"param2":0,"forcedDirection":-1,"includeCarried":1,"onlyAffectIfInSightLine":0},"value":0,"diceNum":32768,"diceSide":4}]
            """;

        private const string S32768G4 = """
            [{"m_flags":95,"effectUid":432070,"effectId":2023,"order":0,"targetMask":"a,A","duration":0,"dispellable":1,"delay":0,"triggers":"I","effectElement":-1,"spellId":32768,"effectTriggerDuration":0,"zoneDescr":{"cellIds":[1],"shape":97,"param1":1,"param2":0,"forcedDirection":-1,"includeCarried":0,"onlyAffectIfInSightLine":0},"value":0,"diceNum":0,"diceSide":0},
             {"m_flags":64,"effectUid":432071,"effectId":792,"order":1,"targetMask":"C,E7312","duration":0,"dispellable":1,"delay":0,"triggers":"I","effectElement":-1,"spellId":32768,"effectTriggerDuration":0,"zoneDescr":{"cellIds":[],"shape":80,"param1":1,"param2":0,"forcedDirection":-1,"includeCarried":1,"onlyAffectIfInSightLine":0},"value":0,"diceNum":32768,"diceSide":5},
             {"m_flags":64,"effectUid":432073,"effectId":792,"order":2,"targetMask":"C,E7313","duration":0,"dispellable":1,"delay":0,"triggers":"I","effectElement":-1,"spellId":32768,"effectTriggerDuration":0,"zoneDescr":{"cellIds":[],"shape":80,"param1":1,"param2":0,"forcedDirection":-1,"includeCarried":1,"onlyAffectIfInSightLine":0},"value":0,"diceNum":32768,"diceSide":6},
             {"m_flags":64,"effectUid":432074,"effectId":792,"order":3,"targetMask":"C,E7314","duration":0,"dispellable":1,"delay":0,"triggers":"I","effectElement":-1,"spellId":32768,"effectTriggerDuration":0,"zoneDescr":{"cellIds":[],"shape":80,"param1":1,"param2":0,"forcedDirection":-1,"includeCarried":1,"onlyAffectIfInSightLine":0},"value":0,"diceNum":32768,"diceSide":7},
             {"m_flags":64,"effectUid":432075,"effectId":792,"order":4,"targetMask":"C,E7315","duration":0,"dispellable":1,"delay":0,"triggers":"I","effectElement":-1,"spellId":32768,"effectTriggerDuration":0,"zoneDescr":{"cellIds":[],"shape":80,"param1":1,"param2":0,"forcedDirection":-1,"includeCarried":1,"onlyAffectIfInSightLine":0},"value":0,"diceNum":32768,"diceSide":8}]
            """;

        private const string S32768G5 = """
            [{"m_flags":79,"effectUid":432076,"effectId":6,"order":0,"targetMask":"A","duration":0,"dispellable":1,"delay":0,"triggers":"I","effectElement":-1,"spellId":32768,"effectTriggerDuration":0,"zoneDescr":{"cellIds":[1],"shape":97,"param1":1,"param2":0,"forcedDirection":-1,"includeCarried":0,"onlyAffectIfInSightLine":0},"value":0,"diceNum":2,"diceSide":0},
             {"m_flags":79,"effectUid":432077,"effectId":951,"order":1,"targetMask":"C","duration":0,"dispellable":1,"delay":0,"triggers":"I","effectElement":-1,"spellId":32768,"effectTriggerDuration":0,"zoneDescr":{"cellIds":[],"shape":80,"param1":1,"param2":0,"forcedDirection":-1,"includeCarried":1,"onlyAffectIfInSightLine":0},"value":7312,"diceNum":0,"diceSide":0},
             {"m_flags":79,"effectUid":432078,"effectId":950,"order":2,"targetMask":"C","duration":1,"dispellable":3,"delay":0,"triggers":"I","effectElement":-1,"spellId":32768,"effectTriggerDuration":0,"zoneDescr":{"cellIds":[],"shape":80,"param1":1,"param2":0,"forcedDirection":-1,"includeCarried":1,"onlyAffectIfInSightLine":0},"value":7313,"diceNum":0,"diceSide":0}]
            """;

        private const string S32768G6 = """
            [{"m_flags":79,"effectUid":432079,"effectId":5,"order":0,"targetMask":"A","duration":0,"dispellable":1,"delay":0,"triggers":"I","effectElement":-1,"spellId":32768,"effectTriggerDuration":0,"zoneDescr":{"cellIds":[1],"shape":97,"param1":1,"param2":0,"forcedDirection":-1,"includeCarried":0,"onlyAffectIfInSightLine":0},"value":0,"diceNum":2,"diceSide":0},
             {"m_flags":79,"effectUid":432080,"effectId":951,"order":1,"targetMask":"C","duration":0,"dispellable":1,"delay":0,"triggers":"I","effectElement":-1,"spellId":32768,"effectTriggerDuration":0,"zoneDescr":{"cellIds":[],"shape":80,"param1":1,"param2":0,"forcedDirection":-1,"includeCarried":1,"onlyAffectIfInSightLine":0},"value":7313,"diceNum":0,"diceSide":0},
             {"m_flags":79,"effectUid":432081,"effectId":950,"order":2,"targetMask":"C","duration":1,"dispellable":3,"delay":0,"triggers":"I","effectElement":-1,"spellId":32768,"effectTriggerDuration":0,"zoneDescr":{"cellIds":[],"shape":80,"param1":1,"param2":0,"forcedDirection":-1,"includeCarried":1,"onlyAffectIfInSightLine":0},"value":7314,"diceNum":0,"diceSide":0}]
            """;

        private const string S32768G7 = """
            [{"m_flags":79,"effectUid":432082,"effectId":1099,"order":0,"targetMask":"A","duration":0,"dispellable":1,"delay":0,"triggers":"I","effectElement":-1,"spellId":32768,"effectTriggerDuration":0,"zoneDescr":{"cellIds":[1],"shape":97,"param1":1,"param2":0,"forcedDirection":-1,"includeCarried":0,"onlyAffectIfInSightLine":0},"value":0,"diceNum":0,"diceSide":0},
             {"m_flags":79,"effectUid":432083,"effectId":951,"order":1,"targetMask":"C","duration":0,"dispellable":1,"delay":0,"triggers":"I","effectElement":-1,"spellId":32768,"effectTriggerDuration":0,"zoneDescr":{"cellIds":[],"shape":80,"param1":1,"param2":0,"forcedDirection":-1,"includeCarried":1,"onlyAffectIfInSightLine":0},"value":7314,"diceNum":0,"diceSide":0},
             {"m_flags":79,"effectUid":432084,"effectId":950,"order":2,"targetMask":"C","duration":1,"dispellable":3,"delay":0,"triggers":"I","effectElement":-1,"spellId":32768,"effectTriggerDuration":0,"zoneDescr":{"cellIds":[],"shape":80,"param1":1,"param2":0,"forcedDirection":-1,"includeCarried":1,"onlyAffectIfInSightLine":0},"value":7315,"diceNum":0,"diceSide":0}]
            """;

        private const string S32768G8 = """
            [{"m_flags":64,"effectUid":436059,"effectId":950,"order":0,"targetMask":"H","duration":1,"dispellable":1,"delay":0,"triggers":"I","effectElement":-1,"spellId":32768,"effectTriggerDuration":0,"zoneDescr":{"cellIds":[1],"shape":97,"param1":1,"param2":0,"forcedDirection":-1,"includeCarried":0,"onlyAffectIfInSightLine":0},"value":7423,"diceNum":0,"diceSide":0},
             {"m_flags":64,"effectUid":436060,"effectId":950,"order":1,"targetMask":"H","duration":1,"dispellable":1,"delay":0,"triggers":"I","effectElement":-1,"spellId":32768,"effectTriggerDuration":0,"zoneDescr":{"cellIds":[1],"shape":97,"param1":1,"param2":0,"forcedDirection":-1,"includeCarried":0,"onlyAffectIfInSightLine":0},"value":7424,"diceNum":0,"diceSide":0},
             {"m_flags":64,"effectUid":436061,"effectId":792,"order":2,"targetMask":"a,A,E7423","duration":0,"dispellable":1,"delay":0,"triggers":"I","effectElement":-1,"spellId":32768,"effectTriggerDuration":0,"zoneDescr":{"cellIds":[1],"shape":97,"param1":1,"param2":0,"forcedDirection":-1,"includeCarried":0,"onlyAffectIfInSightLine":0},"value":999,"diceNum":33699,"diceSide":1},
             {"m_flags":64,"effectUid":436062,"effectId":951,"order":3,"targetMask":"a,A","duration":0,"dispellable":1,"delay":0,"triggers":"I","effectElement":-1,"spellId":32768,"effectTriggerDuration":0,"zoneDescr":{"cellIds":[1],"shape":97,"param1":1,"param2":0,"forcedDirection":-1,"includeCarried":0,"onlyAffectIfInSightLine":0},"value":7423,"diceNum":0,"diceSide":0},
             {"m_flags":64,"effectUid":436063,"effectId":951,"order":4,"targetMask":"a,A","duration":0,"dispellable":1,"delay":0,"triggers":"I","effectElement":-1,"spellId":32768,"effectTriggerDuration":0,"zoneDescr":{"cellIds":[1],"shape":97,"param1":1,"param2":0,"forcedDirection":-1,"includeCarried":0,"onlyAffectIfInSightLine":0},"value":7424,"diceNum":0,"diceSide":0},
             {"m_flags":79,"effectUid":432086,"effectId":951,"order":5,"targetMask":"C","duration":0,"dispellable":1,"delay":0,"triggers":"I","effectElement":-1,"spellId":32768,"effectTriggerDuration":0,"zoneDescr":{"cellIds":[],"shape":80,"param1":1,"param2":0,"forcedDirection":-1,"includeCarried":1,"onlyAffectIfInSightLine":0},"value":7315,"diceNum":0,"diceSide":0},
             {"m_flags":79,"effectUid":432087,"effectId":950,"order":6,"targetMask":"C","duration":1,"dispellable":3,"delay":0,"triggers":"I","effectElement":-1,"spellId":32768,"effectTriggerDuration":0,"zoneDescr":{"cellIds":[],"shape":80,"param1":1,"param2":0,"forcedDirection":-1,"includeCarried":1,"onlyAffectIfInSightLine":0},"value":7312,"diceNum":0,"diceSide":0}]
            """;

        private const string S33699G1 = """
            [{"m_flags":79,"effectUid":436064,"effectId":8,"order":0,"targetMask":"a,A,E7424","duration":0,"dispellable":1,"delay":0,"triggers":"I","effectElement":-1,"spellId":33699,"effectTriggerDuration":0,"zoneDescr":{"cellIds":[1],"shape":97,"param1":1,"param2":0,"forcedDirection":-1,"includeCarried":0,"onlyAffectIfInSightLine":0},"value":0,"diceNum":0,"diceSide":0}]
            """;
        private static void WriteTheClientRows()
        {
            SpellEffects.Write(Behaviour, 1, S32768G1);
            SpellEffects.Write(Behaviour, 2, "[]");
            SpellEffects.Write(Behaviour, 4, S32768G4);
            SpellEffects.Write(Behaviour, 5, S32768G5);
            SpellEffects.Write(Behaviour, 6, S32768G6);
            SpellEffects.Write(Behaviour, 7, S32768G7);
            SpellEffects.Write(Behaviour, 8, S32768G8);
            SpellEffects.Write(Swap, 1, S33699G1);
        }

        private static int Beside(int cell, int dx, int dy)
        {
            var (x, y) = MapGeometry.CellToPoint(cell);
            return MapGeometry.PointToCell(x + dx, y + dy);
        }

        private static int CycleState(Fighter boss) => Cycle.SingleOrDefault(boss.Buffs.TieneEstado);

        /// <summary>
        /// Five of her turns, each with what it left: the state she holds and how far the player stands.
        /// Between them the player's own turn, which records where it began and walks one cell away.
        /// </summary>
        private static async Task<List<(int State, int Distance)>> FiveTurnsAsync()
        {
            const int bossCell = 300;
            var fight = new FightInstance(1, 1);
            var boss = new Fighter
            {
                Id = -1, TeamId = 1, CellId = bossCell, IsMonster = true, MonsterId = 8378, Level = 200,
                MaxHP = 90000, CurrentHP = 90000, MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6,
            };
            var player = new Fighter
            {
                Id = 10, TeamId = 0, CellId = Beside(bossCell, 5, 0), Level = 200, Breed = 8,
                MaxHP = 50000, CurrentHP = 50000, MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6,
            };
            fight.AddOpponent(boss);
            fight.AddPlayer(player);
            fight.StartFight();
            boss.Conducta = (Behaviour, 1);
            await FightHandler.LanzarLaConductaAsync(null, fight, boss);
            Assert.True(boss.Buffs.TieneEstado(Flujo));

            var seen = new List<(int, int)>();
            for (int turn = 0; seen.Count < 5 && turn < 20; turn++)
            {
                var who = fight.CurrentFighter;
                var before = new HashSet<int>(who.Buffs.Estados);
                FightHandler.TurnStartSweep(fight, who);
                var fell = new HashSet<int>(before.Except(who.Buffs.Estados));
                who.CasillaAlEmpezarTurno = who.CellId;
                await FightHandler.TurnStartHooksAsync(null, fight, who, (who.Id, fell));
                if (who == boss)
                    seen.Add((CycleState(boss), MapGeometry.Distance(boss.CellId, player.CellId)));
                else
                    who.CellId = Beside(who.CellId, 1, 0);
                await FightHandler.EngancheAsync(null, fight, who, EffectEngine.AlAcabarElTurno);
                fight.NextTurn();
            }
            return seen;
        }

        [Fact]
        public async Task Her_turn_starts_walk_the_four_states_round()
        {
            WriteTheClientRows();
            try
            {
                var seen = await FiveTurnsAsync();
                Assert.Equal(new[] { MareaMenguante, Reflejo, Remolino, Flujo, MareaMenguante },
                             seen.Select(s => s.State).ToArray());
            }
            finally { SpellEffects.ForgetWritten(); }
        }

        [Fact]
        public async Task Each_state_moves_the_players_its_own_way()
        {
            WriteTheClientRows();
            try
            {
                var seen = await FiveTurnsAsync();
                string trace = string.Join(" | ", seen.Select(s => $"{s.State}@{s.Distance}"));
                // Wherever the boss plays in the order, the player stands 5 cells off as her first
                // turn starts or 6 after his own step; Flujo pulls 2.
                int first = seen[0].Distance;
                Assert.True(first is 3 or 4, trace);
                // His step (+1), then Marea Menguante pushes 2.
                Assert.Equal(first + 3, seen[1].Distance);
                // His step, then Reflejo sends him back to where his turn began: one cell nearer.
                Assert.Equal(seen[1].Distance, seen[2].Distance);
                // His step, and Remolino moves nobody when he stands alone.
                Assert.Equal(seen[2].Distance + 1, seen[3].Distance);
                // His step, then Flujo pulls 2 again.
                Assert.Equal(seen[3].Distance - 1, seen[4].Distance);
            }
            finally { SpellEffects.ForgetWritten(); }
        }

        /// <summary>
        /// Her hook reads Flujo though it already fell, and once the hooks are done the fight reads
        /// states as they are again.
        /// </summary>
        [Fact]
        public async Task The_hook_reads_the_state_that_fell_and_leaves_no_window_open()
        {
            WriteTheClientRows();
            try
            {
                var fight = new FightInstance(1, 1);
                var boss = new Fighter
                {
                    Id = -1, TeamId = 1, CellId = 300, IsMonster = true, MonsterId = 8378, Level = 200,
                    MaxHP = 90000, CurrentHP = 90000, MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6,
                };
                fight.AddOpponent(boss);
                fight.AddPlayer(new Fighter
                {
                    Id = 10, TeamId = 0, CellId = Beside(300, 5, 0), Level = 200, Breed = 8,
                    MaxHP = 50000, CurrentHP = 50000, MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6,
                });
                fight.StartFight();
                boss.Conducta = (Behaviour, 1);
                await FightHandler.LanzarLaConductaAsync(null, fight, boss);
                boss.Buffs.QuitarEstado(Flujo);

                await FightHandler.TurnStartHooksAsync(null, fight, boss, (boss.Id, new HashSet<int> { Flujo }));
                Assert.True(boss.Buffs.TieneEstado(MareaMenguante));
                Assert.Null(fight.StatesBeforeTheSweep);
            }
            finally { SpellEffects.ForgetWritten(); }
        }
    }
}
