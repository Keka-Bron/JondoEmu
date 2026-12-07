using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// Kordis (2822), the boss of «¿Monstruo o planta?» (603). His behaviour, Luz Negra (2424),
    /// makes him invulnerable (56) and heavy (63) for good. Dofus pour les noobs: summon at the
    /// first turn, Carnivora (1961) kills the summon and puts him in his glyph phase (64) for four
    /// turns, and its last glyph, Luz Blanca (1958), takes the invulnerability off him when he is
    /// pushed into it. His Rayo cycle (Alfa 1963, then Beta 1967, Gamma 1971, Delta 1975, Omega
    /// 1979) moves on only through the states 70-72 that the radiation's third hop gives him.
    /// </summary>
    [Collection("MapManager")]
    public class KordisTests
    {
        private const int Kordis = 2822, Grade = 6, Carnivora = 1961, Alfa = 1963, Beta = 70;
        private static readonly int[] HisSpells =
            { 1946, 1948, 1950, 1952, 1954, 1956, 1958, 1960, 1961, 1962, 1963, 1967, 1971, 1975, 1979, 1980, 1981 };

        private static Fighter Player(long id, int cell) => new Fighter
        {
            Id = id, Name = "P" + id, TeamId = 0, CellId = cell, Level = 200, MaxHP = 50000, CurrentHP = 50000,
            MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6, Breed = 8,
        };

        private static Fighter Boss(int cell)
        {
            var kordis = new Fighter
            {
                Id = -1, Name = "Kordis", IsMonster = true, TeamId = 1, CellId = cell, Level = 1000, MonsterId = Kordis,
                MaxHP = 20000, CurrentHP = 20000, MaxAP = 11, CurrentAP = 11, MaxMP = 5, CurrentMP = 5,
            };
            foreach (int spell in HisSpells) { kordis.SpellIds.Add(spell); kordis.SpellGrades[spell] = Grade; }
            return kordis;
        }

        private static int CellAt(int from, int distance, System.Func<int, bool> also = null)
            => Enumerable.Range(0, MapGeometry.MaxCells).First(c => MapGeometry.Distance(from, c) == distance && (also == null || also(c)));

        private static async Task<MonsterTactics.Action> HisFirstChoice(bool withSummon)
        {
            const int kordisCell = 300;
            int playerCell = CellAt(kordisCell, 5);
            int summonCell = CellAt(kordisCell, 3, c => MapGeometry.Distance(playerCell, c) == 2);
            var fight = new FightInstance(1, 990_002_822);
            var kordis = Boss(kordisCell);
            var player = Player(9_970_801, playerCell);
            fight.AddPlayer(player); fight.AddMonster(kordis);
            if (withSummon)
                fight.AddPlayer(new Fighter
                {
                    Id = -50, Name = "S", TeamId = 0, CellId = summonCell, IsMonster = true, MonsterId = 116, Level = 100,
                    MaxHP = 500, CurrentHP = 500, MaxAP = 6, CurrentAP = 6, MaxMP = 3, CurrentMP = 3, Invocador = player.Id,
                });
            fight.StartFight();
            kordis.Conducta = (2424, 1);
            await FightHandler.LanzarLaConductaAsync(null, fight, kordis);
            Assert.True(kordis.Buffs.TieneEstado(56));
            var usable = FightHandler.TacticsOf(kordis).Where(s => SpellCriteria.Allows(kordis, s.Id, s.Grade)).ToList();
            Assert.Contains(usable, s => s.Id == Carnivora);
            return MonsterTactics.Next(FightHandler.BoardOf(fight), kordis, usable);
        }

        [Fact]
        public void Carnivora_is_weighed_as_the_kill_it_is()
            => Assert.True(FightHandler.KillsEnemiesOnly(Carnivora, Grade));

        [Fact]
        public async Task He_eats_an_enemy_summon_within_six_cells()
        {
            var first = await HisFirstChoice(withSummon: true);
            Assert.NotNull(first);
            Assert.Equal(Carnivora, first!.Spell.Id);
        }

        [Fact]
        public async Task With_no_summon_there_is_nothing_to_eat()
        {
            var first = await HisFirstChoice(withSummon: false);
            Assert.NotEqual(Carnivora, first?.Spell.Id ?? 0);
        }

        /// <summary>
        /// Alfa's radiation hops: its first ray (1964) on the target hooks the second (1965) on his
        /// allies within two cells not yet irradiated (66, «e66,g»), the second hooks the third (1966)
        /// the same way, and the third gives Kordis state 70, which Rayo Beta asks for. Three bodies
        /// two cells apart in a row carry it to Beta; one alone never does.
        /// </summary>
        [Theory]
        [InlineData(3, true)]
        [InlineData(1, false)]
        public async Task Alfa_reaches_beta_only_through_three_bodies(int bodies, bool reachesBeta)
        {
            const int c1 = 300;
            int c2 = CellAt(c1, 2);
            int c3 = CellAt(c2, 2, c => MapGeometry.Distance(c1, c) == 4);
            var players = new List<Fighter> { Player(9_970_701, c1) };
            if (bodies == 3) { players.Add(Player(9_970_702, c2)); players.Add(Player(9_970_703, c3)); }
            var kordis = Boss(CellAt(c1, 6, c => MapGeometry.Distance(c3, c) >= 6));
            var fight = new FightInstance(1, 990_002_823);
            fight.AddMonster(kordis);
            foreach (var p in players) fight.AddPlayer(p);
            fight.StartFight();

            while (fight.CurrentFighter != kordis) fight.NextTurn();
            await FightHandler.CastEffectsAsync(null, fight, kordis, Alfa, Grade, players[0], players[0].CellId, false,
                                                EffectEngine.EfectosSorteados(Alfa, Grade, false));
            await FightHandler.EngancheAsync(null, fight, kordis, EffectEngine.AlAcabarElTurno);
            fight.NextTurn();

            bool beta = false;
            var trace = new List<string>();
            for (int turn = 0; turn < 4 * (bodies + 1) && !beta; turn++)
            {
                var who = fight.CurrentFighter;
                FightHandler.TurnStartSweep(fight, who);
                await FightHandler.EngancheAsync(null, fight, who, EffectEngine.AlEmpezarElTurno);
                beta = kordis.Buffs.TieneEstado(Beta);
                trace.Add($"r{fight.RoundNumber} {who.Id}: " + string.Join(" ", players.Select(p => $"{p.Id}[{string.Join(",", p.Buffs.Estados)}]")));
                await FightHandler.EngancheAsync(null, fight, who, EffectEngine.AlAcabarElTurno);
                fight.NextTurn();
            }
            Assert.True(beta == reachesBeta, string.Join(" | ", trace));
        }
    }
}
