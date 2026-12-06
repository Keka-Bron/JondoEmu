using System.Text.Json;

namespace Jondo.Unity.ServerMods;

public static class ServerModApi
{
    public const int Version = 2;
}

public interface IServerMod
{
    void Initialize(IServerModHost host);

    /// <summary>Starts gameplay work after the host has brought its services online.</summary>
    void StartGameplay() { }

    /// <summary>Stops a successfully initialized mod while the server is still running.</summary>
    void Shutdown() { }

    /// <summary>
    /// Takes the settings the server owner has just saved while the package runs, merged with the manifest's defaults as
    /// <see cref="IServerModHost.Settings"/> gives them. Return true when every change took effect: the host then adopts
    /// them and asks for no restart. Return false (the default) to have them wait for the next start. Called on the server
    /// window's thread: apply quickly and hand long work to the package's own threads.
    /// </summary>
    bool ApplySettings(JsonElement settings) => false;

    /// <summary>
    /// Checks settings before the server window saves them, while the package runs: null accepts them, a message (in the
    /// given language when the package can) refuses them and is shown to the owner. Called on the window's thread.
    /// </summary>
    string? ValidateSettings(JsonElement settings, string language) => null;

    /// <summary>Read-only lines for a <c>status</c> field of the settings window, named by the field's key. Keep it quick.</summary>
    IReadOnlyList<ServerModStatusLine> Status(string group, string language) => [];

    /// <summary>
    /// Runs an <c>action</c> button of the settings window, named by the field's key, and returns the message to show (null
    /// for none). Called on the window's thread: start long work on the package's own threads and return at once.
    /// </summary>
    string? RunAction(string action, string language) => null;

    /// <summary>
    /// A readable label for a value the settings window shows (a field's <c>labels</c> names the kind, such as "items" for item
    /// numbers): the window shows "value — label". Null when the package has none. Keep it quick.
    /// </summary>
    string? Label(string kind, string value, string language) => null;
}

/// <summary>A line of a package's status in the settings window: a label and its value.</summary>
public readonly record struct ServerModStatusLine(string Label, string Value);

public interface IServerModHost
{
    void Log(string message);

    /// <summary>The package's settings, merged with the manifest's defaults; after a live change, the applied ones.</summary>
    JsonElement Settings { get; }

    /// <summary>
    /// The folder of the package (<c>mods/&lt;id&gt;/</c>), for the files shipped with the mod.
    /// A standalone DLL gets the <c>mods/</c> folder itself. Managed DLLs are loaded from memory, so
    /// <c>Assembly.Location</c> cannot be used for this.
    /// </summary>
    string PackageDirectory => "";

    /// <summary>
    /// The mod's persistent storage path (<c>mods/data/&lt;id&gt;/</c>). Create the directory before writing.
    /// Hosts predating this property return an empty string.
    /// </summary>
    string DataDirectory => "";

    /// <summary>Gets a host service from the shared server mod contract.</summary>
    T GetService<T>() where T : class;

    /// <summary>Registers a gameplay hook for the lifetime of this package.</summary>
    void RegisterHook<T>(T hook) where T : class;

    /// <summary>Registers cleanup for a resource, including when initialization fails.</summary>
    void RegisterCleanup(Action cleanup);

    /// <summary>Registers an exact control API path. The host resolves the account before calling the handler.</summary>
    void RegisterAuthenticatedControlRoute(string path, Func<AuthenticatedControlRequest, ServerModControlResponse> handler);

    /// <summary>Registers a chat command alias for a built-in command, including its permissions, until the package stops.</summary>
    void RegisterCommandAlias(string alias, string command);

    /// <summary>
    /// Registers a chat command of the package (<c>.name arguments</c>) until the package stops. The server checks the
    /// account's role against <paramref name="minimumRole"/> (see <c>Jondo.Unity.Launcher.Roles</c>) exactly as for a
    /// built-in command, journals it, and sends the returned text to the author only (null sends nothing). The handler runs
    /// on the author's network thread: keep it short and move long work elsewhere. A built-in command, an alias or another
    /// package's command with the same name makes the registration fail.
    /// </summary>
    void RegisterCommand(string command, int minimumRole, Func<ModCommandRequest, string?> handler)
        => throw new NotSupportedException("This server does not support package commands.");
}

/// <summary>A package command as typed: who typed it, with which role, its arguments and the author's language.</summary>
public readonly record struct ModCommandRequest(long AccountId, long CharacterId, int Role, string Arguments, string Language);

public readonly record struct AuthenticatedControlRequest(long AccountId, string Method, string Body);

public readonly record struct ServerModControlResponse(int StatusCode, string Json);
