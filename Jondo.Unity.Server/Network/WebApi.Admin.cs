using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Dofus2;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Mods;
using Jondo.Unity.Server.UI;
using Jondo.Unity.Server.Wakfu;

namespace Jondo.Unity.Server.Network;

/// <summary>What the pages of the server's window do, for an administrator on the website.</summary>
internal static partial class WebApi
{
    /// <summary>One change at a time: each reads what is saved, edits it and writes it back.</summary>
    private static readonly object Editing = new();

    private static async Task<Reply> AdminAsync(Request request, string[] path, long admin)
    {
        switch (path)
        {
            case ["metrics"]: Only("GET", request); return Ok(Metrics());
            case ["logs"]:
                Only("GET", request);
                return new(200, ConsoleLogBuffer.GetLogsJson(long.TryParse(request.Query["from"], out long from) ? from : 0));
            case ["players"]: Only("GET", request); return Ok(new { players = ServerControl.Players() });
            case ["accounts", .. var rest]: return Accounts(request, rest, admin);
            case ["kick"]: return Kick(Only("POST", request), admin);
            case ["announce"]: return await AnnounceAsync(Only("POST", request), admin);
            case ["restart"]: return Restart(Only("POST", request), admin);
            case ["shutdown"]: return Shutdown(Only("POST", request), admin);
            case ["challenges"]: return Challenges(request, admin);
            case ["games"]:
                Only("GET", request);
                return Ok(new { games = GameVersion.Offered.Select(g => new { key = g.Key, client = g.Client, current = g == GameVersion.Compiled, installed = g.PlayedByAnyServer || GameBuild.Of(g).There }) });
        }
        // The rest is read with GET and changed with PATCH, which names only what changes.
        bool change = request.Method == "PATCH";
        if (path is ["mods", _, "actions", _]) Only("POST", request);
        else if (!change) Only("GET", request);
        lock (Editing)
        {
            var reply = path switch
            {
                ["events"] => Events(request, change),
                ["settings"] => Settings(request, change),
                ["mods"] => Mods(request, change),
                ["mods", var id, "settings"] => ModSettings(request, id, change),
                ["mods", var id, "actions", var key] => ModAction(id, key),
                _ => throw new Refusal(404, "route"),
            };
            if (request.Method != "GET") ActivityJournal.Current.Write("admin.web." + path[0], admin, details: new { path = string.Join('/', path), game = request.Query["game"], keys = Keys(request) });
            return reply;
        }
    }

    // Names and not values: a package's settings may hold a secret.
    private static string[] Keys(Request request) => request.Body.Length == 0 ? [] : BodyOf(request).Select(entry => entry.Key).ToArray();

    // ─── Console ────────────────────────────────────────────────────────────────────────

    private static readonly Lazy<ServerMetrics> Sampler = new(() => new ServerMetrics());
    private static long _sampledAt;

    private static object Metrics()
    {
        var sampler = Sampler.Value;
        lock (sampler)
        {
            // CPU and rate are what passed since the last sample: two calls at once must not measure nothing.
            if (_sampledAt == 0 || Stopwatch.GetElapsedTime(_sampledAt) >= TimeSpan.FromSeconds(1))
            {
                sampler.Sample();
                _sampledAt = Stopwatch.GetTimestamp();
            }
            using var process = Process.GetCurrentProcess();
            var inside = SessionRegistry.All().Where(s => s.IsInWorld).ToList();
            return new
            {
                ready = Program.Ready, restarting = ServerRestart.Counting,
                sessions = SessionRegistry.Count, capacity = SessionRegistry.Capacity, inWorld = inside.Count,
                fights = Handlers.FightHandler.CombatesEnCurso, maps = inside.Select(s => s.MapId).Distinct().Count(),
                clients = ClientLaunchRegistry.ActiveCount,
                bytesSent = Jondo.Protocol.NetworkMessage.BytesFuera, packetsSent = Jondo.Protocol.NetworkMessage.PaquetesFuera,
                bytesReceived = Jondo.Protocol.NetworkMessage.BytesDentro, packetsReceived = Jondo.Protocol.NetworkMessage.PaquetesDentro,
                kilobytesPerSecond = Math.Round(sampler.Rate, 1), cpuPercent = Math.Round(sampler.Cpu, 1),
                memoryBytes = process.WorkingSet64, threads = process.Threads.Count,
                uptimeSeconds = (long)(DateTime.Now - process.StartTime).TotalSeconds,
                mapsWithMonsters = MobSpawnManager.MapasConGrupos, monsterGroups = MobSpawnManager.TotalGrupos, npcs = Npcs.Count,
            };
        }
    }

