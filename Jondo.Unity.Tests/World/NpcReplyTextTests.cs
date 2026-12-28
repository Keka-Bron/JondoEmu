using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.World;

public sealed class NpcReplyTextTests
{
    [Fact]
    public void One_scan_preserves_sqlite_like_and_returns_every_matching_key()
    {
        using var db = new SqliteConnection("Data Source=:memory:");
        db.Open();
        int visits = 0;
        db.CreateFunction("visit", (string key) => { visits++; return 1; });
        using var sql = db.CreateCommand();
        sql.CommandText = """
            CREATE TABLE Words (Key TEXT, Text TEXT);
            INSERT INTO Words VALUES
              ('1','DARLE LA LLAVE Y ENTRAR.'), ('2','Darle la llave y entrar'),
              ('3','Darle la llave al capitán.'), ('4','Retomar la expedición donde la dejaste.'),
              ('5','Volver al navío de Le Chuko donde lo dejaste.'),
              ('6','Sí, adelante.'), ('7','SÍ, adelante.'), ('8','Sígueme.'),
              ('9','Quiero consultar mi cofre.'), ('bad','Quiero consultar mi cofre.'),
              ('10',NULL), ('11','Otro texto');
            CREATE VIEW Translations AS SELECT Key, Text FROM Words WHERE visit(Key);
            """;
        sql.ExecuteNonQuery();

        string[] terms = [.. DungeonDoor.SearchTerms, Bankers.ConsultWording, Bankers.RefusalWording,
                          "Darle la llave", "Dar_e", DungeonDoor.KeyWording];
        var texts = NpcReplyTexts.Read(db, terms);
        Assert.Equal(12, visits);
        foreach (string term in terms)
        {
            sql.CommandText = "SELECT Key FROM Words WHERE Text LIKE $pattern;";
            sql.Parameters.Clear();
            sql.Parameters.AddWithValue("$pattern", term + "%");
            using var reader = sql.ExecuteReader();
            var expected = new HashSet<long>();
            while (reader.Read())
                if (long.TryParse(reader.GetString(0), out long key)) expected.Add(key);
            Assert.True(expected.SetEquals(texts.Keys(term)), term);
        }
        Assert.Equal(new long[] { 1, 2 }, texts.Keys(DungeonDoor.KeyWording).Order());
        Assert.Equal(6L, Assert.Single(texts.Keys("Sí,")));
        Assert.Equal(9L, Assert.Single(texts.Keys(Bankers.ConsultWording)));
    }

    [Fact]
    public void Reload_is_independent_and_short_or_wildcard_prefixes_keep_their_meaning()
    {
        using var db = new SqliteConnection("Data Source=:memory:");
        db.Open();
        using var sql = db.CreateCommand();
        sql.CommandText = "CREATE TABLE Translations (Key TEXT, Text TEXT); INSERT INTO Translations VALUES ('42','Sí.');";
        sql.ExecuteNonQuery();
        var first = NpcReplyTexts.Read(db, "Sí", "%í", "_í");
        sql.CommandText = "UPDATE Translations SET Text = 'No.';";
        sql.ExecuteNonQuery();
        var second = NpcReplyTexts.Read(db, "Sí", "No");
        db.Close();

        first.Keys("Sí").Clear();
        foreach (string term in new[] { "Sí", "%í", "_í" })
            Assert.Equal(42L, Assert.Single(first.Keys(term)));
        Assert.Empty(second.Keys("Sí"));
        Assert.Equal(42L, Assert.Single(second.Keys("No")));
    }
}
