using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers;

internal static class ItemBarHandler
{
    internal static Task SetAsync(GameSession session, ShortcutBarAddRequest request)
    {
        using var context = SessionContext.Push(session);
        var (shortcut, bar) = request;
        if (shortcut.ShortcutCase is ShortcutCaseNone) return RemoveAsync(session, new(bar, shortcut.SlotId));
        if (bar == ShortcutBar.General) ItemShortcuts.Put(session.CharacterId, shortcut);
        else if (bar == ShortcutBar.Spell && shortcut.ShortcutCase is ShortcutCaseShortcutSpell spell)
            SpellChoices.PutInBar(shortcut.SlotId, spell.Value.SpellId);
        else return Task.CompletedTask;
        return session.SendAsync(new ShortcutBarRefreshEvent(shortcut, bar));
    }

    internal static Task RemoveAsync(GameSession session, ShortcutBarRemoveRequest request)
    {
        using var context = SessionContext.Push(session);
        var (bar, slot) = request;
        if (bar == ShortcutBar.General) ItemShortcuts.Remove(session.CharacterId, slot);
        else SpellChoices.RemoveFromBar(slot);
        return session.SendAsync(new ShortcutBarRemovedEvent(bar, slot));
    }

    internal static async Task ClearAsync(GameSession session, ShortcutBarClearRequest request)
    {
        using var context = SessionContext.Push(session);
        if (request.BarType == ShortcutBar.General)
        {
            foreach (int slot in ItemShortcuts.Clear(session.CharacterId))
                await session.SendAsync(new ShortcutBarRemovedEvent(ShortcutBar.General, slot));
            return;
        }
        foreach (int slot in SpellChoices.Bar.Keys.Order().ToArray()) await RemoveAsync(session, new(request.BarType, slot));
    }

    internal static async Task SwapAsync(GameSession session, ShortcutBarSwapRequest request)
    {
        using var context = SessionContext.Push(session);
        var (first, second, bar) = request;
        Shortcut? left, right;
        if (bar == ShortcutBar.General)
        {
            if (first == second) return;
            (left, right) = ItemShortcuts.Swap(session.CharacterId, first, second);
        }
        else
        {
            SpellChoices.SwapBarSlots(first, second);
            left = Spell(first);
            right = Spell(second);
        }
        await SendSlot(first, left);
        if (first != second) await SendSlot(second, right);

        static Shortcut? Spell(int slot) => SpellChoices.SpellInSlot(slot) is int id ? ShortcutBarMessages.Spell(slot, id) : null;
        Task SendSlot(int slot, Shortcut? value) => session.SendAsync(value == null
            ? (GameEvent)new ShortcutBarRemovedEvent(bar, slot) : new ShortcutBarRefreshEvent(value, bar));
    }
}
