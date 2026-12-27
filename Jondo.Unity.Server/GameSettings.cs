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
/// <param name="first">Those to go by while there is no file yet; the defaults when none is given.</param>
internal sealed class GameSettings<T>(string name, Func<T, T> sound, Func<T>? first = null) where T : class, new()
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true, PropertyNameCaseInsensitive = true, Converters = { new JsonStringEnumConverter() },
    };

    private readonly object _gate = new();
    private T? _current;

    public string File => Path.Combine(Folder ?? Path.Combine(UI.GameBuild.EmulatorRoot(Paths.Root), "config"), name);

    /// <summary>For the tests: a folder of their own.</summary>
    internal string? Folder { get; init; }

    /// <summary>As they stand now.</summary>
    public T Current
    {
        get
        {
            if (_test.Value is { } own) return own;
            lock (_gate) return _current ??= Load();
        }
    }

    /// <summary>Raised once they have changed.</summary>
    public event Action<T>? Changed;

    private readonly AsyncLocal<T?> _test = new();

    /// <summary>For the tests: those that whatever this test does goes by, and no other that runs meanwhile; null for the common ones.</summary>
    internal void UseForTests(T? settings) => _test.Value = settings;

    /// <summary>For the tests of what runs by itself in the server: those that everybody goes by; null reads the file again.</summary>
    internal void HoldForTests(T? settings)
    {
        lock (_gate) _current = settings;
    }

    public T Load() => Load(File);

    internal T Load(string file)
    {
        try
        {
            return System.IO.File.Exists(file) ? Read(System.IO.File.ReadAllText(file)) : sound(first?.Invoke() ?? new T());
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
