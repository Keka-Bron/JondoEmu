using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Handlers;

/// <summary>Native type-218 packs unlock their effect-2031 theme for the account.</summary>
internal static class HavenBagThemeItemHandler
{
    internal const int ItemType = 218;
    internal const int UnlockThemeEffect = 2031;

    internal static async Task<bool> TryUseAsync(GameSession session, Equipment.Item item)
    {
        if (Forgemagic.TemplateOf(item.Template)?.Type != ItemType) return false;
        if (item.Position != Equipment.Bag || session.State.Trade is not null
            || session.State.Commission is not null || session.State.Barter is not null) return true;
        var effects = DatabaseManager.GetItemEffectsData(DatabaseManager.GetItemTemplatePossibleEffects(item.Template));
        var themes = effects.Where(e => e.EffectId == UnlockThemeEffect && e.Value > 0)
            .Select(e => e.Value).Distinct().ToArray();
        if (themes.Length != 1 || !Merkasako.IsTheme(themes[0])) return true;
        if (!await ItemUseHandler.CriterionHoldsAsync(session, item)) return true;
        if (!HavenBagAccess.ConsumeThemeItem(session.AccountId, session.CharacterId,
            item.Uid, item.Template, item.Quantity, themes[0])) return true;

        // Both database changes have committed. Update caches before any notification can fail.
        Equipment.Remove(session, item.Uid, 1);
        session.State.SetInventory(DatabaseManager.LoadInventory(session.CharacterId));
        if (Equipment.ByUid(session, item.Uid) is { } remaining)
            await session.SendAsync(new ObjectQuantityEvent(ObjectOrigin.OriginUndefined,
                new(checked((int)item.Uid), remaining.Quantity), []));
        else await session.SendAsync(new ObjectDeletedEvent(checked((int)item.Uid)));
        await HavenBagAccess.RefreshAsync(session);
        await InventoryMessages.WeighAsync(session);
        return true;
    }
}
