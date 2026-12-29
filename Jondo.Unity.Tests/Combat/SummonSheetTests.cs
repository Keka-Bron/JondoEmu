using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// What a summon is when it comes out and what goes with it when it dies, against the sheets
    /// and the deaths of the captures.
    /// </summary>
    [Collection("MapManager")]
    public class SummonSheetTests
    {
        /// <summary>
        /// The jwe 181 of the captures, summoners of level 200: the grade's characteristics times
        /// three, the bonus as it is, and three fifths of the bonus damage as power.
        /// </summary>
        [Theory]
        [InlineData(300, 0, 900)]    // Aniripsa's 7370, Hipermago's 5129, the Ocra's 2630
        [InlineData(220, 0, 660)]    // 246, 262
        [InlineData(400, 0, 1200)]   // the Sacrógrito's sword 434
        [InlineData(135, 0, 405)]    // 5845
        [InlineData(0, 50, 50)]      // the Osamodas' Tofu 8070: agility in the bonus only
        [InlineData(0, 100, 100)]    // 8078
        public void A_summons_characteristic_is_the_captures(int own, int bonus, int onTheSheet)
        {
            Assert.Equal(onTheSheet, Summons.CaracteristicaDelInvocado(own, bonus, 200));
        }

        [Theory]
        [InlineData(50, 30)]
        [InlineData(75, 45)]
        [InlineData(100, 60)]
        public void An_animals_power_is_three_fifths_of_its_bonus_damage(int bonusDamage, int power)
        {
            Assert.Equal(power, Summons.PotenciaDelInvocado(bonusDamage));
        }

        /// <summary>The Tofu of a level-200 Osamodas: 50 of agility and 30 of power, read off its template.</summary>
        [Fact]
        public void The_tofu_comes_out_with_its_agility_and_its_power()
        {
            var tofu = Summons.De(8070, 3);
            Assert.NotNull(tofu);
            Assert.Equal(50, Summons.CaracteristicaDelInvocado(tofu!.Agilidad, tofu.BonusAgilidad, 200));
            Assert.Equal(30, Summons.PotenciaDelInvocado(tofu.BonusDeDanos));
            Assert.Equal(525, Summons.VidaDelInvocado(tofu.Vida, 200, tofu.VidaFija));
            Assert.False(Summons.GradeIsAtItsLevel(tofu));
        }

        /// <summary>The Sadida's doll that holds (5895) holds: it had nothing to do it with, and neither had any summon.</summary>
        [Fact]
        public void A_summon_escapes_tackles_and_dodges_by_its_agility_and_its_wisdom()
        {
            var recipe = Summons.De(5895, 1)!;
            var doll = new Fighter { Id = -1, IsMonster = true, Invocador = 1 };
            Summons.Characteristics(doll, recipe, new Fighter { Id = 1, Level = 200 });
            Assert.Equal((100, 100), (recipe.Agilidad, recipe.Wisdom));
            Assert.Equal((30, 30), (FightHandler.EscapeOf(doll, 1), FightHandler.TackleOf(doll, 1)));
            foreach (int stat in new[] { EffectEngine.EsquivaPA, EffectEngine.EsquivaPM, EffectEngine.RetiraPA, EffectEngine.RetiraPM })
                Assert.Equal(30, doll.Otra(stat));
        }

        /// <summary>
        /// The shade Sombra raises (3563, level 190, 5,000 life): a monster's own grade, which no
        /// summoner grows -- its 600 stay 600, not the 1,740 that made each light hit for 920.
        /// </summary>
        [Fact]
        public void A_monsters_own_grade_is_not_grown_by_its_summoner()
        {
            var shade = Summons.De(3563, 1);
            if (shade == null) return;   // no world base to read
            Assert.True(Summons.GradeIsAtItsLevel(shade));

            var sombra = new Fighter { Id = -1, Level = 190, IsMonster = true, MonsterId = 3564 };
            var raised = new Fighter { Id = -5, IsMonster = true, MonsterId = 3563 };
            Summons.Characteristics(raised, shade, sombra);

            Assert.Equal(600, raised.Strength);
            Assert.Equal(600, raised.Intelligence);
            Assert.Equal(5000, raised.MaxHP);
            Assert.Equal(raised.Level, raised.StatLevel);
        }

        /// <summary>
        /// The Aniripsa's Cunejo (7370) and its Prevención (25786, «100% of the level as a shield»):
        /// its sheet says level 1 and the shield was of one point at any level.
        /// </summary>
        [Theory]
        [InlineData(1, 200, 200)]
        [InlineData(3, 200, 200)]
        [InlineData(1, 63, 63)]
        [InlineData(1, 354, 200)]   // an Omega level adds nothing
        public void A_summons_shield_goes_by_its_summoners_level(int grade, int level, int points)
        {
            var recipe = Summons.De(7370, grade);
            if (recipe == null) return;   // no world base to read
            var fight = new FightInstance(1, 1);
            var owner = new Fighter { Id = 10, CellId = 300, MaxHP = 1000, CurrentHP = 1000, Breed = 7, Level = level };
            var cunejo = new Fighter { Id = -5, CellId = 301, TeamId = 0, IsMonster = true, MonsterId = 7370, Invocador = 10 };
            fight.AddPlayer(owner);
            fight.AddMonster(new Fighter { Id = -50, CellId = 200, MaxHP = 500, CurrentHP = 500, IsMonster = true, Level = 100 });
            Summons.Characteristics(cunejo, recipe, owner);
            int sheetLevel = cunejo.Level;
            fight.Azul.Add(cunejo);

            EffectEngine.Resolver(fight, cunejo, 25786, grade, owner, EffectEngine.AlLanzar, fight.RoundNumber, celdaApuntada: owner.CellId);

            Assert.Equal(points, owner.Buffs.Puestos.Single(r => r.EffectId == EffectEngine.ShieldPanelEffect).Cuanto);
            Assert.Equal(recipe.Nivel, sheetLevel);
        }

        [Fact]
        public void Without_a_level_the_characteristic_is_the_grades_own()
        {
            Assert.Equal(650, Summons.CaracteristicaDelInvocado(600, 50, 0));
            Assert.Equal(1790, Summons.CaracteristicaDelInvocado(600, 50, 190));
        }

        [Theory]
        [InlineData(FightInstance.Azules)]
        [InlineData(FightInstance.Rojos)]
        public async Task A_summon_spawn_packet_carries_its_summoners_team(int team)
        {
            const long playerId = 8_950_000_303;
            await using var wire = await PortalTests.Wire.Open(playerId);
            var fight = new FightInstance(8_950_303, 1, 1);
            var player = new Fighter { Id = playerId, CellId = 230, MaxHP = 3000, CurrentHP = 3000, Level = 200 };
            var enemy = new Fighter { Id = -99, CellId = 232, MaxHP = 3000, CurrentHP = 3000, Level = 190, IsMonster = true };
            fight.AddPlayer(player);
            fight.AddMonster(enemy);

            var summoner = team == FightInstance.Azules ? player : enemy;
            var summon = await FightHandler.SummonAsync(wire.Session.Stream, fight, summoner, 3563, 1, 231);
            Assert.NotNull(summon);
            Assert.Equal(team, summon.TeamId);

            var action = Assert.Single((await wire.Drain()).Where(f => f.Op == Op.Jwe)
                .Select(f => ProtoMessage.Parse(f.Payload)),
                m => m.Fields.Any(f => f.FieldNumber == 14 && f.VarIntValue == FightProtocol.Invoca));

            // Three wrappers enclose the fighter, whose first field holds its placement and team.
            var placement = action;
            for (int depth = 0; depth < 4; depth++)
                placement = ProtoMessage.Parse(placement.Fields.Single(f => f.FieldNumber == 1).BytesValue);

            Assert.Equal((long)team, placement.Fields.SingleOrDefault(f => f.FieldNumber == 2)?.VarIntValue ?? 0);
        }

        /// <summary>
        /// "explobomba-...-explotandolas", frames 3799-3819: each bomb dies and the real server
        /// takes its Encendimiento -- "+1 AP to Explobomba" on the Tymador -- off him. Kept, the
        /// cost of every bomb of the fight added up and a second bomb could not be paid for.
        /// </summary>
        [Fact]
        public async Task A_bombs_cost_on_its_owner_goes_with_the_bomb()
        {
            const long tymador = 8_950_000_301;
            await using var wire = await PortalTests.Wire.Open(tymador);
            var fight = new FightInstance(8_950_301, 1, 1);
            var owner = new Fighter { Id = tymador, MaxHP = 3000, CurrentHP = 3000, Level = 200 };
            var enemy = new Fighter { Id = -99, MaxHP = 3000, CurrentHP = 3000, Level = 200, IsMonster = true };
            fight.AddPlayer(owner);
            fight.AddOpponent(enemy);
            var bomb = new Fighter { Id = -2, TeamId = owner.TeamId, Invocador = owner.Id, IsMonster = true, MonsterId = 3112, MaxHP = 945, CurrentHP = 945 };
            fight.Invocar(bomb, owner);

            int number = 0;
            var cost = owner.Buffs.Poner(new Buff { EffectId = 296, Quien = bomb.Id, HechizoOrigen = 13444, CaducaEnRonda = -1 }, () => ++number);

            bomb.CurrentHP = 0;
            await FightHandler.CaenSusInvocadosAsync(wire.Session.Stream!, fight, bomb);

            Assert.DoesNotContain(owner.Buffs.Puestos, b => b.Quien == bomb.Id);
            Assert.Contains(await wire.Drain(), f => f.Op == Op.Jya);
        }

        /// <summary>A player does not meet the same class again until eight others have come.</summary>
        [Fact]
        public void A_player_meets_every_class_before_meeting_one_again()
        {
            const long player = 8_950_000_302;
            var seen = new System.Collections.Generic.List<int>();
            try
            {
                for (int i = 0; i <= KoliseoBots.RecentClasses; i++)
                {
                    var spec = KoliseoBots.Create(against: player);
                    seen.Add(spec.Breed);
                    KoliseoBots.Forget(spec.Id);
                }
                Assert.Equal(seen.Count, seen.Distinct().Count());
            }
            finally { }
        }
    }
}
