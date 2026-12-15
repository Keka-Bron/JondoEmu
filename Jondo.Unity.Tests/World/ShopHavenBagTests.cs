using Jondo.Unity.Protocol;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.World;

[Collection("MapManager")]
public sealed class ShopHavenBagTests
{
    private const long Account = 8_900_002_401;
    private const int Pack = 22071, Theme = 4;
    private static long Create(string name) => DatabaseManager.CreateCharacter(Account, 1, name,
        8, 0, 1, [-1, -1, -1, -1, -1], 191105026, 1, 0, 0, Array.Empty<(int, int)>());
    private static void Initialize()
    {
        Merkasako.Initialize();
        HavenBagStore.Initialize();
        Assert.True(Merkasako.IsTheme(Theme));
        Assert.True(Merkasako.IsTheme(1));
        Assert.True(Merkasako.IsTheme(2));
    }
    private static SqliteConnection Open()
    {
        var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
        connection.Open();
        return connection;
    }
    private static void Cleanup(params long[] characters)
    {
        using (var connection = Open())
        {
            HavenBagAccess.EnsureSchema(connection);
            using var clean = connection.CreateCommand();
            clean.CommandText = """
                DELETE FROM AccountHavenBagThemes WHERE AccountId=$account;
                DELETE FROM AccountHavenBagAccess WHERE AccountId=$account;
                DROP TRIGGER IF EXISTS reject_shop_havenbag;
                """;
            clean.Parameters.AddWithValue("$account", Account);
            clean.ExecuteNonQuery();
        }
        foreach (long character in characters) if (character > 0) DatabaseManager.DeleteCharacter(character, Account);
    }

    [Fact]
    public async Task Native_theme_pack_is_consumed_once_and_unlocks_every_character_of_the_account()
    {
        Initialize();
        long first = Create("Shop-Haven-One"), second = Create("Shop-Haven-Two");
        long uid = DatabaseManager.NextItemUid();
        Assert.True(DatabaseManager.InsertCharacterItem(uid, first, Pack, 2, Equipment.Bag, "[]"));
        try
        {
            Assert.Equal(2, HavenBagAccess.RoomsFor(first));
            Assert.Equal(new[] { 1, 2 }, HavenBagAccess.ThemesFor(Account));
            Assert.Contains(DatabaseManager.GetItemEffectsData(DatabaseManager.GetItemTemplatePossibleEffects(Pack)),
                e => e.EffectId == HavenBagThemeItemHandler.UnlockThemeEffect && e.Value == Theme);
            await using var pipe = await ClientPipe.OpenAsync(Account, first, 191105026);
            using (SessionContext.Push(pipe.Session))
            {
                Equipment.LoadFrom(first);
                await ItemUseHandler.UseAsync(pipe.Session, new ObjectUseRequest(checked((int)uid)));
                Assert.Equal(1, (await pipe.NextEvent<ObjectQuantityEvent>()).Object.Quantity);
                Assert.Contains(Theme, (await pipe.NextEvent<HavenBagPackListEvent>()).PacksId);
                Assert.Equal(2, (await pipe.NextEvent<HavenBagRoomUpdateEvent>()).Preview.Count);
                await pipe.NextEvent<InventoryWeightEvent>();
                Assert.True(HavenBagAccess.OwnsTheme(Account, Theme));
                Assert.Equal(1, Equipment.ByUid(uid)!.Quantity);
                await ItemUseHandler.UseAsync(pipe.Session, new ObjectUseRequest(checked((int)uid)));
                Assert.Equal(1, Equipment.ByUid(uid)!.Quantity);
                Assert.Equal(1, DatabaseManager.LoadInventory(first).Single(i => i.Uid == uid).Quantity);
            }
            Assert.Equal(2, HavenBagAccess.RoomsFor(second));
            Assert.Contains(Theme, HavenBagAccess.ThemesFor(DatabaseManager.AccountIdOfCharacter(second)));
        }
        finally { Cleanup(first, second); }
    }

    [Fact]
    public void Storage_failure_during_theme_unlock_keeps_the_native_item()
    {
        Initialize();
        long character = Create("Shop-Haven-Rollback");
        long uid = DatabaseManager.NextItemUid();
        Assert.True(DatabaseManager.InsertCharacterItem(uid, character, Pack, 1, Equipment.Bag, "[]"));
        try
        {
            Assert.False(HavenBagAccess.OwnsTheme(Account, Theme));
            using (var connection = Open())
            using (var trigger = connection.CreateCommand())
            {
                trigger.CommandText = $"""
                    CREATE TRIGGER reject_shop_havenbag BEFORE INSERT ON AccountHavenBagThemes
                    WHEN NEW.AccountId={Account}
                    BEGIN SELECT RAISE(ABORT,'forced unlock failure'); END;
                    """;
                trigger.ExecuteNonQuery();
            }
            Assert.False(HavenBagAccess.ConsumeThemeItem(Account, character, uid, Pack, 1, Theme));
            Assert.Equal(1, DatabaseManager.LoadInventory(character).Single(i => i.Uid == uid).Quantity);
            Assert.False(HavenBagAccess.OwnsTheme(Account, Theme));
        }
        finally { Cleanup(character); }
    }

    [Fact]
    public async Task Forged_theme_and_room_requests_do_not_bypass_the_account_entitlements()
    {
        Initialize();
        long character = Create("Shop-Haven-Guard");
        try
        {
            Assert.False(HavenBagAccess.OwnsTheme(Account, Theme));
            Assert.Equal(2, HavenBagStore.RoomsOf(character).Count);
            await using var pipe = await ClientPipe.OpenAsync(Account, character, Merkasako.MapOfTheme(1));
            using (SessionContext.Push(pipe.Session))
            {
                await MerkasakoHandler.ChangeThemeAsync(pipe.ToClient,
                    ConnectionProtocol.Push(Op.Jbt, Pb.New().Var(1, Theme).Build()));
                Assert.Equal(1, HavenBagStore.ThemeOfRoom(character, 0));
                await MerkasakoHandler.ChangeRoomAsync(pipe.ToClient,
                    ConnectionProtocol.Push(Op.Jbl, Pb.New().Var(1, 2).Build()));
                Assert.Equal(0, HavenBagStore.CurrentRoom(character));
            }
        }
        finally { Cleanup(character); }
    }
}
