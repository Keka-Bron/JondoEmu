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
    private readonly List<Process> children = new();

    internal static PublicServerPorts PortsFor(int season)
    {
        int delta = season switch { 0 => 0, 7 => 1000, 8 => 2000, _ => throw new ArgumentOutOfRangeException(nameof(season)) };
        var ports = new PublicServerPorts
        {
            Game = ServerPorts.Game + delta, GameNode = ServerPorts.GameNode + delta,
            Chat = ServerPorts.Chat + delta, Haapi = ServerPorts.Haapi + delta, Zaap = ServerPorts.Zaap + delta
        };
        ports.Validate();
        return ports;
    }

    internal static void Identify(string[] args)
    {
        if (args.Contains("--temporis-vii")) Season = 7;
        if (args.Contains("--temporis-viii")) Season = 8;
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

    // The parent owns the write end of the pipe. EOF covers orderly shutdown and parent failure.
    internal static void WatchParent()
    {
        if (Season == 0) return;
        if (!Console.IsInputRedirected) throw new InvalidOperationException("Start Temporis from server settings.");
        Environment.SetEnvironmentVariable("JONDO_OSATOPIA_CATALOGUE", CheckProfile(Paths.Root, Season));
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
        if (settings.EnableTemporisVII) host.StartOne(root, 7, "vii");
        if (settings.EnableTemporisVIII) host.StartOne(root, 8, "viii");
        return host;
    }

    private void StartOne(string root, int season, string folder)
    {
        try
        {
            string home = Path.Combine(root, "temporis", folder);
            string catalogue = CheckProfile(home, season);
            var ports = PortsFor(season);
            string exe = Environment.ProcessPath ?? throw new InvalidOperationException("No server executable.");
            var info = new ProcessStartInfo(exe)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, WorkingDirectory = home
            };
            if (Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
                info.ArgumentList.Add(Path.GetFullPath(Environment.GetCommandLineArgs()[0]));
            info.ArgumentList.Add("--headless");
            info.ArgumentList.Add("--temporis-" + folder);
            info.Environment["JONDO_EMULATOR_ROOT"] = home;
            info.Environment["JONDO_PREFERENCES"] = Path.Combine(home, "config", "preferences");
            info.Environment["JONDO_OSATOPIA_CATALOGUE"] = catalogue;
            var child = Process.Start(info) ?? throw new InvalidOperationException("Unable to start a world.");
            children.Add(child);
            Console.WriteLine($"[Temporis {season}] Starting PID {child.Id}, game {ports.Game}, API {ports.Haapi}.");
            child.Exited += (_, _) => Console.WriteLine($"[Temporis {season}] World stopped.");
            child.EnableRaisingEvents = true;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[Temporis {season}] Did not start: {ex.Message}");
        }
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
                Console.WriteLine($"[Temporis] Timed out waiting for PID {child.Id} to shut down.");
            }
            finally { child.Dispose(); }
        }
    }
}
