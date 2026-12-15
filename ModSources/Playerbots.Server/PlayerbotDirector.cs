using System.Text.Json;
using Jondo.Unity.ServerMods;

namespace Jondo.Playerbots;

/// <summary>A bounded, persistent agenda. No language model, network API, or per-bot thread.</summary>
internal sealed class PlayerbotDirector
    : IPlayerbotDirector
{
    private static readonly PlayerbotActivity[][] Agendas =
    [
        [PlayerbotActivity.Quest, PlayerbotActivity.Monsters, PlayerbotActivity.Explore, PlayerbotActivity.Equipment, PlayerbotActivity.Social, PlayerbotActivity.Rest],
        [PlayerbotActivity.Gather, PlayerbotActivity.Equipment, PlayerbotActivity.Quest, PlayerbotActivity.Explore, PlayerbotActivity.Gather, PlayerbotActivity.Rest],
        [PlayerbotActivity.Koliseum, PlayerbotActivity.Duel, PlayerbotActivity.Equipment, PlayerbotActivity.Monsters, PlayerbotActivity.Social, PlayerbotActivity.Rest],
        [PlayerbotActivity.Explore, PlayerbotActivity.Quest, PlayerbotActivity.Gather, PlayerbotActivity.Equipment, PlayerbotActivity.Social, PlayerbotActivity.Rest],
        [PlayerbotActivity.Social, PlayerbotActivity.Quest, PlayerbotActivity.Equipment, PlayerbotActivity.Gather, PlayerbotActivity.Monsters, PlayerbotActivity.Rest],
        [PlayerbotActivity.Quest, PlayerbotActivity.Gather, PlayerbotActivity.Monsters, PlayerbotActivity.Explore, PlayerbotActivity.Equipment, PlayerbotActivity.Rest],
    ];
    private static readonly string[] Personas = ["adventurer", "artisan", "gladiator", "explorer", "social", "collector"];
    private readonly object _gate = new();
    private readonly Dictionary<int, Profile> _profiles = new();
    private PlayerbotPopulationOptions _options;
    private readonly string _file;
    private bool _dirty;

    internal PlayerbotDirector(PlayerbotPopulationOptions options, string directory)
    {
        _options = options;
        _file = string.IsNullOrEmpty(directory) ? "" : Path.Combine(directory, "agendas.json");
        if (_file.Length == 0 || !File.Exists(_file)) return;
        // Do not read an unbounded or corrupt file into the server process.
        if (new FileInfo(_file).Length > 8 * 1024 * 1024)
            throw new InvalidDataException("Playerbots agendas file exceeds 8 MiB.");
        var saved = JsonSerializer.Deserialize<Snapshot>(File.ReadAllText(_file));
        if (saved is null || saved.Version != 1) throw new InvalidDataException("Unsupported Playerbots agendas version.");
        foreach (var p in saved.Profiles.Take(PlayerbotPopulationOptions.MaximumPopulation))
            if (p.Number is >= 1 and <= PlayerbotPopulationOptions.MaximumPopulation)
                _profiles[p.Number] = p with { Failures = 0 };
    }

    internal void Configure(PlayerbotPopulationOptions options)
    {
        lock (_gate) _options = options;
    }

    public PlayerbotDecision Decide(PlayerbotObservation o)
    {
        lock (_gate)
        {
            if (o.Number is < 1 or > PlayerbotPopulationOptions.MaximumPopulation)
                return new(PlayerbotActivity.Rest, 60_000, "outside configured roster");
            if (o.GroupCommitted)
                return new(PlayerbotActivity.Group, 1_000, "human group has priority until the outing ends");
            if (o.QueuedForKoliseum)
                return new(PlayerbotActivity.Rest, 5_000, "waiting for the Koliseum offer");
            if (!_profiles.TryGetValue(o.Number, out var p))
            {
                // Golden-ratio multiplication spreads starting agendas without random global state.
                p = new Profile(o.Number, (int)((uint)o.Number * 2_654_435_761u % 6),
                    (o.Number / 6) % 6, DateTime.MinValue, 0, 0, "new agenda");
                _profiles.Add(o.Number, p);
                _dirty = true;
            }
            var agenda = Agendas[Math.Clamp(p.Persona, 0, Agendas.Length - 1)];
            int position = Math.Abs(p.Position % agenda.Length);
            if (o.UtcNow >= p.Until || p.Failures >= 3 || !Enabled(agenda[position]))
            {
                for (int tries = 0; tries < agenda.Length; tries++)
                {
                    position = (position + 1) % agenda.Length;
                    if (Enabled(agenda[position])) break;
                }
                int minutes = agenda[position] == PlayerbotActivity.Rest ? 1 : 3 + o.Number % 7;
                p = p with { Position = position, Until = o.UtcNow.AddMinutes(minutes), Failures = 0 };
                _profiles[o.Number] = p;
                _dirty = true;
            }
            int delay = o.NearHuman ? _options.MinimumThinkMilliseconds : _options.DistantThinkMilliseconds;
            // Spread timers over time, including when thousands of characters are restored at startup.
            delay += (o.Number * 137) % Math.Max(1, delay / 3);
            return new(agenda[position], delay, $"{Personas[Math.Clamp(p.Persona, 0, 5)]}: {agenda[position].ToString().ToLowerInvariant()} until {p.Until:HH:mm} UTC");
        }
    }

    private bool Enabled(PlayerbotActivity activity) => activity switch
    {
        PlayerbotActivity.Quest => _options.EnableQuests,
        PlayerbotActivity.Gather => _options.EnableGathering,
        PlayerbotActivity.Equipment => _options.EnableEconomy,
        PlayerbotActivity.Explore => _options.EnableWorldTravel,
        PlayerbotActivity.Koliseum => _options.EnableKoliseum && _options.AutonomousFights > 0,
        PlayerbotActivity.Duel => _options.EnableDuels && _options.AutonomousFights > 0,
        PlayerbotActivity.Monsters => _options.AutonomousFights > 0,
        PlayerbotActivity.Social => _options.EnableGuilds || _options.EnableChat,
        _ => true,
    };

    public void Observe(PlayerbotOutcome outcome)
    {
        lock (_gate)
        {
            if (!_profiles.TryGetValue(outcome.Number, out var p)) return;
            _profiles[outcome.Number] = p with
            {
                Failures = outcome.Succeeded ? 0 : Math.Min(3, p.Failures + 1),
                Actions = p.Actions + (outcome.Succeeded ? 1 : 0),
                LastResult = outcome.Detail.Length <= 160 ? outcome.Detail : outcome.Detail[..160],
            };
            _dirty = true;
        }
    }

    internal void Save()
    {
        if (_file.Length == 0) return;
        Snapshot snapshot;
        lock (_gate)
        {
            if (!_dirty) return;
            snapshot = new(1, _profiles.Values.OrderBy(p => p.Number).ToArray());
            _dirty = false;
        }
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            string temp = _file + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(snapshot));
            File.Move(temp, _file, overwrite: true);
        }
        catch
        {
            lock (_gate) _dirty = true;
            throw;
        }
    }

    internal int ProfileCount { get { lock (_gate) return _profiles.Count; } }
    public sealed record Profile(int Number, int Persona, int Position, DateTime Until, int Failures, long Actions, string LastResult);
    public sealed record Snapshot(int Version, IReadOnlyList<Profile> Profiles);
}
