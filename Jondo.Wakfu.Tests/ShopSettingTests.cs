using System.Net;
using System.Text.Json;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Shop;
using Xunit;

namespace Jondo.Wakfu.Tests;

/// <summary>The shop and its seed are the operator's to turn on, with the server going; until then there is nothing of them.</summary>
public sealed class ShopSettingTests : IAsyncLifetime
{
    private const byte Channel = 2, WorldChannel = 3;

    private readonly CharacterStore _store = new();
    private WakfuRules _rules = new();
    private WakfuServer _server = null!;

    public Task InitializeAsync()
    {
        _server = new WakfuServer(new WakfuSettings
        {
            Port = 0, Rules = () => _rules, Store = new ShopWallet(_store.Connection, simulateReloads: true) { SellsSeeds = () => _rules.AscensionSeed },
        }, new FakeAccounts(), _store.Storage, _ => { });
        _server.Start();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        _store.Dispose();
    }

    private async Task<JsonElement?> AskAsync(string path, object? body, string? key = null)
    {
        using var http = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri($"http://127.0.0.1:{_server.Port}") };
        if (key is not null)
            http.DefaultRequestHeaders.Authorization = new("Bearer", key);
        try
        {
            using var answer = body is null ? await http.GetAsync(path) : await http.PostAsync(path, new StringContent(JsonSerializer.Serialize(body)));
            return answer.StatusCode == HttpStatusCode.OK ? JsonDocument.Parse(await answer.Content.ReadAsStringAsync()).RootElement.Clone() : null;
        }
        catch (HttpRequestException)
        {
            return null;
        }
    }

    [Fact]
    public void Both_are_off_unless_the_operator_says_so() => Assert.True(new WakfuRules() is { Shop: false, AscensionSeed: false });

    [Fact]
    public async Task It_opens_and_shuts_with_the_server_going()
    {
        const string articles = "/fr/shops/wakfu_ingame/articles:search", purse = "/json/Ankama/v5/Money/OgrinsAmount";
        long id = _store.Add(new WakfuCharacter(0, 3, "Belnador", 8, [1, 2], new Jondo.Wakfu.Server.World.Place(1071, 0, 0, 0)) { IsNew = false })!.Id;
        (FakeClient client, _) = await FakeClient.ArriveAsync(_server.Port, "one");
        using FakeClient own = client;
        await client.SayAsync("CharacterSelectionRequest", Channel, new WireWriter().Long(id).LongText("Belnador").ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", WorldChannel, "es"u8.ToArray());

        Assert.Null(await AskAsync(articles, new { text = "Sentai" }));

        _rules = _rules with { Shop = true };
        Assert.Equal(1, (await AskAsync(articles, new { text = "Sentai" }))!.Value.GetProperty("count").GetInt32());
        await client.SayAsync("HaapiApiKeyRequest", WorldChannel, []);
        WireReader session = await client.WaitForAsync("CatalogSession");
        string key = KeyOf(session);
        Assert.Equal(0, (await AskAsync(purse, null, key))!.Value.GetProperty("amount").GetInt32());
        // Nobody has a purse without a key of its own from the game, and the seed is a matter apart.
        Assert.Null(await AskAsync(purse, null, "pts-" + new string('A', 48)));
        Assert.Equal(0, (await AskAsync(articles, new { text = "ascension" }, key))!.Value.GetProperty("count").GetInt32());
        _rules = _rules with { AscensionSeed = true };
        Assert.Equal(1, (await AskAsync(articles, new { text = "ascension" }, key))!.Value.GetProperty("count").GetInt32());

        _rules = new();
        Assert.Null(await AskAsync(purse, null, key));
    }

    private static string KeyOf(WireReader session)
    {
        string text = System.Text.Encoding.ASCII.GetString(session.Raw(session.Left));
        return text.Substring(text.IndexOf("pts-", StringComparison.Ordinal), 52);
    }

    [Theory]
    [InlineData("en", "confirm")]
    [InlineData("es", "confirmar")]
    [InlineData("fr", "confirmer")]
    [InlineData("pt", "confirmar")]
    [InlineData("ru", "подтвердить")]
    public void The_seed_speaks_the_language_of_the_player_and_takes_its_word(string language, string word)
    {
        string asks = Texts.SeedAsks(language, 2, "Belnador", 245);
        Assert.Contains($".ascension {word} ", asks);
        Assert.True(ShopWallet.IsConfirmed($".ascension {word}"));
        Assert.False(ShopWallet.IsConfirmed(".ascension"));
        Func<string, string>[] all =
        [
            Texts.NoSeed, each => Texts.SeedAsks(each, 2, "Belnador", 245), Texts.SeedNotNow, Texts.SeedAtTop, each => Texts.SeedNeedsRoom(each, 4),
            Texts.SeedDoesNotFit, Texts.SeedChanged, each => Texts.SeedDone(each, "Belnador", 245),
        ];
        Assert.All(all, text => Assert.Single(new[] { "en", "es", "fr", "pt", "ru" }, other => text(other) == text(language)));
    }
}
