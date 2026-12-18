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
    /// The Famished Doll (676) of Skonk's lair: 130 % of every resistance, and the whole of her side
    /// healed each turn (712). Dofus pour les noobs («Repaire de Skeunk»): she is fed summons, gains
    /// an action point for each -- two a turn at most -- and bursts by herself at 8 AP.
    /// </summary>
    [Collection("MapManager")]
    public class FamishedDollTests
    {
        private const int Doll = 676, QuitaHambre = 710, DigestionExplosiva = 711, ZafiroApaciguador = 712;
        private const int DollCell = 300;

        private static int CellAt(int from, int distance, int skip = 0)
            => Enumerable.Range(0, MapGeometry.MaxCells).Where(c => MapGeometry.Distance(from, c) == distance).Skip(skip).First();

        private static (FightInstance Fight, Fighter Doll) Board(int summons, int ap, int eaten = 0, int hp = 2200)
        {
            var fight = new FightInstance(1, 990_000_676);
            var doll = new Fighter
            {
                Id = -1, Name = "Doll", IsMonster = true, TeamId = 1, CellId = DollCell, Level = 120, MonsterId = Doll,
                MaxHP = 2200, CurrentHP = hp, MaxAP = 4, CurrentAP = ap, MaxMP = 4, CurrentMP = 4,
            };
            foreach (int spell in new[] { QuitaHambre, DigestionExplosiva, ZafiroApaciguador }) { doll.SpellIds.Add(spell); doll.SpellGrades[spell] = 1; }
            var player = new Fighter
            {
                Id = 9_970_676, Name = "P", TeamId = 0, CellId = CellAt(DollCell, 6), Level = 200, MaxHP = 5000, CurrentHP = 5000,
                MaxAP = 12, CurrentAP = 12, MaxMP = 6, CurrentMP = 6, Breed = 2,
            };
            fight.AddPlayer(player); fight.AddMonster(doll);
            for (int i = 0; i < summons; i++)
                fight.AddPlayer(new Fighter
                {
                    Id = -50 - i, Name = "S", TeamId = 0, CellId = CellAt(DollCell, 1, i), IsMonster = true, MonsterId = 8070, Level = 200,
                    MaxHP = 525, CurrentHP = 525, MaxAP = 4, CurrentAP = 4, MaxMP = 3, CurrentMP = 3, Invocador = player.Id,
                });
            fight.StartFight();
            doll.CurrentAP = ap;
            if (eaten > 0) doll.LanzadosEsteTurno[QuitaHambre] = eaten;
            return (fight, doll);
        }

        private static MonsterTactics.Action Choice((FightInstance Fight, Fighter Doll) b)
            => MonsterTactics.Next(FightHandler.BoardOf(b.Fight), b.Doll, FightHandler.TacticsOf(b.Doll));

        [Fact]
        public void Her_meal_and_her_last_act_are_read_off_their_rows()
        {
            var (_, doll) = Board(0, 4);
            var spells = FightHandler.TacticsOf(doll).ToDictionary(s => s.Id);
            Assert.True(spells[QuitaHambre].EatsSummons);
            Assert.True(spells[DigestionExplosiva].LastAct);
            Assert.False(spells[ZafiroApaciguador].EatsSummons || spells[ZafiroApaciguador].LastAct);
        }

        [Theory]
        [InlineData(1, 0, true)]
        [InlineData(2, 1, true)]   // the second of the two a turn
        [InlineData(2, 2, false)]
        [InlineData(0, 0, false)]  // the player beside her is no meal
        public void She_eats_two_summons_a_turn(int summons, int eaten, bool eats)
        {
            var choice = Choice(Board(summons, 4, eaten));
            Assert.Equal(eats, choice?.Spell.Id == QuitaHambre);
            if (eats) Assert.True(choice!.Target.EsInvocado);
        }

        /// <summary>Hurt and with a summon beside her as she may be: the heal would leave her at 7.</summary>
        [Fact]
        public void At_eight_action_points_she_bursts_before_anything_else()
            => Assert.Equal(DigestionExplosiva, Choice(Board(2, 8, hp: 500))!.Spell.Id);

        [Fact]
        public async Task Each_meal_kills_the_summon_and_gives_her_an_action_point()
        {
            var board = Board(1, 4);
            var summon = board.Fight.Azul.First(f => f.EsInvocado);
            await FightHandler.CastEffectsAsync(null, board.Fight, board.Doll, QuitaHambre, 1, summon, summon.CellId, false,
                                                EffectEngine.EfectosSorteados(QuitaHambre, 1, false));
            Assert.False(summon.IsAlive);
            Assert.Equal(1, board.Doll.Buffs.De(Fighter.CaracteristicaDePuntosDeAccion, board.Fight.RoundNumber));
        }
    }
}
