using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// The fight's scene as the holder of counters, and the Source dungeon that counts on it: the
    /// Archivos de la Corteza (client 3.8: dungeons 215 and 216, monsters 8417-8420, boss 8421).
    /// Its Mandragons count their forms (states 7321-7324) on the scene (counters 33571 and
    /// 33574-33576, moved under EON/EOFF of each form, opened by nothing), the boss copies one of
    /// the forms present at his turn start (33645, «Sce,Ct>0») and his Polymorphose (32989/33750)
    /// hits only in a form; two Mandragons sharing a form cast the Syncrise (33577, «Sce,Ct>1»),
    /// whose blow lifts the normal mode's invulnerability (56) and changes the caster's form.
    /// The dungeon's tests need the 3.8 world and pass over the 3.6 one; the scene's own run on both.
    /// </summary>
    [Collection("MapManager")]
    public class ArchivesOfBarkTests
    {
        private const int Boss = 8421, Lagartocon = 8417, Arraigon = 8418, Coniferoz = 8419, Cortezon = 8420;
        private const int Invulnerable = 56, SyncriseWindow = 7368;
        private static readonly int[] Forms = [7321, 7322, 7323, 7324];
        private static readonly int[] FormCounters = [33571, 33574, 33575, 33576];

        private static bool The38World => SpellEffects.De(33392, 1).Any() && SpellEffects.De(33577, 1).Any();

        private static Fighter Monster(long id, int monster, int cell) => new()
        {
            Id = id, TeamId = 1, CellId = cell, IsMonster = true, MonsterId = monster, Level = 200,
            MaxHP = 9000, CurrentHP = 9000, MaxAP = 12, CurrentAP = 12, MaxMP = 5, CurrentMP = 5,
        };

        private static Fighter Player(int cell) => new()
        {
            Id = 10, TeamId = 0, CellId = cell, MaxHP = 50000, CurrentHP = 50000, Level = 200,
            MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6, Breed = 8,
        };

        /// <summary>The boss room of the normal mode with its behaviours cast, as the fight starts them.</summary>
        private static async Task<(FightInstance Fight, Fighter Player, Fighter Boss, Fighter[] Monsters)> BossRoomAsync(
            params (int Monster, int Cell)[] monsters)
        {
            var player = Player(407);
            var boss = Monster(-1, Boss, 313);
            var them = monsters.Select((m, i) => Monster(-2 - i, m.Monster, m.Cell)).ToArray();
            var fight = new FightInstance(990_008_421, 246155264, 246155268);
            fight.AddPlayer(player);
            fight.AddOpponent(boss);
            foreach (var m in them) fight.AddOpponent(m);
            fight.StartFight();
            boss.Conducta = (33392, 1);
            foreach (var m in them) m.Conducta = (33390, 1);
            foreach (var f in fight.Rojo.ToList()) await FightHandler.LanzarLaConductaAsync(null, fight, f);
            return (fight, player, boss, them);
        }

        private static int CounterOnTheScene(FightInstance fight, int counter)
            => Counters.Of(fight.SceneStandIn.Buffs, counter, fight.RoundNumber) ?? 0;

        [Fact]
        public async Task Every_form_counts_once_on_the_scene()
        {
            if (!The38World) return;
            var (fight, _, _, monsters) = await BossRoomAsync((Lagartocon, 340), (Arraigon, 342), (Coniferoz, 369), (Cortezon, 371));

            Assert.NotNull(fight.SceneStandIn);
            Assert.True(fight.SceneStandIn.IsMonster);
            for (int i = 0; i < Forms.Length; i++)
            {
                Assert.Contains(Forms[i], monsters[i].Buffs.Estados);
                // Once: the form spell takes the form off and puts it back, and both count.
                Assert.Equal(1, CounterOnTheScene(fight, FormCounters[i]));
            }
            // The normal mode starts every Mandragon invulnerable (33429 grade 1, «950 56 on c,e7310»).
            Assert.All(fight.Rojo, m => Assert.Contains(Invulnerable, m.Buffs.Estados));
        }

        /// <param name="first">The die of his first pick (33645 grade 1: four rows of 25%, one per form).</param>
        /// <param name="second">The die of his second: grade 1 casts itself again «on c,e7404», which its own
        /// cast still reads as not put, so he picks twice; the second pick is the form he keeps.</param>
        [Theory]
        [InlineData(0.1, 0.1, 7321)]
        [InlineData(0.3, 0.3, 7322)]
        [InlineData(0.6, 0.6, 7323)]
        [InlineData(0.9, 0.9, 7324)]
        [InlineData(0.1, 0.9, 7324)]
        [InlineData(0.6, 0.3, 7322)]
        public async Task The_boss_takes_a_form_present_at_his_turn_start_and_his_polymorphose_hits(double first, double second, int form)
        {
            if (!The38World) return;
            var (fight, player, boss, _) = await BossRoomAsync((Lagartocon, 340), (Arraigon, 342), (Coniferoz, 369), (Cortezon, 371));
            Assert.Empty(Forms.Intersect(boss.Buffs.Estados));
            Assert.DoesNotContain(EffectEngine.Golpes(fight, boss, 32989, 1, player, player.CellId), b => b.Sobre == player);

            var dice = new System.Collections.Generic.Queue<double>([first, second]);
            EffectEngine.DadoDelSorteo = () => dice.Count > 0 ? dice.Dequeue() : second;
            try { await FightHandler.EngancheAsync(null, fight, boss, EffectEngine.AlEmpezarElTurno); }
            finally { EffectEngine.DadoDelSorteoPorDefecto(); }

            Assert.Equal([form], Forms.Intersect(boss.Buffs.Estados));
            // Each form counts its Mandragon, and his own counts him too: picked twice, the
            // first one's taken back as it was put.
            for (int i = 0; i < Forms.Length; i++)
                Assert.Equal(Forms[i] == form ? 2 : 1, CounterOnTheScene(fight, FormCounters[i]));

            var blows = EffectEngine.Golpes(fight, boss, 32989, 1, player, player.CellId).Where(b => b.Sobre == player).ToList();
            var row = SpellEffects.De(32989, 1).Single(r => r.TargetMask.Contains("*E" + form));
            Assert.Single(blows);
            Assert.Equal(row.EffectId, blows[0].Efecto.EffectId);
        }

        [Fact]
        public async Task A_syncrise_that_hits_lifts_the_monsters_invulnerability_and_moves_it_to_the_next_form()
        {
            if (!The38World) return;
            // Two Lagartocones share their form: the first to start his turn casts the Syncrise.
            var (fight, player, _, monsters) = await BossRoomAsync((Lagartocon, 340), (Lagartocon, 342));
            var first = monsters[0];
            Assert.Equal(2, CounterOnTheScene(fight, 33571));
            Assert.Contains(Invulnerable, first.Buffs.Estados);

            await FightHandler.EngancheAsync(null, fight, first, EffectEngine.AlEmpezarElTurno);

            // His blow on the player (33423 grade 6, «951 56 on C,E56», «950 7368 on C,E56»)...
            Assert.DoesNotContain(Invulnerable, first.Buffs.Estados);
            Assert.Contains(SyncriseWindow, first.Buffs.Estados);
            // ... and his next form (33409: from 7321 to 7323), counted on the scene.
            Assert.DoesNotContain(7321, first.Buffs.Estados);
            Assert.Contains(7323, first.Buffs.Estados);
            Assert.Equal(1, CounterOnTheScene(fight, 33571));
            Assert.Equal(1, CounterOnTheScene(fight, 33575));
            // The other one keeps his.
            Assert.Contains(Invulnerable, monsters[1].Buffs.Estados);
            Assert.True(player.IsAlive);
        }

        // ─── The scene's counters, on written spells: both worlds ─────────────────────────────

        private const int Mover = 990_421_001, Counter = 990_421_002, StatesOnly = 990_421_003;

        private static string Row(int uid, int effect, string mask, int dice, int side, int value, int duration = 0)
            => "{\"effectUid\":" + uid + ",\"effectId\":" + effect + ",\"order\":0,\"targetMask\":\"" + mask
               + "\",\"triggers\":\"I\",\"effectElement\":-1,\"diceNum\":" + dice + ",\"diceSide\":" + side
               + ",\"value\":" + value + ",\"duration\":" + duration + ",\"dispellable\":1"
               + ",\"zoneDescr\":{\"shape\":65,\"param1\":1}}";

        private static void WriteTheSpells()
        {
            // Moves the counter up on the scene; its own opening (4070 «start 0, top 20») is cast by nothing.
            SpellEffects.Write(Mover, 1, "[" + Row(990_421_011, Counters.Add, "Sce", Counter, 0, 1) + "]");
            SpellEffects.Write(Counter, 1, "[" + Row(990_421_021, Counters.Open, "Sce", 0, 0, 20, -1) + "]");
            SpellEffects.Write(StatesOnly, 1, "[" + Row(990_421_031, 950, "Sce", 0, 0, 990_421, -1) + "]");
        }

        private static (FightInstance Fight, Fighter[] Monsters) ThreeMonsters()
        {
            var fight = new FightInstance(990_421, 990_421_000);
            var player = Player(100);
            var monsters = new[] { Monster(-1, 1, 200), Monster(-2, 2, 230), Monster(-3, 3, 260) };
            fight.AddPlayer(player);
            foreach (var m in monsters) fight.AddOpponent(m);
            return (fight, monsters);
        }

        [Fact]
        public void A_counter_moved_on_the_scene_opens_on_its_first_move_and_somebody_stands_for_the_scene()
        {
            WriteTheSpells();
            try
            {
                var (fight, monsters) = ThreeMonsters();
                // A state on the scene names nobody in a fight no script set a stand-in for.
                EffectEngine.Resolver(fight, monsters[1], StatesOnly, 1, monsters[1], EffectEngine.AlLanzar, fight.RoundNumber);
                Assert.Null(fight.SceneStandIn);

                EffectEngine.Resolver(fight, monsters[1], Mover, 1, monsters[1], EffectEngine.AlLanzar, fight.RoundNumber);
                Assert.Equal(monsters[0], fight.SceneStandIn);
                Assert.Equal(1, Counters.Of(monsters[0].Buffs, Counter, fight.RoundNumber));
                var opened = Counters.Opened(monsters[0].Buffs, Counter, fight.RoundNumber);
                Assert.NotNull(opened);
                Assert.Equal(20, opened.Valor);

                EffectEngine.Resolver(fight, monsters[2], Mover, 1, monsters[2], EffectEngine.AlLanzar, fight.RoundNumber);
                Assert.Equal(2, Counters.Of(monsters[0].Buffs, Counter, fight.RoundNumber));
                Assert.Null(Counters.Of(monsters[2].Buffs, Counter, fight.RoundNumber));
            }
            finally { SpellEffects.ForgetWritten(); }
        }

        [Fact]
        public async Task The_scenes_counters_outlive_who_moved_them_and_go_on_to_the_next_stand_in()
        {
            WriteTheSpells();
            try
            {
                var (fight, monsters) = ThreeMonsters();
                EffectEngine.Resolver(fight, monsters[1], Mover, 1, monsters[1], EffectEngine.AlLanzar, fight.RoundNumber);
                EffectEngine.Resolver(fight, monsters[2], Mover, 1, monsters[2], EffectEngine.AlLanzar, fight.RoundNumber);
                Assert.Equal(monsters[0], fight.SceneStandIn);

                // The last to move it falls: the count is the scene's, not his.
                monsters[2].CurrentHP = 0;
                await FightHandler.CaenSusInvocadosAsync(null, fight, monsters[2]);
                Assert.Equal(2, Counters.Of(monsters[0].Buffs, Counter, fight.RoundNumber));

                // The stand-in falls: the scene and its count go on to the next one standing.
                monsters[0].CurrentHP = 0;
                await FightHandler.CaenSusInvocadosAsync(null, fight, monsters[0]);
                Assert.Equal(monsters[1], fight.SceneStandIn);
                Assert.Equal(2, Counters.Of(monsters[1].Buffs, Counter, fight.RoundNumber));
                Assert.Equal(20, Counters.Opened(monsters[1].Buffs, Counter, fight.RoundNumber).Valor);

                // And the next move counts from there.
                EffectEngine.Resolver(fight, monsters[1], Mover, 1, monsters[1], EffectEngine.AlLanzar, fight.RoundNumber);
                Assert.Equal(3, Counters.Of(monsters[1].Buffs, Counter, fight.RoundNumber));
            }
            finally { SpellEffects.ForgetWritten(); }
        }

        [Fact]
        public async Task A_counter_opened_on_the_scene_is_the_scenes_and_outlives_who_opened_it()
        {
            WriteTheSpells();
            try
            {
                var (fight, monsters) = ThreeMonsters();
                // Opened by a monster with a row a dispel takes («dispellable» 1), then moved by him.
                EffectEngine.Resolver(fight, monsters[1], Counter, 1, monsters[1], EffectEngine.AlLanzar, fight.RoundNumber);
                EffectEngine.Resolver(fight, monsters[1], Mover, 1, monsters[1], EffectEngine.AlLanzar, fight.RoundNumber);
                Assert.Equal(monsters[0], fight.SceneStandIn);
                Assert.Equal(1, Counters.Of(monsters[0].Buffs, Counter, fight.RoundNumber));
                Assert.All(monsters[0].Buffs.Puestos.Where(b => b.HechizoOrigen == Counter || Counters.IsTheSum(b, Counter)),
                           b => Assert.Equal(monsters[0].Id, b.Quien));

                // He falls: what he opened and moved is the scene's, and stays.
                monsters[1].CurrentHP = 0;
                await FightHandler.CaenSusInvocadosAsync(null, fight, monsters[1]);
                Assert.Equal(1, Counters.Of(monsters[0].Buffs, Counter, fight.RoundNumber));
                Assert.Equal(20, Counters.Opened(monsters[0].Buffs, Counter, fight.RoundNumber).Valor);
            }
            finally { SpellEffects.ForgetWritten(); }
        }
    }
}
