using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.World;

public sealed class MonsterCatalogueTests
{
    [Fact]
    public void One_read_projects_gameplay_and_spawns_and_does_not_borrow_the_connection()
    {
        using var db = new SqliteConnection("Data Source=:memory:");
        db.Open();
        int reads = 0;
        db.CreateFunction("observe", (string data) => { reads++; return data; });
        using var sql = db.CreateCommand();
        sql.CommandText = """
            CREATE TABLE RowsOfMonsters (Id INTEGER PRIMARY KEY, NameId INTEGER, Look TEXT, Data TEXT);
            INSERT INTO RowsOfMonsters VALUES
              (1, 21, '{}', 'not json'),
              (2, 22, '{42}', '{"race":250,"m_flags":4294967360,"isBounty":1,"subareas":{"Array":[8,9]},
                "correspondingMiniBossId":4,"aggressiveZoneSize":5,"aggressiveLevelDiff":10,
                "aggressiveImmunityCriterion":"test","aggressiveAttackDelay":3000,
                "characRatios":{"Array":[{"values":{"Array":[10,0.5]}}]},
                "grades":{"Array":[{"grade":3,"level":17,"lifePoints":10,"startingSpellId":888,
                "bonusCharacteristics":{"lifePoints":50,"bonusFireDamage":7}}]},
                "spells":{"Array":[42,109]},"spellGrades":{"Array":["0,17;3,90"]},
                "drops":{"Array":[{"objectId":7,"percentDropForGrade1":3.5,"percentDropForGrade2":5,
                "hasCriterions":1,"criterions":"quest","disableDropModificator":1}]},
                "globalDrops":[{"objectId":-1,"minPercentDrop":1},{"objectId":8,"minPercentDrop":3}],
                "souls":[{"objectId":10,"criterion":"soul"}]}'),
              (4, 24, '', '{"race":1}');
            CREATE VIEW MonsterTemplates AS SELECT Id, NameId, Look, observe(Data) AS Data FROM RowsOfMonsters;
            """;
        sql.ExecuteNonQuery();
        var first = MonsterCatalogue.Read(db);
        Assert.Equal(3, reads);
        sql.CommandText = "UPDATE RowsOfMonsters SET Data = '{}' WHERE Id = 2;";
        sql.ExecuteNonQuery();
        var next = MonsterCatalogue.Read(db);
        db.Close();
        Assert.Equal(6, reads);
        Assert.Equal(0, next.Find(2)!.Race);
        Assert.Equal(new[] { 2, 4 }, first.All.Select(m => m.Id));
        var row = first.Find(2)!;
        Assert.Equal(250, row.Race);
        Assert.Equal(22, row.NameId);
        Assert.Equal("{42}", row.Look);
        Assert.Equal(4294967360L, row.Flags);
        Assert.Equal(1, row.SummonCost);
        Assert.Equal(new MonsterAggression.Profile(5, 10, "test", 3000), row.Aggression);
        Assert.Equal(0.5, row.Ratios[10]);
        var grade = Assert.Single(row.Grades);
        Assert.Equal((3, 17, 888, 10, 50, 7), (grade.Number, grade.Level, grade.StartingSpellId,
            grade.Life, grade.BonusLife, grade.FireDamage));
        Assert.Equal(0, row.Spells[0].At(-1));
        Assert.Equal(3, row.Spells[0].At(10));
        Assert.Equal(1, row.Spells[1].At(1));
        var drop = Assert.Single(row.Drops);
        Assert.Equal("quest", drop.Criterion);
        Assert.True(drop.NoProspecting);
        Assert.Equal(5, drop.Percent(1));
        Assert.Equal(3.5, drop.Percent(20));
        Assert.Equal(new MonsterTemplate.GlobalDrop(8, 3, ""), Assert.Single(row.GlobalDrops));
        Assert.Equal((10, "soul"), Assert.Single(row.Souls));
        Assert.Equal(4, first.Spawns[2].ArchmonsterId);
        Assert.True(first.Spawns[2].IsBounty);
        Assert.Equal(new[] { 8, 9 }, first.Spawns[2].Zones);
    }

    [Fact]
    public void Missing_values_do_not_shift_grade_positions_or_enable_unwritten_conditions()
    {
        using var db = new SqliteConnection("Data Source=:memory:");
        db.Open();
        using var sql = db.CreateCommand();
        sql.CommandText = """
            CREATE TABLE MonsterTemplates (Id INTEGER PRIMARY KEY, NameId INTEGER, Look TEXT, Data TEXT);
            INSERT INTO MonsterTemplates VALUES
              (1, 0, '', '{"spells":[12,null,14],"spellGrades":["bad","2,1",";6,20;;0,40;"],
                "drops":[{"objectId":19,"percentDropsForGrades":{"Array":[0,0,0,0,0,2]}},
                         {"objectId":20,"percentDropForGrade1":100,"hasCriterions":1}]}'),
              (2, 0, '', NULL);
            """;
        sql.ExecuteNonQuery();
        var catalogue = MonsterCatalogue.Read(db);
        var row = catalogue.Find(1)!;
        Assert.Equal(1, row.Spells[0].At(1));
        Assert.Equal(14, row.Spells[1].Id);
        Assert.Equal(6, row.Spells[1].At(0));
        Assert.Equal(0, row.Spells[1].At(1));
        Assert.Equal(0, row.Drops[0].Percent(4));
        Assert.Equal(2, row.Drops[0].Percent(5));
        Assert.Equal(2, row.Drops[0].Percent(10));
        Assert.Null(row.Drops[1].Criterion);
        Assert.Equal(0L, catalogue.Find(2)!.Flags);
        Assert.False(catalogue.Spawns.ContainsKey(2));
    }
}
