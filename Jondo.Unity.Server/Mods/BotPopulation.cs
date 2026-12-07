using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Bots;
using Jondo.Unity.Server.Network;
using Jondo.Unity.ServerMods;

namespace Jondo.Unity.Server.Mods;

internal sealed class BotPopulation : IBotPopulation
{
    public int Limit => SimulatedPlayers.Most;

    public int DefaultTarget => ServerSettings.Current.SimulatedPlayers
        ? Math.Clamp(ServerSettings.Current.SimulatedPlayersMax, 1, Limit) : 0;

    public bool IsAdministrator(long account)
        => Roles.AlMenos(DatabaseManager.GetAccountRole(account), Roles.Administrador);

    public BotPopulationSnapshot Read(BotPopulationSettings settings)
        => new(settings.Target, Limit, settings.Stopped,
            SessionRegistry.All().Count(session => session.IsInWorld && !SimulatedPlayers.IsSimulated(session.AccountId)),
            SimulatedPlayers.Presence(settings));

    public void Apply(BotPopulationSettings settings) => SimulatedPlayers.Manage(settings);

    public void Release() => SimulatedPlayers.Manage(null);

    public void Audit(long account, string action, int? value)
        => ActivityJournal.Current.Write("bot-manager." + action, account, details: new { value });
}
