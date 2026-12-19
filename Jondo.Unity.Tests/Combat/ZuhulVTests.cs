using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// Zuhul V, the fight of «La justice est aveugle» (2572, objective 19729), on the client 3.8.2.5
    /// rows of its spells (ZuhulVRows.json, from world.db SpellLevels), written over the test world.
    /// Dofus pour les noobs: the Dard d'Ivoire starts on the left and Zuhul is invulnerable while it
    /// lives; «Rupture Ébène» makes him invulnerable again until both Vestiges ébène fall, and the
    /// Dard is invulnerable and passes its turns meanwhile. The client: his behaviour 33589 (state
    /// 56, 33104 g5) casts 33601, whose «EK» row on the Dard's death takes 56 off (g4); 33184 arms
    /// 33185 each turn, which casts 33186 at his turn end, whose wait 33147 lays 33148 (56 again,
    /// «C,*e56», when he has none; 7390 on the Dard, whose 33600 answers with 56 and a passed turn);
    /// 33148's «EK» rows count the Vestigios (33169) and 33170 g2 ends it (406 on 33148, 7390 off).
    /// Spells that only lay marks, glyphs, looks or summons are left empty: the test world has no
    /// Vestigio templates (8429, 8430), so the two are put on the board by hand.
    /// </summary>
    [Collection(WrittenSpellRows.Name)]
    public class ZuhulVTests
    {
        private const int Invulnerable = 56, DardInRupture = 7390, RuptureOn = 7240;
        /// <summary>Zuhul's post and the Dard's left post on their board, 243013122 (npc_fights.json).</summary>
        private const int ZuhulPost = 166, DardLeftPost = 126;
        private const long ZuhulBoard = 243013122;

        /// <summary>The spells the rows below cast that do nothing these tests look at.</summary>
        private static readonly (int Spell, int Grade)[] LeftEmpty =
        {
            (33501, 6), (33501, 7), (33501, 16), (33182, 1), (33352, 1), (33353, 1), (33770, 1), (33304, 1),
            (33292, 1), (33787, 1), (33303, 1), (33303, 2), (33303, 3), (33303, 4), (33303, 5), (33303, 6),
            (33146, 1), (33692, 1), (33402, 7), (33402, 8), (33171, 1), (33172, 1), (33162, 1), (33639, 1),
            (33640, 1), (33357, 2), (33156, 1), (33156, 2),
        };

        private static void WriteRows()
        {
            string path = Path.Combine(System.AppContext.BaseDirectory, "Combat", "ZuhulVRows.json");
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            foreach (var row in doc.RootElement.EnumerateObject())
            {
                var key = row.Name.Split(':');
                SpellEffects.Write(int.Parse(key[0]), int.Parse(key[1]), row.Value.GetRawText());
            }
            foreach (var (spell, grade) in LeftEmpty) SpellEffects.Write(spell, grade, "[]");
        }

        private static Fighter Monster(long id, int cell, int template, int life) => new()
        {
            Id = id, TeamId = 1, CellId = cell, IsMonster = true, MonsterId = template, Level = 40,
            MaxHP = life, CurrentHP = life, MaxAP = 11, CurrentAP = 11, MaxMP = 0, CurrentMP = 0,
        };

        private static readonly SpellEffect Huge = new()
        {
            EffectId = 97, EffectUid = 900201, DiceNum = 90000, DiceSide = 90000, Element = 1, TargetMask = "A",
        };

        private static readonly SpellEffect Hundred = new()
        {
            EffectId = 97, EffectUid = 900202, DiceNum = 100, DiceSide = 100, Element = 1, TargetMask = "A",
        };

        /// <summary>The 2572 row's fight: Zuhul g5 on his post, the Dard g1 on its left post, a player.</summary>
        private static async Task<(FightInstance Fight, Fighter Zuhul, Fighter Dard, Fighter Player)> StartAsync()
        {
            var fight = new FightInstance(1, 243017222, ZuhulBoard);
            var zuhul = Monster(-2, ZuhulPost, 8427, 3600);
            var dard = Monster(-3, DardLeftPost, 8431, 1000);
            var player = new Fighter
            {
                Id = 10, TeamId = 0, CellId = 300, Level = 200, Breed = 8,
                MaxHP = 50000, CurrentHP = 50000, MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6,
            };
            fight.AddPlayer(player); fight.AddOpponent(zuhul); fight.AddOpponent(dard);
            fight.StartFight();
            zuhul.Conducta = (33589, 1);
            dard.Conducta = (33282, 1);
            await FightHandler.LanzarLaConductaAsync(null, fight, zuhul);
            await FightHandler.LanzarLaConductaAsync(null, fight, dard);
            return (fight, zuhul, dard, player);
        }

        /// <summary>Turns played as the fight plays them, nobody acting, until <paramref name="round"/> is over.</summary>
        private static async Task PlayThroughAsync(FightInstance fight, int round)
        {
            for (int turn = 0; fight.RoundNumber <= round && turn < 80; turn++)
            {
                var who = fight.CurrentFighter;
                await FightHandler.ApplyDuePendingAsync(null, fight);
                var before = new HashSet<int>(who.Buffs.Estados);
                FightHandler.TurnStartSweep(fight, who);
                var fell = new HashSet<int>(before.Except(who.Buffs.Estados));
                await FightHandler.TurnStartHooksAsync(null, fight, who, (who.Id, fell));
                await FightHandler.EngancheAsync(null, fight, who, EffectEngine.AlAcabarElTurno);
                fight.NextTurn();
            }
        }

        private static Task KillAsync(FightInstance fight, Fighter by, Fighter who)
            => FightHandler.HurtAsync(null, fight, by, 1, 1, who, who.CellId, tirada: new[] { Huge });

        /// <summary>
        /// The Dard starts on the left post, 126 (npc_fights.json: the two 2572 rows and the summit's):
        /// one of the three cells its Túnel takes it to (33261 g1), in the middle of the body its
        /// behaviour lays round it (33282 -> 33291 g1 -> 2191 on 140, 113, 154, 141 and 127; the row
        /// on 126 itself is the client's only, m_flags 16), and a blow on one of them hits the Dard.
        /// The rows no longer flag it «offBoard»: on its fights' real board, «Zuhul's Terrace»
        /// (243013122), the three posts and all their body cells are ground, where the terraces'
        /// hidden map 243019270 used before had none of them.
        /// </summary>
        [Fact]
        public async Task The_dard_stands_on_its_left_post_and_is_hit_through_its_body()
        {
            WriteRows();
            try
            {
                var posts = SpellEffects.De(33261, 1).Where(r => r.EffectId == 2960).SelectMany(r => r.CeldasFijas).ToList();
                Assert.Equal(new[] { 518, 545, DardLeftPost }, posts);
                var leftBody = SpellEffects.De(33291, 1).Where(r => r.EffectId == 2960).SelectMany(r => r.CeldasFijas).ToList();
                Assert.Equal(new[] { 140, 113, 154, 141, 127 }, leftBody);

                using var doc = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile(NpcFights.AuthoredFile)));
                var dards = doc.RootElement.GetProperty("fights").EnumerateArray()
                    .Where(r => r.TryGetProperty("monsters", out _))
                    .SelectMany(r => r.GetProperty("monsters").EnumerateArray())
                    .Where(m => m.GetProperty("monster").GetInt32() == 8431).ToList();
                Assert.Equal(3, dards.Count);
                Assert.All(dards, m =>
                {
                    Assert.Equal(DardLeftPost, m.GetProperty("cell").GetInt32());
                    Assert.False(m.TryGetProperty("offBoard", out var off) && off.GetBoolean());
                });

                var (fight, _, dard, player) = await StartAsync();
                Assert.Equal(leftBody.OrderBy(c => c), dard.ExtraCells.OrderBy(c => c));
                int before = dard.CurrentHP;
                await FightHandler.HurtAsync(null, fight, player, 1, 1, null, 154, tirada: new[] { Hundred });
                Assert.True(dard.CurrentHP < before);
            }
            finally { SpellEffects.ForgetWritten(); }
        }

        /// <summary>Zuhul starts invulnerable (33589, 33104 g5) and is no longer once the Dard falls (33601).</summary>
        [Fact]
        public async Task The_dard_s_fall_lifts_zuhul_s_invulnerability()
        {
            WriteRows();
            try
            {
                var (fight, zuhul, dard, player) = await StartAsync();
                Assert.True(zuhul.Buffs.TieneEstado(Invulnerable));
                await KillAsync(fight, player, dard);
                Assert.False(dard.IsAlive);
                Assert.False(zuhul.Buffs.TieneEstado(Invulnerable));
            }
            finally { SpellEffects.ForgetWritten(); }
        }

        /// <summary>
        /// The Ruptura Ébano comes by itself from his behaviour's turn-end hook and holds until both
        /// Vestigios fall, however many rounds later: with the Dard dead, Zuhul is invulnerable again
        /// (33148 «C,*e56») and is not once they are; with the Dard alive, it is the Dard that is
        /// invulnerable meanwhile (7390 -> 33600) and Zuhul keeps the 56 the Dard gives him. Before,
        /// 33148's «EK» rows were armed for the round after only (the turn-end hook that leads to
        /// them, 33185, is re-armed every turn and was not taken for the behaviour), the Vestigios
        /// died later, and the fight could not be won.
        /// </summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task The_ruptura_ebano_holds_until_both_vestigios_fall(bool dardDead)
        {
            WriteRows();
            try
            {
                var (fight, zuhul, dard, player) = await StartAsync();
                if (dardDead) await KillAsync(fight, player, dard);

                for (int round = 1; round <= 5 && !zuhul.Buffs.TieneEstado(RuptureOn); round++)
                    await PlayThroughAsync(fight, round);
                Assert.True(zuhul.Buffs.TieneEstado(RuptureOn));
                Assert.True(zuhul.Buffs.TieneEstado(Invulnerable));
                if (!dardDead)
                {
                    Assert.True(dard.Buffs.TieneEstado(DardInRupture));
                    Assert.True(dard.Buffs.TieneEstado(Invulnerable));
                }

                // The Vestigios fell in rounds 6 and 7 in the live fight.
                await PlayThroughAsync(fight, 6);
                var left = Monster(-7, 270, 8429, 730);
                var right = Monster(-8, 415, 8430, 730);
                fight.Invocar(left, zuhul);
                fight.Invocar(right, zuhul);
                await KillAsync(fight, player, left);
                Assert.True(zuhul.Buffs.TieneEstado(Invulnerable));
                await PlayThroughAsync(fight, 7);
                await KillAsync(fight, player, right);

                Assert.False(zuhul.Buffs.TieneEstado(RuptureOn));
                Assert.Equal(!dardDead, zuhul.Buffs.TieneEstado(Invulnerable));
                if (!dardDead)
                {
                    Assert.False(dard.Buffs.TieneEstado(DardInRupture));
                    Assert.False(dard.Buffs.TieneEstado(Invulnerable));
                    await KillAsync(fight, player, dard);
                    Assert.False(zuhul.Buffs.TieneEstado(Invulnerable));
                }
            }
            finally { SpellEffects.ForgetWritten(); }
        }
    }
}
