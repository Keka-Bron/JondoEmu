using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.UI;

/// <summary>
/// The files of the server of one of the two Unity versions. Each is a program of its own with its own folder: the one whose
/// window this is goes by its settings now, and the other reads them when it starts.
/// </summary>
internal sealed class GameBuild(GameVersion game, string root)
{
    public GameVersion Game => game;
    public string Root => root;

    /// <summary>Whether this window is the one of its server.</summary>
    public bool IsHere => game == GameVersion.Compiled;

    /// <summary>Whether its server is installed.</summary>
    public bool There => IsHere || !SameFolder(root, Paths.Root) && Programs.Any(name => File.Exists(Path.Combine(root, name)));

    /// <summary>What the server is called in each system, and in a folder built from the sources.</summary>
    private static readonly string[] Programs = ["Jondo Server.exe", "Jondo Server", "Jondo Server.dll"];

    // One version alone in a folder of any name has no other to look after.
    private static bool SameFolder(string one, string other) =>
        Path.GetFullPath(one).TrimEnd(Path.DirectorySeparatorChar) == Path.GetFullPath(other).TrimEnd(Path.DirectorySeparatorChar);

    private string SettingsFile => Path.Combine(root, Path.GetRelativePath(Paths.Root, Paths.ServerSettingsFile));
    private string EventsFile => Path.Combine(root, Path.GetRelativePath(Paths.Root, Paths.EventsFile));
    public string Mods => Path.Combine(root, Path.GetRelativePath(Paths.Root, Paths.ModsDirectory));
    private string ModFiles => Path.Combine(root, Path.GetRelativePath(Paths.Root, Paths.ModConfigDirectory));

    public ServerSettings Settings() => ServerSettings.LoadFrom(SettingsFile, ModFiles);

    public void Save(ServerSettings settings) => settings.Save(SettingsFile, ModFiles, new HashSet<string>());

    public EventSettings Events() => EventSettings.LoadFrom(EventsFile);

    public void Save(EventSettings events) => events.SaveTo(EventsFile);

    /// <summary>The folder of the emulator itself: the other version lives in one inside it.</summary>
    internal static string EmulatorRoot(string root)
    {
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        bool inside = GameVersion.Offered.Any(v => !v.PlayedByAnyServer && v != GameVersion.Stable && Path.GetFileName(root) == v.Folder);
        return inside ? Path.GetDirectoryName(root)! : root;
    }

    public static GameBuild Of(GameVersion game) =>
        new(game, game == GameVersion.Compiled ? Paths.Root
            : EmulatorRoot(Paths.Root) is var emulator && game == GameVersion.Stable ? emulator : Path.Combine(emulator, game.Folder));
}
