using System.Diagnostics;
using System.Text.Json;
using Jondo.Unity.ServerMods;
using Xunit;
using Xunit.Abstractions;

namespace Jondo.Playerbots.Tests;

public sealed class PlayerbotsTests(ITestOutputHelper output)
{
    private static readonly DateTime Now = new(2026, 12, 13, 12, 0, 0, DateTimeKind.Utc);
    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();
    private static PlayerbotObservation Bot(int number, bool grouped = false, DateTime? now = null)
        => new(number, number + 10_000, 100, 1, 100_000, false, grouped, false, now ?? Now);

    [Fact]
    public void Optional_by_default_with_700_real_character_target_and_hard_10000_ceiling()
    {
        var settings = PlayerbotSettings.Read(Json("{}"));
        Assert.False(settings.Enabled);
        Assert.Equal(700, settings.Population.Population);
        Assert.Equal(10_000, PlayerbotPopulationOptions.MaximumPopulation);
        Assert.Equal(4, settings.Population.MaximumLevelAdvantage);
        Assert.Throws<ArgumentException>(() => PlayerbotSettings.Read(Json("{\"Population\":10001}")));
        Assert.Throws<ArgumentException>(() => PlayerbotSettings.Read(Json("{\"Population\":0}")));
        Assert.Equal(10_000, PlayerbotSettings.Read(Json("{\"Population\":10000}")).Population.Population);
    }

    [Theory]
    [InlineData("{\"DecisionsPerSecond\":0}")]
    [InlineData("{\"ConcurrentActivities\":257}")]
    [InlineData("{\"AutonomousFights\":-1}")]
    [InlineData("{\"MarketBudgetPercent\":100}")]
    [InlineData("{\"SpawnIntervalMilliseconds\":0}")]
    [InlineData("{\"MinimumThinkMilliseconds\":5000,\"DistantThinkMilliseconds\":4000}")]
    [InlineData("{\"InitialMinimumLevel\":200,\"InitialMaximumLevel\":100}")]
    [InlineData("{\"MarketActionsPerMinute\":0}")]
    public void Invalid_budgets_are_refused_instead_of_silently_clamped(string json)
        => Assert.Throws<ArgumentException>(() => PlayerbotSettings.Read(Json(json)));

    [Fact]
    public void Human_group_preempts_every_personality_and_far_distance_delay()
    {
        var director = new PlayerbotDirector(new(), "");
        for (int n = 1; n <= 700; n++)
        {
            director.Decide(Bot(n));
            var urgent = director.Decide(Bot(n, grouped: true));
            Assert.Equal(PlayerbotActivity.Group, urgent.Activity);
            Assert.Equal(1000, urgent.ThinkMilliseconds);
        }
    }

    [Fact]
    public void Unsupported_goal_rotates_after_three_failures_instead_of_retrying_forever()
    {
        var director = new PlayerbotDirector(new(), "");
        var first = director.Decide(Bot(1));
        for (int i = 0; i < 3; i++) director.Observe(new(1, first.Activity, false, Now, "blocked prerequisite"));
        var next = director.Decide(Bot(1, now: Now.AddSeconds(1)));
        Assert.NotEqual(first.Activity, next.Activity);
    }

    [Fact]
    public void Disabling_all_autonomous_features_leaves_rest_without_a_busy_loop()
    {
        var options = new PlayerbotPopulationOptions
        {
            EnableQuests = false, EnableGathering = false, EnableEconomy = false,
            EnableWorldTravel = false, EnableGuilds = false, EnableChat = false,
            EnableKoliseum = false, EnableDuels = false, AutonomousFights = 0,
        };
        var director = new PlayerbotDirector(options, "");
        for (int n = 1; n <= 700; n++) Assert.Equal(PlayerbotActivity.Rest, director.Decide(Bot(n)).Activity);
    }

