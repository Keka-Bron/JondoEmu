using System.Text.Json;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class BreedLineageTests
{
    [Theory]
    [InlineData(21, 4, false, true)]
    [InlineData(21, 9, false, true)]
    [InlineData(21, 6, true, false)]
    [InlineData(21, 99, false, false)]
    [InlineData(21, 0, false, false)]
    [InlineData(9, 6, false, false)]
    public void Selection_rejects_fights_other_breeds_and_unknown_ids(int breed, int lineage, bool fight, bool allowed)
        => Assert.Equal(allowed, Jondo.Unity.Server.Handlers.BreedLineageHandler.CanSelect(breed, lineage, fight));

    [Fact]
    public void Older_characters_receive_all_six_lineages_without_fabricated_lineage_experience()
    {
        var snapshot = BreedLineages.Snapshot(21, 0)!;
        Assert.Equal(4, snapshot.CurrentLineageId);
        Assert.Equal(Enumerable.Range(4, 6), snapshot.Lineages.Keys);
        Assert.All(snapshot.Lineages.Values, value => Assert.Equal(new CharacterLineage(0, null, 1), value));
        Assert.Equal(9, BreedLineages.Snapshot(21, 9)!.CurrentLineageId);
        Assert.Null(BreedLineages.Snapshot(9, 0));
    }
    [Fact]
    public void Client_lineage_appearance_is_a_dragon_on_hook_fifteen_with_its_own_color()
    {
        using var source = JsonDocument.Parse("""
            {"breed_id":21,"sub_entity_look":"15@0={9894|6274}","indexed_colors":"15=#0a9a9e"}
            """);
        var lineage = BreedLineages.Parse(6, source.RootElement);
        Assert.Equal((6, 21, 15, 0), (lineage.Id, lineage.Breed, lineage.Hook, lineage.Index));
        Assert.Equal(9894, lineage.Look.Bones);
        Assert.Equal(6274, Assert.Single(lineage.Look.Skins));
        Assert.Equal(0x0f0a9a9e, Assert.Single(lineage.Look.Colors));
    }

    [Fact]
    public void Lineage_storage_is_persistent_per_character_and_rolls_back_with_creation()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        Assert.Equal(0, BreedLineages.Read(connection, 100));
        BreedLineages.EnsureTable(connection);
        BreedLineages.EnsureTable(connection);
        BreedLineages.Save(connection, 100, 6);
        BreedLineages.Save(connection, 101, 9);
        Assert.Equal(6, BreedLineages.Read(connection, 100));
        Assert.Equal(9, BreedLineages.Read(connection, 101));
        using (var transaction = connection.BeginTransaction())
        {
            BreedLineages.Save(connection, 100, 4);
            transaction.Rollback();
        }
        Assert.Equal(6, BreedLineages.Read(connection, 100));
        Assert.Equal(0, BreedLineages.Read(connection, 102));
    }

    [Fact]
    public void Character_list_and_selection_both_reload_the_saved_lineage()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var schema = connection.CreateCommand();
        schema.CommandText = """
            CREATE TABLE Characters (Id INTEGER PRIMARY KEY, AccountId INTEGER, Name TEXT, Breed INTEGER,
                Sex INTEGER, Level INTEGER, ServerId INTEGER, LastConnection TEXT, HeadId INTEGER,
                Color1 INTEGER, Color2 INTEGER, Color3 INTEGER, Color4 INTEGER, Color5 INTEGER, Color6 INTEGER);
            INSERT INTO Characters (Id,AccountId,Name,Breed,Sex,Level,ServerId,HeadId)
                VALUES (100,200,'Fixture',21,1,18,1,0);
            """;
        schema.ExecuteNonQuery();
        BreedLineages.EnsureTable(connection);
        BreedLineages.Save(connection, 100, 6);
        Assert.Equal(6, DatabaseManager.GetCharacterById(connection, 100)!.LineageId);
        Assert.Equal(6, Assert.Single(DatabaseManager.GetCharactersByAccountId(connection, 200)).LineageId);
    }

#if JONDO_MODERN_PROTOCOL
    [Fact]
    public void All_six_client_lineages_coexist_with_a_pet_and_remain_attached_to_the_rider()
    {
        var pet = new SubEntityInformation(new([], 3, 77, [], [], []), 0, null, 1);
        var body = new EntityLook([], 3, 1, [50], [6246], []);
        foreach (int id in Enumerable.Range(4, 6))
        {
            var dressed = BreedLineages.Attach(body, 21, id);
            var dragon = Assert.Single(dressed.SubEntities);
            Assert.Equal(15, dragon.BindingPointCategoryValue);
            Assert.Equal(9894, dragon.SubEntityLook.Bones);
            var mounted = CharacterLookBuilder.Compose(dressed, new([], 3, 200, [100], [], []), [pet]);
            Assert.Equal(1, mounted.SubEntities[0].BindingPointCategoryValue);
            Assert.Equal(2, mounted.SubEntities[1].BindingPointCategoryValue);
            Assert.Equal(dragon, Assert.Single(mounted.SubEntities[1].SubEntityLook.SubEntities));
        }
        Assert.Equal(4, BreedLineages.Resolve(21, 0)!.Id);
        Assert.Null(BreedLineages.Resolve(9, 4));
        Assert.Null(BreedLineages.Resolve(21, 99));
        Assert.Same(body, BreedLineages.Attach(body, 9, 0));
    }
#endif
}
