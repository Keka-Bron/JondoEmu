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

    /// <summary>The databases with their tables, whichever test comes first.</summary>
    private static readonly Lazy<bool> Prepared = new(() => { DatabaseManager.Initialize(); return true; });

    public WebApiFlowTests()
    {
        LoginThrottle.Clear();
        if (!File.Exists(Paths.WorldDb)) return;
        _ = Prepared.Value;
        Assert.True(DatabaseManager.RegisterNewAccount(_login, Password, _login, "", out string error), error);
        _account = DatabaseManager.AccountIdOf(_login);
    }

    public void Dispose()
    {
        LoginThrottle.Clear();
        if (_account <= 0) return;
        WebSessionStore.Current.CloseAll(_account);
        Sql("DELETE FROM Accounts WHERE Id = $id;");
        using var world = new SqliteConnection(Paths.WorldConnectionString);
        world.Open();
        using var clean = world.CreateCommand();
        AccountPublicIdentity.EnsureSchema(world);
        clean.CommandText = "DELETE FROM AccountPublicIdentities WHERE AccountId = $id;";
        clean.Parameters.AddWithValue("$id", _account);
        clean.ExecuteNonQuery();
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
    public async Task A_new_password_puts_out_whoever_knew_the_old_one()
    {
        if (_account <= 0) return;
        string launcher = "launcher-" + _login;
        DatabaseManager.SetLauncherToken(_account, launcher);
        ClientLaunchRegistry.RegisterToken(_account, launcher);
        string token = await SignIn(), other = await SignIn();

        var (status, account) = await Call("GET", "account", token);
        Assert.Equal(200, status);
        Assert.Equal(_login, account.GetProperty("login").GetString());
        Assert.Equal(2, account.GetProperty("sessions").GetInt32());

        const string changed = "another-password-2";
        Assert.Equal(403, (await Call("POST", "account/password", token, new { current = "wrong", password = changed })).Status);
        Assert.Equal(400, (await Call("POST", "account/password", token, new { current = Password, password = " a " })).Status);
        Assert.Equal(200, (await Call("GET", "me", other)).Status);
        Assert.Equal(_account, ClientLaunchRegistry.ResolveToken(launcher));

        Assert.Equal(200, (await Call("POST", "account/password", token, new { current = Password, password = changed })).Status);
        Assert.Equal(200, (await Call("GET", "me", token)).Status);
        Assert.Equal(401, (await Call("GET", "me", other)).Status);
        Assert.Equal(0, ClientLaunchRegistry.ResolveToken(launcher));
        Assert.Equal(401, (await Call("POST", "login", body: new { login = _login, password = Password })).Status);
        Assert.Equal(200, (await Call("POST", "login", body: new { login = _login, password = changed })).Status);
    }

    [Fact]
    public async Task A_nickname_follows_the_rules_of_the_launcher_service()
    {
        if (_account <= 0) return;
        string token = await SignIn();
        var (status, refused) = await Call("POST", "account/nickname", token, new { nickname = "1" });
        Assert.Equal((400, "nickname_invalid"), (status, refused.GetProperty("error").GetString()));

        // An account without ogrines gets its quote, and nothing changes when it cannot pay.
        string wanted = "N" + _login[3..];
        var (quoted, quote) = await Call("POST", "account/nickname", token, new { nickname = wanted });
        Assert.Equal(200, quoted);
        var paid = await Call("POST", "account/nickname/confirm", token,
            new { quote = quote.GetProperty("quote").GetString(), amount = quote.GetProperty("amount").GetInt64() });
        Assert.Equal((402, "insufficient_ogrines"), (paid.Status, paid.Body.GetProperty("error").GetString()));
        Assert.Equal(_login, (await Call("GET", "account", token)).Body.GetProperty("nickname").GetString());
    }

    [Fact]
    public async Task An_administrator_changes_an_account_for_its_owner()
    {
        if (_account <= 0) return;
        string login = "adm" + _login[3..];
        Assert.True(DatabaseManager.RegisterNewAccount(login, Password, login, "", out string error), error);
        long id = DatabaseManager.AccountIdOf(login);
        try
        {
            string owner = await SignIn();
            var (_, signed) = await Call("POST", "login", body: new { login, password = Password });
            string admin = signed.GetProperty("token").GetString()!, route = "admin/accounts/" + _account;
            // Not before having the role.
            Assert.Equal(403, (await Call("GET", "admin/accounts", admin)).Status);
            Assert.Equal(403, (await Call("POST", route + "/password", admin, new { password = "stolen-1" })).Status);
            Assert.True(DatabaseManager.SetAccountRole(login, 5, out _));

            var found = (await Call("GET", "admin/accounts", admin, query: "search=" + _login)).Body;
            Assert.Equal(_account, Assert.Single(found.GetProperty("accounts").EnumerateArray()).GetProperty("id").GetInt64());
            var (status, sheet) = await Call("GET", route, admin);
            Assert.Equal((200, _login), (status, sheet.GetProperty("account").GetProperty("login").GetString()));
            Assert.Equal(404, (await Call("GET", "admin/accounts/999999999999", admin)).Status);

            string nickname = "N" + _login[3..];
            Assert.Equal(200, (await Call("POST", route + "/nickname", admin, new { nickname })).Status);
            var renamed = (await Call("GET", "account", owner)).Body;
            Assert.Equal(nickname, renamed.GetProperty("nickname").GetString());
            Assert.False(renamed.TryGetProperty("nicknameAvailableAt", out _));   // their own change is not used up
            Assert.Equal(409, (await Call("POST", route + "/nickname", admin, new { nickname = login })).Status);

            const string given = "given-password-3";
            Assert.Equal(200, (await Call("POST", route + "/password", admin, new { password = given })).Status);
            Assert.Equal(401, (await Call("GET", "me", owner)).Status);
            Assert.Equal(200, (await Call("POST", "login", body: new { login = _login, password = given })).Status);
            Assert.Equal(1, (await Call("POST", route + "/logout-all", admin)).Body.GetProperty("closed").GetInt32());
            // Their own password asks for the current one.
            Assert.Equal(409, (await Call("POST", $"admin/accounts/{id}/password", admin, new { password = given })).Status);
        }
        finally
        {
            WebSessionStore.Current.CloseAll(id);
            using var db = new SqliteConnection(Paths.AuthConnectionString);
            db.Open();
            using var delete = db.CreateCommand();
            delete.CommandText = "DELETE FROM Accounts WHERE Id = $id;";
            delete.Parameters.AddWithValue("$id", id);
            delete.ExecuteNonQuery();
        }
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

        // One of its own: the first of the ranking can be another test's, made of a bare row.
        long id = DatabaseManager.CreateCharacter(_account, 1, "Web-Clasificado", 8, 0, 1,
            [-1, -1, -1, -1, -1], 191105026, 50, 0, 0, []);
        Assert.True(id > 0);
        try
        {
            DatabaseManager.SaveJobExperience(_account, 1, 26, 20);
            var first = (await Call("GET", "ladders/experience", token, query: "search=Web-Clasificado")).Body.GetProperty("lines").EnumerateArray()
                .Single(l => l.GetProperty("character").GetProperty("id").GetInt64() == id);
            var (found, sheet) = await Call("GET", "characters/" + id, token);
            Assert.Equal(200, found);
            Assert.Equal(first.GetProperty("character").GetProperty("name").GetString(), sheet.GetProperty("character").GetProperty("name").GetString());
            Assert.True(first.GetProperty("rank").GetInt32() > 0);
            Assert.True(sheet.GetProperty("ranking").GetProperty("experience").GetProperty("rank").GetInt32() > 0);
            Assert.True(sheet.GetProperty("equipment").TryGetProperty("items", out _));
            Assert.Equal(1, sheet.GetProperty("general").GetProperty("jobs").GetArrayLength());
        }
        finally
        {
            DatabaseManager.DeleteCharacter(id, _account);
        }
    }

    [Fact]
    public async Task The_rankings_leave_the_administrators_out()
    {
        if (_account <= 0) return;
        string token = await SignIn();
        long id;
        using var world = new SqliteConnection(Paths.WorldConnectionString);
        world.Open();
        using (var create = world.CreateCommand())
        {
            // Experience enough to be the first of the ranking.
            create.CommandText = "INSERT INTO Characters (AccountId, Name, Breed, Sex, Level, Experience) VALUES ($a, $n, 8, 0, 200, 9000000000000000000); SELECT last_insert_rowid();";
            create.Parameters.AddWithValue("$a", _account);
            create.Parameters.AddWithValue("$n", _login);
            id = Convert.ToInt64(create.ExecuteScalar());
        }
        try
        {
            async Task<JsonElement> Board(string query = "") => (await Call("GET", "ladders/experience", token, query: query)).Body;
            var before = await Board();
            Assert.Contains(id, before.GetProperty("lines").EnumerateArray().Select(l => l.GetProperty("character").GetProperty("id").GetInt64()));
            Assert.Equal(1, before.GetProperty("mine").GetArrayLength());
            Assert.Equal(1, (await Board("search=" + _login)).GetProperty("lines").GetArrayLength());

            Sql("UPDATE Accounts SET Role = 5 WHERE Id = $id;");
            var after = await Board();
            // Not by how many there are: other tests make characters in this world meanwhile, and take them away.
            Assert.DoesNotContain(id, after.GetProperty("lines").EnumerateArray().Select(l => l.GetProperty("character").GetProperty("id").GetInt64()));
            Assert.Equal(0, after.GetProperty("mine").GetArrayLength());
            Assert.Equal(0, (await Board("search=" + _login)).GetProperty("lines").GetArrayLength());
            // No gap where the administrator was.
            Assert.Equal(Enumerable.Range(1, after.GetProperty("lines").GetArrayLength()),
                after.GetProperty("lines").EnumerateArray().Select(l => l.GetProperty("rank").GetInt32()));
            var ranking = (await Call("GET", "characters/" + id, token)).Body.GetProperty("ranking");
            Assert.False(ranking.TryGetProperty("experience", out _));
        }
        finally
        {
            using var clean = world.CreateCommand();
            clean.CommandText = "DELETE FROM Characters WHERE Id = $c;";
            clean.Parameters.AddWithValue("$c", id);
            clean.ExecuteNonQuery();
        }
    }

    [Fact]
    public async Task The_rankings_can_leave_the_bots_out()
    {
        if (_account <= 0) return;
        string token = await SignIn(), name = "Jondobot-" + _login;
        using var world = new SqliteConnection(Paths.WorldConnectionString);
        world.Open();
        void Run(string sql)
        {
            using var command = world.CreateCommand();
            command.CommandText = sql;
            command.Parameters.AddWithValue("$a", _account);
            command.Parameters.AddWithValue("$n", name);
            command.ExecuteNonQuery();
        }
        Run("INSERT INTO Characters (AccountId, Name, Breed, Sex, Level, Experience) VALUES ($a, $n, 8, 0, 200, 9000000000000000000);");
        try
        {
            async Task<JsonElement> Board(string query) => (await Call("GET", "ladders/experience", token, query: query)).Body;
            // Not «the first»: another test's character can stand above it meanwhile.
            static string?[] Names(JsonElement board) => board.GetProperty("lines").EnumerateArray().Select(l => l.GetProperty("character").GetProperty("name").GetString()).ToArray();
            Assert.Contains(name, Names(await Board("")));
            var without = await Board("hideBots=1");
            Assert.DoesNotContain(name, Names(without));
            Assert.All(without.GetProperty("lines").EnumerateArray().Take(1), l => Assert.Equal(1, l.GetProperty("rank").GetInt32()));
            Assert.Equal(0, (await Board("hideBots=1&search=" + name)).GetProperty("lines").GetArrayLength());
            Assert.Equal(1, (await Board("search=" + name)).GetProperty("lines").GetArrayLength());
        }
        finally { Run("DELETE FROM Characters WHERE AccountId = $a AND Name = $n;"); }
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
            Assert.False(sheet.GetProperty("statistics").TryGetProperty("economy", out _));
            PlayerCardPrivacy.Save(world, id, 0);
            Assert.Equal(403, (await Call("GET", "characters/" + id, token)).Status);
            Sql("UPDATE Accounts SET Role = 5 WHERE Id = $id;");
            var full = (await Call("GET", "characters/" + id, token)).Body;
            Assert.True(full.TryGetProperty("equipment", out _));
            Assert.True(full.GetProperty("statistics").TryGetProperty("economy", out _));
        }
        finally { PlayerCardPrivacy.Save(world, id, before); }
    }

    [Fact]
    public void The_statistics_say_what_the_command_does()
    {
        if (_account <= 0) return;
        var figures = new Dictionary<(string, long), long>
        {
            [("Wins", 1)] = 8, [("Losses", 1)] = 2, [("Abandons", 4)] = 1, [("SecondsPlayed", 0)] = 7200,
            [("KnockedOutBy", 31)] = 1, [("KnockedOutBy", 34)] = 3, [("WeaponHit", 0)] = 12, [("FightKamas", 0)] = 500,
        };
        for (int spell = 1; spell <= 12; spell++) figures[("SpellHit", spell)] = spell * 100;
        var counters = new Dictionary<(string, long), long> { [("EM", 31)] = 5, [("Ek", 31)] = 2, [("EM", 34)] = 6, [("Xc", 44)] = 9 };

        JsonElement Read(bool economy) => JsonSerializer.SerializeToElement(WebApi.Statistics(figures, counters, economy));
        var all = Read(true);
        Assert.Equal(2, all.GetProperty("fights").GetArrayLength());
        Assert.Equal((13, 31), (all.GetProperty("monsters").GetInt32(), all.GetProperty("prey").GetProperty("id").GetInt32()));
        Assert.Equal(34, all.GetProperty("nemesis").GetProperty("id").GetInt32());
        Assert.Equal(9, all.GetProperty("crafted").GetInt32());
        Assert.Equal(10, all.GetProperty("spellHits").GetArrayLength());
        Assert.Equal(1200, all.GetProperty("spellHits")[0].GetProperty("damage").GetInt32());
        Assert.Equal(0, all.GetProperty("weaponHits")[0].GetProperty("item").GetProperty("Id").GetInt32());
        Assert.Equal(500, all.GetProperty("economy").GetProperty("fightKamas").GetInt32());
        Assert.Equal(JsonValueKind.Null, Read(false).GetProperty("economy").ValueKind);
    }

    /// <summary>Every installation comes with an administrator whose password is public: from outside, it gives no orders until that is changed.</summary>
    [Fact]
    public async Task The_administrator_every_installation_has_is_not_answered_from_outside_with_its_first_password()
    {
        long keka = DatabaseManager.AccountIdOf(DatabaseManager.TestAccountLogin);
        Assert.True(keka > 0 && DatabaseManager.HasTestPassword(keka));
        Assert.False(DatabaseManager.HasTestPassword(_account));
        var (token, _) = WebSessionStore.Current.Open(keka, DateTimeOffset.UtcNow);
        try
        {
            var (status, refused) = await Call("GET", "admin/metrics", token);
            Assert.Equal((403, "default-password"), (status, refused.GetProperty("error").GetString()));
            Assert.Equal(200, (await Call("GET", "admin/metrics", token, ip: "127.0.0.1")).Status);
            Assert.Equal(200, (await Call("GET", "me", token)).Status);
        }
        finally { WebSessionStore.Current.Close(token); }
    }

    /// <summary>An administrator of its own, signed in, for the time of a test.</summary>
    private static async Task AsAdministrator(Func<string, long, Task> work)
    {
        string login = "adm" + Guid.NewGuid().ToString("N")[..12];
        Assert.True(DatabaseManager.RegisterNewAccount(login, Password, login, "", out string error), error);
        long id = DatabaseManager.AccountIdOf(login);
        void Run(string sql)
        {
            using var db = new SqliteConnection(Paths.AuthConnectionString);
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = sql;
            command.Parameters.AddWithValue("$id", id);
            command.ExecuteNonQuery();
        }
        try
        {
            Run("UPDATE Accounts SET Role = 5 WHERE Id = $id;");
            await work(WebSessionStore.Current.Open(id, DateTimeOffset.UtcNow).Token, id);
        }
        finally
        {
            WebSessionStore.Current.CloseAll(id);
            Run("DELETE FROM Accounts WHERE Id = $id;");
        }
    }

    private static string? ErrorOf(JsonElement body) => body.GetProperty("error").GetString();

    private JsonElement FromLauncher(string route, object body)
        => JsonDocument.Parse(ControlApi.Responder(Contract.Prefijo + route, "POST", JsonSerializer.Serialize(body), "192.0.2.1")!.Value.Json).RootElement;

    [Fact]
    public async Task An_inactive_account_signs_in_nowhere_until_an_administrator_activates_it()
    {
        if (_account <= 0) return;
        await AsAdministrator(async (admin, self) =>
        {
            string route = $"admin/accounts/{_account}/", token = await SignIn(), launcher = "launcher-" + _login;
            DatabaseManager.SetLauncherToken(_account, launcher);
            ClientLaunchRegistry.RegisterToken(_account, launcher);
            var launch = ClientLaunchRegistry.Register(_account, launcher, "hash-" + _login, "es", "198.51.100." + Random.Shared.Next(1, 255));
            Assert.True(ClientLaunchRegistry.TryConnect(launch.InstanceId, launch.Hash, out string open));
            Assert.Equal(403, (await Call("POST", route + "deactivate", token)).Status);
            Assert.Equal(405, (await Call("GET", route + "deactivate", admin)).Status);

            Assert.Equal(200, (await Call("POST", route + "deactivate", admin)).Status);
            Assert.Equal(401, (await Call("GET", "me", token)).Status);
            Assert.Equal(0, ClientLaunchRegistry.ResolveToken(launcher));
            // Nor does a client left open get a new token for it.
            Assert.False(ClientLaunchRegistry.TryGetByGameSession(open, out _));
            Assert.False(ClientLaunchRegistry.TryConnect(launch.InstanceId, launch.Hash, out _));
            var (status, refused) = await Call("POST", "login", body: new { login = _login, password = Password });
            Assert.Equal((403, "inactive"), (status, ErrorOf(refused)));
            // Not said to whoever does not know the password.
            (status, refused) = await Call("POST", "login", body: new { login = _login, password = "wrong" });
            Assert.Equal((401, "credentials"), (status, ErrorOf(refused)));
            Assert.False(FromLauncher("entrar", new { usuario = _login, clave = Password }).GetProperty("bien").GetBoolean());

            Assert.False((await Call("GET", $"admin/accounts/{_account}", admin)).Body.GetProperty("active").GetBoolean());
            var line = (await Call("GET", "admin/accounts", admin, query: "search=" + _login)).Body.GetProperty("accounts")[0];
            Assert.False(line.GetProperty("active").GetBoolean());

            Assert.Equal(200, (await Call("POST", route + "activate", admin)).Status);
            await SignIn();
            Assert.True(FromLauncher("entrar", new { usuario = _login, clave = Password }).GetProperty("bien").GetBoolean());

            (status, refused) = await Call("POST", $"admin/accounts/{self}/deactivate", admin);
            Assert.Equal((409, "protected-account"), (status, ErrorOf(refused)));
        });
    }

    [Fact]
    public async Task An_administrator_bans_an_account_and_lifts_it()
    {
        if (_account <= 0) return;
        await AsAdministrator(async (admin, self) =>
        {
            string route = $"admin/accounts/{_account}", token = await SignIn();
            try
            {
                Assert.False((await Call("GET", route, admin)).Body.TryGetProperty("ban", out _));
                Assert.Equal(200, (await Call("POST", route + "/ban", admin)).Status);
                Assert.True(Sanctions.IsBanned(_account));
                Assert.Equal(401, (await Call("GET", "me", token)).Status);
                var (status, refused) = await Call("POST", "login", body: new { login = _login, password = Password });
                Assert.Equal((403, "banned"), (status, ErrorOf(refused)));
                Assert.Equal(JsonValueKind.Object, (await Call("GET", route, admin)).Body.GetProperty("ban").ValueKind);
                (status, refused) = await Call("POST", $"admin/accounts/{self}/ban", admin);
                Assert.Equal((409, "protected-account"), (status, ErrorOf(refused)));

                Assert.Equal(200, (await Call("POST", route + "/unban", admin)).Status);
                await SignIn();

                // One given in the game, with its end, closes the site too and is lifted here.
                Sanctions.Add(_account, _login, TimeSpan.FromHours(1), 0);
                Assert.True((await Call("GET", route, admin)).Body.GetProperty("ban").TryGetProperty("until", out var until)
                    && until.GetDateTimeOffset() > DateTimeOffset.UtcNow);
                Assert.Equal(200, (await Call("POST", route + "/unban", admin)).Status);
                Assert.False(Sanctions.IsBanned(_account));
            }
            finally { Sanctions.Lift(_account); }
        });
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
#if !JONDO_MODERN_PROTOCOL
        // It is no file of the folder of mods, but the window has to offer it like the others.
        Assert.Contains("\"ascension\"", (await Call("GET", "admin/mods", token)).Body.ToString());
#endif
        // The mods of one game, and what is only for Wakfu: here it is not running.
        foreach (string game in new[] { GameVersion.Compiled.Key, "flash", "wakfu" })
            Assert.Equal(200, (await Call("GET", "admin/mods", token, query: "game=" + game)).Status);
        Assert.DoesNotContain("\"ascension\"", (await Call("GET", "admin/mods", token, query: "game=wakfu")).Body.ToString());
        Assert.Equal(404, (await Call("GET", "admin/mods", token, query: "game=tetris")).Status);
        Assert.Equal(0, (await Call("GET", "admin/challenges", token)).Body.GetProperty("territories").GetArrayLength());
        Assert.Equal(404, (await Call("POST", "admin/challenges", token, new { territory = 1, challenge = 1 })).Status);
        Assert.Equal(409, (await Call("POST", $"admin/accounts/{_account}/gift", token, new { item = "24029" }, query: "game=wakfu")).Status);
        Assert.Equal(404, (await Call("POST", $"admin/accounts/{_account}/gift", token, new { item = "24029" })).Status);

        // Refused before anything is written.
        Assert.Equal(400, (await Call("PATCH", "admin/settings", token, new { ServerId = 1 })).Status);
        Assert.Equal(400, (await Call("PATCH", "admin/events", token, new { kwismas = "perhaps" })).Status);
        Assert.Equal(400, (await Call("PATCH", "admin/mods", token, new { serverMods = new[] { "../elsewhere.dll" } })).Status);

        Sql("UPDATE Accounts SET Role = 1 WHERE Id = $id;");
        Assert.Equal(403, (await Call("GET", "admin/metrics", token)).Status);
        Assert.Equal(403, (await Call("POST", $"admin/accounts/{_account}/gift", token, new { item = "24029" }, query: "game=wakfu")).Status);
        Assert.Equal(403, (await Call("GET", "admin/challenges", token)).Status);
    }
}