    [Fact]
    public void Agenda_survives_restart_and_out_of_range_ids_do_not_grow_state()
    {
        string dir = Path.Combine(Path.GetTempPath(), "playerbots-tests-" + Guid.NewGuid().ToString("N"));
        try
        {
            var first = new PlayerbotDirector(new(), dir);
            var expected = first.Decide(Bot(25));
            first.Observe(new(25, expected.Activity, true, Now, "native action completed"));
            first.Save();
            var second = new PlayerbotDirector(new(), dir);
            Assert.Equal(expected, second.Decide(Bot(25, now: Now.AddSeconds(1))));
            second.Decide(Bot(10_001));
            second.Decide(Bot(-1));
            Assert.Equal(1, second.ProfileCount);
            Assert.False(File.Exists(Path.Combine(dir, "agendas.json.tmp")));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public void Administrator_authorization_is_checked_before_returning_population_details()
    {
        var host = new Host();
        var mod = new PlayerbotsMod();
        mod.Initialize(host);
        var route = host.Routes["/api/playerbots/status"];
        Assert.Equal(403, route(new(1, "GET", "")).StatusCode);
        host.World.Administrator = true;
        Assert.Equal(405, route(new(1, "POST", "{}")).StatusCode);
        Assert.Equal(200, route(new(1, "GET", "")).StatusCode);
        Assert.Equal(5, host.CommandRole);
        mod.Shutdown();
    }

    [Fact]
    public void Enabling_resizing_disabling_and_shutdown_own_exactly_one_population()
    {
        var host = new Host();
        var mod = new PlayerbotsMod();
        mod.Initialize(host);
        mod.StartGameplay();
        Assert.Equal(0, host.World.Started);
        mod.ApplySettings(Json("{\"Enabled\":true}"));
        Assert.Equal(1, host.World.Started);
        mod.ApplySettings(Json("{\"Enabled\":true,\"Population\":10000}"));
        Assert.Equal(1, host.World.Started);
        Assert.Equal(10_000, host.World.Options!.Population);
        mod.ApplySettings(Json("{\"Enabled\":false}"));
        Assert.Equal(1, host.World.Stopped);
        mod.Shutdown();
        mod.Shutdown();
        Assert.Equal(1, host.World.Stopped);
    }

    [Fact]
    public void Planner_benchmark_700_and_10000_profiles_is_not_a_live_server_capacity_claim()
    {
        foreach (int population in new[] { 700, 10_000 })
        {
            var director = new PlayerbotDirector(new() { Population = population }, "");
            for (int n = 1; n <= population; n++) director.Decide(Bot(n));
            long before = GC.GetAllocatedBytesForCurrentThread();
            var clock = Stopwatch.StartNew();
            for (int pass = 0; pass < 10; pass++)
                for (int n = 1; n <= population; n++) director.Decide(Bot(n, now: Now.AddSeconds(pass + 1)));
            clock.Stop();
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(population, director.ProfileCount);
            output.WriteLine($"PLANNER ONLY population={population}, decisions={population * 10}, elapsed_ms={clock.Elapsed.TotalMilliseconds:F3}, allocated_bytes={allocated}");
        }
    }

    private sealed class World : IPlayerbotsWorld
    {
        internal int Started, Stopped;
        internal bool Administrator;
        internal PlayerbotPopulationOptions? Options;
        public IDisposable StartPopulation(PlayerbotPopulationOptions options, IPlayerbotDirector director)
        { Started++; Options = options; return new Lease(this); }
        public void UpdatePopulation(PlayerbotPopulationOptions options) => Options = options;
        public bool IsAdministrator(long accountId) => Administrator;
        public PlayerbotPopulationStatus ReadStatus(int maximumDetails = 30)
            => new(Started > Stopped, Options?.Population ?? 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, []);
        private sealed class Lease(World world) : IDisposable
        {
            private bool _disposed;
            public void Dispose() { if (!_disposed) { _disposed = true; world.Stopped++; } }
        }
    }

    private sealed class Host : IServerModHost
    {
        internal World World = new();
        internal Dictionary<string, Func<AuthenticatedControlRequest, ServerModControlResponse>> Routes = new();
        internal int CommandRole;
        public JsonElement Settings => Json("{}");
        public void Log(string message) { }
        public T GetService<T>() where T : class => (T)(object)World;
        public void RegisterCleanup(Action cleanup) { }
        public void RegisterHook<T>(T hook) where T : class { }
        public void RegisterAuthenticatedControlRoute(string path, Func<AuthenticatedControlRequest, ServerModControlResponse> handler) => Routes.Add(path, handler);
        public void RegisterCommandAlias(string alias, string command) { }
        public void RegisterCommand(string command, int minimumRole, Func<ModCommandRequest, string?> handler) => CommandRole = minimumRole;
    }
}
