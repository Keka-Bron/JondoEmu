using System.Text.Json;
using Jondo.Unity.ServerMods;
using Xunit;

namespace Jondo.Playerbots.Tests;

public sealed class PlayerbotLifecycleTests
{
    private static JsonElement Json(string text)
    {
        using var document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    private const string QuestOnly = """
        {"Enabled":true,"EnableQuests":true,"EnableGathering":false,"EnableEconomy":false,
         "EnableWorldTravel":false,"EnableGuilds":false,"EnableChat":false,
         "EnableKoliseum":false,"EnableDuels":false,"AutonomousFights":0}
        """;

    [Fact]
    public void Refused_resize_does_not_apply_the_new_agenda_before_the_host_accepts_it()
    {
        var host = new Host(QuestOnly);
        var mod = new PlayerbotsMod();
        mod.Initialize(host);
        mod.StartGameplay();
        var observation = new PlayerbotObservation(1, 10001, 20, 1, 1000, false, false, false, DateTime.UtcNow);
        Assert.Equal(PlayerbotActivity.Quest, host.World.Director!.Decide(observation).Activity);
        host.World.RejectUpdate = true;
        Assert.Throws<InvalidOperationException>(() => mod.ApplySettings(Json(QuestOnly.Replace("\"EnableQuests\":true", "\"EnableQuests\":false"))));
        Assert.Equal(PlayerbotActivity.Quest, host.World.Director.Decide(observation).Activity);
        mod.Shutdown();
    }

    [Fact]
    public void Start_failure_leaves_no_phantom_population_and_a_later_retry_can_start()
    {
        var host = new Host(QuestOnly);
        host.World.RejectStart = true;
        var mod = new PlayerbotsMod();
        mod.Initialize(host);
        Assert.Throws<InvalidOperationException>(mod.StartGameplay);
        Assert.Equal(0, host.World.Live);
        host.World.RejectStart = false;
        mod.StartGameplay();
        Assert.Equal(1, host.World.Live);
        mod.Shutdown();
        Assert.Equal(0, host.World.Live);
    }

    [Fact]
    public void Dispose_failure_still_observes_checkpoint_and_writes_final_progress_once()
    {
        string directory = Path.Combine(Path.GetTempPath(), "playerbots-lifecycle-" + Guid.NewGuid().ToString("N"));
        try
        {
            var host = new Host(QuestOnly) { DataDirectory = directory };
            var mod = new PlayerbotsMod();
            mod.Initialize(host);
            mod.StartGameplay();
            host.World.Director!.Decide(new(1, 10001, 20, 1, 1000, false, false, false, DateTime.UtcNow));
            host.World.RejectDispose = true;
            Assert.Throws<InvalidOperationException>(mod.Shutdown);
            Assert.True(File.Exists(Path.Combine(directory, "agendas.json")));
            Assert.False(File.Exists(Path.Combine(directory, "agendas.json.tmp")));
            mod.Shutdown();
            Assert.Equal(1, host.World.DisposeCalls);
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    private sealed class World : IPlayerbotsWorld
    {
        internal bool RejectStart, RejectUpdate, RejectDispose;
        internal int Live, DisposeCalls;
        internal IPlayerbotDirector? Director;
        public IDisposable StartPopulation(PlayerbotPopulationOptions options, IPlayerbotDirector director)
        {
            if (RejectStart) throw new InvalidOperationException("start rejected");
            Director = director;
            Live++;
            return new Lease(this);
        }
        public void UpdatePopulation(PlayerbotPopulationOptions options)
        {
            if (RejectUpdate) throw new InvalidOperationException("update rejected");
        }
        public bool IsAdministrator(long accountId) => true;
        public PlayerbotPopulationStatus ReadStatus(int maximumDetails = 30)
            => new(Live > 0, 700, 0, 0, 0, 0, 0, 0, 0, 0, 0, []);
        private sealed class Lease(World world) : IDisposable
        {
            public void Dispose()
            {
                world.DisposeCalls++;
                world.Live--;
                if (world.RejectDispose) throw new InvalidOperationException("shutdown failure");
            }
        }
    }

    private sealed class Host(string settings) : IServerModHost
    {
        internal World World = new();
        public string DataDirectory { get; init; } = "";
        public JsonElement Settings => Json(settings);
        public void Log(string message) { }
        public T GetService<T>() where T : class => (T)(object)World;
        public void RegisterCleanup(Action cleanup) { }
        public void RegisterHook<T>(T hook) where T : class { }
        public void RegisterAuthenticatedControlRoute(string path, Func<AuthenticatedControlRequest, ServerModControlResponse> handler) { }
        public void RegisterCommandAlias(string alias, string command) { }
        public void RegisterCommand(string command, int minimumRole, Func<ModCommandRequest, string?> handler) { }
    }
}