    // ─── Players ────────────────────────────────────────────────────────────────────────

    private static Reply Kick(Request request, long admin)
    {
        if (!Guid.TryParse(Text(BodyOf(request), "session"), out var session)) throw new Refusal(400, "invalid", "session");
        if (!ServerControl.Kick(session)) throw new Refusal(404, "player");
        ActivityJournal.Current.Write("admin.web.kick", admin, details: new { session });
        return Ok(new { ok = true });
    }

    private static async Task<Reply> AnnounceAsync(Request request, long admin)
    {
        string text = Text(BodyOf(request), "text").Trim();
        if (text.Length is 0 or > 200 || text.Any(char.IsControl)) throw new Refusal(400, "invalid", "text");
        int told = await ServerControl.Announce(text);
        ActivityJournal.Current.Write("admin.web.announce", admin, details: new { text, told });
        return Ok(new { told });
    }

    private static Reply Restart(Request request, long admin)
    {
        if (ServerRestart.Counting) throw new Refusal(409, "restarting");
        int seconds = ServerRestart.PlayersInside > 0 ? ServerSettingsActions.CountdownWithPlayers : ServerSettingsActions.CountdownEmpty;
        if (BodyOf(request)["seconds"] is { } asked)
            seconds = asked is JsonValue value && value.TryGetValue(out int wanted) && wanted is >= 3 and <= 600 ? wanted : throw new Refusal(400, "invalid", "seconds");
        ActivityJournal.Current.Write("admin.web.restart", admin, details: new { seconds });
        ServerRestart.Begin(seconds);
        return Ok(new { seconds });
    }

    private static Reply Shutdown(Request request, long admin)
    {
        ActivityJournal.Current.Write("admin.server.shutdown", admin, details: new { source = "web" });
        // After the answer has gone out: the listener ends with the process.
        _ = Task.Run(async () => { await Task.Delay(300); Program.RequestShutdown("an administrator's order from the website"); });
        return Ok(new { ok = true });
    }

    // ─── Events and settings, of this server and of the other games ─────────────────────

    /// <summary>The game asked for with <c>?game=</c>; the one this server is built for when none is.</summary>
    private static GameVersion GameOf(Request request)
    {
        if (request.Query["game"] is not { Length: > 0 } key) return GameVersion.Compiled;
        var game = GameVersion.Offered.FirstOrDefault(g => g.Key == key) ?? throw new Refusal(404, "game");
        return game.PlayedByAnyServer || GameBuild.Of(game).There ? game : throw new Refusal(409, "not-installed");
    }

    private static Reply Events(Request request, bool change)
    {
        var game = GameOf(request);
        // Flash and Wakfu keep theirs among their settings.
        if (game.PlayedByAnyServer) throw new Refusal(404, "events-in-settings");
        var build = GameBuild.Of(game);
        var settings = build.IsHere ? EventSettings.Current : build.Events();
        if (change)
        {
            settings = settings.Copy();
            foreach (var (key, value) in BodyOf(request))
            {
                if (key == "osavora") settings.Osavora = value == null ? null : EnumOf<OsavoraSeasons.Season>(key, value);
                else if (key == "eventMonsters") settings.EventMonsters = ValueOf<bool>(key, value);
                else if (key == "eventMonsterChance") settings.EventMonsterChance = ValueOf<int>(key, value) is >= 0 and <= 100 and var chance ? chance : throw new Refusal(400, "invalid", key);
                else if (SeasonalEvents.Events.FirstOrDefault(e => SeasonalEvents.KeyOf(e) == key) is > 0 and var id) settings.SetMode(id, EnumOf<EventMode>(key, value));
                else throw new Refusal(400, "unknown", key);
            }
            if (build.IsHere) EventSettings.Apply(settings);
            else build.Save(settings);
        }
        var now = Almanax.Clock();
        return Ok(new
        {
            events = SeasonalEvents.Events.Select(id => new
            {
                key = SeasonalEvents.KeyOf(id), mode = settings.ModeOf(id),
                active = SeasonalEvents.ForcedOn.ContainsKey(id) || settings.ModeOf(id) == EventMode.On || settings.ModeOf(id) == EventMode.Auto && SeasonalEvents.OnTheCalendar(id, now),
            }),
            osavora = settings.Osavora, eventMonsters = settings.EventMonsters, eventMonsterChance = settings.EventMonsterChance,
        });
    }

