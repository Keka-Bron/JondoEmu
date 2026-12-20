using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Quests;

namespace Jondo.Unity.Server.Managers;

/// <summary>Shared, temporary depletion for quest-owned gathering sites.</summary>
internal static class QuestHarvests
{
    internal static async Task<bool> UseAsync(GameSession session, QuestBinding binding, long map, int element,
        Func<Task<bool>> give, TimeSpan? regrowth = null)
    {
        var source = Interactives.ByElementId(map, element);
        var resource = new Resources.Resource
        {
            MapId = map, ElementId = element, Cell = source.Cell, Gfx = source.Gfx, SkillId = binding.SkillId
        };
        var held = Resources.TryHold(resource, session.CharacterId);
        if (held == null)
        {
            await session.SendAsync(new InteractiveUseErrorEvent(element));
            await MapInteractiveMessages.RefreshQuestElementAsync(session, element);
            return false;
        }

        void Spend()
        {
            if (!Resources.Spend(held, regrowth ?? Resources.Regrowth))
                throw new InvalidOperationException($"Quest harvest reservation lost: map {map}, element {element}.");
            var at = Resources.RegrowsAt(map, element)
                ?? throw new InvalidOperationException($"Quest harvest has no regrowth time: map {map}, element {element}.");
            _ = RegrowAsync(map, element, at);
        }

        try
        {
            bool given;
            try { given = await give(); }
            catch
            {
                // Inventory may already have been committed before a notification failed.
                Spend();
                throw;
            }
            if (!given)
            {
                await session.SendAsync(new InteractiveUseErrorEvent(element));
                return false;
            }
            Spend();
            await session.SendAsync(InteractiveUseMessages.Started(session, element, binding.SkillId));
            await session.SendAsync(InteractiveUseMessages.Ended(element));
            return true;
        }
        finally
        {
            Resources.Release(held);
            await PublishAsync(map, element);
        }
    }

    internal static async Task PublishAsync(long map, int element)
    {
        var source = Interactives.ByElementId(map, element);
        if (source.Id == 0) throw new InvalidOperationException($"Quest harvest element {element} missing on map {map}.");
        await OpenWorldView.ForwardAsync(map, new StatedElementUpdatedEvent(
            MapInteractiveMessages.Placement(source, (int)Resources.StateOf(map, element))));
        await SessionRegistry.SendToAsync(SessionRegistry.OnMap(map).Where(SessionRegistry.StandsOnTheMap).ToArray(),
            viewer => MapInteractiveMessages.RefreshQuestElementAsync(viewer, element));
    }

    internal static async Task<bool> RegrowAsync(long map, int element, DateTime at, DateTime now)
    {
        if (!Resources.Regrown(map, element, at, now)) return false;
        await PublishAsync(map, element);
        return true;
    }

    private static async Task RegrowAsync(long map, int element, DateTime at)
    {
        try
        {
            var delay = at - DateTime.UtcNow;
            if (delay > TimeSpan.Zero) await Task.Delay(delay + TimeSpan.FromMilliseconds(50));
            await RegrowAsync(map, element, at, DateTime.UtcNow);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[QuestHarvests] Regrowth failed for map {map}, element {element}: {ex.Message}");
        }
    }
}
