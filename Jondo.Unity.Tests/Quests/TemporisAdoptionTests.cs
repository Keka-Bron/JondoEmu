using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Quests;

public sealed class TemporisAdoptionTests
{
    [Theory]
    [InlineData(29032, 28714)]
    [InlineData(29033, 28864)]
    public void RedeemToNewAndExistingStacksWithoutLosingAStaleCertificate(int certificate, int form)
    {
        using var db = new SqliteConnection("Data Source=:memory:");
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "CREATE TABLE CharacterItems (CharacterId INTEGER,Uid INTEGER PRIMARY KEY," +
            "Gid INTEGER,Position INTEGER,Quantity INTEGER,Effects TEXT);" +
            "INSERT INTO CharacterItems VALUES (1,100,$cert,$bag,2,'')";
        cmd.Parameters.AddWithValue("$cert", certificate);
        cmd.Parameters.AddWithValue("$bag", Equipment.Bag);
        cmd.ExecuteNonQuery();
        int Count(int gid)
        {
            cmd.CommandText = $"SELECT COALESCE(SUM(Quantity),0) FROM CharacterItems WHERE Gid={gid}";
            return (int)(long)cmd.ExecuteScalar()!;
        }
        var source = new Equipment.Item { Uid=100, Template=certificate, Position=Equipment.Bag, Quantity=2 };
        bool Claim(int owner, int previous) => OsatopiaDeck.Redeem(db, owner, source, form, "[]", 101, previous);
        Assert.False(Claim(2, 0));
        Assert.False(Claim(1, 1));
        Assert.Equal(2, Count(certificate));
        Assert.True(Claim(1, 0));
        Assert.Equal(1, Count(form));
        Assert.False(Claim(1, 1));
        source.Quantity = 1;
        Assert.False(Claim(1, 2));
        Assert.Equal(1, Count(certificate));
        Assert.True(Claim(1, 1));
        Assert.False(Claim(1, 2));
        Assert.Equal(2, Count(form));
        Assert.Equal(0, Count(certificate));
    }
}
