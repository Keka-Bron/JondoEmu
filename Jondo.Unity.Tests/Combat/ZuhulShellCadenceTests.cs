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
    /// Zuhul's shell (client 3.8, quest version 2: behaviour 33121): his hook at every turn start
    /// casts 33123, whose «C,e7396» queues 33089 for his next turn; 33089 shuts a character in
    /// (1160 33090) and puts 7396, the hidden «forbidden» flag, on him for one turn (version 2,
    /// «*E7223»). The guide of «Un vent de liberté»: Encoquillé on round 2, then every 3 turns.
    /// The flag falls at the turn start after it was put, and the hook of that same start reads it
    /// (FightHandler.TurnStartHooksAsync): read as gone, the shell came every 2 turns. The rows
    /// are the client's, written over the test world; what 33090 does is left out.
    /// </summary>
    [Collection(WrittenSpellRows.Name)]
    public class ZuhulShellCadenceTests
    {
        private const int Behaviour = 33121, Hook = 33123, Shell = 33089, Forbidden = 7396, VersionTwo = 7223;

        private const string S33121G1 = """
            [{"m_flags":64,"effectUid":428162,"effectId":950,"order":0,"targetMask":"C","duration":1,"dispellable":3,"delay":0,"triggers":"I","effectElement":-1,"spellId":33121,"effectTriggerDuration":0,"zoneDescr":{"cellIds":[],"shape":80,"param1":1,"param2":0,"forcedDirection":-1,"includeCarried":1,"onlyAffectIfInSightLine":0},"value":7236,"diceNum":0,"diceSide":0},
             {"m_flags":64,"effectUid":427992,"effectId":792,"order":1,"targetMask":"C","duration":0,"dispellable":3,"delay":0,"triggers":"TB","effectElement":-1,"spellId":33121,"effectTriggerDuration":63,"zoneDescr":{"cellIds":[],"shape":80,"param1":1,"param2":0,"forcedDirection":-1,"includeCarried":1,"onlyAffectIfInSightLine":0},"value":0,"diceNum":33123,"diceSide":1}]
            """;

        private const string S33123G1 = """
            [{"m_flags":0,"effectUid":427994,"effectId":792,"order":0,"targetMask":"C,e7237,at","duration":0,"dispellable":3,"delay":0,"triggers":"TE","effectElement":-1,"spellId":33123,"effectTriggerDuration":1,"zoneDescr":{"cellIds":[],"shape":80,"param1":1,"param2":0,"forcedDirection":-1,"includeCarried":1,"onlyAffectIfInSightLine":0},"value":999,"diceNum":33123,"diceSide":2},
             {"m_flags":0,"effectUid":428161,"effectId":792,"order":1,"targetMask":"C,e7236,at","duration":0,"dispellable":3,"delay":0,"triggers":"TE","effectElement":-1,"spellId":33123,"effectTriggerDuration":1,"zoneDescr":{"cellIds":[],"shape":80,"param1":1,"param2":0,"forcedDirection":-1,"includeCarried":1,"onlyAffectIfInSightLine":0},"value":999,"diceNum":33103,"diceSide":1},
             {"m_flags":0,"effectUid":435056,"effectId":792,"order":2,"targetMask":"C,e7396","duration":0,"dispellable":1,"delay":1,"triggers":"I","effectElement":-1,"spellId":33123,"effectTriggerDuration":0,"zoneDescr":{"cellIds":[],"shape":80,"param1":1,"param2":0,"forcedDirection":-1,"includeCarried":1,"onlyAffectIfInSightLine":0},"value":999,"diceNum":33089,"diceSide":1}]
            """;

        private const string S33089G1 = """
            [{"m_flags":0,"effectUid":427757,"effectId":1160,"order":0,"targetMask":"H,e7234,e7226","duration":0,"dispellable":3,"delay":0,"triggers":"I","effectElement":-1,"spellId":33089,"effectTriggerDuration":0,"zoneDescr":{"cellIds":[],"shape":67,"param1":63,"param2":0,"forcedDirection":-1,"includeCarried":0,"onlyAffectIfInSightLine":0},"value":1,"diceNum":33090,"diceSide":1},
             {"m_flags":0,"effectUid":434838,"effectId":950,"order":1,"targetMask":"C,*e7306,*e7223","duration":2,"dispellable":1,"delay":0,"triggers":"I","effectElement":-1,"spellId":33089,"effectTriggerDuration":0,"zoneDescr":{"cellIds":[],"shape":80,"param1":1,"param2":0,"forcedDirection":-1,"includeCarried":1,"onlyAffectIfInSightLine":0},"value":7396,"diceNum":0,"diceSide":0},
             {"m_flags":0,"effectUid":435472,"effectId":950,"order":2,"targetMask":"C,*e7306,*E7223","duration":1,"dispellable":1,"delay":0,"triggers":"I","effectElement":-1,"spellId":33089,"effectTriggerDuration":0,"zoneDescr":{"cellIds":[],"shape":80,"param1":1,"param2":0,"forcedDirection":-1,"includeCarried":1,"onlyAffectIfInSightLine":0},"value":7396,"diceNum":0,"diceSide":0}]
            """;
        /// <summary>
        /// With the flag that fell read at the hook, rounds 2, 5 and 8 - the guide's. Read as gone, as
        /// the hooks did before, every other round (2, 4, 6, 8: a live fight's «fires in round 4»).
        /// </summary>
        [Theory]
        [InlineData(true, new[] { 2, 5, 8 })]
        [InlineData(false, new[] { 2, 4, 6, 8 })]
        public async Task The_shell_cadence_follows_the_flag_its_hook_reads(bool hookReadsTheFallenFlag, int[] expected)
        {
            SpellEffects.Write(Behaviour, 1, S33121G1);
            SpellEffects.Write(Hook, 1, S33123G1);
            SpellEffects.Write(Hook, 2, "[]");
            SpellEffects.Write(33103, 1, "[]");
            SpellEffects.Write(Shell, 1, S33089G1);
            SpellEffects.Write(33090, 1, "[]");
            try
            {
                var fight = new FightInstance(1, 1);
                var zuhul = new Fighter
                {
                    Id = -1, TeamId = 1, CellId = 153, IsMonster = true, MonsterId = 8427, Level = 200,
                    MaxHP = 90000, CurrentHP = 90000, MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6,
                };
                var player = new Fighter
                {
                    Id = 10, TeamId = 0, CellId = 300, Level = 200, Breed = 8,
                    MaxHP = 50000, CurrentHP = 50000, MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6,
                };
                fight.AddOpponent(zuhul);
                fight.AddPlayer(player);
                fight.StartFight();
                zuhul.Buffs.PonerEstado(VersionTwo);
                zuhul.Conducta = (Behaviour, 1);
                await FightHandler.LanzarLaConductaAsync(null, fight, zuhul);

                var shellRounds = new List<int>();
                for (int turn = 0; fight.RoundNumber <= 9 && turn < 40; turn++)
                {
                    var who = fight.CurrentFighter;
                    var flags = zuhul.Buffs.Puestos.Where(r => r.Estado == Forbidden).Select(r => r.Numero).ToHashSet();
                    await FightHandler.ApplyDuePendingAsync(null, fight);
                    var before = new HashSet<int>(who.Buffs.Estados);
                    FightHandler.TurnStartSweep(fight, who);
                    var fell = new HashSet<int>(before.Except(who.Buffs.Estados));
                    await FightHandler.TurnStartHooksAsync(null, fight, who, (who.Id, hookReadsTheFallenFlag ? fell : new HashSet<int>()));
                    if (who == zuhul && zuhul.Buffs.Puestos.Any(r => r.Estado == Forbidden && !flags.Contains(r.Numero)))
                        shellRounds.Add(fight.RoundNumber);
                    await FightHandler.EngancheAsync(null, fight, who, EffectEngine.AlAcabarElTurno);
                    fight.NextTurn();
                }
                Assert.Equal(expected, shellRounds.ToArray());
            }
            finally { SpellEffects.ForgetWritten(); }
        }
    }
}
