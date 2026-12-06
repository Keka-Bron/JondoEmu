using System.Linq;
using System.Reflection;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// Artand's 10290 has one damage row, masked "A,F5271": it hurts the Bear-Man's summon and
    /// not the Bear-Man (5270). The tactics weigh a blow only against a target its mask admits.
    /// </summary>
    public sealed class ArtandBlowMaskTests
    {
        private static double Worth(MonsterTactics.Spell spell, Fighter monster, Fighter enemy)
            => (double)typeof(MonsterTactics).GetMethod("Worth", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, new object[] { spell, monster, enemy })!;

        [Fact]
        public void A_blow_is_worth_nothing_against_a_target_its_mask_does_not_name()
        {
            var artand = new Fighter
            {
                Id = -1, TeamId = 0, CellId = 300, IsMonster = true, MonsterId = 5272, Level = 200,
                MaxHP = 19000, CurrentHP = 19000, MaxAP = 7, CurrentAP = 7, MaxMP = 6, CurrentMP = 6,
            };
            artand.SpellIds.Add(10290);
            artand.SpellGrades[10290] = 1;
            artand.Strength = artand.Intelligence = artand.Chance = artand.Agility = 600;
            var spell = FightHandler.TacticsOf(artand).FirstOrDefault(s => s.Id == 10290);
            if (spell == null) return; // no spell data

            var bear = new Fighter { Id = -2, TeamId = 1, CellId = 310, IsMonster = true, MonsterId = 5270, Level = 200, MaxHP = 500, CurrentHP = 500 };
            var summon = new Fighter { Id = -3, TeamId = 1, CellId = 311, IsMonster = true, MonsterId = 5271, Level = 200, MaxHP = 2000, CurrentHP = 2000, Invocador = -2 };

            Assert.Equal(0, Worth(spell, artand, bear));
            Assert.True(Worth(spell, artand, summon) > 0);
        }
    }
}
