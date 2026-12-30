using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Mods;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Microsoft.Data.Sqlite;
using Xunit;

namespace StuffHelper.Tests;

public class StoragesRouteTests
{
    private const long Account = 8_981_000_001, Map = 191105026;
    private const int Worn = 44, Carried = 312, Kept = 303, Banked = 289;
    private static string Packages => Path.Combine(AppContext.BaseDirectory, "ServerModFixtures");

    [Fact]
    public async Task TheRouteSaysWhatTheAccountsOwnCharacterHasAndWhere()
    {
        var settings = ServerSettings.Read("""{"ServerMods":["stuffhelper"],"stuffhelper":{"Enabled":true}}""");
        using var mods = ServerModLoader.LoadConfigured(Packages, settings, Console.WriteLine);
        Assert.Contains(mods.ClientAssets, asset => asset.Name == "StuffHelper.dll");

        using var listener = Listen(out var http);
        using var _ = http;
        const string token = "stuffhelper-test-token";
        ClientLaunchRegistry.RegisterToken(Account, token);

        async Task<JsonElement> Ask(string body, int expected)
        {
            var pending = http.PostAsync("/api/stuffhelper/storages", new StringContent(body, Encoding.UTF8, "application/json"));
            var context = await listener.GetContextAsync().WaitAsync(http.Timeout);
            await HaapiServer.HandleHaapiRequestAsync(context, new ClientModCatalog(Packages, []), mods.ControlRoutes).WaitAsync(http.Timeout);
            using var answer = await pending;
            Assert.Equal(expected, (int)answer.StatusCode);
            using var parsed = JsonDocument.Parse(await answer.Content.ReadAsStringAsync());
            return parsed.RootElement.Clone();
        }

        const string mine = "{\"token\":\"" + token + "\"}";
        long id = DatabaseManager.CreateCharacter(Account, 1, "Sadi-Stuff", 10, 0, 1, [-1, -1, -1, -1, -1], Map, 50, 0, 0, [(Kept, 63)]);
        try
        {
            await Ask("""{"token":"nobody"}""", 401);
            await Ask(mine, 409);

            Assert.NotNull(StorageStacks.Put(StorageStacks.HavenBag(id), id, UidOf(id), 1));
            await using var client = await ClientPipe.OpenAsync(Account, id, Map, "Sadi-Stuff");
            var state = client.Session.State;
            state.Breed = 10;
            state.CharacterLevel = 50;
            state.StatStrength = 120;
            state.SetInventory(
            [
                new PlayerItem { Uid = 1, ItemId = Worn, Quantity = 1, Position = 0 },
                new PlayerItem { Uid = 2, ItemId = Carried, Quantity = 3, Position = 63 },
                new PlayerItem { Uid = 3, ItemId = Carried, Quantity = 4, Position = 63 },
            ]);
            Assert.True(await Bank.AddItemAsync(AccountOnServer.Of(client.Session), Banked, 9, ""));

            var own = await Ask(mine, 200);
            Assert.Equal(id, own.GetProperty("character").GetInt64());
            Assert.Equal((10, 50, 120, 0), (Number(own, "breed"), Number(own, "level"), Number(own, "strength"), Number(own, "agility")));
            Assert.Equal($"[[{Worn},1]]", own.GetProperty("worn").GetRawText());
            Assert.Equal($"[[{Carried},7]]", own.GetProperty("bag").GetRawText());
            Assert.Equal($"[[{Kept},1]]", own.GetProperty("havenBag").GetRawText());
            Assert.Equal($"[[{Banked},9]]", own.GetProperty("bank").GetRawText());
        }
        finally
        {
            StorageStacks.TakeAll((string)StorageStacks.HavenBag(id).Owner);
            Clear();
            DatabaseManager.DeleteCharacter(id, Account);
        }
    }

    private static int Number(JsonElement own, string name) => own.GetProperty(name).GetInt32();

    private static HttpListener Listen(out HttpClient http)
    {
        int port;
        using (var probe = new TcpListener(IPAddress.Loopback, 0))
        {
            probe.Start();
            port = ((IPEndPoint)probe.LocalEndpoint).Port;
        }
        string address = $"http://localhost:{port}/";
        var listener = new HttpListener();
        listener.Prefixes.Add(address);
        listener.Start();
        http = new HttpClient { BaseAddress = new Uri(address), Timeout = TimeSpan.FromSeconds(10) };
        return listener;
    }

    private static long UidOf(long character)
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "SELECT Uid FROM CharacterItems WHERE CharacterId = $id AND Gid = $gid;";
        command.Parameters.AddWithValue("$id", character);
        command.Parameters.AddWithValue("$gid", Kept);
        return (long)command.ExecuteScalar()!;
    }

    private static void Clear()
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "DELETE FROM BankItems WHERE AccountId = $id;";
        command.Parameters.AddWithValue("$id", Account);
        command.ExecuteNonQuery();
    }
}
