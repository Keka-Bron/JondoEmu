using System.IO;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Economy
{
    /// <summary>
    /// A monster's drop chance for its grade, in the two shapes the client data writes: 3.6.10.10's
    /// percentDropForGrade1..5 keys and 3.8.2.5's percentDropsForGrades array, which the reader did
    /// not know, so every drop on 3.8 read 0 %.
    /// </summary>
    public class MonsterDropGradeTests
    {
        // Monster 8374's row for 34735 in the 3.8.2.5 world: nothing at grades 1-5, 2 % at grade 6,
        // La Source's adventure grade.
        private const string AdventureOnly =
            """{"objectId":34735,"percentDropsForGrades":{"Array":[0.0,0.0,0.0,0.0,0.0,2.0]},"hasCriterions":0}""";

        // Its row for 34883: 12 % at grades 1-5, nothing at grade 6.
        private const string AdvancedOnly =
            """{"objectId":34883,"percentDropsForGrades":{"Array":[12.0,12.0,12.0,12.0,12.0,0.0]},"hasCriterions":0}""";

        // Monster 47's row for 463 in the 3.6.10.10 world: 8 % at grade 1, 48 % from grade 2.
        private const string OldKeys =
            """{"objectId":463,"percentDropForGrade1":8,"percentDropForGrade2":48,"percentDropForGrade3":48,"percentDropForGrade4":48,"percentDropForGrade5":48}""";

        private static double Percent(string row, int grade)
        {
            using var json = JsonDocument.Parse(row);
            return DatabaseManager.DropPercentForGrade(json.RootElement, grade);
        }

        [Theory]
        [InlineData(0, 0.0)]
        [InlineData(4, 0.0)]
        [InlineData(5, 2.0)]
        [InlineData(9, 2.0)]   // past the end: the last value, as past the fifth key on 3.6
        public void The_array_gives_each_grade_its_own_value_the_sixth_included(int grade, double expected)
            => Assert.Equal(expected, Percent(AdventureOnly, grade));

        [Theory]
        [InlineData(0, 12.0)]
        [InlineData(4, 12.0)]
        [InlineData(5, 0.0)]
        public void An_advanced_row_drops_nothing_at_the_adventure_grade(int grade, double expected)
            => Assert.Equal(expected, Percent(AdvancedOnly, grade));

        [Fact]
        public void A_monster_with_ten_grades_reads_its_tenth()
        {
            const string tenGrades =
                """{"objectId":1,"percentDropsForGrades":{"Array":[1,2,3,4,5,6,7,8,9,10]}}""";
            Assert.Equal(10.0, Percent(tenGrades, 9));
            Assert.Equal(1.0, Percent(tenGrades, -1));
        }

        [Theory]
        [InlineData(0, 8.0)]
        [InlineData(1, 48.0)]
        [InlineData(4, 48.0)]
        [InlineData(5, 48.0)]  // past the fifth key: the fifth
        [InlineData(9, 48.0)]
        public void The_old_keys_read_as_before(int grade, double expected)
            => Assert.Equal(expected, Percent(OldKeys, grade));

        [Fact]
        public void A_row_with_neither_shape_drops_nothing()
            => Assert.Equal(0.0, Percent("""{"objectId":1}""", 0));

        [Fact]
        public void Monster_47_drops_per_grade_in_either_shape()
        {
            // Its row for 463 is 8 % then 48 % in both worlds: 3.6.10.10 writes it as the keys,
            // 3.8.2.5 as the array [8, 48, 48, 48, 48]. A world without the monster skips.
            if (!HasMonster(47)) return;
            Assert.Equal(8, Assert.Single(DatabaseManager.GetMonsterDrops(47, 0), d => d.ObjectId == 463).PercentDrop);
            Assert.Equal(48, Assert.Single(DatabaseManager.GetMonsterDrops(47, 1), d => d.ObjectId == 463).PercentDrop);
            Assert.Equal(48, Assert.Single(DatabaseManager.GetMonsterDrops(47, 5), d => d.ObjectId == 463).PercentDrop);
        }

        [Fact]
        public void A_La_Source_monster_drops_its_adventure_items_only_at_its_sixth_grade()
        {
            // 8374 is a 3.8.2.5 monster: on the 3.6 world it is absent and the rows above check the shape.
            if (!HasMonster(8374)) return;
            var adventure = DatabaseManager.GetMonsterDrops(8374, 5);
            Assert.Equal(2, Assert.Single(adventure, d => d.ObjectId == 34735).PercentDrop);
            Assert.DoesNotContain(adventure, d => d.ObjectId == 34883);

            var advanced = DatabaseManager.GetMonsterDrops(8374, 0);
            Assert.Equal(12, Assert.Single(advanced, d => d.ObjectId == 34883).PercentDrop);
            Assert.DoesNotContain(advanced, d => d.ObjectId == 34735);
        }

        private static bool HasMonster(int id)
        {
            if (!File.Exists(Paths.WorldDb)) return false;
            using var db = new SqliteConnection(Paths.WorldConnectionString);
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM MonsterTemplates WHERE Id = $id;";
            command.Parameters.AddWithValue("$id", id);
            return System.Convert.ToInt64(command.ExecuteScalar()) > 0;
        }
    }
}
