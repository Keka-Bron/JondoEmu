namespace Jondo.Unity.ServerMods;

public sealed record BotPopulationSettings(int Target, bool Stopped, int[] Paused);

public sealed record BotPopulationSnapshot(int Target, int Limit, bool Stopped, int Humans, BotPresence[] Bots);

public sealed record BotPresence(int Slot, string Name, long? Map, int? Cell, string State, bool PauseRequested);

public interface IBotPopulation
{
    bool IsAdministrator(long account);
    int Limit { get; }
    int DefaultTarget { get; }
    BotPopulationSnapshot Read(BotPopulationSettings settings);
    void Apply(BotPopulationSettings settings);
    void Release();
    void Audit(long account, string action, int? value);
}
