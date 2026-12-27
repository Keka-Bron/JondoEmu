using System.Text.Json;
using System.Text.Json.Serialization;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server;

/// <summary>
/// The settings of a game that this server plays beside its own, in a file of its own. Unlike <see cref="ServerSettings"/>
/// they count at once: whoever needs one asks for it each time.
/// </summary>
/// <param name="name">The file, in the emulator's config folder.</param>
/// <param name="sound">Brings what makes no sense back to what does.</param>
internal sealed class GameSettings<T>(string name, Func<T, T> sound) where T : class, new()
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true, PropertyNameCaseInsensitive = true, Converters = { new JsonStringEnumConverter() },
    };

    private readonly object _gate = new();
    private T? _current;

    public string File => Path.Combine(Path.GetDirectoryName(Paths.ServerSettingsFile)!, name);

    /// <summary>As they stand now.</summary>
    public T Current
    {
        get
        {
            lock (_gate) return _current ??= Load();
        }
    }

    /// <summary>Raised once they have changed.</summary>
    public event Action<T>? Changed;

    /// <summary>For the tests: those to go by, or null to read the file again.</summary>
    internal void UseForTests(T? settings)
    {
        lock (_gate) _current = settings;
    }

    public T Load() => Load(File);

    internal T Load(string file)
    {
        try
        {
            return System.IO.File.Exists(file) ? Read(System.IO.File.ReadAllText(file)) : new T();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            Console.WriteLine($"[Settings] {file} could not be read ({e.Message}); the defaults stand.");
            return new T();
        }
    }

    internal T Read(string json) => sound(JsonSerializer.Deserialize<T>(json, Json) ?? new T());

    internal static string Write(T settings) => JsonSerializer.Serialize(settings, Json);

    /// <summary>Makes them the ones of the game, now and at the next start.</summary>
    public void Apply(T settings)
    {
        settings = sound(settings);
        Directory.CreateDirectory(Path.GetDirectoryName(File)!);
        string pending = File + ".tmp";
        System.IO.File.WriteAllText(pending, Write(settings));
        System.IO.File.Move(pending, File, overwrite: true);
        lock (_gate) _current = settings;
        Console.WriteLine($"[Settings] Saved to {File}; they count from now on.");
        Changed?.Invoke(settings);
    }
}
