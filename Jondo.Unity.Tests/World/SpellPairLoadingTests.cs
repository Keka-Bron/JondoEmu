using System.Text.Json;
using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.World;

public sealed class SpellPairLoadingTests
{
    [Fact]
    public void Only_referenced_names_are_read_including_unreleased_variants()
    {
        using var db = new SqliteConnection("Data Source=:memory:");
        db.Open();
        int reads = 0;
        db.CreateFunction("read_name", (string name) => { reads++; return name; });
        using var sql = db.CreateCommand();
        sql.CommandText = """
            CREATE TABLE Spells (Id INTEGER PRIMARY KEY, NameId INTEGER);
            INSERT INTO Spells VALUES (1, 10), (2, 20), (3, 30), (4, 40), (5, 50);
            CREATE TABLE Words (Key TEXT PRIMARY KEY, Text TEXT);
            INSERT INTO Words VALUES ('10', 'Base'), ('20', '[!] Variant'), ('40', NULL), ('50', 'Unrelated');
            CREATE VIEW Translations AS SELECT Key, read_name(Text) AS Text FROM Words;
            """;
        sql.ExecuteNonQuery();

        using var refs = JsonDocument.Parse("""
            [
              {"data":{"id":100,"breedId":19,"spellIds":{"Array":[1,2]}}},
              {"data":{"id":101,"breedId":3,"spellIds":{"Array":[1,3]}}},
              {"data":{"id":102,"breedId":3,"spellIds":{"Array":[4,999]}}}
            ]
            """);
        var names = SpellTable.ReadSpellNames(db, refs.RootElement);
        Assert.Equal(3, reads);
        Assert.Equal(2, names.Count);
        Assert.Equal("Base", names[1]);
        Assert.Equal("[!] Variant", names[2]);
    }

    [Fact]
    public void Empty_or_unusable_references_need_no_translation_table()
    {
        using var db = new SqliteConnection("Data Source=:memory:");
        db.Open();
        using var refs = JsonDocument.Parse("""
            [null, {}, {"data":null}, {"data":{"spellIds":false}},
             {"data":{"spellIds":{"Array":[null, "7", 9999999999]}}}]
            """);
        Assert.Empty(SpellTable.ReadSpellNames(db, refs.RootElement));
    }
}
