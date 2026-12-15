using System;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Bots;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.ServerMods;

namespace Jondo.Unity.Server.Mods;

internal sealed class PlayerbotsWorld : IPlayerbotsWorld
{
    public IDisposable StartPopulation(PlayerbotPopulationOptions options, IPlayerbotDirector director)
        => SimulatedPlayers.StartManagedPopulation(options, director);

    public void UpdatePopulation(PlayerbotPopulationOptions options)
        => SimulatedPlayers.UpdateManagedPopulation(options);

    public PlayerbotPopulationStatus ReadStatus(int maximumDetails = 30)
        => SimulatedPlayers.ManagedStatus(Math.Clamp(maximumDetails, 0, 100));

    public bool IsAdministrator(long accountId)
        => DatabaseManager.TryGetAccountRole(accountId, out int role) && role >= Roles.Administrador;
}
