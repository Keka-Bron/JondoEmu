using System.Collections.Specialized;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Network;

/// <summary>A player on the website, from signing in to signing out, with an account of the game.</summary>
[Collection("LoginThrottle")]
public sealed class WebApiFlowTests : IDisposable
{
    private readonly string _login = "web" + Guid.NewGuid().ToString("N")[..12];
    private const string Password = "a-password-1";
    private readonly long _account;

    public WebApiFlowTests()
    {
        LoginThrottle.Clear();
        if (!File.Exists(Paths.AuthDb)) return;
        Assert.True(DatabaseManager.RegisterNewAccount(_login, Password, _login, "", out string error), error);
        _account = DatabaseManager.AccountIdOf(_login);
    }

    public void Dispose()
    {
        LoginThrottle.Clear();
        if (_account <= 0) return;
        WebSessionStore.Current.CloseAll(_account);
        Sql("DELETE FROM Accounts WHERE Id = $id;");
    }

    private object? Sql(string sql)
    {
        using var db = new SqliteConnection(Paths.AuthConnectionString);
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("$id", _account);
        return command.ExecuteScalar();
    }

    private static async Task<(int Status, JsonElement Body)> Call(string method, string route, string? token = null, object? body = null, string ip = "192.0.2.1", string query = "")
    {
        var values = new NameValueCollection();
        foreach (string pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries)) values.Add(pair.Split('=')[0], pair.Split('=')[1]);
        var reply = await WebApi.RespondAsync(WebApi.Read(method, WebApi.Prefix + route, values, token == null ? null : "Bearer " + token,
            body == null ? "" : JsonSerializer.Serialize(body), ip));
        return (reply.Status, JsonDocument.Parse(reply.Json).RootElement);
    }

    private async Task<string> SignIn()
    {
        var (status, body) = await Call("POST", "login", body: new { login = _login, password = Password });
        Assert.Equal(200, status);
        return body.GetProperty("token").GetString()!;
    }

    [Fact]
    public async Task Signing_in_leaves_the_launcher_and_the_game_alone()
    {
        if (_account <= 0) return;
        DatabaseManager.SetLauncherToken(_account, "launcher-" + _login);
        DatabaseManager.SetGameToken(_account, "game-" + _login);
        string token = await SignIn();

        Assert.Equal("launcher-" + _login, Sql("SELECT LauncherToken FROM Accounts WHERE Id = $id;"));
        Assert.Equal("game-" + _login, Sql("SELECT GameToken FROM Accounts WHERE Id = $id;"));
        // Nor does it start a client.
        Assert.Equal(401, ControlApi.Responder(Contract.Prefijo + "lanzamiento", "POST", JsonSerializer.Serialize(new { token }))!.Value.Codigo);

        var (status, me) = await Call("GET", "me", token);
        Assert.Equal(200, status);
        Assert.Equal(_account, me.GetProperty("account").GetProperty("id").GetInt64());
        Assert.Equal(200, (await Call("POST", "logout", token)).Status);
        Assert.Equal(401, (await Call("GET", "me", token)).Status);
    }

    [Fact]
    public async Task One_visitor_guessing_does_not_shut_the_others_out()
    {
        if (_account <= 0) return;
        for (int i = 0; i < LoginThrottle.MaxAttempts; i++)
            Assert.Equal(401, (await Call("POST", "login", body: new { login = "nobody" + i, password = "x" }, ip: "192.0.2.66")).Status);
        Assert.Equal(429, (await Call("POST", "login", body: new { login = _login, password = Password }, ip: "192.0.2.66")).Status);
        await SignIn();
    }

    [Fact]
    public async Task The_rankings_and_a_sheet_are_read()
    {
        if (_account <= 0) return;
        string token = await SignIn();
        foreach (string board in new[] { "experience", "achievements", "koliseo", "dreams" })
        {
            var (status, body) = await Call("GET", "ladders/" + board, token);
            Assert.Equal(200, status);
            Assert.InRange(body.GetProperty("lines").GetArrayLength(), 0, Ladders.Shown);
        }
        Assert.Equal(400, (await Call("GET", "ladders/koliseo", token, query: "mode=9")).Status);
        Assert.Equal(404, (await Call("GET", "characters/999999999999", token)).Status);

        if (Ladders.Experience(0).FirstOrDefault(l => PlayerCardPrivacy.Read(l.Who.Id) == PlayerCardPrivacy.Public) is not { } first) return;
        var (found, sheet) = await Call("GET", "characters/" + first.Who.Id, token);
        Assert.Equal(200, found);
        Assert.Equal(first.Who.Name, sheet.GetProperty("character").GetProperty("name").GetString());
        Assert.Equal(first.Rank, sheet.GetProperty("ranking").GetProperty("experience").GetProperty("rank").GetInt32());
        Assert.True(sheet.GetProperty("equipment").TryGetProperty("items", out _));
        Assert.NotEqual(0, sheet.GetProperty("general").GetProperty("jobs").GetArrayLength());
    }

    [Fact]
    public async Task What_a_character_hides_only_its_owner_and_an_administrator_see()
    {
        if (_account <= 0 || Ladders.Experience(0).FirstOrDefault() is not { } someone) return;
        long id = someone.Who.Id;
        int before = PlayerCardPrivacy.Read(id);
        using var world = new SqliteConnection(Paths.WorldConnectionString);
        world.Open();
        string token = await SignIn();
        try
        {
            PlayerCardPrivacy.Save(world, id, 1);   // general alone
            var (status, sheet) = await Call("GET", "characters/" + id, token);
            Assert.Equal(200, status);
            Assert.False(sheet.TryGetProperty("equipment", out _));
            Assert.False(sheet.TryGetProperty("ranking", out _));
            PlayerCardPrivacy.Save(world, id, 0);
            Assert.Equal(403, (await Call("GET", "characters/" + id, token)).Status);
            Sql("UPDATE Accounts SET Role = 5 WHERE Id = $id;");
            Assert.True((await Call("GET", "characters/" + id, token)).Body.TryGetProperty("equipment", out _));
        }
        finally { PlayerCardPrivacy.Save(world, id, before); }
    }

    [Fact]
    public async Task The_role_is_asked_each_time()
    {
        if (_account <= 0) return;
        string token = await SignIn();
        foreach (string route in new[] { "metrics", "logs", "players", "events", "settings", "mods", "games" })
            Assert.Equal(403, (await Call("GET", "admin/" + route, token)).Status);
        Assert.Equal(403, ControlApi.Responder(Contract.Prefijo + "conectados", "POST", JsonSerializer.Serialize(new { token }))!.Value.Codigo);

        Sql("UPDATE Accounts SET Role = 5 WHERE Id = $id;");
        foreach (string route in new[] { "metrics", "logs", "players", "events", "settings", "mods", "games" })
            Assert.Equal(200, (await Call("GET", "admin/" + route, token)).Status);
        Assert.Equal(200, ControlApi.Responder(Contract.Prefijo + "conectados", "POST", JsonSerializer.Serialize(new { token }))!.Value.Codigo);
        // Refused before anything is written.
        Assert.Equal(400, (await Call("PATCH", "admin/settings", token, new { ServerId = 1 })).Status);
        Assert.Equal(400, (await Call("PATCH", "admin/events", token, new { kwismas = "perhaps" })).Status);
        Assert.Equal(400, (await Call("PATCH", "admin/mods", token, new { serverMods = new[] { "../elsewhere.dll" } })).Status);

        Sql("UPDATE Accounts SET Role = 1 WHERE Id = $id;");
        Assert.Equal(403, (await Call("GET", "admin/metrics", token)).Status);
    }
}
