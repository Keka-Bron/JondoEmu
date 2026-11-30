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
}

public interface IServerModHost
{
    void Log(string message);
    JsonElement Settings { get; }

    /// <summary>
    /// The folder of the package (<c>mods/&lt;id&gt;/</c>), for the files shipped with the mod and the data it keeps between
    /// starts. A standalone DLL gets the <c>mods/</c> folder itself. Managed DLLs are loaded from memory, so
    /// <c>Assembly.Location</c> cannot be used for this.
    /// </summary>
    string PackageDirectory => "";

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
