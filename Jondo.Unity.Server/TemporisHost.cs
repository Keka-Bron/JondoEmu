using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server;

/// <summary>Each edition owns a process. Most content indexes in the game are process-wide.</summary>
internal sealed class TemporisHost : IAsyncDisposable
{
    internal static int Season { get; private set; }
    internal static string InstanceName => Season == 0 ? "JondoEmuServidor" : "JondoEmuServidor.Temporis" + Season;
    private const string CatalogueVariable = "JONDO_OSATOPIA_CATALOGUE";
    private static readonly ConcurrentDictionary<int, byte> Open = new();
    private readonly List<Process> children = new();

    /// <summary>The ports this process listens on: the classic ones, or its edition's.</summary>
    internal static PublicServerPorts Ports => TemporisEditions.PortsOf(Season);

    /// <summary>The editions this server has open now, for its status. One still loading is already here.</summary>
    internal static int[] Running => Open.Keys.Order().ToArray();

    /// <summary>
    /// The loopback ports a client is told to use. A launcher beside this edition says it started the client on the
    /// edition's ports; any other client -- the classic world's, or one that reaches an edition through a launcher's
    /// relay on another computer -- keeps the classic ones, which are what its own computer listens on.
    /// </summary>
    internal static LaunchPorts PortsForClient(long offset) => PortsForClient(offset, Season);

    internal static LaunchPorts PortsForClient(long offset, int season)
        => offset != 0 && offset == TemporisEditions.OffsetOf(season) ? LaunchPorts.At((int)offset) : LaunchPorts.Classic;

    internal static void Identify(string[] args)
    {
        if (args.Contains("--temporis-vii")) Season = 7;
        if (args.Contains("--temporis-viii")) Season = 8;
        // The classic world is never seasonal, whatever the shell it was started from had set.
        if (Season == 0) Environment.SetEnvironmentVariable(CatalogueVariable, null);
    }

