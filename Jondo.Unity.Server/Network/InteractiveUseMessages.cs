using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

internal static class InteractiveUseMessages
{
    internal static InteractiveUsedEvent Started(GameSession actor, int element, int skill)
        => new(true, element, 0, skill, actor.CharacterId);

    internal static InteractiveUseEndedEvent Ended(int element)
#if JONDO_PROTOCOL_3_8_1_2
        => new();
#else
        => new(element);
#endif

    // Redeclare the source as this recipient sees it, including all named skills and their UIDs.
    internal static async Task ReleaseAsync(GameSession viewer, int element, int skill, int cell, int type, int state = 0)
    {
        using var scope = SessionContext.Push(viewer);
        var registered = InteractiveRegistry.OnMap(viewer.MapId).FirstOrDefault(i => i.Element.Id == element);
        var declaration = registered != null ? MapInteractiveMessages.Registered(registered, viewer.AccountId).Element
            : MapInteractiveMessages.Declaration(element, type, [new(skill, Interactives.SkillInstanceOf(element), null)], true);
        await viewer.SendAsync(Ended(element));
        await viewer.SendAsync(new StatedElementUpdatedEvent(new(element, cell, state, true)));
        await viewer.SendAsync(new InteractiveElementUpdatedEvent(declaration));
    }
}
