using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// What the client says for its own upkeep, or that belongs to no window: its machine's key, a map it does not have,
/// the console's /away and /invisible. And what a character is told as it comes into the world for the same reason.
/// </summary>
internal sealed class Dofus2Housekeeping : IDofus2System
{
    private const int Away = 0, Invisible = 1;

    public bool Handles(Dofus2Player player, NetworkMessage message) =>
        message is ClientKeyMessage or CheckFileMessage or SequenceNumberMessage or ErrorMapNotFoundMessage or BasicSwitchModeRequestMessage;

    public Task HandleAsync(Dofus2Player player, NetworkMessage message) => message switch
    {
        ErrorMapNotFoundMessage lost => RescueAsync(player, lost.MapId),
        BasicSwitchModeRequestMessage { Mode: Away } => Dofus2Social.ToggleAwayAsync(player, invisible: false),
        BasicSwitchModeRequestMessage { Mode: Invisible } => Dofus2Social.ToggleAwayAsync(player, invisible: true),
        // The key of the machine, and the answers to questions this server never asks: nothing is expected back.
        _ => Task.CompletedTask,
    };

    public async Task EnterAsync(Dofus2Player player)
    {
        await player.Connection.SendAsync(Dofus2Phoenixes.Points(), Dofus2Restrictions.MessageOf(player));
        await Dofus2Tutorial.EnterAsync(player);
    }

    public void Dress(Dofus2Player player, GameRolePlayCharacterInformations actor)
    {
        if (actor.HumanoidInfo is { } human) human.Restrictions = Dofus2Restrictions.Of(player);
    }

    /// <summary>A map the client's files do not have would leave it on a black screen: back to where characters start.</summary>
    private static async Task RescueAsync(Dofus2Player player, uint mapId)
    {
        var start = Dofus2World.StartPosition;
        if (mapId != player.MapId || player.MapId == start.MapId || player.Fight is not null) return;
        Dofus2Log.Warn("world", $"a client has no map {mapId}: its character goes back to the start");
        await Dofus2World.TeleportAsync(player, start.MapId, start.CellId);
    }
}
