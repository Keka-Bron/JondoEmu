using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// A part of the 2.07 game that answers its own messages: the friends, the guilds, the crafts... The world asks each
/// one before it answers itself, and tells it when a character comes in, changes map and goes.
/// </summary>
internal interface IDofus2System
{
    /// <summary>Whether this message is this system's, in or out of a fight.</summary>
    bool Handles(Dofus2Player player, NetworkMessage message);

    Task HandleAsync(Dofus2Player player, NetworkMessage message);

    /// <summary>The character has just come into the world: its lists and windows' first contents go here.</summary>
    Task EnterAsync(Dofus2Player player) => Task.CompletedTask;

    /// <summary>The client has just been given its map, with everybody on it.</summary>
    Task MapShownAsync(Dofus2Player player) => Task.CompletedTask;

    /// <summary>The character leaves its map: what was open on it closes.</summary>
    Task LeaveMapAsync(Dofus2Player player) => Task.CompletedTask;

    /// <summary>A fight takes the character off its map: what was open on it closes too.</summary>
    Task LeaveForFightAsync(Dofus2Player player) => LeaveMapAsync(player);

    /// <summary>The connection has closed.</summary>
    Task ForgetAsync(Dofus2Player player) => Task.CompletedTask;

    /// <summary>What the system adds to the character others see: a guild, an emote, a title.</summary>
    void Dress(Dofus2Player player, GameRolePlayCharacterInformations actor) { }

    /// <summary>What stands on a map besides characters, monsters and NPCs: collectors, merchants, prisms.</summary>
    IEnumerable<GameRolePlayActorInformations> ActorsOn(long mapId) => [];

    /// <summary>What the map message carries for this system: houses, fights...</summary>
    void Furnish(Dofus2Player player, MapComplementaryInformationsDataMessage map) { }

    /// <summary>An interactive element used on the map; false when it is not this system's.</summary>
    Task<bool> UseAsync(Dofus2Player player, int element, uint skillInstance) => Task.FromResult(false);
}

internal static class Dofus2Systems
{
    public static readonly IReadOnlyList<IDofus2System> All =
    [
        new Dofus2Social(),
        new Dofus2Marriage(),
        new Dofus2Belongings(),
        new Dofus2Commerce(),
        new Dofus2MountGuard(),
        new Dofus2FightOptions(),
        new Dofus2Guilds(),
        new Dofus2Estates(),
        new Dofus2Jobs(),
        new Dofus2Housekeeping(),
        new Dofus2QuestWatch(),
        new Dofus2AlignSpots(),
    ];

    /// <summary>The task of the system the message belongs to, or null when it is nobody's.</summary>
    public static Task? Handle(Dofus2Player player, NetworkMessage message)
    {
        foreach (var system in All)
            if (system.Handles(player, message)) return system.HandleAsync(player, message);
        return null;
    }

    public static async Task EachAsync(Func<IDofus2System, Task> step)
    {
        foreach (var system in All) await step(system);
    }

    public static async Task<bool> UseAsync(Dofus2Player player, int element, uint skillInstance)
    {
        foreach (var system in All)
            if (await system.UseAsync(player, element, skillInstance)) return true;
        return false;
    }
}
