using System.Collections.Specialized;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Mods;
using Jondo.Unity.Server.Network;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Server.Tests;

/// <summary>The website's sessions, whose address counts as the caller's, and what its routes refuse.</summary>
public sealed class WebApiTests : IDisposable
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"jondo-web-{Guid.NewGuid():N}.db");
    private string Connection => $"Data Source={_file}";

    public void Dispose()
    {
        using (var db = new SqliteConnection(Connection)) SqliteConnection.ClearPool(db);
        File.Delete(_file);
    }

    [Fact]
    public void A_session_outlives_the_server_and_is_not_stored_readable()
    {
        var (token, expires) = new WebSessionStore(Connection).Open(7, Noon);
        Assert.Equal(Noon + WebSessionStore.Lifetime, expires);
        // Another store on the same file: the server started again.
        Assert.Equal(7, new WebSessionStore(Connection).Resolve(token, Noon));

        using var db = new SqliteConnection(Connection);
        db.Open();
        using var read = db.CreateCommand();
        read.CommandText = "SELECT TokenHash FROM WebSessions;";
        Assert.DoesNotContain(token[WebSessionStore.Prefix.Length..], (string)read.ExecuteScalar()!);
    }

    [Fact]
    public void A_session_ends_unused_too_old_or_closed()
    {
        var store = new WebSessionStore(Connection);
        string unused = store.Open(1, Noon).Token;
        Assert.Equal(0, store.Resolve(unused, Noon + WebSessionStore.Idle));

        // Used every few hours, it still ends with its lifetime.
        string used = store.Open(1, Noon).Token;
        for (var at = Noon; at < Noon + WebSessionStore.Lifetime; at += TimeSpan.FromHours(20)) Assert.Equal(1, store.Resolve(used, at));
        Assert.Equal(0, store.Resolve(used, Noon + WebSessionStore.Lifetime));

        string closed = store.Open(1, Noon).Token, other = store.Open(1, Noon).Token, neighbour = store.Open(2, Noon).Token;
        store.Close(closed);
        Assert.Equal(0, store.Resolve(closed, Noon));
        Assert.Equal(1, store.Resolve(other, Noon));
        string kept = store.Open(1, Noon).Token;
        store.CloseAll(1, except: kept);
        Assert.Equal(0, store.Resolve(other, Noon));
        Assert.Equal(1, store.Resolve(kept, Noon));
        Assert.Equal(1, store.Count(1, Noon));
        store.CloseAll(1);
        Assert.Equal(0, store.Resolve(kept, Noon));
        Assert.Equal(2, store.Resolve(neighbour, Noon));
    }

    [Fact]
    public void An_account_keeps_its_newest_sessions()
    {
        var store = new WebSessionStore(Connection);
        var tokens = Enumerable.Range(0, WebSessionStore.PerAccount + 1).Select(i => store.Open(1, Noon.AddSeconds(i)).Token).ToArray();
        Assert.Equal(0, store.Resolve(tokens[0], Noon));
        Assert.All(tokens[1..], token => Assert.Equal(1, store.Resolve(token, Noon)));
    }

    [Theory]
    [InlineData(null, "10.0.0.5", "1.2.3.4", "10.0.0.5")]                       // nobody is trusted unless asked
    [InlineData("10.0.0.0/8", "10.0.0.5", "1.2.3.4", "1.2.3.4")]
    [InlineData("10.0.0.0/8", "10.0.0.5", null, "10.0.0.5")]
    [InlineData("10.0.0.0/8", "203.0.113.9", "1.2.3.4", "203.0.113.9")]         // a stranger's header
    [InlineData("10.0.0.0/8", "10.0.0.5", "9.9.9.9, 1.2.3.4", "1.2.3.4")]       // what the caller claimed stays out
    [InlineData("10.0.0.0/8", "10.0.0.5", "1.2.3.4, 10.0.0.7", "1.2.3.4")]      // two proxies
    [InlineData("127.0.0.1", "::ffff:127.0.0.1", "1.2.3.4:5678", "1.2.3.4")]
    [InlineData("127.0.0.1, ::1", "::1", "2001:db8::1", "2001:db8::1")]
    [InlineData("10.0.0.0/8, nonsense", "10.0.0.5", "nonsense", "10.0.0.5")]
    public void Only_a_trusted_proxy_says_who_calls(string? trusted, string remote, string? header, string client)
        => Assert.Equal(client, new TrustedProxies(trusted).ClientOf(IPAddress.Parse(remote), header));

    [Theory]
    [InlineData("GET", "me", 401)]
    [InlineData("GET", "ladders/experience", 401)]
    [InlineData("GET", "characters/1", 401)]
    [InlineData("GET", "account", 401)]
    [InlineData("POST", "account/password", 401)]
    [InlineData("POST", "account/nickname/confirm", 401)]
    [InlineData("GET", "admin/settings", 401)]
    [InlineData("POST", "admin/shutdown", 401)]
    [InlineData("GET", "login", 405)]
    [InlineData("GET", "nowhere", 404)]
    public async Task Without_a_session_nothing_opens(string method, string route, int status)
    {
        // A launcher's or a game's token is not a site session either.
        foreach (string? header in new[] { null, "Bearer " + Guid.NewGuid().ToString("N") })
        {
            var request = WebApi.Read(method, WebApi.Prefix + route, new NameValueCollection(), header, "", "192.0.2.1");
            Assert.Equal(status, (await WebApi.RespondAsync(request)).Status);
        }
    }

    [Fact]
    public void Settings_take_what_the_window_would_and_nothing_else()
    {
        var settings = new ServerSettings();
        WebApi.Set(settings, "experienceBonusPercent", 250);
        WebApi.Set(settings, "Hardcore", true);
        WebApi.Set(settings, "WelcomeMessage", "  Hola ");
        WebApi.Set(settings, "RandomLootChancePercent", 12.5);
        WebApi.Set(settings, "OsatopiaDailyRotation", new JsonArray(29, 34));
        Assert.Equal((250, true, "Hola", 12.5), (settings.ExperienceBonusPercent, settings.Hardcore, settings.WelcomeMessage, settings.RandomLootChancePercent));
        Assert.Equal([29, 34], settings.OsatopiaDailyRotation);

        foreach (var (key, value) in new (string, JsonNode?)[]
        {
            ("ExperienceBonusPercent", -1), ("ExperienceBonusPercent", 10_001), ("ExperienceBonusPercent", "9"), ("ExperienceBonusPercent", null),
            ("ExperienceBonusPercent", 1.5), ("Hardcore", 1), ("WelcomeMessage", new string('a', 301)), ("OsatopiaDailyRotation", new JsonArray(1)),
            ("ServerId", 5), ("ServerMods", new JsonArray()), ("FailOnServerModError", true),
        })
            Assert.ThrowsAny<Exception>(() => WebApi.Set(settings, key, value));
        Assert.Equal(250, settings.ExperienceBonusPercent);
    }

    [Fact]
    public void A_mod_setting_keeps_to_its_shape_its_limits_and_its_options()
    {
        var schema = ServerModConfiguration.Read(JsonDocument.Parse("""
            { "id": "x", "settings": { "fields": [
                { "key": "n", "type": "integer", "default": 5, "minimum": 1, "maximum": 10 },
                { "key": "c", "type": "choice", "default": "a", "options": [ { "value": "a" }, { "value": "b" } ] } ] } }
            """).RootElement)!;
        Assert.True(WebApi.Fits(schema.Fields[0], 10));
        Assert.False(WebApi.Fits(schema.Fields[0], 11));
        Assert.False(WebApi.Fits(schema.Fields[0], "5"));
        Assert.True(WebApi.Fits(schema.Fields[1], "b"));
        Assert.False(WebApi.Fits(schema.Fields[1], "z"));
    }
}