    /// <summary>The environmental quests of the territories of Wakfu: which each can have, and one of them begun now.</summary>
    private static Reply Challenges(Request request, long admin)
    {
        if (request.Method != "POST")
        {
            Only("GET", request);
            return Ok(new { territories = WakfuFrontend.ChallengeLands(request.Query["language"] ?? "en") });
        }
        var body = BodyOf(request);
        int territory = ValueOf<int>("territory", body["territory"]), challenge = ValueOf<int>("challenge", body["challenge"]);
        if (!WakfuFrontend.BeginChallenge(territory, challenge)) throw new Refusal(404, "challenge");
        ActivityJournal.Current.Write("admin.web.challenge", admin, details: new { territory, challenge });
        return Ok(new { ok = true });
    }

    private static T ValueOf<T>(string key, JsonNode? value)
    {
        try
        {
            return value == null ? throw new Refusal(400, "invalid", key) : value.Deserialize<T>() ?? throw new Refusal(400, "invalid", key);
        }
        catch (JsonException) { throw new Refusal(400, "invalid", key); }
    }

    private static T EnumOf<T>(string key, JsonNode? value) where T : struct, Enum
        => Enum.GetValues<T>().Where(v => v.ToString().Equals(ValueOf<string>(key, value), StringComparison.OrdinalIgnoreCase)).Cast<T?>().FirstOrDefault()
           ?? throw new Refusal(400, "invalid", key);

    /// <summary>What the window's Settings page edits, with the limits it sets.</summary>
    private static readonly Dictionary<string, (decimal Least, decimal Most)?> Editable = new(StringComparer.OrdinalIgnoreCase)
    {
        [nameof(ServerSettings.ExperienceBonusPercent)] = (0, 10_000), [nameof(ServerSettings.JobExperienceBonusPercent)] = (0, 10_000),
        [nameof(ServerSettings.DropBonusPercent)] = (0, 10_000), [nameof(ServerSettings.KamasBonusPercent)] = (0, 10_000),
        [nameof(ServerSettings.MaxActionPoints)] = (0, 30), [nameof(ServerSettings.MaxMovementPoints)] = (0, 20),
        [nameof(ServerSettings.NoEnergyLoss)] = null, [nameof(ServerSettings.AchievementRewardsOncePerAccount)] = null, [nameof(ServerSettings.Hardcore)] = null, [nameof(ServerSettings.EpicServer)] = null, [nameof(ServerSettings.HavenBagLottery)] = null, [nameof(ServerSettings.HavenBagLotteryUnlimited)] = null,
        [nameof(ServerSettings.StartingKamas)] = (0, 1_000_000_000), [nameof(ServerSettings.StartingScrollStats)] = (0, 10_000),
        [nameof(ServerSettings.StartingAdventurerSet)] = null,
        [nameof(ServerSettings.PrismWeakenedHours)] = (0, 168), [nameof(ServerSettings.ConquestMaxMinutes)] = (20, 1440),
        [nameof(ServerSettings.ConquestInvulnerabilityHours)] = (0, 168), [nameof(ServerSettings.PrismProtectionMinutes)] = (0, 1440),
        [nameof(ServerSettings.WelcomeMessage)] = (0, 300),   // its length
        [nameof(ServerSettings.SimulatedPlayers)] = null, [nameof(ServerSettings.SimulatedPlayersMax)] = (1, Bots.SimulatedPlayers.Most), [nameof(ServerSettings.KoliseoBotSeconds)] = (0, 600),
        [nameof(ServerSettings.RandomLoot)] = null, [nameof(ServerSettings.RandomLootChancePercent)] = (0, 100),
        [nameof(ServerSettings.RaidMinPlayers)] = (0, 16), [nameof(ServerSettings.MatchmakingGroupSize)] = (0, 4),
        [nameof(ServerSettings.DisableDungeonSearchPenalties)] = null, [nameof(ServerSettings.UnlimitedDungeonKeys)] = null,
        [nameof(ServerSettings.EnableLobbyBots)] = null, [nameof(ServerSettings.MaxLobbyBots)] = (1, 64),
        [nameof(ServerSettings.EnableTemporisVII)] = null, [nameof(ServerSettings.EnableTemporisVIII)] = null,
        [nameof(ServerSettings.OsatopiaDailyRotation)] = (29, 34),   // each of its alterations
        [nameof(ServerSettings.NewAccountsActive)] = null, [nameof(ServerSettings.CharacterSlots)] = (1, 20), [nameof(ServerSettings.RequireZaapDiscovery)] = null, [nameof(ServerSettings.EarnKoliseoOrnaments)] = null, [nameof(ServerSettings.EarnTitlesAndOrnaments)] = null, [nameof(ServerSettings.EstimateNaturalRuneThreshold)] = null, [nameof(ServerSettings.LinkedClassicServerId)] = (0, 294), [nameof(ServerSettings.OpenWorld)] = null,
    };

