using Jondo.BotManager;
using Jondo.Unity.ServerMods;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class BotManagerTests
{
    [Fact]
    public void Route_rechecks_authorization_and_restores_population_policy()
    {
        var directory = Directory.CreateTempSubdirectory("jondo-bot-manager-");
        try
        {
            var host = new Host(directory.FullName);
            new BotManagerMod().Initialize(host);

            Assert.Equal(403, host.Send(2, """{"action":"status"}"""));
            Assert.Equal(403, host.Send(2, """{"action":"target","value":8}"""));
            Assert.Equal(200, host.Send(1, """{"action":"target","value":8}"""));
            Assert.Equal(200, host.Send(1, """{"action":"pause","value":3}"""));
            Assert.Equal(400, host.Send(1, """{"action":"target","value":201}"""));
            Assert.Equal(400, host.Send(1, """{"action":"""));
            Assert.Equal(200, host.Send(1, """{"action":"stop"}"""));
            host.Population.Administrator = false;
            Assert.Equal(403, host.Send(1, """{"action":"start"}"""));
            Assert.True(host.Population.Current!.Stopped);
            Assert.Equal(3, host.Population.Mutations.Count);
            host.Cleanup!();
            Assert.Equal(503, host.Send(1, """{"action":"status"}""", restoreAdmin: true));

            var restarted = new Host(directory.FullName);
            new BotManagerMod().Initialize(restarted);
            Assert.Equal(8, restarted.Population.Current!.Target);
            Assert.Equal([3], restarted.Population.Current.Paused);
            Assert.True(restarted.Population.Current.Stopped);
            Assert.Equal(200, restarted.Send(1, """{"action":"start"}"""));
            Assert.Equal(200, restarted.Send(1, """{"action":"resume","value":3}"""));
            Assert.Empty(restarted.Population.Current.Paused);
            Assert.False(restarted.Population.Current.Stopped);
            restarted.Cleanup!();
        }
        finally { directory.Delete(recursive: true); }
    }

    private sealed class Host(string directory) : IServerModHost
    {
        public Population Population { get; } = new();
        public Func<AuthenticatedControlRequest, ServerModControlResponse>? Route { get; private set; }
        public Action? Cleanup { get; private set; }
        public string DataDirectory => directory;
        public System.Text.Json.JsonElement Settings => default;
        public void Log(string message) { }
        public T GetService<T>() where T : class => (T)(object)Population;
        public void RegisterHook<T>(T hook) where T : class => throw new NotSupportedException();
        public void RegisterCommandAlias(string alias, string command) => throw new NotSupportedException();
        public void RegisterCleanup(Action cleanup) => Cleanup = cleanup;
        public void RegisterAuthenticatedControlRoute(string path, Func<AuthenticatedControlRequest, ServerModControlResponse> route)
        {
            Assert.Equal("/api/bot-manager/population", path);
            Route = route;
        }

        public int Send(long account, string json, bool restoreAdmin = false)
        {
            if (restoreAdmin) Population.Administrator = true;
            return Route!(new(account, "POST", json)).StatusCode;
        }
    }

    private sealed class Population : IBotPopulation
    {
        public int Limit => 200;
        public int DefaultTarget => 0;
        public bool Administrator { get; set; } = true;
        public BotPopulationSettings? Current { get; private set; }
        public List<string> Mutations { get; } = [];
        public bool IsAdministrator(long account) => account == 1 && Administrator;
        public void Apply(BotPopulationSettings settings) => Current = settings;
        public void Release() => Current = null;
        public void Audit(long account, string action, int? value) => Mutations.Add(action);
        public BotPopulationSnapshot Read(BotPopulationSettings settings) => new(settings.Target, Limit, settings.Stopped, 0, []);
    }
}
