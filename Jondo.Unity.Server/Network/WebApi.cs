using System.Collections.Specialized;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Network;

/// <summary>
/// The website's routes, under <c>/api/web/</c>: sessions, rankings, character sheets and, for administrators, what the
/// server's window does (WebApi.Admin.cs). See docs/web-api.md.
/// </summary>
/// <remarks>
/// Meant for the site's own backend, which keeps the token: it travels in <c>Authorization: Bearer</c>, and no CORS
/// header is sent, so a page of another origin cannot read the answers.
/// </remarks>
internal static partial class WebApi
{
    internal const string Prefix = Contract.Prefijo + "web/";

    internal readonly record struct Reply(int Status, string Json);

    /// <param name="Path">What follows <see cref="Prefix"/>, split at the slashes.</param>
    internal sealed record Request(string Method, string[] Path, NameValueCollection Query, string? Token, string Body, string Ip);

    /// <summary>A request that cannot be served: its status and its code.</summary>
    private sealed class Refusal(int status, string code, string? about = null) : Exception(code)
    {
        internal Reply Reply => new(status, JsonSerializer.Serialize(new { error = Message, field = about }, Json));
    }

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
    };

    internal static bool Handles(string path) => path.StartsWith(Prefix, StringComparison.Ordinal);

    internal static Request Read(string method, string path, NameValueCollection query, string? authorization, string body, string ip)
    {
        const string bearer = "Bearer ";
        string? token = authorization?.StartsWith(bearer, StringComparison.OrdinalIgnoreCase) == true ? authorization[bearer.Length..].Trim() : null;
        return new(method.ToUpperInvariant(), path[Prefix.Length..].TrimEnd('/').Split('/').Select(Uri.UnescapeDataString).ToArray(), query, token, body, ip);
    }

    internal static async Task<Reply> RespondAsync(Request request)
    {
        try
        {
            return request.Path switch
            {
                ["login"] => Login(Only("POST", request)),
                ["logout"] => Logout(Only("POST", request)),
                ["logout-all"] => LogoutAll(Only("POST", request)),
                ["me"] => Me(Account(Only("GET", request))),
                ["account", .. var rest] => await AccountAsync(request, rest, Account(request)),
                ["ladders", var board] => Ladder(Only("GET", request), board, Account(request)),
                ["characters", var id] => Sheet(Account(Only("GET", request)), id),
                ["admin", .. var rest] => await AdminAsync(request, rest, Administrator(request)),
                _ => throw new Refusal(404, "route"),
            };
        }
        catch (Refusal refusal) { return refusal.Reply; }
        catch (Exception ex)
        {
            Console.WriteLine($"[Web] {request.Method} {string.Join('/', request.Path)} failed: {ex.GetType().Name}: {ex.Message}");
            return new(500, "{\"error\":\"internal\"}");
        }
    }

    private static Reply Ok(object body) => new(200, JsonSerializer.Serialize(body, Json));

    private static Request Only(string method, Request request)
        => request.Method == method ? request : throw new Refusal(405, "method");

    private static JsonObject BodyOf(Request request)
    {
        try
        {
            return JsonNode.Parse(request.Body.Length == 0 ? "{}" : request.Body) as JsonObject ?? throw new Refusal(400, "json");
        }
        catch (JsonException) { throw new Refusal(400, "json"); }
    }

    private static string Text(JsonObject body, string field)
        => body[field] is JsonValue value && value.TryGetValue(out string? text) ? text : throw new Refusal(400, "invalid", field);

    // ─── Sessions ───────────────────────────────────────────────────────────────────────

    private static long Account(Request request)
        => WebSessionStore.Current.Resolve(request.Token, DateTimeOffset.UtcNow) is > 0 and var account && ShutOut(account) == null
            ? account : throw new Refusal(401, "session");

    /// <summary>Why an account may not use the site: <c>banned</c>, <c>inactive</c>, or null when it may.</summary>
    private static string? ShutOut(long account)
        => Sanctions.IsBanned(account) ? "banned" : DatabaseManager.IsAccountActive(account) ? null : "inactive";

    private static long Administrator(Request request)
    {
        long account = Account(request);
        int role = DatabaseManager.GetAccountRole(account);
        if (Roles.AlMenos(role, Roles.Administrador))
            // Every installation comes with an administrator whose password is public: until it is changed, only this machine gives orders.
            return IsThisMachine(request.Ip) || !DatabaseManager.HasTestPassword(account) ? account : throw new Refusal(403, "default-password");
        ActivityJournal.Current.Write("admin.denied", account, details: new { role, requiredRole = Roles.Administrador, source = "web" });
        throw new Refusal(403, "role");
    }

    private static bool IsThisMachine(string ip) => System.Net.IPAddress.TryParse(ip, out var address) && System.Net.IPAddress.IsLoopback(address);

    private static Reply Login(Request request)
    {
        var body = BodyOf(request);
        if (!DatabaseManager.ValidateAccountCredentials(Text(body, "login"), Text(body, "password"), request.Ip, out var account, out string error)
            || account == null)
            throw error.StartsWith(LoginThrottle.BlockedPrefix, StringComparison.Ordinal)
                ? new Refusal(429, "too-many-attempts") : new Refusal(401, "credentials");

        // Said only to whoever knows the password.
        if (ShutOut(account.Id) is { } reason) throw new Refusal(403, reason);

        var (token, expires) = WebSessionStore.Current.Open(account.Id, DateTimeOffset.UtcNow);
        ActivityJournal.Current.Write("web.login", account.Id);
        return Ok(new { token, expiresAt = expires, account = AccountOf(account.Id, account.Nickname, account.Role) });
    }

    private static Reply Logout(Request request)
    {
        Account(request);
        WebSessionStore.Current.Close(request.Token!);
        return Ok(new { ok = true });
    }

    private static Reply LogoutAll(Request request) => Ok(new { closed = WebSessionStore.Current.CloseAll(Account(request)) });

    private static object AccountOf(long id, string nickname, int role)
        => new { id, nickname, role, admin = Roles.AlMenos(role, Roles.Administrador) };

    private static Reply Me(long accountId)
    {
        var account = DatabaseManager.GetAccountById(accountId) ?? throw new Refusal(401, "session");
        return Ok(new
        {
            account = AccountOf(accountId, account.Nickname, DatabaseManager.GetAccountRole(accountId)),
            characters = DatabaseManager.GetCharactersByAccountId(accountId).Select(Summary),
        });
    }

    private static object Summary(DbCharacter character) => new
    {
        id = character.Id, name = character.Name, breed = character.Breed, sex = character.Sex, level = character.Level,
        serverId = character.ServerId, look = CharacterLookBuilder.Drawable(character),
        online = SessionRegistry.FindByCharacter(character.Id) is { IsInWorld: true },
    };

    // ─── Rankings ───────────────────────────────────────────────────────────────────────

    private static int Number(Request request, string name, int least, int most)
    {
        if (request.Query[name] is not { Length: > 0 } text) return least;
        return int.TryParse(text, out int value) && value >= least && value <= most ? value : throw new Refusal(400, "invalid", name);
    }

    private static Reply Ladder(Request request, string board, long account)
    {
        int server = Number(request, "server", 0, int.MaxValue);
        return board switch
        {
            "experience" => Board(request, account, Ladders.Experience(server), l => l.Who, l => new { experience = l.Experience }),
            "achievements" => Board(request, account, Ladders.Achievement(server), l => l.Who, l => new { points = l.Points }),
            "koliseo" => Board(request, account,
                Ladders.Koliseo(Number(request, "mode", 0, 2), Number(request, "breed", 0, 100), Number(request, "level", 0, 200)),
                l => l.Who, l => new { winRate = l.WinRate, league = l.League, rating = l.Rating }),
            "dreams" => Board(request, account, Ladders.Dreams(server), l => l.Who,
                l => new { dreamer = l.Dreamer, intensity = l.Intensity, waves = l.Waves, turn = l.Turn, doneAt = l.DoneUtc }),
            _ => throw new Refusal(404, "ladder"),
        };
    }

    /// <summary>The first hundred lines, or those whose name holds <c>search</c>; and apart, the caller's own characters'.</summary>
    private static Reply Board<T>(Request request, long account, List<T> lines, Func<T, Ladders.Person> who, Func<T, object> score)
    {
        var own = DatabaseManager.GetCharactersByAccountId(account).Select(c => c.Id).ToHashSet();
        bool hideBots = Number(request, "hideBots", 0, 1) == 1;
        var ranked = WithoutAdministrators(hideBots ? lines.Where(l => !IsBot(who(l).Name)) : lines, who, AdministratorCharacters());
        object Line((int Rank, T Line) place)
        {
            var person = who(place.Line);
            return new
            {
                rank = place.Rank, score = score(place.Line),
                character = new { id = person.Id, name = person.Name, breed = person.Breed, sex = person.Sex, level = person.Level, serverId = person.Server },
            };
        }
        var shown = request.Query["search"] is { Length: > 0 } text ? Ladders.Named(ranked, l => who(l.Line), text) : Ladders.Top(ranked);
        return Ok(new { total = ranked.Count, lines = shown.Select(Line), mine = ranked.Where(l => own.Contains(who(l.Line).Id)).Select(Line) });
    }

    /// <summary>A simulated player, by its name: they are not always connected for their account to say so.</summary>
    private static bool IsBot(string name) => name.StartsWith(Bots.SimulatedPlayers.NamePrefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>The characters of the administrators' accounts, which the site's rankings leave out. The game's own keep them.</summary>
    private static HashSet<long> AdministratorCharacters()
    {
        var accounts = new List<long>();
        using (var db = new SqliteConnection(Paths.AuthConnectionString))
        {
            db.Open();
            using var query = db.CreateCommand();
            query.CommandText = "SELECT Id FROM Accounts WHERE Role >= $role;";
            query.Parameters.AddWithValue("$role", Roles.Administrador);
            using var row = query.ExecuteReader();
            while (row.Read()) accounts.Add(row.GetInt64(0));
        }
        // Said whole: the method alone would take the place in the list for its second argument, a server.
        return accounts.SelectMany(account => DatabaseManager.GetCharactersByAccountId(account)).Select(c => c.Id).ToHashSet();
    }

    /// <summary>The lines left once the administrators' are taken out, ranked anew so that no gap gives them away.</summary>
    private static List<(int Rank, T Line)> WithoutAdministrators<T>(IEnumerable<T> lines, Func<T, Ladders.Person> who, HashSet<long> hidden)
        => lines.Where(l => !hidden.Contains(who(l).Id)).Select((line, i) => (i + 1, line)).ToList();

    // ─── The character sheet ────────────────────────────────────────────────────────────

    /// <summary>What the game's player card shows, with the tabs its owner hides left out for everybody else but administrators.</summary>
    private static Reply Sheet(long account, string idText)
    {
        if (!long.TryParse(idText, out long id) || DatabaseManager.GetCharacterById(id) is not { } character
            || character.ServerId == Dofus2.Dofus2Settings.CharacterServerId)
            throw new Refusal(404, "character");

        bool all = character.AccountId == account || Roles.AlMenos(DatabaseManager.GetAccountRole(account), Roles.Administrador);
        int mask = PlayerCardPrivacy.Read(id);
        // No viewing character here: -1 would fail the rule's own check, and an id that is not the subject's is all it needs.
        bool Shows(PlayerCardTab tab) => all || PlayerCardPrivacy.Allows(mask, long.MaxValue, id, tab);
        if (!Shows(PlayerCardTab.General)) throw new Refusal(403, "private");

        var (title, ornament) = Wardrobe.Of(id);
        return Ok(new
        {
            character = Summary(character), titleId = title, ornamentId = ornament,
            general = General(id),
            equipment = Shows(PlayerCardTab.Equipment) ? Gear(id) : null,
            ranking = Shows(PlayerCardTab.Ranking) ? Ranks(id) : null,
            statistics = Statistics(id, economy: all),
        });
    }

    private static object General(long id)
    {
        var card = PlayerCardMessages.General(id);
        var guild = GuildStore.GuildOf(id);
        return new
        {
            achievementPoints = card.AchievementPoints,
            alignment = card.Alignment,
            guild = guild == null ? null : new
            {
                id = guild.Id, name = guild.Name, level = guild.Level,
                emblem = new { symbol = guild.EmblemSymbol, symbolColor = guild.EmblemSymbolRgb, background = guild.EmblemBackground },
            },
            alliance = card.Alliance == null ? null : new { id = card.Alliance.Uid, name = card.Alliance.Name },
            spouse = card.Spouse == null ? null : new { id = card.Spouse.CharacterId, name = card.Spouse.Name },
            jobs = card.JobLevels.OrderBy(j => j.Key).Select(j => new { id = j.Key, level = j.Value }),
        };
    }

    private static object Gear(long id)
    {
        var card = PlayerCardMessages.Gear(id);
        var worn = Equipment.WornItemsOf(id).Where(item => card.EquipmentByPosition.ContainsKey(item.Position)).ToList();
        var templates = Templates(worn.Select(item => item.Template).Concat(card.CosmeticsByPosition.Values.Select(c => c.CosmeticId)));
        return new
        {
            items = worn.Select(item => new
            {
                position = item.Position, uid = item.Uid, item = templates.GetValueOrDefault(item.Template) ?? new(item.Template),
                effects = item.Effects.Select(e => new { id = e.Effect, value = e.Value, min = e.DiceNum, max = e.DiceSide, text = e.Text }),
            }),
            cosmetics = card.CosmeticsByPosition.Where(c => c.Value.Visibility)
                .Select(c => new { position = c.Key, item = templates.GetValueOrDefault(c.Value.CosmeticId) ?? new(c.Value.CosmeticId) }),
            characteristics = card.Characteristics?.CharacteristicDetailsById.OrderBy(c => c.Key)
                .Select(c => new { id = c.Key, @base = c.Value.FromBase, bonus = c.Value.FromBonus, equipment = c.Value.FromEquipment }),
        };
    }

    /// <summary>An item for the site to draw. The name is in the language of the server's data; <c>NameId</c> finds it in the client's others.</summary>
    private sealed record Template(int Id, string? Name = null, long? NameId = null, long? IconId = null, long? TypeId = null, long? Level = null);

    private static Dictionary<int, Template> Templates(IEnumerable<int> ids)
    {
        var found = new Dictionary<int, Template>();
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var query = db.CreateCommand();
        query.CommandText = """
            SELECT t.Text, json_extract(i.Data, '$.nameId'), json_extract(i.Data, '$.iconId'), json_extract(i.Data, '$.typeId'), json_extract(i.Data, '$.level')
            FROM ItemTemplates i LEFT JOIN Translations t ON t.Key = CAST(json_extract(i.Data, '$.nameId') AS TEXT) WHERE i.Id = $id;
            """;
        var parameter = query.Parameters.Add("$id", SqliteType.Integer);
        foreach (int id in ids.Distinct())
        {
            parameter.Value = id;
            using var row = query.ExecuteReader();
            if (!row.Read()) continue;
            long? Whole(int column) => row.IsDBNull(column) ? null : row.GetInt64(column);
            found[id] = new(id, row.IsDBNull(0) ? null : row.GetString(0), Whole(1), Whole(2), Whole(3), Whole(4));
        }
        return found;
    }

    /// <summary>The character's places in the site's rankings: the same numbers, and none for an administrator's.</summary>
    private static object Ranks(long id)
    {
        var hidden = AdministratorCharacters();
        (int Rank, T Line)? Place<T>(List<T> lines, Func<T, Ladders.Person> who)
            => WithoutAdministrators(lines, who, hidden).Where(l => who(l.Line).Id == id).Select(l => ((int, T)?)l).FirstOrDefault();

        return new
        {
            experience = Place(Ladders.Experience(0), l => l.Who) is { } experience
                ? new { rank = experience.Rank, experience = experience.Line.Experience } : null,
            achievements = Place(Ladders.Achievement(0), l => l.Who) is { } achievements
                ? new { rank = achievements.Rank, points = achievements.Line.Points } : null,
            dreams = Place(Ladders.Dreams(0), l => l.Who) is { } dream
                ? new { rank = dream.Rank, intensity = dream.Line.Intensity, waves = dream.Line.Waves, turn = dream.Line.Turn } : null,
            koliseo = Enumerable.Range(0, 3)
                .Select(mode => (Mode: mode, Place: Place(Ladders.Koliseo(mode), l => l.Who))).Where(m => m.Place != null)
                .Select(m => new { mode = m.Mode, rank = m.Place!.Value.Rank, rating = m.Place.Value.Line.Rating,
                                   league = m.Place.Value.Line.League, winRate = m.Place.Value.Line.WinRate }),
        };
    }
}