    private static PropertyInfo SettingOf(string name) => typeof(ServerSettings).GetProperty(name)!;

    /// <summary>Puts a value in the settings, or refuses it. Nothing is saved here.</summary>
    internal static void Set(ServerSettings settings, string key, JsonNode? value)
    {
        string name = Editable.Keys.FirstOrDefault(k => k.Equals(key, StringComparison.OrdinalIgnoreCase)) ?? throw new Refusal(400, "unknown", key);
        var property = SettingOf(name);
        object read;
        try { read = value?.Deserialize(property.PropertyType) ?? throw new Refusal(400, "invalid", name); }
        catch (JsonException) { throw new Refusal(400, "invalid", name); }
        if (read is string line) read = line.Trim();
        if (Editable[name] is { } limits)
        {
            bool Within(decimal number) => number >= limits.Least && number <= limits.Most;
            bool fits = read switch
            {
                string text => Within(text.Length) && !text.Any(char.IsControl),
                int[] list => list.Length <= 64 && list.All(item => Within(item)),
                double real => real >= (double)limits.Least && real <= (double)limits.Most,
                _ => Within(Convert.ToDecimal(read, CultureInfo.InvariantCulture)),
            };
            if (!fits) throw new Refusal(400, "invalid", name);
        }
        property.SetValue(settings, read);
    }

    private static Reply Settings(Request request, bool change)
    {
        var game = GameOf(request);
        if (game.IsFlash) return Rules(request, Dofus2Rules.Settings, change);
        if (game.IsWakfu) return Rules(request, WakfuFrontend.Rules, change);
        var build = GameBuild.Of(game);
        var saved = build.IsHere ? ServerSettings.Load() : build.Settings();
        if (change)
        {
            foreach (var (key, value) in BodyOf(request)) Set(saved, key, value);
            if (build.IsHere) saved.Save();
            else build.Save(saved);
        }
        return Ok(new
        {
            values = Editable.Keys.ToDictionary(k => k, k => SettingOf(k).GetValue(saved)),
            limits = Editable.Where(e => e.Value != null).ToDictionary(e => e.Key, e => new { min = e.Value!.Value.Least, max = e.Value.Value.Most }),
            // Saved and not yet in force: they count from the next start.
            restartNeeded = build.IsHere && saved.DiffersFrom(ServerSettings.Current),
        });
    }

