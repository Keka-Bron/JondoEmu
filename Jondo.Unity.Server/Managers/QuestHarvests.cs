using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Quests;

namespace Jondo.Unity.Server.Managers;

/// <summary>Shared, temporary depletion for quest-owned gathering sites.</summary>
internal static class QuestHarvests
{
    /// <summary>
    /// The gathering gesture of a quest's site: in use for three seconds like any other resource, and only then
    /// what it gives. The presents of Kwismas Island handed their chestnut over at the click.
    /// Nothing is given to whoever leaves the map before it is over; the site is whole again for the others.
    /// </summary>
    internal static async Task GatherAsync(GameSession session, QuestBinding binding, long map, int element,
        Func<Task<bool>> give)
    {
        var held = session.State.Harvest != null ? null : Hold(session, binding, map, element);
        if (held == null)
        {
            await RefuseAsync(session, map, element);
            return;
        }
        session.State.Harvest = held;
        try
        {
            await PublishAsync(map, element);
            await session.SendAsync(new InteractiveUsedEvent(false, element, Resources.GatherTenths, binding.SkillId, session.CharacterId));
            _ = FinishAsync(session, map, element, held, give);
        }
        catch
        {
            session.State.CancelHarvest();
            throw;
        }
    }

    private static async Task FinishAsync(GameSession session, long map, int element, Resources.Harvest held, Func<Task<bool>> give)
    {
        try
        {
            await Task.Delay(Resources.GatherTenths * 100);
            using var context = SessionContext.Push(session);
            using var turn = await session.EnterTurnAsync();
            try
            {
                if (session.State.Harvest != held || session.MapId != map || session.CharacterId != held.CharacterId || !session.IsInWorld) return;
                await session.SendAsync(InteractiveUseMessages.Ended(element));
                // Taken before it is paid: a notification that fails must not leave a paid site whole.
                if (!Resources.Spend(held, Resources.Regrowth)) return;
                if (Resources.RegrowsAt(map, element) is { } at) _ = RegrowAsync(map, element, at);
                await give();
            }
            finally
            {
                if (session.State.Harvest == held) session.State.CancelHarvest();
                await PublishAsync(map, element);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[QuestHarvests] Gathering failed for map {map}, element {element}: {ex.Message}");
        }
    }

    private static Resources.Harvest? Hold(GameSession session, QuestBinding binding, long map, int element)
    {
        var source = Interactives.ByElementId(map, element);
        return Resources.TryHold(new Resources.Resource
        {
            MapId = map, ElementId = element, Cell = source.Cell, Gfx = source.Gfx, SkillId = binding.SkillId
        }, session.CharacterId);
    }

    private static async Task RefuseAsync(GameSession session, long map, int element)
    {
        await session.SendAsync(new InteractiveUseErrorEvent(element));
        await MapInteractiveMessages.RefreshQuestElementAsync(session, element);
    }

    internal static async Task<bool> UseAsync(GameSession session, QuestBinding binding, long map, int element,
        Func<Task<bool>> give, TimeSpan? regrowth = null)
    {
        var held = Hold(session, binding, map, element);
        if (held == null)
        {
            await RefuseAsync(session, map, element);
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
