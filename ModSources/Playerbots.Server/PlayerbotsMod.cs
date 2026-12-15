using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.ServerMods;

namespace Jondo.Playerbots;

public sealed class PlayerbotsMod : IServerMod
{
    private readonly object _gate = new();
    private IServerModHost _host = null!;
    private IPlayerbotsWorld _world = null!;
    private PlayerbotSettings _settings = new(false, new());
    private PlayerbotDirector? _director;
    private IDisposable? _population;
    private CancellationTokenSource? _stop;
    private Task? _checkpoint;
    private bool _gameplay;

    public void Initialize(IServerModHost host)
    {
        _host = host;
        _world = host.GetService<IPlayerbotsWorld>();
        _settings = PlayerbotSettings.Read(host.Settings);
        host.RegisterCleanup(Shutdown);
        host.RegisterCommand(".playerbots", Roles.Administrador, _ => Summary());
        host.RegisterAuthenticatedControlRoute("/api/playerbots/status", request =>
        {
            if (!_world.IsAdministrator(request.AccountId))
                return new(403, "{\"error\":\"administrator-required\"}");
            if (!string.Equals(request.Method, "GET", StringComparison.OrdinalIgnoreCase))
                return new(405, "{\"error\":\"method-not-allowed\"}");
            return new(200, JsonSerializer.Serialize(_world.ReadStatus(100)));
        });
    }

    public void StartGameplay()
    {
        lock (_gate)
        {
            _gameplay = true;
            ApplyPopulation();
        }
    }

    public bool ApplySettings(JsonElement settings)
    {
        var parsed = PlayerbotSettings.Read(settings);
        lock (_gate)
        {
            var previous = _settings;
            _settings = parsed;
            try { if (_gameplay) ApplyPopulation(); }
            catch { _settings = previous; throw; }
        }
        return true;
    }

    public string? ValidateSettings(JsonElement settings, string language)
    {
        try { PlayerbotSettings.Read(settings); return null; }
        catch (Exception ex) when (ex is ArgumentException or JsonException or InvalidOperationException)
        { return ex.Message; }
    }

    private void ApplyPopulation()
    {
        if (!_settings.Enabled) { StopPopulation(); return; }
        if (_population != null)
        {
            // Validate/apply at the host first. A refused update must not leave the agenda on new settings.
            _world.UpdatePopulation(_settings.Population);
            _director!.Configure(_settings.Population);
            return;
        }
        var createdDirector = new PlayerbotDirector(_settings.Population, _host.DataDirectory);
        IDisposable createdPopulation;
        try { createdPopulation = _world.StartPopulation(_settings.Population, createdDirector); }
        catch { _director = null; throw; }
        _director = createdDirector;
        _population = createdPopulation;
        _stop = new();
        var stop = _stop.Token;
        var director = _director;
        _checkpoint = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
            try
            {
                while (await timer.WaitForNextTickAsync(stop))
                    try { director.Save(); }
                    catch (Exception ex) { _host.Log("Playerbots agenda checkpoint: " + ex.Message); }
            }
            catch (OperationCanceledException) { }
        });
        _host.Log($"Playerbots enabled: {_settings.Population.Population} persistent characters; " +
            $"{_settings.Population.DecisionsPerSecond} background decisions/s, {_settings.Population.ConcurrentActivities} concurrent world activities.");
    }

    private void StopPopulation()
    {
        // Detach first so a cleanup exception cannot leave an apparently live package behind.
        var stop = _stop;
        var population = _population;
        var checkpoint = _checkpoint;
        var director = _director;
        _stop = null;
        _population = null;
        _checkpoint = null;
        _director = null;
        Exception? failure = null;
        try { stop?.Cancel(); }
        catch (Exception ex) { failure = ex; }
        try { population?.Dispose(); }
        catch (Exception ex) { failure ??= ex; _host.Log("Playerbots session shutdown: " + ex.Message); }
        try { checkpoint?.GetAwaiter().GetResult(); }
        catch (OperationCanceledException) { }
        catch (Exception ex) { failure ??= ex; _host.Log("Playerbots checkpoint shutdown: " + ex.Message); }
        try { director?.Save(); }
        catch (Exception ex) { failure ??= ex; _host.Log("Playerbots final checkpoint: " + ex.Message); }
        finally { stop?.Dispose(); }
        // The host keeps a slow population's ownership barrier until all sessions have drained.
        if (failure != null) throw new InvalidOperationException("Playerbots shutdown has not completed cleanly.", failure);
    }

    public void Shutdown()
    {
        lock (_gate)
        {
            _gameplay = false;
            StopPopulation();
        }
    }

    private string Summary()
    {
        var s = _world.ReadStatus(0);
        return $"Playerbots: {s.InWorld}/{s.TargetPopulation} in world; {s.InCombat} fighting; " +
            $"{s.WithPlayers} with players; {s.BusyActivities} activities; " +
            $"{s.Decisions} decisions, {s.DeferredDecisions} deferred, {s.FailedActivities} errors.";
    }

    public IReadOnlyList<ServerModStatusLine> Status(string group, string language)
    {
        if (group != "PopulationStatus") return [];
        var s = _world.ReadStatus(0);
        bool fr = language.StartsWith("fr", StringComparison.OrdinalIgnoreCase);
        return
        [
            new(fr ? "Population en jeu" : "In-world population", $"{s.InWorld} / {s.TargetPopulation}"),
            new(fr ? "Avec des joueurs" : "With players", s.WithPlayers.ToString()),
            new(fr ? "En combat" : "In combat", s.InCombat.ToString()),
            new(fr ? "Activités en cours" : "Running activities", s.BusyActivities.ToString()),
            new(fr ? "Décisions différées" : "Deferred decisions", s.DeferredDecisions.ToString()),
        ];
    }
}