    /// <summary>The settings of a game kept by <see cref="GameSettings{T}"/>, which count at once and bring themselves within their limits.</summary>
    private static Reply Rules<T>(Request request, GameSettings<T> store, bool change) where T : class, new()
    {
        var values = (JsonObject)JsonNode.Parse(GameSettings<T>.Write(store.Current))!;
        if (change)
        {
            foreach (var (key, value) in BodyOf(request))
            {
                string name = values.Select(v => v.Key).FirstOrDefault(k => k.Equals(key, StringComparison.OrdinalIgnoreCase)) ?? throw new Refusal(400, "unknown", key);
                var edited = (JsonObject)values.DeepClone();
                edited[name] = value?.DeepClone();
                // Read one by one, so the refusal names the field.
                try { store.Read(edited.ToJsonString()); }
                catch (JsonException) { throw new Refusal(400, "invalid", name); }
                values = edited;
            }
            store.Apply(store.Read(values.ToJsonString()));
            values = (JsonObject)JsonNode.Parse(GameSettings<T>.Write(store.Current))!;
        }
        return Ok(new { values, restartNeeded = false });
    }

    // ─── Mods ───────────────────────────────────────────────────────────────────────────

    private static readonly StringComparer Ids = StringComparer.OrdinalIgnoreCase;

    private static bool IsOpenWorld(string name) => Ids.Equals(name, ServerSettings.OpenWorldClientDll);

    /// <summary>
    /// The folder and the settings that the mods of a game are in: this server's, for its own version and for the games that any server plays, or
    /// those of the other version's server, which reads them when it starts. Without <c>?game=</c>, all that this server has.
    /// </summary>
    private sealed record ModHome(GameVersion? Game, GameBuild Build)
    {
        public GameVersion Server => Build.Game;
        public string Folder => Build.IsHere ? Paths.ModsDirectory : Build.Mods;
        public ServerSettings Load() => Build.IsHere ? ServerSettings.Load() : Build.Settings();
        public ServerSettings Running(ServerSettings saved) => Build.IsHere ? ServerSettings.Current : saved;
        public ServerModLoader? Loader => Build.IsHere ? ServerModLoader.Running : null;
        public bool Has(string[]? games) => Game is null || ModGames.IsListed(games, Game, Server);
        public string[]? GamesOf(string clientDll) => ModGames.OfClientFile(Path.Combine(Folder, clientDll));
        public string? OtherClientOf(string clientDll) => ClientModCatalog.OtherClientOf(Path.Combine(Folder, clientDll), Server);

        /// <summary>A list that names those of one game only leaves the others as they were.</summary>
        public string[] With(string[] before, string[] named, Func<string, string[]?> gamesOf) =>
            Game is null ? named : [.. before.Where(id => !Has(gamesOf(id))), .. named.Where(id => Has(gamesOf(id)))];

        public void Save(ServerSettings settings, ServerModDescription[] packages)
        {
            if (Build.IsHere) SaveMods(settings, packages);
            else Build.Save(settings);
        }
    }

    private static ModHome HomeOf(Request request)
    {
        if (string.IsNullOrEmpty(request.Query["game"])) return new(null, GameBuild.Of(GameVersion.Compiled));
        var game = GameOf(request);
        return new(game, GameBuild.Of(game.PlayedByAnyServer ? GameVersion.Compiled : game));
    }

    /// <summary>The keys of <c>admin/games</c> that a mod is for.</summary>
    private static string[] KeysOf(string[]? games) => [.. GameVersion.Offered.Where(game => ModGames.IsFor(games, game)).Select(game => game.Key)];

    /// <summary>What is in the folder of mods, and what comes inside the server and has to be turned on.</summary>
    private static ServerModDescription[] InstalledMods(ModHome home)
    {
        var found = ServerModLoader.ListInstalled(home.Folder, home.Server);
        if (!home.Build.IsHere) return found;
#if JONDO_MODERN_PROTOCOL
        return found;
#else
        return [.. found, new ServerModDescription(AscensionMod.Id, "Ascension Seed", null, null, null, Author: "MaelHan")];
#endif
    }

