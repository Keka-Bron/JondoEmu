using System.Text.Json;
using Jondo.Unity.ServerMods;

namespace Jondo.BotManager;

public sealed class BotManagerMod : IServerMod
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly object _gate = new();
    private IBotPopulation _population = null!;
    private BotPopulationSettings _settings = null!;
    private string _path = "";
    private bool _active;

    public void Initialize(IServerModHost host)
    {
        _population = host.GetService<IBotPopulation>();
        Directory.CreateDirectory(host.DataDirectory);
        _path = Path.Combine(host.DataDirectory, "population-v1.json");
        _settings = File.Exists(_path)
            ? JsonSerializer.Deserialize<BotPopulationSettings>(File.ReadAllText(_path), Json)
                ?? throw new InvalidDataException("Configuration BotManager absente.")
            : new(_population.DefaultTarget, false, []);
        if (_settings.Target < 0 || _settings.Target > _population.Limit || _settings.Paused is null
            || _settings.Paused.Length > _population.Limit
            || _settings.Paused.Any(slot => slot < 1 || slot > _population.Limit))
            throw new InvalidDataException("Configuration BotManager invalide.");

        host.RegisterAuthenticatedControlRoute("/api/bot-manager/population", Handle);
        host.RegisterCleanup(() =>
        {
            lock (_gate)
            {
                _active = false;
                _population.Release();
            }
        });
        _population.Apply(_settings);
        _active = true;
    }

    private ServerModControlResponse Handle(AuthenticatedControlRequest request)
    {
        if (!_population.IsAdministrator(request.AccountId)) return new(403, "{}");
        if (request.Method != "POST") return new(405, "{}");
        if (request.Body.Length > 4096) return new(413, "{}");

        Command? command;
        try { command = JsonSerializer.Deserialize<Command>(request.Body, Json); }
        catch (JsonException) { return new(400, "{}"); }
        if (command is null) return new(400, "{}");

        lock (_gate)
        {
            if (!_active) return new(503, "{}");
            if (command.Action == "status") return Snapshot();
            BotPopulationSettings? next = command.Action switch
            {
                "target" when command.Value is int target && target >= 0 && target <= _population.Limit
                    => _settings with { Target = target },
                "pause" when command.Value is int slot && slot >= 1 && slot <= _population.Limit
                    => _settings with { Paused = _settings.Paused.Append(slot).Distinct().Order().ToArray() },
                "resume" when command.Value is int slot && slot >= 1 && slot <= _population.Limit
                    => _settings with { Paused = _settings.Paused.Where(value => value != slot).ToArray() },
                "stop" => _settings with { Stopped = true },
                "start" => _settings with { Stopped = false },
                _ => null
            };
            if (next is null) return new(400, "{}");
            _population.Audit(request.AccountId, command.Action!, command.Value);
            if (next.Target == _settings.Target && next.Stopped == _settings.Stopped
                && next.Paused.SequenceEqual(_settings.Paused)) return Snapshot();
            try
            {
                string staging = _path + ".tmp";
                File.WriteAllText(staging, JsonSerializer.Serialize(next, Json));
                File.Move(staging, _path, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new(503, "{}");
            }
            _population.Apply(next);
            _settings = next;
            return Snapshot();
        }
    }

    private ServerModControlResponse Snapshot() => new(200, JsonSerializer.Serialize(_population.Read(_settings), Json));

    private sealed record Command(string? Action, int? Value);
}
