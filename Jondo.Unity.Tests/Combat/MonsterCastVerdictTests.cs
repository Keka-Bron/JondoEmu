using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// What the harness reads off a monster's cast (ControlApi.VerifyEffects from endturn), against
    /// what the engine did, on two Source dungeon spells of client 3.8: Tiama's 33367 (water damage
    /// and a pull of 3 on «A», a circle round the aimed cell, in sight of it only) and the
    /// Prismantiques' boss's 33506 (89: 5% of the caster's life; 279: 10% of the life he has lost,
    /// with his state 7181). The engine pulled or rightly did not, and hit; the harness said
    /// "missing" and "no-rule". The rows are the client's, written over the test world.
    /// </summary>
    [Collection(WrittenSpellRows.Name)]
    public sealed class MonsterCastVerdictTests
    {
        private const int Pull = 33367, Share = 33506, LightAura = 7181;

        private const string S33367G1 = """
            [{"m_flags":79,"effectUid":435544,"effectId":96,"order":0,"targetMask":"A","duration":0,"dispellable":1,"delay":0,"triggers":"I","effectElement":3,"spellId":33367,"effectTriggerDuration":0,"zoneDescr":{"cellIds":[],"shape":67,"param1":63,"param2":0,"forcedDirection":-1,"includeCarried":0,"onlyAffectIfInSightLine":1},"value":0,"diceNum":50,"diceSide":0},
             {"m_flags":79,"effectUid":431014,"effectId":6,"order":1,"targetMask":"A","duration":0,"dispellable":1,"delay":0,"triggers":"I","effectElement":-1,"spellId":33367,"effectTriggerDuration":0,"zoneDescr":{"cellIds":[],"shape":67,"param1":63,"param2":0,"forcedDirection":-1,"includeCarried":0,"onlyAffectIfInSightLine":1},"value":0,"diceNum":3,"diceSide":0}]
            """;

        private const string S33506G1 = """
            [{"m_flags":79,"effectUid":433528,"effectId":89,"order":0,"targetMask":"A","duration":0,"dispellable":1,"delay":0,"triggers":"I","effectElement":0,"spellId":33506,"effectTriggerDuration":0,"zoneDescr":{"cellIds":[],"shape":80,"param1":1,"param2":0,"forcedDirection":-1,"includeCarried":1,"onlyAffectIfInSightLine":0},"value":0,"diceNum":5,"diceSide":0},
             {"m_flags":79,"effectUid":433529,"effectId":279,"order":1,"targetMask":"A,*E7181","duration":0,"dispellable":1,"delay":0,"triggers":"I","effectElement":0,"spellId":33506,"effectTriggerDuration":0,"zoneDescr":{"cellIds":[],"shape":80,"param1":1,"param2":0,"forcedDirection":-1,"includeCarried":1,"onlyAffectIfInSightLine":0},"value":0,"diceNum":10,"diceSide":0}]
            """;

        private static int Beside(int cell, int dx, int dy)
        {
            var (x, y) = MapGeometry.CellToPoint(cell);
            return MapGeometry.PointToCell(x + dx, y + dy);
        }

        private static Fighter Monster(long id, int cell) => new()
        {
            Id = id, TeamId = 1, CellId = cell, IsMonster = true, MonsterId = 8378, Level = 200,
            MaxHP = 9000, CurrentHP = 9000, MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6,
        };

        private static Fighter Player(int cell) => new()
        {
            Id = 10, TeamId = 0, CellId = cell, Level = 200, MaxHP = 2000, CurrentHP = 2000,
            MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6,
        };

        /// <summary>The verdict of each effect of the cast, judged with nothing having moved.</summary>
        private static Dictionary<int, string> Verdicts(FightInstance fight, Fighter caster, int spell, int castCell,
                                                       IReadOnlyList<string>? lines = null, long hurt = 0, int lost = 0)
        {
            var before = fight.Todos.ToDictionary(f => f.Id, f => (f.CurrentHP + (f.Id == hurt ? lost : 0), f.CurrentAP, f.CurrentMP,
                                                                   f.CellId, 0, f.IsAlive));
            var statesBefore = fight.Todos.ToDictionary(f => f.Id, f => new HashSet<int>(f.Buffs.Estados));
            var verdicts = ControlApi.VerifyEffects(fight, caster, spell, 1, 1, before, statesBefore,
                                                    new List<(Fighter Who, Buff Row)>(), new List<Glifo>(),
                                                    f => f == caster ? "caster" : f.TeamId == caster.TeamId ? "ally" : "foe",
                                                    lines: lines, castCell: castCell);
            return verdicts.Select(v => (Effect: (int)v.GetType().GetProperty("effect")!.GetValue(v)!,
                                         Verdict: (string)v.GetType().GetProperty("verdict")!.GetValue(v)!))
                           .GroupBy(v => v.Effect).ToDictionary(g => g.Key, g => g.First().Verdict);
        }

        /// <summary>
        /// Aimed at her own cell with the one player beside her: he has nowhere to be pulled to. Her
        /// ally further off had room, and the harness, counting him, called the pull missing.
        /// </summary>
        [Fact]
        public void A_pull_whose_one_foe_stands_against_the_middle_is_blocked()
        {
            SpellEffects.Write(Pull, 1, S33367G1);
            try
            {
                const int at = 300;
                var fight = new FightInstance(1, 1);
                var tiama = Monster(-1, at);
                fight.AddOpponent(tiama);
                fight.AddOpponent(Monster(-2, Beside(at, -4, 0)));
                fight.AddPlayer(Player(Beside(at, 1, 0)));
                Assert.Equal("blocked", Verdicts(fight, tiama, Pull, at)[Jondo.Unity.World.Combat.EffectSupport.Pull]);
            }
            finally { SpellEffects.ForgetWritten(); }
        }

        /// <summary>
        /// The player out of sight of the middle, behind her ally: the zone does not reach him, and
        /// the ally, whom it does not name, does not count either.
        /// </summary>
        [Fact]
        public void A_pull_in_sight_only_does_not_count_a_foe_hidden_from_its_middle()
        {
            SpellEffects.Write(Pull, 1, S33367G1);
            try
            {
                const int at = 300;
                var fight = new FightInstance(1, 1);
                var tiama = Monster(-1, at);
                fight.AddOpponent(tiama);
                fight.AddOpponent(Monster(-2, Beside(at, 2, 0)));
                fight.AddPlayer(Player(Beside(at, 4, 0)));
                Assert.Equal("blocked", Verdicts(fight, tiama, Pull, at)[Jondo.Unity.World.Combat.EffectSupport.Pull]);
            }
            finally { SpellEffects.ForgetWritten(); }
        }

        /// <summary>And a foe in sight with room to come who did not move is still a missing pull.</summary>
        [Fact]
        public void A_pull_that_could_have_moved_its_foe_is_still_missing()
        {
            SpellEffects.Write(Pull, 1, S33367G1);
            try
            {
                const int at = 300;
                var fight = new FightInstance(1, 1);
                var tiama = Monster(-1, at);
                fight.AddOpponent(tiama);
                fight.AddPlayer(Player(Beside(at, 4, 0)));
                Assert.Equal("missing", Verdicts(fight, tiama, Pull, at)[Jondo.Unity.World.Combat.EffectSupport.Pull]);
            }
            finally { SpellEffects.ForgetWritten(); }
        }

        /// <summary>
        /// 89 hits for a share of the caster's life: a hit that took life is applied, not a rule the
        /// harness lacks. Its 279 asks the caster's 7181 (*E7181): without it, conditional.
        /// </summary>
        [Fact]
        public void A_blow_for_a_share_of_the_casters_life_is_judged_as_damage()
        {
            SpellEffects.Write(Share, 1, S33506G1);
            try
            {
                var fight = new FightInstance(1, 1);
                var boss = Monster(-1, 300);
                var player = Player(Beside(300, 1, 0));
                fight.AddOpponent(boss);
                fight.AddPlayer(player);
                var verdicts = Verdicts(fight, boss, Share, player.CellId, hurt: player.Id, lost: 450);
                Assert.Equal("applied", verdicts[89]);
                Assert.Equal("conditional", verdicts[279]);

                boss.Buffs.PonerEstado(LightAura);
                Assert.Equal("applied", Verdicts(fight, boss, Share, player.CellId, hurt: player.Id, lost: 450)[279]);
            }
            finally { SpellEffects.ForgetWritten(); }
        }

        /// <summary>
        /// A monster's cast runs on no request of the harness: the lines it writes are collected in
        /// its own flow (ConsoleLogBuffer.CollectInto, around FightHandler's watched cast) and handed
        /// to the verdicts, and none from a flow started outside it.
        /// </summary>
        [Fact]
        public async Task The_lines_of_a_flow_are_collected_in_that_flow_alone()
        {
            var into = new List<string>();
            var go = new TaskCompletionSource();
            var elsewhere = Task.Run(async () => { await go.Task; ConsoleLogBuffer.Collect("elsewhere"); });
            ConsoleLogBuffer.Collect("before");
            using (ConsoleLogBuffer.CollectInto(into))
            {
                ConsoleLogBuffer.Collect("cast");
                await Task.Run(async () => { await Task.Yield(); ConsoleLogBuffer.Collect("its hook"); });
                go.SetResult();
                await elsewhere;
            }
            ConsoleLogBuffer.Collect("after");
            Assert.Equal(new[] { "cast", "its hook" }, into);
        }
    }
}