    private static Reply Mods(Request request, bool change)
    {
        var home = HomeOf(request);
        var packages = InstalledMods(home);
        string[]? GamesOf(string id) => packages.FirstOrDefault(p => Ids.Equals(p.Id, id))?.Games;
        var packaged = packages.Select(p => p.ClientAsset).OfType<string>().ToHashSet(Ids);
        var settings = home.Load();
        var serverFiles = packages.Select(p => p.ServerFile ?? (p.IsStandalone ? p.Id : null)).OfType<string>().ToHashSet(Ids);
        var available = ClientModCatalog.ListAvailable(home.Folder);
        var clients = available.Where(n => !ClientModManifest.IsRequiredClientDll(n) && !IsOpenWorld(n)
            && !packaged.Contains(n) && !serverFiles.Contains(n) && !settings.ServerMods.Contains(n, Ids)).ToArray();
        if (change)
        {
            foreach (var (key, value) in BodyOf(request))
            {
                if (key == "serverMods")
                {
                    var next = home.With(settings.ServerMods, Order(key, value, packages.Select(p => p.Id).Concat(settings.ServerMods)), GamesOf);
                    foreach (string id in next.Except(settings.ServerMods, Ids))
                        if (packages.FirstOrDefault(p => Ids.Equals(p.Id, id))?.Configuration is { ActivationSetting: { } activation } schema)
                            ServerModConfiguration.Set(settings, schema, activation, true);
                    settings.ServerMods = next;
                }
                else if (key == "clientMods")
                {
                    var next = home.With(settings.ClientMods, Order(key, value, clients.Concat(settings.ClientMods)), home.GamesOf);
                    if (next.Length + (settings.OpenWorld ? 1 : 0) > ClientModManifest.MaxEntries
                        || next.Except(settings.ClientMods, Ids).Any(n => home.OtherClientOf(n) != null))
                        throw new Refusal(400, "invalid", key);
                    settings.ClientMods = next;
                }
                else throw new Refusal(400, "unknown", key);
            }
            // Installed packages bring their own client part.
            settings.ClientMods = settings.ClientMods.Where(n => !ClientModManifest.IsRequiredClientDll(n) && !packaged.Contains(n) && !IsOpenWorld(n)).ToArray();
            home.Save(settings, packages);
        }

        var loader = home.Loader;
        var issues = loader?.StartupIssues;
        return Ok(new
        {
            serverMods = settings.ServerMods.Where(id => !string.IsNullOrWhiteSpace(id)).Union(packages.Select(p => p.Id).Order(Ids), Ids).Where(id => home.Has(GamesOf(id))).Select(id =>
            {
                var package = packages.FirstOrDefault(p => Ids.Equals(p.Id, id));
                var issue = issues != null && issues.TryGetValue(id, out var found) ? found : null;
                return new
                {
                    id, name = package?.Name, version = package?.Version, author = package?.Author, installed = package != null, games = KeysOf(package?.Games),
                    active = settings.ServerMods.Contains(id, Ids) && ServerModConfiguration.IsActive(package?.Configuration, ServerModConfiguration.Resolve(settings, id, package?.Configuration)),
                    running = loader?.IsRunning(id) == true, hasSettings = package?.Configuration is { } schema && ModSettingsDialog.HasFields(schema, home.Game),
                    issue = issue == null ? null : new { skipped = issue.Skipped, message = issue.Message },
                };
            }),
            clientMods = settings.ClientMods.Union(clients, Ids).Where(id => home.Has(home.GamesOf(id))).Select(id => new
            {
                id, games = KeysOf(home.GamesOf(id)), installed = available.Contains(id, Ids), active = settings.ClientMods.Contains(id, Ids),
                forClient = home.OtherClientOf(id),
            }),
            restartNeeded = settings.DiffersFrom(home.Running(settings)),
        });
    }

    /// <summary>A load order: names that are known, each once.</summary>
    private static string[] Order(string key, JsonNode? value, IEnumerable<string> known)
    {
        var names = ValueOf<string[]>(key, value);
        var allowed = known.ToHashSet(Ids);
        return names.All(n => n != null && allowed.Contains(n)) && names.Distinct(Ids).Count() == names.Length ? names : throw new Refusal(400, "invalid", key);
    }

    /// <summary>Saves, and lets the running packages take at once what they can.</summary>
    private static void SaveMods(ServerSettings settings, ServerModDescription[] packages)
    {
        settings.Save();
        ServerModLiveSettings.Apply(settings, ServerSettings.Current, ServerModLoader.Running, packages);
    }

    private static ServerModConfiguration SchemaOf(ServerModDescription[] packages, string id)
        => packages.FirstOrDefault(p => Ids.Equals(p.Id, id))?.Configuration ?? throw new Refusal(404, "mod");

