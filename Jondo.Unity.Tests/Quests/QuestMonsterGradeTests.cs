using System.Linq;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.Quests
{
    /// <summary>
    /// The grade a quest brings its monster out at must be one the monster has spells at.
    /// </summary>
    public class QuestMonsterGradeTests
    {
        private const int ZombifiedChafer = 3876;

        private static MobSpawnManager.MonsterData FiveGrades(int id)
        {
            var data = new MobSpawnManager.MonsterData { Id = id };
            for (int i = 0; i < 5; i++) data.Grades.Add(new MobSpawnManager.MonsterGrade { Level = 200 });
            return data;
        }

        private static bool HasSpells(int id, int grade)
        {
            var stats = DatabaseManager.GetMonsterGradeStats(id, grade);
            return stats != null && stats.SpellIds.Any(s => !stats.SpellsAbsentAtGrade.Contains(s));
        }

        [Fact]
        public void The_zombified_chafers_come_out_at_a_grade_with_spells()
        {
            if (DatabaseManager.GetMonsterGradeStats(ZombifiedChafer, 0) == null) return;
            Assert.False(HasSpells(ZombifiedChafer, 4));

            int grade = MobSpawnManager.QuestGrade(FiveGrades(ZombifiedChafer));

            Assert.Equal(3, grade);
            Assert.True(HasSpells(ZombifiedChafer, grade));
        }

        [Fact]
        public void A_monster_with_spells_on_its_last_grade_keeps_it()
        {
            const int Bouftou = 101;
            if (!HasSpells(Bouftou, 4)) return;

            Assert.Equal(4, MobSpawnManager.QuestGrade(FiveGrades(Bouftou)));
        }
    }
}
