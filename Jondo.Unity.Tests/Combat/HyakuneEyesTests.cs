using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// Hyakune, the last wave of quest 2160: «Chaque tour, Hyakune invoque 3 x Œil de Hyakune qui ont
    /// 100PV de base», and each eye «se boost de 200PV (infini et cumulable)» every turn it lives
    /// (Dofus pour les noobs).
    /// </summary>
    [Collection("MapManager")]
    public class HyakuneEyesTests
    {
        private const int Hyakune = 6626, Eye = 6625, SummonsAnEye = 20041, Growth = 20040, GrowthGrade = 4, Vitality = 11;

        [Fact]
        public void He_puts_out_three_eyes_in_a_turn()
        {
            var recipe = Summons.De(Hyakune, 1);
            if (recipe == null || recipe.Plantilla != Hyakune) return;   // no monster data

            var boss = new Fighter
            {
                Id = -1, MonsterId = Hyakune, IsMonster = true, Level = 200, TeamId = 1, CellId = 300,
                MaxHP = 5500, CurrentHP = 5500, MaxAP = 16, CurrentAP = 16,
            };
            Summons.Characteristics(boss, recipe, boss);
            boss.MaxAP = boss.CurrentAP = 16;
            var person = new Fighter { Id = 10, TeamId = 0, CellId = 360, MaxHP = 5000, CurrentHP = 5000, CurrentAP = 12, CurrentMP = 6, Level = 200 };
            var fight = new FightInstance(1, 1);
            fight.AddPlayer(person); fight.AddMonster(boss);
            var board = new MonsterTactics.Board
            {
                Fighters = new[] { boss, person },
                Reach = (row, caster, from, aim) => EffectEngine.ReachOf(fight, caster, row, from, aim),
                CanSummon = (c, t, g) => FightHandler.FitsTheSummonLimit(fight, c, t, g),
            };

            var cast = new List<int>();
            for (int step = 0; step < 12; step++)
            {
                var action = MonsterTactics.Next(board, boss, FightHandler.TacticsOf(boss), new List<MonsterTactics.Spell>());
                if (action == null) break;
                cast.Add(action.Spell.Id);
                boss.CurrentAP -= action.Spell.Cost;
                boss.LanzadosEsteTurno[action.Spell.Id] = boss.LanzadosEsteTurno.GetValueOrDefault(action.Spell.Id) + 1;
                if (action.Spell.Interval > 0) boss.Recarga[action.Spell.Id] = action.Spell.Interval;
            }

            Assert.Equal(3, cast.Count(id => id == SummonsAnEye));
        }

        [Fact]
        public void An_eye_gains_two_hundred_points_a_turn()
        {
            var boss = new Fighter { Id = -1, MonsterId = Hyakune, IsMonster = true, Level = 200, TeamId = 1, CellId = 300, MaxHP = 5500, CurrentHP = 5500 };
            var eye = new Fighter { Id = -2, MonsterId = Eye, IsMonster = true, Level = 200, TeamId = 1, CellId = 314, MaxHP = 100, CurrentHP = 100, Invocador = boss.Id };
            var person = new Fighter { Id = 10, TeamId = 0, CellId = 360, MaxHP = 5000, CurrentHP = 5000, Level = 200 };
            var fight = new FightInstance(1, 1);
            fight.AddPlayer(person); fight.AddMonster(boss); fight.AddMonster(eye);

            for (int turn = 1; turn <= 4; turn++)
            {
                var grown = EffectEngine.Resolver(fight, eye, Growth, GrowthGrade, eye, EffectEngine.AlLanzar, fight.RoundNumber, celdaApuntada: eye.CellId)
                    .Where(o => o.Sobre == eye && o.Buff != null && o.Buff.Caracteristica == Vitality)
                    .ToList();
                Assert.Equal(200, Assert.Single(grown).Buff!.Cuanto);
            }
            Assert.Equal(900, eye.MaxHP);
        }
    }
}