    private static Reply ModSettings(Request request, string id, bool change)
    {
        var home = HomeOf(request);
        var packages = ServerModLoader.ListInstalled(home.Folder, home.Server);
        // All of it is saved; what is shown and can be changed is that of the game.
        var schema = SchemaOf(packages, id);
        var shown = schema.For(home.Game);
        var settings = home.Load();
        string language = request.Query["language"] is { Length: > 0 } asked ? asked : "en";
        if (change)
        {
            if (settings.UnreadableModFiles.Contains(schema.Id)) throw new Refusal(409, "unreadable-file");
            var values = ServerModConfiguration.Editable(settings, schema);
            foreach (var (key, value) in BodyOf(request))
            {
                var fields = shown.Fields.Where(f => f.IsEditable && f.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).ToArray();
                if (fields.Length == 0) throw new Refusal(400, "unknown", key);
                if (value == null || !fields.Any(f => Fits(f, value))) throw new Refusal(400, "invalid", key);
                ServerModConfiguration.SetPath(values, fields[0].Key, value.DeepClone());
            }
            if (home.Loader?.ValidateSettings(schema.Id, JsonSerializer.SerializeToElement(values), language) is { } refusal)
                return new(400, JsonSerializer.Serialize(new { error = "refused", message = refusal }, Json));
            ServerModConfiguration.Store(settings, schema, values);
            home.Save(settings, packages);
        }
        var current = ServerModConfiguration.Editable(settings, schema);
        return Ok(new
        {
            id = schema.Id, title = schema.Title, tabs = shown.Tabs,
            // As the manifest describes them, so that the site draws the form the window does.
            fields = shown.Fields.Select(f => JsonSerializer.SerializeToNode(Plain(f), Json)),
            values = shown.Fields.Where(f => f.HasValue).Select(f => f.Key).Distinct(Ids).ToDictionary(k => k, k => ServerModConfiguration.GetPath(current, k)?.DeepClone()),
            status = shown.Fields.Where(f => f.Kind == "status").Select(f => f.Key).Distinct(Ids)
                .ToDictionary(k => k, k => home.Loader?.Status(schema.Id, k, language) ?? []),
            restartNeeded = settings.DiffersFrom(home.Running(settings)),
        });
    }

    private static readonly JsonElement Null = JsonSerializer.SerializeToElement<object?>(null);

    /// <summary>A value the manifest left out is «undefined», which cannot be written: null stands for it.</summary>
    private static JsonElement Element(JsonElement value) => value.ValueKind == JsonValueKind.Undefined ? Null : value;

    private static ServerModSetting Plain(ServerModSetting field) => field with
    {
        Default = Element(field.Default), Member = Element(field.Member),
        Options = field.Options?.Select(o => o with { Value = Element(o.Value) }).ToArray(), Columns = field.Columns?.Select(Plain).ToArray(),
        VisibleWhen = field.VisibleWhen is { } when ? when with { Is = Element(when.Is), Contains = Element(when.Contains) } : null,
    };

    /// <summary>What the window's controls would let through: the field's shape, its limits and its options.</summary>
    internal static bool Fits(ServerModSetting field, JsonNode value)
    {
        if (!field.Accepts(value)) return false;
        bool Offered(JsonNode? item) => field.Options is not { Length: > 0 } options || options.Any(o => JsonNode.DeepEquals(item, JsonNode.Parse(o.Value.GetRawText())));
        return field.Kind switch
        {
            "integer" or "number" => decimal.TryParse(value.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture, out decimal number)
                && !(number < field.Minimum) && !(number > field.Maximum),
            "choice" => Offered(value),
            "multichoice" => value is JsonArray items && items.All(Offered),
            _ => true,
        };
    }

    private static Reply ModAction(string id, string key)
    {
        var schema = SchemaOf(ServerModLoader.ListInstalled(Paths.ModsDirectory), id);
        if (!schema.Fields.Any(f => f.Kind == "action" && f.Key == key)) throw new Refusal(404, "action");
        if (ServerModLoader.Running is not { } loader || !loader.IsRunning(schema.Id)) throw new Refusal(409, "not-running");
        return Ok(new { message = loader.RunAction(schema.Id, key, "en") });
    }
}
