using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.ServerMods;

namespace Jondo.Unity.Server.Mods;

internal sealed partial class CharacterWorld
{
    public HarvestSpot? FindHarvest(ICharacterSession controller, int elementId)
    {
        var session = (GameSession)controller;
        long mapId = session.MapId;
        if (!Resources.TryGet(mapId, elementId, out var resource)
            || Resources.StateOf(mapId, elementId) != ResourceState.Full
            || !InteractiveRegistry.TryResolveUse(mapId, elementId, Interactives.SkillInstanceOf(elementId), out _, out var action)
            || action.Kind != InteractiveActionKind.Gather) return null;
        // A click on one of these does something else first (InteractiveActionHandler): it stays the player's own.
        if (Quests.Bindings.At(mapId, elementId).Count > 0 || Quests.Bindings.PropAt(mapId, elementId).Count > 0
            || InteractiveMessages.Of(mapId, elementId) != null
            || NpcFights.ForElement(mapId, elementId, session.State.ElementsUsed.Contains) != null) return null;
        return new(mapId, elementId, resource.Cell);
    }

    public bool CanHarvest(ICharacterSession follower, HarvestSpot spot)
        => Resources.TryGet(spot.MapId, spot.ElementId, out var resource)
           && ((GameSession)follower).State.JobLevel(resource.JobId) >= resource.LevelMin;

    public bool InReach(HarvestSpot spot, int cell)
        => Resources.TryGet(spot.MapId, spot.ElementId, out var resource) && GatheringHandler.InReach(cell, resource);

    public Task<HarvestResult> HarvestAsync(ICharacterSession controller, ICharacterSession follower, int elementId, CancellationToken stop)
        => GatheringHandler.GatherForAsync((GameSession)controller, (GameSession)follower, elementId, stop);
}