    internal static string CheckProfile(string root, int season)
    {
        string revision = season switch
        {
            7 => "9217317bf5f5320d2cb33336f29e9298cb661544",
            8 => "086f8d6372a84511006e31d569b79f15efa2b7de",
            _ => throw new ArgumentOutOfRangeException(nameof(season))
        };
        string database = Path.Combine(root, "bases", "world.db");
        string catalogue = Path.Combine(root, "catalogue.json");
        foreach (string path in new[] { root, Path.Combine(root, "bases"), database,
            Path.Combine(root, ".jondo-root"), catalogue, Path.Combine(root, "datos", "quests_3.6.10.10.json"),
            Path.Combine(root, "content", "quests", "objectives.json") })
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException($"Temporis requires a dedicated copy of {path}.");
        }
        // Copied along with bases, it would make the edition write in another world's accounts.
        if (File.Exists(Path.Combine(root, "bases", Paths.SharedAccountsFile)))
            throw new InvalidDataException($"Temporis keeps its own accounts: remove bases/{Paths.SharedAccountsFile}.");
        using var json = JsonDocument.Parse(File.ReadAllBytes(catalogue));
        if (json.RootElement.GetProperty("revision").GetString() != revision ||
            (json.RootElement.TryGetProperty("season", out var id) ? id.GetInt32() : 8) != season)
            throw new InvalidDataException($"Catalogue does not match Temporis {season}.");
        using var content = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root, "content", "npcs", "spawns.json")));
        var greeters = content.RootElement.GetProperty("spawns").EnumerateArray()
            .Where(s => s.TryGetProperty("map", out var map) && map.TryGetInt64(out long value) && value == 241441793)
            .Select(s => s.GetProperty("npc").GetInt32()).Where(id => id is 5552 or 7193).ToArray();
        if (greeters.Length != 1 || greeters[0] != (season == 7 ? 5552 : 7193))
            throw new InvalidDataException($"NPC content does not match Temporis {season}.");
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = database, Mode = SqliteOpenMode.ReadOnly, Pooling = false
        }.ToString());
        db.Open();
        using var check = db.CreateCommand();
        check.CommandText = "SELECT Revision FROM OsatopiaProfile WHERE Season = $season";
        check.Parameters.AddWithValue("$season", season);
        if (!Equals(check.ExecuteScalar(), revision))
            throw new InvalidDataException($"World does not match Temporis {season}.");
        return catalogue;
    }

    /// <summary>
    /// The databases a new edition has yet to write, made empty: one that is missing is otherwise looked for in the
    /// emulator's historical folder (Paths.ResolveWritable), where another world's may be.
    /// </summary>
    internal static void OwnDatabases(string root)
    {
        foreach (string name in new[] { "auth.db", "paquetes.db" })
        {
            string file = Path.Combine(root, "bases", name);
            if (!File.Exists(file)) File.Create(file).Dispose();
        }
    }

    // The parent owns the write end of the pipe. EOF covers orderly shutdown and parent failure.
    internal static void WatchParent()
    {
        if (Season == 0) return;
        if (!Console.IsInputRedirected) throw new InvalidOperationException("Start Temporis from server settings.");
        Environment.SetEnvironmentVariable(CatalogueVariable, CheckProfile(Paths.Root, Season));
        OwnDatabases(Paths.Root);
        _ = Task.Run(() =>
        {
            try { Console.ReadLine(); }
            finally { Program.RequestShutdown("Temporis host closed"); }
        });
    }

    internal static TemporisHost Start(ServerSettings settings, string root)
    {
        var host = new TemporisHost();
        if (Season != 0) return host;
        if (settings.EnableTemporisVII) host.StartOne(root, 7);
        if (settings.EnableTemporisVIII) host.StartOne(root, 8);
        return host;
    }

    /// <summary>The process of an edition: this same server over the edition's folder, with nothing of the classic world's own.</summary>
    internal static ProcessStartInfo ChildStart(string executable, string entryPoint, string home, int season,
        string catalogue, string? client)
    {
        var info = new ProcessStartInfo(executable)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, WorkingDirectory = home
        };
        if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            info.ArgumentList.Add(Path.GetFullPath(entryPoint));
        info.ArgumentList.Add("--headless");
        info.ArgumentList.Add("--temporis-" + TemporisEditions.FolderOf(season));
        info.Environment["JONDO_EMULATOR_ROOT"] = home;
        info.Environment["JONDO_PREFERENCES"] = Path.Combine(home, "config", "preferences");
        info.Environment[CatalogueVariable] = catalogue;
        // Its content is the edition's, which CheckProfile has looked at, not the one this server was told to read.
        info.Environment.Remove("JONDO_CONTENT_ROOT");
        // The client chosen in the launcher is in the preferences the edition does not read.
        if (client != null) info.Environment["JONDO_CLIENT_EXECUTABLE"] = client;
        return info;
    }

    private void StartOne(string root, int season)
    {
        try
        {
            string home = TemporisEditions.HomeOf(root, season);
            string catalogue = CheckProfile(home, season);
            var ports = TemporisEditions.PortsOf(season);
            string exe = Environment.ProcessPath ?? throw new InvalidOperationException("No server executable.");
            var info = ChildStart(exe, Environment.GetCommandLineArgs()[0], home, season, catalogue, ClientInstallation.Find()?.Executable);
            var child = Process.Start(info) ?? throw new InvalidOperationException("Unable to start a world.");
            children.Add(child);
            Open[season] = 0;
            Console.WriteLine($"[Temporis {season}] Starting PID {child.Id}, game {ports.Game}, API {ports.Haapi}.");
            child.Exited += (_, _) =>
            {
                Open.TryRemove(season, out _);
                // Its console is hidden: whoever looks for the reason has to be told where it is.
                Console.WriteLine($"[Temporis {season}] World stopped{ExitOf(child)}. Its log: {Path.Combine(home, "logs", "emulator_debug.log")}");
            };
            child.EnableRaisingEvents = true;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Temporis {season}] Did not start: {ex.Message}");
        }
    }

    private static string ExitOf(Process child)
    {
        try { return child.ExitCode == 0 ? "" : $" with code {child.ExitCode}"; }
        catch (InvalidOperationException) { return ""; } // already disposed of by the shutdown
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var child in children)
        {
            try { child.StandardInput.Close(); }
            catch (IOException) { }
        }
        foreach (var child in children)
        {
            try
            {
                await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));
            }
            catch (TimeoutException)
            {
                Console.WriteLine($"[Temporis] PID {child.Id} did not shut down in time; it is ended.");
                // Left alive it would keep its ports and its lock, and the next run could not open that edition.
                try { child.Kill(entireProcessTree: true); }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            }
            finally { child.Dispose(); }
        }
    }
}
