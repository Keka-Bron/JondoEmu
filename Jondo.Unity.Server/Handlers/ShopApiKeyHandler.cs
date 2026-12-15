using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers;

/// <summary>Completes the native shop key refresh using only the authenticated account's current launch.</summary>
internal static class ShopApiKeyHandler
{
    internal static BakApiKeyEvent SnapshotFor(GameSession session)
    {
        string token = "";
        if (session.IsAuthenticated
            && ClientLaunchRegistry.TryGetByAccount(session.AccountId, out var launch)
            && launch is not null && launch.AccountId == session.AccountId
            && !string.IsNullOrWhiteSpace(launch.LauncherToken)
            && ClientLaunchRegistry.ResolveToken(launch.LauncherToken) == session.AccountId)
            token = launch.LauncherToken;

        // An empty key completes RefreshKey without granting authentication when the
        // launch is missing or invalid. Never mint a key or select another account here.
        return new(token);
    }

    internal static Task ReplyAsync(GameSession session)
        => session.IsAuthenticated ? session.SendAsync(SnapshotFor(session)) : Task.CompletedTask;
}
